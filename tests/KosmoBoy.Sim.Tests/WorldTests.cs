using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Мир, эфемериды, поле, интегратор и правило шага. Тесты говорят только на языке фасада:
/// сценарий из контента, продвижение времени, снимок мира. Эталон точности — тот же расчёт
/// с шагом в десять раз меньше, а не замкнутая формула.
/// </summary>
public sealed class WorldTests
{
    private const double DaySec = 86400;
    private const double MonthSec = 30 * DaySec;

    /// <summary>Тот же расчёт с шагом в десять раз меньше: κ и предел шага уменьшены в десять раз.</summary>
    private static SimulationConfig FinerStep =>
        new() { Kappa = SimulationConfig.Default.Kappa / 10, MaxStepSec = SimulationConfig.Default.MaxStepSec / 10 };

    [Fact]
    public void Solar_system_map_loads_from_data()
    {
        var snapshot = Simulation.Create(SandboxScenario.Load("orbit-earth-low"), SandboxScenario.Seed).Snapshot();

        Assert.Equal("sol", snapshot.SystemId);
        Assert.Equal(9, snapshot.Bodies.Count);
        Assert.True(snapshot.Bodies[0].IsStar);
        Assert.Equal("sun", snapshot.Bodies[0].Id);
        Assert.Equal(
            ["mercury", "venus", "earth", "mars", "jupiter", "saturn", "uranus", "neptune"],
            snapshot.Bodies.Skip(1).Select(body => body.Id));
        Assert.All(snapshot.Bodies, body => Assert.True(body.MassKg > 0));
        Assert.All(snapshot.Bodies, body => Assert.True(body.RadiusM > 0));
    }

    [Fact]
    public void World_snapshot_publishes_orbit_elements() // тикет 65
    {
        var snapshot = Simulation.Create(SandboxScenario.Load("orbit-earth-low"), SandboxScenario.Seed).Snapshot();

        Assert.Null(snapshot.Bodies[0].Orbit);
        var earth = snapshot.Bodies.Single(body => body.Id == "earth");
        Assert.NotNull(earth.Orbit);
        Assert.Equal(149_598_020_000, earth.Orbit.SemiMajorAxisM, precision: 3);
        Assert.Equal(0.01671, earth.Orbit.Eccentricity, precision: 8);
        Assert.Equal(1.7967641, earth.Orbit.PeriapsisLongitudeRad, precision: 8);
        // Положение тела лежит на опубликованном эллипсе: расстояние до фокуса
        // совпадает с полярным уравнением r = a(1 − e²)/(1 + e·cos(θ − ω)).
        var orbit = earth.Orbit;
        var angle = Math.Atan2(earth.PositionM.Y, earth.PositionM.X);
        var expectedR = (orbit.SemiMajorAxisM * (1 - (orbit.Eccentricity * orbit.Eccentricity)))
                        / (1 + (orbit.Eccentricity * Math.Cos(angle - orbit.PeriapsisLongitudeRad)));
        var actualR = earth.PositionM.Length;
        Assert.True(
            Math.Abs(expectedR - actualR) <= 1e-3 * expectedR,
            $"Положение Земли ({actualR:0} м) не лежит на орбите снимка ({expectedR:0} м).");
    }

    [Fact]
    public void Engine_works_with_a_map_that_has_other_body_ids()
    {
        var world = SandboxScenario.Load("orbit-one-star");
        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        var start = simulation.Snapshot();

        Assert.Equal("one-star", start.SystemId);
        var star = Assert.Single(start.Bodies);
        Assert.Equal("star", star.Id);
        Assert.True(star.IsStar);
        Assert.NotNull(start.Probe);

        simulation.AdvanceTo(3600);

        var later = simulation.Snapshot();
        Assert.NotEqual(start.Probe, later.Probe);
        Assert.Equal(
            start.StateHash,
            Simulation.Create(world, SandboxScenario.Seed).Snapshot().StateHash);
    }

    [Fact]
    public void Bodies_are_taken_from_ephemerides_not_integrated()
    {
        var withProbe = Simulation.Create(SandboxScenario.Load("orbit-earth-low"), SandboxScenario.Seed);
        var withoutProbe = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);

        withProbe.AdvanceTo(DaySec / 2);
        withoutProbe.AdvanceTo(DaySec / 2);

        Assert.Null(withoutProbe.Snapshot().Probe);
        Assert.NotNull(withProbe.Snapshot().Probe);
        Assert.Equal(BodyStates(withProbe.Snapshot()), BodyStates(withoutProbe.Snapshot()));
    }

    [Fact]
    public void Body_positions_do_not_depend_on_the_step()
    {
        var world = SandboxScenario.Load("orbit-earth-low");
        var coarse = Simulation.Create(world, SandboxScenario.Seed);
        var fine = Simulation.Create(world, SandboxScenario.Seed, FinerStep);

        coarse.AdvanceTo(DaySec / 2);
        fine.AdvanceTo(DaySec / 2);

        Assert.Equal(BodyStates(coarse.Snapshot()), BodyStates(fine.Snapshot()));
        Assert.NotEqual(coarse.Snapshot().Probe, fine.Snapshot().Probe);
    }

    [Fact]
    public void Inertial_orbit_stays_within_one_kilometer_per_day() // T01
    {
        var world = SandboxScenario.Load("orbit-earth-low");
        var coarse = Simulation.Create(world, SandboxScenario.Seed);
        var fine = Simulation.Create(world, SandboxScenario.Seed, FinerStep);

        coarse.AdvanceTo(DaySec);
        fine.AdvanceTo(DaySec);

        var error = PositionErrorMeters(coarse.Snapshot(), fine.Snapshot());

        Assert.True(error <= 1000, $"Ошибка положения за сутки: {error:0.###} м при допуске 1000 м.");
    }

    [Fact]
    public void Inertial_orbit_stays_within_fifty_and_five_hundred_kilometers() // T02
    {
        var world = SandboxScenario.Load("orbit-earth-low");
        var coarse = Simulation.Create(world, SandboxScenario.Seed);
        var fine = Simulation.Create(world, SandboxScenario.Seed, FinerStep);

        coarse.AdvanceTo(7 * DaySec);
        fine.AdvanceTo(7 * DaySec);
        var weekError = PositionErrorMeters(coarse.Snapshot(), fine.Snapshot());

        coarse.AdvanceTo(MonthSec);
        fine.AdvanceTo(MonthSec);
        var monthError = PositionErrorMeters(coarse.Snapshot(), fine.Snapshot());

        Assert.True(weekError <= 50_000, $"Ошибка положения за 7 суток: {weekError / 1000:0.###} км при допуске 50 км.");
        Assert.True(monthError <= 500_000, $"Ошибка положения за 30 суток: {monthError / 1000:0.###} км при допуске 500 км.");
    }

    [Fact]
    public void Energy_and_angular_momentum_do_not_drift_over_a_month() // T03
    {
        var simulation = Simulation.Create(SandboxScenario.Load("orbit-one-star"), SandboxScenario.Seed);
        var start = simulation.Snapshot();

        simulation.AdvanceTo(MonthSec);
        var end = simulation.Snapshot();

        var startEnergy = SpecificEnergy(start, CircularGravitationalParameter(start));
        var startMomentum = SpecificAngularMomentum(start);
        var endEnergy = SpecificEnergy(end, CircularGravitationalParameter(start));
        var endMomentum = SpecificAngularMomentum(end);

        var energyDrift = Math.Abs((endEnergy - startEnergy) / startEnergy);
        var momentumDrift = Math.Abs((endMomentum - startMomentum) / startMomentum);

        Assert.True(energyDrift <= 1e-6, $"Относительный дрейф энергии за 30 суток: {energyDrift:0.###e+0}.");
        Assert.True(momentumDrift <= 1e-6, $"Относительный дрейф момента импульса за 30 суток: {momentumDrift:0.###e+0}.");
    }

    [Theory]
    [InlineData("orbit-earth-low", 17.0)]
    [InlineData("orbit-earth-geo", 274.0)]
    [InlineData("orbit-earth-moon", 7200.0)]
    [InlineData("orbit-heliocentric", 21600.0)]
    public void Step_rule_gives_the_expected_step_in_four_vicinities(string scenarioId, double expectedSec) // T04
    {
        var stepSec = Simulation.Create(SandboxScenario.Load(scenarioId), SandboxScenario.Seed).Snapshot().StepSec;

        Assert.InRange(stepSec, expectedSec * 0.95, expectedSec * 1.05);
    }

    [Fact]
    public void Interrupted_advance_does_not_change_the_probe_trajectory()
    {
        var world = SandboxScenario.Load("orbit-earth-low");

        var direct = Simulation.Create(world, SandboxScenario.Seed);
        direct.AdvanceTo(DaySec);

        var interrupted = Simulation.Create(world, SandboxScenario.Seed);
        interrupted.AdvanceTo(1234);
        interrupted.AdvanceTo(43210);
        interrupted.AdvanceTo(DaySec);

        Assert.Equal(direct.Snapshot().StateHash, interrupted.Snapshot().StateHash);
        Assert.Equal(direct.Snapshot().Probe, interrupted.Snapshot().Probe);
    }

    [Fact]
    public void Probe_state_is_part_of_the_snapshot_and_the_hash()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("orbit-earth-low"), SandboxScenario.Seed);
        var start = simulation.Snapshot();

        Assert.NotNull(start.Probe);
        Assert.NotNull(start.StepBoundaryProbe);
        Assert.Equal(start.GameTimeSec, start.StepBoundaryGameTimeSec);
        Assert.Equal(start.Probe, start.StepBoundaryProbe);
        Assert.Matches("^[0-9a-f]{16}$", start.StateHash);
        Assert.True(start.StepSec > 0);

        simulation.AdvanceTo(60);
        var later = simulation.Snapshot();

        Assert.NotEqual(start.Probe, later.Probe);
        Assert.NotEqual(start.StateHash, later.StateHash);
    }

    [Fact]
    public void Step_boundary_is_visible_and_anchors_the_next_step()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("orbit-earth-low"), SandboxScenario.Seed);
        var stepAtStart = simulation.Snapshot().StepSec;

        simulation.AdvanceTo(1000);
        var snapshot = simulation.Snapshot();

        Assert.True(snapshot.StepBoundaryGameTimeSec < snapshot.GameTimeSec);
        Assert.True(snapshot.GameTimeSec < snapshot.StepBoundaryGameTimeSec + snapshot.StepSec);
        Assert.NotEqual(snapshot.StepBoundaryProbe, snapshot.Probe);
        Assert.InRange(snapshot.StepSec, stepAtStart * 0.99, stepAtStart * 1.01);
    }

    [Fact]
    public void Probe_without_a_starting_state_is_rejected()
    {
        var exception = Assert.Throws<ContentFormatException>(
            () => ScenarioWithProbe("""{ "around": "earth" }"""));

        Assert.Contains("probe", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Probe_with_two_forms_is_rejected()
    {
        var exception = Assert.Throws<ContentFormatException>(
            () => ScenarioWithProbe(
                """
                {
                  "position_m": [0, 0],
                  "velocity_m_s": [0, 0],
                  "orbit": {
                    "semi_major_axis_m": 6678000,
                    "eccentricity": 0,
                    "periapsis_longitude_rad": 0,
                    "mean_anomaly_rad": 0
                  }
                }
                """));

        Assert.Contains("ровно один способ", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Probe_orbit_around_an_unknown_body_is_rejected()
    {
        var world = ScenarioWithProbe(
            """
            {
              "around": "moon",
              "orbit": {
                "semi_major_axis_m": 6678000,
                "eccentricity": 0,
                "periapsis_longitude_rad": 0,
                "mean_anomaly_rad": 0
              }
            }
            """);

        var exception = Assert.Throws<ContentFormatException>(() => Simulation.Create(world, SandboxScenario.Seed));
        Assert.Contains("moon", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Scenario_without_attached_map_is_rejected()
    {
        var world = WorldDefinition.Parse(
            """
            {
              "format_version": 2,
              "id": "no-map",
              "name": "Сценарий без карты",
              "system": "sol",
              "sides": [ { "id": "player", "name": "Игрок" } ]
            }
            """);

        var exception = Assert.Throws<ContentFormatException>(() => Simulation.Create(world, SandboxScenario.Seed));
        Assert.Contains("карта", exception.Message, StringComparison.Ordinal);
    }

    private static WorldDefinition ScenarioWithProbe(string probeJson)
    {
        var json =
            $$"""
            {
              "format_version": 2,
              "id": "probe-check",
              "name": "Проверка пробного тела",
              "system": "sol",
              "probe": {{probeJson}},
              "sides": [ { "id": "player", "name": "Игрок" } ]
            }
            """;

        return WorldDefinition.Parse(json).WithSystem(SandboxScenario.LoadSystem("sol"));
    }

    private static (string Id, Vec2 PositionM, Vec2 VelocityMS)[] BodyStates(WorldSnapshot snapshot) =>
        snapshot.Bodies.Select(body => (body.Id, body.PositionM, body.VelocityMS)).ToArray();

    private static double PositionErrorMeters(WorldSnapshot coarse, WorldSnapshot fine) =>
        coarse.Probe!.Value.PositionM.DistanceTo(fine.Probe!.Value.PositionM);

    /// <summary>Удельная энергия относительно звезды; μ берётся из стартовой круговой скорости.</summary>
    private static double SpecificEnergy(WorldSnapshot snapshot, double gravitationalParameter)
    {
        var star = snapshot.Bodies.Single(body => body.IsStar);
        var probe = snapshot.Probe!.Value;
        var relativePosition = probe.PositionM - star.PositionM;
        var relativeVelocity = probe.VelocityMS - star.VelocityMS;

        return (relativeVelocity.LengthSquared / 2) - (gravitationalParameter / relativePosition.Length);
    }

    private static double SpecificAngularMomentum(WorldSnapshot snapshot)
    {
        var star = snapshot.Bodies.Single(body => body.IsStar);
        var probe = snapshot.Probe!.Value;

        return (probe.PositionM - star.PositionM).Cross(probe.VelocityMS - star.VelocityMS);
    }

    /// <summary>
    /// Для стартовой круговой орбиты <c>μ = v²·r</c>. Константа берётся из самого мира,
    /// поэтому тест не повторяет гравитационную постоянную и не зависит от единиц карты.
    /// </summary>
    private static double CircularGravitationalParameter(WorldSnapshot startSnapshot)
    {
        var star = startSnapshot.Bodies.Single(body => body.IsStar);
        var probe = startSnapshot.Probe!.Value;
        var radius = (probe.PositionM - star.PositionM).Length;
        var speed = (probe.VelocityMS - star.VelocityMS).Length;

        return speed * speed * radius;
    }
}
