using KosmoBoy.Sim;

namespace KosmoBoy.Content;

/// <summary>
/// Загрузка сценария, карты, кораблей и модулей с диска. Файлы открывает клиент, а ядру достаются
/// уже разобранные данные. Карта ищется по идентификатору в папке <c>systems/</c> рядом с папкой
/// сценариев, корабли — в <c>ships/</c>, модули — в <c>modules/</c>:
/// <c>&lt;сценарий&gt;/../systems/&lt;id&gt;.json</c> и так далее. Одно правило для игры, консоли и тестов.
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

        var ships = new Dictionary<string, ShipDefinition>(StringComparer.Ordinal);
        foreach (var side in world.Sides)
        {
            if (side.ShipId is not { } shipId || ships.ContainsKey(shipId))
            {
                continue;
            }

            ships[shipId] = LoadShip(scenarioPath, shipId);
        }

        return world.WithSystem(system).WithShips(ships);
    }

    /// <summary>Загрузить корабль и все модули его загрузки.</summary>
    public static ShipDefinition LoadShip(string scenarioPath, string shipId)
    {
        ArgumentNullException.ThrowIfNull(scenarioPath);
        ArgumentNullException.ThrowIfNull(shipId);

        var shipPath = ShipPathFor(scenarioPath, shipId);
        if (!File.Exists(shipPath))
        {
            throw new ContentFormatException(
                $"Файл корабля «{shipId}» не найден: ожидался {shipPath}.");
        }

        ShipDefinition ship;
        using (var shipStream = File.OpenRead(shipPath))
        {
            ship = ShipDefinition.Parse(shipStream);
        }

        var modules = new Dictionary<string, ModuleDefinition>(StringComparer.Ordinal);
        foreach (var entry in ship.Loadout)
        {
            if (modules.ContainsKey(entry.ModuleId))
            {
                continue;
            }

            var modulePath = ModulePathFor(scenarioPath, entry.ModuleId);
            if (!File.Exists(modulePath))
            {
                throw new ContentFormatException(
                    $"Файл модуля «{entry.ModuleId}» для корабля «{shipId}» не найден: ожидался {modulePath}.");
            }

            using var moduleStream = File.OpenRead(modulePath);
            modules[entry.ModuleId] = ModuleDefinition.Parse(moduleStream);
        }

        return ship.WithModules(modules);
    }

    /// <summary>Путь к файлу карты по идентификатору; карта лежит рядом с папкой сценариев.</summary>
    public static string SystemPathFor(string scenarioPath, string systemId) =>
        ContentPathFor(scenarioPath, "systems", systemId);

    /// <summary>Путь к файлу корабля по идентификатору.</summary>
    public static string ShipPathFor(string scenarioPath, string shipId) =>
        ContentPathFor(scenarioPath, "ships", shipId);

    /// <summary>Путь к файлу модуля по идентификатору.</summary>
    public static string ModulePathFor(string scenarioPath, string moduleId) =>
        ContentPathFor(scenarioPath, "modules", moduleId);

    private static string ContentPathFor(string scenarioPath, string folder, string id)
    {
        ArgumentNullException.ThrowIfNull(scenarioPath);
        ArgumentNullException.ThrowIfNull(id);

        var directory = Path.GetDirectoryName(Path.GetFullPath(scenarioPath)) ?? Directory.GetCurrentDirectory();
        return Path.GetFullPath(Path.Combine(directory, "..", folder, id + ".json"));
    }
}
