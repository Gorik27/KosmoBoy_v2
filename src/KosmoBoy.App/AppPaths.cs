namespace KosmoBoy.App;

/// <summary>
/// Где искать контент и файлы настроек. Поставка портативная: рядом с <c>.exe</c> лежат
/// <c>scenarios/</c>, <c>systems/</c>, <c>ships/</c>, <c>modules/</c> и <c>ui/</c>.
/// В дереве исходников те же файлы лежат в <c>content/</c>, поэтому разработка идёт без копирования.
/// </summary>
internal static class AppPaths
{
    public static string BaseDirectory => AppContext.BaseDirectory;

    /// <summary>Сценарий по умолчанию для запуска без аргументов.</summary>
    public const string DefaultScenario = "ship-korvet";

    public static string? FindScenario(IReadOnlyList<string> args)
    {
        // Первый аргумент, не являющийся ключом, — путь к сценарию; ключи вроде --ironman
        // могут стоять и до него.
        var explicitArgument = args.FirstOrDefault(
            argument => !string.IsNullOrWhiteSpace(argument)
                        && !argument.StartsWith("--", StringComparison.Ordinal));
        if (explicitArgument is not null)
        {
            var explicitPath = Path.GetFullPath(explicitArgument);
            return File.Exists(explicitPath) ? explicitPath : null;
        }

        foreach (var root in CandidateRoots())
        {
            var path = Path.Combine(root, "scenarios", DefaultScenario + ".json");
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Путь по умолчанию для записи файла настроек интерфейса: <c>ui/&lt;name&gt;</c> рядом с .exe.</summary>
    public static string DefaultUiFile(string name) => Path.Combine(BaseDirectory, "ui", name);

    /// <summary>Файл настроек интерфейса: <c>ui/&lt;name&gt;</c> рядом с поставкой или в <c>content/ui</c>.</summary>
    public static string? FindUiFile(string name)
    {
        foreach (var root in CandidateRoots())
        {
            var path = Path.Combine(root, "ui", name);
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static IEnumerable<string> CandidateRoots()
    {
        yield return BaseDirectory;

        var current = new DirectoryInfo(Environment.CurrentDirectory);
        for (var depth = 0; current is not null && depth < 4; depth++, current = current.Parent)
        {
            yield return current.FullName;
            yield return Path.Combine(current.FullName, "content");
        }
    }
}
