extern alias KosmoBoyApp;

using KosmoBoyApp::KosmoBoy.Diagnostics;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Диагностический лог (тикет 72): файл на запуск, сброс после каждой строки,
/// отключаемость, чистка старых файлов сверх лимита, пометка медленных кадров.
/// Тесты пишут во временный каталог, %LocalAppData% не трогают. Логгер — общее
/// статическое состояние, поэтому коллекция выполняется без параллелизма.
/// </summary>
[CollectionDefinition(nameof(DiagnosticsLogTests), DisableParallelization = true)]
public sealed class DiagnosticsLogTestsCollection;

[Collection(nameof(DiagnosticsLogTestsCollection))]
public sealed class DiagnosticsLogTests
{
    [Fact]
    public void Initialize_creates_file_and_write_flushes_immediately()
    {
        var directory = NewDirectory();
        try
        {
            DiagnosticsLog.Initialize(enabled: true, directory);
            Assert.True(DiagnosticsLog.Enabled, $"logger disabled: {DiagnosticsLog.InitializationError}");
            Assert.Null(DiagnosticsLog.InitializationError);
            Assert.NotNull(DiagnosticsLog.CurrentFilePath);
            Assert.True(File.Exists(DiagnosticsLog.CurrentFilePath));

            DiagnosticsLog.Write(1234.5, "tick", "frame_ms=12.3");
            var logFilePath = DiagnosticsLog.CurrentFilePath;
            DiagnosticsLog.Shutdown();

            var content = File.ReadAllText(logFilePath!);
            Assert.Contains("[tick]", content);
            Assert.Contains("game=1234.5", content);
            Assert.Contains("frame_ms=12.3", content);
        }
        finally
        {
            DiagnosticsLog.Shutdown();
            TryDelete(directory);
        }
    }

    [Fact]
    public void Disabled_log_writes_nothing()
    {
        var directory = NewDirectory();
        try
        {
            DiagnosticsLog.Initialize(enabled: false, directory);
            Assert.False(DiagnosticsLog.Enabled);
            Assert.Null(DiagnosticsLog.CurrentFilePath);

            DiagnosticsLog.Write(0, "tick", "не должно попасть в файл");
            Assert.False(DiagnosticsLog.Enabled);
            Assert.Empty(Directory.GetFiles(directory, "log-*.txt"));
        }
        finally
        {
            DiagnosticsLog.Shutdown();
            TryDelete(directory);
        }
    }

    [Fact]
    public void Slow_frame_gets_warning_line()
    {
        var directory = NewDirectory();
        try
        {
            DiagnosticsLog.Initialize(enabled: true, directory);
            DiagnosticsLog.WriteDuration(10, "tick", DiagnosticsLog.SlowFrameMs + 1, "real_delta_ms=1.0");
            DiagnosticsLog.WriteDuration(11, "tick", 12, "real_delta_ms=16.0");
            var logFilePath = DiagnosticsLog.CurrentFilePath;
            DiagnosticsLog.Shutdown();

            var content = File.ReadAllText(logFilePath!);
            Assert.Equal(1, content.Split("WARNING: slow frame").Length - 1);
            // WriteDuration: медленный кадр — строка значения + строка-предупреждение,
            // быстрый кадр — только строка значения; всего три строки.
            Assert.Equal(3, content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        }
        finally
        {
            DiagnosticsLog.Shutdown();
            TryDelete(directory);
        }
    }

    [Fact]
    public void Prune_keeps_files_under_limit_and_deletes_oldest_over_limit()
    {
        var directory = NewDirectory();
        try
        {
            // Три старых файла по 3000 байт; лимит 8000 байт — старейший подлежит удалению.
            var oldTime = DateTime.UtcNow.AddDays(-2);
            for (var index = 0; index < 3; index++)
            {
                var path = Path.Combine(directory, $"log-2026010{index + 1}-000000-000.txt");
                File.WriteAllText(path, new string('x', 3000));
                File.SetCreationTimeUtc(path, oldTime.AddDays(index));
                File.SetLastWriteTimeUtc(path, oldTime.AddDays(index));
            }

            // Внутренний шов: явный лимит вместо 200 МБ (App виден тестам через alias).
            DiagnosticsLog.Initialize(enabled: true, directory, maxTotalBytes: 8000);
            DiagnosticsLog.Shutdown();

            var remaining = Directory.GetFiles(directory, "log-*.txt");
            // Текущий файл запуска и два самых свежих старых: старейший 20260101 удалён.
            Assert.Equal(3, remaining.Length);
            Assert.DoesNotContain(remaining, path => path.Contains("20260101"));
        }
        finally
        {
            KosmoBoyApp::KosmoBoy.Diagnostics.DiagnosticsLog.Shutdown();
            TryDelete(directory);
        }
    }

    [Fact]
    public void Prune_keeps_everything_under_default_limit()
    {
        var directory = NewDirectory();
        try
        {
            var oldTime = DateTime.UtcNow.AddDays(-2);
            for (var index = 0; index < 3; index++)
            {
                var path = Path.Combine(directory, $"log-2026010{index + 1}-000000-000.txt");
                File.WriteAllText(path, new string('x', 10));
                File.SetCreationTimeUtc(path, oldTime.AddDays(index));
                File.SetLastWriteTimeUtc(path, oldTime.AddDays(index));
            }

            DiagnosticsLog.Initialize(enabled: true, directory);
            DiagnosticsLog.Shutdown();

            // Лимит 200 МБ не превышен — ничего не удалено: чистка не трогает малые логи.
            Assert.Equal(4, Directory.GetFiles(directory, "log-*.txt").Length);
        }
        finally
        {
            DiagnosticsLog.Shutdown();
            TryDelete(directory);
        }
    }

    [Fact]
    public void Unavailable_primary_directory_falls_back_next_to_exe()
    {
        // Первичный каталог — путь внутри несуществующего файла: CreateDirectory обязан упасть.
        var blocker = Path.Combine(AppContext.BaseDirectory, "logtests-blocker");
        File.WriteAllText(blocker, "это файл, а не каталог");
        try
        {
            var primary = Path.Combine(blocker, "cannot", "exist");
            DiagnosticsLog.Initialize(enabled: true, primary);
            Assert.False(DiagnosticsLog.Enabled);
            Assert.NotNull(DiagnosticsLog.InitializationError);

            // Фолбэк — внутренним швом с явным фолбэк-каталогом: лог открывается во втором
            // каталоге и первой строкой пишет причину отказа первичного.
            var fallback = Path.Combine(AppContext.BaseDirectory, "logtests", Guid.NewGuid().ToString("N"));
            try
            {
                DiagnosticsLog.InitializeWithFallbackForTests(enabled: true, primary, fallback);
                Assert.True(DiagnosticsLog.Enabled, DiagnosticsLog.InitializationError);
                Assert.StartsWith(fallback, DiagnosticsLog.CurrentFilePath, StringComparison.OrdinalIgnoreCase);
                var logFilePath = DiagnosticsLog.CurrentFilePath!;
                DiagnosticsLog.Shutdown();
                var content = File.ReadAllText(logFilePath);
                Assert.Contains("primary log directory failed", content);
                Assert.Contains("startup", content);
            }
            finally
            {
                DiagnosticsLog.Shutdown();
                TryDelete(fallback);
            }
        }
        finally
        {
            DiagnosticsLog.Shutdown();
            File.Delete(blocker);
        }
    }

    private static string NewDirectory()
    {
        // Тесты идут в песочнице: системный temp может быть запрещён — пишем рядом с собой.
        var directory = Path.Combine(AppContext.BaseDirectory, "logtests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // Временный каталог не критичен.
        }
    }
}
