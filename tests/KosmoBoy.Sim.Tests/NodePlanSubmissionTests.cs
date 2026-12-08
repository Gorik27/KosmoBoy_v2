using System.Text.Json.Nodes;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Пресет командного слоя «план узла» (тикет 134): подача пары приказов (доворот и прожиг)
/// и отзыв плана — те же виды приказов, времена (зажим «не раньше, чем через 0,1 с») и
/// аргументы, что собирало окно до переноса. Характеризационные тесты: паритет с прежней
/// сборкой окна и паритет мира (состояние после продвижения).
/// </summary>
public sealed class NodePlanSubmissionTests
{
    private const double OrbitRadiusM = 1e7;
    private const double HorizonSec = 10_000;
    private const double NodeTime = 2000;

    private static (Simulation Simulation, SideId Player, ShipPrediction Ballistic) Fixture(
        double eccentricity = 0)
    {
        var scenario = SensorScenarios.TwoShips(
            "node-plan-submission",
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

    /// <summary>Прежняя сборка окна (CommitNodeToPlan до тикета 134) — образец для паритета.</summary>
    private static List<(OrderKind Kind, Order Order)> LegacyPair(
        Simulation simulation, SideId side, NodePlanSolution solution, double nowGameTimeSec)
    {
        var plan = solution.Plan!;
        var attitudeAtSec = Math.Max(plan.AttitudeAtGameTimeSec, nowGameTimeSec + 0.1);

        // Угол пресетного доворота: прежняя PlanDirectionRad окна.
        double attitudeDirectionRad;
        if (plan.IsPreset)
        {
            var angle = Math.Atan2(solution.Frame.RelativeVelocityMS.Y, solution.Frame.RelativeVelocityMS.X);
            attitudeDirectionRad = plan.PresetPrograde
                ? ManeuverNodeMath.Norm2Pi(angle)
                : ManeuverNodeMath.Norm2Pi(angle + Math.PI);
        }
        else
        {
            attitudeDirectionRad = plan.DirectionRad;
        }

        var burnArguments = new JsonObject
        {
            ["delta_v_m_s"] = plan.DeltaVMS,
            // Тело отсчёта узла фиксируется в приказе (тикет 137).
            ["frame_body_id"] = solution.Frame.BodyId,
        };
        if (plan.IsPreset)
        {
            burnArguments["preset"] = plan.PresetPrograde ? "prograde" : "retrograde";
        }
        else
        {
            burnArguments["direction_rad"] = plan.DirectionRad;
        }

        return
        [
            (OrderKind.Attitude, new Order
            {
                Kind = OrderKind.Attitude,
                Side = side,
                AtGameTimeSec = attitudeAtSec,
                Arguments = new JsonObject
                {
                    ["direction_rad"] = attitudeDirectionRad,
                    ["frame_body_id"] = solution.Frame.BodyId,
                },
            }),
            (OrderKind.Burn, new Order
            {
                Kind = OrderKind.Burn,
                Side = side,
                AtGameTimeSec = plan.BurnAtGameTimeSec,
                Arguments = burnArguments,
            }),
        ];
    }

    /// <summary>Состояние корабля стороны в снимке — образец для паритета мира.</summary>
    private static ShipSnapshot ShipOf(WorldSnapshot snapshot, SideId side) =>
        snapshot.Ships.Single(ship => ship.State.Side == side);

    [Fact]
    public void Preset_prograde_submits_exactly_the_legacy_pair()
    {
        var (simulation, player, ballistic) = Fixture();
        var now = simulation.GameTimeSec;
        var solution = simulation.ResolveNodePlan(
            player, ballistic, now, NodeTime, dvAlongMS: 300, dvPerpMS: 0)!;

        var submitted = simulation.SubmitNodePlan(player, solution, now);

        var legacy = LegacyPair(simulation, player, solution, now);
        Assert.Equal(2, submitted.Count);
        for (var i = 0; i < legacy.Count; i++)
        {
            Assert.Equal(legacy[i].Kind, submitted[i].Kind);
            Assert.Equal(legacy[i].Order.AtGameTimeSec, submitted[i].TimeSec);
            Assert.Equal(legacy[i].Order.Arguments, submitted[i].Arguments,
                new JsonElementComparer());
        }
    }

    [Fact]
    public void Preset_retrograde_submits_exactly_the_legacy_pair()
    {
        var (simulation, player, ballistic) = Fixture();
        var now = simulation.GameTimeSec;
        var solution = simulation.ResolveNodePlan(
            player, ballistic, now, NodeTime, dvAlongMS: -250, dvPerpMS: 0)!;

        var submitted = simulation.SubmitNodePlan(player, solution, now);

        var legacy = LegacyPair(simulation, player, solution, now);
        Assert.Equal(2, submitted.Count);
        for (var i = 0; i < legacy.Count; i++)
        {
            Assert.Equal(legacy[i].Kind, submitted[i].Kind);
            Assert.Equal(legacy[i].Order.AtGameTimeSec, submitted[i].TimeSec);
            Assert.Equal(legacy[i].Order.Arguments, submitted[i].Arguments,
                new JsonElementComparer());
        }

        // Пресетный узел: у прожига ключ preset, у доворота — угол по рамке плана.
        Assert.Equal("retrograde", (string?)submitted[1].Arguments!["preset"]);
    }

    [Fact]
    public void Fixed_angle_node_submits_exactly_the_legacy_pair()
    {
        var (simulation, player, ballistic) = Fixture();
        var now = simulation.GameTimeSec;
        var solution = simulation.ResolveNodePlan(
            player, ballistic, now, NodeTime, dvAlongMS: 40, dvPerpMS: 120)!;

        var submitted = simulation.SubmitNodePlan(player, solution, now);

        var legacy = LegacyPair(simulation, player, solution, now);
        Assert.Equal(2, submitted.Count);
        for (var i = 0; i < legacy.Count; i++)
        {
            Assert.Equal(legacy[i].Kind, submitted[i].Kind);
            Assert.Equal(legacy[i].Order.AtGameTimeSec, submitted[i].TimeSec);
            Assert.Equal(legacy[i].Order.Arguments, submitted[i].Arguments,
                new JsonElementComparer());
        }

        // Фиксированный угол: ни у одного приказа нет ключа preset.
        Assert.Null((string?)submitted[0].Arguments!["preset"]);
        Assert.Null((string?)submitted[1].Arguments!["preset"]);
    }

    [Fact]
    public void Turn_start_in_the_past_clamps_attitude_to_now_plus_tenth()
    {
        var (simulation, player, ballistic) = Fixture();
        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, NodeTime, dvAlongMS: 300, dvPerpMS: 0)!;
        var plan = solution.Plan!;

        // Подаём «позже» решения: момент доворота плана уже в прошлом относительно подачи.
        var now = plan.AttitudeAtGameTimeSec;
        var submitted = simulation.SubmitNodePlan(player, solution, now);

        Assert.Equal(now + 0.1, submitted[0].TimeSec, 9);
        Assert.Equal(OrderKind.Attitude, submitted[0].Kind);
        Assert.Equal(plan.BurnAtGameTimeSec, submitted[1].TimeSec, 9);
        Assert.Equal(OrderKind.Burn, submitted[1].Kind);
    }

    [Fact]
    public void Zero_dv_submits_nothing()
    {
        var (simulation, player, ballistic) = Fixture();
        var now = simulation.GameTimeSec;
        var solution = simulation.ResolveNodePlan(
            player, ballistic, now, NodeTime, dvAlongMS: 0, dvPerpMS: 0)!;
        Assert.Null(solution.Plan);

        var submitted = simulation.SubmitNodePlan(player, solution, now);

        Assert.Empty(submitted);
    }

    [Fact]
    public void Cancel_submits_exactly_one_cancel_maneuver()
    {
        var (simulation, player, _) = Fixture();
        var before = simulation.GameTimeSec;

        var submitted = simulation.CancelNodePlan(player);

        var order = Assert.Single(submitted);
        Assert.Equal(OrderKind.CancelManeuver, order.Kind);
        Assert.Equal(before, order.TimeSec, 9);
    }

    [Fact]
    public void World_after_preset_matches_world_after_legacy_pair()
    {
        var (simulationA, playerA, ballisticA) = Fixture();
        var (simulationB, playerB, ballisticB) = Fixture();
        var now = simulationA.GameTimeSec;
        var solutionA = simulationA.ResolveNodePlan(
            playerA, ballisticA, now, NodeTime, dvAlongMS: 300, dvPerpMS: 0)!;
        var solutionB = simulationB.ResolveNodePlan(
            playerB, ballisticB, now, NodeTime, dvAlongMS: 300, dvPerpMS: 0)!;

        simulationA.SubmitNodePlan(playerA, solutionA, now);
        foreach (var (_, order) in LegacyPair(simulationB, playerB, solutionB, now))
        {
            simulationB.Submit(order);
        }

        simulationA.AdvanceTo(NodeTime + 600);
        simulationB.AdvanceTo(NodeTime + 600);
        var shipA = ShipOf(simulationA.Snapshot(), playerA);
        var shipB = ShipOf(simulationB.Snapshot(), playerB);
        Assert.Equal(shipB.State.Motion.PositionM, shipA.State.Motion.PositionM);
        Assert.Equal(shipB.State.Motion.VelocityMS, shipA.State.Motion.VelocityMS);
        Assert.Equal(shipB.State.AngleRad, shipA.State.AngleRad, 9);
        Assert.Equal(shipB.Performance.MainPropellantKg, shipA.Performance.MainPropellantKg, 9);
        Assert.Equal(shipB.State.Maneuver!.Phase, shipA.State.Maneuver!.Phase);
    }

    [Fact]
    public void World_after_cancel_matches_world_after_legacy_cancel()
    {
        // План подан обоими способами, затем отзыв — тем же способом, что в окне.
        var (simulationA, playerA, ballisticA) = Fixture();
        var (simulationB, playerB, ballisticB) = Fixture();
        var now = simulationA.GameTimeSec;
        var solutionA = simulationA.ResolveNodePlan(
            playerA, ballisticA, now, NodeTime, dvAlongMS: 300, dvPerpMS: 0)!;
        var solutionB = simulationB.ResolveNodePlan(
            playerB, ballisticB, now, NodeTime, dvAlongMS: 300, dvPerpMS: 0)!;
        simulationA.SubmitNodePlan(playerA, solutionA, now);
        foreach (var (_, order) in LegacyPair(simulationB, playerB, solutionB, now))
        {
            simulationB.Submit(order);
        }

        Assert.Single(simulationA.CancelNodePlan(playerA));
        simulationB.Submit(new Order
        {
            Kind = OrderKind.CancelManeuver,
            Side = playerB,
            Arguments = new JsonObject(),
        });

        simulationA.AdvanceTo(NodeTime);
        simulationB.AdvanceTo(NodeTime);
        var shipA = ShipOf(simulationA.Snapshot(), playerA);
        var shipB = ShipOf(simulationB.Snapshot(), playerB);
        Assert.Equal(shipB.State.Motion.PositionM, shipA.State.Motion.PositionM);
        Assert.Equal(shipB.State.Motion.VelocityMS, shipA.State.Motion.VelocityMS);
        Assert.Null(shipA.State.Maneuver);
    }

    [Fact]
    public void Resubmission_replaces_orders_like_the_legacy_double_submission()
    {
        // Правка узла в фазе ожидания: повторная подача заменяет приказы — мир тот же,
        // что при двукратной прежней подаче.
        var (simulationA, playerA, ballisticA) = Fixture();
        var (simulationB, playerB, ballisticB) = Fixture();
        var now = simulationA.GameTimeSec;
        var firstA = simulationA.ResolveNodePlan(
            playerA, ballisticA, now, NodeTime, dvAlongMS: 300, dvPerpMS: 0)!;
        var firstB = simulationB.ResolveNodePlan(
            playerB, ballisticB, now, NodeTime, dvAlongMS: 300, dvPerpMS: 0)!;
        simulationA.SubmitNodePlan(playerA, firstA, now);
        foreach (var (_, order) in LegacyPair(simulationB, playerB, firstB, now))
        {
            simulationB.Submit(order);
        }

        var secondA = simulationA.ResolveNodePlan(
            playerA, simulationA.PredictShipBallistic(playerA, HorizonSec, frameBodyId: "earth"),
            simulationA.GameTimeSec, NodeTime, dvAlongMS: 120, dvPerpMS: 0)!;
        var secondB = simulationB.ResolveNodePlan(
            playerB, simulationB.PredictShipBallistic(playerB, HorizonSec, frameBodyId: "earth"),
            simulationB.GameTimeSec, NodeTime, dvAlongMS: 120, dvPerpMS: 0)!;
        Assert.True(secondA.Plan is not null && secondB.Plan is not null);
        simulationA.SubmitNodePlan(playerA, secondA, simulationA.GameTimeSec);
        foreach (var (_, order) in LegacyPair(simulationB, playerB, secondB, simulationB.GameTimeSec))
        {
            simulationB.Submit(order);
        }

        simulationA.AdvanceTo(NodeTime + 600);
        simulationB.AdvanceTo(NodeTime + 600);
        var shipA = ShipOf(simulationA.Snapshot(), playerA);
        var shipB = ShipOf(simulationB.Snapshot(), playerB);
        Assert.Equal(shipB.State.Motion.PositionM, shipA.State.Motion.PositionM);
        Assert.Equal(shipB.State.Motion.VelocityMS, shipA.State.Motion.VelocityMS);
        Assert.Equal(shipB.Performance.MainPropellantKg, shipA.Performance.MainPropellantKg, 9);
    }

    /// <summary>Сравнение JSON-аргументов приказов по числам и строкам (JsonNode без ==).</summary>
    private sealed class JsonElementComparer : IEqualityComparer<JsonObject?>
    {
        public bool Equals(JsonObject? x, JsonObject? y)
        {
            if (x is null || y is null)
            {
                return x is null && y is null;
            }

            if (x.Count != y.Count)
            {
                return false;
            }

            foreach (var (key, xValue) in x)
            {
                if (!y.TryGetPropertyValue(key, out var yValue))
                {
                    return false;
                }

                if (xValue is JsonValue xNumber && yValue is JsonValue yNumber)
                {
                    if (xNumber.TryGetValue<double>(out var xDouble))
                    {
                        if (!yNumber.TryGetValue<double>(out var yDouble)
                            || Math.Abs(xDouble - yDouble) > 1e-9)
                        {
                            return false;
                        }

                        continue;
                    }
                }

                if (!JsonNode.DeepEquals(xValue, yValue))
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(JsonObject? obj) => obj is null ? 0 : obj.Count;
    }
}
