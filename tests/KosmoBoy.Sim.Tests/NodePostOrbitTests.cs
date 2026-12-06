extern alias KosmoBoyApp;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Чистые расчёты апсид и горизонта узла (тикет 90): высота апсиды в подписи — от тела,
/// а не от Солнца; горизонт при узле позади якоря не схлопывается; орбита «после узла»
/// на исполнении плана — от финала численного планового прогноза, без двойного учёта Δv.
/// </summary>
public sealed class NodePostOrbitTests
{
    private const double EarthMu = 3.986004418e14;
    private const double EarthRadiusM = 6.371e6;
    private const double OrbitRadiusM = 1e7;
    private const double HorizonSec = 10_000;
    private const double NodeTime = 2000;

    private static (Simulation Simulation, SideId Player) EarthOrbit()
    {
        var scenario = SensorScenarios.TwoShips(
            "node-post-orbit",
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

    [Fact]
    public void Apsis_altitude_is_measured_from_the_body_not_from_the_sun()
    {
        // Д1 (тикет 90): точка у Земли на r = 6,68·10⁶ м на гелиоцентрической позиции —
        // высота в подписи ~309 км, а не ~147·10⁶ км.
        var bodyCenterM = new Vec2(1.496e11, 0);
        var direction = new Vec2(0.6, 0.8);
        var markerPositionM = bodyCenterM + (6.68e6 * direction);
        var altitudeM = KosmoBoyApp::KosmoBoy.App.NodePostOrbit.ApsisAltitudeAboveBodyM(markerPositionM, bodyCenterM, EarthRadiusM);
        Assert.Equal(6.68e6 - EarthRadiusM, altitudeM, 3);

        // Маркер внутри тела — прежнее поведение Math.Max: ноль, не отрицательное число.
        var insideM = bodyCenterM + (6.0e6 * direction);
        Assert.Equal(0, KosmoBoyApp::KosmoBoy.App.NodePostOrbit.ApsisAltitudeAboveBodyM(insideM, bodyCenterM, EarthRadiusM), 1e-6);
    }

    [Fact]
    public void Horizon_with_the_node_ahead_of_the_anchor_adds_the_lead_to_the_post_period()
    {
        // Узел впереди якоря (тикет 104): время до узла (1000 с) входит в горизонт через
        // extraLeadSec, виток орбиты после узла — через 1,05·P.
        var goal = KosmoBoyApp::KosmoBoy.App.ForecastHorizon.GoalSec(
            screenBranchSec: 0,
            currentPeriodSec: 5_500,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: 1e9,
            extraLeadSec: 1_000);
        Assert.Equal(5_500 * 1.05 + 1_000, goal, 1e-6);
    }

    [Fact]
    public void Elements_from_the_planned_final_segment_put_apsides_on_the_line()
    {
        var (simulation, player) = EarthOrbit();
        var ballistic = simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth");
        var nearest = ballistic.Nodes
            .OrderBy(node => Math.Abs(node.GameTimeSec - NodeTime))
            .First();
        var frame = simulation.ResolveNodeFrame(player, nearest.State.Motion.PositionM, nearest.State.Motion.VelocityMS, NodeTime);

        // Численная линия после узла: предпросмотр с виртуальным маневром +300 м/с.
        var preview = simulation.PredictShipNodePreview(
            player,
            HorizonSec,
            Simulation.BuildNodePreviewManeuver(
                0,
                NodeTime - 60,
                NodeTime,
                ManeuverNodeMath.BuildOrders(NodeTime, 300, 0, frame.RelativeVelocityMS, NodeTime - 60)!),
            "node-1",
            frameBodyId: "earth");

        // Элементы из финального участка линии — единственный источник для маркеров и горизонта.
        var elements = KosmoBoyApp::KosmoBoy.App.NodePostOrbit.FromPlannedFinalSegment(preview, frame.GravitationalParameterM3PerS2, NodeTime);
        Assert.NotNull(elements);
        Assert.Equal(NodeOrbitKind.Ellipse, elements!.Kind);

        var periDirection = new Vec2(
            Math.Cos(elements.PeriapsisArgumentRad),
            Math.Sin(elements.PeriapsisArgumentRad));
        var periPoint = periDirection * elements.PeriapsisRadiusM;
        var apoPoint = periDirection * (-elements.ApoapsisRadiusM!.Value);
        var speed = frame.RelativeVelocityMS.Length;

        // Допуск — хорда самого грубого шага линии, как в тестах стыков тикета 81.
        var gap = MaxNodeGapNear(preview, elements.PeriapsisTimeSec, 600);
        var tolerance = 2 * gap * speed;
        var periError = DistanceToRelativePolyline(preview, periPoint);
        Assert.True(periError <= tolerance,
            $"Перицентр отошёл от плановой линии на {periError:0} м > {tolerance:0} м.");

        var apoPassSec = elements.PeriapsisTimeSec + (elements.PeriodSec!.Value / 2);
        Assert.True(apoPassSec < preview.Nodes[^1].GameTimeSec,
            $"Апоцентр за горизонтом ({apoPassSec:0} с) — тест потерял смысл.");
        var apoGap = MaxNodeGapNear(preview, apoPassSec, 600);
        var apoTolerance = 2 * apoGap * speed;
        var apoError = DistanceToRelativePolyline(preview, apoPoint);
        Assert.True(apoError <= apoTolerance,
            $"Апоцентр отошёл от плановой линии на {apoError:0} м > {apoTolerance:0} м.");
    }

    [Fact]
    public void Mid_burn_planned_forecast_period_does_not_double_count_delta_v()
    {
        // Д5 (тикет 90): на середине прожига период финальной орбиты планового прогноза
        // совпадает с периодом после отсечки — прогноз уже численно интегрирует остаток
        // прожига, и добавлять импульс Δv к его финалу нельзя.
        var (simulation, player) = EarthOrbit();
        simulation.Submit(ShipOrders.Burn(300, atGameTimeSec: 600));

        // Дойти до середины прожига.
        SandboxScenario.AdvanceThrough(simulation, 550);
        while (simulation.Snapshot().Ships.Single(ship => ship.State.Side == player).State.Maneuver
               is not { Phase: ManeuverPhase.Burning }
               && simulation.GameTimeSec < 900)
        {
            SandboxScenario.AdvanceThrough(simulation, simulation.GameTimeSec + 5);
        }

        var midBurnState = simulation.Snapshot().Ships.Single(ship => ship.State.Side == player).State;
        Assert.True(midBurnState.Maneuver is { Phase: ManeuverPhase.Burning },
            $"Корабль не вошёл в прожиг к t={simulation.GameTimeSec:0}.");
        var midBurn = simulation.PredictShip(player, 60_000, frameBodyId: "earth");
        var midBurnElements = KosmoBoyApp::KosmoBoy.App.NodePostOrbit.FromPlannedFinalSegment(midBurn, EarthMu, NodeTime);
        Assert.NotNull(midBurnElements);
        Assert.NotNull(midBurnElements!.PeriodSec);

        // Дождаться отсечки (маневр остаётся с фазой Completed) и снять период той же орбиты.
        var deadlineSec = simulation.GameTimeSec + 5_000;
        while (simulation.Snapshot().Ships.Single(ship => ship.State.Side == player).State.Maneuver
               is { Phase: not ManeuverPhase.Completed }
               && simulation.GameTimeSec < deadlineSec)
        {
            SandboxScenario.AdvanceThrough(simulation, simulation.GameTimeSec + 10);
        }

        Assert.True(simulation.Snapshot().Ships.Single(ship => ship.State.Side == player).State.Maneuver
            is null or { Phase: ManeuverPhase.Completed },
            "Прожиг не дошёл до отсечки.");
        var afterBurn = simulation.PredictShip(player, 60_000, frameBodyId: "earth");
        var afterBurnElements = KosmoBoyApp::KosmoBoy.App.NodePostOrbit.FromPlannedFinalSegment(afterBurn, EarthMu, simulation.GameTimeSec);
        Assert.NotNull(afterBurnElements?.PeriodSec);

        var midPeriodSec = midBurnElements!.PeriodSec!.Value;
        var afterPeriodSec = afterBurnElements!.PeriodSec!.Value;
        Assert.True(Math.Abs(midPeriodSec - afterPeriodSec) / afterPeriodSec < 0.01,
            $"Период финальной орбиты на прожиге {midPeriodSec:0} с разошёлся с периодом после отсечки {afterPeriodSec:0} с.");
    }

    [Fact]
    public void Apsides_of_a_high_final_orbit_lie_on_the_planned_line()
    {
        // Д1 (тикет 91): после большого Δv орбита сильно вытянута; хвост плановой линии идёт
        // редкими шагами, и хордовая скорость по нему разносила апсиды (живой кадр —
        // «апоцентр 170 819 км» в стороне от линии). Элементы обязаны лечь на линию.
        var (simulation, player) = EarthOrbit();
        var ballistic = simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth");
        var nearest = ballistic.Nodes
            .OrderBy(node => Math.Abs(node.GameTimeSec - NodeTime))
            .First();
        var frame = simulation.ResolveNodeFrame(player, nearest.State.Motion.PositionM, nearest.State.Motion.VelocityMS, NodeTime);

        // +2 000 м/с с круговой 6 313 м/с: a ≈ 38·10⁶ м, e ≈ 0,74, период ≈ 20 ч.
        const double DvAlong = 2000;
        const double PreviewHorizonSec = 200_000;
        var preview = simulation.PredictShipNodePreview(
            player,
            PreviewHorizonSec,
            Simulation.BuildNodePreviewManeuver(
                0,
                NodeTime - 60,
                NodeTime,
                ManeuverNodeMath.BuildOrders(NodeTime, DvAlong, 0, frame.RelativeVelocityMS, NodeTime - 60)!),
            "node-high",
            frameBodyId: "earth");

        var elements = KosmoBoyApp::KosmoBoy.App.NodePostOrbit.FromPlannedFinalSegment(
            preview, frame.GravitationalParameterM3PerS2, NodeTime);
        Assert.NotNull(elements);
        Assert.Equal(NodeOrbitKind.Ellipse, elements!.Kind);
        Assert.True(elements.ApoapsisRadiusM!.Value > 4e7,
            $"Финальная орбита потеряла вытянутость: апоцентр {elements.ApoapsisRadiusM!.Value:0} м.");

        var periDirection = new Vec2(
            Math.Cos(elements.PeriapsisArgumentRad),
            Math.Sin(elements.PeriapsisArgumentRad));
        var apoPoint = periDirection * (-elements.ApoapsisRadiusM!.Value);
        var apoPassSec = elements.PeriapsisTimeSec + (elements.PeriodSec!.Value / 2);
        Assert.True(apoPassSec < preview.Nodes[^1].GameTimeSec,
            $"Апоцентр за горизонтом ({apoPassSec:0} с) — тест потерял смысл.");

        var apoGap = MaxNodeGapNear(preview, apoPassSec, 3_600);
        var apoSpeed = elements.SemiLatusRectumM / elements.ApoapsisRadiusM!.Value;
        var apoTolerance = 2 * apoGap * apoSpeed + 60_000;
        var apoError = DistanceToRelativePolyline(preview, apoPoint);
        Assert.True(apoError <= apoTolerance,
            $"Апоцентр вытянутой орбиты отошёл от плановой линии на {apoError:0} м > {apoTolerance:0} м.");
    }

    [Fact]
    public void Horizon_extension_flag_tracks_the_maneuver()
    {
        // Д2 (тикет 91): пока последний узел прогноза внутри маневра, продление горизонта
        // обязано продолжаться; после отсечки период по финалу доверять можно.
        var (simulation, player) = EarthOrbit();
        simulation.Submit(ShipOrders.Burn(300, atGameTimeSec: 600));
        SandboxScenario.AdvanceThrough(simulation, 550);
        while (simulation.Snapshot().Ships.Single(ship => ship.State.Side == player).State.Maneuver
               is not { Phase: ManeuverPhase.Burning }
               && simulation.GameTimeSec < 900)
        {
            SandboxScenario.AdvanceThrough(simulation, simulation.GameTimeSec + 5);
        }

        // Короткий горизонт: последний узел — внутри прожига (прожиг 300 м/с длится
        // порядка сотни секунд, горизонт 60 с не дотягивает до отсечки).
        var insideManeuver = simulation.PredictShip(player, 60, frameBodyId: "earth");
        Assert.True(KosmoBoyApp::KosmoBoy.App.NodePostOrbit.NeedsHorizonExtension(insideManeuver),
            "Прогноз с коротким горизонтом на прожиге не запросил продление.");

        var deadlineSec = simulation.GameTimeSec + 5_000;
        while (simulation.Snapshot().Ships.Single(ship => ship.State.Side == player).State.Maneuver
               is { Phase: not ManeuverPhase.Completed }
               && simulation.GameTimeSec < deadlineSec)
        {
            SandboxScenario.AdvanceThrough(simulation, simulation.GameTimeSec + 10);
        }

        var afterBurn = simulation.PredictShip(player, 1_000, frameBodyId: "earth");
        Assert.False(KosmoBoyApp::KosmoBoy.App.NodePostOrbit.NeedsHorizonExtension(afterBurn),
            "После отсечки продление горизонта не останавливается.");
    }

    [Fact]
    public void Horizon_extension_never_lowers_the_goal()
    {
        // Тикет 120: продление (удвоение с полом и потолком) не должно понижать задание
        // горизонта. На солнечной орбите цель от периода витка (~130 млн с) больше потолка
        // продления (10 суток), и прежняя формула Math.Min(…, cap) обрезала горизонт до
        // потолка — линия прогноза пропадала после добавления маневра в план.
        const double FloorSec = 7_200;
        const double CapSec = 864_000;

        // Цель больше потолка: продление оставляет её без изменения.
        Assert.Equal(130_000_000,
            KosmoBoyApp::KosmoBoy.App.ForecastHorizon.ExtendGoalSec(130_000_000, FloorSec, CapSec));

        // Цель внутри диапазона: удвоение.
        Assert.Equal(20_000,
            KosmoBoyApp::KosmoBoy.App.ForecastHorizon.ExtendGoalSec(10_000, FloorSec, CapSec));

        // Цель ниже пола: поднимается до пола.
        Assert.Equal(FloorSec,
            KosmoBoyApp::KosmoBoy.App.ForecastHorizon.ExtendGoalSec(1_000, FloorSec, CapSec));

        // Удвоение упирается в потолок: ровно потолок.
        Assert.Equal(CapSec,
            KosmoBoyApp::KosmoBoy.App.ForecastHorizon.ExtendGoalSec(600_000, FloorSec, CapSec));
    }
}
