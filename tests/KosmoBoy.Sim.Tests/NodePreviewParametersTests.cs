extern alias KosmoBoyApp;

using KosmoBoy.Sim;
using NodePreviewParameters = KosmoBoyApp::KosmoBoy.App.NodePreviewParameters;
using NodePreviewRequest = KosmoBoyApp::KosmoBoy.App.NodePreviewRequest;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Фабрика параметров предпросмотра узла (тикет 135): одна точка сборки запроса пунктирной
/// линии «что будет после манёвра». Проверки: цель равна max(цель ветки, горизонт × запас);
/// одинаковый вход — одинаковый запрос для обеих веток; момент доворота виртуального манёвра
/// равен моменту доворота плана приказов, в том числе при «разворот не успевает» (сейчас + 1 с);
/// тело рамки запроса — то, что дало правило тела рамки, а не hardcoded тело.
/// </summary>
public sealed class NodePreviewParametersTests
{
    private const double EarthMu = 3.986004418e14;
    private const double OrbitRadiusM = 1e7;
    private const double HorizonSec = 10_000;

    private static (Simulation Simulation, SideId Player, ShipPrediction Ballistic) Fixture()
    {
        var scenario = SensorScenarios.TwoShips(
            "node-preview-parameters",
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
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);
        var player = ShipOrders.Player;
        return (simulation, player, simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth"));
    }

    private static NodePlanSolution ResolvedSolution(
        Simulation simulation, SideId player, ShipPrediction ballistic, double nodeTimeSec = 2000) =>
        simulation.ResolveNodePlan(player, ballistic, simulation.GameTimeSec, nodeTimeSec, 300, 0)!;

    /// <summary>Рамка узла для ручных решений: круговая орбита радиуса 10 000 км вокруг Земли.</summary>
    private static NodeFrameInfo MakeFrame() => new()
    {
        BodyId = "earth",
        BodyName = "Earth",
        BodyRadiusM = 6.371e6,
        RelativePositionM = new Vec2(OrbitRadiusM, 0),
        RelativeVelocityMS = new Vec2(10, 0),
        GravitationalParameterM3PerS2 = EarthMu,
    };

    /// <summary>Решение с планом приказов, собранное вручную: зажим «+1 с» — тот же, что в
    /// операции ядра (тикет 133, <see cref="Simulation.ResolveNodePlan"/>).</summary>
    private static NodePlanSolution ManualSolution(
        double nodeTimeSec, double turnDurationSec, double nowSec, double dvAlongMS = 300)
    {
        var frame = MakeFrame();
        var dv = ManeuverNodeMath.DvVector(frame.RelativeVelocityMS, dvAlongMS, 0);
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, frame.RelativePositionM, frame.RelativeVelocityMS + dv, nodeTimeSec)!;
        var plan = ManeuverNodeMath.BuildOrders(
            nodeTimeSec,
            dvAlongMS,
            0,
            frame.RelativeVelocityMS,
            Math.Max(nowSec + 1, nodeTimeSec - turnDurationSec));
        return new NodePlanSolution(frame, dv, elements, turnDurationSec, plan);
    }

    private static NodePreviewRequest? Build(
        NodePlanSolution solution,
        double nowSec = 0,
        double nodeTimeSec = 2000,
        double goalSec = 9_000,
        double displayHorizonSec = HorizonSec,
        string rebuildKey = "node-7",
        string? frameBodyId = "earth") =>
        NodePreviewParameters.Build(nowSec, nodeTimeSec, solution, goalSec, displayHorizonSec, rebuildKey, frameBodyId);

    [Fact]
    public void Goal_is_branch_goal_or_horizon_with_margin_whichever_larger()
    {
        var request = Build(ManualSolution(2000, 100, 0));
        Assert.NotNull(request);
        // Цель ветки меньше горизонта с запасом: 10 000 × 1,05.
        Assert.Equal(HorizonSec * NodePreviewParameters.GoalMarginFactor, request!.GoalSec, 10);

        var widerBranch = Build(ManualSolution(2000, 100, 0), goalSec: 20_000);
        Assert.NotNull(widerBranch);
        Assert.Equal(20_000, widerBranch!.GoalSec, 10);
    }

    [Fact]
    public void Same_input_gives_the_same_request_for_both_branches()
    {
        var (simulation, player, ballistic) = Fixture();
        var solution = ResolvedSolution(simulation, player, ballistic);

        // Обе ветки вызывают фабрику с одинаковым входом — запросы равны целиком
        // (запись со value-равенством: и цель, и манёвр, и ключ, и тело рамки).
        var headless = Build(solution);
        var live = Build(solution);
        Assert.Equal(headless, live);

        // Второе решение по тем же входам ядра — тот же запрос.
        var again = Build(ResolvedSolution(simulation, player, ballistic));
        Assert.Equal(headless, again);
    }

    [Fact]
    public void Maneuver_turn_start_equals_plan_attitude_moment()
    {
        const double now = 1000;
        var request = Build(ManualSolution(nodeTimeSec: 2000, turnDurationSec: 100, nowSec: now), nowSec: now);
        Assert.NotNull(request);
        var plan = Assert.IsType<NodeBurnPlan>(ManualSolution(2000, 100, now).Plan);
        Assert.Equal(plan.AttitudeAtGameTimeSec, request!.Maneuver!.TurnStartTimeSec, 10);
        // Обычный случай: разворот успевает — доворот за 100 с до узла.
        Assert.Equal(1900, request.Maneuver.TurnStartTimeSec, 10);
        Assert.Equal(2000, request.Maneuver.StartTimeSec, 10);
        Assert.Equal(now, request.Maneuver.OrderTimeSec, 10);
    }

    [Fact]
    public void Maneuver_turn_start_late_case_clamps_to_now_plus_one()
    {
        // «Разворот не успевает»: 1010 − 100 = 910 раньше «сейчас + 1» — момент 1001,
        // тот же зажим, что в плане приказов; манёвр берёт его из плана, не пересчитывая.
        const double now = 1000;
        var solution = ManualSolution(nodeTimeSec: 1010, turnDurationSec: 100, nowSec: now);
        var request = Build(solution, nowSec: now, nodeTimeSec: 1010);
        Assert.NotNull(request);
        Assert.Equal(1001, request!.Maneuver!.TurnStartTimeSec, 10);
        Assert.Equal(solution.Plan!.AttitudeAtGameTimeSec, request.Maneuver.TurnStartTimeSec, 10);
    }

    [Fact]
    public void Frame_body_is_whatever_the_rule_gave_not_a_hardcoded_body()
    {
        var request = Build(ManualSolution(2000, 100, 0), frameBodyId: "mars");
        Assert.NotNull(request);
        Assert.Equal("mars", request!.FrameBodyId);
        Assert.Equal("node-7", request.RebuildKey);
    }

    [Fact]
    public void Null_plan_means_no_preview_request()
    {
        var frame = MakeFrame();
        var solution = new NodePlanSolution(
            frame, Vec2.Zero, ManeuverNodeMath.ElementsFromState(EarthMu, frame.RelativePositionM, frame.RelativeVelocityMS, 2000)!, 0, null);
        Assert.Null(Build(solution));
    }
}
