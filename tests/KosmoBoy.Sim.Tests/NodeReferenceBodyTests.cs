extern alias KosmoBoyApp;

using KosmoBoy.Sim;
using GameView = KosmoBoyApp::KosmoBoy.App.GameView;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Тело отсчёта узла — фиксация при постановке и ручной выбор (тикет 141):
/// <see cref="Simulation.ResolveNodePlan"/> принимает тело аргументом (null — прежнее поведение,
/// тело рамки линии); подача плана фиксирует его в обоих приказах; <see cref="Simulation.RebaseNodeDeltaV"/>
/// пересчитывает компоненты в другом теле, сохраняя мировой вектор Δv; μ тела элементов
/// приходит из решения ядра; перечень вариантов списка панели наследует правило тела рамки.
/// </summary>
public sealed class NodeReferenceBodyTests
{
    private const double EarthOrbitRadiusM = 1e7;
    private const double SolarOrbitRadiusM = 4e8; // дальше границы доминирования Земли
    private const double EarthHorizonSec = 10_000;
    private const double SolarHorizonSec = 400_000;
    private const double SolarNodeTime = 100_000;

    private static (Simulation Simulation, SideId Player, ShipPrediction Ballistic) EarthFixture() =>
        OrbitFixture("node-reference-body-earth", EarthOrbitRadiusM, EarthHorizonSec);

    private static (Simulation Simulation, SideId Player, ShipPrediction Ballistic) SolarFixture() =>
        OrbitFixture("node-reference-body-solar", SolarOrbitRadiusM, SolarHorizonSec);

    private static (Simulation Simulation, SideId Player, ShipPrediction Ballistic) OrbitFixture(
        string name, double semiMajorAxisM, double horizonSec)
    {
        var scenario = SensorScenarios.TwoShips(
            name,
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM,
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
        return (simulation, player, simulation.PredictShipBallistic(player, horizonSec, frameBodyId: "earth"));
    }

    private static double BodyMu(Simulation simulation, string bodyId)
    {
        var catalog = simulation.Catalog;
        var body = catalog.Find(bodyId)
            ?? throw new InvalidOperationException($"Body '{bodyId}' is missing.");
        return catalog.GravitationalParameter(body);
    }

    // ==== ResolveNodePlan: тело аргументом ====

    [Fact]
    public void Resolve_node_plan_with_frame_body_uses_that_body_for_the_delta_v_basis()
    {
        var (simulation, player, ballistic) = EarthFixture();

        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, 2000, dvAlongMS: 300, dvPerpMS: 40,
            frameBodyId: "sun")!;

        Assert.Equal("sun", solution.Frame.BodyId);
        var expected = ManeuverNodeMath.DvVector(solution.Frame, 300, 40);
        Assert.True((solution.DvWorldMS - expected).Length < 1e-9);
    }

    [Fact]
    public void Resolve_node_plan_without_frame_body_keeps_the_line_frame()
    {
        var (simulation, player, ballistic) = EarthFixture();

        var withLine = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, 2000, 300, 40)!;
        var explicitLine = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, 2000, 300, 40,
            frameBodyId: ballistic.FrameBodyId)!;

        // Прежнее поведение: тело рамки линии; явная передача того же тела — то же решение.
        Assert.Equal(ballistic.FrameBodyId, withLine.Frame.BodyId);
        Assert.Equal(withLine, explicitLine);
    }

    [Fact]
    public void Elements_mu_matches_the_elements_body_in_both_ticket_140_cases()
    {
        // Замкнутая орбита вокруг доминирующего тела (Земля) — μ Земли.
        var (earthSimulation, earthPlayer, earthBallistic) = EarthFixture();
        var earthSolution = earthSimulation.ResolveNodePlan(
            earthPlayer, earthBallistic, earthSimulation.GameTimeSec, 2000, 50, 0)!;
        Assert.Equal("earth", earthSolution.ElementsBodyId);
        Assert.Equal(BodyMu(earthSimulation, "earth"), earthSolution.ElementsGravitationalParameterM3PerS2, 1e-3);

        // Незамкнутая относительно Земли (узел в солнечной орбите) — элементы звезды, μ звезды.
        var (solarSimulation, solarPlayer, solarBallistic) = SolarFixture();
        var solarSolution = solarSimulation.ResolveNodePlan(
            solarPlayer, solarBallistic, solarSimulation.GameTimeSec, SolarNodeTime, 100, 0)!;
        Assert.Equal("sun", solarSolution.ElementsBodyId);
        Assert.Equal(BodyMu(solarSimulation, "sun"), solarSolution.ElementsGravitationalParameterM3PerS2, 1e-3);
    }

    // ==== RebaseNodeDeltaV ====

    [Fact]
    public void Rebase_keeps_the_world_delta_v_vector()
    {
        var (simulation, player, ballistic) = EarthFixture();
        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, 2000, 300, 40)!;
        var dvWorld = solution.DvWorldMS;

        var rebase = simulation.RebaseNodeDeltaV(player, ballistic, 2000, dvWorld, "sun")!;

        Assert.Equal("sun", rebase.Frame.BodyId);
        var back = ManeuverNodeMath.DvVector(rebase.Frame, rebase.DvAlongMS, rebase.DvPerpMS);
        Assert.True((dvWorld - back).Length < 1e-9);
    }

    [Fact]
    public void Rebase_frame_matches_resolve_node_plan_frame()
    {
        var (simulation, player, ballistic) = EarthFixture();
        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, 2000, 300, 40, frameBodyId: "sun")!;
        var rebase = simulation.RebaseNodeDeltaV(
            player, ballistic, 2000, solution.DvWorldMS, "sun")!;

        Assert.Equal(solution.Frame.BodyId, rebase.Frame.BodyId);
        Assert.Equal(solution.Frame.RelativePositionM, rebase.Frame.RelativePositionM);
        Assert.Equal(solution.Frame.RelativeVelocityMS, rebase.Frame.RelativeVelocityMS);
        Assert.Equal(solution.Frame.GravitationalParameterM3PerS2, rebase.Frame.GravitationalParameterM3PerS2, 1e-9);
    }

    [Fact]
    public void Rebase_outside_the_line_returns_null()
    {
        var (simulation, player, ballistic) = EarthFixture();
        var beyondLine = ballistic.Nodes[^1].GameTimeSec + 10;

        Assert.Null(simulation.RebaseNodeDeltaV(player, ballistic, beyondLine, new Vec2(10, 0), "sun"));
    }

    [Fact]
    public void Rounded_rebase_keeps_the_world_vector_within_one_step_per_component()
    {
        // Окно округляет компоненты к кванту Δv (тикет 141, решение п. 4): расхождение
        // мирового вектора после смены — не больше кванта с каждой компонентой.
        var (simulation, player, ballistic) = EarthFixture();
        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, 2000, 313, 37)!;
        var rebase = simulation.RebaseNodeDeltaV(
            player, ballistic, 2000, solution.DvWorldMS, "sun")!;
        var along = Math.Round(rebase.DvAlongMS / 5) * 5;
        var perp = Math.Round(rebase.DvPerpMS / 5) * 5;

        var rounded = ManeuverNodeMath.DvVector(rebase.Frame, along, perp);
        Assert.True((solution.DvWorldMS - rounded).Length <= Math.Sqrt(2) * 2.5 + 1e-9);
    }

    // ==== Перечень вариантов панели (правило тела рамки, без второй копии) ====

    [Fact]
    public void Frame_body_choices_follow_the_level_rule_and_keep_the_current_body()
    {
        var (simulation, player, _) = EarthFixture();
        var ship = simulation.Snapshot().Ships.Single(candidate => candidate.State.Side == player);
        var bodies = simulation.Snapshot().Bodies;

        // Земля в доминировании: корабельный и планетный уровни дают Землю, гелиоцентрический —
        // звезду; повторы сняты, порядок корабельный → планетный → гелиоцентрический.
        var choices = GameView.NodeFrameBodyChoices(bodies, ship, currentBodyId: null);
        Assert.Equal(new[] { "earth", "sun" }, choices);

        // Текущее тело, которого в перечне нет, добавляется последним.
        var withCurrent = GameView.NodeFrameBodyChoices(bodies, ship, "mars");
        Assert.Equal(new[] { "earth", "sun", "mars" }, withCurrent);
    }
}
