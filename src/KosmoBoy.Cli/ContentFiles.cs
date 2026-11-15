using KosmoBoy.Sim;

namespace KosmoBoy.Cli;

/// <summary>
/// Загрузка сценария и карты с диска. Файлы открывает клиент, а ядру достаются уже разобранные данные.
/// Карта ищется по идентификатору в папке <c>systems/</c> рядом с папкой сценариев:
/// <c>&lt;сценарий&gt;/../systems/&lt;id&gt;.json</c>. Одно правило для игры, консоли и тестов.
/// </summary>
public static class ContentFiles
{
    public static WorldDefinition LoadScenario(string scenarioPath)
    {
        ArgumentNullException.ThrowIfNull(scenarioPath);

        WorldDefinition world;
        using (var scenarioStream = File.OpenRead(scenarioPath))
        {
            world = WorldDefinition.Parse(scenarioStream);
        }

        var systemPath = SystemPathFor(scenarioPath, world.SystemId);
        if (!File.Exists(systemPath))
        {
            throw new ContentFormatException(
                $"Файл карты «{world.SystemId}» не найден: ожидался {systemPath}.");
        }

        StarSystemDefinition system;
        using (var systemStream = File.OpenRead(systemPath))
        {
            system = StarSystemDefinition.Parse(systemStream);
        }

        return world.WithSystem(system);
    }

    /// <summary>Путь к файлу карты по идентификатору; карта лежит рядом с папкой сценариев.</summary>
    public static string SystemPathFor(string scenarioPath, string systemId)
    {
        ArgumentNullException.ThrowIfNull(scenarioPath);
        ArgumentNullException.ThrowIfNull(systemId);

        var directory = Path.GetDirectoryName(Path.GetFullPath(scenarioPath)) ?? Directory.GetCurrentDirectory();
        return Path.GetFullPath(Path.Combine(directory, "..", "systems", systemId + ".json"));
    }
}
