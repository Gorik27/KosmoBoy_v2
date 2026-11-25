using System.Globalization;

namespace KosmoBoy.Scripts;

/// <summary>Итог поиска интерпретатора: путь к DLL CPython или причина отказа.</summary>
public readonly record struct PythonLocatorResult(string? DllPath, string? Error)
{
    /// <summary>Путь найден (возможно, null — на Linux pythonnet ищет интерпретатор сам).</summary>
    public bool Ok => Error is null;
}

/// <summary>
/// Поиск установленного интерпретатора Python для хоста скриптов (тикет 31). Порядок: явный
/// путь клиента, переменная окружения KOSMOBOY_PYTHON_DLL, затем — только на Windows —
/// стандартные каталоги установки (PATH, каталоги Python.org, Anaconda/Miniconda) в поисках
/// python.exe с его DLL. Ядро файловую систему не трогает: файл находит и открывает клиент.
/// </summary>
public static class PythonLocator
{
    public const string EnvironmentVariable = "KOSMOBOY_PYTHON_DLL";

    public static PythonLocatorResult Locate(string? explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return Validate(explicitPath);
        }

        var fromEnvironment = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return Validate(fromEnvironment);
        }

        if (!OperatingSystem.IsWindows())
        {
            // На Linux pythonnet сам находит libpython через загруженный интерпретатор
            // или стандартные имена; подсистему отключит явная ошибка, если не найдёт.
            return new PythonLocatorResult(null, null);
        }

        foreach (var directory in CandidateDirectories())
        {
            var dll = FindCpythonDll(directory);
            if (dll is not null)
            {
                return new PythonLocatorResult(dll, null);
            }
        }

        return new PythonLocatorResult(
            null,
            "Интерпретатор Python не найден: подсистема скриптов отключена. "
            + "Укажите путь к python3xx.dll ключом --python или переменной KOSMOBOY_PYTHON_DLL.");
    }

    private static PythonLocatorResult Validate(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            return new PythonLocatorResult(
                null,
                $"Интерпретатор Python не найден: файла нет по пути «{fullPath}».");
        }

        return new PythonLocatorResult(fullPath, null);
    }

    /// <summary>
    /// Поставить каталог интерпретатора в начало PATH процесса: pythonnet ищет зависимости
    /// DLL интерпретатора по PATH, и без этого загрузка падает (тикет 09, разведка).
    /// </summary>
    public static void EnsureInterpreterDirectoryOnPath(string dllPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(dllPath));
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        var currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var firstEntry = currentPath
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault();
        if (string.Equals(firstEntry, directory, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Environment.SetEnvironmentVariable("PATH", directory + Path.PathSeparator + currentPath);
    }

    private static IEnumerable<string> CandidateDirectories()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in DirectoryPathsFromPathVariable()
                     .Concat(WindowsInstallerRoots()))
        {
            if (seen.Add(directory))
            {
                yield return directory;
            }
        }
    }

    private static IEnumerable<string> DirectoryPathsFromPathVariable()
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path))
        {
            yield break;
        }

        foreach (var directory in path.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            yield return directory;
        }
    }

    private static IEnumerable<string> WindowsInstallerRoots()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        var roots = new[]
        {
            // Python.org: %LocalAppData%\Programs\Python\Python311 и друзья.
            Path.Combine(localAppData, "Programs", "Python"),
            // Anaconda/Miniconda: общая и пользовательская установки.
            Path.Combine(programData, "anaconda3"),
            Path.Combine(userProfile, "anaconda3"),
            Path.Combine(userProfile, "miniconda3"),
            Path.Combine(programFiles, "anaconda3"),
            // Наследие старых установок.
            Path.Combine("C:\\", "Python311"),
            Path.Combine("C:\\", "Python312"),
            Path.Combine("C:\\", "Python313"),
        };

        return roots.SelectMany(ExpandPythonRoot);
    }

    /// <summary>Корень установки → каталоги с python.exe: сам корень и его подкаталоги Python*.</summary>
    private static IEnumerable<string> ExpandPythonRoot(string root)
    {
        if (!Directory.Exists(root))
        {
            yield break;
        }

        yield return root;
        foreach (var directory in Directory.EnumerateDirectories(root, "Python*"))
        {
            yield return directory;
        }
    }

    /// <summary>Найти DLL CPython рядом с python.exe (или в родителе — для venv).</summary>
    private static string? FindCpythonDll(string directory)
    {
        var hasInterpreter = File.Exists(Path.Combine(directory, "python.exe"))
                             || File.Exists(Path.Combine(directory, "pythonw.exe"));
        if (!hasInterpreter)
        {
            return null;
        }

        var dll = NewestCpythonDll(directory) ?? NewestCpythonDll(Directory.GetParent(directory)?.FullName);
        return dll;
    }

    private static string? NewestCpythonDll(string? directory)
    {
        if (directory is null || !Directory.Exists(directory))
        {
            return null;
        }

        string? best = null;
        var bestMinor = -1;
        foreach (var file in Directory.EnumerateFiles(directory, "python3*.dll"))
        {
            // python311.dll → 11; Version.Parse одну компоненту не читает, поэтому целое.
            var digits = Path.GetFileName(file)["python".Length..].TrimEnd(".dll".ToCharArray());
            if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
            {
                continue;
            }

            if (minor > bestMinor)
            {
                bestMinor = minor;
                best = file;
            }
        }

        return best;
    }
}
