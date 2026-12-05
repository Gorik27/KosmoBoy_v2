using KosmoBoy.Sim;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Решатель (solver) переходов маневра — единая машина фаз мира (тикет 115). Таблицы «фаза × условие →
/// результат» для четырёх функций: план разворота (<see cref="ManeuverTransitions.PlanTurn"/>),
/// старт разворота (<see cref="ManeuverTransitions.StartTurn"/>), граница шага с каскадом
/// (<see cref="ManeuverTransitions.Advance"/>) и ближайшее событие маневра
/// (<see cref="ManeuverTransitions.NextEventSec"/>). Тексты событий журнала и их порядок — забота
/// мира (<c>Simulation</c>); их побитово держат характеризационные тесты тикета 114.
/// </summary>
public sealed class ManeuverTransitionsTests
{
    private const double TimeEpsilonSec = Simulation.TimeEpsilonValue;

    /// <summary>Граница шага, на которой решаются все таблицы, с.</summary>
    private const double BoundarySec = 100;

    /// <summary>Угол корпуса и цели наведения, при котором корпус выровнен: ошибка 0, угловая скорость 0.</summary>
    private const double AlignedAngleRad = 1.25;

    /// <summary>Ошибка угла заведомо вне мёртвой зоны автопилота (1e-3 рад), рад.</summary>
    private const double MisalignmentRad = 0.5;

    /// <summary>Порог «опоздания» плана разворота, с: значение зафиксировано тикетом 115.</summary>
    private const double LateThresholdSec = 1e-6;

    private const double BurnDeltaVMS = 1_000;

    /// <summary>Время до исчерпания маршевого топлива на полной тяге, с: событие по топливу для горящего маневра.</summary>
    private static double TimeToFuelSec => Korvet.Model.MainPropellantKg(Korvet.State) / Korvet.Model.MainMassFlowKgPerSecAt(1.0);

    /// <summary>Время прожига <see cref="BurnDeltaVMS"/> на полной тяге, с: событие отсечки по Δv.</summary>
    private static double TimeToDeltaVSec => Korvet.Model.BurnTimeForDeltaVMS(Korvet.State, BurnDeltaVMS, 1.0);

    private static BurnGuidance Aligned => new(AlignedAngleRad, 0);

    private static BurnGuidance Misaligned => new(AlignedAngleRad + MisalignmentRad, 0);

    /// <summary>Модель и начальное состояние корабля (корпус в нуле, без маневра) при заданном делителе инерции ориентации.</summary>
    private readonly record struct Fixture(ShipModel Model, ShipState State);

    private static readonly Fixture Korvet = CaptureKorvet(SimulationConfig.Default.AttitudeInertiaDivisor);

    private static readonly Fixture KorvetIronman = CaptureKorvet(1);

    /// <summary>Оценка разворота корпуса на <see cref="MisalignmentRad"/> из покоя, с: план при этих входных обязан равняться ей.</summary>
    private static double MisalignmentEstimateSec => ShipDynamics.TurnTimeSec(MisalignmentRad, 0, AlphaMaxRadPerS2(Korvet));

    private static Fixture CaptureKorvet(double inertiaDivisor)
    {
        var simulation = Simulation.Create(
            SandboxScenario.Load("ship-korvet"),
            SandboxScenario.Seed,
            SimulationConfig.Default with { AttitudeInertiaDivisor = inertiaDivisor });
        var job = simulation.CaptureShipForecastJob(ShipOrders.Player, "earth", 3600, "anchor");
        return new Fixture(job.Model, job.ShipState);
    }

    private static double AlphaMaxRadPerS2(Fixture fixture) =>
        fixture.Model.AttitudeTorqueNm(fixture.State) / fixture.Model.MomentOfInertiaKgM2(fixture.State);

    private static ShipManeuver Maneuver(
        ManeuverPhase phase,
        double orderTimeSec = BoundarySec + 500,
        double turnStartTimeSec = BoundarySec - 20,
        double startTimeSec = BoundarySec + 14,
        ManeuverKind kind = ManeuverKind.Burn,
        bool hasDeadline = true,
        bool warnedLate = false,
        double throttle = 1.0,
        double deltaVRemainingMS = BurnDeltaVMS,
        DirectionPreset preset = DirectionPreset.Prograde) => new()
    {
        Kind = kind,
        // Скоростной пресет: в активных фазах предикат выравнивания спрашивает переданную цель
        // наведения (BurnGuidance.NeedsLiveTarget), у Fixed он смотрел бы на DirectionRad маневра.
        Preset = preset,
        DirectionRad = AlignedAngleRad,
        DeltaVTargetMS = BurnDeltaVMS,
        DeltaVRemainingMS = deltaVRemainingMS,
        Throttle = throttle,
        OrderTimeSec = orderTimeSec,
        HasDeadline = hasDeadline,
        TurnStartTimeSec = turnStartTimeSec,
        StartTimeSec = startTimeSec,
        Phase = phase,
        WarnedLate = warnedLate,
    };

    public static TheoryData<string, double, double, double, double, double, double, double, double, double> PlanRows =>
        new()
        {
            // имя, угол корпуса, ω корпуса, угол цели, ω цели, время приказа, граница, ожидаемая ошибка, ожидаемая относительная ω, ожидаемое начало
            { "четверть оборота из покоя: начало — конец разворота", 0, 0, Math.PI / 2, 0, 0, 0, Math.PI / 2, 0, double.NaN },
            { "начало не раньше времени приказа", 0, 0, Math.PI / 2, 0, 600, 0, Math.PI / 2, 0, 600 },
            { "оценка не успевает к приказу: начало — граница плюс оценка", 0, 0, Math.PI / 2, 0, 10, 0, Math.PI / 2, 0, double.NaN },
            { "граница позже времени приказа", 0, 0, Math.PI / 2, 0, 10, 50, Math.PI / 2, 0, double.NaN },
            { "корпус, вращающийся вместе с целью, считается покоящимся", 0, 0.02, Math.PI / 2, 0.02, 0, 0, Math.PI / 2, 0, double.NaN },
            { "захват угловой скорости цели добавляет слагаемое ω/α", 0, 0.02, Math.PI / 2, 0, 0, 0, Math.PI / 2, 0.02, double.NaN },
            { "встречное вращение складывается", 0, -0.02, Math.PI / 2, 0.01, 0, 0, Math.PI / 2, -0.03, double.NaN },
            { "цель за оборотом — та же короткая дуга", 0, 0, Math.PI / 2 + 4 * Math.PI, 0, 0, 0, Math.PI / 2, 0, double.NaN },
            { "цель дальше π — короткой дугой в другую сторону", 0, 0, Math.PI + 0.3, 0, 0, 0, -(Math.PI - 0.3), 0, double.NaN },
            { "ошибка в мёртвой зоне, покоящийся корпус — разворота нет", 0, 0, 5e-4, 0, 600, 700, 0, 0, 700 },
            { "одной угловой скорости вне мёртвой зоны достаточно для разворота", 0, 1e-3, 0, 0, 0, 0, 0, 1e-3, double.NaN },
        };

    [Theory]
    [MemberData(nameof(PlanRows))]
    public void PlanTurn_error_relative_omega_and_start_time(
        string name,
        double hullAngleRad,
        double hullOmegaRadPerSec,
        double targetAngleRad,
        double targetOmegaRadPerSec,
        double orderTimeSec,
        double boundaryTimeSec,
        double expectedErrorRad,
        double expectedRelativeOmegaRadPerSec,
        double expectedStartSec)
    {
        var state = Korvet.State with { AngleRad = hullAngleRad, AngularVelocityRadPerSec = hullOmegaRadPerSec };
        var expectedTurnSec = ShipDynamics.TurnTimeSec(expectedErrorRad, expectedRelativeOmegaRadPerSec, AlphaMaxRadPerS2(Korvet));
        if (double.IsNaN(expectedStartSec))
        {
            expectedStartSec = Math.Max(orderTimeSec, boundaryTimeSec + expectedTurnSec);
        }

        var plan = ManeuverTransitions.PlanTurn(
            state, Korvet.Model, new BurnGuidance(targetAngleRad, targetOmegaRadPerSec), orderTimeSec, boundaryTimeSec);

        Assert.True(plan.TurnTimeSec == expectedTurnSec, $"{name}: оценка {plan.TurnTimeSec:R} вместо {expectedTurnSec:R}");
        Assert.True(plan.StartTimeSec == expectedStartSec, $"{name}: начало {plan.StartTimeSec:R} вместо {expectedStartSec:R}");
    }

    [Fact]
    public void PlanTurn_ironman_inertia_makes_the_same_turn_ten_times_longer()
    {
        var target = new BurnGuidance(Math.PI / 2, 0);

        var normal = ManeuverTransitions.PlanTurn(Korvet.State, Korvet.Model, target, 0, 0);
        var ironman = ManeuverTransitions.PlanTurn(KorvetIronman.State, KorvetIronman.Model, target, 0, 0);

        // Инерция в ironman в 100 раз больше (AttitudeInertiaDivisor 100 → 1): ускорение в 100 раз меньше,
        // время релейного разворота — в √100 = 10 раз дольше.
        Assert.Equal(10 * normal.TurnTimeSec, ironman.TurnTimeSec, 9);
        Assert.Equal(10 * normal.StartTimeSec, ironman.StartTimeSec, 9);
    }

    public static TheoryData<string, ShipManeuver, bool, int, ManeuverPhase, double, double, bool> StartTurnRows
    {
        get
        {
            var estimateSec = MisalignmentEstimateSec;
            var plannedStartSec = BoundarySec + estimateSec;
            return new()
            {
                // имя, маневр, корпус выровнен, ожидаемые переходы, фаза, StartTimeSec, TurnStartTimeSec, WarnedLate
                {
                    "немедленный приказ, корпус не выровнен — Turning с новым планом",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec, hasDeadline: false),
                    false, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Turning, plannedStartSec, BoundarySec, false
                },
                {
                    "немедленный приказ, корпус выровнен — сразу Holding",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec, hasDeadline: false),
                    true, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Holding, BoundarySec, BoundarySec, false
                },
                {
                    "приказ с запасом — успевает, без предупреждения",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: plannedStartSec + 60),
                    false, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Turning, plannedStartSec + 60, BoundarySec, false
                },
                {
                    "оценка превышает время приказа больше порога — одно предупреждение",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: plannedStartSec - 1),
                    false, (int)(ManeuverTransition.TurnStarted | ManeuverTransition.LateAtTurnStart),
                    ManeuverPhase.Turning, plannedStartSec, BoundarySec, true
                },
                {
                    "время приказа уже прошло — предупреждение",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec - 50),
                    false, (int)(ManeuverTransition.TurnStarted | ManeuverTransition.LateAtTurnStart),
                    ManeuverPhase.Turning, plannedStartSec, BoundarySec, true
                },
                {
                    "опоздание в пределах порога (5e-7 с) — не опоздание",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: plannedStartSec - 5e-7),
                    false, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Turning, plannedStartSec, BoundarySec, false
                },
                {
                    "опоздание за порогом (2e-6 с) — опоздание",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: plannedStartSec - 2e-6),
                    false, (int)(ManeuverTransition.TurnStarted | ManeuverTransition.LateAtTurnStart),
                    ManeuverPhase.Turning, plannedStartSec, BoundarySec, true
                },
                {
                    "уже предупреждён — второго предупреждения нет",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec - 50, warnedLate: true),
                    false, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Turning, plannedStartSec, BoundarySec, true
                },
                {
                    "приказ доворота начинается так же, начала прожига здесь нет",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec, kind: ManeuverKind.Attitude),
                    true, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Holding, BoundarySec, BoundarySec, false
                },
                {
                    "старт разворота не завершает разворот и не начинает прожиг: только Holding",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec + 60),
                    true, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Holding, BoundarySec + 60, BoundarySec, false
                },
            };
        }
    }

    [Theory]
    [MemberData(nameof(StartTurnRows))]
    public void StartTurn_matches_recorded_phase_plan_and_late_flag(
        string name,
        ShipManeuver maneuver,
        bool hullAligned,
        int expectedTransitionsValue,
        ManeuverPhase expectedPhase,
        double expectedStartSec,
        double expectedTurnStartSec,
        bool expectedWarnedLate)
    {
        var expectedTransitions = (ManeuverTransition)expectedTransitionsValue;
        var state = Korvet.State with { AngleRad = AlignedAngleRad, AngularVelocityRadPerSec = 0 };

        var result = ManeuverTransitions.StartTurn(maneuver, state, Korvet.Model, hullAligned ? Aligned : Misaligned, BoundarySec);

        Assert.True(result.Transitions == expectedTransitions, $"{name}: {result.Transitions} вместо {expectedTransitions}");
        Assert.Equal(hullAligned ? 0 : MisalignmentEstimateSec, result.TurnTimeSec);
        Assert.Equal(expectedStartSec, result.PlannedStartTimeSec);
        AssertPlanFields(name, maneuver, result, expectedPhase, expectedStartSec, expectedTurnStartSec, expectedWarnedLate);
    }

    /// <summary>
    /// Маневр в результате меняет только поля плана разворота (фазу, начало прожига, начало
    /// разворота, флаг предупреждения); остальные поля — те же, что у маневра на входе.
    /// </summary>
    private static void AssertPlanFields(
        string name,
        ShipManeuver before,
        ManeuverTransitionResult result,
        ManeuverPhase expectedPhase,
        double expectedStartSec,
        double expectedTurnStartSec,
        bool expectedWarnedLate)
    {
        Assert.True(result.Maneuver.Phase == expectedPhase, $"{name}: фаза {result.Maneuver.Phase} вместо {expectedPhase}");
        Assert.True(result.Maneuver.StartTimeSec == expectedStartSec, $"{name}: начало {result.Maneuver.StartTimeSec:R} вместо {expectedStartSec:R}");
        Assert.True(result.Maneuver.TurnStartTimeSec == expectedTurnStartSec,
            $"{name}: начало разворота {result.Maneuver.TurnStartTimeSec:R} вместо {expectedTurnStartSec:R}");
        Assert.True(result.Maneuver.WarnedLate == expectedWarnedLate, $"{name}: WarnedLate {result.Maneuver.WarnedLate} вместо {expectedWarnedLate}");
        Assert.Equal(
            before with
            {
                Phase = expectedPhase,
                StartTimeSec = expectedStartSec,
                TurnStartTimeSec = expectedTurnStartSec,
                WarnedLate = expectedWarnedLate,
            },
            result.Maneuver);
    }

    public static TheoryData<string, ShipManeuver, bool, int, ManeuverPhase, double, double, bool> AdvanceRows
    {
        get
        {
            var estimateSec = MisalignmentEstimateSec;
            var plannedStartSec = BoundarySec + estimateSec;
            return new()
            {
                // имя, маневр, корпус выровнен, ожидаемые переходы, фаза, StartTimeSec, TurnStartTimeSec, WarnedLate
                {
                    "Completed: прожиг завершён, ничего не происходит",
                    Maneuver(ManeuverPhase.Completed, startTimeSec: BoundarySec + 1),
                    true, (int)(ManeuverTransition.None), ManeuverPhase.Completed, BoundarySec + 1, BoundarySec - 20, false
                },
                {
                    "Completed: приказ доворота завершён, ничего не происходит",
                    Maneuver(ManeuverPhase.Completed, startTimeSec: BoundarySec + 1, kind: ManeuverKind.Attitude),
                    true, (int)(ManeuverTransition.None), ManeuverPhase.Completed, BoundarySec + 1, BoundarySec - 20, false
                },
                {
                    "Waiting: время разворота впереди",
                    Maneuver(ManeuverPhase.Waiting, turnStartTimeSec: BoundarySec + 1),
                    false, (int)(ManeuverTransition.None), ManeuverPhase.Waiting, BoundarySec + 14, BoundarySec + 1, false
                },
                {
                    "Waiting: время разворота ровно в границе плюс допуск — разворот начинается",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: plannedStartSec + 60, turnStartTimeSec: BoundarySec + TimeEpsilonSec),
                    false, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Turning, plannedStartSec + 60, BoundarySec, false
                },
                {
                    "Waiting: время разворота за пределами допуска — ещё ждём",
                    Maneuver(ManeuverPhase.Waiting, turnStartTimeSec: BoundarySec + 2 * TimeEpsilonSec),
                    false, (int)(ManeuverTransition.None), ManeuverPhase.Waiting, BoundarySec + 14, BoundarySec + 2 * TimeEpsilonSec, false
                },
                {
                    "Waiting: корпус не выровнен — Turning, начало не раньше времени приказа",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: plannedStartSec + 60),
                    false, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Turning, plannedStartSec + 60, BoundarySec, false
                },
                {
                    "Waiting: план не успевает к времени приказа — предупреждение на старте разворота, начало позже приказа",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: plannedStartSec - 1),
                    false, (int)(ManeuverTransition.TurnStarted | ManeuverTransition.LateAtTurnStart),
                    ManeuverPhase.Turning, plannedStartSec, BoundarySec, true
                },
                {
                    "Waiting: корпус уже выровнен — сразу Holding, начало не раньше приказа",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec + 60),
                    true, (int)(ManeuverTransition.TurnStarted), ManeuverPhase.Holding, BoundarySec + 60, BoundarySec, false
                },
                {
                    "Waiting: корпус выровнен, время приказа наступило — начало прожига в ту же границу",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec),
                    true, (int)(ManeuverTransition.TurnStarted | ManeuverTransition.BurnStarted),
                    ManeuverPhase.Burning, BoundarySec, BoundarySec, false
                },
                {
                    "Waiting: корпус выровнен, время приказа прошло — предупреждение и начало прожига в одну границу",
                    Maneuver(ManeuverPhase.Waiting, orderTimeSec: BoundarySec - 5),
                    true, (int)(ManeuverTransition.TurnStarted | ManeuverTransition.LateAtTurnStart | ManeuverTransition.BurnStarted),
                    ManeuverPhase.Burning, BoundarySec, BoundarySec, true
                },
                {
                    "Turning: корпус выровнен — Holding, начало в время приказа",
                    Maneuver(ManeuverPhase.Turning, orderTimeSec: BoundarySec + 30, startTimeSec: BoundarySec + 14),
                    true, (int)(ManeuverTransition.TurnCompleted), ManeuverPhase.Holding, BoundarySec + 30, BoundarySec - 20, false
                },
                {
                    "Turning: корпус выровнен, время приказа прошло — завершение разворота и начало прожига в одну границу",
                    Maneuver(ManeuverPhase.Turning, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec - 5),
                    true, (int)(ManeuverTransition.TurnCompleted | ManeuverTransition.BurnStarted),
                    ManeuverPhase.Burning, BoundarySec, BoundarySec - 20, false
                },
                {
                    "Turning: корпус не выровнен — ничего",
                    Maneuver(ManeuverPhase.Turning, startTimeSec: BoundarySec + 14),
                    false, (int)(ManeuverTransition.None), ManeuverPhase.Turning, BoundarySec + 14, BoundarySec - 20, false
                },
                {
                    "Holding: корпус выровнен — ничего (разворот не завершается дважды)",
                    Maneuver(ManeuverPhase.Holding, orderTimeSec: BoundarySec + 1, startTimeSec: BoundarySec + 1),
                    true, (int)(ManeuverTransition.None), ManeuverPhase.Holding, BoundarySec + 1, BoundarySec - 20, false
                },
                {
                    "Holding: корпус не выровнен, время не пришло — ничего",
                    Maneuver(ManeuverPhase.Holding, orderTimeSec: BoundarySec + 1, startTimeSec: BoundarySec + 1),
                    false, (int)(ManeuverTransition.None), ManeuverPhase.Holding, BoundarySec + 1, BoundarySec - 20, false
                },
                {
                    "Holding: прожиг, время наступило — Burning",
                    Maneuver(ManeuverPhase.Holding, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec),
                    true, (int)(ManeuverTransition.BurnStarted), ManeuverPhase.Burning, BoundarySec, BoundarySec - 20, false
                },
                {
                    "Holding: прожиг, время ровно в границе плюс допуск — Burning",
                    Maneuver(ManeuverPhase.Holding, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec + TimeEpsilonSec),
                    true, (int)(ManeuverTransition.BurnStarted), ManeuverPhase.Burning, BoundarySec + TimeEpsilonSec, BoundarySec - 20, false
                },
                {
                    "Holding: прожиг, время за пределами допуска — ещё ждём",
                    Maneuver(ManeuverPhase.Holding, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec + 2 * TimeEpsilonSec),
                    true, (int)(ManeuverTransition.None), ManeuverPhase.Holding, BoundarySec + 2 * TimeEpsilonSec, BoundarySec - 20, false
                },
                {
                    "Holding: приказ доворота никогда не начинает прожиг",
                    Maneuver(ManeuverPhase.Holding, orderTimeSec: BoundarySec, startTimeSec: BoundarySec, kind: ManeuverKind.Attitude),
                    true, (int)(ManeuverTransition.None), ManeuverPhase.Holding, BoundarySec, BoundarySec - 20, false
                },
                {
                    "Turning: прожиг, время пришло, корпус не выровнен, есть срок — предупреждение, фаза сохранена",
                    Maneuver(ManeuverPhase.Turning, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec),
                    false, (int)(ManeuverTransition.LateAtBurnStart), ManeuverPhase.Turning, BoundarySec, BoundarySec - 20, true
                },
                {
                    "Holding: прожиг, время пришло, корпус не выровнен, есть срок — предупреждение, фаза сохранена",
                    Maneuver(ManeuverPhase.Holding, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec),
                    false, (int)(ManeuverTransition.LateAtBurnStart), ManeuverPhase.Holding, BoundarySec, BoundarySec - 20, true
                },
                {
                    "Turning: то же без срока — ничего",
                    Maneuver(ManeuverPhase.Turning, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec, hasDeadline: false),
                    false, (int)(ManeuverTransition.None), ManeuverPhase.Turning, BoundarySec, BoundarySec - 20, false
                },
                {
                    "Turning: то же, уже предупреждён — ничего",
                    Maneuver(ManeuverPhase.Turning, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec, warnedLate: true),
                    false, (int)(ManeuverTransition.None), ManeuverPhase.Turning, BoundarySec, BoundarySec - 20, true
                },
                {
                    "Turning: прожиг, корпус не выровнен, время не пришло — ничего",
                    Maneuver(ManeuverPhase.Turning, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec + 1),
                    false, (int)(ManeuverTransition.None), ManeuverPhase.Turning, BoundarySec + 1, BoundarySec - 20, false
                },
                {
                    "Burning: прожиг идёт — ничего не происходит, даже если корпус сбился",
                    Maneuver(ManeuverPhase.Burning, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec - 5),
                    false, (int)(ManeuverTransition.None), ManeuverPhase.Burning, BoundarySec - 5, BoundarySec - 20, false
                },
            };
        }
    }

    [Theory]
    [MemberData(nameof(AdvanceRows))]
    public void Advance_matches_recorded_transitions_and_plan_fields(
        string name,
        ShipManeuver maneuver,
        bool hullAligned,
        int expectedTransitionsValue,
        ManeuverPhase expectedPhase,
        double expectedStartSec,
        double expectedTurnStartSec,
        bool expectedWarnedLate)
    {
        var expectedTransitions = (ManeuverTransition)expectedTransitionsValue;
        var state = Korvet.State with { AngleRad = AlignedAngleRad, AngularVelocityRadPerSec = 0 };

        var result = ManeuverTransitions.Advance(
            maneuver, state, Korvet.Model, hullAligned ? Aligned : Misaligned, BoundarySec, TimeEpsilonSec);

        Assert.True(result.Transitions == expectedTransitions, $"{name}: {result.Transitions} вместо {expectedTransitions}");

        // Величины для событий журнала приезжают только со стартом разворота: оценка разворота и
        // плановое начало прожига (оно совпадает с StartTimeSec — каскад его не переписывает).
        var turnStarted = (expectedTransitions & ManeuverTransition.TurnStarted) != 0;
        Assert.Equal(turnStarted ? (hullAligned ? 0 : MisalignmentEstimateSec) : 0, result.TurnTimeSec);
        Assert.Equal(turnStarted ? expectedStartSec : 0, result.PlannedStartTimeSec);

        // Без переходов маневр возвращается тем же экземпляром; иначе меняются только поля плана.
        if (expectedTransitions == ManeuverTransition.None)
        {
            Assert.Same(maneuver, result.Maneuver);
        }
        else
        {
            AssertPlanFields(name, maneuver, result, expectedPhase, expectedStartSec, expectedTurnStartSec, expectedWarnedLate);
        }
    }

    [Fact]
    public void Advance_time_tolerance_is_a_parameter()
    {
        var state = Korvet.State with { AngleRad = AlignedAngleRad, AngularVelocityRadPerSec = 0 };
        var holding = Maneuver(ManeuverPhase.Holding, orderTimeSec: BoundarySec - 5, startTimeSec: BoundarySec + 0.3);

        var strict = ManeuverTransitions.Advance(holding, state, Korvet.Model, Aligned, BoundarySec, TimeEpsilonSec);
        var loose = ManeuverTransitions.Advance(holding, state, Korvet.Model, Aligned, BoundarySec, 0.5);

        Assert.Equal(ManeuverTransition.None, strict.Transitions);
        Assert.Equal(ManeuverTransition.BurnStarted, loose.Transitions);
    }

    [Fact]
    public void Late_threshold_is_pinned_at_one_microsecond()
    {
        // Значение порога зафиксировано тикетом 115: меняется только новым тикетом.
        Assert.Equal(LateThresholdSec, ManeuverTransitions.LateThresholdSec);
    }

    public static TheoryData<string, ShipManeuver, double> NextEventRows
    {
        get
        {
            return new()
            {
                // имя, маневр, ожидаемое время (NaN — бесконечность: события нет)
                { "Waiting: время разворота впереди", Maneuver(ManeuverPhase.Waiting, turnStartTimeSec: BoundarySec + 1), BoundarySec + 1 },
                { "Waiting: время разворота в границе плюс допуск — события нет", Maneuver(ManeuverPhase.Waiting, turnStartTimeSec: BoundarySec + TimeEpsilonSec), double.NaN },
                { "Waiting: время разворота прошло — события нет", Maneuver(ManeuverPhase.Waiting, turnStartTimeSec: BoundarySec - 1), double.NaN },
                { "Turning: прожиг, время начала впереди", Maneuver(ManeuverPhase.Turning, startTimeSec: BoundarySec + 1), BoundarySec + 1 },
                { "Turning: прожиг, время начала в границе плюс допуск — события нет", Maneuver(ManeuverPhase.Turning, startTimeSec: BoundarySec + TimeEpsilonSec), double.NaN },
                { "Turning: прожиг, время начала прошло — события нет", Maneuver(ManeuverPhase.Turning, startTimeSec: BoundarySec - 1), double.NaN },
                { "Holding: прожиг, время начала впереди", Maneuver(ManeuverPhase.Holding, startTimeSec: BoundarySec + 1), BoundarySec + 1 },
                { "Holding: прожиг, время начала в границе плюс допуск — события нет", Maneuver(ManeuverPhase.Holding, startTimeSec: BoundarySec + TimeEpsilonSec), double.NaN },
                { "Turning: приказ доворота — события нет", Maneuver(ManeuverPhase.Turning, startTimeSec: BoundarySec + 1, kind: ManeuverKind.Attitude), double.NaN },
                { "Holding: приказ доворота — события нет", Maneuver(ManeuverPhase.Holding, startTimeSec: BoundarySec + 1, kind: ManeuverKind.Attitude), double.NaN },
                { "Completed — события нет", Maneuver(ManeuverPhase.Completed, startTimeSec: BoundarySec + 1), double.NaN },
                { "Burning: отсечка по Δv", Maneuver(ManeuverPhase.Burning, startTimeSec: BoundarySec - 5), BoundarySec + TimeToDeltaVSec },
                { "Burning: топливо кончается раньше отсечки — событие по топливу", Maneuver(ManeuverPhase.Burning, startTimeSec: BoundarySec - 5, deltaVRemainingMS: 1e9), BoundarySec + TimeToFuelSec },
                { "Burning: Δv не осталось — остаётся только событие по топливу", Maneuver(ManeuverPhase.Burning, startTimeSec: BoundarySec - 5, deltaVRemainingMS: 0), BoundarySec + TimeToFuelSec },
                { "Burning: нулевой режим двигателя — события нет", Maneuver(ManeuverPhase.Burning, startTimeSec: BoundarySec - 5, throttle: 0), double.NaN },
            };
        }
    }

    [Theory]
    [MemberData(nameof(NextEventRows))]
    public void NextEventSec_matches_recorded_event_time(string name, ShipManeuver maneuver, double expectedSec)
    {
        // Строки про топливо имеют смысл, только если топлива хватает на прожиг 1000 м/с, но не на 1e9.
        Assert.True(TimeToDeltaVSec < TimeToFuelSec, "Топлива должно хватать на прожиг 1000 м/с.");

        var next = ManeuverTransitions.NextEventSec(maneuver, Korvet.State, Korvet.Model, BoundarySec, TimeEpsilonSec);

        if (double.IsNaN(expectedSec))
        {
            Assert.True(double.IsPositiveInfinity(next), $"{name}: {next:R} вместо +∞");
            return;
        }

        Assert.Equal(expectedSec, next);
    }

    [Fact]
    public void NextEventSec_time_tolerance_is_a_parameter()
    {
        var holding = Maneuver(ManeuverPhase.Holding, startTimeSec: BoundarySec + 0.3);

        var strict = ManeuverTransitions.NextEventSec(holding, Korvet.State, Korvet.Model, BoundarySec, TimeEpsilonSec);
        var loose = ManeuverTransitions.NextEventSec(holding, Korvet.State, Korvet.Model, BoundarySec, 0.5);

        Assert.Equal(BoundarySec + 0.3, strict);
        Assert.True(double.IsPositiveInfinity(loose));
    }
}
