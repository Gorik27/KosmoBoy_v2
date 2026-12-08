using System.Collections;
using System.Reflection;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Тесты конвейера публикации в кэше прогноза корабля (тикет 110): срез хвоста приказом,
/// срез по горизонту, продление в бюджете с учётом поколения и сборка ShipPrediction
/// выполняются методами <see cref="ShipForecastCache"/>. Кэш берётся из синхронного пути
/// (рефлексией по приватному словарю Simulation), строитель — из снятого задания:
/// <see cref="Simulation.CaptureShipForecastJob"/> отдаёт тот же экземпляр
/// <see cref="ShipForecastBuilder"/>, которым пользуется PredictShipCore.
/// </summary>
public sealed class ShipForecastCachePipelineTests
{
    private const double HourSec = 3600;
    private const string Hash = "pipeline-hash";

    /// <summary>Мир двух кораблей, как в тестах публикации прогноза (тикет 109).</summary>
    private static Simulation CircularEarthOrbit() => Simulation.Create(
        SensorScenarios.TwoShips(
            "forecast-pipeline",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: 7e6,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 0),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1)),
        SandboxScenario.Seed);

    /// <summary>Часы без бюджета: монотонные секунды, которые не истекают.</summary>
    private static Func<double> NoBudgetClock() => () => 0;

    /// <summary>Часы, истекающие на первом шаге продления: хвост обрывается со стопом StepBudget.</summary>
    private static Func<double> ExhaustedClock()
    {
        var calls = 0;
        return () => calls++ == 0 ? 0 : 1e9;
    }

    private static int PlayerGeneration(Simulation simulation) =>
        simulation.Snapshot().TrajectoryGenerations[0];

    /// <summary>Кэш расчётной линии игрока из синхронного словаря Simulation.</summary>
    private static ShipForecastCache PlayerCache(Simulation simulation)
    {
        var field = typeof(Simulation).GetField("_shipForecastCaches", BindingFlags.NonPublic | BindingFlags.Instance)
                    ?? throw new InvalidOperationException("The forecast cache dictionary field is missing.");
        var caches = (IDictionary)field.GetValue(simulation)!;
        foreach (DictionaryEntry entry in caches)
        {
            var cache = (ShipForecastCache)entry.Value!;
            if (cache.Side == ShipOrders.Player && cache.ApproachBodyId == "earth")
            {
                return cache;
            }
        }

        throw new InvalidOperationException("No player computed-line cache.");
    }

    private static ShipForecastBuilder Builder(Simulation simulation) =>
        simulation.CaptureShipForecastJob(ShipOrders.Player, "earth", HourSec, Hash).Builder;

    private static ShipModel Model(Simulation simulation) =>
        simulation.CaptureShipForecastJob(ShipOrders.Player, "earth", HourSec, Hash).Model;

    private static EventBody EarthBody(ShipForecastBuilder builder) => builder.Catalog.Require("earth");

    private static ShipManeuver TailManeuver(double nodeTimeSec) =>
        Simulation.BuildNodePreviewManeuver(
            0,
            nodeTimeSec - 60,
            nodeTimeSec,
            ManeuverNodeMath.BuildOrders(nodeTimeSec, 300, 0, TestNodeFrames.Earth(new Vec2(3_000, 0)), nodeTimeSec - 60)!);

    // ------------------------------------------------------------------
    // Срез хвоста приказом (SliceTail).
    // ------------------------------------------------------------------

    [Fact]
    public void Tail_slice_with_a_restart_state_starts_the_tail_from_a_new_node()
    {
        var simulation = CircularEarthOrbit();
        var prediction = simulation.PredictShip(ShipOrders.Player, 4 * HourSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var cache = PlayerCache(simulation);
        var builder = Builder(simulation);
        var last = cache.Nodes[^1];

        cache.SliceTail(builder, last.GameTimeSec, last.State, tailManeuver: null, PlayerGeneration(simulation) + 1);

        // Хвост начинается заново с узла в точке изменения: тот же момент, покрытие — точка изменения.
        Assert.Equal(last.GameTimeSec, cache.Nodes[^1].GameTimeSec);
        Assert.Equal(last.GameTimeSec, cache.CoveredUntilGameTimeSec);
    }

    [Fact]
    public void Tail_slice_with_a_tail_maneuver_reanchors_coverage_on_the_last_node()
    {
        var simulation = CircularEarthOrbit();
        var prediction = simulation.PredictShip(ShipOrders.Player, 4 * HourSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var cache = PlayerCache(simulation);
        var builder = Builder(simulation);
        var last = cache.Nodes[^1];
        var changePoint = last.GameTimeSec + 300;
        var maneuver = TailManeuver(changePoint);

        cache.SliceTail(builder, changePoint, restartState: null, maneuver, PlayerGeneration(simulation) + 1);

        // Берег до начала разворота не изменился: маневр встал на последний сохранённый узел,
        // покрытие — момент этого узла.
        Assert.Equal(last.GameTimeSec, cache.Nodes[^1].GameTimeSec);
        Assert.Equal(maneuver, cache.Nodes[^1].State.Maneuver);
        Assert.Equal(last.GameTimeSec, cache.CoveredUntilGameTimeSec);
    }

    [Fact]
    public void Tail_slice_without_a_restart_truncates_the_tail()
    {
        var simulation = CircularEarthOrbit();
        var prediction = simulation.PredictShip(ShipOrders.Player, 4 * HourSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var cache = PlayerCache(simulation);
        var builder = Builder(simulation);
        var countBefore = cache.Nodes.Count;
        Assert.True(countBefore > 4, "Ожидалась длинная линия, а не голый якорь.");
        var changePoint = cache.Nodes[^4].GameTimeSec + 1;

        cache.SliceTail(builder, changePoint, restartState: null, tailManeuver: null, PlayerGeneration(simulation));

        // Три последних узла выброшены, покрытие — последний сохранённый узел.
        Assert.Equal(countBefore - 3, cache.Nodes.Count);
        Assert.All(cache.Nodes, node => Assert.True(node.GameTimeSec < changePoint));
        Assert.Equal(cache.Nodes[^1].GameTimeSec, cache.CoveredUntilGameTimeSec);
    }

    [Fact]
    public void Tail_slice_before_the_anchor_empties_the_cache()
    {
        var simulation = CircularEarthOrbit();
        var prediction = simulation.PredictShip(ShipOrders.Player, 4 * HourSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var cache = PlayerCache(simulation);
        var builder = Builder(simulation);

        cache.SliceTail(builder, 0, restartState: null, tailManeuver: null, PlayerGeneration(simulation));

        // Узлов не осталось: следующий прогноз пересоберёт кэш от показанного состояния.
        Assert.Empty(cache.Nodes);
        Assert.Empty(cache.Events);
        Assert.Equal(double.NegativeInfinity, cache.CoveredUntilGameTimeSec);
    }

    [Fact]
    public void Tail_slice_keeps_the_complete_generation_while_coverage_reaches_the_horizon()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 4 * HourSec;
        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var cache = PlayerCache(simulation);
        var builder = Builder(simulation);
        var oldGeneration = PlayerGeneration(simulation);
        Assert.Equal(HorizonSec, cache.LastHorizonEndGameTimeSec, 6);

        // Покрытие всё ещё достаёт до запрошенного горизонта — линия целиком отвечает новому
        // поколению.
        cache.SliceTail(builder, cache.Nodes[^1].GameTimeSec + 1, null, null, oldGeneration + 1);
        Assert.Equal(oldGeneration + 1, cache.CompleteGeneration);
    }

    [Fact]
    public void Tail_slice_drops_the_complete_generation_when_the_tail_is_cut()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 4 * HourSec;
        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var cache = PlayerCache(simulation);
        var builder = Builder(simulation);
        var oldGeneration = PlayerGeneration(simulation);

        // Срез у середины линии: покрытие больше не достаёт до горизонта.
        cache.SliceTail(builder, cache.Nodes[^1].GameTimeSec - 2 * HourSec, null, null, oldGeneration + 1);
        Assert.True(cache.CoveredUntilGameTimeSec < cache.LastHorizonEndGameTimeSec);
        Assert.Equal(oldGeneration, cache.CompleteGeneration);
    }

    // ------------------------------------------------------------------
    // Срез по горизонту (TrimToHorizon).
    // ------------------------------------------------------------------

    [Fact]
    public void Trim_to_horizon_keeps_the_prefix_within_the_horizon()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 4 * HourSec;
        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var cache = PlayerCache(simulation);

        var (nodeCount, eventCount) = cache.TrimToHorizon(HorizonSec);
        Assert.Equal(prediction.Nodes.Count, nodeCount);
        Assert.Equal(prediction.Events.Count, eventCount);

        var shortHorizon = HorizonSec / 2;
        (nodeCount, eventCount) = cache.TrimToHorizon(shortHorizon);
        // Подсчёт вручную: узлы и события внутри горизонта, якорь всегда остаётся.
        var expectedNodes = 0;
        foreach (var node in cache.Nodes)
        {
            if (node.GameTimeSec <= shortHorizon + 1e-9)
            {
                expectedNodes++;
            }
        }

        Assert.True(expectedNodes >= 1);
        Assert.Equal(expectedNodes, nodeCount);
        Assert.True(nodeCount < cache.Nodes.Count);
        var expectedEvents = 0;
        foreach (var item in cache.Events)
        {
            if (item.GameTimeSec <= shortHorizon + 1e-9)
            {
                expectedEvents++;
            }
        }

        Assert.Equal(expectedEvents, eventCount);
    }

    // ------------------------------------------------------------------
    // Продление в бюджете с учётом поколения (ExtendToHorizon).
    // ------------------------------------------------------------------

    [Fact]
    public void Extend_to_horizon_marks_completion_only_at_full_coverage()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 4 * HourSec;
        var builder = Builder(simulation);
        var model = Model(simulation);
        var body = EarthBody(builder);
        var g0 = PlayerGeneration(simulation);
        var full = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, full.Stop);
        var cache = PlayerCache(simulation);

        // Смена поколения: срез хвоста приказом режет линию, хвост недостроен.
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        SandboxScenario.AdvanceThrough(simulation, 900);
        var g1 = PlayerGeneration(simulation);
        Assert.True(g1 > g0);
        var partial = simulation.PredictShip(
            ShipOrders.Player, HorizonSec, "earth",
            wallClockBudgetSec: 1e-6, wallClockSec: ExhaustedClock());
        Assert.Equal(PredictionStop.StepBudget, partial.Stop);
        Assert.True(partial.Generation < g1, "Недостроенный хвост обязан отвечать старому поколению.");

        // Бюджет снова истёк: продление было, покрытия нет, поколение полноты не тронулось.
        var horizonEnd = partial.HorizonEndGameTimeSec;
        var (extended, complete) = cache.ExtendToHorizon(
            builder, model, horizonEnd, body, stepBudget: null,
            wallClockBudgetSec: 1e-6, wallClockSec: ExhaustedClock(), currentGeneration: g1);
        Assert.True(extended);
        Assert.False(complete);
        Assert.Equal(g0, cache.CompleteGeneration);

        // Полное продление: покрытие ещё не доставало до горизонта, продление было
        // и достигло его — поколение полноты стало текущим.
        (extended, complete) = cache.ExtendToHorizon(
            builder, model, horizonEnd, body, stepBudget: null,
            wallClockBudgetSec: null, wallClockSec: null, currentGeneration: g1);
        Assert.True(extended);
        Assert.True(complete);
        Assert.Equal(g1, cache.CompleteGeneration);
    }

    // ------------------------------------------------------------------
    // Сборка ShipPrediction (AssemblePrediction).
    // ------------------------------------------------------------------

    [Fact]
    public void Assemble_prediction_reports_the_generation_of_complete_coverage()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 4 * HourSec;
        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var cache = PlayerCache(simulation);
        var currentGeneration = PlayerGeneration(simulation);

        var (nodeCount, eventCount) = cache.TrimToHorizon(HorizonSec);
        var assembled = cache.AssemblePrediction(
            prediction.AnchorGameTimeSec, prediction.AnchorStateHash, prediction.HorizonEndGameTimeSec,
            ShipOrders.Player, "earth", currentGeneration,
            complete: true, extended: false, nodeCount, eventCount);

        Assert.Equal(currentGeneration, assembled.Generation);
        Assert.Equal(PredictionStop.ReachedHorizon, assembled.Stop);
        Assert.Equal(0, assembled.StepCount);
        Assert.Equal(HorizonSec, assembled.ComputedUntilGameTimeSec, 6);
        Assert.Equal(nodeCount, assembled.Nodes.Count);
        Assert.Equal(eventCount, assembled.Events.Count);
        Assert.Equal(cache.FrameBody.Id, assembled.FrameBodyId);
        Assert.Equal("earth", assembled.ApproachBodyId);
        Assert.Equal(ShipOrders.Player, assembled.Side);
        Assert.Equal(nodeCount, prediction.Nodes.Count);
    }

    [Fact]
    public void Assemble_prediction_of_a_partial_line_keeps_the_stale_generation()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 4 * HourSec;
        var builder = Builder(simulation);
        var model = Model(simulation);
        var body = EarthBody(builder);
        var g0 = PlayerGeneration(simulation);
        var full = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");
        Assert.Equal(PredictionStop.ReachedHorizon, full.Stop);
        var cache = PlayerCache(simulation);

        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        SandboxScenario.AdvanceThrough(simulation, 900);
        var g1 = PlayerGeneration(simulation);
        var partial = simulation.PredictShip(
            ShipOrders.Player, HorizonSec, "earth",
            wallClockBudgetSec: 1e-6, wallClockSec: ExhaustedClock());
        Assert.Equal(PredictionStop.StepBudget, partial.Stop);

        var (nodeCount, eventCount) = cache.TrimToHorizon(partial.HorizonEndGameTimeSec);
        var assembled = cache.AssemblePrediction(
            partial.AnchorGameTimeSec, partial.AnchorStateHash, partial.HorizonEndGameTimeSec,
            ShipOrders.Player, "earth", g1,
            complete: false, extended: true, nodeCount, eventCount);

        Assert.Equal(g0, assembled.Generation);
        Assert.Equal(cache.LastStop, assembled.Stop);
        Assert.Equal(cache.LastStepCount, assembled.StepCount);
        Assert.Equal(Math.Min(cache.CoveredUntilGameTimeSec, partial.HorizonEndGameTimeSec),
            assembled.ComputedUntilGameTimeSec, 6);
        Assert.Equal(nodeCount, assembled.Nodes.Count);
    }
}
