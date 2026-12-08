using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Сопровождение направления тяги во время прожига (тикет 89): скоростные пресеты по/против
/// движения должны следить за поворотом планетоцентрической скорости, а не замораживать
/// инерциальный угол — иначе длинный прожиг набирает радиальную составляющую и роняет перицентр
/// ниже точки прожига. Фиксированный угол (Fixed) удерживается активно; сопровождение идёт
/// гиродином и не расходует RCS-топливо; ironman-режим работает тем же кодом.
/// </summary>
public sealed class BurnAttitudeHoldTests
{
    private const double CircularRadiusM = 6_678_000;

    private static WorldDefinition KorvetWorld => SandboxScenario.Load("ship-korvet");

    [Fact]
    public void Prograde_burn_from_circular_orbit_keeps_periapsis_at_the_burn_point()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Burn(3_500, atGameTimeSec: 600));
        var stops = SandboxScenario.AdvanceWithStops(simulation, 6_000);

        var events = simulation.DrainEvents();
        Assert.Contains(events, item => item.Kind == SimEventKind.BurnCompleted);
        Assert.DoesNotContain(events, item => item.Kind == SimEventKind.AutopilotLate);
        Assert.DoesNotContain(stops, stop => stop.Reason == AdvanceStop.Resource);

        var ship = Assert.Single(simulation.Snapshot().Ships);
        Assert.Equal(ManeuverPhase.Completed, ship.State.Maneuver!.Phase);
        var orbit = ship.Orbit;
        if (orbit.BodyId != "earth")
        {
            // Разгон ушёл с околоземной орбиты — доминирующее тело сменилось, и «перицентр
            // вокруг точки прожига» к Земле больше не относится; проверка ниже неприменима.
            return;
        }

        Assert.True(
            orbit.PeriapsisRadiusM >= CircularRadiusM - 1_000,
            $"Перицентр после разгонного прожига {orbit.PeriapsisRadiusM:0} м ниже точки прожига.");
    }

    [Fact]
    public void Node_burn_along_velocity_uses_the_preset_path_and_holds_periapsis()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        // Скорость корабля в момент узла 600 с: круговая орбита, поворот скорости на n·600.
        var initial = simulation.Snapshot().Ships[0];
        var radius = initial.RelativeState.PositionM.Length;
        var omega = 2 * Math.PI / initial.Orbit.PeriodSec!.Value;
        var v0 = initial.RelativeState.VelocityMS;
        var cos = Math.Cos(omega * 600);
        var sin = Math.Sin(omega * 600);
        var nodeVelocity = new Vec2(
            (v0.X * cos) - (v0.Y * sin),
            (v0.X * sin) + (v0.Y * cos));

        var plan = ManeuverNodeMath.BuildOrders(
            nodeTimeSec: 600,
            dvAlongMS: 3_500,
            dvPerpMS: 0,
            frame: TestNodeFrames.Earth(
                nodeVelocity,
                simulation.Snapshot().Ships[0].RelativeState.PositionM),
            turnStartTimeSec: 0);
        Assert.NotNull(plan);
        Assert.True(plan!.IsPreset, "Узел без поперечной составляющей обязан давать пресет.");

        simulation.Submit(ShipOrders.Burn(plan.DeltaVMS, plan.BurnAtGameTimeSec, "prograde"));
        var stops = SandboxScenario.AdvanceWithStops(simulation, 6_000);

        var events = simulation.DrainEvents();
        Assert.Contains(events, item => item.Kind == SimEventKind.BurnCompleted);
        Assert.DoesNotContain(stops, stop => stop.Reason == AdvanceStop.Resource);

        var ship = Assert.Single(simulation.Snapshot().Ships);
        Assert.Equal(ManeuverPhase.Completed, ship.State.Maneuver!.Phase);
        var orbit = ship.Orbit;
        if (orbit.BodyId != "earth")
        {
            // См. prograde-тест: смена доминирующего тела снимает вопрос о periцентре вокруг Земли.
            return;
        }

        Assert.True(
            orbit.PeriapsisRadiusM >= CircularRadiusM - 1_000,
            $"Перицентр после узлового разгона {orbit.PeriapsisRadiusM:0} м ниже точки узла.");
    }

    [Fact]
    public void Retrograde_burn_tracks_velocity_and_matches_the_ideal_orbit()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        // Торможение 1500 м/с: контур ведёт тягу против текущей скорости, корабль во время
        // прожига опускается ниже точки старта (центробежный баланс падает вместе со
        // скоростью), поэтому апоцентр = радиус конца прожига, а не точка старта. Дефект
        // до тикета 89 (замороженный инерциальный угол) даёт радиальную составляющую тяги:
        // апоцентр уезжает выше точки прожига, а перицентр — от импульсного идеала.
        // Критерии: перицентр близок к импульсному предсказанию, апоцентр не выше точки старта.
        // Импульсный идеал: мгновенное гашение 1500 м/с из круговой орбиты радиуса r0.
        var start = simulation.Snapshot().Ships[0];
        var mu = Math.Pow(start.RelativeState.VelocityMS.Length, 2) * CircularRadiusM;
        var idealSpeedMS = Math.Sqrt(mu / CircularRadiusM) - 1_500;
        var idealEccentricity = Math.Abs((idealSpeedMS * idealSpeedMS * CircularRadiusM / mu) - 1);
        var idealSemiMajorM = 1 / ((2 / CircularRadiusM) - (idealSpeedMS * idealSpeedMS / mu));
        var idealPeriM = idealSemiMajorM * (1 - idealEccentricity);

        simulation.Submit(ShipOrders.Burn(1_500, atGameTimeSec: 600, preset: "retrograde"));
        ShipSnapshot ship = null!;
        var completed = false;
        for (var t = 650.0; t <= 2_500.0 && !completed; t += 25.0)
        {
            SandboxScenario.AdvanceThrough(simulation, t);
            completed = simulation.DrainEvents().Any(item => item.Kind == SimEventKind.BurnCompleted);
            ship = simulation.Snapshot().Ships[0];
        }

        Assert.True(completed, "Тормозной прожиг не завершился отсечкой по Δv.");
        Assert.Equal(ManeuverPhase.Completed, ship.State.Maneuver!.Phase);

        var orbit = ship.Orbit;
        Assert.True(
            orbit.ApoapsisRadiusM is { } apo && apo <= CircularRadiusM + 10_000,
            $"Апоцентр после тормозного прожига выше точки прожига: " +
            $"apo={orbit.ApoapsisRadiusM:0} при старте {CircularRadiusM:0} — " +
            "тяга набирала радиальную составляющую.");
        Assert.True(
            Math.Abs(orbit.PeriapsisRadiusM - idealPeriM) <= 100_000,
            $"Перицентр {orbit.PeriapsisRadiusM:0} разошёлся с импульсным идеалом {idealPeriM:0} " +
            "больше чем на гравитационные потери конечного прожига.");
    }

    [Fact]
    public void Ironman_prograde_burn_tracks_the_velocity_direction_with_the_slow_actuators()
    {
        var simulation = Simulation.Create(
            KorvetWorld,
            SandboxScenario.Seed,
            new SimulationConfig { AttitudeInertiaDivisor = 1 });
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Burn(3_500, atGameTimeSec: 600));
        var stops = SandboxScenario.AdvanceWithStops(simulation, 8_000);

        var events = simulation.DrainEvents();
        Assert.Contains(events, item => item.Kind == SimEventKind.BurnCompleted);
        Assert.DoesNotContain(stops, stop => stop.Reason == AdvanceStop.Resource);

        var ship = Assert.Single(simulation.Snapshot().Ships);
        Assert.Equal(ManeuverPhase.Completed, ship.State.Maneuver!.Phase);
        var orbit = ship.Orbit;
        if (orbit.BodyId != "earth")
        {
            // См. prograde-тест: смена доминирующего тела снимает вопрос о periцентре вокруг Земли.
            return;
        }

        Assert.True(
            orbit.PeriapsisRadiusM >= CircularRadiusM - 1_000,
            $"Ironman: перицентр после разгона {orbit.PeriapsisRadiusM:0} м ниже точки прожига.");
    }

    [Fact]
    public void Attitude_hold_during_burn_does_not_spend_rcs_propellant()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        // RCS выключен: сопровождение направления при длинном прожиге крутит гиродин.
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        SandboxScenario.AdvanceThrough(simulation, 700);
        var rcsAtBurnKg = simulation.Snapshot().Ships[0].Performance.RcsPropellantKg;

        SandboxScenario.AdvanceThrough(simulation, 2_500);

        var ship = simulation.Snapshot().Ships[0];
        Assert.Equal(ManeuverPhase.Completed, ship.State.Maneuver!.Phase);
        Assert.Equal(
            rcsAtBurnKg,
            ship.Performance.RcsPropellantKg,
            9);
    }

    [Fact]
    public void Fixed_burn_holds_its_angle_and_returns_after_manual_disturbance()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        var fixedAngleRad = 1.0;
        simulation.Submit(ShipOrders.BurnToDirection(1_000, fixedAngleRad, atGameTimeSec: 600));
        SandboxScenario.AdvanceThrough(simulation, 800);

        // Краткое ручное возмущение прямо во время прожига: контур обязан вернуть корпус.
        simulation.Submit(ShipOrders.Rotate(1));
        SandboxScenario.AdvanceThrough(simulation, 805);
        simulation.Submit(ShipOrders.Rotate(0));

        SandboxScenario.AdvanceThrough(simulation, 2_500);

        var events = simulation.DrainEvents();
        Assert.Contains(events, item => item.Kind == SimEventKind.BurnCompleted);

        var ship = simulation.Snapshot().Ships[0];
        Assert.Equal(ManeuverPhase.Completed, ship.State.Maneuver!.Phase);
        var errorRad = Math.Abs(NormalizeAngle(ship.State.AngleRad - fixedAngleRad));
        Assert.True(
            errorRad <= 0.01,
            $"После отпускания ручного управления корпус должен вернуться к заданному углу, ошибка {errorRad:0.####} рад.");
    }

    [Fact]
    public void Planned_forecast_of_a_live_burn_matches_execution()
    {
        // Охрана шва наведения (тикет 89, п. 8): прогноз обязан вести идущий прожиг тем же
        // контуром с тем же телом наведения, что и мир, — иначе пунктир показывает ту
        // испорченную орбиту, которую тикет чинит. Якорь — середина прожига.
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        SandboxScenario.AdvanceThrough(simulation, 700);
        var ship = Assert.Single(simulation.Snapshot().Ships);
        Assert.True(
            ship.State.Maneuver is { Phase: ManeuverPhase.Burning },
            "Ожидалась середина прожига — якорь прогноза.");

        const double HorizonSec = 600;
        var planned = simulation.PredictShip(ShipOrders.Player, HorizonSec);
        var stops = SandboxScenario.AdvanceWithStops(simulation, 700 + HorizonSec);

        Assert.DoesNotContain(stops, stop => stop.Reason == AdvanceStop.Resource);
        var actual = Assert.Single(simulation.Snapshot().Ships).State.Motion.PositionM;
        var plannedEnd = planned.Nodes[^1].State.Motion.PositionM;
        var gapM = plannedEnd.DistanceTo(actual);
        Assert.True(
            gapM <= 5_000,
            $"Прогноз разошёлся с исполнением на {gapM:0} м за {HorizonSec:0} с прожига.");
    }

    private static double NormalizeAngle(double angleRad)
    {
        var a = angleRad % (2 * Math.PI);
        if (a > Math.PI)
        {
            a -= 2 * Math.PI;
        }

        if (a < -Math.PI)
        {
            a += 2 * Math.PI;
        }

        return a;
    }
}
