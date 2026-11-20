using System.Text.Json.Nodes;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Ручное управление через фасад (тикет 48, спека §7 и тест T26): приказы rotate, set_throttle
/// и engine_toggle меняют угловую скорость, тягу и расход RCS как обычные приказы; автогашение
/// доводит ω до 0; ручной rotate снимает заказанный доворот, заказанный прожиг стартует
/// по наведению носа — в том числе вручную.
/// </summary>
public sealed class ManualControlTests
{
    private static WorldDefinition KorvetWorld => SandboxScenario.Load("ship-korvet");

    [Fact]
    public void Rotate_applies_full_torque_and_damping_stops_the_spin()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var rcsBeforeKg = simulation.Snapshot().Ships[0].Performance.RcsPropellantKg;
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Rotate(1));
        var applied = simulation.DrainEvents();
        Assert.Contains(applied, item => item.Kind == SimEventKind.OrderApplied && item.OrderKind == OrderKind.Rotate);

        SandboxScenario.AdvanceThrough(simulation, 10);

        var spinning = simulation.Snapshot().Ships[0];
        Assert.True(
            spinning.State.AngularVelocityRadPerSec > 0.01,
            $"Полный момент должен раскрутить корпус, ω = {spinning.State.AngularVelocityRadPerSec:0.###} рад/с.");
        Assert.Equal(1, spinning.State.Manual!.TorqueCommand);
        Assert.True(
            spinning.Performance.RcsPropellantKg < rcsBeforeKg,
            "Ручной поворот должен тратить RCS-топливо по правилу тикета 18.");

        var rcsBeforeDampingKg = spinning.Performance.RcsPropellantKg;
        simulation.Submit(ShipOrders.Rotate(0));
        SandboxScenario.AdvanceThrough(simulation, 120);

        var settled = simulation.Snapshot().Ships[0];
        Assert.True(
            Math.Abs(settled.State.AngularVelocityRadPerSec) <= 1e-4,
            $"Автогашение должно довести ω до нуля, ω = {settled.State.AngularVelocityRadPerSec} рад/с.");
        Assert.False(settled.State.Manual!.Damping);

        var rcsAfterSettleKg = settled.Performance.RcsPropellantKg;
        Assert.True(rcsAfterSettleKg < rcsBeforeDampingKg + 1e-9);
        SandboxScenario.AdvanceThrough(simulation, 600);
        Assert.Equal(
            rcsAfterSettleKg,
            simulation.Snapshot().Ships[0].Performance.RcsPropellantKg,
            9);
    }

    [Fact]
    public void Throttle_ramps_smoothly_and_engine_toggle_switches_thrust()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.SetThrottle("up"));
        SandboxScenario.AdvanceThrough(simulation, 1);

        var manual = simulation.Snapshot().Ships[0].State.Manual!;
        Assert.True(
            manual.Throttle > 0.2 && manual.Throttle < 0.8,
            $"За 1 с дроссель должен пройти около половины диапазона, дроссель = {manual.Throttle:0.###}.");
        Assert.Equal(1, manual.ThrottleTarget, 6);

        SandboxScenario.AdvanceThrough(simulation, 2);
        Assert.Equal(1, simulation.Snapshot().Ships[0].State.Manual!.Throttle, 6);

        simulation.Submit(ShipOrders.EngineToggle());
        SandboxScenario.AdvanceThrough(simulation, 2.5);

        var burning = simulation.Snapshot().Ships[0];
        Assert.Equal(burning.Performance.ThrustN, burning.Performance.CurrentThrustN, 6);
        Assert.True(burning.Performance.MainPropellantKg < burning.Performance.MainPropellantCapacityKg);

        simulation.Submit(ShipOrders.EngineToggle());
        SandboxScenario.AdvanceThrough(simulation, 3);
        Assert.Equal(0, simulation.Snapshot().Ships[0].Performance.CurrentThrustN, 6);
    }

    [Fact]
    public void Manual_rotate_cancels_the_ordered_attitude_turn()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Attitude(1.0));
        SandboxScenario.AdvanceThrough(simulation, 60);
        Assert.Equal(ManeuverKind.Attitude, simulation.Snapshot().Ships[0].State.Maneuver!.Kind);

        simulation.Submit(ShipOrders.Rotate(1));
        var submitEvents = simulation.DrainEvents();
        SandboxScenario.AdvanceThrough(simulation, 60.5);
        var appliedEvents = simulation.DrainEvents();
        Assert.True(
            submitEvents.Concat(appliedEvents).Any(item => item.Kind == SimEventKind.OrderApplied && item.OrderKind == OrderKind.Rotate),
            "Приказ rotate должен примениться: " + string.Join("; ", submitEvents.Concat(appliedEvents).Select(item => $"{item.Kind}/{item.OrderKind}")));
        var ship = simulation.Snapshot().Ships[0];
        Assert.Null(ship.State.Maneuver);
        Assert.Equal(1, ship.State.Manual!.TorqueCommand);
    }

    [Fact]
    public void Ordered_burn_starts_once_the_nose_is_aligned_manually()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        const double directionRad = 0.5;
        simulation.Submit(ShipOrders.BurnToDirection(100, directionRad, atGameTimeSec: 600));

        // Мини-пилот теста: подаёт rotate, пока нос не довёрнут вручную, затем отпускает —
        // автогашение ставит ω = 0, и заказанный прожиг стартует по ручному наведению.
        var lastTorque = int.MinValue;
        while (true)
        {
            var ship = simulation.Snapshot().Ships[0];
            var errorRad = NormalizeAngle(directionRad - ship.State.AngleRad);
            // Как живой пилот: полный момент на доворот, в зоне допуска — отпустить клавишу;
            // релейное автогашение доводит ω точно до нуля без дрожи вокруг оси.
            var torque = Math.Abs(errorRad) > 0.02 ? Math.Sign(errorRad) : 0;

            if (torque != lastTorque)
            {
                simulation.Submit(ShipOrders.Rotate(torque));
                lastTorque = torque;
            }

            var nextTimeSec = Math.Min(simulation.GameTimeSec + 0.5, 620);
            var stop = simulation.AdvanceTo(nextTimeSec);
            var events = simulation.DrainEvents();
            if (events.Any(item => item.Kind == SimEventKind.BurnStarted))
            {
                var started = events.Single(item => item.Kind == SimEventKind.BurnStarted);
                Assert.True(started.GameTimeSec >= 600 - 1, $"Прожиг начался раньше срока: {started.GameTimeSec:0.###} с.");
                break;
            }

            Assert.NotEqual(AdvanceStop.BattleEnded, stop.Reason);
            if (simulation.GameTimeSec >= 620)
            {
                var stuck = simulation.Snapshot().Ships[0];
                Assert.Fail(
                    "Прожиг не начался к сроку: ручное наведение не запустило заказанный прожиг. " +
                    $"t={simulation.GameTimeSec:0.##}, angle={stuck.State.AngleRad:0.####}, ω={stuck.State.AngularVelocityRadPerSec:0.####}, " +
                    $"maneuver={(stuck.State.Maneuver is null ? "null" : $"{stuck.State.Maneuver.Kind}/{stuck.State.Maneuver.Phase}")}, " +
                    $"manual={(stuck.State.Manual is null ? "null" : $"τ={stuck.State.Manual.TorqueCommand}, damp={stuck.State.Manual.Damping}")}");
            }
        }

        var final = simulation.Snapshot().Ships[0];
        Assert.True(
            Math.Abs(NormalizeAngle(directionRad - final.State.AngleRad)) <= 0.01,
            "К моменту прожига нос должен быть наведён на цель.");
    }

    private static double NormalizeAngle(double angleRad) => Math.IEEERemainder(angleRad, 2 * Math.PI);

    [Fact]
    public void Manual_control_drops_the_warp_ceiling_to_one_until_it_goes_idle()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var idle = simulation.WarpStatus(ShipOrders.Player);
        Assert.Equal(WarpCeilingReason.Transit, idle.Reason);
        Assert.True(idle.Ceiling > 1);

        simulation.Submit(ShipOrders.Rotate(1));
        var active = simulation.WarpStatus(ShipOrders.Player);
        Assert.Equal(WarpCeilingReason.ManualControl, active.Reason);
        Assert.Equal(1, active.Ceiling);

        simulation.Submit(ShipOrders.Rotate(0));
        SandboxScenario.AdvanceThrough(simulation, 120);

        var settled = simulation.WarpStatus(ShipOrders.Player);
        Assert.NotEqual(WarpCeilingReason.ManualControl, settled.Reason);
        Assert.True(settled.Ceiling > 1);
    }

    [Fact]
    public void Manual_orders_are_logged_and_replay_to_the_same_state()
    {
        // Прогон A: сценарий ручных приказов, аргументы каждого приказа сохраняются как JSON.
        var original = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        original.DrainEvents();
        var script = new (OrderKind Kind, JsonObject Arguments)[]
        {
            (OrderKind.Rotate, new JsonObject { ["torque"] = 1 }),
            (OrderKind.SetThrottle, new JsonObject { ["direction"] = "up" }),
            (OrderKind.EngineToggle, []),
        };
        var timeSec = 0.0;
        foreach (var (kind, arguments) in script)
        {
            original.Submit(new Order { Kind = kind, Side = ShipOrders.Player, Arguments = (JsonObject?)arguments.DeepClone() });
            timeSec += 2;
            SandboxScenario.AdvanceThrough(original, timeSec);
        }

        SandboxScenario.AdvanceThrough(original, timeSec + 20);

        // Лог прогона: все три ручных приказа видны как OrderApplied.
        var applied = original.Report().Timeline.Where(item => item.Kind == SimEventKind.OrderApplied).ToList();
        foreach (var (kind, _) in script)
        {
            Assert.Contains(applied, item => item.OrderKind == kind);
        }
        Assert.All(applied.Where(item => script.Any(s => s.Kind == item.OrderKind)), item => Assert.NotNull(item.Message));

        // Прогон B: те же приказы восстанавливаются из записанных аргументов (JSON) и повторяются.
        var replay = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        replay.DrainEvents();
        var replayTimeSec = 0.0;
        foreach (var (kind, arguments) in script)
        {
            replay.Submit(new Order { Kind = kind, Side = ShipOrders.Player, Arguments = (JsonObject?)arguments.DeepClone() });
            replayTimeSec += 2;
            SandboxScenario.AdvanceThrough(replay, replayTimeSec);
        }

        SandboxScenario.AdvanceThrough(replay, replayTimeSec + 20);

        var a = original.Snapshot().Ships[0];
        var b = replay.Snapshot().Ships[0];
        Assert.Equal(a.State.AngleRad, b.State.AngleRad, 9);
        Assert.Equal(a.State.AngularVelocityRadPerSec, b.State.AngularVelocityRadPerSec, 9);
        Assert.Equal(a.State.Manual!.Throttle, b.State.Manual!.Throttle, 9);
        Assert.Equal(a.State.Manual.EngineOn, b.State.Manual.EngineOn);
        Assert.Equal(a.Performance.RcsPropellantKg, b.Performance.RcsPropellantKg, 9);
        Assert.Equal(a.Performance.MainPropellantKg, b.Performance.MainPropellantKg, 9);
    }
}
