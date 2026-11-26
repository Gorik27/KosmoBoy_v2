using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Автопилот разворота и прожиг: доворот с упреждением по времени разворота, расход RCS-топлива,
/// отсечка по Δv с остатком меньше минимального импульса шага, исчерпание ресурса.
/// </summary>
public sealed class AutopilotTests
{
    private static WorldDefinition KorvetWorld => SandboxScenario.Load("ship-korvet");

    [Fact]
    public void Autopilot_turns_before_the_burn_with_lead_and_spends_rcs()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        // Переключатель RCS включён: доворот крутит суммой и расходует RCS-топливо (тикет 69).
        simulation.Submit(ShipOrders.RcsToggle());
        var rcsBeforeKg = simulation.Snapshot().Ships[0].Performance.RcsPropellantKg;
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Burn(100, atGameTimeSec: 600));
        var result = simulation.AdvanceTo(700);

        Assert.Equal(AdvanceStop.Order, result.Reason);
        Assert.Equal(600, result.ReachedGameTimeSec, 6);

        // Прожиг начинается сразу после доворота (около 600 с): доводим мир почти до отсечки
        // (100 м/с — около 37 с прожига), затем доходим до Completed порциями.
        SandboxScenario.AdvanceThrough(simulation, 630);

        var events = simulation.DrainEvents();
        var turnStarted = Assert.Single(events, item => item.Kind == SimEventKind.AttitudeTurnStarted);
        var burnStarted = Assert.Single(events, item => item.Kind == SimEventKind.BurnStarted);

        // Упреждение при сумме гиродин + RCS: разворот на 2.26 рад занимает около 5.3 с.
        Assert.True(
            turnStarted.GameTimeSec <= 600 - 5,
            $"Разворот начался в {turnStarted.GameTimeSec:0.###} с — без упреждения к прожигу в 600 с.");
        Assert.InRange(burnStarted.GameTimeSec, 600, 601);

        var shipAtCutoff = simulation.Snapshot().Ships[0];
        for (var t = 640.0; t <= 700.0 && shipAtCutoff.State.Maneuver!.Phase != ManeuverPhase.Completed; t += 2.0)
        {
            SandboxScenario.AdvanceThrough(simulation, t);
            shipAtCutoff = simulation.Snapshot().Ships[0];
        }

        Assert.Equal(ManeuverPhase.Completed, shipAtCutoff.State.Maneuver!.Phase);
        // Тикет 89: прожиг prograde — это сопровождение ТЕКУЩЕГО направления планетоцентрической
        // скорости, а не застывшего DirectionRad из плана. Сравниваем на границе отсечки:
        // после Completed контур молчит и корпус свободно дрейфует.
        var velocityAngleRad = Math.Atan2(
            shipAtCutoff.RelativeState.VelocityMS.Y,
            shipAtCutoff.RelativeState.VelocityMS.X);
        Assert.True(
            Math.Abs(NormalizeAngle(shipAtCutoff.State.AngleRad - velocityAngleRad)) <= 0.01,
            "Корпус должен быть довёрнут к текущему направлению скорости.");
        Assert.True(
            shipAtCutoff.Performance.RcsPropellantKg < rcsBeforeKg,
            "Автопилот должен израсходовать RCS-топливо.");
    }

    [Fact]
    public void Immediate_burn_turns_first_and_burns_after_alignment()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.Submit(ShipOrders.RcsToggle());
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Burn(100));
        var result = SandboxScenario.AdvanceThrough(simulation, 300);

        Assert.Equal(AdvanceStop.ReachedTarget, result.Reason);

        var events = simulation.DrainEvents();
        var turnStarted = Assert.Single(events, item => item.Kind == SimEventKind.AttitudeTurnStarted);
        var burnStarted = Assert.Single(events, item => item.Kind == SimEventKind.BurnStarted);
        var burnCompleted = Assert.Single(events, item => item.Kind == SimEventKind.BurnCompleted);

        Assert.Equal(0, turnStarted.GameTimeSec, 6);
        Assert.True(burnStarted.GameTimeSec > turnStarted.GameTimeSec, "Прожиг должен начаться после доворота.");
        Assert.True(burnCompleted.GameTimeSec > burnStarted.GameTimeSec);
        Assert.DoesNotContain(events, item => item.Kind == SimEventKind.AutopilotLate);
        Assert.True(simulation.Snapshot().Ships[0].Performance.RcsPropellantKg < 5_000);
    }

    [Fact]
    public void Burn_cutoff_leaves_a_residual_below_the_minimum_step_impulse_and_warns()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        // 1000.5 вместо 1000.123 (тикет 79): доворот теперь завершается на ~2,85 с раньше,
        // выравнивание шагов прожига сместилось, и при 1000.123 последний шаг попадал точно
        // в кратность минимального импульса (остаток 0). Механика отсечки не менялась:
        // остаток 0.000671 м/с лежит ниже минимального импульса шага 0.002682 м/с.
        simulation.Submit(ShipOrders.Burn(1_000.5));
        SandboxScenario.AdvanceThrough(simulation, 1_500);

        var events = simulation.DrainEvents();
        var cutoff = Assert.Single(events, item => item.Kind == SimEventKind.BurnCutoffError);
        Assert.NotNull(cutoff.Message);
        Assert.Contains("Отсечка", cutoff.Message ?? string.Empty, StringComparison.Ordinal);

        var ship = simulation.Snapshot().Ships[0];
        Assert.Equal(ManeuverPhase.Completed, ship.State.Maneuver!.Phase);
        var residualMS = ship.State.Maneuver.DeltaVRemainingMS;
        var minimumImpulseMS = ship.Performance.FullThrustAccelerationMPerS2 * SimulationConfig.Default.MinimumStepSec;

        Assert.True(residualMS > 0, "Отсечка должна оставить ненулевой остаток, иначе не о чем предупреждать.");
        Assert.True(
            residualMS <= minimumImpulseMS,
            $"Остаток {residualMS:0.######e+0} м/с больше минимального импульса шага {minimumImpulseMS:0.######e+0} м/с.");
    }

    [Fact]
    public void Burn_exhausts_fuel_and_stops_the_run_with_a_resource_event()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Burn(20_000));
        var stops = SandboxScenario.AdvanceWithStops(simulation, 4_000);

        Assert.Contains(stops, stop => stop.Reason == AdvanceStop.Resource);

        var events = simulation.DrainEvents();
        Assert.Contains(events, item => item.Kind == SimEventKind.ResourceExhausted);

        var ship = simulation.Snapshot().Ships[0];
        Assert.Equal(0, ship.Performance.MainPropellantKg, 3);
        Assert.Equal(ManeuverPhase.Completed, ship.State.Maneuver!.Phase);
        Assert.True(ship.State.Maneuver.DeltaVRemainingMS > 0);
    }

    [Fact]
    public void Attitude_order_turns_the_hull_and_holds()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Attitude(Math.PI));
        SandboxScenario.AdvanceThrough(simulation, 200);

        var events = simulation.DrainEvents();
        Assert.Contains(events, item => item.Kind == SimEventKind.AttitudeTurnCompleted);
        Assert.DoesNotContain(events, item => item.Kind == SimEventKind.BurnStarted);

        var ship = simulation.Snapshot().Ships[0];
        Assert.Equal(ManeuverPhase.Holding, ship.State.Maneuver!.Phase);
        Assert.True(
            Math.Abs(NormalizeAngle(ship.State.AngleRad - Math.PI)) <= 0.01,
            $"Корпус должен быть довёрнут к π, а стоит на {ship.State.AngleRad:0.######} рад.");
        // Переключатель RCS по умолчанию выключен: доворот крутит гиродин и топлива не тратит.
        Assert.Equal(5_000, ship.Performance.RcsPropellantKg, 6);
    }

    private static double NormalizeAngle(double angleRad) => Math.IEEERemainder(angleRad, 2 * Math.PI);
}
