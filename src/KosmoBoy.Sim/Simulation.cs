using System.Text.Json.Nodes;

namespace KosmoBoy.Sim;

/// <summary>
/// Корабль стороны в мире: разобранная загрузка и её модель. Определение и модель неизменны,
/// меняется только состояние.
/// </summary>
internal sealed class ShipRuntime
{
    public required SideId Side { get; init; }

    public required ShipDefinition Definition { get; init; }

    public required ShipModel Model { get; init; }
}

/// <summary>Приказ в очереди командного слоя с вычисленным моментом применения.</summary>
/// <param name="Planned">
/// Маневр уже спланирован при приёме приказа. У приказа без времени, поданного между границами,
/// маневр планируется только в момент применения: до этого мир не меняется.
/// </param>
internal sealed record PendingOrder(
    Order Order,
    ShipCommand Command,
    double DueTimeSec,
    long Sequence,
    bool Planned);

/// <summary>Событие, родившееся внутри шага мира.</summary>
internal readonly record struct WorldEvent(SideId Side, double TimeSec, SimEventKind Kind, string Message);

/// <summary>
/// Описание линии прогноза корабля (тикет 110): единый источник якорного состояния, тела
/// сближения и ключа пересборки для всех шести точек входа — трёх синхронных
/// (<c>PredictShip</c>, <c>PredictShipBallistic</c>, <c>PredictShipNodePreview</c>) и трёх
/// снимающих фоновое задание (<c>CaptureShipForecastJob</c>, <c>CaptureBallisticShipForecastJob</c>,
/// <c>CaptureNodePreviewShipForecastJob</c>). Три вида линии: расчётная — состояние корабля
/// как есть и поиск сближений; баллистическая — состояние без отложенных приказов и без тела
/// сближения; предпросмотр узла — состояние без приказов с виртуальным маневром узла
/// и ключ пересборки (правка параметров узла пересобирает кэш без смены поколения).
/// </summary>
internal sealed record ShipForecastLine(
    SideId Side,
    string? ApproachBodyId,
    bool Ballistic,
    ShipManeuver? PreviewManeuver,
    string? RebuildKey)
{
    /// <summary>Якорное состояние линии из показанного состояния корабля: расчётная берёт
    /// его как есть, баллистическая и предпросмотр — без отложенных приказов, предпросмотр
    /// ещё и с инжектированным виртуальным маневром узла.</summary>
    public ShipState AnchorState(ShipState displayedState) =>
        PreviewManeuver is not null
            ? ShipForecastBuilder.StripPlannedOrders(displayedState) with { Maneuver = PreviewManeuver }
            : Ballistic
                ? ShipForecastBuilder.StripPlannedOrders(displayedState)
                : displayedState;

    /// <summary>Тело сближения линии: события сближений — атрибут только расчётной линии,
    /// у баллистики и предпросмотра нет запланированной траектории сближения.</summary>
    public EventBody? ForecastApproach(EventBody? approachBody) =>
        Ballistic || PreviewManeuver is not null ? null : approachBody;
}

/// <summary>Результат шага мира: состояния и события.</summary>
internal readonly record struct WorldStep(
    ProbeState? Probe,
    ShipState[] Ships,
    List<DecoyState> Decoys,
    IReadOnlyList<WorldEvent> Events,
    bool ResourceExhausted);

/// <summary>Итог полного шага: продолжать, исчерпан ресурс или произошло столкновение (тикет 66).</summary>
internal enum CommitOutcome
{
    None,
    Resource,
    Collision,
}

/// <summary>
/// Единственный фасад симуляции: его интерфейс и есть граница мира.
/// Интерфейс, консоль, тесты, ИИ и скрипты — равноправные клиенты этого класса;
/// другого способа прочитать мир или изменить его нет.
///
/// Мир — данные: карта системы, эфемериды, суммарное поле с гашением, симплектический интегратор,
/// шаг от состояния мира, события, предрасчёт траектории и корабли из загрузок. Корабль считается
/// по массе: маршевое топливо, RCS-топливо и боеприпасы раздельны, баки расходуются по порядку
/// и сбрасываются, тяга входит внешней силой.
///
/// Мир меняется только приказами. Приказ со временем — точное событие: шаг дробится под него.
/// Приказ без времени применяется на ближайшей границе шага. Конфликт одного вида решает последний
/// поданный приказ; копящиеся приказы (сброс баков, ловушки, будильники) исполняются все.
///
/// Шаг симуляции не зависит ни от множителя ускорения, ни от того, как часто клиент спрашивает
/// состояние. Полные шаги сдвигают состояние на границе шага; состояние на запрошенное время
/// получается одним частичным шагом от этой границы и при следующем вызове пересчитывается.
/// </summary>
public sealed class Simulation
{
    /// <summary>
    /// Допуск сравнения игровых моментов. Виден сборке (<see cref="ShipForecastProducer"/>):
    /// фоновый расчёт делит то же правило среза кэша по горизонту, что и PredictShip.
    /// </summary>
    internal const double TimeEpsilonValue = 1e-9;

    private const double TimeEpsilon = TimeEpsilonValue;

    /// <summary>
    /// Допуск времени столкновения, с (тикет 66): тот же, что у событийных функций тикета 17 —
    /// деление пополам сжимает интервал пересечения радиуса тела до этой величины.
    /// </summary>
    private const double CollisionTimeToleranceSec = 0.1;

    private readonly WorldDefinition _world;
    private readonly StarSystemDefinition _system;
    private readonly IEphemeris _ephemeris;
    private readonly GravityField _field;
    private readonly StepRule _stepRule;
    private readonly ForecastBuilder _forecastBuilder;
    private readonly BodyCatalog _bodyCatalog;
    private readonly ShipForecastBuilder _shipForecastBuilder;
    private readonly SensorSystem _sensors;
    private readonly SimulationConfig _config;
    private readonly double _ephemerisOffsetSec;
    private readonly ulong _seed;
    private readonly SideId[] _sides;
    private readonly HashSet<SideId> _knownSides;
    private readonly ShipRuntime[] _shipRuntimes;
    private readonly int[] _shipIndexBySide;
    private readonly string[] _shipFingerprints;
    private readonly WorldHistory _history;
    private readonly List<PendingOrder> _pendingOrders = [];
    private readonly List<SimEvent> _timeline = [];
    private long _nextOrderSequence;
    private int _returnedEventCount;
    private Prediction? _prediction;
    private readonly Dictionary<(SideId Side, string? ApproachBodyId, bool Ballistic, bool NodePreview), ShipForecastCache> _shipForecastCaches = [];
    private int _stateRevision;
    private int _nextDecoyId = DecoySystem.FirstDecoyId;

    private double _gameTimeSec;
    private ProbeState? _probe;
    private ShipState[] _shipStates;
    private List<DecoyState> _decoys = [];
    private double _stepBoundaryTimeSec;

    // Датчик диагностического логирования (тикет 72): число внутренних шагов последнего
    // вызова AdvanceTo. На расчёт не влияет, в хеш состояния не входит.
    private int _advanceStepCount;
    private ProbeState? _stepBoundaryProbe;
    private ShipState[] _stepBoundaryShipStates;
    private List<DecoyState> _stepBoundaryDecoys = [];
    private bool _detectionPending;

    // [t74-stall] Телеметрия зависания кадра (тикет 74): снимок внутреннего состояния цикла
    // продвижения, который вахта интерфейса (GameView) читает из фонового потока, пока
    // UI-поток сидит внутри одного вызова AdvanceTo. Записывается на каждой итерации
    // AdvanceToTarget; записи копеечные, на расчёт не влияют, в хеш состояния не входят.
    private long _stallIterations;
    public long StallIterations => System.Threading.Volatile.Read(ref _stallIterations);
    public double StallBoundarySec;      // граница шага
    public double StallGoalSec;          // цель кадра
    public double StallEventSec;         // NextInternalEventTime()
    public double StallStopSec;          // min(goal, event)
    public double StallStepSec;          // ChooseStepSec()
    public int StallPhase;               // фаза маневра с маневром: 0 нет, 1 Waiting, 2 Turning, 3 Holding, 4 Burning, 5 Completed
    public double StallOmega;            // угловая скорость корабля, рад/с
    public double StallAngle;            // угол корпуса, рад
    public double StallDirection;        // направление маневра, рад
    public double StallDvRemainingMS;    // остаток Δv маневра
    public double StallRcsKg;            // запас RCS
    public double StallTurnStartSec;     // TurnStartTimeSec маневра
    public double StallBurnStartSec;     // StartTimeSec маневра
    public double StallTimeToTargetSec;  // отсечка по Δv (фаза Burning)
    public double StallTimeToFuelSec;    // отсечка по топливу (фаза Burning)
    public double StallOrderDueSec;      // ближайший отложенный приказ
    public double StallDecoyExpireSec;   // ближайший срок приманки
    public int StallRoundKind;           // 0 — запись внешнего цикла, 1 — внутреннего
    public long StallCommitCount;        // сколько CommitStep сделал текущий вызов AdvanceTo
    public long StallOuterRounds;        // внешний цикл: раунды без коммита в текущем вызове
    public double StallLastCommitSec;    // последний размер коммита в текущем вызове
    public int StallVersion;             // чётная = запись завершена (seqlock для вахты)

    // Задел тикета 42: установка значения убрана вместе с лимитом времени сценария;
    // путь боевого конца (BattleEnded, «Бой окончен» в снимке и отчёте) сохранён для будущих тикетов.
    #pragma warning disable CS0649
    private bool _ended;
    #pragma warning restore CS0649
    private readonly int[] _trajectoryGenerations;

    private Simulation(WorldDefinition world, SimulationConfig config, ulong seed)
    {
        _world = world;
        _system = world.StarSystem!;
        _config = config;
        _seed = seed;
        _ephemerisOffsetSec = world.EphemerisOffsetSecFor(_system);
        _ephemeris = _system.CreateEphemeris();
        _field = new GravityField(_system, _ephemeris, _ephemerisOffsetSec, config.AccelerationBudgetMPerS2);
        _stepRule = new StepRule(
            _system,
            _ephemeris,
            _ephemerisOffsetSec,
            config.Kappa,
            config.MaxStepSec,
            config.MinimumStepSec);
        _bodyCatalog = new BodyCatalog(_system, _ephemeris, _ephemerisOffsetSec);
        _forecastBuilder = new ForecastBuilder(_stepRule, _field, _bodyCatalog.StateAt, config);
        _shipForecastBuilder = new ShipForecastBuilder(
            _stepRule,
            _field,
            _bodyCatalog,
            config);

        _sides = new SideId[world.Sides.Count];
        for (var index = 0; index < world.Sides.Count; index++)
        {
            _sides[index] = new SideId(world.Sides[index].Id);
        }

        _knownSides = [.. _sides];

        _shipIndexBySide = Enumerable.Repeat(-1, _sides.Length).ToArray();
        var runtimes = new List<ShipRuntime>();
        var shipStates = new List<ShipState>();
        for (var index = 0; index < world.Sides.Count; index++)
        {
            var side = world.Sides[index];
            if (side.ShipId is not { } shipId)
            {
                continue;
            }

            var definition = world.Ships[shipId];
            var model = new ShipModel(definition, config.AttitudeInertiaDivisor);
            var start = side.Start!;
            var motion = start.Resolve(
                _system,
                _ephemeris,
                _ephemerisOffsetSec,
                $"стартового состояния стороны «{side.Id}» (start)");

            _shipIndexBySide[index] = runtimes.Count;
            runtimes.Add(new ShipRuntime
            {
                Side = _sides[index],
                Definition = definition,
                Model = model,
            });
            shipStates.Add(model.CreateInitialState(_sides[index], motion, start.AngleRad));
        }

        _shipRuntimes = [.. runtimes];
        _shipFingerprints = _shipRuntimes.Select(runtime => runtime.Definition.Fingerprint).ToArray();
        _shipStates = [.. shipStates];
        _stepBoundaryShipStates = (ShipState[])_shipStates.Clone();
        _trajectoryGenerations = new int[_sides.Length];

        _sensors = new SensorSystem(
            _shipRuntimes.Select(runtime => runtime.Model).ToArray(),
            _shipRuntimes.Select(runtime => runtime.Side).ToArray(),
            config,
            _system.Star.EffectiveLuminosityW,
            _field);
        _history = new WorldHistory(config.LightDelayBufferNodes);
        RecordHistory(_stepBoundaryTimeSec);

        if (world.Probe is { } probeDefinition)
        {
            _probe = probeDefinition.Resolve(_system, _ephemeris, _ephemerisOffsetSec, "пробного тела (probe)");
            _stepBoundaryProbe = _probe;
        }
    }

    /// <summary>Создать мир по сценарию и зерну случайности с параметрами расчёта по умолчанию.</summary>
    public static Simulation Create(WorldDefinition world, ulong seed) =>
        Create(world, seed, SimulationConfig.Default);

    /// <summary>Создать мир по сценарию, зерну и явным параметрам расчёта (эталонные прогоны, замеры).</summary>
    public static Simulation Create(WorldDefinition world, ulong seed, SimulationConfig config)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(config);

        config.Validate();
        world.ValidateForSimulation();

        var simulation = new Simulation(world, config, seed);
        simulation.Emit(SimEventKind.BattleStarted, side: null, orderKind: null, message: null);
        return simulation;
    }

    public double GameTimeSec => _gameTimeSec;

    /// <summary>Каталог тел карты (тикет 124) — для тестов ядра; мир через него только читается.</summary>
    internal BodyCatalog Catalog => _bodyCatalog;

    // Хост программ борткомпьютера (тикет 31). Ленивый: мир без программ не платит за скрипты
    // и не требует установленного интерпретатора. Сам хост в снимке мира не хранится —
    // программы перезагружает клиент, состояние мира меняется только приказами.
    private ScriptHost? _scriptHost;

    /// <summary>
    /// Загрузить программу борткомпьютера (тикет 31): модуль Python с хуками on_start и on_event.
    /// Вызывать на границе шага (мир фиксируется к текущему моменту); после загрузки вызывается
    /// on_start. libraryDirectory — путь к каталогу библиотек программ (scripts/lib, тикет 88);
    /// null — программы обходятся без библиотеки. Программы равноправны с другими клиентами: мир
    /// читают только через Observe, меняют только через Submit. Требует инициализированного
    /// <see cref="ScriptRuntime"/>.
    /// </summary>
    public ScriptAttachment AttachScript(SideId side, ScriptSource source, string? libraryDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        EnsureAtBoundary();
        if (!ScriptRuntime.Available)
        {
            // Без интерпретатора подсистема скриптов отключается с сообщением,
            // остальная игра работает (тикет 31, T16).
            return new ScriptAttachment
            {
                Error = ScriptRuntime.UnavailableReason
                        ?? "Подсистема скриптов отключена: интерпретатор не инициализирован.",
            };
        }

        _scriptHost ??= new ScriptHost(this, _config);
        return _scriptHost.Attach(side, source, libraryDirectory);
    }

    /// <summary>Хост программ для тестов и отладочных клиентов; null — программ нет.</summary>
    internal ScriptHost? ScriptHostInstance => _scriptHost;

    /// <summary>Программы борткомпьютеров этого мира и их состояние.</summary>
    public IReadOnlyList<ScriptProgramInfo> ScriptPrograms =>
        _scriptHost?.Programs ?? [];

    /// <summary>Объявленное состояние расписаний программ: будильники и тики (тикет 88).</summary>
    public IReadOnlyList<ScriptProgramScheduleSnapshot> ScriptSchedules =>
        _scriptHost?.ScheduleSnapshot() ?? [];

    /// <summary>
    /// Множитель ускорения времени для прореживания тиков программ (тикет 88): клиент ставит
    /// эффективный множитель своего темпа перед каждым продвижением, ядро по нему удлиняет
    /// эффективный период тиков (ScriptTicks.EffectivePeriodSec). Значения ниже 1 и нечисловые
    /// трактуются как 1.
    /// </summary>
    public double ScriptTickWarpMultiplier { get; set; } = 1.0;

    /// <summary>Журнал программ, накопившийся после прошлого вызова; сам журнал не стирается.</summary>
    public IReadOnlyList<ScriptLogEntry> DrainScriptLog() =>
        _scriptHost?.DrainLog() ?? [];

    /// <summary>
    /// Вызвать хуки программ на границе шага: события мира с прошлой границы превращаются
    /// в вызовы on_event, срабатывают будильники и тики (тикет 88), ответы (приказы)
    /// применяются на этой же границе. Истина — сработал будильник.
    /// </summary>
    private bool RunScriptHooks() =>
        _scriptHost is { } host && host.RunBoundaryHooks(_timeline);

    /// <summary>
    /// Запись в журнал боя от подсистемы скриптов (тикет 88): сработавший будильник
    /// или отклонённая заявка расписания. Журнал — источник причины остановки.
    /// </summary>
    internal void EmitScriptEvent(SimEventKind kind, SideId? side, OrderKind? orderKind, string message) =>
        Emit(kind, side, orderKind, message);

    /// <summary>
    /// Проиграть мир до указанного игрового времени. Шаг выбирает движок, клиент задаёт цель.
    /// Досрочный возврат означает остановку: пришло время приказа, кончился ресурс или окончился бой.
    /// Повторный вызов продолжает к той же цели.
    /// </summary>
    public AdvanceResult AdvanceTo(double gameTimeSec)
    {
        if (!double.IsFinite(gameTimeSec))
        {
            throw new ArgumentOutOfRangeException(nameof(gameTimeSec), gameTimeSec, "Игровое время должно быть конечным числом.");
        }

        if (gameTimeSec < _gameTimeSec)
        {
            throw new ArgumentOutOfRangeException(nameof(gameTimeSec), gameTimeSec, "Игровое время не откатывается назад.");
        }

        if (_ended)
        {
            return new AdvanceResult(_gameTimeSec, AdvanceStop.BattleEnded, 0);
        }

        // Датчик логирования (тикет 72): сколько внутренних шагов съел этот вызов.
        _advanceStepCount = 0;
        var stop = AdvanceToTarget(gameTimeSec);
        if (stop is { } reason)
        {
            return new AdvanceResult(_gameTimeSec, reason, _advanceStepCount);
        }

        return new AdvanceResult(_gameTimeSec, AdvanceStop.ReachedTarget, _advanceStepCount);
    }

    /// <summary>
    /// Единственный способ изменить мир: приказ, отданный данными. Приказ со временем — точное
    /// событие, приказ без времени — на ближайшей границе шага. Мир меняет только принятый приказ;
    /// отклонённый оставляет след в журнале и не меняет ни состояния, ни очереди.
    /// </summary>
    public void Submit(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (!_knownSides.Contains(order.Side))
        {
            Emit(
                SimEventKind.OrderRejected,
                order.Side,
                order.Kind,
                $"Сторона «{order.Side}» не участвует в сценарии: приказ отклонён.");
            return;
        }

        if (order.AtGameTimeSec is { } atGameTime && !double.IsFinite(atGameTime))
        {
            Emit(SimEventKind.OrderRejected, order.Side, order.Kind, "Некорректное время приказа: приказ отклонён.");
            return;
        }

        if (order.AtGameTimeSec is { } pastTime && pastTime < _gameTimeSec)
        {
            Emit(SimEventKind.OrderRejected, order.Side, order.Kind, "Время приказа уже прошло: приказ отклонён.");
            return;
        }

        if (_ended)
        {
            Emit(SimEventKind.OrderRejected, order.Side, order.Kind, "Бой окончен: приказ отклонён.");
            return;
        }

        if (!TryGetShipIndex(order.Side, out var shipIndex))
        {
            Emit(
                SimEventKind.OrderRejected,
                order.Side,
                order.Kind,
                $"Приказ «{DataNames.Of(order.Kind)}»: у стороны «{order.Side}» нет корабля, мир не изменён.");
            return;
        }

        if (_shipStates[shipIndex].Destroyed)
        {
            Emit(
                SimEventKind.OrderRejected,
                order.Side,
                order.Kind,
                $"Приказ «{DataNames.Of(order.Kind)}»: корабль стороны «{order.Side}» уничтожен, мир не изменён.");
            return;
        }

        var requiresPlanning = order.Kind is OrderKind.Burn or OrderKind.Attitude;
        var isManualOrder = order.Kind is OrderKind.Rotate or OrderKind.SetThrottle
            or OrderKind.EngineToggle or OrderKind.RcsToggle or OrderKind.CancelManeuver;
        if (isManualOrder)
        {
            // Ручное управление обязано отзываться мгновенно: мир фиксируется на границе шага,
            // чтобы приказ не ждал конца планового шага (в транзите шаг может длиться часы).
            EnsureAtBoundary();
        }

        var atBoundary = Math.Abs(_gameTimeSec - _stepBoundaryTimeSec) <= TimeEpsilon;
        var timed = order.AtGameTimeSec is not null;
        var model = _shipRuntimes[shipIndex].Model;
        var parseState = atBoundary ? _stepBoundaryShipStates[shipIndex] : _shipStates[shipIndex];

        // Отклонённый приказ не меняет мир: разбор идёт до фиксации момента и до очереди.
        if (!OrderParser.TryParse(
                order, model, parseState, out var command, out var error,
                frameBodyExists: id => _bodyCatalog.Find(id) is not null))
        {
            Emit(SimEventKind.OrderRejected, order.Side, order.Kind, error);
            return;
        }

        var applyNow = false;
        var planNow = false;
        var immediateMidStep = false;
        var dueTimeSec = _gameTimeSec;

        if (timed)
        {
            // Приказ со временем — точное событие: мир фиксируется на текущем моменте,
            // чтобы автопилот мог начать разворот заранее, до времени прожига.
            EnsureAtBoundary();
            dueTimeSec = order.AtGameTimeSec!.Value;
            applyNow = Math.Abs(dueTimeSec - _gameTimeSec) <= TimeEpsilon;
            planNow = requiresPlanning && !applyNow;
        }
        else if (atBoundary)
        {
            dueTimeSec = _gameTimeSec;
            applyNow = true;
            planNow = requiresPlanning;
        }
        else
        {
            // Без времени приказ применяется на ближайшей границе шага: это либо конец
            // очередного полного шага, либо более раннее внутреннее событие — начало разворота,
            // отсечка или другой приказ. Мир при этом не откатывается к моменту подачи.
            dueTimeSec = Math.Min(_stepBoundaryTimeSec + ChooseStepSec(), NextInternalEventTime());
            planNow = false;
            immediateMidStep = true;
        }

        var replaced = false;
        if (!OrderParser.Accumulates(order.Kind))
        {
            for (var index = _pendingOrders.Count - 1; index >= 0; index--)
            {
                var pending = _pendingOrders[index];
                if (pending.Order.Side == order.Side && Conflicts(order.Kind, pending.Order.Kind))
                {
                    _pendingOrders.RemoveAt(index);
                    replaced = true;
                }
            }
        }

        var planManeuverNow = requiresPlanning && (planNow || applyNow);
        if (requiresPlanning && !planManeuverNow && _stepBoundaryShipStates[shipIndex].Maneuver is not null)
        {
            // Приказ без времени между границами: прежний маневр должен остановиться сейчас,
            // а не действовать от старой границы, пока новый приказ ждёт своей границы.
            EnsureAtBoundary();
            _stepBoundaryShipStates[shipIndex] = _stepBoundaryShipStates[shipIndex] with { Maneuver = null };
            replaced = true;

            // Хвост без прежнего маневра недействителен от границы; с границы же начнётся
            // новый хвост, когда приказ дойдёт до применения.
            InvalidateShipForecast(shipIndex, _stepBoundaryTimeSec, _stepBoundaryShipStates[shipIndex], null);

            if (immediateMidStep)
            {
                dueTimeSec = Math.Min(_stepBoundaryTimeSec + ChooseStepSec(), NextInternalEventTime());
            }
        }

        if (planManeuverNow)
        {
            var canceledManeuver = _stepBoundaryShipStates[shipIndex].Maneuver is not null;
            _stepBoundaryShipStates[shipIndex] = _stepBoundaryShipStates[shipIndex] with { Maneuver = null };
            replaced |= canceledManeuver;

            var maneuver = BuildManeuver(
                shipIndex,
                command,
                dueTimeSec,
                _stepBoundaryShipStates[shipIndex],
                isImmediate: !timed);
            _stepBoundaryShipStates[shipIndex] = ApplyManeuverAtBoundary(shipIndex, maneuver);

            if (canceledManeuver || maneuver.TurnStartTimeSec <= _stepBoundaryTimeSec + TimeEpsilon)
            {
                // Рестарт на границе шага: прежний маневр отменён или разворот начинается
                // прямо сейчас — хвост от границы недействителен.
                InvalidateShipForecast(
                    shipIndex,
                    _stepBoundaryTimeSec,
                    _stepBoundaryShipStates[shipIndex],
                    null);
            }
            else
            {
                // Приказ со временем без прежнего маневра: берег от границы до начала разворота
                // инертен (Waiting-фаза не интегрирует), хвост срезается от начала разворота.
                InvalidateShipForecast(shipIndex, maneuver.TurnStartTimeSec, null, maneuver);
            }
        }

        if (replaced)
        {
            Emit(
                SimEventKind.OrderReplaced,
                order.Side,
                order.Kind,
                $"Приказ «{DataNames.Of(order.Kind)}» заменил прежний приказ: побеждает последний поданный.");
        }

        var pendingOrder = new PendingOrder(order, command, dueTimeSec, ++_nextOrderSequence, Planned: planManeuverNow);
        if (applyNow)
        {
            ApplyPendingOrder(shipIndex, pendingOrder);
        }
        else
        {
            _pendingOrders.Add(pendingOrder);
        }

        if (Math.Abs(_gameTimeSec - _stepBoundaryTimeSec) <= TimeEpsilon)
        {
            SyncDisplayToBoundary();
        }

        OnStateChanged();
    }

    /// <summary>Сенсорная картина стороны. Истинных положений чужих объектов здесь нет.</summary>
    public Observation Observe(SideId side)
    {
        if (!_knownSides.Contains(side))
        {
            throw new ArgumentException($"Сторона «{side}» не участвует в сценарии.", nameof(side));
        }

        var hasShip = TryGetShipIndex(side, out var shipIndex);

        return new Observation
        {
            Side = side,
            GameTimeSec = _gameTimeSec,
            OwnShip = hasShip
                ? BuildShipSnapshot(_shipRuntimes[shipIndex], _shipStates[shipIndex])
                : null,
            Bodies = Array.AsReadOnly(BuildBodies()),
            Sensors = hasShip
                ? _sensors.Snapshot(
                    shipIndex,
                    _gameTimeSec,
                    BuildSensorObjects(_shipStates, _decoys),
                    modelView: false)
                : new SensorSnapshot
                {
                    Side = side,
                    HasSensorModule = false,
                    RadarActive = false,
                    EcmMode = EcmMode.Off,
                    Tracks = Array.Empty<TrackSnapshot>(),
                },
        };
    }

    /// <summary>Истинное состояние мира: сохранение, тесты, отладочный слой показа.</summary>
    public WorldSnapshot Snapshot()
    {
        var stepSec = ChooseStepSec();
        var stateHash = ComputeStateHash(stepSec);

        return new WorldSnapshot
        {
            FormatVersion = WorldSnapshot.CurrentFormatVersion,
            GameTimeSec = _gameTimeSec,
            Seed = _seed,
            ScenarioId = _world.Id,
            ScenarioFingerprint = _world.Fingerprint,
            SystemId = _system.Id,
            SystemFingerprint = _system.Fingerprint,
            Sides = Array.AsReadOnly(_sides),
            TrajectoryGenerations = Array.AsReadOnly((int[])_trajectoryGenerations.Clone()),
            Probe = _probe,
            Ships = BuildShipSnapshots(),
            Decoys = BuildDecoySnapshots(),
            Sensors = BuildSensorSnapshots(),
            History = BuildHistorySnapshots(),
            StepBoundaryGameTimeSec = _stepBoundaryTimeSec,
            StepBoundaryProbe = _stepBoundaryProbe,
            StepBoundaryShips = Array.AsReadOnly((ShipState[])_stepBoundaryShipStates.Clone()),
            StepBoundaryDecoys = BuildDecoySnapshots(_stepBoundaryDecoys),
            PendingOrders = BuildPendingOrderSnapshots(),
            Scripts = _scriptHost?.ScheduleSnapshot() ?? [],
            StepSec = stepSec,
            Bodies = Array.AsReadOnly(BuildBodies()),
            Ended = _ended,
            StateHash = stateHash,
        };
    }

    /// <summary>
    /// Предрасчёт траектории от текущего момента на горизонт. Узлы считаются тем же интегратором
    /// и с тем же правилом шага, что и мир; события на этом прогнозе не ищутся.
    /// Горизонт может быть больше, чем игра считает за раз: тогда прогноз вернётся обрезанным
    /// по пределу шагов и сам об этом сообщит.
    /// </summary>
    public Prediction Predict(double horizonSec) => PredictCore(horizonSec, approachBodyId: null);

    /// <summary>
    /// Предрасчёт с поиском минимальных сближений с телом карты. Тело называется явно, пока у мира
    /// нет ни треков, ни целей: с сенсорной картиной милестоуна 4 фильтр событий станет её частью.
    /// </summary>
    public Prediction Predict(double horizonSec, string approachBodyId)
    {
        ArgumentNullException.ThrowIfNull(approachBodyId);

        return PredictCore(horizonSec, approachBodyId);
    }

    /// <summary>
    /// Прогноз траектории своего корабля на горизонт. В отличие от прогноза пробного тела он
    /// учитывает уже запланированный маневр: разворот, тягу, расход топлива и отсечку.
    /// Прогноз скользящий: линия каждый раз строится от текущего показанного состояния, а посчитанный
    /// хвост хранится в кэше и доращивается кусочками (тикет 40). Это чтение, а не изменение мира.
    /// Бюджет вызова задаётся шагами (<paramref name="stepBudget"/>) или секундами реального
    /// времени (<paramref name="wallClockBudgetSec"/>): часы для второго подаёт вызывающий
    /// через <paramref name="wallClockSec"/>, потому что ядро своих часов не имеет (тикет 50).
    /// </summary>
    public ShipPrediction PredictShip(
        SideId side,
        double horizonSec,
        int? stepBudget = null,
        double? wallClockBudgetSec = null,
        Func<double>? wallClockSec = null,
        string? frameBodyId = null) =>
        PredictShipCore(
            new ShipForecastLine(side, ApproachBodyId: null, Ballistic: false, PreviewManeuver: null, RebuildKey: null),
            horizonSec,
            stepBudget,
            wallClockBudgetSec,
            wallClockSec,
            frameBodyId: frameBodyId);

    /// <summary>
    /// То же с поиском минимальных сближений с телом карты: панели «Навигация» и «События» берут
    /// отсюда время до минимума и список предсказанных событий. Событийная функция и точность те же,
    /// что у предрасчёта пробного тела (тикет 17), но пробы внутри шага идут динамикой корабля
    /// с уже запланированным маневром.
    /// </summary>
    public ShipPrediction PredictShip(
        SideId side,
        double horizonSec,
        string approachBodyId,
        int? stepBudget = null,
        double? wallClockBudgetSec = null,
        Func<double>? wallClockSec = null,
        string? frameBodyId = null)
    {
        ArgumentNullException.ThrowIfNull(approachBodyId);
        return PredictShipCore(
            new ShipForecastLine(side, approachBodyId, Ballistic: false, PreviewManeuver: null, RebuildKey: null),
            horizonSec,
            stepBudget,
            wallClockBudgetSec,
            wallClockSec,
            frameBodyId: frameBodyId);
    }

    /// <summary>
    /// Баллистическая линия прогноза (тикет 58): интегрирование от текущего состояния корабля
    /// без отложенных приказов — маневров в будущих фазах и команд поворота/автогашения.
    /// Идущий прожиг (фаза Burning и ручной двигатель) — текущая физика, он остаётся.
    /// Тело сближения не задаётся: события сближений — атрибут расчётной линии.
    /// Рамка — <paramref name="frameBodyId"/>, а без него прежним якорным правилом
    /// (доминирующее тело в точке корабля на момент якоря).
    /// </summary>
    public ShipPrediction PredictShipBallistic(
        SideId side,
        double horizonSec,
        int? stepBudget = null,
        double? wallClockBudgetSec = null,
        Func<double>? wallClockSec = null,
        string? frameBodyId = null)
    {
        return PredictShipCore(
            new ShipForecastLine(side, ApproachBodyId: null, Ballistic: true, PreviewManeuver: null, RebuildKey: null),
            horizonSec,
            stepBudget,
            wallClockBudgetSec,
            wallClockSec,
            frameBodyId: frameBodyId);
    }

    /// <summary>
    /// Предпросмотр узла манёвра (тикет 81): линия будущего с инжектированным виртуальным
    /// маневром узла — тем же предрасчётом, что и плановая линия после «в план». Рамка —
    /// <paramref name="frameBodyId"/>, без него прежнее якорное правило. Синхронный вариант
    /// для headless-приёмки; живой вид берёт <see cref="CaptureNodePreviewShipForecastJob"/>.
    /// </summary>
    /// <param name="rebuildKey">Подпись параметров узла: правка узла пересобирает кэш с якоря.</param>
    public ShipPrediction PredictShipNodePreview(
        SideId side,
        double horizonSec,
        ShipManeuver previewManeuver,
        string rebuildKey,
        int? stepBudget = null,
        string? frameBodyId = null)
    {
        return PredictShipCore(
            new ShipForecastLine(side, ApproachBodyId: null, Ballistic: false, previewManeuver, rebuildKey),
            horizonSec,
            stepBudget,
            wallClockBudgetSec: null,
            wallClockSec: null,
            frameBodyId: frameBodyId);
    }

    /// <summary>
    /// Есть ли у корабля стороны отложенные приказы (тикет 58): расчётная линия прогноза
    /// отличается от баллистической только при них, иначе она не рисуется.
    /// </summary>
    public bool HasPlannedOrders(SideId side)
    {
        // У погибшего корабля приказов нет (тикет 67): расчётная линия не рисуется, вызов
        // из кадра рендера не должен бросать исключение — потому без валидации прогноза.
        if (!_knownSides.Contains(side))
        {
            throw new ArgumentException($"Side '{side}' is not part of the scenario.", nameof(side));
        }

        return TryGetShipIndex(side, out var shipIndex)
               && !_shipStates[shipIndex].Destroyed
               && ShipForecastBuilder.HasPlannedOrders(_shipStates[shipIndex]);
    }

    /// <summary>
    /// Единая оценка времени разворота корпуса к цели контура ориентации, с (тикет 119): тот же
    /// план автопилота, что решает <c>ManeuverTransitions.PlanTurn</c>, — её берёт редактор узла
    /// для предупреждения «не успеть» и момента начала доворота в плане и предпросмотре. Цель —
    /// пара «угол, угловая скорость» контура ориентации; состояние корабля и характеристики
    /// (моменты актуаторов, инерция с делителем режима) читаются с борта. Нет момента — +∞;
    /// корпус в мёртвой зоне — 0.
    /// </summary>
    public double EstimateTurnTimeSec(SideId side, double targetAngleRad, double targetAngularVelocityRadPerSec)
    {
        ValidateForecastArguments(side);
        if (!TryGetShipIndex(side, out var shipIndex) || _shipStates[shipIndex].Destroyed)
        {
            return double.PositiveInfinity;
        }

        return ManeuverTransitions.TurnTimeToTarget(
            _shipStates[shipIndex], _shipRuntimes[shipIndex].Model, targetAngleRad, targetAngularVelocityRadPerSec);
    }

    /// <summary>Снять задание на фоновый прогноз корабля (тикет 52): входы прогноза фиксируются разом
    /// на вызывающем потоке (потоке интерфейса), а сам интеграл считается вне кадрового цикла —
    /// задание передаётся <see cref="ShipForecastProducer.Produce"/>. Поведение расчёта то же,
    /// что у <see cref="PredictShip"/>: тот же строитель, то же скольжение и та же сетка шагов.
    /// Горизонт задаётся секундами от текущего момента.
    /// </summary>
    /// <param name="anchorStateHash">Хеш состояния мира на момент снимка: у фонового расчёта нет доступа к миру, якорный хеш ему даёт вызывающий.</param>
    /// <param name="wallClockSec">Источник монотонных секунд реального времени для бюджета продления (тикет 56); null — продление без бюджета.</param>
    /// <param name="frameBodyId">Тело рамки прогноза по уровню вида (тикет 93); null — якорное правило.</param>
    public ShipForecastJob CaptureShipForecastJob(
        SideId side,
        string? approachBodyId,
        double horizonSec,
        string anchorStateHash,
        Func<double>? wallClockSec = null,
        string? frameBodyId = null) =>
        CaptureShipForecastJobCore(
            new ShipForecastLine(side, approachBodyId, Ballistic: false, PreviewManeuver: null, RebuildKey: null),
            horizonSec,
            anchorStateHash,
            wallClockSec,
            frameBodyId);

    /// <summary>
    /// Снять задание на фоновую баллистическую линию прогноза (тикет 58): то же, что
    /// <see cref="CaptureShipForecastJob"/>, но состояние корабля берётся без отложенных
    /// приказов и тело сближения не задаётся. Рамка — <paramref name="frameBodyId"/>, без него
    /// якорное правило.
    /// </summary>
    public ShipForecastJob CaptureBallisticShipForecastJob(
        SideId side,
        double horizonSec,
        string anchorStateHash,
        Func<double>? wallClockSec = null,
        string? frameBodyId = null) =>
        CaptureShipForecastJobCore(
            new ShipForecastLine(side, ApproachBodyId: null, Ballistic: true, PreviewManeuver: null, RebuildKey: null),
            horizonSec,
            anchorStateHash,
            wallClockSec,
            frameBodyId);

    /// <summary>
    /// Снять задание на фоновый предпросмотр узла манёвра (тикет 81): состояние корабля без
    /// отложенных приказов с инжектированным виртуальным маневром узла. Линия предпросмотра
    /// считается тем же предрасчётом, что и обе основные линии, поэтому пунктир до «в план»
    /// и сплошная плановая после — одна и та же дуга. <paramref name="rebuildKey"/> — подпись
    /// параметров узла: их правка пересобирает кэш с якоря.
    /// </summary>
    public ShipForecastJob CaptureNodePreviewShipForecastJob(
        SideId side,
        double horizonSec,
        ShipManeuver previewManeuver,
        string rebuildKey,
        string anchorStateHash,
        Func<double>? wallClockSec = null,
        string? frameBodyId = null,
        int? generation = null) =>
        CaptureShipForecastJobCore(
            new ShipForecastLine(side, ApproachBodyId: null, Ballistic: false, previewManeuver, rebuildKey),
            horizonSec,
            anchorStateHash,
            wallClockSec,
            frameBodyId,
            generation);

    /// <summary>
    /// Единая точка снятия фонового задания (тикет 110): валидация (сторона, горизонт, непустой
    /// хеш якоря, непустой ключ пересборки у предпросмотра, представимость времени) и сборка
    /// ShipForecastJob из одного описания линии <see cref="ShipForecastLine"/>. Бюджет
    /// интерфейсный и в фоне (тикет 56): первый кадр получает префикс линии сразу, а не после
    /// полного прогона на секунды.
    /// </summary>
    private ShipForecastJob CaptureShipForecastJobCore(
        ShipForecastLine line,
        double horizonSec,
        string anchorStateHash,
        Func<double>? wallClockSec,
        string? frameBodyId,
        int? generation = null)
    {
        ValidateForecastArguments(line.Side, horizonSec, nameof(horizonSec));

        if (string.IsNullOrEmpty(anchorStateHash))
        {
            throw new ArgumentException("The anchor state hash cannot be empty.", nameof(anchorStateHash));
        }

        if (line.PreviewManeuver is not null && string.IsNullOrEmpty(line.RebuildKey))
        {
            throw new ArgumentException("The rebuild key cannot be empty.", nameof(line.RebuildKey));
        }

        var horizonEndSec = ForecastHorizonEndSec(line.Side, horizonSec);

        var shipIndex = ShipIndexOf(line.Side);
        return new ShipForecastJob(
            _shipForecastBuilder,
            _shipRuntimes[shipIndex].Model,
            line.ForecastApproach(line.ApproachBodyId is null ? null : _bodyCatalog.Require(line.ApproachBodyId)),
            line.Side,
            line.AnchorState(_shipStates[shipIndex]),
            _gameTimeSec,
            horizonEndSec,
            generation ?? _trajectoryGenerations[SideIndexOf(line.Side)],
            anchorStateHash,
            wallClockBudgetSec: _config.ShipPredictionWallClockBudgetSec,
            wallClockSec: wallClockSec,
            frameBody: frameBodyId is null ? null : _bodyCatalog.Require(frameBodyId),
            rebuildKey: line.RebuildKey);
    }

    /// <summary>
    /// Виртуальный маневр узла для предпросмотра (тикет 81): Burn в фазе Waiting с моментами
    /// доворота и прожига узла. В состояние предпросмотра инжектируется как Maneuver —
    /// предрасчёт исполняет его тем же кодом фазовых переходов, что и настоящий маневр.
    /// </summary>
    public static ShipManeuver BuildNodePreviewManeuver(
        double gameTimeSec,
        double turnStartTimeSec,
        double burnTimeSec,
        NodeBurnPlan plan,
        double throttle = 1,
        string? frameBodyId = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (throttle is not ( > 0) || throttle > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(throttle), throttle, "Node preview throttle must be in (0; 1].");
        }

        return new ShipManeuver
        {
            Kind = ManeuverKind.Burn,
            Preset = plan.IsPreset
                ? (plan.PresetPrograde ? DirectionPreset.Prograde : DirectionPreset.Retrograde)
                : DirectionPreset.Fixed,
            DirectionRad = plan.DirectionRad,
            DeltaVTargetMS = plan.DeltaVMS,
            DeltaVRemainingMS = plan.DeltaVMS,
            Throttle = throttle,
            OrderTimeSec = gameTimeSec,
            HasDeadline = true,
            TurnStartTimeSec = turnStartTimeSec,
            StartTimeSec = burnTimeSec,
            Phase = ManeuverPhase.Waiting,
            FrameBodyId = frameBodyId,
        };
    }

    /// <summary>
    /// Система отсчёта узла манёвра (тикет 81): состояние корабля в точке узла относительно
    /// тела отсчёта на момент узла, параметры тела. Чтение для борткомпьютера карты:
    /// компоненты Δv узла задаются относительно скорости у тела, как пресеты приказов.
    /// Положение и скорость корабля в точке узла даёт вызывающий — интерполяцией узлов
    /// предрасчёта, у фасада будущего состояния нет. Тело отсчёта задаёт вызывающий
    /// (тикет 137: тело рамки баллистической линии); null или неизвестный идентификатор —
    /// доминирующее тело в точке, как раньше.
    /// </summary>
    public NodeFrameInfo ResolveNodeFrame(
        SideId side,
        Vec2 shipPositionAtNodeM,
        Vec2 shipVelocityAtNodeMS,
        double nodeGameTimeSec,
        string? frameBodyId = null)
    {
        ValidateForecastArguments(side);
        if (frameBodyId is { } id && _bodyCatalog.Find(id) is { } body)
        {
            var bodyState = _bodyCatalog.StateAt(body, nodeGameTimeSec);
            return new NodeFrameInfo
            {
                BodyId = body.Id,
                BodyName = body.Name,
                BodyRadiusM = _bodyCatalog.RadiusM(body),
                RelativePositionM = shipPositionAtNodeM - bodyState.PositionM,
                RelativeVelocityMS = shipVelocityAtNodeMS - bodyState.VelocityMS,
                GravitationalParameterM3PerS2 = _bodyCatalog.GravitationalParameter(body),
            };
        }

        var found = _bodyCatalog.DominantBodyAt(shipPositionAtNodeM, nodeGameTimeSec);
        var bodyRadiusM = _bodyCatalog.RadiusM(new EventBody(found.Id, found.Name, found.EphemerisIndex));
        return new NodeFrameInfo
        {
            BodyId = found.Id,
            BodyName = found.Name,
            BodyRadiusM = bodyRadiusM,
            RelativePositionM = shipPositionAtNodeM - found.State.PositionM,
            RelativeVelocityMS = shipVelocityAtNodeMS - found.State.VelocityMS,
            GravitationalParameterM3PerS2 = found.GravitationalParameter,
        };
    }

    /// <summary>
    /// Решить план узла манёвра целиком (тикет 133): по баллистической линии стороны, текущему
    /// игровому времени (время снимка) и моменту с компонентами Δv узла ядро выдаёт готовый
    /// план — рамку узла (тело рамки линии, тикет 137; без тела — доминирующее тело в точке,
    /// как в <see cref="ResolveNodeFrame"/>),
    /// мировой вектор Δv, импульсную орбиту после узла с телом этой орбиты (тикет 140),
    /// оценку разворота и план приказов.
    /// Раньше эту сборку делало окно (<c>GameView.Node.BuildNodeContext</c>); правило «что
    /// такое план узла» теперь записано в ядре один раз. Узел позади якоря линии — берётся
    /// состояние якоря (маркер остаётся на карте до отсечки, тикет 81). Момент вне линии или
    /// нет доминирующего тела — null; нулевая Δv — план приказов null, остальное считается.
    /// Зажим «доворот не раньше, чем через 1 с» живёт только здесь.
    /// </summary>
    /// <param name="side">Сторона, чей корабль и чья баллистическая линия.</param>
    /// <param name="ballistic">Баллистическая линия стороны на текущем поколении мира.</param>
    /// <param name="nowGameTimeSec">Текущее игровое время (время снимка интерфейса), с.</param>
    /// <param name="nodeGameTimeSec">Момент узла, с.</param>
    /// <param name="dvAlongMS">Компонента Δv вдоль скорости, м/с (плюс — по движению).</param>
    /// <param name="dvPerpMS">Радиальная компонента Δv, м/с (плюс — наружу).</param>
    /// <param name="frameBodyId">Тело отсчёта узла (тикет 141): null — тело рамки баллистической
    /// линии (прежнее поведение), иначе — указанное тело (неизвестный идентификатор —
    /// доминирующее тело в точке узла, как в <see cref="ResolveNodeFrame"/>).</param>
    public NodePlanSolution? ResolveNodePlan(
        SideId side,
        ShipPrediction ballistic,
        double nowGameTimeSec,
        double nodeGameTimeSec,
        double dvAlongMS,
        double dvPerpMS,
        string? frameBodyId = null)
    {
        ValidateForecastArguments(side);
        if (!TryResolveNodeFrameAtNode(
                side, ballistic, nodeGameTimeSec, frameBodyId ?? ballistic.FrameBodyId,
                out var frame, out var sample))
        {
            return null;
        }

        var dvWorld = ManeuverNodeMath.DvVector(frame, dvAlongMS, dvPerpMS);

        // Тело орбиты «после узла» (тикет 140): правило одного выбора тела. Тело-кандидат —
        // доминирующее в точке узла (по μ/r², независимо от тела рамки баллистической линии);
        // замкнутая орбита вокруг кандидата — оно и есть тело элементов, незамкнутая (узел
        // выводит корабль из сферы влияния кандидата) — элементы относительно звезды. Базис Δv
        // и рамка узла (тикеты 137–138) не меняются.
        var candidate = _bodyCatalog.DominantBodyAt(sample.PositionM, nodeGameTimeSec);
        var (elementsMu, elementsRelativePositionM, elementsRelativeVelocityMS) =
            string.Equals(candidate.Id, frame.BodyId, StringComparison.Ordinal)
                ? (frame.GravitationalParameterM3PerS2, frame.RelativePositionM, frame.RelativeVelocityMS)
                : (candidate.GravitationalParameter,
                    sample.PositionM - candidate.State.PositionM,
                    sample.VelocityMS - candidate.State.VelocityMS);
        var elementsBodyId = candidate.Id;
        var impulseElements = ManeuverNodeMath.ElementsFromState(
            elementsMu,
            elementsRelativePositionM,
            elementsRelativeVelocityMS + dvWorld,
            nodeGameTimeSec);
        if (impulseElements is not { Kind: NodeOrbitKind.Ellipse })
        {
            var star = _bodyCatalog.StarBody;
            var starState = _bodyCatalog.StateAt(star, nodeGameTimeSec);
            elementsBodyId = star.Id;
            impulseElements = ManeuverNodeMath.ElementsFromState(
                _bodyCatalog.GravitationalParameter(star),
                sample.PositionM - starState.PositionM,
                sample.VelocityMS - starState.VelocityMS + dvWorld,
                nodeGameTimeSec);
        }

        if (impulseElements is null)
        {
            return null;
        }

        // Цель контура ориентации для узла — правилом наведения ядра: пресет
        // (prograde/retrograde) — угол относительной скорости в точке узла и угловая
        // скорость поворота этого направления, как в BurnGuidance.Live; фиксированный
        // угол — угол вектора Δv без вращения. Оценка разворота — та же, что в плане
        // автопилота (тикет 119).
        var turnDurationSec = 0.0;
        if (dvWorld.LengthSquared > 0)
        {
            if (ManeuverNodeMath.NodeIsPreset(dvPerpMS))
            {
                var velocityMS = frame.RelativeVelocityMS;
                var angleRad = Math.Atan2(velocityMS.Y, velocityMS.X);
                if (dvAlongMS < 0)
                {
                    angleRad += Math.PI;
                }

                var radiusSquared = frame.RelativePositionM.LengthSquared;
                var omegaRadPerSec = radiusSquared > 0
                    ? frame.RelativePositionM.Cross(velocityMS) / radiusSquared
                    : 0;
                turnDurationSec = EstimateTurnTimeSec(side, angleRad, omegaRadPerSec);
            }
            else
            {
                turnDurationSec = EstimateTurnTimeSec(side, Math.Atan2(dvWorld.Y, dvWorld.X), 0);
            }
        }

        var plan = dvWorld.LengthSquared > 0
            ? ManeuverNodeMath.BuildOrders(
                nodeGameTimeSec,
                dvAlongMS,
                dvPerpMS,
                frame,
                Math.Max(nowGameTimeSec + 1, nodeGameTimeSec - turnDurationSec))
            : null;

        return new NodePlanSolution(
            frame, dvWorld, impulseElements, elementsBodyId, elementsMu, turnDurationSec, plan);
    }

    /// <summary>Общая выборка «состояние корабля в точке узла + рамка тела отсчёта»
    /// для <see cref="ResolveNodePlan"/> и <see cref="RebaseNodeDeltaV"/>: зажим момента
    /// к началу линии, рамка указанного тела (null — тело рамки линии у вызывающего), false —
    /// момент вне линии или рамку не построить.</summary>
    private bool TryResolveNodeFrameAtNode(
        SideId side,
        ShipPrediction ballistic,
        double nodeGameTimeSec,
        string? frameBodyId,
        out NodeFrameInfo frame,
        out ShipPredictionSample sample)
    {
        if (!ShipPredictionSampling.TrySampleState(
                ballistic.Nodes, ballistic.Segments,
                Math.Max(nodeGameTimeSec, ballistic.Nodes[0].GameTimeSec),
                out sample))
        {
            frame = null!;
            return false;
        }

        try
        {
            frame = ResolveNodeFrame(
                side, sample.PositionM, sample.VelocityMS, nodeGameTimeSec, frameBodyId);
            return true;
        }
        catch (InvalidOperationException)
        {
            frame = null!;
            return false;
        }
    }

    /// <summary>
    /// Пересчёт компонент Δv узла в другом теле отсчёта (тикет 141): по баллистической линии
    /// стороны, моменту узла и мировому вектору Δv ядро возвращает компоненты в базисе
    /// нового тела — тот же мировой вектор (<see cref="ManeuverNodeMath.ToAlongPerp"/>),
    /// без округления. Состояние в момент узла выбирается здесь, у окна его нет; условия
    /// те же, что у <see cref="ResolveNodePlan"/>. Вне линии или нет доминирующего тела — null.
    /// </summary>
    /// <param name="side">Сторона, чей корабль и чья баллистическая линия.</param>
    /// <param name="ballistic">Баллистическая линия стороны на текущем поколении мира.</param>
    /// <param name="nodeGameTimeSec">Момент узла, с.</param>
    /// <param name="dvWorldMS">Мировой вектор Δv узла, м/с.</param>
    /// <param name="frameBodyId">Новое тело отсчёта; null или неизвестный идентификатор —
    /// доминирующее тело в точке узла, как в <see cref="ResolveNodeFrame"/>.</param>
    public NodeFrameRebase? RebaseNodeDeltaV(
        SideId side,
        ShipPrediction ballistic,
        double nodeGameTimeSec,
        Vec2 dvWorldMS,
        string? frameBodyId)
    {
        ValidateForecastArguments(side);
        if (!TryResolveNodeFrameAtNode(
                side, ballistic, nodeGameTimeSec, frameBodyId, out var frame, out _))
        {
            return null;
        }

        var (dvAlongMS, dvPerpMS) = ManeuverNodeMath.ToAlongPerp(frame, dvWorldMS);
        return new NodeFrameRebase(frame, dvAlongMS, dvPerpMS);
    }

    /// <summary>
    /// Пресет командного слоя «план узла» (тикет 134): по решённому плану узла
    /// (<see cref="ResolveNodePlan"/>) подаёт пару приказов — доворот к направлению Δv на
    /// момент начала разворота и прожиг в момент узла (правило тикета 81: прожиг побеждает
    /// доворот — последний поданный приказ — и ведёт разворот сам). Зажим «доворот не
    /// раньше, чем через 0,1 с от подачи» — прежний, из окна. Ключи аргументов
    /// <c>direction_rad</c>, <c>delta_v_m_s</c>, <c>preset</c>, <c>frame_body_id</c> и литералы
    /// <c>prograde</c>/<c>retrograde</c> живут только в ядре: угол пресетного доворота
    /// считается здесь, по рамке плана (прежняя <c>PlanDirectionRad</c> окна). Тело отсчёта
    /// узла фиксируется в обоих приказах аргументом <c>frame_body_id</c> (тикет 137). Возвращает
    /// перечень поданных приказов (вид, время подачи, аргументы); пустой — план приказов
    /// «нет» (нулевая Δv). Поведение игры не меняется: те же приказы, что собирало окно.
    /// </summary>
    /// <param name="side">Сторона, чей корабль исполняет план.</param>
    /// <param name="solution">Решённый план узла — результат операции <see cref="ResolveNodePlan"/>.</param>
    /// <param name="nowGameTimeSec">Текущее игровое время подачи (время снимка интерфейса), с.</param>
    public IReadOnlyList<NodePlanSubmittedOrder> SubmitNodePlan(
        SideId side,
        NodePlanSolution solution,
        double nowGameTimeSec)
    {
        ArgumentNullException.ThrowIfNull(solution);

        if (solution.Plan is not { } plan)
        {
            return Array.Empty<NodePlanSubmittedOrder>();
        }

        var attitudeAtSec = Math.Max(plan.AttitudeAtGameTimeSec, nowGameTimeSec + 0.1);
        var attitudeDirectionRad = plan.IsPreset
            ? PresetPlanDirectionRad(solution.Frame, plan)
            : plan.DirectionRad;
        var attitudeArguments = new JsonObject
        {
            ["direction_rad"] = attitudeDirectionRad,
            ["frame_body_id"] = solution.Frame.BodyId,
        };
        Submit(new Order
        {
            Kind = OrderKind.Attitude,
            Side = side,
            AtGameTimeSec = attitudeAtSec,
            Arguments = attitudeArguments,
        });

        var burnArguments = new JsonObject
        {
            ["delta_v_m_s"] = plan.DeltaVMS,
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

        Submit(new Order
        {
            Kind = OrderKind.Burn,
            Side = side,
            AtGameTimeSec = plan.BurnAtGameTimeSec,
            Arguments = burnArguments,
        });

        return
        [
            new NodePlanSubmittedOrder(OrderKind.Attitude, attitudeAtSec, attitudeArguments),
            new NodePlanSubmittedOrder(OrderKind.Burn, plan.BurnAtGameTimeSec, burnArguments),
        ];
    }

    /// <summary>
    /// Отзыв плана узла (тикет 134): подаёт <c>cancel_maneuver</c> — тот же приказ, что
    /// подавало окно (<c>RemoveNode</c>), — и возвращает его одним элементом перечня.
    /// </summary>
    /// <param name="side">Сторона, чей план отзывается.</param>
    public IReadOnlyList<NodePlanSubmittedOrder> CancelNodePlan(SideId side)
    {
        var cancelArguments = new JsonObject();
        Submit(new Order { Kind = OrderKind.CancelManeuver, Side = side, Arguments = cancelArguments });
        return [new NodePlanSubmittedOrder(OrderKind.CancelManeuver, _gameTimeSec, cancelArguments)];
    }

    /// <summary>Угол пресетного доворота плана узла: угол относительной скорости в рамке
    /// узла, +π у ретроградного, нормировка в [0; 2π) — прежняя <c>PlanDirectionRad</c> окна.</summary>
    private static double PresetPlanDirectionRad(NodeFrameInfo frame, NodeBurnPlan plan)
    {
        var angle = Math.Atan2(frame.RelativeVelocityMS.Y, frame.RelativeVelocityMS.X);
        return plan.PresetPrograde ? ManeuverNodeMath.Norm2Pi(angle) : ManeuverNodeMath.Norm2Pi(angle + Math.PI);
    }

    /// <summary>
    /// Потолок горизонта прогноза на гиперболическом участке (тикеты 52, 53, 82): глобальный
    /// потолок <c>ShipPredictionHyperbolicHorizonMaxSec</c> с нижним полом интерфейса. Подрезка
    /// по выходу из сферы доминирования планеты (тикет 52) убрана (тикет 82): пролётная дуга
    /// продолжается за границей доминирования — рамка меняется стыковым узлом, а линия
    /// не обрывается; потолок остался только для гиперболы относительно звезды.
    /// </summary>
    public double HyperbolicForecastCeilingSec(SideId side)
    {
        ValidateForecastArguments(side);
        return _config.ShipPredictionHyperbolicHorizonMaxSec;
    }

    /// <summary>
    /// Единая валидация горизонта для всех шести точек входа прогноза корабля (тикет 110):
    /// горизонт неотрицательный и конечный (ValidateForecastArguments) и его конец представим
    /// игровым временем. Сообщение исключения — прежнее.
    /// </summary>
    private double ForecastHorizonEndSec(SideId side, double horizonSec)
    {
        var horizonEndSec = _gameTimeSec + horizonSec;
        if (!double.IsFinite(horizonEndSec))
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizonSec),
                horizonSec,
                "The forecast horizon exceeds the representable game time.");
        }

        return horizonEndSec;
    }

    /// <summary>
    /// Синхронный путь прогноза — тонкий адаптер над конвейером кэша (тикет 110): проверить
    /// аргументы, разрешить тела, найти или завести кэш по ключу, вызвать конвейер публикации
    /// (<see cref="ShipForecastCache"/>: скольжение, тело рамки, продление, срезы, сборка).
    /// </summary>
    private ShipPrediction PredictShipCore(
        ShipForecastLine line,
        double horizonSec,
        int? stepBudget,
        double? wallClockBudgetSec,
        Func<double>? wallClockSec,
        string? frameBodyId = null)
    {
        ValidateForecastArguments(line.Side, horizonSec, nameof(horizonSec));

        var shipIndex = ShipIndexOf(line.Side);

        if (wallClockBudgetSec is { } budgetSec && (!double.IsFinite(budgetSec) || budgetSec <= 0))
        {
            throw new ArgumentOutOfRangeException(
                nameof(wallClockBudgetSec),
                budgetSec,
                "The wall-clock budget of a ship prediction must be a positive finite number.");
        }

        if (wallClockBudgetSec is not null && wallClockSec is null)
        {
            throw new ArgumentException(
                "A wall-clock budget needs a time source: pass wallClockSec.",
                nameof(wallClockSec));
        }

        if (line.PreviewManeuver is not null && string.IsNullOrEmpty(line.RebuildKey))
        {
            throw new ArgumentException(
                "A preview maneuver needs a rebuild key: its edits change the trajectory without a generation bump.",
                nameof(line.RebuildKey));
        }

        var horizonEndSec = ForecastHorizonEndSec(line.Side, horizonSec);

        var sideIndex = SideIndexOf(line.Side);
        var runtime = _shipRuntimes[shipIndex];
        var shipState = line.AnchorState(_shipStates[shipIndex]);
        var forecastApproachBody = line.ForecastApproach(
            line.ApproachBodyId is null ? null : _bodyCatalog.Require(line.ApproachBodyId));
        var cacheKey = (line.Side, forecastApproachBody?.Id, line.Ballistic, line.PreviewManeuver is not null);
        if (!_shipForecastCaches.TryGetValue(cacheKey, out var cache)
            || cache.NeedsRebuildFromAnchor(
                shipState,
                line.Side,
                forecastApproachBody?.Id,
                _trajectoryGenerations[sideIndex],
                line.RebuildKey))
        {
            // Решение «пересобрать с якоря или скользить» (тикет 111) — общее с фоновым
            // продюсером: снимок входов хранит сам кэш. Тело рамки (тикет 93): явное тело
            // записывается в кэш при постройке; null — якорное правило (доминирующее тело
            // на момент якоря, без правила энергии).
            cache = ShipForecastCache.StartNew(
                _shipForecastBuilder,
                shipState,
                _gameTimeSec,
                line.Side,
                forecastApproachBody?.Id,
                _trajectoryGenerations[sideIndex],
                line.RebuildKey,
                frameBodyId);
            _shipForecastCaches[cacheKey] = cache;
        }

        cache.SlideToAnchor(_shipForecastBuilder, shipState, _gameTimeSec);

        // Тело рамки (тикет 93): явное тело перебазирует узлы по эфемеридам; null — якорное
        // правило, пересчитываемое на каждый вызов вслед за скольжением якоря. И то и другое —
        // RebaseFrameBody, без переинтегрирования: покрытие и поколение кэша сохраняются.
        var frameBody = frameBodyId is not null ? _bodyCatalog.Require(frameBodyId) : null;
        cache.RebaseFrameTo(_shipForecastBuilder, frameBody, shipState, _gameTimeSec);

        var (extended, complete) = cache.ExtendToHorizon(
            _shipForecastBuilder,
            runtime.Model,
            horizonEndSec,
            forecastApproachBody,
            stepBudget,
            wallClockBudgetSec,
            wallClockSec,
            _trajectoryGenerations[sideIndex]);

        var (nodeCount, eventCount) = cache.TrimToHorizon(horizonEndSec);

        return cache.AssemblePrediction(
            _gameTimeSec,
            ComputeStateHash(ChooseStepSec()),
            horizonEndSec,
            line.Side,
            forecastApproachBody?.Id,
            _trajectoryGenerations[sideIndex],
            complete,
            extended,
            nodeCount,
            eventCount);
    }

    /// <summary>
    /// Потолок ускорения времени для стороны и причина. Пока у стороны есть контакт, оружия
    /// в полёте нет, поэтому потолок контакта ×10³; в пустом перелёте — потолок перелёта
    /// (по умолчанию ×10⁷, тикет 70). Ручное управление потолок не опускает: безопасность
    /// обеспечивает правило шага — пока корпус доворачивается, шаг ограничен квантом
    /// автопилота (AttitudeQuantumSec), на высоком множителе интегратор сам дробит шаг.
    /// </summary>
    public WarpStatus WarpStatus(SideId side)
    {
        if (!_knownSides.Contains(side))
        {
            throw new ArgumentException($"Сторона «{side}» не участвует в сценарии.", nameof(side));
        }

        var hasContact = TryGetShipIndex(side, out var shipIndex)
                         && _sensors.StateOf(shipIndex).Tracks.Count > 0;

        return hasContact
            ? new WarpStatus
            {
                Ceiling = _config.WarpCeilingContact,
                Reason = WarpCeilingReason.Contact,
            }
            : new WarpStatus
            {
                Ceiling = _config.WarpCeilingTransit,
                Reason = WarpCeilingReason.Transit,
            };
    }

    /// <summary>Потолок ускорения времени для стороны: краткая форма <see cref="WarpStatus"/>.</summary>
    public double WarpCeiling(SideId side) => WarpStatus(side).Ceiling;

    /// <summary>
    /// Доминирующее тело в произвольной точке мира — по наибольшему гравитационному ускорению
    /// <c>μ/r²</c>, а не по расстоянию. Карта берёт так точку отсчёта планетного уровня.
    /// </summary>
    public DominantBodyInfo DominantBodyAt(Vec2 positionM)
    {
        var (id, name, state, gravitationalParameter) = DominantBody(positionM);
        var distance = Math.Max(state.PositionM.DistanceTo(positionM), 1);

        return new DominantBodyInfo
        {
            Id = id,
            Name = name,
            PositionM = state.PositionM,
            AccelerationMPerS2 = gravitationalParameter / (distance * distance),
        };
    }

    /// <summary>
    /// Орбита корабля относительно произвольного тела карты — по текущему вектору состояния.
    /// Чтение для автоподбора масштаба камеры (тикет 44): якорь планетного уровня и звезда могут
    /// не быть доминирующим телом, а <see cref="ShipSnapshot.Orbit"/> считается только относительно
    /// доминирующего. В состояние мира, его хеш и поколения не входит — шаблон
    /// <see cref="DominantBodyAt"/>.
    /// </summary>
    public ShipOrbit ShipOrbitRelativeTo(SideId side, string bodyId)
    {
        ArgumentNullException.ThrowIfNull(bodyId);
        var shipState = _shipStates[ShipIndexOf(side)];
        var body = _bodyCatalog.Require(bodyId);
        var bodyState = _bodyCatalog.StateAt(body, _gameTimeSec);
        return ShipOrbit.FromState(
            body.Id,
            body.Name,
            new ProbeState(
                shipState.Motion.PositionM - bodyState.PositionM,
                shipState.Motion.VelocityMS - bodyState.VelocityMS),
            _bodyCatalog.GravitationalParameter(body));
    }

    /// <summary>
    /// Прототип тикета 103: истинное состояние тела карты в произвольный момент — из эфемериды.
    /// null — тела с таким id в карте нет. Чтение для маркеров сближения на линии прогноза;
    /// в состояние мира, его хеш и поколения не входит.
    /// </summary>
    public BodyState? BodyStateAtTime(string bodyId, double gameTimeSec)
    {
        ArgumentNullException.ThrowIfNull(bodyId);
        var body = _bodyCatalog.Find(bodyId);
        return body is null ? null : _bodyCatalog.StateAt(body, gameTimeSec);
    }

    /// <summary>
    /// Период замкнутой орбиты для произвольного состояния корабля (тикет 64) — тем же
    /// правилом, что у снимка корабля: доминирующее
    /// тело не звезда и орбита вокруг него замкнута — планетный период, иначе солнечный;
    /// null — замкнутой орбиты нет (гипербола). Чтение для отображаемого горизонта плановой
    /// линии прогноза: она живёт на финальной орбите маневра, которая шире текущей, и срез
    /// по периоду орбиты якоря обрывал линию до замыкания. В состояние мира, его хеш и
    /// поколения не входит — шаблон <see cref="ShipOrbitRelativeTo"/>.
    /// </summary>
    public double? ClosedOrbitPeriodSecForState(ShipState state, double gameTimeSec)
    {
        ArgumentNullException.ThrowIfNull(state);
        var found = _bodyCatalog.DominantBodyAt(state.Motion.PositionM, gameTimeSec);
        var star = _system.Star;
        if (!string.Equals(found.Id, star.Id, StringComparison.Ordinal))
        {
            var planetOrbit = ShipOrbit.FromState(
                found.Id,
                found.Name,
                new ProbeState(
                    state.Motion.PositionM - found.State.PositionM,
                    state.Motion.VelocityMS - found.State.VelocityMS),
                found.GravitationalParameter);
            if (planetOrbit.PeriodSec is { } planetPeriodSec)
            {
                return planetPeriodSec;
            }
        }

        return ShipOrbit.FromState(
            star.Id,
            star.Name,
            new ProbeState(state.Motion.PositionM, state.Motion.VelocityMS),
            PhysicsConstants.GravitationalConstant * star.MassKg).PeriodSec;
    }

    /// <summary>Сводка прогона: время, хеш состояния, число событий и таймлайн.</summary>
    public BattleReport Report() => BattleReport.From(Snapshot(), Array.AsReadOnly(_timeline.ToArray()));

    /// <summary>Забрать события, накопившиеся после прошлого вызова; журнал при этом не стирается.</summary>
    public IReadOnlyList<SimEvent> DrainEvents()
    {
        if (_returnedEventCount >= _timeline.Count)
        {
            return Array.Empty<SimEvent>();
        }

        var batch = _timeline.GetRange(_returnedEventCount, _timeline.Count - _returnedEventCount).ToArray();
        _returnedEventCount = _timeline.Count;
        return Array.AsReadOnly(batch);
    }

    /// <summary>
    /// Обновить телеметрию зависания ([t74-stall]): вызывается на каждой итерации
    /// <c>AdvanceToTarget</c>, читается вахтой из фонового потока.
    /// </summary>
    private void WriteStallSnapshot(double goalSec, double eventSec, double stopSec, int roundKind)
    {
        var version = System.Threading.Volatile.Read(ref StallVersion) + 1;
        System.Threading.Volatile.Write(ref StallVersion, version);
        System.Threading.Volatile.Write(ref _stallIterations, System.Threading.Volatile.Read(ref _stallIterations) + 1);
        StallBoundarySec = _stepBoundaryTimeSec;
        StallGoalSec = goalSec;
        StallEventSec = eventSec;
        StallStopSec = stopSec;
        StallRoundKind = roundKind;
        if (roundKind == 0)
        {
            StallOuterRounds++;
        }

        var phase = 0;
        var omega = 0d;
        var angle = 0d;
        var direction = 0d;
        var dvRemaining = 0d;
        var rcsKg = 0d;
        var turnStart = 0d;
        var burnStart = 0d;
        var timeToTarget = 0d;
        var timeToFuel = 0d;
        for (var index = 0; index < _stepBoundaryShipStates.Length; index++)
        {
            var state = _stepBoundaryShipStates[index];
            if (state.Destroyed)
            {
                continue;
            }

            var model = _shipRuntimes[index].Model;
            if (state.Maneuver is not { } maneuver)
            {
                if (phase == 0)
                {
                    rcsKg = model.RcsPropellantKg(state);
                }

                continue;
            }

            phase = maneuver.Phase switch
            {
                ManeuverPhase.Waiting => 1,
                ManeuverPhase.Turning => 2,
                ManeuverPhase.Holding => 3,
                ManeuverPhase.Burning => 4,
                _ => 5,
            };
            omega = state.AngularVelocityRadPerSec;
            angle = state.AngleRad;
            direction = maneuver.DirectionRad;
            dvRemaining = maneuver.DeltaVRemainingMS;
            rcsKg = model.RcsPropellantKg(state);
            turnStart = maneuver.TurnStartTimeSec;
            burnStart = maneuver.StartTimeSec;
            if (maneuver.Phase == ManeuverPhase.Burning)
            {
                timeToTarget = model.BurnTimeForDeltaVMS(state, maneuver.DeltaVRemainingMS, maneuver.Throttle);
                var flow = model.MainMassFlowKgPerSecAt(maneuver.Throttle);
                timeToFuel = flow > 0 ? model.MainPropellantKg(state) / flow : 0d;
            }

            break;
        }

        StallPhase = phase;
        StallOmega = omega;
        StallAngle = angle;
        StallDirection = direction;
        StallDvRemainingMS = dvRemaining;
        StallRcsKg = rcsKg;
        StallTurnStartSec = turnStart;
        StallBurnStartSec = burnStart;
        StallTimeToTargetSec = timeToTarget;
        StallTimeToFuelSec = timeToFuel;

        var orderDue = double.PositiveInfinity;
        foreach (var pending in _pendingOrders)
        {
            if (pending.DueTimeSec < orderDue)
            {
                orderDue = pending.DueTimeSec;
            }
        }

        StallOrderDueSec = orderDue;

        var decoyExpire = double.PositiveInfinity;
        foreach (var decoy in _stepBoundaryDecoys)
        {
            if (decoy.ExpiresAtSec < decoyExpire)
            {
                decoyExpire = decoy.ExpiresAtSec;
            }
        }

        StallDecoyExpireSec = decoyExpire;
        System.Threading.Volatile.Write(ref StallVersion, version + 1);
    }

    /// <summary>
    /// Продвинуть мир к цели, останавливаясь на событиях: приказах, смене фаз маневра, отсечке,
    /// исчерпании ресурса. Внутри — целые шаги от границы шага и дробление под события.
    /// Будильники программ (тикет 88) — тоже точные события: под их момент шаг дробится,
    /// а сработавший будильник останавливает продвижение (AdvanceStop.Alarm).
    /// </summary>
    private AdvanceStop? AdvanceToTarget(double goalSec)
    {
        SyncDisplayToBoundary();
        var advanced = false;
        var stateChanged = false;
        StallCommitCount = 0;
        StallOuterRounds = 0;
        StallLastCommitSec = 0;

        while (true)
        {
            WriteStallSnapshot(goalSec, double.PositiveInfinity, double.PositiveInfinity, 0);
            // Объект, уже находящийся внутри тела на границе шага (например, после загрузки
            // такого состояния), уничтожается немедленно, без продвижения времени.
            if (ResolveBoundaryCollision())
            {
                OnStateChanged();
                return AdvanceStop.Collision;
            }

            // Программы борткомпьютеров (тикет 31): события с прошлой границы, будильники
            // и тики (тикет 88) — на границе шага до её приказов; их приказы применяются
            // на этой же границе. Сработавший будильник — остановка продвижения: программа
            // запросила точное событие, клиент видит причину в журнале боя.
            if (RunScriptHooks())
            {
                OnStateChanged();
                return AdvanceStop.Alarm;
            }

            if (ApplyDueOrdersAtBoundary())
            {
                stateChanged = true;
                stateChanged |= HandleManeuverBoundaries();
                OnStateChanged();
                return AdvanceStop.Order;
            }

            if (HandleManeuverBoundaries())
            {
                stateChanged = true;
            }

            if (_stepBoundaryTimeSec >= goalSec - TimeEpsilon)
            {
                return FinishWalk(goalSec, advanced || stateChanged);
            }

            var eventTimeSec = NextInternalEventTime();
            var stopSec = Math.Min(goalSec, eventTimeSec);

            while (true)
            {
                // События пересчитываются на каждой границе шага: пока мир идёт естественными
                // шагами сквозь чужую границу (например, через границу разворота маневра),
                // время отсечки прожига устаревает — Циолковский считается от массы на момент
                // события, а масса уже уменьшилась. Старая оценка резала последний шаг прожига
                // не там, где его режет прогноз, который пересчитывает отсечку от свежего
                // состояния на каждой своей границе (тикет 69).
                eventTimeSec = NextInternalEventTime();
                stopSec = Math.Min(goalSec, eventTimeSec);

                var stepSec = ChooseStepSec();
                WriteStallSnapshot(goalSec, eventTimeSec, stopSec, 1);
                StallStepSec = stepSec;
                if (!(stepSec > 0) || _stepBoundaryTimeSec + stepSec > stopSec + TimeEpsilon)
                {
                    break;
                }

                var outcome = CommitStep(stepSec);
                advanced = true;
                if (outcome is CommitOutcome.Collision or CommitOutcome.Resource)
                {
                    OnStateChanged();
                    return outcome == CommitOutcome.Collision ? AdvanceStop.Collision : AdvanceStop.Resource;
                }

                if (ApplyDueOrdersAtBoundary())
                {
                    stateChanged = true;
                    stateChanged |= HandleManeuverBoundaries();
                    OnStateChanged();
                    return AdvanceStop.Order;
                }

                if (HandleManeuverBoundaries())
                {
                    stateChanged = true;
                }

                // Появление или потеря трека — событие: клиент должен увидеть картину
                // до того, как время уйдёт дальше.
                if (ConsumeDetection())
                {
                    OnStateChanged();
                    return AdvanceStop.Detection;
                }

                // Граница шага — граница хуков программ (тикет 31): события, будильники и тики
                // (тикет 88). Программы не дробят шаг сами, они отвечают на события и подают
                // приказы между шагами мира; сработавший будильник останавливает продвижение.
                if (RunScriptHooks())
                {
                    OnStateChanged();
                    return AdvanceStop.Alarm;
                }

                if (_stepBoundaryTimeSec >= stopSec - TimeEpsilon)
                {
                    break;
                }
            }

            if (_stepBoundaryTimeSec >= stopSec - TimeEpsilon)
            {
                if (stopSec >= goalSec - TimeEpsilon)
                {
                    return FinishWalk(goalSec, advanced || stateChanged);
                }

                continue;
            }

            if (eventTimeSec <= goalSec + TimeEpsilon && Math.Abs(stopSec - eventTimeSec) <= TimeEpsilon)
            {
                var outcome = CommitStep(stopSec - _stepBoundaryTimeSec);
                advanced = true;
                if (outcome is CommitOutcome.Collision or CommitOutcome.Resource)
                {
                    OnStateChanged();
                    return outcome == CommitOutcome.Collision ? AdvanceStop.Collision : AdvanceStop.Resource;
                }

                continue;
            }

            return FinishWalk(goalSec, advanced || stateChanged);
        }
    }

    /// <summary>Выставить состояние на запрошенное время и закрыть продвижение без остановки.</summary>
    private AdvanceStop? FinishWalk(double goalSec, bool changed)
    {
        SetDisplayAt(goalSec);
        if (changed)
        {
            OnStateChanged();
        }

        return null;
    }

    /// <summary>
    /// Применить приказы, чьё время пришло на текущей границе шага. Возвращает истину, если
    /// хотя бы один приказ был применён или отклонён: клиент должен увидеть это остановкой.
    /// </summary>
    private bool ApplyDueOrdersAtBoundary()
    {
        if (_pendingOrders.Count == 0)
        {
            return false;
        }

        var due = _pendingOrders
            .Where(pending => pending.DueTimeSec <= _stepBoundaryTimeSec + TimeEpsilon)
            .OrderBy(pending => pending.DueTimeSec)
            .ThenBy(pending => pending.Sequence)
            .ToArray();

        if (due.Length == 0)
        {
            return false;
        }

        foreach (var pending in due)
        {
            _pendingOrders.Remove(pending);
        }

        foreach (var pending in due)
        {
            if (!TryGetShipIndex(pending.Order.Side, out var shipIndex))
            {
                Emit(
                    SimEventKind.OrderRejected,
                    pending.Order.Side,
                    pending.Order.Kind,
                    $"Приказ «{DataNames.Of(pending.Order.Kind)}»: у стороны «{pending.Order.Side}» нет корабля, мир не изменён.");
                continue;
            }

            if (_stepBoundaryShipStates[shipIndex].Destroyed)
            {
                Emit(
                    SimEventKind.OrderRejected,
                    pending.Order.Side,
                    pending.Order.Kind,
                    $"Приказ «{DataNames.Of(pending.Order.Kind)}»: корабль стороны «{pending.Order.Side}» уничтожен, мир не изменён.");
                continue;
            }

            ApplyPendingOrder(shipIndex, pending);
        }

        SyncDisplayToBoundary();
        return true;
    }

    /// <summary>Применить один приказ к кораблю: сброс бака, порядок баков или отметка о маневре.</summary>
    private void ApplyPendingOrder(int shipIndex, PendingOrder pending)
    {
        var order = pending.Order;
        var runtime = _shipRuntimes[shipIndex];
        var state = _stepBoundaryShipStates[shipIndex];
        var model = runtime.Model;

        switch (pending.Command)
        {
            case BurnCommand or AttitudeCommand:
                if (!pending.Planned)
                {
                    // Приказ без времени ждал ближайшей границы шага: здесь он отменяет прежний
                    // маневр и планируется заново — до этого момента мир не менялся.
                    if (_stepBoundaryShipStates[shipIndex].Maneuver is not null)
                    {
                        Emit(
                            SimEventKind.OrderReplaced,
                            order.Side,
                            order.Kind,
                            "Новый приказ маневра отменил прежний: побеждает последний поданный.");
                    }

                    var planned = BuildManeuver(
                        shipIndex,
                        pending.Command,
                        _stepBoundaryTimeSec,
                        _stepBoundaryShipStates[shipIndex],
                        isImmediate: pending.Order.AtGameTimeSec is null);
                    _stepBoundaryShipStates[shipIndex] = ApplyManeuverAtBoundary(shipIndex, planned);

                    // Непланированный приказ применяется на границе немедленно: разворот
                    // начинается сейчас, хвост от границы недействителен.
                    InvalidateShipForecast(
                        shipIndex,
                        _stepBoundaryTimeSec,
                        _stepBoundaryShipStates[shipIndex],
                        null);
                }

                Emit(
                    SimEventKind.OrderApplied,
                    order.Side,
                    order.Kind,
                    $"Приказ «{DataNames.Of(order.Kind)}» применён: маневр " +
                    $"{(_stepBoundaryShipStates[shipIndex].Maneuver?.Kind == ManeuverKind.Burn ? "прожига" : "доворота")} в работе.");
                break;

            case JettisonCommand jettison:
                if (jettison.TankIndex < 0 || jettison.TankIndex >= state.Tanks.Count)
                {
                    Emit(SimEventKind.OrderRejected, order.Side, order.Kind, $"Бак с индексом {jettison.TankIndex} не найден.");
                    break;
                }

                var tank = state.Tanks[jettison.TankIndex];
                var tankInfo = model.TankAt(jettison.TankIndex);
                if (tank.Jettisoned)
                {
                    Emit(SimEventKind.OrderRejected, order.Side, order.Kind, $"Бак «{tankInfo.Name}» уже сброшен.");
                    break;
                }

                if (!tankInfo.Jettisonable)
                {
                    Emit(
                        SimEventKind.OrderRejected,
                        order.Side,
                        order.Kind,
                        $"Бак «{tankInfo.Name}» не сбрасываемый: сброс отклонён, мир не изменён.");
                    break;
                }

                var massBeforeKg = model.WetMassKg(state);
                var deltaVBeforeMS = model.DeltaVMS(state, jettisonEmpty: true);
                var tanks = state.Tanks.ToArray();
                tanks[jettison.TankIndex] = new TankState(0, Jettisoned: true);
                var jettisonedState = state with { Tanks = tanks };
                var massAfterKg = model.WetMassKg(jettisonedState);
                var deltaVAfterMS = model.DeltaVMS(jettisonedState, jettisonEmpty: true);
                _stepBoundaryShipStates[shipIndex] = jettisonedState;

                // Масса изменилась: будущая траектория считается заново от границы.
                InvalidateShipForecast(shipIndex, _stepBoundaryTimeSec, jettisonedState, null);
                Emit(
                    SimEventKind.TankJettisoned,
                    order.Side,
                    order.Kind,
                    $"Сброшен бак «{tankInfo.Name}»: масса упала на {massBeforeKg - massAfterKg:0.###} кг, " +
                    $"Δv изменилась с {deltaVBeforeMS:0.###} до {deltaVAfterMS:0.###} м/с, момент инерции пересчитан.");
                break;

            case RefuelCommand:
                var refuelBeforeMS = model.DeltaVMS(state, jettisonEmpty: false);
                var refueledTanks = state.Tanks.ToArray();
                for (var tankIndex = 0; tankIndex < refueledTanks.Length; tankIndex++)
                {
                    if (!refueledTanks[tankIndex].Jettisoned)
                    {
                        refueledTanks[tankIndex] = new TankState(model.TankAt(tankIndex).InitialFillKg, Jettisoned: false);
                    }
                }

                var refueledState = state with { Tanks = refueledTanks };
                var refuelAfterMS = model.DeltaVMS(refueledState, jettisonEmpty: false);
                _stepBoundaryShipStates[shipIndex] = refueledState;

                // Масса изменилась: будущая траектория считается заново от границы.
                InvalidateShipForecast(shipIndex, _stepBoundaryTimeSec, refueledState, null);
                Emit(
                    SimEventKind.OrderApplied,
                    order.Side,
                    order.Kind,
                    $"Баки пополнены: Δv изменилась с {refuelBeforeMS:0.###} до {refuelAfterMS:0.###} м/с.");
                break;

            case TankOrderCommand tankOrder:
                _stepBoundaryShipStates[shipIndex] = state with { TankOrder = tankOrder.Tanks };

                // Порядок расхода баков меняет будущий прожиг: хвост от границы заново.
                InvalidateShipForecast(
                    shipIndex,
                    _stepBoundaryTimeSec,
                    _stepBoundaryShipStates[shipIndex],
                    null);
                Emit(
                    SimEventKind.OrderApplied,
                    order.Side,
                    order.Kind,
                    $"Порядок расхода баков изменён: {string.Join(", ", tankOrder.Tanks)}.");
                break;

            case SensorsCommand sensors:
                _sensors.SetRadarActive(shipIndex, sensors.RadarActive);
                var noiseStopped = false;
                if (!sensors.RadarActive && _sensors.StateOf(shipIndex).EcmMode == EcmMode.Noise)
                {
                    // Шумовая помеха ставится передатчиком радара: выключили радар — помеха смолкла.
                    _sensors.SetEcmMode(shipIndex, EcmMode.Off);
                    noiseStopped = true;
                }

                Emit(
                    SimEventKind.OrderApplied,
                    order.Side,
                    order.Kind,
                    sensors.RadarActive
                        ? "Радар включён: излучение теперь видят чужие приёмники облучения."
                        : noiseStopped
                            ? "Радар выключен: вместе с ним смолкла и шумовая помеха."
                            : "Радар выключен: корабль смотрит только пассивными каналами.");
                break;

            case EcmCommand ecm:
                if (ecm.Mode == EcmMode.Noise && !_sensors.StateOf(shipIndex).RadarActive)
                {
                    Emit(
                        SimEventKind.OrderRejected,
                        order.Side,
                        order.Kind,
                        "Шумовая помеха ставится передатчиком радара: сначала включите радар.");
                    break;
                }

                _sensors.SetEcmMode(shipIndex, ecm.Mode);
                Emit(
                    SimEventKind.OrderApplied,
                    order.Side,
                    order.Kind,
                    ecm.Mode switch
                    {
                        EcmMode.Noise => "Шумовая помеха включена: чужой радар сокращает дальность, свой приём забит.",
                        EcmMode.Deceive => "Обманная помеха включена: в чужом радаре появятся поддельные отметки.",
                        _ => "Помеха выключена: передатчик молчит.",
                    });
                break;

            case DecoysCommand:
                if (runtime.Model.DecoyLauncher is not { } decoyDefinition)
                {
                    Emit(
                        SimEventKind.OrderRejected,
                        order.Side,
                        order.Kind,
                        $"У корабля «{runtime.Definition.Id}» нет отстрельщика приманок.");
                    break;
                }

                if (state.DecoyCount <= 0)
                {
                    Emit(SimEventKind.OrderRejected, order.Side, order.Kind, "Приманки кончились: отстрел отклонён.");
                    break;
                }

                var decoy = DecoySystem.Launch(
                    _nextDecoyId++,
                    decoyDefinition,
                    runtime.Side,
                    state.Motion,
                    state.AngleRad,
                    _stepBoundaryTimeSec);
                _stepBoundaryDecoys.Add(decoy);
                _stepBoundaryShipStates[shipIndex] = state with { DecoyCount = state.DecoyCount - 1 };

                // Приманка в массе корабля: траектория от границы считается заново.
                InvalidateShipForecast(
                    shipIndex,
                    _stepBoundaryTimeSec,
                    _stepBoundaryShipStates[shipIndex],
                    null);
                Emit(
                    SimEventKind.DecoyLaunched,
                    order.Side,
                    order.Kind,
                    $"Отстрелена приманка «{decoyDefinition.Type}» (№ {decoy.Id}): " +
                    $"живёт {decoyDefinition.LifetimeS:0.###} с, масса упала на {decoyDefinition.MassKg:0.###} кг.");
                break;

            case RotateCommand rotate:
            {
                var manual = state.Manual ?? new ShipManualControl();
                // Ironman (divisor = 1): отпускание запускает релейное автогашение, как в тикете 48.
                // Обычный прогон (тикет 69): жёсткая остановка — ω обнуляется сразу на границе
                // шага, детерминированно и без расхода RCS.
                var relayDamping = _config.AttitudeInertiaDivisor <= 1;
                string message;
                if (rotate.Torque == 0)
                {
                    manual = manual with
                    {
                        TorqueCommand = 0,
                        Damping = relayDamping
                            && Math.Abs(state.AngularVelocityRadPerSec) > ShipDynamics.AngularVelocityDeadZoneRadPerSec,
                    };
                    message = relayDamping
                        ? "Клавиша поворота отпущена: RCS гасит угловую скорость до нуля."
                        : "Клавиша поворота отпущена: корпус остановлен мгновенно, без расхода RCS.";
                }
                else
                {
                    manual = manual with { TorqueCommand = rotate.Torque, Damping = false };
                    message = rotate.Torque switch
                    {
                        > 0 => "Ручной поворот вправо: полный момент актуаторов до отпускания клавиши.",
                        < 0 => "Ручной поворот влево: полный момент актуаторов до отпускания клавиши.",
                        _ => string.Empty,
                    };
                }

                // Ручной поворот снимает заказанный доворот автопилота, но не заказанный
                // прожиг: тот стартует, как только нос окажется наведён — в том числе вручную.
                if (rotate.Torque != 0 && state.Maneuver is { Kind: ManeuverKind.Attitude })
                {
                    message += " Заказанный доворот автопилота отменён.";
                }

                var rotateState = state with
                {
                    Manual = manual,
                    // Жёсткая остановка в обычном прогоне: отпускание замирает корпус на месте.
                    AngularVelocityRadPerSec = rotate.Torque == 0 && !relayDamping
                        ? 0
                        : state.AngularVelocityRadPerSec,
                    Maneuver = rotate.Torque != 0 && state.Maneuver is { Kind: ManeuverKind.Attitude }
                        ? null
                        : state.Maneuver,
                };
                _stepBoundaryShipStates[shipIndex] = rotateState;

                // Поворот корпуса не меняет траекторию центра масс (тикет 71): позиция, скорость
                // и масса в момент приказа те же, а свободный полёт от массы не зависит. Поколение
                // поднимается только когда приказ меняет будущее движение:
                // — отменён заказанный доворот: плановый прожиг не стартует;
                // — остался незавершённый маневр: ручной поворот имеет приоритет над доворотом
                //   и сдвигает старт разворота и прожига;
                // — Ironman: релейное автогашение тратит RCS-топливо, масса меняется.
                var maneuverCancelled = rotate.Torque != 0
                    && state.Maneuver is { Kind: ManeuverKind.Attitude };
                var rcsDamping = rotate.Torque == 0 && relayDamping && manual.Damping;
                if (maneuverCancelled || rotateState.Maneuver is not null || rcsDamping)
                {
                    InvalidateShipForecast(shipIndex, _stepBoundaryTimeSec, rotateState, null);
                }

                Emit(SimEventKind.OrderApplied, order.Side, order.Kind, message);
                break;
            }

            case SetThrottleCommand setThrottle:
            {
                var manual = state.Manual ?? new ShipManualControl();
                manual = manual with
                {
                    ThrottleTarget = setThrottle.Direction switch
                    {
                        ManualThrottleDirection.Up => 1,
                        ManualThrottleDirection.Down => 0,
                        _ => manual.Throttle,
                    },
                };
                var message = setThrottle.Direction switch
                {
                    ManualThrottleDirection.Up => "Дроссель плавно растёт к полной тяге.",
                    ManualThrottleDirection.Down => "Дроссель плавно падает к нулю.",
                    _ => "Дроссель удерживается на текущей доле тяги.",
                };
                var throttleState = state with { Manual = manual };
                _stepBoundaryShipStates[shipIndex] = throttleState;
                InvalidateShipForecast(shipIndex, _stepBoundaryTimeSec, throttleState, null);
                Emit(SimEventKind.OrderApplied, order.Side, order.Kind, message);
                break;
            }

            case EngineToggleCommand:
            {
                var manual = state.Manual ?? new ShipManualControl();
                manual = manual with { EngineOn = !manual.EngineOn };
                var message = manual.EngineOn
                    ? $"Маршевый двигатель пущен: тяга {model.ThrustN(Math.Clamp(manual.Throttle, 0, 1)):0.} Н на дросселе {manual.Throttle:P0}."
                    : "Маршевый двигатель заглушен вручную.";
                var engineState = state with { Manual = manual };
                _stepBoundaryShipStates[shipIndex] = engineState;
                InvalidateShipForecast(shipIndex, _stepBoundaryTimeSec, engineState, null);
                Emit(SimEventKind.OrderApplied, order.Side, order.Kind, message);
                break;
            }

            case RcsToggleCommand:
            {
                // Переключатель RCS (тикет 69): состояние корабля, а не ручного управления —
                // тумблером распоряжаются и автопилотные правила, поэтому поле ставится напрямую.
                var rcsState = state with { RcsEnabled = !state.RcsEnabled };
                var message = rcsState.RcsEnabled
                    ? $"RCS включён: поворот суммой моментов {model.GyroTorqueNm + model.RcsTorqueNm:0} Н·м " +
                      $"(гиродин {model.GyroTorqueNm:0} + RCS {model.RcsTorqueNm:0}), расход по правилу тикета 18."
                    : $"RCS выключен: поворот только гиродином ({model.GyroTorqueNm:0} Н·м), без расхода топлива.";
                _stepBoundaryShipStates[shipIndex] = rcsState;
                InvalidateShipForecast(shipIndex, _stepBoundaryTimeSec, rcsState, null);
                Emit(SimEventKind.OrderApplied, order.Side, order.Kind, message);
                break;
            }

            case CancelManeuverCommand:
            {
                // Отмена запланированного манёвра (тикет 81): обнуляет маневр — и заказанный
                // доворот, и заказанный прожиг. Будущий заказ не спешит: он попадёт в очередь
                // позже и применится своим моментом.
                var canceled = state.Maneuver is not null;
                _stepBoundaryShipStates[shipIndex] = state with { Maneuver = null };
                if (canceled)
                {
                    InvalidateShipForecast(shipIndex, _stepBoundaryTimeSec, state with { Maneuver = null }, null);
                    Emit(
                        SimEventKind.OrderApplied,
                        order.Side,
                        order.Kind,
                        "Запланированный манёвр отменён: доворот и прожиг отозваны.");
                }
                else
                {
                    Emit(
                        SimEventKind.OrderApplied,
                        order.Side,
                        order.Kind,
                        "Отмена манёвра принята: заказанного манёвра не было, мир не изменён.");
                }

                break;
            }
        }
    }

    /// <summary>
    /// Переходы маневров на границе шага — тонкий слой над машиной фаз
    /// <see cref="ManeuverTransitions.Advance"/>: решить переходы, напечатать события журнала
    /// и записать новый маневр. Возвращает истину, если состояние хотя бы одного маневра
    /// изменилось; исчерпание ресурса приходит из шага корабля отдельным признаком.
    /// Цель контура ориентации решается по состоянию корабля до переходов: ждущий маневр даёт
    /// застывшее направление из плана, активный — живое; выравнивание спрашивается только у
    /// общего предиката <see cref="BurnGuidance.IsAlignedToManeuver"/> — у прогноза тот же
    /// предикат, расхождение копий недопустимо (тикет 89, п. 5).
    /// </summary>
    private bool HandleManeuverBoundaries()
    {
        var anyChanged = false;

        for (var index = 0; index < _stepBoundaryShipStates.Length; index++)
        {
            var state = _stepBoundaryShipStates[index];
            if (state.Maneuver is not { } maneuver)
            {
                continue;
            }

            var guidance = BurnGuidanceFor(state);
            var result = ManeuverTransitions.Advance(
                maneuver, state, _shipRuntimes[index].Model, guidance, _stepBoundaryTimeSec, TimeEpsilon);
            if (result.Transitions == ManeuverTransition.None)
            {
                continue;
            }

            EmitManeuverTransitions(state, guidance, result);
            _stepBoundaryShipStates[index] = state with { Maneuver = result.Maneuver };
            anyChanged = true;
        }

        if (anyChanged)
        {
            SyncDisplayToBoundary();
        }

        return anyChanged;
    }

    /// <summary>
    /// События журнала о переходах маневра на границе, в порядке машины фаз: предупреждение
    /// о плане разворота, начало разворота, включение двигателя, предупреждение о незавершённом
    /// к времени приказа развороте. Завершение разворота (<c>AttitudeTurnCompleted</c>)
    /// приходит из шага корабля.
    /// </summary>
    private void EmitManeuverTransitions(ShipState state, BurnGuidance guidance, ManeuverTransitionResult result)
    {
        var maneuver = result.Maneuver;
        var transitions = result.Transitions;

        if ((transitions & ManeuverTransition.LateAtTurnStart) != 0)
        {
            Emit(
                SimEventKind.AutopilotLate,
                state.Side,
                null,
                $"Разворот не успевает к {maneuver.OrderTimeSec:0.###} с: прожиг начнётся около {result.PlannedStartTimeSec:0.###} с.");
        }

        if ((transitions & ManeuverTransition.TurnStarted) != 0 && result.TurnTimeSec > 0)
        {
            Emit(
                SimEventKind.AttitudeTurnStarted,
                state.Side,
                null,
                $"Автопилот начал разворот на {result.TurnTimeSec:0.###} с: цель {guidance.TargetAngleRad:0.######} рад, " +
                $"угловая скорость {state.AngularVelocityRadPerSec:0.######} рад/с.");
        }

        if ((transitions & ManeuverTransition.BurnStarted) != 0)
        {
            var orientationMode = maneuver.Preset == DirectionPreset.Fixed
                ? "удержание заданного угла"
                : "сопровождение направления";
            Emit(
                SimEventKind.BurnStarted,
                state.Side,
                null,
                $"Двигатель включён: прожиг {maneuver.DeltaVTargetMS:0.###} м/с, ориентация — {orientationMode}.");
        }

        if ((transitions & ManeuverTransition.LateAtBurnStart) != 0)
        {
            Emit(
                SimEventKind.AutopilotLate,
                state.Side,
                null,
                "Автопилот не успевает довернуть корпус к заданному времени: прожиг начнётся после доворота.");
        }
    }

    /// <summary>
    /// Спланировать маневр при приёме приказа: направление, время разворота с упреждением
    /// и захватом угловой скорости направления, момент включения двигателя. Для приказа
    /// со временем разворот начинается раньше времени, а для приказа без времени — сразу.
    /// </summary>
    private ShipManeuver BuildManeuver(
        int shipIndex,
        ShipCommand command,
        double orderTimeSec,
        ShipState state,
        bool isImmediate)
    {
        var runtime = _shipRuntimes[shipIndex];
        var model = runtime.Model;
        var (kind, preset, directionRad, deltaVMS, throttle, frameBodyId) = command switch
        {
            BurnCommand burn =>
                (ManeuverKind.Burn, burn.Preset, burn.DirectionRad, burn.DeltaVMS, burn.Throttle, burn.FrameBodyId),
            AttitudeCommand attitude =>
                (ManeuverKind.Attitude, attitude.Preset, attitude.DirectionRad, 0, 1.0, attitude.FrameBodyId),
            _ => throw new InvalidOperationException("Маневр строится только по приказу прожига или доворота."),
        };

        var (direction, directionRate) = PredictDirection(preset, directionRad, frameBodyId, state, orderTimeSec, isImmediate);
        var target = kind == ManeuverKind.Burn && preset != DirectionPreset.Fixed
            ? new BurnGuidance(direction, directionRate)
            : new BurnGuidance(direction, 0);
        var (turnTimeSec, startTimeSec) = ManeuverTransitions.PlanTurn(state, model, target, orderTimeSec, _stepBoundaryTimeSec);
        var turnStartTimeSec = Math.Max(_stepBoundaryTimeSec, orderTimeSec - turnTimeSec);

        return new ShipManeuver
        {
            Kind = kind,
            Preset = preset,
            DirectionRad = direction,
            DeltaVTargetMS = deltaVMS,
            DeltaVRemainingMS = deltaVMS,
            Throttle = throttle,
            OrderTimeSec = orderTimeSec,
            HasDeadline = !isImmediate,
            TurnStartTimeSec = turnStartTimeSec,
            StartTimeSec = startTimeSec,
            Phase = turnStartTimeSec <= _stepBoundaryTimeSec + TimeEpsilon
                ? ManeuverPhase.Turning
                : ManeuverPhase.Waiting,
            FrameBodyId = frameBodyId,
        };
    }

    /// <summary>Поставить маневр на границу и сразу начать разворот, если его время пришло.</summary>
    private ShipState ApplyManeuverAtBoundary(int shipIndex, ShipManeuver maneuver)
    {
        var state = _stepBoundaryShipStates[shipIndex] with { Maneuver = maneuver };
        return maneuver.Phase == ManeuverPhase.Turning ? BeginTurn(shipIndex, state, maneuver) : state;
    }

    /// <summary>
    /// Начать разворот через машину фаз (<see cref="ManeuverTransitions.StartTurn"/>): план по
    /// текущей массе, сдвиг начала прожига, если автопилот не успевает к запрошенному времени,
    /// и события журнала. Вызывается при постановке маневра на границу (приказ с наступившим
    /// временем разворота); завершение разворота и начало прожига найдёт ближайший вызов
    /// <see cref="HandleManeuverBoundaries"/> — тот же проход цикла шагов делает его на этой же
    /// границе.
    /// </summary>
    private ShipState BeginTurn(int shipIndex, ShipState state, ShipManeuver maneuver)
    {
        var guidance = BurnGuidanceFor(state);
        var result = ManeuverTransitions.StartTurn(
            maneuver, state, _shipRuntimes[shipIndex].Model, guidance, _stepBoundaryTimeSec);
        EmitManeuverTransitions(state, guidance, result);
        return state with { Maneuver = result.Maneuver };
    }

    /// <summary>
    /// Цель контура ориентации для шага корабля (тикет 89): у скоростного прожига — живой угол
    /// планетоцентрической скорости относительно доминирующего тела на границе шага, у Fixed,
    /// доворотов и погасших маневров — застывший угол из плана. Тело наведения выбирает мир
    /// своей существующей логикой — доминирующее тело; время берётся именно границей шага,
    /// чтобы частичный шаг на показ давал те же значения, что и коммитимый.
    /// </summary>
    private BurnGuidance BurnGuidanceFor(ShipState state)
    {
        var bodyState = _bodyCatalog.GuidanceStateAt(
            state.Maneuver?.FrameBodyId, state.Motion.PositionM, _stepBoundaryTimeSec);
        return BurnGuidance.Resolve(state.Maneuver, state.Motion, bodyState);
    }

    /// <summary>
    /// Направление пресета на заданное время. «По вектору скорости» отсчитывается от скорости
    /// относительно доминирующего тела, а для приказа со временем — с упреждением на поворот
    /// орбитальной скорости: иначе к моменту прожига направление успело бы уйти на десятки градусов.
    /// Угол поворота берётся по мгновенной угловой скорости орбиты; на круговой орбите это точно,
    /// на вытянутой — приближение. Вместе с углом возвращается и угловая скорость поворота
    /// направления (тикет 89): корпус сопровождает живое направление, поэтому упреждение —
    /// лишь стартовая оценка плана, а не застывшее направление прожига.
    /// </summary>
    private (double AngleRad, double AngularVelocityRadPerSec) PredictDirection(
        DirectionPreset preset,
        double fixedDirectionRad,
        string? frameBodyId,
        ShipState state,
        double targetTimeSec,
        bool isImmediate)
    {
        if (preset == DirectionPreset.Fixed)
        {
            return (fixedDirectionRad, 0);
        }

        var bodyState = _bodyCatalog.GuidanceStateAt(frameBodyId, state.Motion.PositionM, _gameTimeSec);
        var relativePosition = state.Motion.PositionM - bodyState.PositionM;
        var relativeVelocity = state.Motion.VelocityMS - bodyState.VelocityMS;
        var angleRad = Math.Atan2(relativeVelocity.Y, relativeVelocity.X);
        var squaredDistance = relativePosition.LengthSquared;
        var angularRateRadPerSec = squaredDistance > 0
            ? relativePosition.Cross(relativeVelocity) / squaredDistance
            : 0;

        if (!isImmediate && targetTimeSec > _gameTimeSec && squaredDistance > 0)
        {
            angleRad += angularRateRadPerSec * (targetTimeSec - _gameTimeSec);
        }

        if (preset == DirectionPreset.Retrograde)
        {
            angleRad += Math.PI;
        }

        return (ShipDynamics.NormalizeAngle(angleRad), angularRateRadPerSec);
    }

    /// <summary>
    /// Ближайшее внутреннее событие: время приказа, смена фазы маневра или будильник программы
    /// (тикет 88); +∞ — событий нет. Будильник — точное событие: под его момент шаг дробится,
    /// тики программ сюда не входят — они не дробят шаг.
    /// </summary>
    private double NextInternalEventTime()
    {
        var next = double.PositiveInfinity;

        foreach (var pending in _pendingOrders)
        {
            if (pending.DueTimeSec > _stepBoundaryTimeSec + TimeEpsilon && pending.DueTimeSec < next)
            {
                next = pending.DueTimeSec;
            }
        }

        // Будильники программ (тикет 88): точное событие на игровом времени.
        if (_scriptHost?.NextAlarmSec(_stepBoundaryTimeSec) is { } alarmSec && alarmSec < next)
        {
            next = alarmSec;
        }

        for (var index = 0; index < _stepBoundaryShipStates.Length; index++)
        {
            var state = _stepBoundaryShipStates[index];

            // Погибший корабль не создаёт внутренних событий: его маневры сброшены (тикет 66).
            if (state.Destroyed)
            {
                continue;
            }

            // Ручной двигатель горит без отсечки по Δv: точное событие — когда кончится топливо,
            // иначе шаг в часы перепрыгнул бы момент, когда двигатель заглох.
            if (state.Manual is { EngineOn: true, Throttle: > 0 } manualBurn
                && state.Maneuver is not { Phase: ManeuverPhase.Burning })
            {
                var manualModel = _shipRuntimes[index].Model;
                var manualMassFlowKgPerSec = manualModel.MainMassFlowKgPerSecAt(manualBurn.Throttle);
                if (manualMassFlowKgPerSec > 0)
                {
                    var manualTimeToFuelSec = manualModel.MainPropellantKg(state) / manualMassFlowKgPerSec;
                    if (manualTimeToFuelSec > TimeEpsilon)
                    {
                        next = Math.Min(next, _stepBoundaryTimeSec + manualTimeToFuelSec);
                    }
                }
            }

            if (state.Maneuver is not { } maneuver)
            {
                continue;
            }

            // События маневра — у машины фаз: время разворота, время начала прожига, отсечка по Δv и топливу.
            next = Math.Min(next, ManeuverTransitions.NextEventSec(
                maneuver, state, _shipRuntimes[index].Model, _stepBoundaryTimeSec, TimeEpsilon));
        }

        // Срок жизни приманки — такое же точное событие, как смена фазы маневра: без него
        // шаг в часы проскочил бы момент, когда ловушка сгорает.
        foreach (var decoy in _stepBoundaryDecoys)
        {
            if (decoy.ExpiresAtSec > _stepBoundaryTimeSec + TimeEpsilon && decoy.ExpiresAtSec < next)
            {
                next = decoy.ExpiresAtSec;
            }
        }

        // Событие ближе допуска к границе — не событие: его невозможно коммитить
        // (ветка «граница >= stopSec - eps» пропускает коммит), а повторный пересчёт
        // возвращает его же — цикл продвижения крутится без прогресса (тикет 75; диагноз —
        // тикет 74: время отсечки 1.24e-9 с на t ≈ 3.2e7 с округляется обратно в границу).
        // Границу в допуске добирает ветка границы: шаг от неё проведёт маневр через
        // штатное завершение. Тем же правилом защищён прогноз (ShipForecastBuilder).
        return next > _stepBoundaryTimeSec + TimeEpsilon ? next : double.PositiveInfinity;
    }

    /// <summary>
    /// Полный шаг мира от границы: корабли и пробное тело продвигаются вместе. События внутри
    /// шага собираются для журнала; при частичном шаге на показ они отбрасываются.
    /// </summary>
    private WorldStep StepWorld(double stepSec, bool collectEvents)
    {
        ProbeState? probe = null;
        if (_stepBoundaryProbe is { } probeState)
        {
            probe = OrbitPropagator.Step(probeState, _stepBoundaryTimeSec, stepSec, _field);
        }

        var ships = new ShipState[_stepBoundaryShipStates.Length];
        var events = new List<WorldEvent>();
        var resourceExhausted = false;

        // Приманки не маневрируют: единственная сила — то же поле, поэтому шаг тот же.
        var decoys = DecoySystem.StepAll(_stepBoundaryDecoys, _stepBoundaryTimeSec, stepSec, _field).ToList();

        for (var index = 0; index < _stepBoundaryShipStates.Length; index++)
        {
            var state = _stepBoundaryShipStates[index];

            // Погибший корабль не интегрируется: состояние замирает в точке гибели (тикет 66).
            if (state.Destroyed)
            {
                ships[index] = state;
                continue;
            }

            var runtime = _shipRuntimes[index];
            var result = ShipDynamics.Step(
                _stepBoundaryShipStates[index],
                runtime.Model,
                _stepBoundaryTimeSec,
                stepSec,
                _field,
                _config.AttitudeQuantumSec,
                _config.MinimumStepSec,
                _config.ManualThrottleRatePerSec,
                BurnGuidanceFor(_stepBoundaryShipStates[index]));

            ships[index] = result.State;
            resourceExhausted |= result.ResourceExhausted;

            if (!collectEvents)
            {
                continue;
            }

            foreach (var shipEvent in result.Events)
            {
                events.Add(new WorldEvent(
                    runtime.Side,
                    shipEvent.TimeSec,
                    Map(shipEvent.Kind),
                    shipEvent.Message));
            }
        }

        return new WorldStep(probe, ships, decoys, events, resourceExhausted);
    }

    /// <summary>
    /// Сделать полный шаг и сдвинуть границу; события шага попадают в журнал. Если внутри шага
    /// объект пересёк радиус тела (тикет 66), шаг дробится делением пополам до допуска и мир
    /// коммитится на найденный под-шаг: столкновение — точное событие.
    /// </summary>
    private CommitOutcome CommitStep(double stepSec)
    {
        // Датчик логирования (тикет 72): счётчик шагов живёт здесь, чтобы любой вызов
        // CommitStep считался без дублирования на местах вызова.
        _advanceStepCount++;
        StallCommitCount++;
        StallLastCommitSec = stepSec;
        var result = StepWorld(stepSec, collectEvents: true);
        var commitTimeSec = stepSec;
        var hit = CollisionSystem.Find(result.Ships, result.Decoys, CollisionBodiesAt(_stepBoundaryTimeSec + stepSec));
        if (hit is not null)
        {
            commitTimeSec = ResolveImpactSubStep(stepSec);
            result = StepWorld(commitTimeSec, collectEvents: true);
        }

        _stepBoundaryTimeSec += commitTimeSec;
        _stepBoundaryProbe = result.Probe;
        _stepBoundaryShipStates = result.Ships;
        _stepBoundaryDecoys = result.Decoys;
        _probe = result.Probe;
        _shipStates = result.Ships;
        _decoys = [.. result.Decoys];
        _gameTimeSec = _stepBoundaryTimeSec;

        if (hit is not null)
        {
            // Объекты, вошедшие в тело за под-шаг, уничтожаются: корабль замирает, приманка
            // удаляется. Уничтожение мимо границы шага невозможно: проверка шла по состоянию
            // именно на этой границе.
            ApplyDestruction(CollisionSystem.Find(_stepBoundaryShipStates, _stepBoundaryDecoys, CollisionBodiesAt(_stepBoundaryTimeSec))!);
        }

        ExpireDecoys();
        RecordHistory(_stepBoundaryTimeSec);
        ApplySensorEvents(_sensors.Update(
            _stepBoundaryTimeSec,
            commitTimeSec,
            BuildSensorObjects(_stepBoundaryShipStates, _stepBoundaryDecoys),
            _history));

        foreach (var worldEvent in result.Events)
        {
            EmitAt(worldEvent);
        }

        if (hit is not null)
        {
            return CommitOutcome.Collision;
        }

        return result.ResourceExhausted ? CommitOutcome.Resource : CommitOutcome.None;
    }

    /// <summary>
    /// Проверить границу шага: живой объект уже внутри тела — уничтожить немедленно на том же
    /// моменте. Нужно после загрузки состояния с объектом в теле и после дробёных шагов.
    /// </summary>
    private bool ResolveBoundaryCollision()
    {
        var hit = CollisionSystem.Find(
            _stepBoundaryShipStates,
            _stepBoundaryDecoys,
            CollisionBodiesAt(_stepBoundaryTimeSec));
        if (hit is null)
        {
            return false;
        }

        _gameTimeSec = _stepBoundaryTimeSec;
        ApplyDestruction(hit);
        SyncDisplayToBoundary();
        return true;
    }

    /// <summary>
    /// Сжать интервал столкновения делением пополам: от границы шага интегрируются пробные
    /// под-шаги без записи событий, пока интервал не станет меньше допуска. Возвращается
    /// под-шаг, на котором объект уже внутри тела, — на нём мир и коммитится.
    /// </summary>
    private double ResolveImpactSubStep(double stepSec)
    {
        var lo = 0d;
        var hi = stepSec;
        while (hi - lo > CollisionTimeToleranceSec)
        {
            var mid = lo + ((hi - lo) / 2);
            var trial = StepWorld(mid, collectEvents: false);
            var bodies = CollisionBodiesAt(_stepBoundaryTimeSec + mid);
            if (CollisionSystem.Find(trial.Ships, trial.Decoys, bodies) is not null)
            {
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return hi;
    }

    /// <summary>Уничтожить объекты столкновения: корабль замирает с признаком, приманка удаляется.</summary>
    private void ApplyDestruction(CollisionHit hit)
    {
        if (hit.IsShip)
        {
            var shipIndex = hit.ShipIndex;
            var side = _stepBoundaryShipStates[shipIndex].Side;
            _stepBoundaryShipStates[shipIndex] = _stepBoundaryShipStates[shipIndex] with
            {
                Destroyed = true,
                DestroyedByBodyId = hit.BodyId,
                Maneuver = null,
                Manual = null,
            };
            _shipStates[shipIndex] = _stepBoundaryShipStates[shipIndex];
            _trajectoryGenerations[SideIndexOf(side)]++;
            Emit(
                SimEventKind.ShipDestroyed,
                side,
                orderKind: null,
                message: $"Корабль «{_shipRuntimes[shipIndex].Definition.Name}» уничтожен: столкновение с телом «{hit.BodyName}».");
            // Отложенные приказы стороны остаются в очереди: когда придёт их время, они будут
            // отклонены как приказы погибшему кораблю — след в журнале сохранится.
        }
        else
        {
            var decoy = _stepBoundaryDecoys.Single(item => item.Id == hit.DecoyId);
            _stepBoundaryDecoys.Remove(decoy);
            _decoys = [.. _stepBoundaryDecoys];
            Emit(
                SimEventKind.DecoyDestroyed,
                decoy.Side,
                orderKind: null,
                message: $"Приманка «{decoy.Definition.Type}» (№ {decoy.Id}) уничтожена: столкновение с телом «{hit.BodyName}».");
        }
    }

    /// <summary>Тела карты для проверки столкновений на момент: звезда в начале координат, тела из эфемерид.</summary>
    private CollisionBody[] CollisionBodiesAt(double gameTimeSec)
    {
        var bodies = new CollisionBody[_system.Bodies.Count + 1];
        var star = _system.Star;
        bodies[0] = new CollisionBody(star.Id, star.Name, Vec2.Zero, star.RadiusM);

        var ephemerisTime = gameTimeSec + _ephemerisOffsetSec;
        for (var index = 0; index < _system.Bodies.Count; index++)
        {
            var definition = _system.Bodies[index];
            bodies[index + 1] = new CollisionBody(
                definition.Id,
                definition.Name,
                _ephemeris.StateAt(index, ephemerisTime).PositionM,
                definition.RadiusM);
        }

        return bodies;
    }

    /// <summary>
    /// Состояние на запрошенное время — частичный шаг от границы. Граница шага при этом не двигается:
    /// следующий полный шаг снова пойдёт от неё, поэтому траектория не зависит от частоты запросов.
    /// </summary>
    private void SetDisplayAt(double goalSec)
    {
        if (goalSec > _stepBoundaryTimeSec + TimeEpsilon)
        {
            var result = StepWorld(goalSec - _stepBoundaryTimeSec, collectEvents: false);
            _probe = result.Probe;
            _shipStates = result.Ships;
            _decoys = result.Decoys;
            _gameTimeSec = goalSec;
            return;
        }

        SyncDisplayToBoundary();
        _gameTimeSec = Math.Max(goalSec, _stepBoundaryTimeSec);
    }

    /// <summary>
    /// Зафиксировать текущее состояние как границу шага: приказ со временем — точное событие.
    /// Частичный шаг пересчитывается с событиями, иначе доворот или исчерпание RCS, случившиеся
    /// внутри него, остались бы без записи в журнале.
    /// </summary>
    private void EnsureAtBoundary()
    {
        if (Math.Abs(_gameTimeSec - _stepBoundaryTimeSec) <= TimeEpsilon)
        {
            return;
        }

        var result = StepWorld(_gameTimeSec - _stepBoundaryTimeSec, collectEvents: true);
        var elapsedSec = _gameTimeSec - _stepBoundaryTimeSec;

        _stepBoundaryTimeSec = _gameTimeSec;
        _stepBoundaryProbe = result.Probe;
        _stepBoundaryShipStates = result.Ships;
        _stepBoundaryDecoys = result.Decoys;
        _probe = result.Probe;
        _shipStates = result.Ships;
        _decoys = [.. result.Decoys];
        ExpireDecoys();
        RecordHistory(_stepBoundaryTimeSec);
        // Смена картины здесь — следствие приказа клиента, а не шага: отдельной остановки
        // обнаружения не будет, клиент и так только что отдал приказ.
        ApplySensorEvents(_sensors.Update(
            _stepBoundaryTimeSec,
            elapsedSec,
            BuildSensorObjects(_stepBoundaryShipStates, _stepBoundaryDecoys),
            _history), stopAdvance: false);

        foreach (var worldEvent in result.Events)
        {
            EmitAt(worldEvent);
        }
    }

    private void SyncDisplayToBoundary()
    {
        _probe = _stepBoundaryProbe;
        _shipStates = (ShipState[])_stepBoundaryShipStates.Clone();
        _decoys = [.. _stepBoundaryDecoys];
        _gameTimeSec = _stepBoundaryTimeSec;
    }

    /// <summary>Забрать признак «картина изменилась»: событие обнаружения или потери трека.</summary>
    private bool ConsumeDetection()
    {
        if (!_detectionPending)
        {
            return false;
        }

        _detectionPending = false;
        return true;
    }

    private bool TryGetShipIndex(SideId side, out int shipIndex)
    {
        shipIndex = -1;
        for (var index = 0; index < _sides.Length; index++)
        {
            if (_sides[index] == side)
            {
                shipIndex = _shipIndexBySide[index];
                return shipIndex >= 0;
            }
        }

        return false;
    }

    /// <summary>
    /// Общая проверка аргументов прогноза корабля (тикет 52): сторона участвует в сценарии,
    /// у стороны есть корабль, горизонт (если задан) — неотрицательное конечное число.
    /// Выбрасывает английские сообщения: ошибки программы — на английском (AGENTS.md).
    /// </summary>
    private void ValidateForecastArguments(SideId side, double? horizonSec = null, string? horizonParamName = null)
    {
        if (!_knownSides.Contains(side))
        {
            throw new ArgumentException($"Side '{side}' is not part of the scenario.", nameof(side));
        }

        // Прогноз траектории погибшего корабля невозможен: он больше не летит (тикет 66).
        if (TryGetShipIndex(side, out var destroyedIndex) && _shipStates[destroyedIndex].Destroyed)
        {
            throw new InvalidOperationException($"The ship of side '{side}' is destroyed and cannot be predicted.");
        }

        if (!TryGetShipIndex(side, out _))
        {
            throw new InvalidOperationException(
                $"Side '{side}' has no ship: there is nothing to build a trajectory forecast from.");
        }

        if (horizonSec is { } horizon && (!double.IsFinite(horizon) || horizon < 0))
        {
            throw new ArgumentOutOfRangeException(
                horizonParamName ?? nameof(horizon),
                horizon,
                "The forecast horizon must be a non-negative finite number.");
        }
    }

    private int ShipIndexOf(SideId side)
    {
        if (!TryGetShipIndex(side, out var shipIndex))
        {
            throw new InvalidOperationException(
                $"Side '{side}' has no ship: there is nothing to build a trajectory forecast from.");
        }

        return shipIndex;
    }

    private int SideIndexOf(SideId side)
    {
        for (var index = 0; index < _sides.Length; index++)
        {
            if (_sides[index] == side)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Сдвиг поколения траектории стороны и срез кэшей прогнозов от точки изменения. Будущее меняет
    /// только принятый приказ, поэтому после него хвосты считаются заново, а префикс до точки
    /// изменения сохраняется: до неё старая и новая траектории совпадают.
    /// </summary>
    /// <param name="shipIndex">Индекс корабля, чья траектория изменилась.</param>
    /// <param name="changePointGameTimeSec">Момент, с которого хвост прогноза недействителен.</param>
    /// <param name="restartState">
    /// Состояние, с которого хвост начинается заново (граница шага); добавляется узлом в точку
    /// изменения. Null — рестарта на границе нет.
    /// </param>
    /// <param name="tailManeuver">
    /// Маневр, который встанет на последний сохранённый узел: берег от него до начала разворота
    /// инертен и не переинтегрируется. Null — рестарт не в начале разворота.
    /// </param>
    private void InvalidateShipForecast(
        int shipIndex,
        double changePointGameTimeSec,
        ShipState? restartState,
        ShipManeuver? tailManeuver)
    {
        var side = _stepBoundaryShipStates[shipIndex].Side;
        var sideIndex = SideIndexOf(side);
        var generation = ++_trajectoryGenerations[sideIndex];

        foreach (var (_, cache) in _shipForecastCaches)
        {
            if (cache.Side != side)
            {
                continue;
            }

            // Конвейер среза хвоста приказом (тикет 110): три исхода — перезапуск от заданного
            // состояния, хвостовой маневр на последнем сохранённом узле, простое усечение —
            // и подъём поколения полноты живут в ShipForecastCache.SliceTail.
            cache.SliceTail(_shipForecastBuilder, changePointGameTimeSec, restartState, tailManeuver, generation);
        }
    }

    /// <summary>
    /// Предрасчёт с проверкой кэша. Кэш привязан к ревизии состояния, моменту, горизонту и телу
    /// сближения: пока мир не изменился, повторный вопрос возвращает тот же расчёт, а после
    /// изменения состояния прогноз строится заново от текущего момента.
    /// </summary>
    private Prediction PredictCore(double horizonSec, string? approachBodyId)
    {
        if (!double.IsFinite(horizonSec) || horizonSec < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizonSec),
                horizonSec,
                "Горизонт прогноза должен быть неотрицательным конечным числом.");
        }

        if (_probe is not { } probe)
        {
            throw new InvalidOperationException("В мире нет пробного тела: прогноз строить не из чего.");
        }

        var approachBody = approachBodyId is null ? null : _bodyCatalog.Require(approachBodyId);
        var horizonEndSec = _gameTimeSec + horizonSec;
        if (!double.IsFinite(horizonEndSec))
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizonSec),
                horizonSec,
                "Горизонт прогноза выходит за пределы представимого игрового времени.");
        }

        if (_prediction is { } cached
            && cached.Matches(_stateRevision, _gameTimeSec, horizonEndSec, approachBody?.Id))
        {
            return cached;
        }

        var prediction = _forecastBuilder.Compute(
            probe,
            _gameTimeSec,
            horizonSec,
            approachBody,
            ComputeStateHash(ChooseStepSec()),
            _stateRevision);

        _prediction = prediction;
        return prediction;
    }

    /// <summary>
    /// Пометка об изменении состояния мира: увеличивает ревизию и выбрасывает посчитанный прогноз.
    /// Одна точка для всех изменений — продвижения времени и принятых приказов. Кэш скользящего
    /// прогноза корабля не сбрасывается: приказы сами срезают его хвосты (InvalidateShipForecast),
    /// а продвижение времени — скольжение (SlideShipForecastCache).
    /// </summary>
    private void OnStateChanged()
    {
        _stateRevision++;
        _prediction = null;
    }

    private string ComputeStateHash(double stepSec) => StateHash.Compute(
        _world,
        _system,
        _sides,
        _gameTimeSec,
        _seed,
        _ended,
        _probe,
        _stepBoundaryTimeSec,
        _stepBoundaryProbe,
        _shipStates,
        _shipFingerprints,
        _stepBoundaryShipStates,
        _decoys,
        _stepBoundaryDecoys,
        _sensors.States,
        _history,
        BuildPendingOrderSnapshots(),
        stepSec,
        _config);

    /// <summary>
    /// Шаг, с которым движок сделает следующий шаг от границы. Пока автопилот доворачивает корпус,
    /// шаг не больше кванта автопилота: иначе за шаг в часы корпус прокрутился бы много раз.
    /// </summary>
    private double ChooseStepSec()
    {
        var anyObject = false;
        var stepSec = double.PositiveInfinity;

        if (_stepBoundaryProbe is { } probe)
        {
            stepSec = Math.Min(stepSec, _stepRule.Choose(probe.PositionM, _stepBoundaryTimeSec));
            anyObject = true;
        }

        for (var index = 0; index < _stepBoundaryShipStates.Length; index++)
        {
            var state = _stepBoundaryShipStates[index];

            // Погибший корабль из правила шага исключён: его замёрзшее положение у тела
            // иначе сжимало бы шаг до минимума навсегда (тикет 66).
            if (state.Destroyed)
            {
                continue;
            }

            stepSec = Math.Min(stepSec, _stepRule.Choose(state.Motion.PositionM, _stepBoundaryTimeSec));
            anyObject = true;

            if (state.Maneuver is { Phase: ManeuverPhase.Turning }
                && _shipRuntimes[index].Model.RcsPropellantKg(state) > 0)
            {
                stepSec = Math.Min(stepSec, _config.AttitudeQuantumSec);
            }

            // Ручное управление тем же квантом, что и автопилот: реле поворота и движение
            // дросселя не должны проскакивать между границами больших шагов.
            stepSec = ShipDynamics.ApplyManualStepQuantum(state, _shipRuntimes[index].Model, stepSec, _config.AttitudeQuantumSec);
        }

        if (!anyObject)
        {
            return 0;
        }

        // Активная подсистема сенсоров ограничивает шаг своим квантом: иначе на шаге в часы
        // обнаружение проскочило бы между границами, а буфер задержки света стал бы редким.
        if (_sensors.StepQuantumSec(BuildSensorObjects(_stepBoundaryShipStates, _stepBoundaryDecoys)) is { } sensorQuantumSec)
        {
            stepSec = Math.Min(stepSec, sensorQuantumSec);
        }

        return Math.Max(_config.MinimumStepSec, Math.Min(stepSec, _config.MaxStepSec));
    }

    private ShipSnapshot[] BuildShipSnapshots()
    {
        var snapshots = new ShipSnapshot[_shipRuntimes.Length];
        for (var index = 0; index < _shipRuntimes.Length; index++)
        {
            snapshots[index] = BuildShipSnapshot(_shipRuntimes[index], _shipStates[index]);
        }

        return snapshots;
    }

    /// <summary>Сенсорные картины кораблей на момент снимка; порядок совпадает с <see cref="WorldSnapshot.Ships"/>.</summary>
    private SensorSnapshot[] BuildSensorSnapshots()
    {
        var objects = BuildSensorObjects(_shipStates, _decoys);
        var snapshots = new SensorSnapshot[_shipRuntimes.Length];
        for (var index = 0; index < snapshots.Length; index++)
        {
            snapshots[index] = _sensors.Snapshot(index, _gameTimeSec, objects, modelView: true);
        }

        return snapshots;
    }

    /// <summary>Объекты для сенсоров: корабли и приманки с сигнатурами и режимами излучения.</summary>
    private SensorObject[] BuildSensorObjects(
        IReadOnlyList<ShipState> ships,
        IReadOnlyList<DecoyState> decoys)
    {
        var objects = new SensorObject[ships.Count + decoys.Count];

        for (var index = 0; index < ships.Count; index++)
        {
            var state = ships[index];
            var model = _shipRuntimes[index].Model;
            var suite = model.Sensor;
            var (thrustN, _) = ActiveThrust(index, state);
            objects[index] = new SensorObject(
                Id: index,
                Kind: SensorObjectKind.Ship,
                Side: state.Side,
                Motion: state.Motion,
                AngleRad: state.AngleRad,
                LengthM: model.Definition.Hull.EffectiveLengthM,
                Signature: model.Signature,
                ThrustN: thrustN,
                IspSec: model.IspEffectiveS,
                RadarActive: _sensors.StateOf(index).RadarActive,
                EcmMode: _sensors.StateOf(index).EcmMode,
                RadarTransmitPowerW: suite?.Channels.Radar.TransmitPowerW ?? 0,
                RadarAntennaGain: suite?.Channels.Radar.AntennaGain ?? 0,
                Destroyed: state.Destroyed);
        }

        for (var index = 0; index < decoys.Count; index++)
        {
            var decoy = decoys[index];
            objects[ships.Count + index] = new SensorObject(
                Id: decoy.Id,
                Kind: SensorObjectKind.Decoy,
                Side: decoy.Side,
                Motion: decoy.Motion,
                AngleRad: 0,
                LengthM: decoy.Definition.LengthM,
                Signature: decoy.Signature,
                ThrustN: 0,
                IspSec: 0,
                RadarActive: false,
                EcmMode: EcmMode.Off,
                RadarTransmitPowerW: 0,
                RadarAntennaGain: 0);
        }

        return objects;
    }

    /// <summary>
    /// Тяга и удельный импульс на текущем шаге: факел есть в фазе прожига или при ручном
    /// пущенном двигателе (тикет 48).
    /// </summary>
    private (double ThrustN, double IspSec) ActiveThrust(int shipIndex, ShipState state)
    {
        var model = _shipRuntimes[shipIndex].Model;
        var thrustN = model.CurrentThrustN(state);
        return thrustN > 0 ? (thrustN, model.IspEffectiveS) : (0, 0);
    }

    /// <summary>
    /// Записать состояние мира в буфер задержки света: сенсоры возьмут из него положение цели
    /// в момент, когда свет покинул её. Пишутся все объекты: корабли и приманки.
    /// </summary>
    private void RecordHistory(double timeSec)
    {
        var objects = new HistoryObject[_stepBoundaryShipStates.Length + _stepBoundaryDecoys.Count];

        for (var index = 0; index < _stepBoundaryShipStates.Length; index++)
        {
            var state = _stepBoundaryShipStates[index];
            // Погибший корабль не излучает: в буфере задержки света остаётся замёрзшая точка
            // без факела и радара, чтобы индексы объектов не съехали (тикет 66).
            var destroyed = state.Destroyed;
            var (thrustN, _) = destroyed ? (0d, 0d) : ActiveThrust(index, state);
            objects[index] = new HistoryObject(
                index,
                state.Motion,
                state.AngleRad,
                thrustN,
                !destroyed && _sensors.StateOf(index).RadarActive,
                destroyed ? EcmMode.Off : _sensors.StateOf(index).EcmMode);
        }

        for (var index = 0; index < _stepBoundaryDecoys.Count; index++)
        {
            var decoy = _stepBoundaryDecoys[index];
            objects[_stepBoundaryShipStates.Length + index] = new HistoryObject(
                decoy.Id,
                decoy.Motion,
                0,
                0,
                RadarActive: false,
                EcmMode.Off);
        }

        _history.Record(timeSec, objects);
    }

    /// <summary>Убрать сгоревшие приманки на границе шага: срок жизни — точное событие.</summary>
    private void ExpireDecoys()
    {
        for (var index = _stepBoundaryDecoys.Count - 1; index >= 0; index--)
        {
            var decoy = _stepBoundaryDecoys[index];
            if (!decoy.IsExpired(_stepBoundaryTimeSec))
            {
                continue;
            }

            _stepBoundaryDecoys.RemoveAt(index);
            Emit(
                SimEventKind.DecoyExpired,
                decoy.Side,
                orderKind: null,
                message: $"Приманка «{decoy.Definition.Type}» (№ {decoy.Id}) сгорела.");
        }

        if (_decoys.Count != _stepBoundaryDecoys.Count)
        {
            _decoys = [.. _stepBoundaryDecoys];
        }
    }

    /// <summary>События картины: заведён или потерян трек. Обнаружение останавливает продвижение.</summary>
    private void ApplySensorEvents(IReadOnlyList<SensorPictureEvent> events, bool stopAdvance = true)
    {
        foreach (var pictureEvent in events)
        {
            Emit(
                pictureEvent.Detected ? SimEventKind.TrackDetected : SimEventKind.TrackLost,
                pictureEvent.Side,
                orderKind: null,
                pictureEvent.Message);

            if (stopAdvance)
            {
                _detectionPending = true;
            }
        }
    }

    private DecoySnapshot[] BuildDecoySnapshots() => BuildDecoySnapshots(_decoys);

    private static DecoySnapshot[] BuildDecoySnapshots(IReadOnlyList<DecoyState> decoys)
    {
        var snapshots = new DecoySnapshot[decoys.Count];
        for (var index = 0; index < decoys.Count; index++)
        {
            snapshots[index] = decoys[index].ToSnapshot();
        }

        return snapshots;
    }

    private HistoryNodeSnapshot[] BuildHistorySnapshots()
    {
        var nodes = new HistoryNodeSnapshot[_history.Nodes.Count];
        for (var index = 0; index < nodes.Length; index++)
        {
            var node = _history.Nodes[index];
            var objects = new HistoryObjectSnapshot[node.Objects.Count];
            for (var objectIndex = 0; objectIndex < objects.Length; objectIndex++)
            {
                var item = node.Objects[objectIndex];
                objects[objectIndex] = new HistoryObjectSnapshot
                {
                    Id = item.Id,
                    PositionM = item.Motion.PositionM,
                    VelocityMS = item.Motion.VelocityMS,
                    AngleRad = item.AngleRad,
                    ThrustN = item.ThrustN,
                    RadarActive = item.RadarActive,
                    EcmMode = item.EcmMode,
                };
            }

            nodes[index] = new HistoryNodeSnapshot
            {
                TimeSec = node.TimeSec,
                Objects = Array.AsReadOnly(objects),
            };
        }

        return nodes;
    }

    private ShipSnapshot BuildShipSnapshot(ShipRuntime runtime, ShipState state)
    {
        var model = runtime.Model;
        var tanks = new TankSnapshot[state.Tanks.Count];
        for (var index = 0; index < tanks.Length; index++)
        {
            var info = model.TankAt(index);
            tanks[index] = new TankSnapshot
            {
                Index = index,
                ModuleId = info.ModuleId,
                Name = info.Name,
                Propellant = info.Propellant,
                FillKg = state.Tanks[index].FillKg,
                CapacityKg = info.CapacityKg,
                DryMassKg = info.DryMassKg,
                Jettisonable = info.Jettisonable,
                Jettisoned = state.Tanks[index].Jettisoned,
            };
        }

        var (bodyId, bodyName, bodyState, gravitationalParameter) = DominantBody(state.Motion.PositionM);
        var relativeState = new ProbeState(
            state.Motion.PositionM - bodyState.PositionM,
            state.Motion.VelocityMS - bodyState.VelocityMS);
        // Солнечная орбита для горизонта прогноза (тикет 53); про звёздную систему отсчёта —
        // см. doc-комментарий ShipSnapshot.SolarOrbit.
        var star = _system.Star;
        var solarOrbit = ShipOrbit.FromState(
            star.Id,
            star.Name,
            new ProbeState(state.Motion.PositionM, state.Motion.VelocityMS),
            PhysicsConstants.GravitationalConstant * star.MassKg);
        var currentThrustN = model.CurrentThrustN(state);
        var wetMassKg = model.WetMassKg(state);
        var halfTurnPropellantKg = model.RcsHalfTurnPropellantKg(state);

        return new ShipSnapshot
        {
            State = state,
            ShipId = runtime.Definition.Id,
            ShipName = runtime.Definition.Name,
            DefinitionFingerprint = runtime.Definition.Fingerprint,
            Tanks = tanks,
            Performance = new ShipPerformance
            {
                WetMassKg = wetMassKg,
                DryMassKg = model.DryMassKg(state),
                AmmoMassKg = state.AmmoCount * model.AmmoMassPerMissileKg,
                DecoyCount = state.DecoyCount,
                DecoyMassKg = state.DecoyCount * model.DecoyMassPerUnitKg,
                MainPropellantKg = model.MainPropellantKg(state),
                MainPropellantCapacityKg = model.MainPropellantCapacityKg,
                RcsPropellantKg = model.RcsPropellantKg(state),
                RcsPropellantCapacityKg = model.RcsPropellantCapacityKg,
                DeltaVWithJettisonMS = model.DeltaVMS(state, jettisonEmpty: true),
                DeltaVWithoutJettisonMS = model.DeltaVMS(state, jettisonEmpty: false),
                FullThrustTimeSec = model.FullThrustTimeSec(state),
                FullThrustAccelerationMPerS2 = model.FullThrustAccelerationMPerS2(state),
                ThrustN = model.MainThrustN,
                MainMassFlowKgPerSec = model.MainMassFlowKgPerSec,
                MomentOfInertiaKgM2 = model.MomentOfInertiaKgM2(state),
                CurrentThrustN = currentThrustN,
                CurrentAccelerationMPerS2 = wetMassKg > 0 ? currentThrustN / wetMassKg : 0,
                RcsTorqueNm = model.RcsTorqueNm,
                GyroTorqueNm = model.GyroTorqueNm,
                RcsEnabled = state.RcsEnabled,
                RcsMassFlowKgPerSecPerNm = model.Rcs.MassFlowPerTorqueKgPerSecPerNm,
                RcsHalfTurnPropellantKg = halfTurnPropellantKg,
                RcsHalfTurnCount = halfTurnPropellantKg > 0
                    ? model.RcsPropellantKg(state) / halfTurnPropellantKg
                    : 0,
                HullStructuralGLimit = runtime.Definition.Hull.StructuralGLimit,
                HullCrewGLimit = runtime.Definition.Hull.CrewGLimit,
                EngineMaxContinuousSec = model.EngineMaxContinuousSec,
                EngineLifeSec = model.EngineLifeSec,
                MaxTemperatureK = model.MaxTemperatureK,
            },
            DominantBodyId = bodyId,
            RelativeState = relativeState,
            Orbit = ShipOrbit.FromState(bodyId, bodyName, relativeState, gravitationalParameter),
            SolarOrbit = solarOrbit,
        };
    }

    /// <summary>Тело с наибольшим гравитационным ускорением в точке корабля, а не по расстоянию.</summary>
    private (string Id, string Name, BodyState State, double GravitationalParameter) DominantBody(Vec2 positionM)
    {
        var found = _bodyCatalog.DominantBodyAt(positionM, _gameTimeSec);
        return (found.Id, found.Name, found.State, found.GravitationalParameter);
    }

    private IReadOnlyList<PendingOrderSnapshot> BuildPendingOrderSnapshots()
    {
        var ordered = _pendingOrders
            .OrderBy(pending => pending.DueTimeSec)
            .ThenBy(pending => pending.Sequence)
            .ToArray();
        var snapshots = new PendingOrderSnapshot[ordered.Length];
        for (var index = 0; index < ordered.Length; index++)
        {
            var pending = ordered[index];
            snapshots[index] = new PendingOrderSnapshot
            {
                Kind = pending.Order.Kind,
                Side = pending.Order.Side,
                DueGameTimeSec = pending.DueTimeSec,
                ArgumentsJson = pending.Order.Arguments?.ToJsonString(),
            };
        }

        return Array.AsReadOnly(snapshots);
    }

    private BodySnapshot[] BuildBodies()
    {
        var bodyCount = _ephemeris.BodyCount;
        var bodies = new BodySnapshot[bodyCount + 1];
        var star = _system.Star;

        bodies[0] = ToSnapshot(star.Id, star.Name, star.MassKg, star.RadiusM, Vec2.Zero, Vec2.Zero, isStar: true, orbit: null);

        var ephemerisTime = _gameTimeSec + _ephemerisOffsetSec;
        for (var index = 0; index < bodyCount; index++)
        {
            var definition = _system.Bodies[index];
            var state = _ephemeris.StateAt(index, ephemerisTime);

            bodies[index + 1] = ToSnapshot(
                definition.Id,
                definition.Name,
                definition.MassKg,
                definition.RadiusM,
                state.PositionM,
                state.VelocityMS,
                isStar: false,
                orbit: definition.Orbit);
        }

        return bodies;
    }

    private static BodySnapshot ToSnapshot(
        string id,
        string name,
        double massKg,
        double radiusM,
        Vec2 positionM,
        Vec2 velocityMS,
        bool isStar,
        OrbitElements? orbit) =>
        new()
        {
            Id = id,
            Name = name,
            MassKg = massKg,
            RadiusM = radiusM,
            PositionM = positionM,
            VelocityMS = velocityMS,
            IsStar = isStar,
            Orbit = orbit,
        };

    /// <summary>
    /// Конфликтуют ли два вида приказов. Прожиг и доворот делят единственный маневр корабля,
    /// поэтому это одна группа конфликта: новый маневр отменяет прежний любого из этих видов.
    /// Отмена манёвра (тикет 81) отзывает любой заказанный маневр и саму себя.
    /// Остальные виды конфликтуют сами с собой.
    /// </summary>
    private static bool Conflicts(OrderKind newKind, OrderKind pendingKind)
    {
        if (newKind is OrderKind.Burn or OrderKind.Attitude)
        {
            return pendingKind is OrderKind.Burn or OrderKind.Attitude;
        }

        if (newKind is OrderKind.CancelManeuver)
        {
            return pendingKind is OrderKind.Burn or OrderKind.Attitude or OrderKind.CancelManeuver;
        }

        return newKind == pendingKind;
    }

    private static SimEventKind Map(ShipStepEventKind kind) => kind switch
    {
        ShipStepEventKind.TurnCompleted => SimEventKind.AttitudeTurnCompleted,
        ShipStepEventKind.BurnCompleted => SimEventKind.BurnCompleted,
        ShipStepEventKind.BurnCutoffError => SimEventKind.BurnCutoffError,
        ShipStepEventKind.ResourceExhausted => SimEventKind.ResourceExhausted,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Неизвестное событие шага корабля."),
    };

    private void EmitAt(WorldEvent worldEvent) => _timeline.Add(new SimEvent
    {
        Kind = worldEvent.Kind,
        GameTimeSec = worldEvent.TimeSec,
        Side = worldEvent.Side,
        Message = worldEvent.Message,
    });

    private void Emit(SimEventKind kind, SideId? side, OrderKind? orderKind, string? message)
    {
        _timeline.Add(new SimEvent
        {
            Kind = kind,
            GameTimeSec = _gameTimeSec,
            Side = side,
            OrderKind = orderKind,
            Message = message,
        });
    }
}
