using System.Diagnostics;
using KosmoBoy.Sim;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// [DEBUG-t74] Проба тикета 74: воспроизведение зависания «прожиг из интерфейса на солнечной
/// орбите при ×10⁵». Живой цикл интерфейса имитируется явным циклом AdvanceTo с целью
/// «дисплей + 1600 с» (16 мс кадр × 10⁵) и замером длительности каждого вызова.
/// Сценарии: одиночный прожиг, повторный прожиг с заменой посреди разворота, разные Δv.
/// Временный датчик — после диагноза удалить или переработать в регрессию.
/// </summary>
public class T74HangProbe
{
    private const double FrameGameSec = 1600.0; // 16 мс реального кадра × 10⁵
    private static readonly SideId Player = new("player");

    [Fact]
    public void Probe_InterfaceBurnAtWarp1e5_NoSlowFrames()
    {
        var slow = new List<string>();

        // Сценарий 1: одиночный прожиг из интерфейса.
        SlowFramesOfCase("single-burn", slow, world =>
        {
            var simulation = world;
            SandboxScenario.AdvanceThrough(simulation, 3600);
            simulation.Submit(ShipOrders.Burn(13000, atGameTimeSec: simulation.GameTimeSec));
            SandboxScenario.AdvanceThrough(simulation, 3600 + 60);
            for (var t = 3600.0 + 60; t < 20 * 86400.0; t += 86400.0)
            {
                SandboxScenario.AdvanceThrough(simulation, t);
            }

            return new List<(string What, Func<bool> Act)>
            {
                ("burn-2000-at-display", () =>
                {
                    simulation.Submit(ShipOrders.Burn(2000, atGameTimeSec: simulation.GameTimeSec));
                    return true;
                }),
            };
        });

        // Сценарий 2: двойной прожиг — второй заменяет первый посреди разворота.
        SlowFramesOfCase("double-burn-replace", slow, world =>
        {
            var simulation = world;
            SandboxScenario.AdvanceThrough(simulation, 3600);
            simulation.Submit(ShipOrders.Burn(13000, atGameTimeSec: simulation.GameTimeSec));
            SandboxScenario.AdvanceThrough(simulation, 3600 + 60);
            for (var t = 3600.0 + 60; t < 20 * 86400.0; t += 86400.0)
            {
                SandboxScenario.AdvanceThrough(simulation, t);
            }

            return new List<(string What, Func<bool> Act)>
            {
                ("burn-2000-prograde", () =>
                {
                    simulation.Submit(ShipOrders.Burn(2000, atGameTimeSec: simulation.GameTimeSec));
                    return true;
                }),
                ("burn-2000-retrograde-mid-turn", () =>
                {
                    simulation.Submit(ShipOrders.Burn(2000, atGameTimeSec: simulation.GameTimeSec, preset: "retrograde"));
                    return true;
                }),
            };
        });

        // Сценарий 3: серия прожигов во время крейсерского полёта на ×10⁵.
        SlowFramesOfCase("burn-series", slow, world =>
        {
            var simulation = world;
            SandboxScenario.AdvanceThrough(simulation, 3600);
            simulation.Submit(ShipOrders.Burn(13000, atGameTimeSec: simulation.GameTimeSec));
            SandboxScenario.AdvanceThrough(simulation, 3600 + 60);
            for (var t = 3600.0 + 60; t < 20 * 86400.0; t += 86400.0)
            {
                SandboxScenario.AdvanceThrough(simulation, t);
            }

            var acts = new List<(string What, Func<bool> Act)>();
            var presets = new[] { "prograde", "retrograde" };
            for (var index = 0; index < 10; index++)
            {
                var preset = presets[index % 2];
                var deltaV = 500.0 * (index + 1);
                acts.Add(($"burn-{preset}-{deltaV:0}", () =>
                {
                    simulation.Submit(ShipOrders.Burn(deltaV, atGameTimeSec: simulation.GameTimeSec, preset: preset));
                    return true;
                }));
            }

            return acts;
        });

        foreach (var line in slow)
        {
            Console.WriteLine(line);
        }

        Assert.True(slow.Count == 0, $"[DEBUG-t74] slow frames: {slow.Count}");
    }

    private static void SlowFramesOfCase(
        string name,
        List<string> sink,
        Func<Simulation, List<(string What, Func<bool> Act)>> actionsFactory)
    {
        var world = SandboxScenario.Load("ship-korvet");
        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        var actions = actionsFactory(simulation);
        var actionIndex = 0;

        Console.WriteLine($"[DEBUG-t74] case={name} start");
        for (var frame = 0; frame < 4000; frame++)
        {
            var stopwatch = Stopwatch.StartNew();
            var target = simulation.GameTimeSec + FrameGameSec;
            var result = simulation.AdvanceTo(target);
            stopwatch.Stop();
            var ms = stopwatch.Elapsed.TotalMilliseconds;
            if (ms > 1000)
            {
                var maneuver = simulation.Snapshot().Ships[0].State.Maneuver;
                var line =
                    $"[DEBUG-t74] SLOW case={name} frame={frame} ms={ms:0.0} steps={result.StepCount} stop={result.Reason} "
                    + $"t={simulation.GameTimeSec:0.0} phase={maneuver?.Phase.ToString() ?? "-"} remain={maneuver?.DeltaVRemainingMS ?? 0:0.0}";
                sink.Add(line);
                Console.WriteLine(line);
            }

            if (actionIndex < actions.Count && frame % 50 == 25)
            {
                var (what, act) = actions[actionIndex++];
                var submitStopwatch = Stopwatch.StartNew();
                act();
                submitStopwatch.Stop();
                var maneuver = simulation.Snapshot().Ships[0].State.Maneuver;
                Console.WriteLine(
                    $"[DEBUG-t74] case={name} {what} submit_ms={submitStopwatch.Elapsed.TotalMilliseconds:0.0} "
                    + $"t={simulation.GameTimeSec:0.0} phase={maneuver?.Phase.ToString() ?? "-"}");
            }
        }

        Console.WriteLine($"[DEBUG-t74] case={name} done t={simulation.GameTimeSec:0}");
    }
}
