using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// События и предрасчёт траектории (тикет 17). Тесты говорят только на языке фасада:
/// сценарий из контента, прогноз от текущего состояния, отчёт. Эталон точности события —
/// тот же расчёт с шагом в десять раз меньше, как и в тестах мира.
/// </summary>
public sealed class PredictionTests
{
    private const double DaySec = 86400;
    private const double SixHoursSec = 21600;
    private const double PerihelionHorizonSec = 90 * DaySec;
    private const double AstronomicalUnitM = 149597870700;

    /// <summary>Тот же расчёт с шагом в десять раз меньше: κ и предел шага уменьшены в десять раз.</summary>
    private static SimulationConfig FinerStep =>
        new() { Kappa = SimulationConfig.Default.Kappa / 10, MaxStepSec = SimulationConfig.Default.MaxStepSec / 10 };

    private static WorldDefinition PerihelionWorld => SandboxScenario.Load("event-perihelion");

    [Fact]
    public void Closest_approach_is_found_at_a_six_hour_step_to_within_a_second() // приёмка 1
    {
        var simulation = Simulation.Create(PerihelionWorld, SandboxScenario.Seed);
        Assert.Equal(SixHoursSec, simulation.Snapshot().StepSec, 6);

        var coarse = simulation.Predict(PerihelionHorizonSec, "star");
        var fine = Simulation.Create(PerihelionWorld, SandboxScenario.Seed, FinerStep)
            .Predict(PerihelionHorizonSec, "star");

        var coarseEvent = Assert.Single(coarse.Events);
        var fineEvent = Assert.Single(fine.Events);

        Assert.Equal(PredictedEventKind.ClosestApproach, coarseEvent.Kind);
        Assert.Equal("star", coarseEvent.BodyId);
        Assert.Equal("Звезда", coarseEvent.BodyName);
        Assert.InRange(coarseEvent.DistanceM, (0.8 * AstronomicalUnitM) - 100, (0.8 * AstronomicalUnitM) + 100);

        var differenceSec = Math.Abs(coarseEvent.GameTimeSec - fineEvent.GameTimeSec);
        Assert.True(
            differenceSec <= 1,
            $"Событие на шаге 6 ч отличается от эталона с шагом в 10 раз меньше на {differenceSec:0.###} с при допуске 1 с.");
    }

    [Fact]
    public void Circular_orbit_does_not_produce_spurious_closest_approach_events()
    {
        // На круговой орбите расстояние почти постоянно: смена знака скорости сближения —
        // численный шум, а не событие, и прогноз не должен выдавать его за сближение.
        var lowOrbit = Simulation.Create(SandboxScenario.Load("orbit-earth-low"), SandboxScenario.Seed)
            .Predict(DaySec, "earth");
        var heliocentric = Simulation.Create(SandboxScenario.Load("orbit-one-star"), SandboxScenario.Seed)
            .Predict(30 * DaySec, "star");

        Assert.Empty(lowOrbit.Events);
        Assert.Empty(heliocentric.Events);
    }

    [Fact]
    public void Step_is_split_at_the_event_and_the_run_continues_to_the_horizon() // приёмка 2
    {
        var prediction = Simulation.Create(PerihelionWorld, SandboxScenario.Seed)
            .Predict(PerihelionHorizonSec, "star");

        var eventTimeSec = Assert.Single(prediction.Events).GameTimeSec;
        var nodes = prediction.Nodes.ToList();
        var eventIndex = nodes.FindIndex(node => node.GameTimeSec == eventTimeSec);

        Assert.InRange(eventIndex, 1, nodes.Count - 2);

        var beforeEventSec = eventTimeSec - nodes[eventIndex - 1].GameTimeSec;
        var afterEventSec = nodes[eventIndex + 1].GameTimeSec - eventTimeSec;

        Assert.True(
            beforeEventSec < SixHoursSec,
            $"Шаг перед событием не дроблён: {beforeEventSec:0.###} с.");
        Assert.True(afterEventSec > 0, "После события расчёт не продолжился.");
        Assert.Equal(SixHoursSec, afterEventSec, 6);
        Assert.Equal(prediction.HorizonEndGameTimeSec, prediction.ComputedUntilGameTimeSec, 3);
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        Assert.False(prediction.IsTruncated);
    }

    [Fact]
    public void Prediction_returns_nodes_and_interpolates_between_them() // приёмка 3
    {
        var prediction = Simulation.Create(PerihelionWorld, SandboxScenario.Seed)
            .Predict(PerihelionHorizonSec, "star");

        var first = prediction.Nodes[0];
        var second = prediction.Nodes[1];

        Assert.Equal(0, first.GameTimeSec);
        Assert.Equal(SixHoursSec, second.GameTimeSec, 6);
        Assert.Equal(first.State, prediction.StateAt(first.GameTimeSec));
        Assert.Equal(second.State, prediction.StateAt(second.GameTimeSec));

        var middleSec = (first.GameTimeSec + second.GameTimeSec) / 2;
        var interpolated = prediction.StateAt(middleSec);

        var reference = Simulation.Create(PerihelionWorld, SandboxScenario.Seed);
        reference.AdvanceTo(middleSec);
        var exact = reference.Snapshot().Probe!.Value;

        var positionErrorM = interpolated.PositionM.DistanceTo(exact.PositionM);
        var velocityErrorMS = (interpolated.VelocityMS - exact.VelocityMS).Length;

        Assert.True(
            positionErrorM <= 10,
            $"Интерполяция положения расходится с расчётом на {positionErrorM:0.###} м при допуске 10 м.");
        Assert.True(
            velocityErrorMS <= 0.01,
            $"Интерполяция скорости расходится с расчётом на {velocityErrorMS:0.###e+0} м/с при допуске 0,01 м/с.");
    }

    [Fact]
    public void Prediction_interpolation_is_limited_to_the_computed_span()
    {
        var prediction = Simulation.Create(PerihelionWorld, SandboxScenario.Seed).Predict(SixHoursSec, "star");

        Assert.Throws<ArgumentOutOfRangeException>(() => prediction.StateAt(-1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => prediction.StateAt(prediction.ComputedUntilGameTimeSec + 1));
    }

    [Fact]
    public void StateAt_throws_on_nodes_not_sorted_by_time()
    {
        // Тикет 112: узлы, неотсортированные по времени, — нарушение контракта прогноза;
        // вместо молчаливого возврата состояния правого узла — исключение с сообщением
        // на английском.
        var anchorSec = 0;
        var state = new ProbeState(new Vec2(1, 2), new Vec2(3, 4));
        var prediction = new Prediction
        {
            AnchorGameTimeSec = anchorSec,
            AnchorStateHash = "hash",
            HorizonEndGameTimeSec = 100,
            ComputedUntilGameTimeSec = 100,
            Stop = PredictionStop.ReachedHorizon,
            StepCount = 1,
            Nodes = new List<PredictionNode>
            {
                new(0, state),
                new(10, state),
                new(5, state),
            },
            Events = [],
        };

        // Запрос внутрь интервала между узлами с временами 10 и 5 — пара, на которой
        // бинарный поиск строит интерполяцию.
        var exception = Assert.Throws<InvalidOperationException>(() => prediction.StateAt(12));
        Assert.Contains("not sorted by time", exception.Message);
    }

    [Fact]
    public void Prediction_is_cached_until_the_world_state_changes() // приёмка 4
    {
        var simulation = Simulation.Create(PerihelionWorld, SandboxScenario.Seed);
        var first = simulation.Predict(PerihelionHorizonSec, "star");

        Assert.Equal(simulation.Snapshot().StateHash, first.AnchorStateHash);
        Assert.Same(first, simulation.Predict(PerihelionHorizonSec, "star"));

        simulation.AdvanceTo(PerihelionHorizonSec / 10);
        var after = simulation.Predict(PerihelionHorizonSec, "star");

        Assert.NotSame(first, after);
        Assert.Equal(PerihelionHorizonSec / 10, after.AnchorGameTimeSec, 6);
        Assert.Equal(simulation.Snapshot().StateHash, after.AnchorStateHash);
        Assert.NotEqual(first.AnchorStateHash, after.AnchorStateHash);
        Assert.Equal(after.AnchorGameTimeSec, after.Nodes[0].GameTimeSec);
        Assert.All(after.Nodes, node => Assert.True(node.GameTimeSec >= after.AnchorGameTimeSec));
        Assert.All(after.Events, predicted => Assert.True(predicted.GameTimeSec >= after.AnchorGameTimeSec));
    }

    [Fact]
    public void Rejected_order_does_not_invalidate_the_prediction() // приёмка 4: меняется только принятое состояние
    {
        var simulation = Simulation.Create(PerihelionWorld, SandboxScenario.Seed);
        var prediction = simulation.Predict(PerihelionHorizonSec, "star");

        simulation.Submit(new Order { Kind = OrderKind.Burn, Side = new SideId("player") });

        Assert.Same(prediction, simulation.Predict(PerihelionHorizonSec, "star"));
    }

    [Fact]
    public void Prediction_does_not_change_the_world()
    {
        var simulation = Simulation.Create(PerihelionWorld, SandboxScenario.Seed);
        var before = simulation.Snapshot();

        _ = simulation.Predict(PerihelionHorizonSec, "star");

        var after = simulation.Snapshot();
        Assert.Equal(before.StateHash, after.StateHash);
        Assert.Equal(before.Probe, after.Probe);
        Assert.Equal(before.StepBoundaryProbe, after.StepBoundaryProbe);
    }

    [Fact]
    public void Horizon_is_reported_as_truncated_by_the_step_limit() // приёмка 5
    {
        var config = new SimulationConfig { PredictionMaxStepCount = 10 };
        var prediction = Simulation.Create(PerihelionWorld, SandboxScenario.Seed, config)
            .Predict(PerihelionHorizonSec, "star");

        Assert.True(prediction.IsTruncated);
        Assert.Equal(PredictionStop.StepLimit, prediction.Stop);
        Assert.Equal(10, prediction.StepCount);
        Assert.Equal(11, prediction.Nodes.Count);
        Assert.True(prediction.ComputedUntilGameTimeSec < prediction.HorizonEndGameTimeSec);
        Assert.Equal(10 * SixHoursSec, prediction.ComputedUntilGameTimeSec, 6);
        Assert.Equal(prediction.Nodes[^1].GameTimeSec, prediction.ComputedUntilGameTimeSec);
        Assert.Empty(prediction.Events);
    }

    [Fact]
    public void Horizon_shorter_than_a_step_is_reached_in_one_partial_step()
    {
        var prediction = Simulation.Create(PerihelionWorld, SandboxScenario.Seed).Predict(3600, "star");

        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        Assert.Equal(3600, prediction.ComputedUntilGameTimeSec, 6);
        Assert.Equal(3600, prediction.Nodes[^1].GameTimeSec, 6);
        Assert.Equal(1, prediction.StepCount);
        Assert.Equal(2, prediction.Nodes.Count);
        Assert.Empty(prediction.Events);
    }

    [Fact]
    public void Prediction_without_an_approach_body_has_no_events()
    {
        var prediction = Simulation.Create(PerihelionWorld, SandboxScenario.Seed).Predict(PerihelionHorizonSec);

        Assert.Empty(prediction.Events);
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        Assert.True(prediction.Nodes.Count > 2);
    }

    [Fact]
    public void Unknown_approach_body_is_rejected()
    {
        var simulation = Simulation.Create(PerihelionWorld, SandboxScenario.Seed);

        var exception = Assert.Throws<ArgumentException>(() => simulation.Predict(3600, "moon"));
        Assert.Contains("moon", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Prediction_without_a_probe_is_rejected()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);

        var exception = Assert.Throws<InvalidOperationException>(() => simulation.Predict(3600));
        Assert.Contains("пробного тела", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Prediction_rejects_a_negative_or_non_finite_horizon()
    {
        var simulation = Simulation.Create(PerihelionWorld, SandboxScenario.Seed);

        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.Predict(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.Predict(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.Predict(double.PositiveInfinity));
    }
}
