using KosmoBoy.Cli;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>Сценарий песочницы из контента — тот же файл, что запускает консоль.</summary>
internal static class SandboxScenario
{
    public const ulong Seed = CliRunner.DefaultSeed;

    public static string FilePath => Path.Combine(AppContext.BaseDirectory, "content", "scenarios", "sandbox-default.json");

    public static string InvalidFilePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "invalid-scenario.json");

    public static WorldDefinition Load() => WorldDefinition.Parse(File.ReadAllText(FilePath));

    /// <summary>Прогон до конца сценария (или до указанного времени) через единственный шов.</summary>
    public static BattleReport Run(WorldDefinition world, double? until = null, ulong seed = Seed)
    {
        var simulation = Simulation.Create(world, seed);
        simulation.AdvanceTo(until ?? world.TimeLimitSeconds);
        return simulation.Report();
    }
}
