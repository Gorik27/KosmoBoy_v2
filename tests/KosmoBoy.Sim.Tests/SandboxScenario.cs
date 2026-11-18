using KosmoBoy.Cli;
using KosmoBoy.Content;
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

    /// <summary>Прогон до указанного времени через единственный шов. Лимита времени сценария больше нет: <c>until</c> обязателен.</summary>
    public static BattleReport Run(WorldDefinition world, double until, ulong seed = Seed)
    {
        var simulation = Simulation.Create(world, seed);
        AdvanceThrough(simulation, until);
        return simulation.Report();
    }

    /// <summary>
    /// Продвинуть мир до времени, переживая досрочные остановки: приказ, ресурс, конец боя.
    /// Клиент фасада обязан вызывать <c>AdvanceTo</c> снова, пока время не достигнет цели.
    /// </summary>
    public static AdvanceResult AdvanceThrough(Simulation simulation, double untilSec)
    {
        ArgumentNullException.ThrowIfNull(simulation);

        for (var guard = 0; guard < 1_000_000; guard++)
        {
            var result = simulation.AdvanceTo(untilSec);
            if (result.Reason is AdvanceStop.ReachedTarget or AdvanceStop.BattleEnded
                || result.ReachedGameTimeSec >= untilSec - 1e-9)
            {
                return result;
            }
        }

        throw new InvalidOperationException("Прогон не продвигается: остановки повторяются на одном времени.");
    }

    /// <summary>Моменты и причины всех остановок на пути до указанного времени.</summary>
    public static IReadOnlyList<AdvanceResult> AdvanceWithStops(Simulation simulation, double untilSec)
    {
        var results = new List<AdvanceResult>();
        for (var guard = 0; guard < 1_000_000; guard++)
        {
            var result = simulation.AdvanceTo(untilSec);
            results.Add(result);
            if (result.Reason is AdvanceStop.ReachedTarget or AdvanceStop.BattleEnded
                || result.ReachedGameTimeSec >= untilSec - 1e-9)
            {
                return results;
            }
        }

        throw new InvalidOperationException("Прогон не продвигается: остановки повторяются на одном времени.");
    }
}
