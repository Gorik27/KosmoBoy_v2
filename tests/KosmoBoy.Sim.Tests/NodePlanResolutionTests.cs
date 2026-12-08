using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Ядро решает план узла целиком (тикет 133): выборка состояния корабля в момент линии
/// (один бинарный поиск, одна интерполяция — переехали из <c>ForecastLineGeometry</c>) и
/// операция <see cref="Simulation.ResolveNodeFrame"/>-уровня «решить план узла»: рамка,
/// мировой вектор Δv, импульсная орбита после узла, оценка разворота и план приказов —
/// те же формулы, что собирало окно. Поведение не меняется.
/// </summary>
public sealed class NodePlanResolutionTests
{
    private const double EarthMu = 3.986004418e14;
    private const double OrbitRadiusM = 1e7;
    private const double HorizonSec = 10_000;
    private const double NodeTime = 2000;

    // ==== Синтетическая линия для выборки состояния ====

    /// <summary>Равномерная линия: t = i × 100 с, позиция (i × 1000, 500) м, скорость (10, 0) м/с.</summary>
    private static List<ShipPredictionNode> LineNodes(int nodeCount)
    {
        var nodes = new List<ShipPredictionNode>();
        for (var i = 0; i < nodeCount; i++)
        {
            nodes.Add(new ShipPredictionNode(
                i * 100.0,
                State(new Vec2(i * 1000.0, 500), new Vec2(10, 0)),
                new Vec2(i * 1000.0, 0)));
        }

        return nodes;
    }

    private static ShipState State(Vec2 positionM, Vec2 velocityMS) => new()
    {
        Side = new SideId("player"),
        Motion = new ProbeState(positionM, velocityMS),
        AngleRad = 0,
        AngularVelocityRadPerSec = 0,
        Tanks = [],
        TankOrder = [],
        AmmoCount = 0,
        DecoyCount = 0,
    };

    [Fact]
    public void Sample_on_node_gives_that_node_state()
    {
        var nodes = LineNodes(5);
        Assert.True(ShipPredictionSampling.TrySampleState(
            nodes, PredictionSegment.Build(nodes, nodes.Count), 200, out var sample));
        Assert.Equal(new Vec2(2000, 500), sample.PositionM);
        Assert.Equal(new Vec2(10, 0), sample.VelocityMS);
    }

    [Fact]
    public void Sample_between_nodes_interpolates_linearly()
    {
        var nodes = LineNodes(5);
        Assert.True(ShipPredictionSampling.TrySampleState(nodes, [], 150, out var sample));
        Assert.Equal(new Vec2(1500, 500), sample.PositionM);
        Assert.Equal(new Vec2(10, 0), sample.VelocityMS);
    }

    [Fact]
    public void Sample_outside_line_is_none()
    {
        var nodes = LineNodes(5);
        Assert.False(ShipPredictionSampling.TrySampleState(nodes, [], -1, out _));
        Assert.False(ShipPredictionSampling.TrySampleState(nodes, [], 400.0001, out _));
    }

    [Fact]
    public void Sample_with_and_without_segments_give_the_same_result()
    {
        var nodes = LineNodes(5);
        var withSegments = PredictionSegment.Build(nodes, nodes.Count);
        Assert.True(ShipPredictionSampling.TrySampleState(nodes, withSegments, 230, out var withSeg));
        Assert.True(ShipPredictionSampling.TrySampleState(nodes, [], 230, out var withoutSeg));
        Assert.Equal(withoutSeg.PositionM, withSeg.PositionM);
        Assert.Equal(withoutSeg.VelocityMS, withSeg.VelocityMS);
    }

    // ==== Решение плана узла ====

    private static (Simulation Simulation, SideId Player, ShipPrediction Ballistic) Fixture(
        double eccentricity = 0)
    {
        var scenario = SensorScenarios.TwoShips(
            "node-plan-resolution",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: OrbitRadiusM,
                eccentricity: eccentricity,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 0),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);
        var player = ShipOrders.Player;
        return (simulation, player, simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth"));
    }

    /// <summary>Сегодняшняя формула окна (BuildNodeContext), собранная вручную из тех же
    /// операций ядра — образец для паритета с операцией ResolveNodePlan.</summary>
    private static (NodeFrameInfo Frame, Vec2 DvWorld, NodeOrbitElements Post, double Turn, NodeBurnPlan? Plan)
    AppFormula(Simulation simulation, SideId player, ShipPrediction ballistic, NodePlan node)
    {
        // Состояние корабля в точке узла: зажим «не раньше якоря линии», затем интерполяция.
        var projectedTimeSec = Math.Max(node.TimeSec, ballistic.Nodes[0].GameTimeSec);
        Assert.True(ShipPredictionSampling.TrySampleState(
            ballistic.Nodes, ballistic.Segments, projectedTimeSec, out var sample));

        var frame = simulation.ResolveNodeFrame(player, sample.PositionM, sample.VelocityMS, node.TimeSec);
        var dvWorld = ManeuverNodeMath.DvVector(frame.RelativeVelocityMS, node.DvAlongMS, node.DvPerpMS);
        var impulse = ManeuverNodeMath.ElementsFromState(
            frame.GravitationalParameterM3PerS2,
            frame.RelativePositionM,
            frame.RelativeVelocityMS + dvWorld,
            node.TimeSec)!;

        var turnDurationSec = 0.0;
        if (dvWorld.LengthSquared > 0)
        {
            if (ManeuverNodeMath.NodeIsPreset(node.DvPerpMS))
            {
                var velocityMS = frame.RelativeVelocityMS;
                var angleRad = Math.Atan2(velocityMS.Y, velocityMS.X);
                if (node.DvAlongMS < 0)
                {
                    angleRad += Math.PI;
                }

                var radiusSquared = frame.RelativePositionM.LengthSquared;
                var omegaRadPerSec = radiusSquared > 0
                    ? frame.RelativePositionM.Cross(velocityMS) / radiusSquared
                    : 0;
                turnDurationSec = simulation.EstimateTurnTimeSec(player, angleRad, omegaRadPerSec);
            }
            else
            {
                turnDurationSec = simulation.EstimateTurnTimeSec(player, Math.Atan2(dvWorld.Y, dvWorld.X), 0);
            }
        }

        NodeBurnPlan? plan = null;
        if (dvWorld.LengthSquared > 0)
        {
            plan = ManeuverNodeMath.BuildOrders(
                node.TimeSec,
                node.DvAlongMS,
                node.DvPerpMS,
                frame.RelativeVelocityMS,
                Math.Max(simulation.GameTimeSec + 1, node.TimeSec - turnDurationSec));
        }

        return (frame, dvWorld, impulse, turnDurationSec, plan);
    }

    private sealed record NodePlan(double TimeSec, double DvAlongMS, double DvPerpMS);

    public static TheoryData<string, double, double, double> ParityRows => new()
    {
        // название, орбита (эксцентриситет), Δv вдоль, Δv поперёк
        { "круговая: разгон по движению (пресет)", 0, 300, 0 },
        { "круговая: торможение (пресет)", 0, -250, 0 },
        { "круговая: поперечная Δv (фиксированный угол)", 0, 40, 120 },
        { "круговая: пресет с малой поперечной", 0, 150, 0.3 },
        { "эллипс: разгон в перицентре", 0.3, 200, 0 },
        { "эллипс: поперечная Δv", 0.3, 0, 80 },
    };

    [Theory]
    [MemberData(nameof(ParityRows))]
    public void Resolution_matches_the_window_formula(
        string name, double eccentricity, double dvAlong, double dvPerp)
    {
        var (simulation, player, ballistic) = Fixture(eccentricity);
        var node = new NodePlan(NodeTime, dvAlong, dvPerp);

        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, node.TimeSec, node.DvAlongMS, node.DvPerpMS);
        Assert.True(solution is not null, $"{name}: операция ядра не решила план узла.");

        var (frame, dvWorld, post, turn, plan) = AppFormula(simulation, player, ballistic, node);
        Assert.Equal(frame, solution!.Frame);
        Assert.Equal(dvWorld, solution.DvWorldMS);
        Assert.Equal(post, solution.PostElements);
        Assert.Equal(turn, solution.TurnDurationSec);
        Assert.Equal(plan, solution.Plan);
    }

    [Fact]
    public void Frame_body_is_the_dominant_body_at_the_node()
    {
        var (simulation, player, ballistic) = Fixture();
        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, NodeTime, 300, 0);
        Assert.NotNull(solution);
        Assert.Equal("earth", solution!.Frame.BodyId);
        // μ рамки — μ доминирующего тела сценария «земля» (у сценария своё значение).
        Assert.True(solution.Frame.GravitationalParameterM3PerS2 > 0);
        // Радиус узла равен радиусу круговой орбиты с допуском на интегрирование мира.
        Assert.True(Math.Abs(solution.Frame.RelativePositionM.Length - OrbitRadiusM) <= OrbitRadiusM * 1e-4);
    }

    [Fact]
    public void Zero_dv_gives_no_order_plan_but_the_rest_is_computed()
    {
        var (simulation, player, ballistic) = Fixture();
        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, NodeTime, 0, 0);
        Assert.NotNull(solution);
        Assert.Null(solution!.Plan);
        Assert.Equal(0, solution.TurnDurationSec);
        // Орбита после узла — практически та же круговая (допуск на интегрирование мира).
        Assert.Equal(NodeOrbitKind.Ellipse, solution.PostElements.Kind);
        Assert.True(solution.PostElements.Eccentricity < 0.01,
            $"Эксцентриситет {solution.PostElements.Eccentricity:R} вместо почти круговой орбиты.");
    }

    [Fact]
    public void Moment_outside_the_line_is_none()
    {
        var (simulation, player, ballistic) = Fixture();
        Assert.Null(simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, ballistic.Nodes[^1].GameTimeSec + 1, 300, 0));
    }

    [Fact]
    public void Turn_clamped_to_now_plus_one_second_when_it_cannot_finish()
    {
        // Корабль без доступного момента: оценка разворота +∞ — доворот ровно «сейчас + 1 с».
        var world = SandboxScenario.Load("ship-korvet");
        var korvet = world.Ships["korvet"];
        var ships = new Dictionary<string, ShipDefinition>(world.Ships, StringComparer.Ordinal);
        ships["korvet"] = korvet with
        {
            Loadout = korvet.Loadout.Where(entry => entry.ModuleId != "gd-15").ToList(),
        };
        var simulation = Simulation.Create(
            world.WithShips(ships), SandboxScenario.Seed, SimulationConfig.Default);
        var player = ShipOrders.Player;
        var ballistic = simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth");

        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, NodeTime, 300, 0);
        Assert.NotNull(solution);
        Assert.True(double.IsPositiveInfinity(solution!.TurnDurationSec), "Без гиродина оценка разворота обязана быть +∞.");
        Assert.Equal(Math.Round((simulation.GameTimeSec + 1) * 10) / 10, solution.Plan!.AttitudeAtGameTimeSec, 9);
    }
}
