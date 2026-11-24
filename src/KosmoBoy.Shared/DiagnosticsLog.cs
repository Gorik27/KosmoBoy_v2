using System.Globalization;

namespace KosmoBoy.Diagnostics;

/// <summary>
/// Постоянное диагностическое логирование (тикет 72, карта hang-map.md): игра и консоль пишут
/// текстовый лог хронологии кадров, шагов симуляции и прогноза, чтобы по файлу восстановить
/// картину вокруг зависания («приложение не отвечает»).
///
/// Правила записи:
/// - файл на запуск: <c>%LocalAppData%\KosmoBoy\logs\log-&lt;дата-время&gt;.txt</c>;
/// - при запуске удаляются самые старые файлы сверх суммарного лимита 200 МБ;
/// - сброс на диск после каждой строки (AutoFlush): зависание процесса не теряет последние строки;
/// - все ошибки записи глушатся и выключают лог: логирование не может ни уронить программу,
///   ни создать новое зависание;
/// - ядро KosmoBoy.Sim этот класс не использует: замеры снимаются клиентами (App, Cli) снаружи,
///   детерминизм ядра не меняется.
/// </summary>
public static class DiagnosticsLog
{
    /// <summary>Суммарный лимит логов на диске; старые файлы удаляются при запуске.</summary>
    public const long MaxTotalBytes = 200L * 1024 * 1024;

    /// <summary>Кадры дольше этого порога (мс) помечаются строкой-предупреждением.</summary>
    public const double SlowFrameMs = 1000;

    /// <summary>
    /// Сколько миллисекунд ждать освобождения файла другим потоком. Сознательно мало:
    /// зависший диск не должен замораживать кадр через общий лок (тикет 72) — строка
    /// в этом случае жертвуется, запись остальных продолжается.
    /// </summary>
    public const int WriteWaitMs = 250;

    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static string? _currentFilePath;

    /// <summary>Лог включён и пишет в файл.</summary>
    public static bool Enabled => _writer is not null;

    /// <summary>Путь текущего файла лога; null — логирование выключено.</summary>
    public static string? CurrentFilePath => _currentFilePath;

    /// <summary>
    /// Причина последнего отказа инициализации (нет доступа к диску и т.п.); null — отказа
    /// не было. Для диагностики «почему лог не пишется».
    /// </summary>
    public static string? InitializationError { get; private set; }

    /// <summary>
    /// Каталог логов по умолчанию: %LocalAppData%\KosmoBoy\logs; переменная окружения
    /// <c>KOSMOBOY_LOG_DIR</c> переопределяет путь (автотесты и CI без записи в профиль).
    /// </summary>
    public static string DefaultDirectory()
    {
        var overrideDir = Environment.GetEnvironmentVariable("KOSMOBOY_LOG_DIR");
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            return overrideDir;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "KosmoBoy", "logs");
    }

    /// <summary>Открыть лог в каталоге по умолчанию. <paramref name="enabled"/>=false — не писать.</summary>
    /// <remarks>
    /// Если штатный каталог недоступен, лог открывается рядом с программой
    /// (<c>logs\</c> возле <c>.exe</c>), а его первой строкой становится причина отказа
    /// штатного пути: пропавший лог не должен оставаться невидимым (инцидент 2026-11-24).
    /// </remarks>
    public static void Initialize(bool enabled) =>
        InitializeWithFallback(enabled, DefaultDirectory(), MaxTotalBytes, PortableDirectory());

    /// <summary>
    /// Открыть лог в явном каталоге (тесты подставляют временный каталог в workspace).
    /// Файл: log-&lt;yyyyMMdd-HHmmss-fff&gt;.txt по локальному времени запуска.
    /// </summary>
    public static void Initialize(bool enabled, string directory) =>
        Initialize(enabled, directory, MaxTotalBytes);

    /// <summary>Внутренний шов для тестов чистки: явный лимит вместо 200 МБ, без фолбэка.</summary>
    internal static void Initialize(bool enabled, string directory, long maxTotalBytes) =>
        InitializeWithFallback(enabled, directory, maxTotalBytes, fallbackDirectory: null);

    /// <summary>Внутренний шов для теста фолбэка: явные первичный и аварийный каталоги.</summary>
    internal static void InitializeWithFallbackForTests(bool enabled, string directory, string fallbackDirectory) =>
        InitializeWithFallback(enabled, directory, MaxTotalBytes, fallbackDirectory);

    /// <summary>Аварийный каталог рядом с программой: <c>logs\</c> возле <c>.exe</c>.</summary>
    private static string PortableDirectory() => Path.Combine(AppContext.BaseDirectory, "logs");

    private static void InitializeWithFallback(
        bool enabled,
        string directory,
        long maxTotalBytes,
        string? fallbackDirectory)
    {
        ArgumentNullException.ThrowIfNull(directory);
        lock (Gate)
        {
            if (!enabled)
            {
                _writer = null;
                _currentFilePath = null;
                return;
            }

            if (_writer is not null)
            {
                return;
            }

            InitializationError = null;
            if (TryOpen(directory, maxTotalBytes))
            {
                return;
            }

            // Штатный каталог недоступен: пробуем каталог рядом с программой, если он другой.
            if (fallbackDirectory is { } fallback
                && !string.Equals(
                    Path.GetFullPath(fallback).TrimEnd('\\', '/'),
                    Path.GetFullPath(directory).TrimEnd('\\', '/'),
                    StringComparison.OrdinalIgnoreCase)
                && TryOpen(fallback, maxTotalBytes))
            {
                WriteStartup($"primary log directory failed: {InitializationError}");
                return;
            }
        }
    }

    /// <summary>Открыть файл лога в каталоге; при неудаче — false, причина в InitializationError.</summary>
    private static bool TryOpen(string directory, long maxTotalBytes)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var fileName = $"log-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt";
            var filePath = Path.Combine(directory, fileName);
            _writer = new StreamWriter(filePath, append: false)
            {
                AutoFlush = true,
            };
            _currentFilePath = filePath;
            PruneOldFiles(directory, filePath, maxTotalBytes);
            return true;
        }
        catch (Exception exception)
        {
            // Нет доступа к диску — пробуем фолбэк, иначе отключаемся: лог не должен ломать запуск.
            InitializationError = exception.ToString();
            _writer?.Dispose();
            _writer = null;
            _currentFilePath = null;
            return false;
        }
    }

    /// <summary>Закрыть файл лога; вызов из конца программы необязателен (AutoFlush пишет сразу).</summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            _writer?.Dispose();
            _writer = null;
            _currentFilePath = null;
        }
    }

    /// <summary>Строка события: реальное время, игровое время, имя датчика, значения.</summary>
    public static void Write(double gameTimeSec, string sensor, string message)
    {
        WriteCore(gameTimeSec.ToString("0.###", CultureInfo.InvariantCulture), sensor, message);
    }

    /// <summary>Строка запуска (без игрового времени): версия, сценарий, конфигурация.</summary>
    public static void WriteStartup(string message) => WriteCore("-", "startup", message);

    private static void WriteCore(string gameTimeText, string sensor, string message)
    {
        if (!Monitor.TryEnter(Gate, WriteWaitMs))
        {
            // Файл занят другим потоком дольше допустимого (зависший диск): строка
            // жертвуется, кадр не ждёт (тикет 72).
            return;
        }

        try
        {
            if (_writer is null)
            {
                return;
            }

            _writer.WriteLine(
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | game={gameTimeText} | [{sensor}] {message}");
        }
        catch
        {
            DisableOnError();
        }
        finally
        {
            Monitor.Exit(Gate);
        }
    }

    /// <summary>
    /// Строка длительности (кадр, AdvanceTo, прогноз). Длительность выше
    /// <see cref="SlowFrameMs"/> дополнительно помечается строкой-предупреждением.
    /// </summary>
    public static void WriteDuration(double gameTimeSec, string sensor, double durationMs, string fields)
    {
        Write(gameTimeSec, sensor, $"duration_ms={durationMs.ToString("0.0", CultureInfo.InvariantCulture)} {fields}");
        if (durationMs > SlowFrameMs)
        {
            Write(gameTimeSec, sensor, $"WARNING: slow frame {durationMs.ToString("0", CultureInfo.InvariantCulture)} ms (> {SlowFrameMs.ToString("0", CultureInfo.InvariantCulture)} ms)");
        }
    }

    /// <summary>Удалить самые старые файлы логов сверх суммарного лимита (текущий файл не трогаем).</summary>
    private static void PruneOldFiles(string directory, string currentFilePath, long maxTotalBytes)
    {
        long total;
        List<FileInfo> oldFiles;
        try
        {
            oldFiles = Directory.GetFiles(directory, "log-*.txt")
                .Select(path => new FileInfo(path))
                .Where(file => !string.Equals(file.FullName, currentFilePath, StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file.CreationTimeUtc)
                .ToList();
            total = oldFiles.Sum(file => file.Length)
                    + (File.Exists(currentFilePath) ? new FileInfo(currentFilePath).Length : 0);
        }
        catch
        {
            return;
        }

        foreach (var file in oldFiles)
        {
            if (total <= maxTotalBytes)
            {
                break;
            }

            try
            {
                total -= file.Length;
                file.Delete();
            }
            catch
            {
                // Занятый чужим процессом файл пропускаем — чистка не важнее записи.
            }
        }
    }

    private static void DisableOnError()
    {
        try
        {
            _writer?.Dispose();
        }
        catch
        {
            // Файл уже в плохом состоянии — просто выключаемся.
        }

        _writer = null;
        _currentFilePath = null;
    }
}
