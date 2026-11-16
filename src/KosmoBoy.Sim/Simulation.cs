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

/// <summary>Результат шага мира: состояния и события.</summary>
internal readonly record struct WorldStep(
    ProbeState? Probe,
    ShipState[] Ships,
    IReadOnlyList<WorldEvent> Events,
    bool ResourceExhausted);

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
    private const double TimeEpsilon = 1e-9;

    private readonly WorldDefinition _world;
    private readonly StarSystemDefinition _system;
    private readonly IEphemeris _ephemeris;
    private readonly GravityField _field;
    private readonly StepRule _stepRule;
    private readonly ForecastBuilder _forecastBuilder;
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
    private readonly List<PendingOrder> _pendingOrders = [];
    private readonly List<SimEvent> _timeline = [];
    private long _nextOrderSequence;
    private int _returnedEventCount;
    private Prediction? _prediction;
    private readonly Dictionary<SideId, ShipPrediction> _shipPredictions = [];
    private int _stateRevision;

    private double _gameTimeSec;
    private ProbeState? _probe;
    private ShipState[] _shipStates;
    private double _stepBoundaryTimeSec;
    private ProbeState? _stepBoundaryProbe;
    private ShipState[] _stepBoundaryShipStates;
    private bool _detectionPending;
    private bool _ended;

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
        _forecastBuilder = new ForecastBuilder(_stepRule, _field, BodyStateAt, config);
        _shipForecastBuilder = new ShipForecastBuilder(_stepRule, _field, config);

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
            var model = new ShipModel(definition);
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

        _sensors = new SensorSystem(
            _shipRuntimes.Select(runtime => runtime.Model).ToArray(),
            _shipRuntimes.Select(runtime => runtime.Side).ToArray(),
            config,
            _system.Star.EffectiveLuminosityW);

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
            return new AdvanceResult(_gameTimeSec, AdvanceStop.BattleEnded);
        }

        var limit = _world.TimeLimitSeconds;
        var goal = Math.Min(gameTimeSec, limit);
        var stop = AdvanceToTarget(goal);
        if (stop is { } reason)
        {
            return new AdvanceResult(_gameTimeSec, reason);
        }

        if (goal >= limit)
        {
            if (!_ended)
            {
                _ended = true;
                OnStateChanged();
            }

            Emit(SimEventKind.BattleEnded, side: null, orderKind: null, message: "Лимит времени сценария исчерпан.");
            return new AdvanceResult(_gameTimeSec, AdvanceStop.BattleEnded);
        }

        return new AdvanceResult(_gameTimeSec, AdvanceStop.ReachedTarget);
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

        var requiresPlanning = order.Kind is OrderKind.Burn or OrderKind.Attitude;
        var atBoundary = Math.Abs(_gameTimeSec - _stepBoundaryTimeSec) <= TimeEpsilon;
        var timed = order.AtGameTimeSec is not null;
        var model = _shipRuntimes[shipIndex].Model;
        var parseState = atBoundary ? _stepBoundaryShipStates[shipIndex] : _shipStates[shipIndex];

        // Отклонённый приказ не меняет мир: разбор идёт до фиксации момента и до очереди.
        if (!OrderParser.TryParse(order, model, parseState, out var command, out var error))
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
            Sensors = hasShip
                ? _sensors.Snapshot(shipIndex, _gameTimeSec)
                : new SensorSnapshot
                {
                    Side = side,
                    HasSensorModule = false,
                    RadarActive = false,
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
            Probe = _probe,
            Ships = BuildShipSnapshots(),
            Sensors = BuildSensorSnapshots(),
            StepBoundaryGameTimeSec = _stepBoundaryTimeSec,
            StepBoundaryProbe = _stepBoundaryProbe,
            StepBoundaryShips = Array.AsReadOnly((ShipState[])_stepBoundaryShipStates.Clone()),
            PendingOrders = BuildPendingOrderSnapshots(),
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
    /// Это чтение, а не изменение мира; кэш привязан к ревизии состояния.
    /// </summary>
    public ShipPrediction PredictShip(SideId side, double horizonSec)
    {
        if (!_knownSides.Contains(side))
        {
            throw new ArgumentException($"Сторона «{side}» не участвует в сценарии.", nameof(side));
        }

        if (!TryGetShipIndex(side, out var shipIndex))
        {
            throw new InvalidOperationException(
                $"У стороны «{side}» нет корабля: прогноз траектории строить не из чего.");
        }

        if (!double.IsFinite(horizonSec) || horizonSec < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizonSec),
                horizonSec,
                "Горизонт прогноза должен быть неотрицательным конечным числом.");
        }

        var horizonEndSec = _gameTimeSec + horizonSec;
        if (!double.IsFinite(horizonEndSec))
        {
            throw new ArgumentOutOfRangeException(
                nameof(horizonSec),
                horizonSec,
                "Горизонт прогноза выходит за пределы представимого игрового времени.");
        }

        if (_shipPredictions.TryGetValue(side, out var cached)
            && cached.Matches(_stateRevision, side, _gameTimeSec, horizonEndSec))
        {
            return cached;
        }

        var runtime = _shipRuntimes[shipIndex];
        var prediction = _shipForecastBuilder.Compute(
            _shipStates[shipIndex],
            runtime.Model,
            _gameTimeSec,
            horizonSec,
            ComputeStateHash(ChooseStepSec()),
            _stateRevision);

        _shipPredictions[side] = prediction;
        return prediction;
    }

    /// <summary>
    /// Потолок ускорения времени для стороны и причина. На милестоуне 3 сенсоров и оружия нет,
    /// поэтому мир всегда в перелёте; таблица причин появится вместе с подсистемами.
    /// </summary>
    public WarpStatus WarpStatus(SideId side)
    {
        if (!_knownSides.Contains(side))
        {
            throw new ArgumentException($"Сторона «{side}» не участвует в сценарии.", nameof(side));
        }

        return new WarpStatus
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
    /// Продвинуть мир к цели, останавливаясь на событиях: приказах, смене фаз маневра, отсечке,
    /// исчерпании ресурса. Внутри — целые шаги от границы шага и дробление под события.
    /// </summary>
    private AdvanceStop? AdvanceToTarget(double goalSec)
    {
        SyncDisplayToBoundary();
        var advanced = false;
        var stateChanged = false;

        while (true)
        {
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
                var stepSec = ChooseStepSec();
                if (!(stepSec > 0) || _stepBoundaryTimeSec + stepSec > stopSec + TimeEpsilon)
                {
                    break;
                }

                var resource = CommitStep(stepSec);
                advanced = true;
                if (resource)
                {
                    OnStateChanged();
                    return AdvanceStop.Resource;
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
                var resource = CommitStep(stopSec - _stepBoundaryTimeSec);
                advanced = true;
                if (resource)
                {
                    OnStateChanged();
                    return AdvanceStop.Resource;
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
                Emit(
                    SimEventKind.TankJettisoned,
                    order.Side,
                    order.Kind,
                    $"Сброшен бак «{tankInfo.Name}»: масса упала на {massBeforeKg - massAfterKg:0.###} кг, " +
                    $"Δv изменилась с {deltaVBeforeMS:0.###} до {deltaVAfterMS:0.###} м/с, момент инерции пересчитан.");
                break;

            case TankOrderCommand tankOrder:
                _stepBoundaryShipStates[shipIndex] = state with { TankOrder = tankOrder.Tanks };
                Emit(
                    SimEventKind.OrderApplied,
                    order.Side,
                    order.Kind,
                    $"Порядок расхода баков изменён: {string.Join(", ", tankOrder.Tanks)}.");
                break;

            case SensorsCommand sensors:
                _sensors.SetRadarActive(shipIndex, sensors.RadarActive);
                Emit(
                    SimEventKind.OrderApplied,
                    order.Side,
                    order.Kind,
                    sensors.RadarActive
                        ? "Радар включён: излучение теперь видят чужие приёмники облучения."
                        : "Радар выключен: корабль смотрит только пассивными каналами.");
                break;
        }
    }

    /// <summary>
    /// Переходы маневров на границе шага: начало разворота с упреждением, завершение разворота,
    /// включение двигателя. Возвращает истину, если состояние хотя бы одного маневра изменилось;
    /// исчерпание ресурса приходит из шага корабля отдельным признаком.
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

            var updated = maneuver;
            var shipChanged = false;

            if (updated.Phase == ManeuverPhase.Waiting
                && updated.TurnStartTimeSec <= _stepBoundaryTimeSec + TimeEpsilon)
            {
                updated = BeginTurn(index, state, updated).Maneuver!;
                shipChanged = true;
            }

            if (updated.Phase == ManeuverPhase.Turning
                && ShipDynamics.IsAligned(updated.DirectionRad, state.AngleRad, state.AngularVelocityRadPerSec))
            {
                // Доворот мог закончиться раньше оценки. Тогда прожиг начинается по готовности,
                // но не раньше запрошенного времени.
                updated = updated with
                {
                    Phase = ManeuverPhase.Holding,
                    StartTimeSec = Math.Max(updated.OrderTimeSec, _stepBoundaryTimeSec),
                };
                shipChanged = true;
            }

            if (updated.Kind == ManeuverKind.Burn
                && updated.StartTimeSec <= _stepBoundaryTimeSec + TimeEpsilon
                && updated.Phase is ManeuverPhase.Holding or ManeuverPhase.Turning)
            {
                if (ShipDynamics.IsAligned(updated.DirectionRad, state.AngleRad, state.AngularVelocityRadPerSec))
                {
                    updated = updated with { Phase = ManeuverPhase.Burning };
                    Emit(
                        SimEventKind.BurnStarted,
                        state.Side,
                        null,
                        $"Двигатель включён: прожиг {updated.DeltaVTargetMS:0.###} м/с, направление {updated.DirectionRad:0.######} рад.");
                    shipChanged = true;
                }
                else if (updated.HasDeadline && !updated.WarnedLate)
                {
                    updated = updated with { WarnedLate = true };
                    Emit(
                        SimEventKind.AutopilotLate,
                        state.Side,
                        null,
                        "Автопилот не успевает довернуть корпус к заданному времени: прожиг начнётся после доворота.");
                    shipChanged = true;
                }
            }

            if (shipChanged)
            {
                _stepBoundaryShipStates[index] = state with { Maneuver = updated };
                anyChanged = true;
            }
        }

        if (anyChanged)
        {
            SyncDisplayToBoundary();
        }

        return anyChanged;
    }

    /// <summary>
    /// Спланировать маневр при приёме приказа: направление, время разворота с упреждением
    /// и момент включения двигателя. Для приказа со временем разворот начинается раньше времени,
    /// а для приказа без времени — сразу.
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
        var (kind, preset, directionRad, deltaVMS, throttle) = command switch
        {
            BurnCommand burn => (ManeuverKind.Burn, burn.Preset, burn.DirectionRad, burn.DeltaVMS, burn.Throttle),
            AttitudeCommand attitude => (ManeuverKind.Attitude, attitude.Preset, attitude.DirectionRad, 0, 1.0),
            _ => throw new InvalidOperationException("Маневр строится только по приказу прожига или доворота."),
        };

        var direction = PredictDirection(preset, directionRad, state, orderTimeSec, isImmediate);
        var (turnTimeSec, startTimeSec) = PlanTurn(state, model, direction, orderTimeSec);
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
        };
    }

    /// <summary>
    /// Время разворота и момент начала прожига при текущей массе. Если разворот не успевает
    /// к заказу, прожиг начинается позже; для приказа без времени сроком служит «сейчас».
    /// </summary>
    private (double TurnTimeSec, double StartTimeSec) PlanTurn(
        ShipState state,
        ShipModel model,
        double directionRad,
        double orderTimeSec)
    {
        var alphaMaxRadPerS2 = model.RcsTorqueNm / model.MomentOfInertiaKgM2(state);
        var errorRad = ShipDynamics.NormalizeAngle(directionRad - state.AngleRad);
        var turnTimeSec = ShipDynamics.TurnTimeSec(errorRad, state.AngularVelocityRadPerSec, alphaMaxRadPerS2);
        return (turnTimeSec, Math.Max(orderTimeSec, _stepBoundaryTimeSec + turnTimeSec));
    }

    /// <summary>Поставить маневр на границу и сразу начать разворот, если его время пришло.</summary>
    private ShipState ApplyManeuverAtBoundary(int shipIndex, ShipManeuver maneuver)
    {
        var state = _stepBoundaryShipStates[shipIndex] with { Maneuver = maneuver };
        return maneuver.Phase == ManeuverPhase.Turning ? BeginTurn(shipIndex, state, maneuver) : state;
    }

    /// <summary>
    /// Начать разворот: посчитать время разворота по текущей массе и сдвинуть начало прожига,
    /// если автопилот не успевает к запрошенному времени.
    /// </summary>
    private ShipState BeginTurn(int shipIndex, ShipState state, ShipManeuver maneuver)
    {
        var runtime = _shipRuntimes[shipIndex];
        var model = runtime.Model;
        var direction = maneuver.DirectionRad;
        var (turnTimeSec, startTimeSec) = PlanTurn(state, model, direction, maneuver.OrderTimeSec);
        var warnedLate = maneuver.WarnedLate;

        if (maneuver.HasDeadline && startTimeSec > maneuver.OrderTimeSec + 1e-6 && !warnedLate)
        {
            warnedLate = true;
            Emit(
                SimEventKind.AutopilotLate,
                state.Side,
                null,
                $"Разворот не успевает к {maneuver.OrderTimeSec:0.###} с: прожиг начнётся около {startTimeSec:0.###} с.");
        }

        if (turnTimeSec > 0)
        {
            Emit(
                SimEventKind.AttitudeTurnStarted,
                state.Side,
                null,
                $"Автопилот начал разворот на {turnTimeSec:0.###} с: цель {direction:0.######} рад, " +
                $"угловая скорость {state.AngularVelocityRadPerSec:0.######} рад/с.");
        }

        var updated = maneuver with
        {
            DirectionRad = direction,
            TurnStartTimeSec = _stepBoundaryTimeSec,
            StartTimeSec = startTimeSec,
            Phase = turnTimeSec > 0 ? ManeuverPhase.Turning : ManeuverPhase.Holding,
            WarnedLate = warnedLate,
        };

        return state with { Maneuver = updated };
    }

    /// <summary>
    /// Направление пресета на заданное время. «По вектору скорости» отсчитывается от скорости
    /// относительно доминирующего тела, а для приказа со временем — с упреждением на поворот
    /// орбитальной скорости: иначе к моменту прожига направление успело бы уйти на десятки градусов.
    /// Угол поворота берётся по мгновенной угловой скорости орбиты; на круговой орбите это точно,
    /// на вытянутой — приближение, и автопилот доводит корпус по последнему расчёту.
    /// </summary>
    private double PredictDirection(
        DirectionPreset preset,
        double fixedDirectionRad,
        ShipState state,
        double targetTimeSec,
        bool isImmediate)
    {
        if (preset == DirectionPreset.Fixed)
        {
            return fixedDirectionRad;
        }

        var (_, _, bodyState, _) = DominantBody(state.Motion.PositionM);
        var relativePosition = state.Motion.PositionM - bodyState.PositionM;
        var relativeVelocity = state.Motion.VelocityMS - bodyState.VelocityMS;
        var angleRad = Math.Atan2(relativeVelocity.Y, relativeVelocity.X);

        if (!isImmediate && targetTimeSec > _gameTimeSec)
        {
            var squaredDistance = relativePosition.LengthSquared;
            if (squaredDistance > 0)
            {
                var angularRateRadPerSec = relativePosition.Cross(relativeVelocity) / squaredDistance;
                angleRad += angularRateRadPerSec * (targetTimeSec - _gameTimeSec);
            }
        }

        if (preset == DirectionPreset.Retrograde)
        {
            angleRad += Math.PI;
        }

        return ShipDynamics.NormalizeAngle(angleRad);
    }

    /// <summary>Ближайшее внутреннее событие: время приказа или смена фазы маневра; +∞ — событий нет.</summary>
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

        for (var index = 0; index < _stepBoundaryShipStates.Length; index++)
        {
            var state = _stepBoundaryShipStates[index];
            if (state.Maneuver is not { } maneuver)
            {
                continue;
            }

            switch (maneuver.Phase)
            {
                case ManeuverPhase.Waiting:
                    if (maneuver.TurnStartTimeSec > _stepBoundaryTimeSec + TimeEpsilon)
                    {
                        next = Math.Min(next, maneuver.TurnStartTimeSec);
                    }

                    break;

                case ManeuverPhase.Turning:
                case ManeuverPhase.Holding:
                    if (maneuver.Kind == ManeuverKind.Burn
                        && maneuver.StartTimeSec > _stepBoundaryTimeSec + TimeEpsilon)
                    {
                        next = Math.Min(next, maneuver.StartTimeSec);
                    }

                    break;

                case ManeuverPhase.Burning:
                    var model = _shipRuntimes[index].Model;
                    var timeToTargetSec = model.BurnTimeForDeltaVMS(state, maneuver.DeltaVRemainingMS, maneuver.Throttle);
                    if (timeToTargetSec > TimeEpsilon)
                    {
                        next = Math.Min(next, _stepBoundaryTimeSec + timeToTargetSec);
                    }

                    var massFlowKgPerSec = model.MainMassFlowKgPerSecAt(maneuver.Throttle);
                    if (massFlowKgPerSec > 0)
                    {
                        var timeToFuelSec = model.MainPropellantKg(state) / massFlowKgPerSec;
                        if (timeToFuelSec > TimeEpsilon)
                        {
                            next = Math.Min(next, _stepBoundaryTimeSec + timeToFuelSec);
                        }
                    }

                    break;
            }
        }

        return next;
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

        for (var index = 0; index < _stepBoundaryShipStates.Length; index++)
        {
            var runtime = _shipRuntimes[index];
            var result = ShipDynamics.Step(
                _stepBoundaryShipStates[index],
                runtime.Model,
                _stepBoundaryTimeSec,
                stepSec,
                _field,
                _config.AttitudeQuantumSec,
                _config.MinimumStepSec);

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

        return new WorldStep(probe, ships, events, resourceExhausted);
    }

    /// <summary>Сделать полный шаг и сдвинуть границу; события шага попадают в журнал.</summary>
    private bool CommitStep(double stepSec)
    {
        var result = StepWorld(stepSec, collectEvents: true);

        _stepBoundaryTimeSec += stepSec;
        _stepBoundaryProbe = result.Probe;
        _stepBoundaryShipStates = result.Ships;
        _probe = result.Probe;
        _shipStates = result.Ships;
        _gameTimeSec = _stepBoundaryTimeSec;
        _detectionPending |= _sensors.Update(_stepBoundaryTimeSec, stepSec, _stepBoundaryShipStates);

        foreach (var worldEvent in result.Events)
        {
            EmitAt(worldEvent);
        }

        return result.ResourceExhausted;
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
        _probe = result.Probe;
        _shipStates = result.Ships;
        // Смена картины здесь — следствие приказа клиента, а не шага: отдельной остановки
        // обнаружения не будет, клиент и так только что отдал приказ.
        _sensors.Update(_stepBoundaryTimeSec, elapsedSec, _stepBoundaryShipStates);

        foreach (var worldEvent in result.Events)
        {
            EmitAt(worldEvent);
        }
    }

    private void SyncDisplayToBoundary()
    {
        _probe = _stepBoundaryProbe;
        _shipStates = (ShipState[])_stepBoundaryShipStates.Clone();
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

        var approachBody = ResolveApproachBody(approachBodyId);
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

    /// <summary>Тело, к которому прогноз ищет сближения; null — события не ищутся.</summary>
    private EventBody? ResolveApproachBody(string? bodyId)
    {
        if (bodyId is null)
        {
            return null;
        }

        var star = _system.Star;
        if (string.Equals(star.Id, bodyId, StringComparison.Ordinal))
        {
            return new EventBody(star.Id, star.Name, EphemerisIndex: null);
        }

        for (var index = 0; index < _system.Bodies.Count; index++)
        {
            var definition = _system.Bodies[index];
            if (string.Equals(definition.Id, bodyId, StringComparison.Ordinal))
            {
                return new EventBody(definition.Id, definition.Name, index);
            }
        }

        throw new ArgumentException($"Тело «{bodyId}» не найдено в карте «{_system.Id}».");
    }

    /// <summary>Вектор состояния тела на игровое время: звезда покоится, тела берутся из эфемерид.</summary>
    private BodyState BodyStateAt(EventBody body, double gameTimeSec) =>
        body.EphemerisIndex is { } index
            ? _ephemeris.StateAt(index, gameTimeSec + _ephemerisOffsetSec)
            : new BodyState(Vec2.Zero, Vec2.Zero);

    /// <summary>
    /// Пометка об изменении состояния мира: увеличивает ревизию и выбрасывает посчитанный прогноз.
    /// Одна точка для всех изменений — продвижения времени и принятых приказов.
    /// </summary>
    private void OnStateChanged()
    {
        _stateRevision++;
        _prediction = null;
        _shipPredictions.Clear();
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
        _sensors.States,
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
            stepSec = Math.Min(stepSec, _stepRule.Choose(state.Motion.PositionM, _stepBoundaryTimeSec));
            anyObject = true;

            if (state.Maneuver is { Phase: ManeuverPhase.Turning }
                && _shipRuntimes[index].Model.RcsPropellantKg(state) > 0)
            {
                stepSec = Math.Min(stepSec, _config.AttitudeQuantumSec);
            }
        }

        if (!anyObject)
        {
            return 0;
        }

        // Активная подсистема сенсоров ограничивает шаг своим квантом: иначе на шаге в часы
        // обнаружение проскочило бы между границами.
        if (_sensors.StepQuantumSec(_stepBoundaryShipStates) is { } sensorQuantumSec)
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
        var snapshots = new SensorSnapshot[_shipRuntimes.Length];
        for (var index = 0; index < snapshots.Length; index++)
        {
            snapshots[index] = _sensors.Snapshot(index, _gameTimeSec);
        }

        return snapshots;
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

        return new ShipSnapshot
        {
            State = state,
            ShipId = runtime.Definition.Id,
            ShipName = runtime.Definition.Name,
            DefinitionFingerprint = runtime.Definition.Fingerprint,
            Tanks = tanks,
            Performance = new ShipPerformance
            {
                WetMassKg = model.WetMassKg(state),
                DryMassKg = model.DryMassKg(state),
                AmmoMassKg = state.AmmoCount * model.AmmoMassPerMissileKg,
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
            },
            DominantBodyId = bodyId,
            Orbit = ShipOrbit.FromState(bodyId, bodyName, relativeState, gravitationalParameter),
        };
    }

    /// <summary>Тело с наибольшим гравитационным ускорением в точке корабля, а не по расстоянию.</summary>
    private (string Id, string Name, BodyState State, double GravitationalParameter) DominantBody(Vec2 positionM)
    {
        var star = _system.Star;
        var ephemerisTime = _gameTimeSec + _ephemerisOffsetSec;
        var bestId = star.Id;
        var bestName = star.Name;
        var bestState = new BodyState(Vec2.Zero, Vec2.Zero);
        var bestMu = PhysicsConstants.GravitationalConstant * star.MassKg;
        var starDistance = Math.Max(positionM.DistanceTo(Vec2.Zero), 1);
        var bestAcceleration = bestMu / (starDistance * starDistance);

        for (var index = 0; index < _system.Bodies.Count; index++)
        {
            var definition = _system.Bodies[index];
            var state = _ephemeris.StateAt(index, ephemerisTime);
            var mu = PhysicsConstants.GravitationalConstant * definition.MassKg;
            var distance = Math.Max(state.PositionM.DistanceTo(positionM), 1);
            var acceleration = mu / (distance * distance);
            if (acceleration > bestAcceleration)
            {
                bestAcceleration = acceleration;
                bestId = definition.Id;
                bestName = definition.Name;
                bestState = state;
                bestMu = mu;
            }
        }

        return (bestId, bestName, bestState, bestMu);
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

        bodies[0] = ToSnapshot(star.Id, star.Name, star.MassKg, star.RadiusM, Vec2.Zero, Vec2.Zero, isStar: true);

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
                isStar: false);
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
        bool isStar) =>
        new()
        {
            Id = id,
            Name = name,
            MassKg = massKg,
            RadiusM = radiusM,
            PositionM = positionM,
            VelocityMS = velocityMS,
            IsStar = isStar,
        };

    /// <summary>
    /// Конфликтуют ли два вида приказов. Прожиг и доворот делят единственный маневр корабля,
    /// поэтому это одна группа конфликта: новый маневр отменяет прежний любого из этих видов.
    /// Остальные виды конфликтуют сами с собой.
    /// </summary>
    private static bool Conflicts(OrderKind newKind, OrderKind pendingKind)
    {
        if (newKind is OrderKind.Burn or OrderKind.Attitude)
        {
            return pendingKind is OrderKind.Burn or OrderKind.Attitude;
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
