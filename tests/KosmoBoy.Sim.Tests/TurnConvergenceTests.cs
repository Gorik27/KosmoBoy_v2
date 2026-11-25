using KosmoBoy.Sim;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Регрессия тикета 79: доворот маневра обязан сходиться. Реле автопилота с квантом 0,1 с и
/// слабым активатором (гиродин один, α ≈ 0,154 рад/с²) до фикса ходил дискретным предельным
/// циклом вокруг цели: фаза Turning не завершалась, шаг мира зажимался квантом автопилота
/// (диагноз — тикет 78). Фикс — точное прибытие: чанк режется моментом начала торможения
/// (пересечение кривой |e| = ω²/2α) и моментом остановки в цели (ω/α), хвост чанка — выбегом.
/// </summary>
public class TurnConvergenceTests
{
    /// <summary>Детерминированный повтор тикета 78: ловушка на направлении 2.7074 рад.</summary>
    [Fact]
    public void Trap_direction_turn_leaves_Turning_within_600_seconds()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.BurnToDirection(100, directionRad: 2.7074, atGameTimeSec: 3600));

        SandboxScenario.AdvanceThrough(simulation, 3600 + 600);

        var ship = simulation.Snapshot().Ships[0];
        var maneuver = ship.State.Maneuver;
        Assert.True(
            maneuver is { Phase: ManeuverPhase.Burning or ManeuverPhase.Completed },
            "Маневр обязан покинуть фазу Turning (довернуться) за 600 с игры, а застрял: "
            + $"phase={maneuver?.Phase}, angle={ship.State.AngleRad:0.################}, "
            + $"omega={ship.State.AngularVelocityRadPerSec:E8}");
    }

    /// <summary>
    /// Тонкий перебор направлений щупа тикета 78 (2000 направлений в окне 2,57–2,77 рад):
    /// ни одного застревания в фазе Turning.
    /// </summary>
    [Fact]
    public void Fine_direction_sweep_turns_always_complete()
    {
        var stuck = new List<string>();

        for (var fraction = 0.0; fraction <= 0.2; fraction += 1e-4)
        {
            var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
            var startAngle = simulation.Snapshot().Ships[0].State.AngleRad;
            var direction = startAngle + 2.57 + fraction;
            simulation.Submit(ShipOrders.BurnToDirection(100, direction, atGameTimeSec: 3600));
            SandboxScenario.AdvanceThrough(simulation, 3600 + 600);

            var ship = simulation.Snapshot().Ships[0];
            if (ship.State.Maneuver is { Phase: ManeuverPhase.Waiting or ManeuverPhase.Turning })
            {
                stuck.Add(
                    $"STUCK dir={direction:0.################} t={simulation.GameTimeSec:0} "
                    + $"phase={ship.State.Maneuver.Phase} angle={ship.State.AngleRad:0.################} "
                    + $"omega={ship.State.AngularVelocityRadPerSec:E8}");
            }
        }

        Assert.True(stuck.Count == 0, $"Застрявших доворотов: {stuck.Count}: {string.Join("; ", stuck.Take(5))}");
    }
}
