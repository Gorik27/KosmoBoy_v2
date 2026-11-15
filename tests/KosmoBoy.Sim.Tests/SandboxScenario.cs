using KosmoBoy.Cli;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Сценарии и карты из контента — те же файлы, что запускает консоль.
/// Тест не собирает мир руками: он читает данные через тот же загрузчик, что и игра.
/// </summary>
internal static class SandboxScenario
{
    public const ulong Seed = CliRunner.DefaultSeed;

    public static string ContentRoot => Path.Combine(AppContext.BaseDirectory, "content");

    public static string FilePath => Path.Combine(ContentRoot, "scenarios", "sandbox-default.json");

    public static string InvalidFilePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "invalid-scenario.json");

    public static WorldDefinition Load() => ContentFiles.LoadScenario(FilePath);

    /// <summary>Сценарий из контента по идентификатору файла.</summary>
    public static WorldDefinition Load(string scenarioId) =>
        ContentFiles.LoadScenario(Path.Combine(ContentRoot, "scenarios", scenarioId + ".json"));

    /// <summary>Карта из контента по идентификатору файла.</summary>
    public static StarSystemDefinition LoadSystem(string systemId) =>
        StarSystemDefinition.Parse(File.ReadAllText(Path.Combine(ContentRoot, "systems", systemId + ".json")));

    /// <summary>Прогон до конца сценария (или до указанного времени) через единственный шов.</summary>
    public static BattleReport Run(WorldDefinition world, double? until = null, ulong seed = Seed)
    {
        var simulation = Simulation.Create(world, seed);
        simulation.AdvanceTo(until ?? world.TimeLimitSeconds);
        return simulation.Report();
    }
}
