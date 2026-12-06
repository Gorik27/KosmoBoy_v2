using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Характеризационные тесты тела рамки прогноза (тикет 121): контракт «одна линия — одна
/// рамка» с согласованностью относительных положений. Для шести точек входа (три синхронных:
/// PredictShip, PredictShipBallistic, PredictShipNodePreview и три фоновых через
/// ShipForecastProducer.Produce) проверяется, что FrameBodyId каждого узла равен рамке линии,
/// а node.State.Motion.PositionM − node.RelativePositionM совпадает с положением тела рамки
/// в момент узла (Simulation.BodyStateAtTime; звезда неподвижна в начале координат).
/// </summary>
public sealed class ShipForecastFrameRelativeTests
{
    private const double HourSec = 3600;
    private const string Hash = "frame-relative-hash";

    /// <summary>Допуск согласованности, м: погрешность округления double на межпланетных
    /// расстояниях (~10¹¹ м даёт ~2·10⁻⁵ м на операцию); 10⁻³ м покрывает её с запасом.</summary>
    private const double ConsistencyToleranceM = 1e-3;

    /// <summary>Низкая околоземная орбита: доминирующее тело — Земля (якорное правило).</summary>
    private static Simulation CircularEarthOrbit() => Simulation.Create(
        SensorScenarios.TwoShips(
            "forecast-frame-relative",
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

    private static Func<double> NoBudgetClock() => () => 0;

    private static ShipManeuver NodeManeuver() => Simulation.BuildNodePreviewManeuver(
        0,
        3_000 - 60,
        3_000,
        ManeuverNodeMath.BuildOrders(3_000, 300, 0, new Vec2(3_000, 0), 3_000 - 60)!);

    /// <summary>Положение тела рамки в момент узла: тело карты — по эфемериде, звезда — начало
    /// координат (звезда неподвижна).</summary>
    private static Vec2 FrameBodyPositionAt(Simulation simulation, string frameBodyId, double nodeTimeSec) =>
        frameBodyId == "sun"
            ? Vec2.Zero
            : simulation.BodyStateAtTime(frameBodyId, nodeTimeSec)!.Value.PositionM;

    /// <summary>Проверить линию: рамка единая, относительные положения согласованы с телом рамки.</summary>
    private static void AssertFrameConsistency(Simulation simulation, ShipPrediction prediction)
    {
        Assert.True(prediction.Nodes.Count > 0, "Линия без узлов.");
        Assert.All(prediction.Nodes, node => Assert.Equal(prediction.FrameBodyId, node.FrameBodyId));

        foreach (var node in prediction.Nodes)
        {
            var implied = node.State.Motion.PositionM - node.RelativePositionM;
            var body = FrameBodyPositionAt(simulation, prediction.FrameBodyId, node.GameTimeSec);
            var gap = implied.DistanceTo(body);
            Assert.True(
                gap <= ConsistencyToleranceM,
                $"Узел {node.GameTimeSec}s: рассогласование {gap} м " +
                $"(рамка {prediction.FrameBodyId}).");
        }
    }

    // ——— синхронные линии: явная рамка ———

    [Fact]
    public void Computed_line_relative_positions_match_the_frame_body()
    {
        var simulation = CircularEarthOrbit();

        var prediction = simulation.PredictShip(
            ShipOrders.Player, 4 * HourSec, frameBodyId: "earth");

        Assert.Equal("earth", prediction.FrameBodyId);
        AssertFrameConsistency(simulation, prediction);
    }

    [Fact]
    public void Ballistic_line_relative_positions_match_the_frame_body()
    {
        var simulation = CircularEarthOrbit();

        var prediction = simulation.PredictShipBallistic(
            ShipOrders.Player, 2 * HourSec, frameBodyId: "earth");

        Assert.Equal("earth", prediction.FrameBodyId);
        AssertFrameConsistency(simulation, prediction);
    }

    [Fact]
    public void Node_preview_line_relative_positions_match_the_frame_body()
    {
        var simulation = CircularEarthOrbit();

        var prediction = simulation.PredictShipNodePreview(
            ShipOrders.Player, 6 * HourSec, NodeManeuver(), "node-1", frameBodyId: "earth");

        Assert.Equal("earth", prediction.FrameBodyId);
        AssertFrameConsistency(simulation, prediction);
    }

    // ——— синхронные линии: рамка звезды ———

    [Fact]
    public void Star_frame_relative_positions_are_absolute_positions()
    {
        var simulation = CircularEarthOrbit();

        var prediction = simulation.PredictShip(
            ShipOrders.Player, 4 * HourSec, frameBodyId: "sun");

        // Звезда неподвижна в начале координат: относительные положения — мировые.
        Assert.All(prediction.Nodes, node =>
        {
            Assert.Equal("sun", node.FrameBodyId);
            Assert.Equal(
                node.State.Motion.PositionM.X, node.RelativePositionM.X, ConsistencyToleranceM);
            Assert.Equal(
                node.State.Motion.PositionM.Y, node.RelativePositionM.Y, ConsistencyToleranceM);
        });
    }

    // ——— фоновые задания: явная рамка ———

    [Fact]
    public void Background_computed_line_relative_positions_match_the_frame_body()
    {
        var simulation = CircularEarthOrbit();

        var job = simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", 4 * HourSec, Hash,
            wallClockSec: NoBudgetClock(), frameBodyId: "earth");
        var prediction = new ShipForecastProducer().Produce(job);

        Assert.Equal("earth", prediction.FrameBodyId);
        AssertFrameConsistency(simulation, prediction);
    }

    [Fact]
    public void Background_ballistic_line_relative_positions_match_the_frame_body()
    {
        var simulation = CircularEarthOrbit();

        var job = simulation.CaptureBallisticShipForecastJob(
            ShipOrders.Player, 2 * HourSec, Hash,
            wallClockSec: NoBudgetClock(), frameBodyId: "earth");
        var prediction = new ShipForecastProducer().Produce(job);

        Assert.Equal("earth", prediction.FrameBodyId);
        AssertFrameConsistency(simulation, prediction);
    }

    [Fact]
    public void Background_node_preview_line_relative_positions_match_the_frame_body()
    {
        var simulation = CircularEarthOrbit();

        var job = simulation.CaptureNodePreviewShipForecastJob(
            ShipOrders.Player, 6 * HourSec, NodeManeuver(), "node-1", Hash,
            wallClockSec: NoBudgetClock(), frameBodyId: "earth");
        var prediction = new ShipForecastProducer().Produce(job);

        Assert.Equal("earth", prediction.FrameBodyId);
        AssertFrameConsistency(simulation, prediction);
    }

    // ——— перебаза рамки без переинтегрирования ———

    [Fact]
    public void Rebase_keeps_world_positions_and_recomputes_relative_positions()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;

        var earth = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "earth");
        var sun = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "sun");

        Assert.Equal(earth.Nodes.Count, sun.Nodes.Count);
        for (var index = 0; index < sun.Nodes.Count; index++)
        {
            var before = earth.Nodes[index];
            var after = sun.Nodes[index];
            Assert.Equal(before.GameTimeSec, after.GameTimeSec, 9);
            Assert.True(
                before.State.Motion.PositionM.DistanceTo(after.State.Motion.PositionM)
                <= ConsistencyToleranceM,
                $"Узел {index}: мировое положение изменилось при перебазе рамки.");
            var implied = after.State.Motion.PositionM - after.RelativePositionM;
            Assert.True(
                implied.DistanceTo(FrameBodyPositionAt(simulation, "sun", after.GameTimeSec))
                <= ConsistencyToleranceM,
                $"Узел {index}: относительное положение не согласовано с новой рамкой.");
        }
    }

    [Fact]
    public void Background_rebase_keeps_world_positions_and_recomputes_relative_positions()
    {
        var simulation = CircularEarthOrbit();
        const double HorizonSec = 2 * HourSec;
        var producer = new ShipForecastProducer();

        ShipForecastJob CaptureJob(string frameBodyId) => simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", HorizonSec, Hash,
            wallClockSec: NoBudgetClock(), frameBodyId: frameBodyId);

        var earth = producer.Produce(CaptureJob("earth"));
        var sun = producer.Produce(CaptureJob("sun"));

        Assert.Equal(earth.Nodes.Count, sun.Nodes.Count);
        for (var index = 0; index < sun.Nodes.Count; index++)
        {
            var before = earth.Nodes[index];
            var after = sun.Nodes[index];
            Assert.Equal(before.GameTimeSec, after.GameTimeSec, 9);
            Assert.True(
                before.State.Motion.PositionM.DistanceTo(after.State.Motion.PositionM)
                <= ConsistencyToleranceM,
                $"Узел {index}: мировое положение изменилось при перебазе рамки.");
            var implied = after.State.Motion.PositionM - after.RelativePositionM;
            Assert.True(
                implied.DistanceTo(FrameBodyPositionAt(simulation, "sun", after.GameTimeSec))
                <= ConsistencyToleranceM,
                $"Узел {index}: относительное положение не согласовано с новой рамкой.");
            Assert.Equal("sun", after.FrameBodyId);
        }
    }

    // ——— неизвестный идентификатор ———

    [Fact]
    public void Unknown_frame_body_id_throws()
    {
        var simulation = CircularEarthOrbit();

        var exception = Assert.Throws<ArgumentException>(() =>
            simulation.PredictShip(ShipOrders.Player, HourSec, frameBodyId: "nope"));
        Assert.StartsWith("Forecast frame body not found", exception.Message);
    }

    // ——— null у шести точек входа — якорное правило ———

    [Fact]
    public void Null_frame_gives_the_anchor_rule_on_all_synchronous_entries()
    {
        var simulation = CircularEarthOrbit();
        var maneuver = NodeManeuver();

        // Низкая околоземная орбита: якорное правило (доминирующее тело на момент якоря) — Земля.
        Assert.Equal("earth", simulation.PredictShip(ShipOrders.Player, 4 * HourSec).FrameBodyId);
        Assert.Equal(
            "earth", simulation.PredictShipBallistic(ShipOrders.Player, 2 * HourSec).FrameBodyId);
        Assert.Equal(
            "earth",
            simulation.PredictShipNodePreview(ShipOrders.Player, 6 * HourSec, maneuver, "node-1").FrameBodyId);

        // Явное то же тело даёт ту же рамку, что и якорное правило.
        Assert.Equal(
            simulation.PredictShip(ShipOrders.Player, 4 * HourSec).FrameBodyId,
            simulation.PredictShip(ShipOrders.Player, 4 * HourSec, frameBodyId: "earth").FrameBodyId);
    }

    [Fact]
    public void Null_frame_gives_the_anchor_rule_on_all_background_entries()
    {
        var simulation = CircularEarthOrbit();
        var maneuver = NodeManeuver();
        var producer = new ShipForecastProducer();

        var computed = producer.Produce(simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", 4 * HourSec, Hash, wallClockSec: NoBudgetClock()));
        var ballistic = producer.Produce(simulation.CaptureBallisticShipForecastJob(
            ShipOrders.Player, 2 * HourSec, Hash, wallClockSec: NoBudgetClock()));
        var preview = producer.Produce(simulation.CaptureNodePreviewShipForecastJob(
            ShipOrders.Player, 6 * HourSec, maneuver, "node-1", Hash, wallClockSec: NoBudgetClock()));

        Assert.Equal("earth", computed.FrameBodyId);
        Assert.Equal("earth", ballistic.FrameBodyId);
        Assert.Equal("earth", preview.FrameBodyId);
    }
}
