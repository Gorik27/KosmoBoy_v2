using Python.Runtime;

namespace KosmoBoy.Sim;

/// <summary>
/// Интерпретатор Python хоста скриптов — один на процесс: суб-интерпретаторы pythonnet
/// не поддерживает (тикет 09 § 1). Инициализация ленивая и единственная; неудача (интерпретатор
/// не найден, несовместимая версия) переводит подсистему скриптов в отключённое состояние
/// с понятным сообщением — остальная игра работает без неё (тикет 31, T16).
/// </summary>
public static class ScriptRuntime
{
    private static readonly object Gate = new();
    private static bool _attempted;
    private static PyModule? _engine;

    /// <summary>Подсистема скриптов работает: интерпретатор загружен и движковый код исполнен.</summary>
    public static bool Available { get; private set; }

    /// <summary>Почему подсистема скриптов отключена; null — отключения не было.</summary>
    public static string? UnavailableReason { get; private set; }

    /// <summary>
    /// Инициализировать интерпретатор. <paramref name="pythonDllPath"/> — путь к DLL CPython
    /// (например <c>python311.dll</c>); null — pythonnet ищет интерпретатор сам. Клиент
    /// обязан подтвердить существование пути и подготовить процесс (PATH) — ядро файловую
    /// систему не трогает. Повторные вызовы ничего не делают.
    /// </summary>
    public static bool Initialize(string? pythonDllPath)
    {
        lock (Gate)
        {
            if (_attempted)
            {
                return Available;
            }

            _attempted = true;
            try
            {
                // Детерминизм программ: порядок обхода множеств не зависит от запуска (тикет 09 § 6).
                Environment.SetEnvironmentVariable("PYTHONHASHSEED", "0");
                if (!string.IsNullOrWhiteSpace(pythonDllPath))
                {
                    Runtime.PythonDLL = pythonDllPath;
                }

                PythonEngine.Initialize();
                _engine = Py.CreateScope("kosmoboy_engine");
                _engine.Exec(ScriptBootstrap.Source);
                Available = true;
            }
            catch (Exception exception)
            {
                UnavailableReason =
                    "Интерпретатор Python не запустился: подсистема скриптов отключена. "
                    + exception.Message;
                Available = false;
            }

            return Available;
        }
    }

    /// <summary>Скоуп движкового кода (бридж, бюджет, песочница); только под GIL.</summary>
    internal static PyModule Engine
    {
        get
        {
            if (!Available || _engine is null)
            {
                throw new InvalidOperationException("Интерпретатор скриптов не инициализирован.");
            }

            return _engine;
        }
    }

    /// <summary>Шов для тестов пути «без интерпретатора»: запретить подсистему, не трогая Python.</summary>
    internal static void ForceUnavailableForTests(string reason)
    {
        lock (Gate)
        {
            if (_attempted && Available)
            {
                throw new InvalidOperationException("Нельзя запретить уже работающий интерпретатор.");
            }

            _attempted = true;
            Available = false;
            UnavailableReason = reason;
        }
    }

    /// <summary>
    /// Остановить интерпретатор перед концом процесса. Без явного Shutdown завершение
    /// процесса зависает на потоках pythonnet. Повторные Initialize после Shutdown
    /// не поддерживаются: подсистема остаётся отключённой.
    /// </summary>
    public static void Shutdown()
    {
        lock (Gate)
        {
            if (!Available)
            {
                return;
            }

            try
            {
                PythonEngine.Shutdown();
            }
            catch (PythonException)
            {
                // Интерпретатор уже в плохом состоянии — процесс всё равно завершается.
            }

            _engine = null;
            Available = false;
            UnavailableReason = "Интерпретатор Python остановлен: подсистема скриптов отключена.";
        }
    }
}
