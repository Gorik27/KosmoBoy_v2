using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Данные для панелей (тикет 22): то, что панели читают из фасада, обязано быть проверяемым
/// через тот же шов, что и всё остальное. Здесь — величины панели «Корабль» (текущее ускорение,
/// резерв пределов этапов 2–3, оценка разворотов RCS), вектор состояния для «Навигации»,
/// параметры сближения трека для «Цели» и предсказанные события для «Событий».
/// </summary>
public sealed class PanelDataTests
{
    private static readonly SideId Player = ShipOrders.Player;
    private static readonly SideId Enemy = new("enemy");

    [Fact]
    public void Reserved_stage_limits_come_from_the_content()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var performance = Assert.Single(simulation.Snapshot().Ships).Performance;

        // Пределы этапов 2–3 тикета 04: в данных они есть, в первой версии не действуют,
        // но панель «Корабль» держит для них места и показывает числа, а не прочерк.
        Assert.Equal(12, performance.HullStructuralGLimit!.Value, 9);
        Assert.Equal(9, performance.HullCrewGLimit!.Value, 9);
        Assert.Equal(1_800, performance.EngineMaxContinuousSec!.Value, 9);
        Assert.Equal(20_000, performance.EngineLifeSec!.Value, 9);
        Assert.Equal(1_200, performance.MaxTemperatureK!.Value, 9);
    }

    [Fact]
    public void Current_acceleration_is_zero_until_the_engine_burns()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var performance = Assert.Single(simulation.Snapshot().Ships).Performance;

        Assert.Equal(0, performance.CurrentThrustN);
        Assert.Equal(0, performance.CurrentAccelerationMPerS2);
        Assert.True(performance.FullThrustAccelerationMPerS2 > 0);
        Assert.True(performance.LoadFactor > performance.CurrentAccelerationMPerS2);
    }

    [Fact]
    public void Current_acceleration_matches_thrust_over_mass_while_burning()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(100));

        var burning = AdvanceUntilBurning(simulation);
        var performance = burning.Performance;

        Assert.Equal(performance.ThrustN, performance.CurrentThrustN, 9);
        Assert.Equal(
            performance.CurrentThrustN / performance.WetMassKg,
            performance.CurrentAccelerationMPerS2,
            9);
        Assert.Equal(
            performance.LoadFactor,
            performance.FullThrustAccelerationMPerS2 / 9.80665,
            9);
    }

    [Fact]
    public void Rcs_half_turn_cost_follows_a_bang_bang_rotation()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var performance = Assert.Single(simulation.Snapshot().Ships).Performance;

        // Разворот на 180° — разгон моментом до половины угла и торможение: θ = (τ/I)·t².
        var turnSec = Math.Sqrt(Math.PI * performance.MomentOfInertiaKgM2 / performance.RcsTorqueNm);
        var expectedKg = 2 * performance.RcsTorqueNm * turnSec * performance.RcsMassFlowKgPerSecPerNm;

        Assert.Equal(expectedKg, performance.RcsHalfTurnPropellantKg, 6);
        Assert.True(performance.RcsTorqueNm > 0);
        Assert.True(performance.RcsMassFlowKgPerSecPerNm > 0);
    }

    [Fact]
    public void Rcs_turn_capacity_is_the_rest_of_the_fuel_over_the_half_turn_cost()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var performance = Assert.Single(simulation.Snapshot().Ships).Performance;

        Assert.Equal(
            performance.RcsPropellantKg / performance.RcsHalfTurnPropellantKg,
            performance.RcsHalfTurnCount,
            9);
        // Цена разворота 180° упала с I_eff = I/k (тикет 69), поэтому ёмкость выросла.
        Assert.InRange(performance.RcsHalfTurnCount, 1, 1000);

        // Тяжёлый корабль платит за тот же разворот больше: момент инерции растёт с массой,
        // а после прожига масса падает — и разворот дешевеет.
        simulation.Submit(ShipOrders.Burn(1_000));
        SandboxScenario.AdvanceThrough(simulation, 600);
        var lighterTurnKg = Assert.Single(simulation.Snapshot().Ships).Performance.RcsHalfTurnPropellantKg;
        Assert.True(lighterTurnKg < performance.RcsHalfTurnPropellantKg);
    }

    [Fact]
    public void Observation_carries_the_map_bodies_without_the_truth_about_ships()
    {
        // Тела карты известны всем сторонам заранее, поэтому панели берут их из картины,
        // а не из снимка мира: снимок остаётся сохранению, тестам и отладочному слою.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var snapshot = simulation.Snapshot();
        var observation = simulation.Observe(Player);

        Assert.Equal(snapshot.Bodies.Count, observation.Bodies.Count);
        var earth = observation.Bodies.Single(body => body.Id == "earth");
        var earthSnapshot = snapshot.Bodies.Single(body => body.Id == "earth");
        Assert.Equal(earthSnapshot.PositionM.X, earth.PositionM.X, 3);
        Assert.Equal(earthSnapshot.PositionM.Y, earth.PositionM.Y, 3);
        Assert.Null(typeof(Observation).GetProperty("Decoys"));
        Assert.Null(typeof(Observation).GetProperty("Ships"));
    }

    [Fact]
    public void Relative_state_of_the_ship_is_measured_from_the_dominant_body()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var snapshot = simulation.Snapshot();
        var ship = Assert.Single(snapshot.Ships);
        var body = snapshot.Bodies.Single(item => item.Id == ship.DominantBodyId);

        Assert.Equal(ship.State.Motion.PositionM.X - body.PositionM.X, ship.RelativeState.PositionM.X, 3);
        Assert.Equal(ship.State.Motion.PositionM.Y - body.PositionM.Y, ship.RelativeState.PositionM.Y, 3);
        Assert.Equal(ship.State.Motion.VelocityMS.X - body.VelocityMS.X, ship.RelativeState.VelocityMS.X, 6);
        Assert.Equal(ship.State.Motion.VelocityMS.Y - body.VelocityMS.Y, ship.RelativeState.VelocityMS.Y, 6);
        Assert.Equal(Math.Sqrt(6_678_000.0 * 6_678_000.0), ship.RelativeState.PositionM.Length, 0);
    }

    [Fact]
    public void Track_closing_speed_is_positive_while_the_range_shrinks()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("detection-approach"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Radar(active: true));

        var found = FindTrackWithRange(simulation, Player, untilSec: 5_400);
        Assert.True(found.RangeM is > 0);
        Assert.True(found.RadialVelocityMS is < 0, "Трек не сближается: проверка требует сближения.");
        Assert.Equal(-found.RadialVelocityMS!.Value, found.ClosingSpeedMS!.Value, 9);
        Assert.True(found.ClosingSpeedMS > 0);
        Assert.Equal(
            found.RangeM!.Value / found.ClosingSpeedMS!.Value,
            found.TimeToClosestApproachSec!.Value,
            6);
    }

    [Fact]
    public void Track_without_a_range_has_no_time_to_closest_approach()
    {
        var track = new TrackSnapshot
        {
            Id = 1,
            Side = Player,
            BearingRad = 0,
            BearingSigmaRad = 1e-5,
            Source = TrackSource.PassiveEo,
            Class = TrackClass.Unknown,
            Kind = TrackKind.Unknown,
            Confidence = 0,
            Status = TrackStatus.Tracked,
            StateFlags = TrackStateFlags.None,
            LastUpdateSec = 0,
            AgeSec = 0,
            LightDelaySec = 0,
        };

        Assert.Null(track.ClosingSpeedMS);
        Assert.Null(track.TimeToClosestApproachSec);
    }

    [Fact]
    public void Track_that_is_not_closing_has_no_time_to_closest_approach()
    {
        var track = new TrackSnapshot
        {
            Id = 1,
            Side = Player,
            BearingRad = 0,
            BearingSigmaRad = 1e-5,
            RangeM = 1_000,
            RangeSigmaM = 10,
            RadialVelocityMS = 250,
            Source = TrackSource.Radar,
            Class = TrackClass.Ship,
            Kind = TrackKind.Ship,
            Confidence = 0.5,
            Status = TrackStatus.Tracked,
            StateFlags = TrackStateFlags.None,
            LastUpdateSec = 0,
            AgeSec = 0,
            LightDelaySec = 0,
        };

        Assert.Equal(-250, track.ClosingSpeedMS!.Value, 9);
        Assert.True(track.ClosingSpeedMS < 0);
        Assert.Null(track.TimeToClosestApproachSec);
    }

    [Fact]
    public void Ship_prediction_finds_the_closest_approach_to_a_named_body()
    {
        var simulation = Simulation.Create(EccentricPlayerScenario(), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(Player, horizonSec: 4_000, approachBodyId: "earth");

        Assert.Equal("earth", prediction.ApproachBodyId);
        var approach = Assert.Single(prediction.Events);
        Assert.Equal(PredictedEventKind.ClosestApproach, approach.Kind);
        Assert.Equal("earth", approach.BodyId);
        Assert.True(approach.GameTimeSec > prediction.AnchorGameTimeSec);
        Assert.True(approach.GameTimeSec <= prediction.HorizonEndGameTimeSec);
        Assert.True(approach.DistanceM > 0);

        // Перицентр орбиты a = 8000 км и e = 0,15 — это 6800 км над центром Земли.
        Assert.True(
            Math.Abs(approach.DistanceM - 6_800_000) <= 1_000,
            $"Сближение {approach.DistanceM:0} м вместо перицентра 6 800 000 м.");
    }

    [Fact]
    public void Ship_prediction_approach_event_matches_the_flown_trajectory()
    {
        var simulation = Simulation.Create(EccentricPlayerScenario(), SandboxScenario.Seed);
        var approach = Assert.Single(
            simulation.PredictShip(Player, horizonSec: 4_000, approachBodyId: "earth").Events);

        SandboxScenario.AdvanceThrough(simulation, approach.GameTimeSec);
        var snapshot = simulation.Snapshot();
        var ship = SensorScenarios.SnapshotShip(snapshot, Player);
        var body = snapshot.Bodies.Single(item => item.Id == "earth");
        var actualM = ship.State.Motion.PositionM.DistanceTo(body.PositionM);

        Assert.True(
            Math.Abs(actualM - approach.DistanceM) <= 1_000,
            $"Сближение из прогноза {approach.DistanceM:0} м разошлось с прогоном {actualM:0} м.");
    }

    [Fact]
    public void Plain_ship_forecast_has_no_events_and_is_cached_separately()
    {
        var simulation = Simulation.Create(EccentricPlayerScenario(), SandboxScenario.Seed);
        var plain = simulation.PredictShip(Player, horizonSec: 4_000);
        var withApproach = simulation.PredictShip(Player, horizonSec: 4_000, approachBodyId: "earth");

        Assert.Null(plain.ApproachBodyId);
        Assert.Empty(plain.Events);
        Assert.NotEmpty(withApproach.Events);
        Assert.NotSame(plain, withApproach);

        // Кэши раздельны, повторный вызов не интегрирует: покрытие уже за горизонтом, снимок
        // собирается из тех же узлов (кадр отдаёт новый экземпляр снимка с теми же состояниями).
        var plainAgain = simulation.PredictShip(Player, 4_000);
        Assert.Equal(0, plainAgain.StepCount);
        Assert.Equal(plain.Nodes[^1].GameTimeSec, plainAgain.Nodes[^1].GameTimeSec, 6);
        Assert.Same(plain.Nodes[^1].State, plainAgain.Nodes[^1].State);
        Assert.Empty(plainAgain.Events);

        var withApproachAgain = simulation.PredictShip(Player, 4_000, "earth");
        Assert.Equal(0, withApproachAgain.StepCount);
        Assert.Equal(withApproach.Nodes[^1].GameTimeSec, withApproachAgain.Nodes[^1].GameTimeSec, 6);
        Assert.Same(withApproach.Nodes[^1].State, withApproachAgain.Nodes[^1].State);
        Assert.Equal(withApproach.Events.Count, withApproachAgain.Events.Count);
    }

    [Fact]
    public void Ship_prediction_approach_events_are_sorted_and_inside_the_horizon()
    {
        var simulation = Simulation.Create(EccentricPlayerScenario(), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(Player, horizonSec: 6_000, approachBodyId: "earth");

        Assert.NotEmpty(prediction.Events);
        var previous = double.NegativeInfinity;
        foreach (var item in prediction.Events)
        {
            Assert.True(item.GameTimeSec > previous, "События прогноза идут не по времени.");
            Assert.True(item.GameTimeSec <= prediction.ComputedUntilGameTimeSec);
            previous = item.GameTimeSec;
        }
    }

    [Fact]
    public void Ship_prediction_rejects_an_unknown_approach_body()
    {
        var simulation = Simulation.Create(EccentricPlayerScenario(), SandboxScenario.Seed);

        var exception = Assert.Throws<ArgumentException>(
            () => simulation.PredictShip(Player, 4_000, "nibiru"));
        Assert.Contains("Unknown body id 'nibiru' in system", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Корабль на вытянутой околоземной орбите: в горизонт попадает прохождение перицентра.
    /// Перицентр 6800 км — над поверхностью Земли (6371 км): со столкновениями (тикет 66)
    /// орбита с перицентром внутри планеты кончалась бы гибелью корабля до перицентра.
    /// </summary>
    private static WorldDefinition EccentricPlayerScenario() => SensorScenarios.TwoShips(
        "panel-approach",
        SensorScenarios.Orbit("earth", semiMajorAxisM: 8_000_000, eccentricity: 0.15, periapsisLongitudeRad: 0, meanAnomalyRad: Math.PI),
        SensorScenarios.Orbit("earth", semiMajorAxisM: 42_000_000, eccentricity: 0, periapsisLongitudeRad: 0, meanAnomalyRad: 1));

    private static ShipSnapshot AdvanceUntilBurning(Simulation simulation)
    {
        for (var second = 1; second <= 600; second++)
        {
            SandboxScenario.AdvanceThrough(simulation, second);
            var ship = simulation.Snapshot().Ships.Single(item => item.State.Side == Player);
            if (ship.State.Maneuver?.Phase == ManeuverPhase.Burning)
            {
                return ship;
            }
        }

        throw new InvalidOperationException("Двигатель так и не включился: прожиг не дошёл до фазы Burning.");
    }

    private static TrackSnapshot FindTrackWithRange(Simulation simulation, SideId side, double untilSec)
    {
        for (var second = 100; second <= untilSec; second += 100)
        {
            SandboxScenario.AdvanceThrough(simulation, second);
            var track = simulation.Observe(side).Sensors.Tracks
                .FirstOrDefault(item => item.RangeM is > 0 && item.RadialVelocityMS is not null);
            if (track is not null)
            {
                return track;
            }
        }

        throw new InvalidOperationException("Радар не дал трека с дальностью и радиальной скоростью.");
    }
}
