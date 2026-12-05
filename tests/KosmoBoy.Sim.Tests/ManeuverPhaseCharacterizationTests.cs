using System.Globalization;
using System.Text.RegularExpressions;
using KosmoBoy.Sim;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Характеризационные тесты машины фаз маневра (тикеты 114–116): поведение мира и планового прогноза
/// на общем решателе <c>ManeuverTransitions</c>. Для одного набора манёвров фиксируются: последовательность
/// фаз в мире с моментами переходов (первая граница, на которой фаза изменилась), <c>StartTimeSec</c> и
/// <c>TurnStartTimeSec</c> после каждого перехода, моменты событий журнала, остаток Δv при завершении;
/// те же переходы, прочитанные из узлов планового прогноза (<c>ShipPredictionNode.State.Maneuver</c>);
/// границы шагов мира и прогноза возле событий манёвра. С тикета 116 прогноз ведёт переходы тем же
/// решателем, что и мир: моменты переходов прогноза равны мировым, пересчёт плана в начале разворота — общий.
/// </summary>
public sealed class ManeuverPhaseCharacterizationTests
{
    /// <summary>Допуск времени обеих копий: <c>Simulation.TimeEpsilonValue</c>, общий с решателем переходов.</summary>
    private const double TimeEpsilon = Simulation.TimeEpsilonValue;

    /// <summary>
    /// Квант автопилота (<c>SimulationConfig.AttitudeQuantumSec</c> по умолчанию): пока корпус доворачивается,
    /// шаг мира и прогноза не длиннее.
    /// </summary>
    private const double AttitudeQuantumSec = 0.1;

    /// <summary>Нижняя граница шага (<c>SimulationConfig.MinimumStepSec</c> по умолчанию): отсечка Δv квантуется ею.</summary>
    private const double MinimumStepSec = 1e-3;

    /// <summary>
    /// Прибавка обхода мира к цели «событие маневра»: событие плюс половина кванта автопилота. Естественный шаг
    /// и квант в неё не влезают, поэтому граница, вставшая ровно на событие, доказывает, что шаг дробит сам мир
    /// (<c>NextInternalEventTime</c>), а не цель обхода.
    /// </summary>
    private const double SplitProbeSec = 0.05;

    /// <summary>
    /// Мёртвая зона автопилота (<c>ShipDynamics.AttitudeDeadZoneRad</c>): внутри неё корпус считается довёрнутым.
    /// </summary>
    private const double AttitudeDeadZoneRad = ShipDynamics.AttitudeDeadZoneRad;

    /// <summary>Допуск сравнения квантовых шагов: накопленная погрешность double на сотнях сложений.</summary>
    private const double StepToleranceSec = 1e-7;

    /// <summary>Δv прожига общих сценариев, м/с.</summary>
    private const double BurnDeltaVMS = 1_000;

    /// <summary>Дедлайн отложенного прожига общих сценариев, с.</summary>
    private const double BurnDeadlineSec = 600;

    /// <summary>Горизонт прогноза из состояния после отсечки (пункт 6), с.</summary>
    private const double AfterCompletionHorizonSec = 600;

    /// <summary>
    /// Зажигание немедленного приказа prograde 1000 м/с (RCS выключен): доворот по оценке 14.584 с кончается
    /// на 133-м кванте автопилота — первая граница сетки, где корпус выровнен.
    /// </summary>
    private const double ImmediateIgnitionSec = 13.299999999999969;

    /// <summary>Плановое начало прожига немедленного приказа prograde 1000 м/с: оценка разворота по приказу.</summary>
    private const double ImmediatePlanStartSec = 14.583896835236558;

    /// <summary>Плановое начало разворота приказа prograde 1000 м/с на 600 с (RCS выключен): оценка разворота 17.47 с.</summary>
    private const double PlanTurnStartSec = 582.4948099391057;

    /// <summary>Плановое начало разворота того же приказа в ironman: оценка разворота 178.24 с.</summary>
    private const double IronmanTurnStartSec = 421.75941880278174;

    /// <summary>Первый естественный шаг после зажигания немедленного приказа, с.</summary>
    private const double FirstNaturalStepSec = 17.28715011552151;

    /// <summary>Имя отсутствующей фазы (маневр снят) в сообщениях утверждения о последовательности фаз.</summary>
    private const string NoManeuverPhaseName = "маневра нет";

    private static readonly Regex TurnEstimateRegex = new("разворот на ([0-9]+(?:\\.[0-9]+)?) с", RegexOptions.Compiled);

    private static readonly Regex DeliveredRegex = new("получено ([0-9]+(?:\\.[0-9]+)?) м/с", RegexOptions.Compiled);

    private static readonly Regex MinimumImpulseRegex = new("минимального импульса шага ([0-9]+(?:\\.[0-9]+)?) м/с", RegexOptions.Compiled);

    private static readonly Regex RcsPropellantRegex = new("осталось RCS-топлива ([0-9]+(?:\\.[0-9]+)?) кг", RegexOptions.Compiled);

    private static WorldDefinition KorvetWorld => SandboxScenario.Load("ship-korvet");

    /// <summary>
    /// Смена фазы (или маневра) на границе: момент, маневр после перехода и момент, когда новая фаза впервые показана узлом.
    /// </summary>
    private readonly record struct Edge(double TimeSec, ShipManeuver? Maneuver, double FirstNodeSec)
    {
        public Edge(double timeSec, ShipManeuver? maneuver)
            : this(timeSec, maneuver, timeSec)
        {
        }

        public ManeuverPhase? Phase => Maneuver?.Phase;

        public double? StartTimeSec => Maneuver?.StartTimeSec;

        public double? TurnStartTimeSec => Maneuver?.TurnStartTimeSec;

        public double? DeltaVRemainingMS => Maneuver?.DeltaVRemainingMS;

        public bool? WarnedLate => Maneuver?.WarnedLate;

        /// <summary>Запаздывание первого носителя новой фазы: в прогнозе — шаг до первого узла с новой фазой, в мире — ноль.</summary>
        public double LagSec => FirstNodeSec - TimeSec;

        public string PhaseName => Phase?.ToString() ?? NoManeuverPhaseName;
    }

    private sealed record WorldTrace(
        IReadOnlyList<Edge> Edges,
        IReadOnlyList<double> Boundaries,
        IReadOnlyList<int> CommitCounts,
        IReadOnlyList<double> ProbedEvents,
        IReadOnlyList<SimEvent> Events,
        IReadOnlyList<double> HullAngleErrorsRad);

    /// <summary>
    /// Сценарий одного манёвра: конфигурация (null — по умолчанию), приказы, поданные в момент 0; <paramref name="AnchorSec"/> —
    /// граница, от которой читаются мир и прогноз; <paramref name="UntilSec"/> — горизонт обхода мира; <paramref name="CancelSec"/> —
    /// время приказа об отмене, если он есть (паритет копий проверяется до него: прогноз обрывается на отмене);
    /// <paramref name="ForecastHidesBurningPhase"/> — отсечка приходит в тот же шаг, что и зажигание, и ни один узел
    /// прогноза не несёт фазу Burning (мир показывает её на границе зажигания) — особенность чтения фаз между узлами, сценарий
    /// выведен из проверки паритета последовательностей фаз.
    /// </summary>
    private sealed record Scenario(
        string Name,
        SimulationConfig? Config,
        Action<Simulation> Setup,
        double AnchorSec,
        double UntilSec,
        double? CancelSec = null,
        bool ForecastHidesBurningPhase = false);

    private sealed record Run(
        Scenario Scenario,
        Simulation Simulation,
        WorldTrace World,
        ShipPrediction Forecast,
        Edge[] ForecastTransitions,
        IReadOnlyList<SimEvent> OrderEvents);

    // Сценарии пунктов 1–2: немедленный прожиг; отложенный прожиг; пресеты prograde, retrograde, fixed;
    // ironman; RCS включён; дедлайн короче разворота; Δv меньше минимального импульса шага; отмена в каждой
    // фазе; ручное возмущение во время прожига; изменённая до разворота масса.
    private static readonly Scenario[] Scenarios =
    {
        new(
            "immediate-prograde",
            Config: null,
            Setup: s => s.Submit(ShipOrders.Burn(BurnDeltaVMS)),
            AnchorSec: 0,
            UntilSec: 1_500),
        new(
            "delayed-prograde",
            Config: null,
            Setup: s => s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: BurnDeadlineSec)),
            AnchorSec: 0,
            UntilSec: 1_500),
        new(
            "delayed-retrograde",
            Config: null,
            Setup: s => s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: BurnDeadlineSec, preset: "retrograde")),
            AnchorSec: 0,
            UntilSec: 1_400),
        new(
            "delayed-fixed",
            Config: null,
            Setup: s => s.Submit(ShipOrders.BurnToDirection(BurnDeltaVMS, 1.0, atGameTimeSec: BurnDeadlineSec)),
            AnchorSec: 0,
            UntilSec: 1_500),
        new(
            "ironman-retrograde",
            Config: new SimulationConfig { AttitudeInertiaDivisor = 1 },
            Setup: s => s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: BurnDeadlineSec, preset: "retrograde")),
            AnchorSec: 0,
            UntilSec: 1_400),
        new(
            "rcs-on-prograde",
            Config: null,
            Setup: s =>
            {
                s.Submit(ShipOrders.RcsToggle());
                s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: BurnDeadlineSec));
            },
            AnchorSec: 0,
            UntilSec: 1_500),
        new(
            "late-deadline",
            Config: null,
            Setup: s => s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: 10)),
            AnchorSec: 0,
            UntilSec: 1_500),
        new(
            "tiny-burn",
            Config: null,
            Setup: s => s.Submit(ShipOrders.Burn(0.001)),
            AnchorSec: 0,
            UntilSec: 100,
            ForecastHidesBurningPhase: true),
        Cancelled("cancel-waiting", cancelSec: 300),
        Cancelled("cancel-turning", cancelSec: 590),
        Cancelled("cancel-burning", cancelSec: 650),
        new(
            "manual-disturbance",
            Config: null,
            Setup: s =>
            {
                s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: BurnDeadlineSec));
                s.Submit(ShipOrders.Rotate(1, atGameTimeSec: 620));
                s.Submit(ShipOrders.Rotate(0, atGameTimeSec: 625));
            },
            AnchorSec: 0,
            UntilSec: 1_500),
        new(
            "jettison",
            Config: null,
            Setup: s =>
            {
                s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: BurnDeadlineSec));
                s.Submit(ShipOrders.Jettison(0, atGameTimeSec: 300));
            },
            AnchorSec: 300,
            UntilSec: 1_500),
    };

    // Прожиг с временем до отсечки меньше TimeEpsilon: события отсечки нет ни в одной копии, из проверок дробления
    // шага и паритета выведен — см. Cutoff_sub_epsilon_time_to_target_is_not_an_event_in_either_copy.
    private static readonly Scenario SubEpsilonCutoff = new(
        "sub-epsilon-cutoff",
        Config: null,
        Setup: s => s.Submit(ShipOrders.Burn(1e-12)),
        AnchorSec: 0,
        UntilSec: 100,
        ForecastHidesBurningPhase: true);

    // Сценарии пересчёта плана в Waiting → Turning (пункт 3, тикет 116: пересчёт общий с миром).
    private static readonly Scenario[] KnownScenarios =
    {
        new(
            "known-direction-rotated",
            Config: new SimulationConfig { AttitudeInertiaDivisor = 1 },
            Setup: s => s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: BurnDeadlineSec)),
            AnchorSec: 0,
            UntilSec: 1_500),
        new(
            "known-mass-increased",
            Config: null,
            Setup: s =>
            {
                s.Submit(ShipOrders.Burn(400));
                SandboxScenario.AdvanceThrough(s, 250);
                s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: 900));
                s.Submit(ShipOrders.Refuel(atGameTimeSec: 300));
            },
            AnchorSec: 300,
            UntilSec: 1_800),
    };

    private static readonly Scenario[] AllScenarios = [.. Scenarios, SubEpsilonCutoff, .. KnownScenarios];

    /// <summary>Отложенный прожиг prograde 1000 м/с на 600 с, отменяемый в заданное время: сценарий отмена в одной из фаз.</summary>
    private static Scenario Cancelled(string name, double cancelSec) => new(
        name,
        Config: null,
        Setup: s =>
        {
            s.Submit(ShipOrders.Burn(BurnDeltaVMS, atGameTimeSec: BurnDeadlineSec));
            s.Submit(ShipOrders.CancelManeuver(atGameTimeSec: cancelSec));
        },
        AnchorSec: 0,
        UntilSec: 1_000,
        CancelSec: cancelSec);

    public static IEnumerable<object[]> AllScenarioNames() => AllScenarios.Select(scenario => new object[] { scenario.Name });

    /// <summary>Общие сценарии пунктов 1–2 и 5 (без прожига с временем до отсечки меньше TimeEpsilon).</summary>
    public static IEnumerable<object[]> ScenarioNames() => Scenarios.Select(scenario => new object[] { scenario.Name });

    /// <summary>Сценарии с читаемой в узлах прогноза последовательностью фаз (пункт 2).</summary>
    public static IEnumerable<object[]> ParityScenarioNames() =>
        Scenarios.Where(scenario => !scenario.ForecastHidesBurningPhase).Select(scenario => new object[] { scenario.Name });

    /// <summary>
    /// Сценарии с читаемой в узлах прогноза последовательностью фаз, включая пересчёт плана (тикет 116):
    /// моменты переходов прогноза сравниваются с мировыми в пределах одного шага прогноза.
    /// </summary>
    public static IEnumerable<object[]> ForecastStepScenarioNames() =>
        AllScenarios.Where(scenario => !scenario.ForecastHidesBurningPhase).Select(scenario => new object[] { scenario.Name });

    private static Scenario ScenarioOf(string name) => AllScenarios.Single(scenario => scenario.Name == name);

    // Пункт 1. Эталон переходов мира.
    /// <summary>
    /// Эталон перехода мира: момент, фаза после перехода (null — маневр снят), <c>StartTimeSec</c>, <c>TurnStartTimeSec</c>,
    /// <c>WarnedLate</c> и остаток Δv (м/с) на первой границе с новой фазой.
    /// </summary>
    private readonly record struct ReferenceEdge(
        double TimeSec,
        ManeuverPhase? Phase,
        double StartTimeSec,
        double TurnStartTimeSec,
        bool WarnedLate,
        double DeltaVRemainingMS)
    {
        public string PhaseName => Phase?.ToString() ?? NoManeuverPhaseName;
    }

    /// <summary>Эталон события машины фаз: вид и момент.</summary>
    private readonly record struct ReferenceEvent(SimEventKind Kind, double GameTimeSec);

    // Записанные переходы мира для каждого сценария (значения — с нетронутого src/, формат round-trip).
    private static readonly Dictionary<string, ReferenceEdge[]> ReferenceEdges = new()
    {
        ["immediate-prograde"] =
        [
            new(0, ManeuverPhase.Turning, 14.583896835236558, 0, false, 1000),
            new(13.299999999999969, ManeuverPhase.Burning, 13.299999999999969, 0, false, 1000),
            new(408.11131453961264, ManeuverPhase.Completed, 13.299999999999969, 0, false, 0.0007073866092568437),
        ],
        ["delayed-prograde"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 582.4948099391057, false, 1000),
            new(582.4948099391057, ManeuverPhase.Turning, 600, 582.4948099391057, false, 1000),
            new(598.3948099391093, ManeuverPhase.Holding, 600, 582.4948099391057, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 582.4948099391057, false, 1000),
            new(994.8113145396135, ManeuverPhase.Completed, 600, 582.4948099391057, false, 0),
        ],
        ["delayed-retrograde"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 589.0961175685804, false, 1000),
            new(589.0961175685804, ManeuverPhase.Turning, 600, 589.0961175685804, false, 1000),
            new(599.0961175685827, ManeuverPhase.Holding, 600, 589.0961175685804, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 589.0961175685804, false, 1000),
            new(994.8113145396129, ManeuverPhase.Completed, 600, 589.0961175685804, false, 0.0024818494271485747),
            new(1327.1113237170916, null, 0, 0, false, 0),
        ],
        ["delayed-fixed"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 588.3920027567199, false, 1000),
            new(588.3920027567199, ManeuverPhase.Turning, 600, 588.3920027567199, false, 1000),
            new(598.9920027567223, ManeuverPhase.Holding, 600, 588.3920027567199, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 588.3920027567199, false, 1000),
            new(994.8113145396139, ManeuverPhase.Completed, 600, 588.3920027567199, false, 3.979039320256561E-13),
        ],
        ["ironman-retrograde"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 487.7724950975297, false, 1000),
            new(487.7724950975297, ManeuverPhase.Turning, 600, 487.7724950975297, false, 1000),
            new(590.272495097553, ManeuverPhase.Holding, 600, 487.7724950975297, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 487.7724950975297, false, 1000),
            new(994.8113145396107, ManeuverPhase.Completed, 600, 487.7724950975297, false, 0.0014778259991601317),
            new(1327.1107210663295, null, 0, 0, false, 0),
        ],
        ["rcs-on-prograde"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 594.729448200074, false, 1000),
            new(594.729448200074, ManeuverPhase.Turning, 600, 594.729448200074, false, 1000),
            new(599.5294482000751, ManeuverPhase.Holding, 600, 594.729448200074, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 594.729448200074, false, 1000),
            new(994.7652573469188, ManeuverPhase.Completed, 600, 594.729448200074, false, 0.0011606220573838755),
        ],
        ["late-deadline"] =
        [
            new(0, ManeuverPhase.Turning, 14.583896835236558, 0, true, 1000),
            new(13.299999999999969, ManeuverPhase.Burning, 13.299999999999969, 0, true, 1000),
            new(408.11131453961264, ManeuverPhase.Completed, 13.299999999999969, 0, true, 0.0007073866092568437),
        ],
        ["tiny-burn"] =
        [
            new(0, ManeuverPhase.Turning, 14.583896835236558, 0, false, 0.001),
            new(13.299999999999969, ManeuverPhase.Burning, 13.299999999999969, 0, false, 0.001),
            new(13.300417599976814, ManeuverPhase.Completed, 13.299999999999969, 0, false, 0.001),
        ],
        ["cancel-waiting"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 582.4948099391057, false, 1000),
            new(300, null, 0, 0, false, 0),
        ],
        ["cancel-turning"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 582.4948099391057, false, 1000),
            new(582.4948099391057, ManeuverPhase.Turning, 600, 582.4948099391057, false, 1000),
            new(590, null, 0, 0, false, 0),
        ],
        ["cancel-burning"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 582.4948099391057, false, 1000),
            new(582.4948099391057, ManeuverPhase.Turning, 600, 582.4948099391057, false, 1000),
            new(598.3948099391093, ManeuverPhase.Holding, 600, 582.4948099391057, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 582.4948099391057, false, 1000),
            new(650, null, 0, 0, false, 0),
        ],
        ["manual-disturbance"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 582.4948099391057, false, 1000),
            new(582.4948099391057, ManeuverPhase.Turning, 600, 582.4948099391057, false, 1000),
            new(598.3948099391093, ManeuverPhase.Holding, 600, 582.4948099391057, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 582.4948099391057, false, 1000),
            new(994.8113145396129, ManeuverPhase.Completed, 600, 582.4948099391057, false, 0.0008154664290334068),
        ],
        ["jettison"] =
        [
            new(300, ManeuverPhase.Waiting, 600, 582.4948099391057, false, 1000),
            new(582.4948099391057, ManeuverPhase.Turning, 600, 582.4948099391057, false, 1000),
            new(594.7948099391085, ManeuverPhase.Holding, 600, 582.4948099391057, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 582.4948099391057, false, 1000),
            new(837.8700352925448, ManeuverPhase.Completed, 600, 582.4948099391057, false, 2.0605739337042905E-13),
        ],
        ["sub-epsilon-cutoff"] =
        [
            new(0, ManeuverPhase.Turning, 14.583896835236558, 0, false, 1E-12),
            new(13.299999999999969, ManeuverPhase.Burning, 13.299999999999969, 0, false, 1E-12),
            new(30.58715011552151, ManeuverPhase.Completed, 13.299999999999969, 0, false, 1E-12),
        ],
        ["known-direction-rotated"] =
        [
            new(0, ManeuverPhase.Waiting, 600, 421.75941880278174, false, 1000),
            new(421.75941880278174, ManeuverPhase.Turning, 600, 421.75941880278174, false, 1000),
            new(576.2594188028169, ManeuverPhase.Holding, 600, 421.75941880278174, false, 1000),
            new(600, ManeuverPhase.Burning, 600, 421.75941880278174, false, 1000),
            new(994.811314539614, ManeuverPhase.Completed, 600, 421.75941880278174, false, 0.00031217011578377196),
        ],
        ["known-mass-increased"] =
        [
            new(300, ManeuverPhase.Waiting, 900, 889.4292524082728, false, 1000),
            new(889.4292524082728, ManeuverPhase.Turning, 900.2793985396945, 889.4292524082728, true, 1000),
            new(898.7292524082749, ManeuverPhase.Holding, 900, 889.4292524082728, true, 1000),
            new(900, ManeuverPhase.Burning, 900, 889.4292524082728, true, 1000),
            new(1294.8113145396144, ManeuverPhase.Completed, 900, 889.4292524082728, true, 0.0017582934892246271),
        ],
    };

    // Записанные события машины фаз от якоря сценария (остальные виды событий журнала в эталон не входят).
    private static readonly Dictionary<string, ReferenceEvent[]> ReferenceEvents = new()
    {
        ["immediate-prograde"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 0),
            new(SimEventKind.AttitudeTurnCompleted, 13.299999999999969),
            new(SimEventKind.BurnStarted, 13.299999999999969),
            new(SimEventKind.BurnCompleted, 408.111050778361),
            new(SimEventKind.BurnCutoffError, 408.111050778361),
        ],
        ["delayed-prograde"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 582.4948099391057),
            new(SimEventKind.AttitudeTurnCompleted, 598.3948099391093),
            new(SimEventKind.BurnStarted, 600),
            new(SimEventKind.BurnCompleted, 994.8113145396135),
        ],
        ["delayed-retrograde"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 589.0961175685804),
            new(SimEventKind.AttitudeTurnCompleted, 599.0961175685827),
            new(SimEventKind.BurnStarted, 600),
            new(SimEventKind.BurnCompleted, 994.8103891393188),
            new(SimEventKind.BurnCutoffError, 994.8103891393188),
        ],
        ["delayed-fixed"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 588.3920027567199),
            new(SimEventKind.AttitudeTurnCompleted, 598.9920027567223),
            new(SimEventKind.BurnStarted, 600),
            new(SimEventKind.BurnCompleted, 994.8113145396139),
            new(SimEventKind.BurnCutoffError, 994.8113145396139),
        ],
        ["ironman-retrograde"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 487.7724950975297),
            new(SimEventKind.AttitudeTurnCompleted, 590.272495097553),
            new(SimEventKind.BurnStarted, 600),
            new(SimEventKind.BurnCompleted, 994.8107635067714),
            new(SimEventKind.BurnCutoffError, 994.8107635067714),
        ],
        ["rcs-on-prograde"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 594.729448200074),
            new(SimEventKind.AttitudeTurnCompleted, 599.5294482000751),
            new(SimEventKind.BurnStarted, 600),
            new(SimEventKind.BurnCompleted, 994.7647649993861),
            new(SimEventKind.BurnCutoffError, 994.7647649993861),
        ],
        ["late-deadline"] =
        [
            new(SimEventKind.AutopilotLate, 0),
            new(SimEventKind.AttitudeTurnStarted, 0),
            new(SimEventKind.AttitudeTurnCompleted, 13.299999999999969),
            new(SimEventKind.BurnStarted, 13.299999999999969),
            new(SimEventKind.BurnCompleted, 408.111050778361),
            new(SimEventKind.BurnCutoffError, 408.111050778361),
        ],
        ["tiny-burn"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 0),
            new(SimEventKind.AttitudeTurnCompleted, 13.299999999999969),
            new(SimEventKind.BurnStarted, 13.299999999999969),
            new(SimEventKind.BurnCompleted, 13.299999999999969),
            new(SimEventKind.BurnCutoffError, 13.299999999999969),
        ],
        ["cancel-waiting"] = [],
        ["cancel-turning"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 582.4948099391057),
        ],
        ["cancel-burning"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 582.4948099391057),
            new(SimEventKind.AttitudeTurnCompleted, 598.3948099391093),
            new(SimEventKind.BurnStarted, 600),
        ],
        ["manual-disturbance"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 582.4948099391057),
            new(SimEventKind.AttitudeTurnCompleted, 598.3948099391093),
            new(SimEventKind.BurnStarted, 600),
            new(SimEventKind.BurnCompleted, 994.8110104789416),
            new(SimEventKind.BurnCutoffError, 994.8110104789416),
        ],
        ["jettison"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 582.4948099391057),
            new(SimEventKind.AttitudeTurnCompleted, 594.7948099391085),
            new(SimEventKind.BurnStarted, 600),
            new(SimEventKind.BurnCompleted, 837.8700352925448),
            new(SimEventKind.BurnCutoffError, 837.8700352925448),
        ],
        ["sub-epsilon-cutoff"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 0),
            new(SimEventKind.AttitudeTurnCompleted, 13.299999999999969),
            new(SimEventKind.BurnStarted, 13.299999999999969),
            new(SimEventKind.BurnCompleted, 13.299999999999969),
            new(SimEventKind.BurnCutoffError, 13.299999999999969),
        ],
        ["known-direction-rotated"] =
        [
            new(SimEventKind.AttitudeTurnStarted, 421.75941880278174),
            new(SimEventKind.AttitudeTurnCompleted, 576.2594188028169),
            new(SimEventKind.BurnStarted, 600),
            new(SimEventKind.BurnCompleted, 994.8111981416251),
            new(SimEventKind.BurnCutoffError, 994.8111981416251),
        ],
        ["known-mass-increased"] =
        [
            new(SimEventKind.AutopilotLate, 889.4292524082728),
            new(SimEventKind.AttitudeTurnStarted, 889.4292524082728),
            new(SimEventKind.AttitudeTurnCompleted, 898.7292524082749),
            new(SimEventKind.BurnStarted, 900),
            new(SimEventKind.BurnCompleted, 1294.8106589296374),
            new(SimEventKind.BurnCutoffError, 1294.8106589296374),
        ],
    };

    /// <summary>События, которые выпускает машина фаз маневра (остальные виды журнала к ней не относятся).</summary>
    private static bool IsPhaseMachineEvent(SimEventKind kind) =>
        kind is SimEventKind.AttitudeTurnStarted or SimEventKind.AttitudeTurnCompleted or SimEventKind.BurnStarted
            or SimEventKind.BurnCompleted or SimEventKind.BurnCutoffError or SimEventKind.AutopilotLate;

    /// <summary>События, которыми журнал признаёт (или отклоняет) приказ игрока.</summary>
    private static bool IsOrderAcknowledgement(SimEvent e) =>
        e.Kind is SimEventKind.OrderApplied or SimEventKind.OrderReplaced or SimEventKind.OrderRejected;

    [Theory]
    [MemberData(nameof(AllScenarioNames))]
    public void World_reference_tables_match_recorded_transitions_and_events(string scenarioName)
    {
        var run = Execute(ScenarioOf(scenarioName));

        // Каждый переход мира — с записанными моментом, фазой, StartTimeSec, TurnStartTimeSec, WarnedLate и остатком Δv.
        var actualEdges = run.World.Edges
            .Select(e => e.Maneuver is { } m
                ? new ReferenceEdge(e.TimeSec, m.Phase, m.StartTimeSec, m.TurnStartTimeSec, m.WarnedLate, m.DeltaVRemainingMS)
                : new ReferenceEdge(e.TimeSec, null, 0, 0, false, 0))
            .ToArray();
        var expectedEdges = ReferenceEdges[scenarioName];
        Assert.True(
            expectedEdges.Length == actualEdges.Length,
            $"Переходов {actualEdges.Length} вместо {expectedEdges.Length}: [{string.Join("; ", actualEdges.Select(Describe))}].");
        for (var i = 0; i < expectedEdges.Length; i++)
        {
            var expected = expectedEdges[i];
            var actual = actualEdges[i];
            Assert.True(
                expected.Phase == actual.Phase,
                $"Переход №{i}: фаза {actual.PhaseName} вместо {expected.PhaseName} ({Describe(actual)}).");
            AssertClose(expected.TimeSec, actual.TimeSec, $"Переход №{i} ({actual.PhaseName}): момент");
            AssertClose(expected.StartTimeSec, actual.StartTimeSec, $"Переход №{i} ({actual.PhaseName}): StartTimeSec");
            AssertClose(expected.TurnStartTimeSec, actual.TurnStartTimeSec, $"Переход №{i} ({actual.PhaseName}): TurnStartTimeSec");
            Assert.True(
                expected.WarnedLate == actual.WarnedLate,
                $"Переход №{i} ({actual.PhaseName}): WarnedLate {actual.WarnedLate} вместо {expected.WarnedLate}.");
            AssertClose(expected.DeltaVRemainingMS, actual.DeltaVRemainingMS, $"Переход №{i} ({actual.PhaseName}): остаток Δv");
        }

        // События машины фаз от якоря — с записанными моментами, в журнальном порядке.
        var actualEvents = EventsFromAnchor(run)
            .Where(e => IsPhaseMachineEvent(e.Kind))
            .Select(e => new ReferenceEvent(e.Kind, e.GameTimeSec))
            .ToArray();
        var expectedEvents = ReferenceEvents[scenarioName];
        Assert.True(
            expectedEvents.Length == actualEvents.Length,
            $"Событий машины фаз {actualEvents.Length} вместо {expectedEvents.Length}: "
            + $"[{string.Join("; ", actualEvents.Select(Describe))}].");
        for (var i = 0; i < expectedEvents.Length; i++)
        {
            Assert.True(
                expectedEvents[i].Kind == actualEvents[i].Kind,
                $"Событие №{i}: {actualEvents[i].Kind} вместо {expectedEvents[i].Kind}.");
            AssertClose(expectedEvents[i].GameTimeSec, actualEvents[i].GameTimeSec, $"Событие №{i} ({actualEvents[i].Kind}): момент");
        }
    }

    private static string Describe(ReferenceEdge edge) =>
        $"{edge.TimeSec:R} {edge.PhaseName} start {edge.StartTimeSec:R} turn {edge.TurnStartTimeSec:R} late {edge.WarnedLate} "
        + $"rest {edge.DeltaVRemainingMS:R}";

    private static string Describe(ReferenceEvent e) => $"{e.Kind} на {e.GameTimeSec:R}";

    [Theory]
    [MemberData(nameof(AllScenarioNames))]
    public void World_transition_reference_invariants(string scenarioName)
    {
        var run = Execute(ScenarioOf(scenarioName));
        var edges = run.World.Edges;
        Assert.NotEmpty(edges);

        // Фазы идут вперёд по порядку машины; назад хода нет; повтор фазы — только смена предупреждения о позднем прожиге.
        for (var i = 0; i < edges.Count; i++)
        {
            var edge = edges[i];
            Assert.True(
                edge.TimeSec >= run.Scenario.AnchorSec - TimeEpsilon,
                $"Переход {edge.PhaseName} на {edge.TimeSec:R} раньше якоря обхода.");
            if (i == 0)
            {
                continue;
            }

            var previous = edges[i - 1];
            var forward = PhaseRank(edge.Phase) > PhaseRank(previous.Phase);
            var warningOnly = edge.Phase == previous.Phase && previous.WarnedLate == false && edge.WarnedLate == true;
            Assert.True(
                forward || warningOnly,
                $"Фаза {previous.PhaseName} → {edge.PhaseName} на {edge.TimeSec:R}: назад или повтор без смены предупреждения.");
            Assert.True(edge.TimeSec > previous.TimeSec, $"Переходы {previous.PhaseName} и {edge.PhaseName} совпали на {edge.TimeSec:R}.");
        }

        // Поля маневра на границе перехода согласованы с моментом перехода и временем приказа.
        foreach (var edge in edges)
        {
            if (edge.Maneuver is not { } maneuver)
            {
                continue;
            }

            switch (maneuver.Phase)
            {
                case ManeuverPhase.Waiting:
                    Assert.True(
                        maneuver.StartTimeSec >= maneuver.OrderTimeSec - TimeEpsilon,
                        "Прожиг запланирован раньше времени приказа.");
                    Assert.True(
                        maneuver.TurnStartTimeSec <= maneuver.StartTimeSec + TimeEpsilon,
                        "Разворот запланирован после начала прожига.");
                    break;
                case ManeuverPhase.Turning:
                    AssertClose(edge.TimeSec, maneuver.TurnStartTimeSec, "Разворот начался не на границе TurnStartTimeSec");
                    Assert.True(maneuver.StartTimeSec >= maneuver.OrderTimeSec - TimeEpsilon, "Прожиг начался раньше времени приказа.");
                    break;
                case ManeuverPhase.Holding:
                    AssertClose(
                        Math.Max(maneuver.OrderTimeSec, edge.TimeSec),
                        maneuver.StartTimeSec,
                        "Начало прожига в Holding не переустановлено");
                    break;
                case ManeuverPhase.Burning:
                    Assert.True(maneuver.StartTimeSec <= edge.TimeSec + TimeEpsilon, "Прожиг начался раньше StartTimeSec.");
                    break;
                case ManeuverPhase.Completed:
                    Assert.True(
                        maneuver.DeltaVRemainingMS >= 0 && maneuver.DeltaVRemainingMS < 3 * MinimumStepSec,
                        $"Остаток {maneuver.DeltaVRemainingMS:R} м/с не похож на ошибку отсечки.");
                    break;
            }
        }

        // События журнала лежат ровно на границах переходов; каждое случается не более одного раза.
        var events = EventsFromAnchor(run);
        var turning = edges.FirstOrDefault(e => e.Phase == ManeuverPhase.Turning);
        var holding = edges.FirstOrDefault(e => e.Phase == ManeuverPhase.Holding);
        var burning = edges.FirstOrDefault(e => e.Phase == ManeuverPhase.Burning);
        var completed = edges.FirstOrDefault(e => e.Phase == ManeuverPhase.Completed);

        AssertEventOnEdge(events, SimEventKind.AttitudeTurnStarted, turning);
        AssertEventOnEdge(events, SimEventKind.AttitudeTurnCompleted, holding.Maneuver is null ? burning : holding);
        AssertEventOnEdge(events, SimEventKind.BurnStarted, burning);
        if (turning.Maneuver is not null)
        {
            Assert.Equal(1, events.Count(e => e.Kind == SimEventKind.AttitudeTurnStarted));
        }

        if (burning.Maneuver is not null)
        {
            Assert.Equal(1, events.Count(e => e.Kind == SimEventKind.BurnStarted));
            Assert.Equal(1, events.Count(e => e.Kind == SimEventKind.AttitudeTurnCompleted));
        }

        if (completed.Maneuver is { } done)
        {
            var cutoff = Assert.Single(events, e => e.Kind == SimEventKind.BurnCompleted);
            Assert.True(
                cutoff.GameTimeSec <= completed.TimeSec + TimeEpsilon,
                $"Событие отсечки ({cutoff.GameTimeSec:R}) позже границы Completed ({completed.TimeSec:R}).");
            Assert.Equal(done.DeltaVRemainingMS > 0, events.Any(e => e.Kind == SimEventKind.BurnCutoffError));
        }

        // Поздний прожиг предупреждён не более одного раза — в момент начала разворота, с тем же флагом в маневре.
        var lateEvents = events.Where(e => e.Kind == SimEventKind.AutopilotLate).ToList();
        Assert.True(lateEvents.Count <= 1, "AutopilotLate случился больше одного раза.");
        Assert.Equal(lateEvents.Count == 1, turning.WarnedLate == true);
        foreach (var late in lateEvents)
        {
            AssertClose(turning.TimeSec, late.GameTimeSec, "AutopilotLate не на границе начала разворота");
        }
    }

    [Fact]
    public void World_reference_immediate_prograde_burn_sequence()
    {
        var run = Execute(ScenarioOf("immediate-prograde"));
        var edges = run.World.Edges;

        // Немедленный приказ не проходит Waiting: разворот стартует на границе приказа, прожиг — сразу после доворота.
        AssertPhases(edges, ManeuverPhase.Turning, ManeuverPhase.Burning, ManeuverPhase.Completed);
        AssertClose(0, edges[0].TimeSec, "момент начала разворота");
        AssertClose(0, edges[0].TurnStartTimeSec!.Value, "TurnStartTimeSec");
        AssertClose(ImmediatePlanStartSec, edges[0].StartTimeSec!.Value, "плановое начало прожига = оценка разворота 14.584 с");
        AssertClose(ImmediateIgnitionSec, edges[1].TimeSec, "момент зажигания");
        AssertClose(ImmediateIgnitionSec, edges[1].StartTimeSec!.Value, "StartTimeSec после доворота");
        AssertClose(408.11131453961264, edges[2].TimeSec, "момент отсечки");
        Assert.Equal(0.0007073866092568437, edges[2].DeltaVRemainingMS!.Value, 12);
        Assert.All(edges, e => Assert.False(e.WarnedLate));

        // Доворот и зажигание легли на одну границу: отдельной фазы Holding мир не показал.
        Assert.DoesNotContain(edges, e => e.Phase == ManeuverPhase.Holding);

        var events = EventsFromAnchor(run);
        var turnStarted = SingleEvent(events, SimEventKind.AttitudeTurnStarted);
        AssertClose(0, turnStarted.GameTimeSec, "AttitudeTurnStarted");
        Assert.Equal(14.584, ParseDouble(TurnEstimateRegex, turnStarted.Message), 3);
        AssertClose(ImmediateIgnitionSec, SingleEvent(events, SimEventKind.AttitudeTurnCompleted).GameTimeSec, "AttitudeTurnCompleted");
        var burnStarted = SingleEvent(events, SimEventKind.BurnStarted);
        AssertClose(ImmediateIgnitionSec, burnStarted.GameTimeSec, "BurnStarted");
        Assert.Contains("сопровождение направления", burnStarted.Message);
        var cutoff = SingleEvent(events, SimEventKind.BurnCompleted);
        AssertClose(408.111050778361, cutoff.GameTimeSec, "BurnCompleted");
        Assert.Equal(999.999293, ParseDouble(DeliveredRegex, cutoff.Message), 6);
        AssertClose(408.111050778361, SingleEvent(events, SimEventKind.BurnCutoffError).GameTimeSec, "BurnCutoffError");
        Assert.DoesNotContain(events, e => e.Kind == SimEventKind.AutopilotLate);

        // Во время разворота мир шагает квантом автопилота, затем — естественным шагом.
        AssertQuantumSteps(run.World.Boundaries, 0, ImmediateIgnitionSec);
        var ignitionIndex = IndexOfBoundary(run.World.Boundaries, ImmediateIgnitionSec);
        AssertClose(
            FirstNaturalStepSec,
            run.World.Boundaries[ignitionIndex + 1] - ImmediateIgnitionSec,
            "первый естественный шаг после зажигания");
        Assert.Empty(run.World.ProbedEvents);
    }

    [Fact]
    public void World_reference_delayed_prograde_burn_full_cycle()
    {
        var run = Execute(ScenarioOf("delayed-prograde"));
        var edges = run.World.Edges;

        // Полный цикл: Waiting → Turning → Holding → Burning → Completed, зажигание ровно в 600 с.
        AssertPhases(
            edges,
            ManeuverPhase.Waiting,
            ManeuverPhase.Turning,
            ManeuverPhase.Holding,
            ManeuverPhase.Burning,
            ManeuverPhase.Completed);
        AssertClose(0, edges[0].TimeSec, "момент приказа");
        AssertClose(600, edges[0].StartTimeSec!.Value, "плановое начало прожига");
        AssertClose(PlanTurnStartSec, edges[0].TurnStartTimeSec!.Value, "плановое начало разворота");
        AssertClose(PlanTurnStartSec, edges[1].TimeSec, "момент начала разворота");
        AssertClose(600, edges[1].StartTimeSec!.Value, "StartTimeSec в Turning");
        AssertClose(598.3948099391093, edges[2].TimeSec, "момент выравнивания (Holding)");
        AssertClose(600, edges[2].StartTimeSec!.Value, "StartTimeSec в Holding");
        AssertClose(600, edges[3].TimeSec, "момент зажигания");
        AssertClose(994.8113145396135, edges[4].TimeSec, "момент отсечки");
        Assert.Equal(0, edges[4].DeltaVRemainingMS!.Value, 12);
        Assert.All(edges, e => Assert.False(e.WarnedLate));

        var events = EventsFromAnchor(run);
        var turnStarted = SingleEvent(events, SimEventKind.AttitudeTurnStarted);
        AssertClose(PlanTurnStartSec, turnStarted.GameTimeSec, "AttitudeTurnStarted");
        Assert.Equal(17.47, ParseDouble(TurnEstimateRegex, turnStarted.Message), 3);
        AssertClose(598.3948099391093, SingleEvent(events, SimEventKind.AttitudeTurnCompleted).GameTimeSec, "AttitudeTurnCompleted");
        var acknowledged = SingleEvent(events, SimEventKind.OrderApplied);
        AssertClose(600, acknowledged.GameTimeSec, "приказ признан в своё время");
        Assert.Contains("маневр прожига в работе", acknowledged.Message);
        AssertClose(600, SingleEvent(events, SimEventKind.BurnStarted).GameTimeSec, "BurnStarted");
        var cutoff = SingleEvent(events, SimEventKind.BurnCompleted);
        AssertClose(994.8113145396135, cutoff.GameTimeSec, "BurnCompleted");
        Assert.Equal(1_000, ParseDouble(DeliveredRegex, cutoff.Message), 6);
        Assert.DoesNotContain(events, e => e.Kind == SimEventKind.BurnCutoffError);
        Assert.DoesNotContain(events, e => e.Kind == SimEventKind.AutopilotLate);

        // Оба события маневра — начала разворота и прожига — мир обязан был пройти ровно границей.
        Assert.Equal(new[] { PlanTurnStartSec, 600 }, run.World.ProbedEvents);
        AssertQuantumSteps(run.World.Boundaries, PlanTurnStartSec, 598.3948099391093);

        // Эталон идёт с RCS выключенным по умолчанию: разворот только инерцией, RCS-топливо не тронуто.
        var performance = run.Simulation.Snapshot().Ships[0].Performance;
        Assert.False(performance.RcsEnabled);
        Assert.Equal(performance.RcsPropellantCapacityKg, performance.RcsPropellantKg);
    }

    [Fact]
    public void World_reference_delayed_retrograde_burn_ends_in_earth_impact()
    {
        var run = Execute(ScenarioOf("delayed-retrograde"));
        var edges = run.World.Edges;

        // Тормозной прожиг 1000 м/с опускает перицентр до Земли: после отсечки маневр завершён, корабль погибает.
        AssertPhases(
            edges,
            ManeuverPhase.Waiting,
            ManeuverPhase.Turning,
            ManeuverPhase.Holding,
            ManeuverPhase.Burning,
            ManeuverPhase.Completed,
            null);
        AssertClose(589.0961175685804, edges[0].TurnStartTimeSec!.Value, "плановое начало разворота retrograde");
        AssertClose(589.0961175685804, edges[1].TimeSec, "момент начала разворота");
        AssertClose(599.0961175685827, edges[2].TimeSec, "момент выравнивания");
        AssertClose(600, edges[3].TimeSec, "момент зажигания");
        AssertClose(994.8113145396129, edges[4].TimeSec, "момент отсечки");
        Assert.Equal(0.0024818494271485747, edges[4].DeltaVRemainingMS!.Value, 15);
        AssertClose(1327.1113237170916, edges[5].TimeSec, "момент гибели");
        Assert.Null(edges[5].Maneuver);

        var events = EventsFromAnchor(run);
        var turnStarted = SingleEvent(events, SimEventKind.AttitudeTurnStarted);
        AssertClose(589.0961175685804, turnStarted.GameTimeSec, "AttitudeTurnStarted");
        Assert.Contains("цель -0.876639 рад", turnStarted.Message);
        AssertClose(599.0961175685827, SingleEvent(events, SimEventKind.AttitudeTurnCompleted).GameTimeSec, "AttitudeTurnCompleted");
        AssertClose(600, SingleEvent(events, SimEventKind.BurnStarted).GameTimeSec, "BurnStarted");
        var cutoff = SingleEvent(events, SimEventKind.BurnCompleted);
        AssertClose(994.8103891393188, cutoff.GameTimeSec, "BurnCompleted");
        Assert.Equal(999.997518, ParseDouble(DeliveredRegex, cutoff.Message), 6);
        AssertClose(994.8103891393188, SingleEvent(events, SimEventKind.BurnCutoffError).GameTimeSec, "BurnCutoffError");
        AssertClose(1327.1113237170916, SingleEvent(events, SimEventKind.ShipDestroyed).GameTimeSec, "ShipDestroyed");
        Assert.True(run.Simulation.Snapshot().StepBoundaryShips[0].Destroyed);
    }

    [Fact]
    public void World_reference_fixed_direction_burn_holds_frozen_angle()
    {
        var run = Execute(ScenarioOf("delayed-fixed"));
        var edges = run.World.Edges;

        // Прожиг в фиксированном направлении: цель разворота — сам угол 1 рад, зажигание ровно в 600 с.
        AssertPhases(
            edges,
            ManeuverPhase.Waiting,
            ManeuverPhase.Turning,
            ManeuverPhase.Holding,
            ManeuverPhase.Burning,
            ManeuverPhase.Completed);
        AssertClose(588.3920027567199, edges[0].TurnStartTimeSec!.Value, "плановое начало разворота");
        AssertClose(588.3920027567199, edges[1].TimeSec, "момент начала разворота");
        AssertClose(598.9920027567223, edges[2].TimeSec, "момент выравнивания");
        AssertClose(600, edges[3].TimeSec, "момент зажигания");
        AssertClose(994.8113145396139, edges[4].TimeSec, "момент отсечки");
        Assert.Equal(3.979039320256561E-13, edges[4].DeltaVRemainingMS!.Value, 1e-9);

        var events = EventsFromAnchor(run);
        Assert.Contains("цель 1 рад", SingleEvent(events, SimEventKind.AttitudeTurnStarted).Message);
        Assert.Contains("удержание заданного угла", SingleEvent(events, SimEventKind.BurnStarted).Message);

        // После отсечки корпус стоит в мертвой зоне заданного угла и не вращается.
        var final = run.Simulation.Snapshot().StepBoundaryShips[0];
        Assert.Equal(1.0, final.AngleRad, 3);
        Assert.Equal(0, final.AngularVelocityRadPerSec, 12);
    }

    [Fact]
    public void World_reference_ironman_turn_is_far_longer_than_default()
    {
        var ironman = Execute(ScenarioOf("ironman-retrograde"));
        var defaultRun = Execute(ScenarioOf("delayed-retrograde"));

        // Та же инерция без делителя: план запускает разворот на 101 с раньше, доворот идёт 102.5 с вместо 10.0 с.
        var waiting = EdgeOf(ironman.World.Edges, ManeuverPhase.Waiting);
        AssertClose(487.7724950975297, waiting.TurnStartTimeSec!.Value, "плановое начало разворота ironman");
        AssertClose(112.2275049024703, waiting.StartTimeSec!.Value - waiting.TurnStartTimeSec!.Value, "оценка разворота по плану");
        var turning = EdgeOf(ironman.World.Edges, ManeuverPhase.Turning);
        var holding = EdgeOf(ironman.World.Edges, ManeuverPhase.Holding);
        AssertClose(487.7724950975297, turning.TimeSec, "момент начала разворота");
        AssertClose(590.272495097553, holding.TimeSec, "момент выравнивания");
        Assert.Equal(
            108.685,
            ParseDouble(TurnEstimateRegex, SingleEvent(EventsFromAnchor(ironman), SimEventKind.AttitudeTurnStarted).Message),
            3);
        AssertClose(600, EdgeOf(ironman.World.Edges, ManeuverPhase.Burning).TimeSec, "зажигание всё равно в 600 с");
        Assert.False(turning.WarnedLate);

        var defaultTurning = EdgeOf(defaultRun.World.Edges, ManeuverPhase.Turning);
        var defaultHolding = EdgeOf(defaultRun.World.Edges, ManeuverPhase.Holding);
        Assert.True(turning.TimeSec < defaultTurning.TimeSec - 90, "ironman должен начать разворот намного раньше.");
        Assert.True(
            holding.TimeSec - turning.TimeSec > 10 * (defaultHolding.TimeSec - defaultTurning.TimeSec),
            "ironman разворот должен быть в разы длиннее.");

        // Весь длинный разворот мир шагает квантом отношения.
        AssertQuantumSteps(ironman.World.Boundaries, 487.7724950975297, 590.272495097553);
    }

    [Fact]
    public void World_reference_rcs_on_shortens_turn_and_spends_rcs_propellant()
    {
        var run = Execute(ScenarioOf("rcs-on-prograde"));
        var defaultRun = Execute(ScenarioOf("delayed-prograde"));
        var edges = run.World.Edges;

        // RCS включён: план откладывает разворот на 12.2 с позже, доворот идёт 4.8 с вместо 15.9 с.
        var waiting = EdgeOf(edges, ManeuverPhase.Waiting);
        AssertClose(5.270551799926, waiting.StartTimeSec!.Value - waiting.TurnStartTimeSec!.Value, "оценка разворота с RCS по плану");
        var turning = EdgeOf(edges, ManeuverPhase.Turning);
        var holding = EdgeOf(edges, ManeuverPhase.Holding);
        AssertClose(594.729448200074, turning.TimeSec, "момент начала разворота");
        AssertClose(599.5294482000751, holding.TimeSec, "момент выравнивания");
        var defaultTurning = EdgeOf(defaultRun.World.Edges, ManeuverPhase.Turning);
        var defaultHolding = EdgeOf(defaultRun.World.Edges, ManeuverPhase.Holding);
        Assert.True(turning.TimeSec > defaultTurning.TimeSec, "с RCS разворот начинается позже.");
        Assert.True(
            holding.TimeSec - turning.TimeSec < (defaultHolding.TimeSec - defaultTurning.TimeSec) / 3,
            "с RCS разворот втрое короче.");
        AssertClose(600, EdgeOf(edges, ManeuverPhase.Burning).TimeSec, "зажигание в 600 с");
        AssertClose(994.7652573469188, EdgeOf(edges, ManeuverPhase.Completed).TimeSec, "момент отсечки");

        Assert.Contains(run.OrderEvents, e => e.Kind == SimEventKind.OrderApplied && e.Message?.Contains("RCS включён") == true);
        var events = EventsFromAnchor(run);
        var turnStarted = SingleEvent(events, SimEventKind.AttitudeTurnStarted);
        Assert.Equal(5.267, ParseDouble(TurnEstimateRegex, turnStarted.Message), 3);
        var propellantKg = ParseDouble(RcsPropellantRegex, SingleEvent(events, SimEventKind.AttitudeTurnCompleted).Message);

        // Короткий разворот на RCS тратит меньше 100 кг из 5000 кг бака гидразина.
        Assert.True(run.Simulation.Snapshot().Ships[0].Performance.RcsEnabled);
        var spentKg = run.Simulation.Snapshot().Ships[0].Performance.RcsPropellantCapacityKg - propellantKg;
        Assert.InRange(spentKg, 1, 100);
    }

    [Fact]
    public void World_reference_deadline_shorter_than_turn_warns_and_ignites_after_turn()
    {
        var run = Execute(ScenarioOf("late-deadline"));
        var edges = run.World.Edges;

        // Дедлайн 10 с недостижим: мировая машина предупреждает, разворачивается и зажигает на границе доворота — позже дедлайна.
        AssertPhases(edges, ManeuverPhase.Turning, ManeuverPhase.Burning, ManeuverPhase.Completed);
        AssertClose(0, edges[0].TimeSec, "момент начала разворота");
        AssertClose(ImmediatePlanStartSec, edges[0].StartTimeSec!.Value, "StartTimeSec сдвинут на конец разворота");
        Assert.True(edges[0].WarnedLate);
        AssertClose(ImmediateIgnitionSec, edges[1].TimeSec, "момент зажигания");
        AssertClose(ImmediateIgnitionSec, edges[1].StartTimeSec!.Value, "StartTimeSec после доворота");
        Assert.True(edges[1].WarnedLate);
        AssertClose(408.11131453961264, edges[2].TimeSec, "момент отсечки");
        Assert.True(edges[2].WarnedLate);

        var late = Assert.Single(run.OrderEvents, e => e.Kind == SimEventKind.AutopilotLate);
        AssertClose(0, late.GameTimeSec, "AutopilotLate — в момент приказа");
        Assert.Contains("не успевает к 10 с", late.Message);
        Assert.Contains("около 14.584 с", late.Message);
        AssertClose(0, SingleEvent(run.OrderEvents, SimEventKind.AttitudeTurnStarted).GameTimeSec, "AttitudeTurnStarted");

        // Приказ по времени признан в свой срок — уже во время разворота; на план он не влияет, повторного предупреждения нет.
        var events = run.World.Events;
        var acknowledged = SingleEvent(events, SimEventKind.OrderApplied);
        AssertClose(10, acknowledged.GameTimeSec, "приказ признан в 10 с");
        AssertClose(ImmediateIgnitionSec, SingleEvent(events, SimEventKind.BurnStarted).GameTimeSec, "BurnStarted позже дедлайна");
        Assert.DoesNotContain(events, e => e.Kind == SimEventKind.AutopilotLate);
        Assert.Empty(run.World.ProbedEvents);
    }

    [Fact]
    public void World_reference_tiny_burn_cuts_off_within_minimum_step()
    {
        var run = Execute(ScenarioOf("tiny-burn"));
        var edges = run.World.Edges;

        // Прожиг 0.001 м/с меньше минимального импульса шага: зажигание на границе доворота, отсечка через 0.42 мс, Δv не набрана.
        AssertPhases(edges, ManeuverPhase.Turning, ManeuverPhase.Burning, ManeuverPhase.Completed);
        AssertClose(ImmediateIgnitionSec, edges[1].TimeSec, "момент зажигания");
        AssertClose(13.300417599976814, edges[2].TimeSec, "момент отсечки");
        Assert.Equal(0.001, edges[2].DeltaVRemainingMS!.Value, 15);
        Assert.InRange(edges[2].TimeSec - edges[1].TimeSec, TimeEpsilon, MinimumStepSec);

        var events = EventsFromAnchor(run);
        Assert.Contains("прожиг 0.001 м/с", SingleEvent(events, SimEventKind.BurnStarted).Message);
        var cutoff = SingleEvent(events, SimEventKind.BurnCompleted);
        AssertClose(ImmediateIgnitionSec, cutoff.GameTimeSec, "BurnCompleted на границе зажигания");
        Assert.Equal(0, ParseDouble(DeliveredRegex, cutoff.Message), 12);
        Assert.Contains("меньше минимального импульса шага 0.002395 м/с", SingleEvent(events, SimEventKind.BurnCutoffError).Message);
    }

    [Fact]
    public void World_reference_manual_disturbance_during_burn_keeps_burning_and_holds_direction()
    {
        var run = Execute(ScenarioOf("manual-disturbance"));
        var reference = Execute(ScenarioOf("delayed-prograde"));
        var edges = run.World.Edges;

        // Ручной поворот не прерывает прожиг: те же пять фаз, зажигание в 600 с, та же граница отсечки; изменился только
        // остаток Δv — ошибка квантования отсечки стала ненулевой.
        AssertPhases(edges, reference.World.Edges.Select(e => e.Phase).ToArray());
        AssertClose(600, EdgeOf(edges, ManeuverPhase.Burning).TimeSec, "момент зажигания");
        var completed = EdgeOf(edges, ManeuverPhase.Completed);
        AssertClose(EdgeOf(reference.World.Edges, ManeuverPhase.Completed).TimeSec, completed.TimeSec, "момент отсечки");
        Assert.Equal(0.0008154664290334068, completed.DeltaVRemainingMS!.Value, 15);
        Assert.Equal(0, EdgeOf(reference.World.Edges, ManeuverPhase.Completed).DeltaVRemainingMS!.Value, 15);

        // Нажатие клавиши поворота на 620 с — без события; признание приказа прожига и отпускание клавиши — в своё время.
        var events = run.World.Events;
        Assert.DoesNotContain(
            events,
            e => IsOrderAcknowledgement(e) && e.GameTimeSec > 600 + TimeEpsilon && e.GameTimeSec < 625 - TimeEpsilon);
        var released = Assert.Single(events, e => e.Kind == SimEventKind.OrderApplied && e.GameTimeSec > 600 + TimeEpsilon);
        AssertClose(625, released.GameTimeSec, "момент отпускания");
        Assert.Contains("остановлен мгновенно", released.Message);
        Assert.Equal(1, events.Count(e => e.Kind == SimEventKind.BurnStarted));

        // Ошибка корпуса относительно prograde во время возмущения (620–625 с) остаётся в мёртвой зоне автопилота
        // (максимум 0.0003 рад против порога 1e-3): удержание направления подавляет ручной поворот. После отсечки
        // держать корпус некому — он свободно уплывает.
        var boundaries = run.World.Boundaries;
        var errors = run.World.HullAngleErrorsRad;
        var duringMax = MaxError(boundaries, errors, 620 + TimeEpsilon, 625);
        Assert.InRange(duringMax, TimeEpsilon, AttitudeDeadZoneRad);
        Assert.Equal(0.0003175744617700538, duringMax, 12);
        Assert.True(errors[^1] > 0.1, $"После отсечки ошибка корпуса {errors[^1]:R} рад — корпус должен уплывать свободно.");

        // С отпусканием клавиши корпус снова в мёртвой зоне автопилота. До отсечки шаги длинные, цель внутри шага уходит,
        // поэтому ошибка на границах доходит до 0.011 рад — тот же порядок, что и без возмущения (0.0045 рад).
        Assert.InRange(errors[IndexOfBoundary(boundaries, 625)], TimeEpsilon, AttitudeDeadZoneRad);
        Assert.InRange(MaxError(boundaries, errors, 625 + TimeEpsilon, completed.TimeSec - TimeEpsilon), TimeEpsilon, 0.011);
        Assert.InRange(
            MaxError(reference.World.Boundaries, reference.World.HullAngleErrorsRad, 625 + TimeEpsilon, completed.TimeSec - TimeEpsilon),
            TimeEpsilon,
            0.011);

        // Прогноз обрывается на времени ручного приказа (625 с): дальше плановой траектории нет; до него — четыре
        // общих с миром перехода.
        AssertClose(625, run.Forecast.Nodes[^1].GameTimeSec, "конец прогноза");
        AssertPhases(
            MatchTransitions(run, run.Scenario.UntilSec).Select(pair => pair.Forecast).ToArray(),
            ManeuverPhase.Waiting,
            ManeuverPhase.Turning,
            ManeuverPhase.Holding,
            ManeuverPhase.Burning);
    }

    // Пункт 2. Прогноз против мира.

    [Theory]
    [MemberData(nameof(ParityScenarioNames))]
    public void Forecast_matches_world_transitions_and_step_boundaries(string scenarioName)
    {
        // Сценарии, где отсечка приходит в шаг зажигания и прогноз не показывает фазу Burning (tiny-burn, sub-epsilon-cutoff),
        // выведены — см. тесты Cutoff_\*.
        var run = Execute(ScenarioOf(scenarioName));
        var untilSec = run.Scenario.CancelSec ?? run.Scenario.UntilSec;
        var pairs = MatchTransitions(run, untilSec);
        Assert.NotEmpty(pairs);

        foreach (var (forecast, world) in pairs)
        {
            AssertClose(world.TimeSec, forecast.TimeSec, $"Момент перехода {world.PhaseName} в прогнозе и мире");
            Assert.True(
                forecast.LagSec >= -TimeEpsilon,
                $"Первый узел с новой фазой ({forecast.FirstNodeSec:R}) раньше момента перехода ({forecast.TimeSec:R}).");
            if (world.Maneuver is null || forecast.Maneuver is null)
            {
                // Маневр снят (отмена, гибель): обе копии показывают «маневра нет» на одной границе, сравнивать поля не с чем.
                Assert.Null(world.Maneuver);
                Assert.Null(forecast.Maneuver);
            }
            else
            {
                AssertClose(world.StartTimeSec!.Value, forecast.StartTimeSec!.Value, $"StartTimeSec при переходе {world.PhaseName}");
                AssertClose(
                    world.TurnStartTimeSec!.Value,
                    forecast.TurnStartTimeSec!.Value,
                    $"TurnStartTimeSec при переходе {world.PhaseName}");
                Assert.Equal(world.WarnedLate, forecast.WarnedLate);
            }

            // Границы шагов возле события перехода совпадают до допуска времени.
            AssertNear(
                TimesNear(run.World.Boundaries, world.TimeSec, 2),
                TimesNear(ForecastTimes(run), world.TimeSec, 2),
                $"Границы шагов возле перехода {world.PhaseName} на {world.TimeSec:R}");
        }

        // После последнего общего перехода мир не меняет фазу, пока прогноз ещё идёт; когда прогноз кончился
        // (отмена, ручной приказ, гибель), мир дальше идёт без прогноза — сравнивать нечего.
        var lastSec = pairs[^1].World.TimeSec;
        var forecastEndSec = run.Forecast.Nodes[^1].GameTimeSec;
        Assert.DoesNotContain(
            run.World.Edges,
            e => e.TimeSec > lastSec + TimeEpsilon && e.TimeSec < forecastEndSec - TimeEpsilon && e.TimeSec <= untilSec - TimeEpsilon);
        Assert.DoesNotContain(run.ForecastTransitions, e => e.TimeSec > lastSec + TimeEpsilon && e.TimeSec <= untilSec - TimeEpsilon);
    }

    // Пункт 2 тикета 116. Моменты переходов планового прогноза равны мировым в пределах одного шага прогноза.

    [Theory]
    [MemberData(nameof(ForecastStepScenarioNames))]
    public void Forecast_transitions_follow_world_within_one_forecast_step(string scenarioName)
    {
        // Сценарии с отсечкой внутри шага зажигания (tiny-burn, sub-epsilon-cutoff) не несут фазу Burning
        // в узлах — их паритет читается тестами пункта 4.
        var run = Execute(ScenarioOf(scenarioName));
        var untilSec = run.Scenario.CancelSec ?? run.Scenario.UntilSec;
        var pairs = MatchTransitions(run, untilSec);
        Assert.NotEmpty(pairs);
        var nodeTimes = ForecastTimes(run);

        for (var p = 0; p < pairs.Count; p++)
        {
            var (forecast, world) = pairs[p];
            // Решатель у копий общий: момент перехода прогноза равен моменту мира до допуска времени.
            AssertClose(world.TimeSec, forecast.TimeSec, $"Момент перехода {world.PhaseName} в прогнозе и мире");
            if (p == 0)
            {
                // Нулевая пара — состояние якоря (до всяких переходов): предыдущего узла нет, запаздывание не меряется.
                continue;
            }

            // Первый узел с новой фазой не раньше момента и не дальше конца шага прогноза, содержащего момент.
            Assert.True(
                forecast.LagSec >= -TimeEpsilon,
                $"Первый узел с фазой {world.PhaseName} ({forecast.FirstNodeSec:R}) раньше момента перехода ({forecast.TimeSec:R}).");
            var index = IndexOfBoundary(nodeTimes, forecast.FirstNodeSec);
            Assert.True(index > 0, $"Первый узел с фазой {world.PhaseName} не найден в узлах прогноза.");
            var containingStepSec = nodeTimes[index] - nodeTimes[index - 1];
            Assert.True(
                forecast.LagSec <= containingStepSec + TimeEpsilon,
                $"Фаза {world.PhaseName} мира на {world.TimeSec:R} показана прогнозом с запаздыванием "
                + $"{forecast.LagSec:R} с — больше содержащего шага {containingStepSec:R} с.");
        }
    }

    // Пункт 3. Пересчёт плана в начале разворота.

    [Fact]
    public void World_replan_after_mass_drop_shortens_turn_and_burn_but_keeps_deadline()
    {
        var run = Execute(ScenarioOf("jettison"));
        var reference = Execute(ScenarioOf("delayed-prograde"));
        var edges = run.World.Edges;

        // После сброса бака масса ниже плановой: та же последовательность фаз, доворот и прожиг короче, зажигание в 600 с.
        AssertPhases(edges, reference.World.Edges.Select(e => e.Phase).ToArray());
        AssertClose(300, edges[0].TimeSec, "якорь");
        AssertClose(PlanTurnStartSec, edges[0].TurnStartTimeSec!.Value, "плановое начало разворота");
        var turning = EdgeOf(edges, ManeuverPhase.Turning);
        var holding = EdgeOf(edges, ManeuverPhase.Holding);
        AssertClose(PlanTurnStartSec, turning.TimeSec, "момент начала разворота");
        AssertClose(600, turning.StartTimeSec!.Value, "StartTimeSec в Turning");
        AssertClose(594.7948099391085, holding.TimeSec, "момент выравнивания");
        AssertClose(600, EdgeOf(edges, ManeuverPhase.Burning).TimeSec, "зажигание в 600 с");
        var completed = EdgeOf(edges, ManeuverPhase.Completed);
        AssertClose(837.8700352925448, completed.TimeSec, "момент отсечки");
        Assert.True(
            completed.TimeSec < EdgeOf(reference.World.Edges, ManeuverPhase.Completed).TimeSec - 100,
            "Лёгкий корабль должен догореть раньше.");
        Assert.All(edges, e => Assert.False(e.WarnedLate));

        var turnStarted = SingleEvent(EventsFromAnchor(run), SimEventKind.AttitudeTurnStarted);
        var estimateSec = ParseDouble(TurnEstimateRegex, turnStarted.Message);
        Assert.Equal(13.56, estimateSec, 3);
        Assert.True(estimateSec < BurnDeadlineSec - PlanTurnStartSec - 3, "Пересчёт в начале разворота должен учесть лёгкую массу.");
    }

    [Fact]
    public void Replan_at_turn_start_shortens_turn_estimate_but_keeps_StartTimeSec_when_target_rotated()
    {
        var run = Execute(ScenarioOf("known-direction-rotated"));
        var edges = run.World.Edges;

        // За 422 с ожидания (плановое начало разворота 421.76 с) prograde повернулся: машина фаз переоценивает разворот
        // в его начале (174.698 с вместо плановых 178.241 с), но StartTimeSec не двигает — время зажигания остаётся плановым,
        // поздним прожиг не становится.
        var waiting = EdgeOf(edges, ManeuverPhase.Waiting);
        AssertClose(IronmanTurnStartSec, waiting.TurnStartTimeSec!.Value, "плановое начало разворота");
        AssertClose(178.24058119721826, waiting.StartTimeSec!.Value - waiting.TurnStartTimeSec!.Value, "плановая оценка разворота");
        var turning = EdgeOf(edges, ManeuverPhase.Turning);
        AssertClose(IronmanTurnStartSec, turning.TimeSec, "момент начала разворота");
        AssertClose(600, turning.StartTimeSec!.Value, "StartTimeSec в Turning");
        var holding = EdgeOf(edges, ManeuverPhase.Holding);
        AssertClose(576.2594188028169, holding.TimeSec, "момент выравнивания");
        AssertClose(600, EdgeOf(edges, ManeuverPhase.Burning).TimeSec, "зажигание в 600 с");
        Assert.All(edges, e => Assert.False(e.WarnedLate));

        var turnStarted = SingleEvent(EventsFromAnchor(run), SimEventKind.AttitudeTurnStarted);
        var estimateSec = ParseDouble(TurnEstimateRegex, turnStarted.Message);
        Assert.Equal(174.698, estimateSec, 3);
        Assert.True(estimateSec < BurnDeadlineSec - IronmanTurnStartSec, "Оценка в начале разворота должна учесть повернувшуюся цель.");
        Assert.True(estimateSec > 576.2594188028169 - IronmanTurnStartSec, "Оценка должна остаться осторожнее фактического доворота.");

        // Прогноз пересчитывает план тем же решателем: переходы совпадают по времени и границам шагов,
        // StartTimeSec и предупреждения в обеих копиях одинаковы. Пересчитанная оценка разворота в состоянии
        // маневра не живёт — она видна только в тексте события журнала мира, поэтому в узлах прогноза план
        // неотличим от планового: StartTimeSec остаётся 600 с.
        var pairs = MatchTransitions(run, run.Scenario.UntilSec);
        Assert.Equal(5, pairs.Count);
        foreach (var (forecast, world) in pairs)
        {
            AssertClose(world.TimeSec, forecast.TimeSec, "Момент перехода");
            AssertClose(600, forecast.StartTimeSec!.Value, "StartTimeSec прогноза");
            AssertClose(600, world.StartTimeSec!.Value, "StartTimeSec мира");
            Assert.Equal(world.WarnedLate, forecast.WarnedLate);
        }

        AssertNear(
            TimesNear(run.World.Boundaries, 600, 2),
            TimesNear(ForecastTimes(run), 600, 2),
            "Границы шагов возле StartTimeSec = 600 с");
    }

    [Fact]
    public void Replan_at_turn_start_moves_StartTimeSec_when_mass_increased()
    {
        var run = Execute(ScenarioOf("known-mass-increased"));
        var edges = run.World.Edges;
        AssertPhases(
            edges,
            ManeuverPhase.Waiting,
            ManeuverPhase.Turning,
            ManeuverPhase.Holding,
            ManeuverPhase.Burning,
            ManeuverPhase.Completed);
        Assert.All(edges, e => Assert.NotNull(e.Maneuver));

        // После пополнения баков (масса выше плановой) доворот длиннее плана — StartTimeSec сдвинут на 0.279 с позже
        // дедлайна 900 с, поздний прожиг предупреждён; при выравнивании StartTimeSec вернулся к дедлайну, зажигание в 900 с.
        var waiting = EdgeOf(edges, ManeuverPhase.Waiting);
        AssertClose(889.4292524082728, waiting.TurnStartTimeSec!.Value, "плановое начало разворота");
        AssertClose(900, waiting.StartTimeSec!.Value, "плановое начало прожига");
        var turning = EdgeOf(edges, ManeuverPhase.Turning);
        AssertClose(889.4292524082728, turning.TimeSec, "момент начала разворота");
        AssertClose(900.2793985396945, turning.StartTimeSec!.Value, "StartTimeSec в Turning");
        Assert.True(turning.WarnedLate);
        var holding = EdgeOf(edges, ManeuverPhase.Holding);
        AssertClose(898.7292524082749, holding.TimeSec, "момент выравнивания");
        AssertClose(900, holding.StartTimeSec!.Value, "StartTimeSec в Holding");
        AssertClose(900, EdgeOf(edges, ManeuverPhase.Burning).TimeSec, "зажигание в 900 с");
        AssertClose(1294.8113145396144, EdgeOf(edges, ManeuverPhase.Completed).TimeSec, "момент отсечки");

        var events = EventsFromAnchor(run);
        var late = SingleEvent(events, SimEventKind.AutopilotLate);
        AssertClose(889.4292524082728, late.GameTimeSec, "AutopilotLate на границе начала разворота");
        Assert.Contains("не успевает к 900 с", late.Message);
        var turnStarted = SingleEvent(events, SimEventKind.AttitudeTurnStarted);
        AssertClose(889.4292524082728, turnStarted.GameTimeSec, "AttitudeTurnStarted");
        Assert.Equal(10.85, ParseDouble(TurnEstimateRegex, turnStarted.Message), 3);

        // Прогноз пересчитывает план по текущему (потяжелевшему) состоянию тем же решателем: StartTimeSec в Turning
        // сдвинут так же, предупреждение о позднем прожиге появляется и в узлах прогноза.
        var forecastTurning = Assert.Single(run.ForecastTransitions, e => e.Phase == ManeuverPhase.Turning);
        AssertClose(889.4292524082728, forecastTurning.TimeSec, "момент перехода прогноза");
        AssertClose(900.2793985396945, forecastTurning.StartTimeSec!.Value, "StartTimeSec прогноза в Turning");
        Assert.True(forecastTurning.WarnedLate, "Прогноз должен предупредить о позднем прожиге вместе с миром.");

        // Переходы по времени и границы шагов возле сдвинутого StartTimeSec (900.279 с) совпадают: Holding успел вернуть
        // StartTimeSec к дедлайну раньше, чем квантовые шаги дошли до него — ни в одной копии 900.279 с не стало границей.
        var pairs = MatchTransitions(run, run.Scenario.UntilSec);
        Assert.Equal(5, pairs.Count);
        Assert.All(pairs, pair => AssertClose(pair.World.TimeSec, pair.Forecast.TimeSec, "Момент перехода"));
        var worldTimes = TimesNear(run.World.Boundaries, 900, 1.5);
        AssertNear(worldTimes, TimesNear(ForecastTimes(run), 900, 1.5), "Узлы прогноза возле дедлайна");
        Assert.Equal(new[] { 898.5292524082748, 898.6292524082749, 898.7292524082749, 900 }, worldTimes);
        Assert.DoesNotContain(worldTimes, t => Math.Abs(t - 900.2793985396945) <= TimeEpsilon);
        AssertClose(900, worldTimes[^1], "ближайшая граница после сдвинутого StartTimeSec");
    }

    // Пункт 4. Дробление шага на отсечке: общий допуск времени.

    [Fact]
    public void Cutoff_tiny_burn_step_is_split_identically_in_both_copies()
    {
        // Прожиг 0.001 м/с меньше минимального импульса шага: время до отсечки 4.2e-4 с больше TimeEpsilon, поэтому
        // шаг 13.3 → 30.587 с разрезан отсечкой в обеих копиях — обе читают отсечку общим решателем с допуском мира.
        var run = Execute(ScenarioOf("tiny-burn"));
        var (worldCompleted, forecastCompleted) = AssertCutoffAgrees(run);
        Assert.Equal(0.000417599976845, worldCompleted.TimeSec - ImmediateIgnitionSec, 9);
        Assert.Equal(0.000417599976845, forecastCompleted.TimeSec - ImmediateIgnitionSec, 9);
        Assert.InRange(worldCompleted.TimeSec - ImmediateIgnitionSec, TimeEpsilon, MinimumStepSec);
        Assert.Contains(worldCompleted.TimeSec, run.World.Boundaries);
        AssertNodeAt(ForecastTimes(run), forecastCompleted.TimeSec, "Отсечка");
    }

    [Fact]
    public void Cutoff_sub_epsilon_time_to_target_is_not_an_event_in_either_copy()
    {
        // Прожиг 1e-12 м/с: время до отсечки ≈ 4e-16 с не больше TimeEpsilon — общий guard решателя `> TimeEpsilon`
        // не отдаёт такого события ни миру, ни прогнозу: шаг 13.3 → 30.587 с не режется, обе копии завершают маневр
        // на конце естественного шага. Единый допуск обеих копий проверен на единственном наблюдаемом через
        // публичный интерфейс различии литералов (граница (0, TimeEpsilon]).
        var run = Execute(ScenarioOf("sub-epsilon-cutoff"));
        var (worldCompleted, _) = AssertCutoffAgrees(run);
        AssertClose(
            ImmediateIgnitionSec + FirstNaturalStepSec,
            worldCompleted.TimeSec,
            "конец естественного шага, на котором завершится маневр");
        Assert.DoesNotContain(
            run.World.Boundaries,
            b => b > ImmediateIgnitionSec + TimeEpsilon && b < worldCompleted.TimeSec - TimeEpsilon);
        Assert.DoesNotContain(
            run.Forecast.Nodes,
            n => n.GameTimeSec > ImmediateIgnitionSec + TimeEpsilon && n.GameTimeSec < worldCompleted.TimeSec - TimeEpsilon);
    }

    /// <summary>
    /// Общий итог прожига, отсекаемого в шаг зажигания (tiny-burn, sub-epsilon-cutoff). Обе копии квантуют отсечку одним
    /// MinimumStepSec: момент Completed совпадает, событие журнала отсечки — на границе зажигания. Особенность чтения
    /// прогноза: мир показывает фазу Burning на границе зажигания, а прогноз ставит Completed внутри того же шага, и ни один
    /// узел фазы Burning не несёт. Возвращает границы Completed мира и прогноза.
    /// </summary>
    private static (Edge World, Edge Forecast) AssertCutoffAgrees(Run run)
    {
        var ignitionSec = EdgeOf(run.World.Edges, ManeuverPhase.Burning).TimeSec;
        var worldCompleted = EdgeOf(run.World.Edges, ManeuverPhase.Completed);
        var forecastCompleted = Assert.Single(run.ForecastTransitions, e => e.Phase == ManeuverPhase.Completed);
        var cutoffEvent = SingleEvent(EventsFromAnchor(run), SimEventKind.BurnCompleted);
        AssertClose(ImmediateIgnitionSec, ignitionSec, "Зажигание");
        AssertClose(ignitionSec, cutoffEvent.GameTimeSec, "Событие отсечки");
        AssertClose(worldCompleted.TimeSec, forecastCompleted.TimeSec, "Момент Completed в прогнозе и мире");
        Assert.DoesNotContain(run.ForecastTransitions, e => e.Phase == ManeuverPhase.Burning);
        Assert.DoesNotContain(run.Forecast.Nodes, n => n.State.Maneuver?.Phase == ManeuverPhase.Burning);
        return (worldCompleted, forecastCompleted);
    }

    // Пункт 5. Шаг не перескакивает событие.

    [Theory]
    [MemberData(nameof(ScenarioNames))]
    public void World_splits_no_step_over_maneuver_events(string scenarioName)
    {
        var run = Execute(ScenarioOf(scenarioName));
        var anchorSec = run.Scenario.AnchorSec;
        var boundaries = run.World.Boundaries;
        var edges = run.World.Edges;

        // Начало разворота и зажигание — всегда границы шага, пройденные одним коммитом.
        var turning = edges.FirstOrDefault(e => e.Phase == ManeuverPhase.Turning);
        if (turning.Maneuver is not null)
        {
            var index = IndexOfBoundary(boundaries, turning.TimeSec);
            Assert.True(index >= 0, $"Начало разворота {turning.TimeSec:R} не стало границей шага.");
            Assert.Equal(1, run.World.CommitCounts[index]);
            if (turning.TimeSec > anchorSec + TimeEpsilon)
            {
                Assert.Contains(turning.TimeSec, run.World.ProbedEvents);
            }
        }

        var burning = edges.FirstOrDefault(e => e.Phase == ManeuverPhase.Burning);
        if (burning.Maneuver is not null)
        {
            var index = IndexOfBoundary(boundaries, burning.TimeSec);
            Assert.True(index >= 0, $"Зажигание {burning.TimeSec:R} не стало границей шага.");
            Assert.Equal(1, run.World.CommitCounts[index]);

            // Время зажигания было известно заранее (Holding ждал его) — обход должен был поставить цель на событие;
            // иначе (немедленный прожиг, поздний дедлайн) границей зажигания владеет квант разворота.
            var knownAhead = edges.Any(e => e.TimeSec < burning.TimeSec - TimeEpsilon && e.StartTimeSec == burning.StartTimeSec);
            Assert.Equal(knownAhead, run.World.ProbedEvents.Contains(burning.TimeSec));
        }

        // Событие внутри естественного шага вырезает из него ровно границу на событии; следующий шаг — полный.
        Assert.Equal(run.World.ProbedEvents.OrderBy(t => t).ToArray(), run.World.ProbedEvents.ToArray());
        foreach (var eventSec in run.World.ProbedEvents)
        {
            var index = IndexOfBoundary(boundaries, eventSec);
            Assert.True(index >= 0, $"Событие {eventSec:R} пропущено шагом.");
            Assert.True(index + 1 < boundaries.Count, $"После события {eventSec:R} нет следующей границы.");
            Assert.True(
                boundaries[index + 1] - eventSec >= AttitudeQuantumSec - StepToleranceSec,
                $"Шаг после события {eventSec:R} короче кванта.");
        }

        // Отсечка: событие журнала лежит внутри последнего шага прожига, граница Completed — не дальше MinimumStepSec от него.
        var completed = edges.FirstOrDefault(e => e.Phase == ManeuverPhase.Completed);
        if (completed.Maneuver is { } done)
        {
            var index = IndexOfBoundary(boundaries, completed.TimeSec);
            Assert.True(index > 0, "Перед Completed нет границы.");
            var cutoff = SingleEvent(EventsFromAnchor(run), SimEventKind.BurnCompleted);
            Assert.True(cutoff.GameTimeSec >= boundaries[index - 1] - TimeEpsilon, "Событие отсечки раньше предыдущей границы.");
            Assert.True(
                completed.TimeSec - cutoff.GameTimeSec < MinimumStepSec + TimeEpsilon,
                $"Граница Completed ({completed.TimeSec:R}) дальше MinimumStepSec от события ({cutoff.GameTimeSec:R}).");
            Assert.Equal(1, run.World.CommitCounts[index]);
            Assert.InRange(done.DeltaVRemainingMS, 0, 3 * MinimumStepSec);
        }

        // Квант автопилота: шаг, целиком лежащий в развороте, не длиннее кванта.
        for (var i = 0; i + 1 < boundaries.Count; i++)
        {
            if (PhaseAt(edges, boundaries[i]) == ManeuverPhase.Turning && PhaseAt(edges, boundaries[i + 1]) == ManeuverPhase.Turning)
            {
                Assert.True(
                    boundaries[i + 1] - boundaries[i] <= AttitudeQuantumSec + StepToleranceSec,
                    $"Шаг {boundaries[i]:R} → {boundaries[i + 1]:R} в развороте длиннее кванта.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(ScenarioNames))]
    public void Forecast_splits_no_step_over_maneuver_events(string scenarioName)
    {
        var run = Execute(ScenarioOf(scenarioName));
        var nodes = run.Forecast.Nodes;
        var nodeTimes = nodes.Select(n => n.GameTimeSec).ToArray();
        var untilSec = run.Scenario.UntilSec;

        // Начало разворота — событие для каждого узла Waiting, пока прогноз дошёл до него; время зажигания — для узлов
        // разворота и ожидания доворота, пока оно впереди (шаг урезается по нему).
        var forecastEndSec = nodeTimes[^1];
        var ignitionSec = run.World.Edges.FirstOrDefault(e => e.Phase == ManeuverPhase.Burning).StartTimeSec;
        foreach (var node in nodes)
        {
            if (node.State.Maneuver is not { } maneuver)
            {
                continue;
            }

            var t = node.GameTimeSec;
            var turnAhead = maneuver.Phase == ManeuverPhase.Waiting
                && maneuver.TurnStartTimeSec > t + TimeEpsilon
                && maneuver.TurnStartTimeSec <= forecastEndSec + TimeEpsilon;
            if (turnAhead)
            {
                AssertNodeAt(nodeTimes, maneuver.TurnStartTimeSec, "Начало разворота");
            }

            if ((maneuver.Phase is ManeuverPhase.Turning or ManeuverPhase.Holding)
                && ignitionSec is { } start
                && Math.Abs(maneuver.StartTimeSec - start) <= TimeEpsilon
                && start > t + TimeEpsilon)
            {
                AssertNodeAt(nodeTimes, start, "Время зажигания");
            }
        }

        // Отсечка делит шаг и в прогнозе: шаг перед узлом Completed короче следующего полного (если прогноз идёт дальше).
        var completed = run.ForecastTransitions.FirstOrDefault(e => e.Phase == ManeuverPhase.Completed);
        if (completed.Maneuver is not null)
        {
            var index = IndexOfBoundary(nodeTimes, completed.TimeSec);
            Assert.True(index > 0, "Перед Completed нет узла.");
            if (index + 1 < nodeTimes.Length)
            {
                var stepBeforeSec = nodeTimes[index] - nodeTimes[index - 1];
                var stepAfterSec = nodeTimes[index + 1] - nodeTimes[index];
                Assert.True(
                    stepBeforeSec < stepAfterSec - MinimumStepSec,
                    $"Шаг перед Completed ({nodeTimes[index - 1]:R} → {nodeTimes[index]:R} = {stepBeforeSec:R} с) "
                    + $"не короче полного шага после ({nodeTimes[index]:R} → {nodeTimes[index + 1]:R} = {stepAfterSec:R} с).");
            }
        }

        // Квант автопилота: шаг, целиком лежащий в развороте, не длиннее кванта.
        for (var i = 0; i + 1 < nodes.Count; i++)
        {
            if (nodes[i].State.Maneuver?.Phase == ManeuverPhase.Turning && nodes[i + 1].State.Maneuver?.Phase == ManeuverPhase.Turning)
            {
                Assert.True(
                    nodeTimes[i + 1] - nodeTimes[i] <= AttitudeQuantumSec + StepToleranceSec,
                    $"Шаг {nodeTimes[i]:R} → {nodeTimes[i + 1]:R} в развороте длиннее кванта.");
            }
        }

        Assert.True(forecastEndSec <= untilSec + TimeEpsilon, "Прогноз ушёл за горизонт обхода мира.");
    }

    // Пункт 6. Завершение, отмена, после завершения. Сценарии завершения — прожиги, после отсечки которых
    // в сценарии ничего не происходит (нет позднейших приказов и гибели).

    [Theory]
    [InlineData("immediate-prograde")]
    [InlineData("delayed-prograde")]
    [InlineData("delayed-fixed")]
    [InlineData("tiny-burn")]
    public void Completed_cutoff_residual_is_the_undelivered_delta_v(string scenarioName)
    {
        var run = Execute(ScenarioOf(scenarioName));
        var completed = EdgeOf(run.World.Edges, ManeuverPhase.Completed);
        var maneuver = completed.Maneuver!;
        var events = EventsFromAnchor(run);
        var cutoff = SingleEvent(events, SimEventKind.BurnCompleted);

        // Остаток Δv в маневре — ровно заданное минус полученное из сообщения отсечки, и это ошибка квантования: она меньше
        // минимального импульса шага, а предупреждение о ней есть тогда и только тогда, когда остаток ненулевой.
        var deliveredMS = ParseDouble(DeliveredRegex, cutoff.Message);
        Assert.Equal(maneuver.DeltaVTargetMS, deliveredMS + maneuver.DeltaVRemainingMS, 6);
        Assert.True(maneuver.DeltaVRemainingMS >= 0, "Остаток Δv отрицателен.");
        var cutoffError = events.Where(e => e.Kind == SimEventKind.BurnCutoffError).ToList();
        Assert.Equal(maneuver.DeltaVRemainingMS > 0, cutoffError.Count == 1);
        if (cutoffError.Count == 1)
        {
            var minimumImpulseMS = ParseDouble(MinimumImpulseRegex, cutoffError[0].Message);
            Assert.True(
                maneuver.DeltaVRemainingMS < minimumImpulseMS,
                $"Остаток {maneuver.DeltaVRemainingMS:R} м/с не меньше минимального импульса шага {minimumImpulseMS:R} м/с.");
        }
    }

    [Theory]
    [InlineData("cancel-waiting", ManeuverPhase.Waiting)]
    [InlineData("cancel-turning", ManeuverPhase.Turning)]
    [InlineData("cancel-burning", ManeuverPhase.Burning)]
    public void Cancel_in_each_phase_clears_maneuver(string scenarioName, ManeuverPhase expectedPhase)
    {
        var run = Execute(ScenarioOf(scenarioName));
        var cancelSec = run.Scenario.CancelSec!.Value;
        var edges = run.World.Edges;
        var events = EventsFromAnchor(run);

        // Отмена снимает маневр на границе времени приказа: после него фазы нет, прожиг не возобновляется.
        var cancelled = Assert.Single(edges, e => e.Maneuver is null);
        AssertClose(cancelSec, cancelled.TimeSec, "Момент отмены");
        Assert.Equal(expectedPhase, edges[^2].Phase);
        Assert.Null(run.Simulation.Snapshot().StepBoundaryShips[0].Maneuver);
        var cancelEvent = Assert.Single(events, e => e.Kind == SimEventKind.OrderApplied && e.GameTimeSec >= cancelSec - TimeEpsilon);
        AssertClose(cancelSec, cancelEvent.GameTimeSec, "Приказ об отмене признан");
        Assert.Contains("доворот и прожиг отозваны", cancelEvent.Message);
        Assert.DoesNotContain(
            events,
            e => (e.Kind is SimEventKind.BurnStarted or SimEventKind.BurnCompleted) && e.GameTimeSec > cancelSec + TimeEpsilon);
        Assert.DoesNotContain(events, e => e.Kind == SimEventKind.AttitudeTurnCompleted && e.GameTimeSec > cancelSec + TimeEpsilon);

        // В Waiting отмена оставляет корпус на месте; в развороте и прожиге корпус сохраняет вращение —
        // маневра, который бы его держал, больше нет.
        var final = run.Simulation.Snapshot().StepBoundaryShips[0];
        if (expectedPhase == ManeuverPhase.Waiting)
        {
            Assert.Equal(0, final.AngularVelocityRadPerSec, 12);
        }
        else
        {
            Assert.NotEqual(0, final.AngularVelocityRadPerSec);
        }
    }

    [Theory]
    [InlineData("immediate-prograde")]
    [InlineData("delayed-prograde")]
    [InlineData("delayed-fixed")]
    [InlineData("tiny-burn")]
    public void Forecast_after_completion_shows_completed_in_every_node(string scenarioName)
    {
        var scenario = ScenarioOf(scenarioName);
        var reference = Execute(scenario);
        var completed = EdgeOf(reference.World.Edges, ManeuverPhase.Completed);
        Assert.Equal(ManeuverPhase.Completed, reference.World.Edges[^1].Phase);

        // Новый прогноз из состояния после отсечки: Completed во всех узлах с теми же полями, что оставил мир.
        var simulation = Start(scenario);
        SandboxScenario.AdvanceThrough(simulation, completed.TimeSec);
        AssertClose(completed.TimeSec, simulation.GameTimeSec, "Граница после AdvanceThrough");
        var finalManeuver = simulation.Snapshot().StepBoundaryShips[0].Maneuver;
        Assert.Equal(ManeuverPhase.Completed, finalManeuver?.Phase);
        Assert.Equal(completed.DeltaVRemainingMS, finalManeuver!.DeltaVRemainingMS);

        var prediction = simulation.PredictShip(ShipOrders.Player, AfterCompletionHorizonSec);
        Assert.NotEmpty(prediction.Nodes);
        Assert.All(
            prediction.Nodes,
            node =>
            {
                var maneuver = node.State.Maneuver;
                Assert.NotNull(maneuver);
                Assert.Equal(ManeuverPhase.Completed, maneuver!.Phase);
                Assert.Equal(completed.StartTimeSec, maneuver.StartTimeSec);
                Assert.Equal(completed.TurnStartTimeSec, maneuver.TurnStartTimeSec);
                Assert.Equal(completed.DeltaVRemainingMS, maneuver.DeltaVRemainingMS);
            });
        Assert.Single(ForecastTransitions(prediction));
    }

    // Инфраструктура обхода и чтения.

    /// <summary>Симуляция сценария с поданными в момент 0 приказами; события приказа ещё не прочитаны.</summary>
    private static Simulation Start(Scenario scenario)
    {
        var simulation = scenario.Config is { } config
            ? Simulation.Create(KorvetWorld, SandboxScenario.Seed, config)
            : Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();
        scenario.Setup(simulation);
        return simulation;
    }

    private static Run Execute(Scenario scenario)
    {
        var simulation = Start(scenario);
        if (scenario.AnchorSec > simulation.GameTimeSec)
        {
            SandboxScenario.AdvanceThrough(simulation, scenario.AnchorSec);
        }

        // События, выпущенные до якоря (в том числе в момент немедленного приказа), — отдельный список: мир от якоря читается отдельно.
        var orderEvents = simulation.DrainEvents();
        var forecast = simulation.PredictShip(ShipOrders.Player, scenario.UntilSec - scenario.AnchorSec);
        var world = WalkWorld(simulation, scenario.UntilSec);
        return new Run(scenario, simulation, world, forecast, ForecastTransitions(forecast), orderEvents);
    }

    private static IReadOnlyList<SimEvent> EventsFromAnchor(Run run) =>
        run.OrderEvents.Where(e => e.GameTimeSec >= run.Scenario.AnchorSec - TimeEpsilon).Concat(run.World.Events).ToArray();

    private static double[] ForecastTimes(Run run) => run.Forecast.Nodes.Select(n => n.GameTimeSec).ToArray();

    private static bool SamePhase(in Edge last, ShipManeuver? maneuver) =>
        (last.Maneuver is null) == (maneuver is null) && last.Phase == maneuver?.Phase;

    private static bool SameTransition(in Edge last, ShipManeuver? maneuver) =>
        SamePhase(last, maneuver)
        && last.StartTimeSec == maneuver?.StartTimeSec
        && last.TurnStartTimeSec == maneuver?.TurnStartTimeSec
        && last.WarnedLate == maneuver?.WarnedLate;

    private static void RecordEdge(List<Edge> edges, double timeSec, ShipManeuver? maneuver)
    {
        if (edges.Count > 0 && SameTransition(edges[^1], maneuver))
        {
            return;
        }

        edges.Add(new Edge(timeSec, maneuver));
    }

    /// <summary>
    /// Переходы, прочитанные из узлов прогноза. Переходы фаз решатель <c>ManeuverTransitions</c> выставляет
    /// на времени узла-предшественника — сам узел в момент перехода несёт ещё старую фазу, поэтому
    /// моментом служит время предыдущего узла, а первым носителем — первый узел с новой фазой.
    /// <c>Completed</c> ставится внутри шага (<c>ShipDynamics.StepBurn</c>): его момент — время самого узла.
    /// </summary>
    private static Edge[] ForecastTransitions(ShipPrediction prediction)
    {
        var edges = new List<Edge>();
        for (var i = 0; i < prediction.Nodes.Count; i++)
        {
            var node = prediction.Nodes[i];
            var maneuver = node.State.Maneuver;
            if (edges.Count > 0 && edges[^1].Maneuver is null == (maneuver is null) && edges[^1].Phase == maneuver?.Phase)
            {
                continue;
            }

            var insideStep = maneuver is null || maneuver.Phase == ManeuverPhase.Completed;
            var momentSec = insideStep || i == 0 ? node.GameTimeSec : prediction.Nodes[i - 1].GameTimeSec;
            edges.Add(new Edge(momentSec, maneuver, node.GameTimeSec));
        }

        return edges.ToArray();
    }

    /// <summary>
    /// Пары «переход прогноза — переход мира» до <paramref name="untilSec"/>. Последовательности фаз обязаны совпадать
    /// переход в переход; пропуск перехода мира допустим только для повтора уже согласованной фазы (например, одно лишь
    /// предупреждение о позднем прожиге), который прогноз не показывает.
    /// </summary>
    private static List<(Edge Forecast, Edge World)> MatchTransitions(Run run, double untilSec)
    {
        var worldEdges = run.World.Edges;
        var pairs = new List<(Edge Forecast, Edge World)>();
        var w = 0;
        ManeuverPhase? lastMatchedPhase = null;
        foreach (var forecast in run.ForecastTransitions)
        {
            if (forecast.TimeSec > untilSec + TimeEpsilon)
            {
                break;
            }

            while (w < worldEdges.Count && !(worldEdges[w].Phase == forecast.Phase && worldEdges[w].TimeSec <= untilSec + TimeEpsilon))
            {
                var skipped = worldEdges[w];
                Assert.True(
                    skipped.TimeSec <= untilSec + TimeEpsilon,
                    $"Мир не показал фазу {forecast.PhaseName} до {untilSec:R} (пропущена {skipped.PhaseName} на {skipped.TimeSec:R}).");
                Assert.True(
                    skipped.Phase == lastMatchedPhase,
                    $"Мир показал фазу {skipped.PhaseName} на {skipped.TimeSec:R}, а прогноз её не показал.");
                w++;
            }

            Assert.True(w < worldEdges.Count, $"Мир не показал фазу {forecast.PhaseName} до {untilSec:R}.");
            pairs.Add((forecast, worldEdges[w]));
            lastMatchedPhase = forecast.Phase;
            w++;
        }

        return pairs;
    }

    /// <summary>
    /// Провести мир от текущей границы до <paramref name="untilSec"/> шаг за шагом. Цель каждого вызова
    /// <c>AdvanceTo</c> — конец естественного шага (<c>WorldSnapshot.StepSec</c>), урезанный горизонтом;
    /// если внутри шага лежит событие маневра (начало разворота, начало прожига), цель — событие плюс
    /// <see cref="SplitProbeSec"/>: мир обязан остановиться ровно на событии одним коммитом. Каждый вызов
    /// обязан закоммитить не больше одного шага — иначе промежуточные границы потеряны.
    /// </summary>
    private static WorldTrace WalkWorld(Simulation simulation, double untilSec)
    {
        var edges = new List<Edge>();
        var boundaries = new List<double>();
        var commitCounts = new List<int>();
        var probedEvents = new List<double>();
        var events = new List<SimEvent>();
        var hullErrors = new List<double>();

        while (true)
        {
            var snapshot = simulation.Snapshot();
            var boundary = snapshot.StepBoundaryGameTimeSec;
            var state = snapshot.StepBoundaryShips[0];
            boundaries.Add(boundary);
            RecordEdge(edges, boundary, state.Maneuver);
            hullErrors.Add(ProgradeErrorRad(snapshot.Ships[0], state.AngleRad));
            if (boundary >= untilSec - TimeEpsilon || state.Destroyed || snapshot.Ended)
            {
                break;
            }

            var goalSec = Math.Min(boundary + snapshot.StepSec, untilSec);
            double? probedEventSec = null;
            if (state.Maneuver is { } maneuver)
            {
                if (maneuver.Phase == ManeuverPhase.Waiting
                    && maneuver.TurnStartTimeSec > boundary + TimeEpsilon
                    && maneuver.TurnStartTimeSec < goalSec)
                {
                    probedEventSec = maneuver.TurnStartTimeSec;
                }
                else if (maneuver.Phase is ManeuverPhase.Turning or ManeuverPhase.Holding
                    && maneuver.Kind == ManeuverKind.Burn
                    && maneuver.StartTimeSec > boundary + TimeEpsilon
                    && maneuver.StartTimeSec < goalSec)
                {
                    probedEventSec = maneuver.StartTimeSec;
                }

                if (probedEventSec is { } eventSec)
                {
                    goalSec = Math.Min(eventSec + SplitProbeSec, untilSec);
                    probedEvents.Add(eventSec);
                }
            }

            var isFinalGoal = goalSec >= untilSec - TimeEpsilon;
            var result = simulation.AdvanceTo(goalSec);
            events.AddRange(simulation.DrainEvents());
            commitCounts.Add(result.StepCount);
            var reachedSec = simulation.Snapshot().StepBoundaryGameTimeSec;
            if (reachedSec <= boundary + TimeEpsilon)
            {
                // Естественный шаг не влез в остаток до горизонта: допустимо только в конце пути.
                Assert.True(isFinalGoal, $"Мир не продвинулся от {boundary:R} к цели {goalSec:R}: {result.Reason}.");
                break;
            }

            Assert.True(result.StepCount <= 1, $"Шаг от {boundary:R} к цели {goalSec:R} закоммичен {result.StepCount} раз.");
            if (!isFinalGoal)
            {
                Assert.Equal(1, result.StepCount);
            }

            if (probedEventSec is { } expectedSec)
            {
                Assert.True(expectedSec < untilSec, "Событие маневра не должно лежать за горизонтом обхода.");
                Assert.Equal(expectedSec, reachedSec);
            }
            else
            {
                Assert.True(reachedSec <= goalSec + TimeEpsilon, $"Мир ушёл за цель {goalSec:R} до {reachedSec:R}.");
            }
        }

        return new WorldTrace(edges, boundaries, commitCounts, probedEvents, events, hullErrors);
    }

    /// <summary>
    /// Ошибка корпуса относительно живой цели prograde: угол планетоцентрической скорости относительно доминирующего тела.
    /// </summary>
    private static double ProgradeErrorRad(ShipSnapshot ship, double hullAngleRad) =>
        Math.Abs(ShipDynamics.NormalizeAngle(Math.Atan2(ship.RelativeState.VelocityMS.Y, ship.RelativeState.VelocityMS.X) - hullAngleRad));

    private static int PhaseRank(ManeuverPhase? phase) => phase switch
    {
        null => 5,
        ManeuverPhase.Waiting => 0,
        ManeuverPhase.Turning => 1,
        ManeuverPhase.Holding => 2,
        ManeuverPhase.Burning => 3,
        _ => 4,
    };

    private static ManeuverPhase? PhaseAt(IReadOnlyList<Edge> edges, double timeSec)
    {
        var phase = edges[0].Phase;
        foreach (var edge in edges)
        {
            if (edge.TimeSec > timeSec + TimeEpsilon)
            {
                break;
            }

            phase = edge.Phase;
        }

        return phase;
    }

    private static int IndexOfBoundary(IReadOnlyList<double> times, double timeSec)
    {
        for (var i = 0; i < times.Count; i++)
        {
            if (Math.Abs(times[i] - timeSec) <= TimeEpsilon)
            {
                return i;
            }
        }

        return -1;
    }

    private static double[] TimesNear(IEnumerable<double> times, double centerSec, double windowSec) =>
        times.Where(t => Math.Abs(t - centerSec) <= windowSec + TimeEpsilon).ToArray();

    private static double MaxError(IReadOnlyList<double> boundaries, IReadOnlyList<double> errors, double fromSec, double toSec)
    {
        var max = 0.0;
        for (var i = 0; i < boundaries.Count; i++)
        {
            if (boundaries[i] >= fromSec && boundaries[i] <= toSec)
            {
                max = Math.Max(max, errors[i]);
            }
        }

        return max;
    }

    private static Edge EdgeOf(IReadOnlyList<Edge> edges, ManeuverPhase? phase) => Assert.Single(edges, e => e.Phase == phase);

    /// <summary>Событие случается не более одного раза и ровно на границе перехода; переход без события допустим.</summary>
    private static void AssertEventOnEdge(IReadOnlyList<SimEvent> events, SimEventKind kind, Edge edge)
    {
        var ofKind = events.Where(e => e.Kind == kind).ToList();
        Assert.True(ofKind.Count <= 1, $"Событие {kind} случилось {ofKind.Count} раз.");
        foreach (var simEvent in ofKind)
        {
            Assert.True(edge.Maneuver is not null, $"Событие {kind} на {simEvent.GameTimeSec:R} без перехода, на котором оно случается.");
            AssertClose(edge.TimeSec, simEvent.GameTimeSec, $"Событие {kind} не на границе перехода {edge.PhaseName}");
        }
    }

    /// <summary>Последовательность фаз переходов (null — маневра нет) совпадает с ожидаемой.</summary>
    private static void AssertPhases(IReadOnlyList<Edge> edges, params ManeuverPhase?[] expected) =>
        Assert.True(
            expected.SequenceEqual(edges.Select(e => e.Phase)),
            $"Фазы [{string.Join(", ", edges.Select(e => e.PhaseName))}] вместо "
            + $"[{string.Join(", ", expected.Select(p => p?.ToString() ?? NoManeuverPhaseName))}].");

    private static SimEvent SingleEvent(IReadOnlyList<SimEvent> events, SimEventKind kind) => Assert.Single(events, e => e.Kind == kind);

    private static double ParseDouble(Regex regex, string? message)
    {
        Assert.True(message is not null, "Событие без текста.");
        var match = regex.Match(message!);
        Assert.True(match.Success, $"«{message}» не содержит числа по образцу {regex}.");
        return double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    private static void AssertClose(double expected, double actual, string message)
    {
        Assert.True(
            Math.Abs(expected - actual) <= TimeEpsilon,
            $"{message}: ожидалось {expected:R}, получено {actual:R} (разница {actual - expected:R}).");
    }

    private static void AssertNear(double[] expected, double[] actual, string message)
    {
        Assert.True(
            expected.Length == actual.Length,
            $"{message}: ожидалось {expected.Length} значений, получено {actual.Length} "
            + $"[{string.Join(", ", actual.Select(t => t.ToString("R", CultureInfo.InvariantCulture)))}].");
        for (var i = 0; i < expected.Length; i++)
        {
            AssertClose(expected[i], actual[i], $"{message} №{i}");
        }
    }

    private static void AssertNodeAt(double[] nodeTimes, double timeSec, string what)
    {
        Assert.True(IndexOfBoundary(nodeTimes, timeSec) >= 0, $"{what} {timeSec:R} не стало узлом прогноза.");
    }

    /// <summary>Все шаги от <paramref name="fromSec"/> до <paramref name="toSec"/> — квант отношения.</summary>
    private static void AssertQuantumSteps(IReadOnlyList<double> boundaries, double fromSec, double toSec)
    {
        var first = IndexOfBoundary(boundaries, fromSec);
        var last = IndexOfBoundary(boundaries, toSec);
        Assert.True(first >= 0, $"Начало {fromSec:R} не стало границей.");
        Assert.True(last > first, $"Конец {toSec:R} не стал границей позже начала.");
        for (var i = first; i < last; i++)
        {
            Assert.True(
                Math.Abs(boundaries[i + 1] - boundaries[i] - AttitudeQuantumSec) <= StepToleranceSec,
                $"Шаг {boundaries[i]:R} → {boundaries[i + 1]:R} не равен кванту.");
        }
    }
}
