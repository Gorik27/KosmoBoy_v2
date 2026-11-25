using KosmoBoy.Sim;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// [DEBUG-t78] Прицельный щуп тикета 78: воспроизведение «доворот не завершается» тонким
/// перебором направления при фиксированной ошибке разворота ~2,57 рад (дворот ~9 с, как в
/// логе зависания). Импульс реле за квант 0,1 с — α·h = 0,0154 рад/с, на два порядка шире
/// ω-мёртвой зоны 1e-4 рад/с; окно точной посадки тикета 69 на замкнутой орбите реле
/// не достигается. Временный датчик — после диагноза переработать в регрессию или удалить.
/// </summary>
public class T78TurnCycleFineProbe
{
    [Fact]
    public void Sweep_FixedDirectionTurns_TurnAlwaysCompletes()
    {
        var stuck = new List<string>();
        var logPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            ".scratch", "logs-t78", "sweep-fine.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);

        for (var fraction = 0.0; fraction <= 0.2; fraction += 1e-4)
        {
            var world = SandboxScenario.Load("ship-korvet");
            var simulation = Simulation.Create(world, SandboxScenario.Seed);
            var startAngle = simulation.Snapshot().Ships[0].State.AngleRad;
            var direction = startAngle + 2.57 + fraction;
            simulation.Submit(ShipOrders.BurnToDirection(100, direction, atGameTimeSec: 3600));
            SandboxScenario.AdvanceThrough(simulation, 3600 + 600);

            var maneuver = simulation.Snapshot().Ships[0].State.Maneuver;
            File.AppendAllText(logPath, $"done dir={direction:0.################}\n");
            if (maneuver is { Phase: ManeuverPhase.Waiting or ManeuverPhase.Turning })
            {
                var ship = simulation.Snapshot().Ships[0].State;
                var line =
                    $"[DEBUG-t78] STUCK dir={direction:0.################} t={simulation.GameTimeSec:0} "
                    + $"phase={maneuver.Phase} angle={ship.AngleRad:0.################} "
                    + $"omega={ship.AngularVelocityRadPerSec:E8}";
                stuck.Add(line);
                File.AppendAllText(logPath, line + "\n");
            }
        }

        Assert.True(stuck.Count == 0, $"[DEBUG-t78] stuck turns: {stuck.Count}: {string.Join("; ", stuck.Take(5))}");
    }
}
