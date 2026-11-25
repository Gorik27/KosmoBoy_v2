using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Связка «баллистическая линия — узел — предпросмотр» (тикет 81), эквивалент смока
/// smoke49chain.js прототипа 49: обе линии проходят через узел, дуга после узла стартует
/// в узле, маркеры апсид лежат на линии предпросмотра, правка узла пересобирает линию.
/// Орбита вокруг Земли с коротким периодом: обе апсиды нового эллипса попадают в горизонт.
/// </summary>
public sealed class ManeuverNodeForecastTests
{
    private const double EarthMu = 3.986004418e14;
    private const double OrbitRadiusM = 1e7;
    private const double HorizonSec = 10_000;
    private const double NodeTime = 2000;

    private static (Simulation Simulation, SideId Player) EarthOrbit()
    {
        var scenario = SensorScenarios.TwoShips(
            "maneuver-node-chain",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: OrbitRadiusM,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 0),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        return (Simulation.Create(scenario, SandboxScenario.Seed), ShipOrders.Player);
    }

    /// <summary>Мировая позиция корабля на линии в момент времени: линейная интерполяция узлов.</summary>
    private static Vec2 WorldPositionAt(ShipPrediction prediction, double gameTimeSec)
    {
        var nodes = prediction.Nodes;
        if (gameTimeSec <= nodes[0].GameTimeSec)
        {
            return nodes[0].State.Motion.PositionM;
        }

        for (var index = 1; index < nodes.Count; index++)
        {
            if (nodes[index].GameTimeSec < gameTimeSec)
            {
                continue;
            }

            var a = nodes[index - 1];
            var b = nodes[index];
            var t = (gameTimeSec - a.GameTimeSec) / (b.GameTimeSec - a.GameTimeSec);
            return a.State.Motion.PositionM + ((b.State.Motion.PositionM - a.State.Motion.PositionM) * t);
        }

        return nodes[^1].State.Motion.PositionM;
    }

    /// <summary>Позиция на линии в координатах тела рамки: линейная интерполяция RelativePositionM.</summary>
    private static Vec2 RelativePositionAt(ShipPrediction prediction, double gameTimeSec)
    {
        var nodes = prediction.Nodes;
        if (gameTimeSec <= nodes[0].GameTimeSec)
        {
            return nodes[0].RelativePositionM;
        }

        for (var index = 1; index < nodes.Count; index++)
        {
            if (nodes[index].GameTimeSec < gameTimeSec)
            {
                continue;
            }

            var a = nodes[index - 1];
            var b = nodes[index];
            var t = (gameTimeSec - a.GameTimeSec) / (b.GameTimeSec - a.GameTimeSec);
            return a.RelativePositionM + ((b.RelativePositionM - a.RelativePositionM) * t);
        }

        return nodes[^1].RelativePositionM;
    }

    /// <summary>Максимальный зазор между соседними узлами линии около момента (для допусков).</summary>
    private static double MaxNodeGapNear(ShipPrediction prediction, double gameTimeSec, double halfWindowSec)
    {
        var gap = 0.0;
        var list = prediction.Nodes;
        for (var index = 1; index < list.Count; index++)
        {
            if (list[index].GameTimeSec <= gameTimeSec + halfWindowSec
                && list[index - 1].GameTimeSec >= gameTimeSec - halfWindowSec)
            {
                gap = Math.Max(gap, list[index].GameTimeSec - list[index - 1].GameTimeSec);
            }
        }

        return gap;
    }

    /// <summary>Расстояние от точки до полилинии прогноза в координатах тела рамки.</summary>
    private static double DistanceToRelativePolyline(ShipPrediction prediction, Vec2 point)
    {
        var best = double.MaxValue;
        var list = prediction.Nodes;
        for (var index = 1; index < list.Count; index++)
        {
            var a = list[index - 1].RelativePositionM;
            var b = list[index].RelativePositionM;
            var ab = b - a;
            var t = Math.Clamp((((point.X - a.X) * ab.X) + ((point.Y - a.Y) * ab.Y)) / ab.LengthSquared, 0, 1);
            best = Math.Min(best, point.DistanceTo(a + (ab * t)));
        }

        return best;
    }

    /// <summary>Точка узла на баллистической линии и система отсчёта узла.</summary>
    private static (Vec2 Position, Vec2 Velocity, NodeFrameInfo Frame, double Speed) NodeContext(
        Simulation simulation, SideId player, double nodeTime)
    {
        var ballistic = simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth");
        var position = WorldPositionAt(ballistic, nodeTime);
        var velocity = ballistic.Nodes
            .OrderBy(node => Math.Abs(node.GameTimeSec - nodeTime))
            .First().State.Motion.VelocityMS;
        var frame = simulation.ResolveNodeFrame(player, position, velocity, nodeTime);
        return (position, velocity, frame, velocity.Length);
    }

    private static ShipManeuver PreviewManeuver(NodeFrameInfo frame, double dvAlong, double nodeTime) =>
        Simulation.BuildNodePreviewManeuver(
            0,
            nodeTime - 60,
            nodeTime,
            ManeuverNodeMath.BuildOrders(nodeTime, dvAlong, 0, frame.RelativeVelocityMS, nodeTime - 60)!);

    [Fact]
    public void Ballistic_and_preview_lines_meet_at_the_node_and_diverge_after_it()
    {
        var (simulation, player) = EarthOrbit();
        var (nodePosition, nodeVelocity, frame, speed) = NodeContext(simulation, player, NodeTime);
        Assert.Equal("earth", frame.BodyId);
        // Радиус узла равен радиусу круговой орбиты с допуском на интегрирование мира.
        Assert.True(Math.Abs(frame.RelativePositionM.Length - OrbitRadiusM) <= OrbitRadiusM * 1e-4,
            $"Радиус узла {frame.RelativePositionM.Length:0} м разошёлся с орбитой {OrbitRadiusM:0} м.");

        // Разгон по движению +300 м/с: точка узла становится перицентром нового эллипса.
        var preview = simulation.PredictShipNodePreview(
            player, HorizonSec, PreviewManeuver(frame, 300, NodeTime), "node-1", frameBodyId: "earth");

        // Обе линии через узел: допуск — шаг линии у узла (хорда на самом грубом шаге).
        var gap = Math.Max(MaxNodeGapNear(simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth"), NodeTime, 300),
            MaxNodeGapNear(preview, NodeTime, 300));
        var tolerance = 2 * gap * speed;
        var ballisticAtNode = WorldPositionAt(
            simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth"), NodeTime);
        var previewAtNode = WorldPositionAt(preview, NodeTime);
        Assert.True(nodePosition.DistanceTo(previewAtNode) <= tolerance,
            $"Предпросмотр не прошёл через узел: {nodePosition.DistanceTo(previewAtNode):0} м > {tolerance:0} м.");
        Assert.True(ballisticAtNode.DistanceTo(previewAtNode) <= tolerance,
            "Баллистическая и предпросмотр разошлись в точке узла.");

        // После узла линии разные — узел реально меняет будущее.
        var ballistic = simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth");
        Assert.True(
            ballistic.Nodes[^1].State.Motion.PositionM.DistanceTo(preview.Nodes[^1].State.Motion.PositionM)
            > OrbitRadiusM * 0.001,
            "Предпросмотр совпал с баллистикой после узла.");

        // Дуга после узла стартует в узле: сразу за моментом прожига позиция непрерывна.
        var justAfter = WorldPositionAt(preview, NodeTime + 60);
        var ballisticJustAfter = WorldPositionAt(ballistic, NodeTime + 60);
        Assert.True(justAfter.DistanceTo(ballisticJustAfter) <= tolerance + (speed * 60 * 0.02),
            "Дуга после узла не начинается в узле.");
    }

    [Fact]
    public void Apsis_markers_of_the_post_node_orbit_lie_on_the_preview_line()
    {
        var (simulation, player) = EarthOrbit();
        var (_, _, frame, _) = NodeContext(simulation, player, NodeTime);

        // Тангенциальный разгон с круговой орбиты: узел — перицентр нового эллипса,
        // апоцентр достигается через половину периода — обе точки в горизонте.
        const double DvAlong = 300;
        var preview = simulation.PredictShipNodePreview(
            player, HorizonSec, PreviewManeuver(frame, DvAlong, NodeTime), "node-1", frameBodyId: "earth");

        var burnedVelocity = frame.RelativeVelocityMS
            + ManeuverNodeMath.DvVector(frame.RelativeVelocityMS, DvAlong, 0);
        var elements = ManeuverNodeMath.ElementsFromState(
            frame.GravitationalParameterM3PerS2, frame.RelativePositionM, burnedVelocity, NodeTime);
        Assert.NotNull(elements);
        Assert.Equal(NodeOrbitKind.Ellipse, elements.Kind);

        // Маркеры апсид в координатах тела рамки: направления argP и argP+π.
        var periDir = new Vec2(Math.Cos(elements.PeriapsisArgumentRad), Math.Sin(elements.PeriapsisArgumentRad));
        var periPoint = periDir * elements.PeriapsisRadiusM;
        var apoPoint = periDir * (-elements.ApoapsisRadiusM!.Value);

        // Регресс прототипа 49 (smoke49chain): маркер обязан лежать на линии в пределах
        // 2 px экрана; сценарный масштаб 30 км/px даёт допуск 60 км.
        const double Tolerance = 2 * 30_000;
        var periError = DistanceToRelativePolyline(preview, periPoint);
        Assert.True(periError <= Tolerance, $"Маркер перицентра отошёл от линии на {periError:0} м > {Tolerance:0} м (2 px).");

        // Апоцентр обязан попасть в горизонт: период новой орбиты около 10 000 с.
        var apoPassSec = NodeTime + (elements.PeriodSec!.Value / 2);
        Assert.True(apoPassSec < HorizonSec, $"Апоцентр за горизонтом ({apoPassSec:0} с) — тест потерял смысл.");
        var apoError = DistanceToRelativePolyline(preview, apoPoint);
        Assert.True(apoError <= Tolerance, $"Маркер апоцентра отошёл от линии на {apoError:0} м > {Tolerance:0} м (2 px).");
    }

    [Fact]
    public void Editing_the_node_rebuilds_the_preview_line()
    {
        var (simulation, player) = EarthOrbit();
        var (_, _, frame, _) = NodeContext(simulation, player, NodeTime);

        var first = simulation.PredictShipNodePreview(
            player, HorizonSec, PreviewManeuver(frame, 300, NodeTime), "node-1", frameBodyId: "earth");

        // Правка узла: та же точка, другая Δv — кэш предпросмотра обязан пересобраться.
        var second = simulation.PredictShipNodePreview(
            player, HorizonSec, PreviewManeuver(frame, 900, NodeTime), "node-2", frameBodyId: "earth");

        Assert.True(
            RelativePositionAt(first, HorizonSec).DistanceTo(RelativePositionAt(second, HorizonSec)) > 1000,
            "Правка узла не пересобрала линию предпросмотра: скольжение держит старую дугу.");

        // Повтор с прежним ключом — линия та же (скольжение без пересборки).
        var repeated = simulation.PredictShipNodePreview(
            player, HorizonSec, PreviewManeuver(frame, 900, NodeTime), "node-2", frameBodyId: "earth");
        Assert.Equal(
            RelativePositionAt(second, HorizonSec).X, RelativePositionAt(repeated, HorizonSec).X, 3);
        Assert.Equal(
            RelativePositionAt(second, HorizonSec).Y, RelativePositionAt(repeated, HorizonSec).Y, 3);
    }

    [Fact]
    public void Preview_of_a_beyond_revolution_node_is_reachable_within_the_horizon()
    {
        // Узел за витком: линия обязана дотянуться до него и состыковаться в нём.
        var (simulation, player) = EarthOrbit();
        var periodSec = 2 * Math.PI * Math.Sqrt(Math.Pow(OrbitRadiusM, 3) / EarthMu);
        var nodeTime = periodSec * 1.2;
        var horizon = nodeTime + 3600;

        var ballistic = simulation.PredictShipBallistic(player, horizon, frameBodyId: "earth");
        Assert.True(ballistic.ComputedUntilGameTimeSec >= horizon - 1, "Баллистическая линия не дотянула до узла за витком.");
        var nodePosition = WorldPositionAt(ballistic, nodeTime);
        var nodeVelocity = ballistic.Nodes
            .OrderBy(node => Math.Abs(node.GameTimeSec - nodeTime))
            .First().State.Motion.VelocityMS;
        var frame = simulation.ResolveNodeFrame(player, nodePosition, nodeVelocity, nodeTime);

        var previewManeuver = Simulation.BuildNodePreviewManeuver(
            0,
            nodeTime - 60,
            nodeTime,
            ManeuverNodeMath.BuildOrders(nodeTime, 300, 0, frame.RelativeVelocityMS, nodeTime - 60)!);
        var preview = simulation.PredictShipNodePreview(player, horizon, previewManeuver, "node-1", frameBodyId: "earth");

        Assert.True(preview.ComputedUntilGameTimeSec >= nodeTime - 1, "Линия предпросмотра не дотянула до узла за витком.");
        var gap = Math.Max(MaxNodeGapNear(ballistic, nodeTime, 600), MaxNodeGapNear(preview, nodeTime, 600));
        var tolerance = 2 * gap * nodeVelocity.Length;
        Assert.True(nodePosition.DistanceTo(WorldPositionAt(preview, nodeTime)) <= tolerance,
            "Предпросмотр за виток не прошёл через узел.");
    }
}
