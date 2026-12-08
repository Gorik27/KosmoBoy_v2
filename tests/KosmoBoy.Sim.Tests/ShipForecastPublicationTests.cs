using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Характеризационные тесты публикации прогноза корабля (тикет 109): синхронный путь
/// (PredictShip / PredictShipBallistic / PredictShipNodePreview) и фоновый (CaptureXxxShipForecastJob
/// + ShipForecastProducer.Produce) на одном и том же мире публикуют одинаковые линии и одинаково
/// реагируют на поводы пересборки. Бывшие Known_-расхождения (тикеты 109 и 111) закрыты в
/// тикете 112 — тестов с префиксом не осталось.
/// </summary>
public sealed class ShipForecastPublicationTests
{
    private const double HourSec = 3600;
    private const string Hash = "publication-hash";

    /// <summary>Низкая околоземная орбита 7·10⁶ м и звездная орбита — мир двух кораблей,
    /// как в тестах рамок. Низкая орбита нужна дрейф-тесту: мелкий шаг узлов держит
    /// закэшированное будущее и за концом прожига.</summary>
    private static Simulation CircularEarthOrbit() => Simulation.Create(
        SensorScenarios.TwoShips(
            "forecast-publication",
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

    /// <summary>Часы без бюджета: монотонные секунды, которые не истекают — продление идёт до горизонта,
    /// детерминированно, без бюджета секунд реального времени.</summary>
    private static Func<double> NoBudgetClock() => () => 0;

    private static ShipForecastJob CaptureJob(
        Simulation simulation,
        string approachBodyId,
        double horizonSec,
        Func<double>? clock = null) =>
        simulation.CaptureShipForecastJob(
            ShipOrders.Player, approachBodyId, horizonSec, Hash, wallClockSec: clock ?? NoBudgetClock());

    /// <summary>Часы, истекающие на первом шаге продления: линия публикуется частично.</summary>
    private static Func<double> ExhaustedClock() =>
        LazyByCall(() => 1e9);

    private static Func<double> LazyByCall(Func<double> afterFirst)
    {
        var calls = 0;
        return () => calls++ == 0 ? 0 : afterFirst();
    }

    private static int PlayerGeneration(Simulation simulation) =>
        simulation.Snapshot().TrajectoryGenerations[0];

    /// <summary>
    /// Сравнить две публикации как одну линию: число узлов, времена, состояния (с допуском),
    /// рамка, поколение, стоп, шаги, покрытие, горизонт и сегменты. AnchorStateHash не
    /// сравнивается — фоновый путь берёт его у вызывающего.
    /// </summary>
    private static void AssertSameLine(
        ShipPrediction expected,
        ShipPrediction actual,
        bool ignoreStepCount = false,
        bool ignoreGeneration = false)
    {
        Assert.True(
            expected.Nodes.Count == actual.Nodes.Count,
            $"Число узлов: {expected.Nodes.Count} против {actual.Nodes.Count}; " +
            $"последние моменты {expected.Nodes[^1].GameTimeSec} и {actual.Nodes[^1].GameTimeSec}.");
        Assert.Equal(expected.HorizonEndGameTimeSec, actual.HorizonEndGameTimeSec, 6);
        Assert.Equal(expected.ComputedUntilGameTimeSec, actual.ComputedUntilGameTimeSec, 6);
        Assert.Equal(expected.FrameBodyId, actual.FrameBodyId);
        if (!ignoreGeneration)
        {
            Assert.Equal(expected.Generation, actual.Generation);
        }
        Assert.Equal(expected.Stop, actual.Stop);
        if (!ignoreStepCount)
        {
            Assert.Equal(expected.StepCount, actual.StepCount);
        }

        Assert.Equal(expected.Segments.Count, actual.Segments.Count);
        Assert.Equal(expected.ApproachBodyId, actual.ApproachBodyId);
        Assert.Equal(expected.Events.Count, actual.Events.Count);

        for (var index = 0; index < expected.Nodes.Count; index++)
        {
            var a = expected.Nodes[index];
            var b = actual.Nodes[index];
            Assert.Equal(a.GameTimeSec, b.GameTimeSec, 6);
            Assert.True(
                a.State.Motion.PositionM.DistanceTo(b.State.Motion.PositionM) <= 1e-6,
                $"Узел {index}: позиции разошлись на {a.State.Motion.PositionM.DistanceTo(b.State.Motion.PositionM)} м.");
            Assert.True(
                a.State.Motion.VelocityMS.DistanceTo(b.State.Motion.VelocityMS) <= 1e-6,
                $"Узел {index}: скорости разошлись.");
            Assert.Equal(a.RelativePositionM.X, b.RelativePositionM.X, 6);
            Assert.Equal(a.RelativePositionM.Y, b.RelativePositionM.Y, 6);
        }

        for (var index = 0; index < expected.Segments.Count; index++)
        {
            Assert.Equal(expected.Segments[index].StartIndex, actual.Segments[index].StartIndex);
            Assert.Equal(expected.Segments[index].NodeCount, actual.Segments[index].NodeCount);
        }
    }

    // ------------------------------------------------------------------
    // 1. Паритет линий.
    // ------------------------------------------------------------------

    [Fact]
    public void Computed_line_parity_without_planned_orders()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 4 * HourSec;

        var sync = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");
        var job = CaptureJob(simulation, "earth", HorizonSec);
        var background = new ShipForecastProducer().Produce(job);

        AssertSameLine(sync, background);
    }

    [Fact]
    public void Computed_line_parity_with_planned_orders()
    {
        var simulation = CircularEarthOrbit();
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        const double HorizonSec = 4 * HourSec;

        var sync = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");
        var job = CaptureJob(simulation, "earth", HorizonSec);
        var background = new ShipForecastProducer().Produce(job);

        AssertSameLine(sync, background);
    }

    [Fact]
    public void Ballistic_line_parity_during_a_burn()
    {
        var simulation = CircularEarthOrbit();
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        SandboxScenario.AdvanceThrough(simulation, 900);
        const double HorizonSec = 2 * HourSec;

        var sync = simulation.PredictShipBallistic(ShipOrders.Player, HorizonSec);
        var job = simulation.CaptureBallisticShipForecastJob(
            ShipOrders.Player, HorizonSec, Hash, wallClockSec: NoBudgetClock());
        var background = new ShipForecastProducer().Produce(job);

        AssertSameLine(sync, background);
    }

    [Fact]
    public void Ballistic_line_parity_without_planned_orders()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;

        var sync = simulation.PredictShipBallistic(ShipOrders.Player, HorizonSec);
        var job = simulation.CaptureBallisticShipForecastJob(
            ShipOrders.Player, HorizonSec, Hash, wallClockSec: NoBudgetClock());
        var background = new ShipForecastProducer().Produce(job);

        AssertSameLine(sync, background);
    }

    [Fact]
    public void Node_preview_line_parity()
    {
        var simulation = CircularEarthOrbit();
        const double NodeTime = 3_000;
        const double HorizonSec = 6 * HourSec;
        var maneuver = Simulation.BuildNodePreviewManeuver(
            0,
            NodeTime - 60,
            NodeTime,
            ManeuverNodeMath.BuildOrders(NodeTime, 300, 0, TestNodeFrames.Earth(new Vec2(3_000, 0)), NodeTime - 60)!);

        var sync = simulation.PredictShipNodePreview(
            ShipOrders.Player, HorizonSec, maneuver, "node-1");
        var job = simulation.CaptureNodePreviewShipForecastJob(
            ShipOrders.Player, HorizonSec, maneuver, "node-1", Hash, wallClockSec: NoBudgetClock());
        var background = new ShipForecastProducer().Produce(job);

        AssertSameLine(sync, background);
    }

    [Fact]
    public void Node_preview_line_parity_with_planned_orders()
    {
        var simulation = CircularEarthOrbit();
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        const double NodeTime = 4_200;
        const double HorizonSec = 8 * HourSec;
        var maneuver = Simulation.BuildNodePreviewManeuver(
            0,
            NodeTime - 60,
            NodeTime,
            ManeuverNodeMath.BuildOrders(NodeTime, 300, 0, TestNodeFrames.Earth(new Vec2(3_000, 0)), NodeTime - 60)!);

        var sync = simulation.PredictShipNodePreview(
            ShipOrders.Player, HorizonSec, maneuver, "node-1");
        var job = simulation.CaptureNodePreviewShipForecastJob(
            ShipOrders.Player, HorizonSec, maneuver, "node-1", Hash, wallClockSec: NoBudgetClock());
        var background = new ShipForecastProducer().Produce(job);

        AssertSameLine(sync, background);
    }

    // ------------------------------------------------------------------
    // 2. Поводы пересборки одинаковы: опубликованная линия совпадает с линией,
    //    посчитанной «с нуля».
    // ------------------------------------------------------------------

    [Fact]
    public void Background_line_matches_fresh_after_generation_change()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        var producer = new ShipForecastProducer();

        var first = producer.Produce(CaptureJob(simulation, "earth", HorizonSec));
        Assert.True(first.Nodes.Count > 0);

        // Принят приказ — поколение поднялось, кэш продюсера пересобирается с якоря.
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        var rebuilt = producer.Produce(CaptureJob(simulation, "earth", HorizonSec));
        var fresh = new ShipForecastProducer().Produce(CaptureJob(simulation, "earth", HorizonSec));

        Assert.True(rebuilt.Nodes[^1].GameTimeSec >= first.Nodes[^1].GameTimeSec - 1);
        AssertSameLine(fresh, rebuilt);
    }

    [Fact]
    public void Background_line_matches_fresh_after_approach_body_change()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        var producer = new ShipForecastProducer();

        _ = producer.Produce(CaptureJob(simulation, "earth", HorizonSec));
        var rebuilt = producer.Produce(CaptureJob(simulation, "mars", HorizonSec));
        var fresh = new ShipForecastProducer().Produce(CaptureJob(simulation, "mars", HorizonSec));

        Assert.Equal("mars", rebuilt.ApproachBodyId);
        AssertSameLine(fresh, rebuilt);
    }

    [Fact]
    public void Background_line_matches_fresh_after_frame_body_rebase_without_reintegration()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        var producer = new ShipForecastProducer();

        _ = producer.Produce(simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", HorizonSec, Hash, wallClockSec: NoBudgetClock(), frameBodyId: "earth"));
        var sun = producer.Produce(simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", HorizonSec, Hash, wallClockSec: NoBudgetClock(), frameBodyId: "sun"));

        // Перебаза по эфемеридам: переинтегрирования нет — число узлов и времена сохраняются.
        var fresh = new ShipForecastProducer().Produce(simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", HorizonSec, Hash, wallClockSec: NoBudgetClock(), frameBodyId: "sun"));
        Assert.Equal("sun", sun.FrameBodyId);
        AssertSameLine(fresh, sun, ignoreStepCount: true);
    }

    [Fact]
    public void Background_line_matches_fresh_after_rebuild_key_change()
    {
        var simulation = CircularEarthOrbit();
        const double NodeTime = 3_000;
        const double HorizonSec = 6 * HourSec;
        var producer = new ShipForecastProducer();

        ShipManeuver Maneuver(double dv) => Simulation.BuildNodePreviewManeuver(
            0, NodeTime - 60, NodeTime,
            ManeuverNodeMath.BuildOrders(NodeTime, dv, 0, TestNodeFrames.Earth(new Vec2(3_000, 0)), NodeTime - 60)!);

        _ = producer.Produce(simulation.CaptureNodePreviewShipForecastJob(
            ShipOrders.Player, HorizonSec, Maneuver(300), "node-1", Hash, wallClockSec: NoBudgetClock()));
        var rebuilt = producer.Produce(simulation.CaptureNodePreviewShipForecastJob(
            ShipOrders.Player, HorizonSec, Maneuver(900), "node-2", Hash, wallClockSec: NoBudgetClock()));
        var fresh = new ShipForecastProducer().Produce(simulation.CaptureNodePreviewShipForecastJob(
            ShipOrders.Player, HorizonSec, Maneuver(900), "node-2", Hash, wallClockSec: NoBudgetClock()));

        AssertSameLine(fresh, rebuilt);
    }

    [Fact]
    public void Background_line_matches_fresh_after_thrust_mode_change_at_anchor()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        var producer = new ShipForecastProducer();

        _ = producer.Produce(CaptureJob(simulation, "earth", HorizonSec));

        // Ручной двигатель включён с дросселем: режим тяги сменился без смены поколения.
        simulation.Submit(ShipOrders.EngineToggle());
        simulation.Submit(ShipOrders.SetThrottle("up"));
        SandboxScenario.AdvanceThrough(simulation, 5);
        var rebuilt = producer.Produce(CaptureJob(simulation, "earth", HorizonSec));
        var fresh = new ShipForecastProducer().Produce(CaptureJob(simulation, "earth", HorizonSec));

        AssertSameLine(fresh, rebuilt);
    }

    // ------------------------------------------------------------------
    // 3. Известное расхождение — дрейф баллистической дуги после ручного прожига.
    // ------------------------------------------------------------------

    [Fact]
    public void Ballistic_line_after_manual_burn_matches_a_fresh_line_on_both_paths()
    {
        // Пункт 3 тикета 109, охарактеризованный результат: ручной прожиг накапливает Δv сверх
        // допуска продюсера (0,5 м/с, тикет 62), но расхождения путей нет — принятый приказ
        // ручного двигателя срезает хвост синхронного кэша (InvalidateShipForecast), поэтому
        // синхронный путь тоже строит линию с якоря; фоновый путь пересобирает кэш по своему
        // зеркалу полей. Обе линии совпадают со свежей.
        var drifted = CircularEarthOrbit();
        var reference = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;

        // Прогрев обоих путей до прожига: дальше оба обязаны отреагировать на накопленный Δv.
        var producer = new ShipForecastProducer();
        _ = drifted.PredictShipBallistic(ShipOrders.Player, HorizonSec);
        _ = producer.Produce(drifted.CaptureBallisticShipForecastJob(
            ShipOrders.Player, HorizonSec, Hash, wallClockSec: NoBudgetClock()));

        drifted.Submit(ShipOrders.EngineToggle());
        drifted.Submit(ShipOrders.SetThrottle("up"));
        SandboxScenario.AdvanceThrough(drifted, 30);
        SandboxScenario.AdvanceThrough(reference, 30);

        var state = Assert.Single(
            drifted.Snapshot().Ships, ship => ship.State.Side == ShipOrders.Player).State;
        Assert.True(
            state.Manual is { EngineOn: true, Throttle: > 0 }, "Ожидался ручной прожиг.");
        var refState = Assert.Single(
            reference.Snapshot().Ships, ship => ship.State.Side == ShipOrders.Player).State;
        var driftMS = state.Motion.VelocityMS.DistanceTo(refState.Motion.VelocityMS);
        Assert.True(driftMS > 0.5, $"Прожиг не накопил допуск Δv: {driftMS} м/с.");

        var sync = drifted.PredictShipBallistic(ShipOrders.Player, HorizonSec);
        var background = producer.Produce(drifted.CaptureBallisticShipForecastJob(
            ShipOrders.Player, HorizonSec, Hash, wallClockSec: NoBudgetClock()));
        var fresh = new ShipForecastProducer().Produce(drifted.CaptureBallisticShipForecastJob(
            ShipOrders.Player, HorizonSec, Hash, wallClockSec: NoBudgetClock()));

        // Оба пути совпадают со свежей линией того же мира.
        AssertSameLine(fresh, background);
        AssertSameLine(fresh, sync);
    }

    // ------------------------------------------------------------------
    // 4. Известное расхождение — опубликованный синхронный прогноз после среза хвоста приказом.
    // ------------------------------------------------------------------

    [Fact]
    public void Published_sync_prediction_after_order_tail_slice_keeps_view_and_segments_consistent()
    {
        // Принятый приказ срезает хвост синхронного кэша. Ранее опубликованный прогноз —
        // вид кэша (тикет 112): перечисление сегментов не бросает исключений, а сумма
        // сегментов совпадает с сузившимся видом узлов — сегменты не ссылаются за пределы
        // Nodes.Count.
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 600 * HourSec; // больше одного сегмента (256 узлов)

        var published = simulation.PredictShip(ShipOrders.Player, HorizonSec);
        var segmentsTotalBefore = published.Segments.Sum(segment => segment.NodeCount);
        Assert.True(
            published.Segments.Count > 1,
            $"Линия короче одного сегмента: узлов {published.Nodes.Count}, сегментов {published.Segments.Count}, " +
            $"покрытие до {published.ComputedUntilGameTimeSec} из {published.HorizonEndGameTimeSec}, стоп {published.Stop}.");

        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));

        var countAfter = published.Nodes.Count;
        var segmentsTotalAfter = 0;
        foreach (var segment in published.Segments)
        {
            for (var index = segment.StartIndex; index < segment.StartIndex + segment.NodeCount; index++)
            {
                // Сегменты не ссылаются за концом срезанного вида узлов.
                _ = published.Nodes[index].GameTimeSec;
            }

            segmentsTotalAfter += segment.NodeCount;
        }

        Assert.True(countAfter < segmentsTotalBefore, "Вид узлов не сузился после среза хвоста.");
        Assert.Equal(countAfter, segmentsTotalAfter);
    }

    // ------------------------------------------------------------------
    // 5. Копирование узлов.
    // ------------------------------------------------------------------

    [Fact]
    public void Sync_path_repeat_call_on_pause_does_not_allocate_with_node_count()
    {
        // Синхронный путь публикует вид кэша без копирования: аллокация повторного вызова
        // на паузе не растёт с числом узлов линии. Сравниваем короткую и длинную линии.
        var simulation = CircularEarthOrbit();
        const double ShortHorizonSec = 2 * HourSec;
        const double LongHorizonSec = 200 * HourSec;

        _ = simulation.PredictShip(ShipOrders.Player, ShortHorizonSec);
        _ = simulation.PredictShip(ShipOrders.Player, LongHorizonSec);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var before = GC.GetAllocatedBytesForCurrentThread();
        _ = simulation.PredictShip(ShipOrders.Player, ShortHorizonSec);
        var shortDelta = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        var longLine = simulation.PredictShip(ShipOrders.Player, LongHorizonSec);
        var longDelta = GC.GetAllocatedBytesForCurrentThread() - before;

        // Копирование узлов давало бы ~64 байт на узел: длинная линия (десятки тысяч узлов)
        // платила бы в десятки раз больше короткой. Вид без копирования стоит примерно столько же.
        var nodesPerShort = simulation.PredictShip(ShipOrders.Player, ShortHorizonSec).Nodes.Count;
        var ratio = (double)longDelta / Math.Max(shortDelta, 1);
        Assert.True(
            ratio < 5,
            $"Аллокация повторного вызова растёт с числом узлов: длинная/короткая = {ratio:0.0} " +
            $"(узлов {longLine.Nodes.Count} против {nodesPerShort}).");
    }

    [Fact]
    public void Background_path_published_prediction_is_a_copy_and_survives_next_produce()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        var producer = new ShipForecastProducer();

        var first = producer.Produce(CaptureJob(simulation, "earth", HorizonSec));
        var firstNodes = first.Nodes.Select(node => (node.GameTimeSec, node.State.Motion.PositionM)).ToList();

        // Следующий Produce с другим срезом (укороченный горизонт) не трогает прежнюю публикацию:
        // узлы — копия массива, а не вид кэша продюсера.
        var second = producer.Produce(simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", HorizonSec / 2, Hash, wallClockSec: NoBudgetClock()));

        Assert.NotSame(first, second);
        Assert.True(first.Nodes.Count > second.Nodes.Count);
        for (var index = 0; index < second.Nodes.Count; index++)
        {
            Assert.Equal(firstNodes[index].GameTimeSec, first.Nodes[index].GameTimeSec, 6);
            Assert.Equal(
                firstNodes[index].PositionM.X, first.Nodes[index].State.Motion.PositionM.X, 6);
            Assert.Equal(
                firstNodes[index].PositionM.Y, first.Nodes[index].State.Motion.PositionM.Y, 6);
        }
    }

    // ------------------------------------------------------------------
    // 6. Поколение и «прогноз устарел».
    // ------------------------------------------------------------------

    [Fact]
    public void Sync_line_is_stale_while_the_tail_is_rebuilt_and_fresh_when_complete()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        var generationBefore = PlayerGeneration(simulation);

        _ = simulation.PredictShip(ShipOrders.Player, HorizonSec);
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        Assert.True(PlayerGeneration(simulation) > generationBefore, "Приказ не поднял поколение.");

        // Хвост после изменения достраивается малым бюджетом шагов: линия помечается «устарел».
        var partial = simulation.PredictShip(ShipOrders.Player, HorizonSec, stepBudget: 4);
        Assert.True(
            partial.ComputedUntilGameTimeSec < partial.HorizonEndGameTimeSec - 1,
            "Малый бюджет шагов всё покрыл горизонт — частичная линия не получена.");
        Assert.Equal(generationBefore, partial.Generation);
        Assert.NotEqual(PredictionStop.ReachedHorizon, partial.Stop);

        // Достройка без бюджета: покрытие полное — поколение равно текущему.
        var complete = simulation.PredictShip(ShipOrders.Player, HorizonSec);
        Assert.Equal(PredictionStop.ReachedHorizon, complete.Stop);
        Assert.Equal(PlayerGeneration(simulation), complete.Generation);
    }

    [Fact]
    public void Background_partial_line_after_generation_change_carries_the_previous_generation()
    {
        // Пarity с синхронным путём (тикет 112): после смены поколения фоновый продюсер
        // пересобирает кэш с якоря; пока пересборка не покрыла горизонт, публикация
        // отвечает прежнему поколению — «прогноз устарел» показывается и на фоновом пути.
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        var producer = new ShipForecastProducer();
        var generationBefore = PlayerGeneration(simulation);

        _ = producer.Produce(CaptureJob(simulation, "earth", HorizonSec));

        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        Assert.True(PlayerGeneration(simulation) > generationBefore, "Приказ не поднял поколение.");

        var partial = producer.Produce(simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", HorizonSec, Hash, wallClockSec: ExhaustedClock()));
        Assert.True(
            partial.ComputedUntilGameTimeSec < partial.HorizonEndGameTimeSec - 1,
            "Истёкший бюджет всё покрыл горизонт — частичная линия не получена.");
        Assert.Equal(generationBefore, partial.Generation);

        // Достройка без бюджета: полное покрытие, линия достигает горизонта.
        var complete = producer.Produce(CaptureJob(simulation, "earth", HorizonSec));
        Assert.Equal(PredictionStop.ReachedHorizon, complete.Stop);
        Assert.Equal(PlayerGeneration(simulation), complete.Generation);
    }

    /// <summary>
    /// Паритет путей на плановом манёвре (тикет 117, пункт 2): фоновый путь
    /// (ShipForecastProducer.Produce) и синхронный (Simulation.PredictShip) на одном и том же
    /// мире с отложенным прожигом публикуют одну линию целиком (AssertSameLine) и одну и ту же
    /// таблицу переходов фаз манёвра в узлах — «момент → фаза», от Waiting до Completed.
    /// </summary>
    [Fact]
    public void Background_line_matches_sync_on_maneuver_phase_transitions_for_a_planned_maneuver()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        simulation.AdvanceTo(120);

        var background = new ShipForecastProducer().Produce(CaptureJob(simulation, "earth", HorizonSec));
        var sync = simulation.PredictShip(ShipOrders.Player, HorizonSec, "earth");

        AssertSameLine(sync, background);

        var backgroundTransitions = ManeuverPhaseTransitions(background);
        Assert.Equal(ManeuverPhaseTransitions(sync), backgroundTransitions);
        Assert.Equal(
            new[]
            {
                ManeuverPhase.Waiting,
                ManeuverPhase.Turning,
                ManeuverPhase.Holding,
                ManeuverPhase.Burning,
                ManeuverPhase.Completed,
            },
            backgroundTransitions.Select(transition => transition.Phase).ToArray());
    }

    /// <summary>Таблица «момент → фаза» по узлам линии: первый узел каждой смены фазы маневра
    /// (то же чтение, что в тестах тикетов 114 и 116); узлы без маневра в таблицу не входят.</summary>
    private static List<(double TimeSec, ManeuverPhase Phase)> ManeuverPhaseTransitions(ShipPrediction line)
    {
        var transitions = new List<(double TimeSec, ManeuverPhase Phase)>();
        ManeuverPhase? previous = null;
        foreach (var node in line.Nodes)
        {
            var phase = node.State.Maneuver?.Phase;
            if (phase is null || phase == previous)
            {
                continue;
            }

            transitions.Add((node.GameTimeSec, phase.Value));
            previous = phase;
        }

        return transitions;
    }
}
