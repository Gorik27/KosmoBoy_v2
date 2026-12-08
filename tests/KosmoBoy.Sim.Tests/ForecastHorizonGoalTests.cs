extern alias KosmoBoyApp;

using ForecastHorizon = KosmoBoyApp::KosmoBoy.App.ForecastHorizon;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Единый горизонт расчёта (тикет 104): одна функция <c>ForecastHorizon.GoalSec</c> для всех
/// линий — баллистической, плановой, предпросмотра узла. Узел задаёт <c>extraLeadSec</c>.
/// </summary>
public sealed class ForecastHorizonGoalTests
{
    private const double HyperbolicFloorSec = 3_600;
    private const double HyperbolicCeilingSec = 20 * 365.25 * 86_400;

    [Fact]
    public void Hyperbola_reaches_the_screen_branch_when_it_is_longer()
    {
        // Гипербола (периода нет): горизонт не короче экранной ветки — линия доходит до края.
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 50_000,
            currentPeriodSec: null,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(50_000, goal, 6);
    }

    [Fact]
    public void Hyperbola_is_capped_by_the_ceiling()
    {
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 1e12,
            currentPeriodSec: null,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(HyperbolicCeilingSec, goal, 6);
    }

    [Fact]
    public void Closed_orbit_is_1_05_period_or_the_screen_branch_whichever_is_longer()
    {
        const double periodSec = 10_000;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(periodSec * 1.05, goal, 6);
    }

    [Fact]
    public void Extra_lead_is_added_to_a_closed_orbit_horizon()
    {
        const double periodSec = 10_000;
        const double leadSec = 25_000;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: leadSec);
        Assert.Equal(periodSec * 1.05 + leadSec, goal, 6);
    }

    [Fact]
    public void Extra_lead_defaults_to_zero()
    {
        var withDefault = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: 10_000,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        var explicitZero = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: 10_000,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: 0);
        Assert.Equal(withDefault, explicitZero, 6);
    }

    [Fact]
    public void Node_already_behind_the_anchor_leaves_only_the_orbit_closure()
    {
        // Узел позади якоря (прожиг начался): вызывающий код отсекает время до узла нулём,
        // поэтому горизонт равен 1,05·P — без отрицательного слагаемого (тикет 90, Д4).
        const double periodSec = 5_500;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 0,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: 0);
        Assert.Equal(periodSec * 1.05, goal, 6);
    }

    [Fact]
    public void Node_on_a_later_revolution_is_covered_by_the_horizon()
    {
        // Узел на несколько витков вперёд: горизонт не короче времени до узла плюс виток.
        const double periodSec = 10_000;
        const double nodeLeadSec = 3.5 * periodSec;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: nodeLeadSec);
        Assert.True(goal >= nodeLeadSec + periodSec,
            $"Горизонт {goal:0} с не покрывает узел на {nodeLeadSec:0} с плюс виток.");
    }

    [Fact]
    public void Node_horizon_uses_the_pre_node_orbit_period()
    {
        // Тикет 139: подъём баллистической линии узлом считается от доузловой орбиты
        // (виток Земли 5 430,92 с), а не от орбиты после узла в теле Δv-рамки.
        // Околоземной узел (lead 840 с): горизонт = lead + 1,05·P_Земли ≈ 6 542 с.
        const double earthPeriodSec = 5_430.918;
        const double leadSec = 840;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 0,
            currentPeriodSec: earthPeriodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: leadSec);
        Assert.Equal(leadSec + earthPeriodSec * 1.05, goal, 1);
        Assert.Equal(6_542.5, goal, 1);
    }
}

/// <summary>
/// Точка входа политики горизонта (тикет 107): экранная ветка считается внутри, а правило
/// рамки звезды (тикеты 105, 106) применяется в одном месте — планетно-доминируемый корабль
/// в гелио-рамке не включает экранную ветку, пока орбита (или орбита после узла) замкнута.
/// </summary>
public sealed class ForecastHorizonEntryRuleTests
{
    private const double HyperbolicCeilingSec = 20 * 365.25 * 86_400;

    private static ShipSnapshot Ship(string dominantBodyId, double? orbitPeriodSec) => new()
    {
        State = new ShipState
        {
            Side = new SideId("player"),
            Motion = new ProbeState(new Vec2(0, 6_678_000), new Vec2(7_730, 0)),
            AngleRad = 0,
            AngularVelocityRadPerSec = 0,
            Tanks = Array.Empty<TankState>(),
            TankOrder = Array.Empty<int>(),
            AmmoCount = 0,
            DecoyCount = 0,
        },
        ShipId = "korvet",
        ShipName = "Корвёт",
        DefinitionFingerprint = "test",
        Tanks = Array.Empty<TankSnapshot>(),
        Performance = new ShipPerformance
        {
            WetMassKg = 418_000,
            DryMassKg = 418_000,
            AmmoMassKg = 0,
            DecoyCount = 0,
            DecoyMassKg = 0,
            MainPropellantKg = 0,
            MainPropellantCapacityKg = 0,
            RcsPropellantKg = 0,
            RcsPropellantCapacityKg = 0,
            DeltaVWithJettisonMS = 0,
            DeltaVWithoutJettisonMS = 0,
            FullThrustTimeSec = 0,
            FullThrustAccelerationMPerS2 = 0,
            ThrustN = 0,
            MainMassFlowKgPerSec = 0,
            MomentOfInertiaKgM2 = 0,
            CurrentThrustN = 0,
            CurrentAccelerationMPerS2 = 0,
            RcsTorqueNm = 0,
            GyroTorqueNm = 0,
            RcsEnabled = false,
            RcsMassFlowKgPerSecPerNm = 0,
            RcsHalfTurnPropellantKg = 0,
            RcsHalfTurnCount = 0,
        },
        DominantBodyId = dominantBodyId,
        RelativeState = new ProbeState(new Vec2(0, 6_678_000), new Vec2(7_730, 0)),
        Orbit = new ShipOrbit
        {
            BodyId = dominantBodyId,
            BodyName = dominantBodyId,
            IsClosed = orbitPeriodSec is not null,
            SemiMajorAxisM = 6_678_000,
            Eccentricity = 0,
            PeriapsisRadiusM = 6_678_000,
            ApoapsisRadiusM = orbitPeriodSec is not null ? 6_678_000 : null,
            PeriapsisLongitudeRad = 0,
            MeanAnomalyRad = 0,
            PeriodSec = orbitPeriodSec,
        },
        SolarOrbit = new ShipOrbit
        {
            BodyId = "sun",
            BodyName = "Солнце",
            IsClosed = true,
            SemiMajorAxisM = 1.496e11,
            Eccentricity = 0,
            PeriapsisRadiusM = 1.496e11,
            ApoapsisRadiusM = 1.496e11,
            PeriapsisLongitudeRad = 0,
            MeanAnomalyRad = 0,
            PeriodSec = 365.25 * 86_400,
        },
    };

    [Fact]
    public void Planet_bound_ship_in_solar_frame_excludes_the_screen_branch()
    {
        // Гелио-зум дал бы экранной ветке десятки лет (тикет 105): орбита замкнута —
        // горизонт меряется планетным витком, экранная ветка не входит.
        const double periodSec = 5_430.92;
        var goal = ForecastHorizon.HorizonGoalSec(
            Ship("earth", periodSec),
            starId: "sun",
            frameBodyId: "sun",
            screenSpanM: 1e10, // экранная ветка при скорости 1 м/с была бы 2e10 с
            relativeSpeedMS: 1,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(periodSec * 1.05, goal, 6);
    }

    [Fact]
    public void Planet_bound_ship_in_solar_frame_with_open_orbit_keeps_the_screen_branch()
    {
        // Уход от планеты (тикет 53, дефект A тикета 107): орбита после узла незамкнута —
        // экранная ветка входит с полом и потолком гиперболы.
        var goal = ForecastHorizon.HorizonGoalSec(
            Ship("earth", null),
            starId: "sun",
            frameBodyId: "sun",
            screenSpanM: 2_000,
            relativeSpeedMS: 1,
            currentPeriodSec: null,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: 3_600);
        Assert.Equal(2_000 * 2 + 3_600, goal, 6);
    }

    [Fact]
    public void Planet_bound_ship_in_solar_frame_with_open_orbit_is_capped_by_the_ceiling()
    {
        // Потолок гиперболы — предохранитель расчёта и в точке входа тоже.
        var goal = ForecastHorizon.HorizonGoalSec(
            Ship("earth", null),
            starId: "sun",
            frameBodyId: "sun",
            screenSpanM: 1e12,
            relativeSpeedMS: 1,
            currentPeriodSec: null,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(HyperbolicCeilingSec, goal, 6);
    }

    [Fact]
    public void Star_dominant_ship_in_solar_frame_keeps_the_screen_branch()
    {
        // Корабль, доминируемый звездой (тикет 101): правило планетного витка не применяется,
        // экранная ветка входит в гиперболический горизонт.
        var goal = ForecastHorizon.HorizonGoalSec(
            Ship("sun", null),
            starId: "sun",
            frameBodyId: "sun",
            screenSpanM: 2_000,
            relativeSpeedMS: 1,
            currentPeriodSec: null,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(2_000 * 2, goal, 6);
    }

    [Fact]
    public void Planet_bound_ship_in_body_frame_keeps_the_screen_branch()
    {
        // В рамке тела (планетный вид) экранной веткой меряется не виток: правило только
        // для гелио-рамки, и при короткой экранной ветке она участвует наравне с витком.
        const double periodSec = 5_430.92;
        var goal = ForecastHorizon.HorizonGoalSec(
            Ship("earth", periodSec),
            starId: "sun",
            frameBodyId: "earth",
            screenSpanM: 1e10,
            relativeSpeedMS: 1,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(1e10 * 2, goal, 6);
    }

    [Fact]
    public void Escaping_plan_from_a_closed_orbit_reaches_the_ceiling_in_solar_frame()
    {
        // Смешанный случай (тикет 104) в гелио-рамке: план есть и уводит на гиперболу —
        // экранная ветка не входит (орбита замкнута), расчёт продлевается до потолка.
        var goal = ForecastHorizon.HorizonGoalSec(
            Ship("earth", 5_430.92),
            starId: "sun",
            frameBodyId: "sun",
            screenSpanM: 1e10,
            relativeSpeedMS: 1,
            currentPeriodSec: 5_430.92,
            plannedPeriodSec: null,
            plannedHasEstimate: true,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(HyperbolicCeilingSec, goal, 6);
    }
}
