namespace KosmoBoy.Sim;

/// <summary>
/// Единственный фасад симуляции: его интерфейс и есть граница мира.
/// Интерфейс, консоль, тесты, ИИ и скрипты — равноправные клиенты этого класса;
/// другого способа прочитать мир или изменить его нет.
///
/// Милестоун 1: мир из данных — звёздная система, эфемериды тел, суммарное поле с гашением,
/// симплектический интегратор и шаг от состояния мира. Мир меняется приказами; пока приказов,
/// меняющих движение, нет, — движется только пробное тело, и только по инерции.
///
/// Шаг симуляции не зависит ни от множителя ускорения, ни от того, как часто клиент спрашивает
/// состояние. Полные шаги сдвигают состояние на границе шага; состояние на запрошенное время
/// получается одним частичным шагом от этой границы и при следующем вызове пересчитывается.
/// Граница полного шага входит в снимок и в хеш состояния: два мира с одинаковым снимком
/// продолжат одинаково, а частота кадров и множитель не меняют траекторию.
/// </summary>
public sealed class Simulation
{
    private readonly WorldDefinition _world;
    private readonly StarSystemDefinition _system;
    private readonly IEphemeris _ephemeris;
    private readonly GravityField _field;
    private readonly SimulationConfig _config;
    private readonly double _ephemerisOffsetSec;
    private readonly ulong _seed;
    private readonly SideId[] _sides;
    private readonly HashSet<SideId> _knownSides;
    private readonly List<SimEvent> _timeline = [];
    private int _returnedEventCount;

    private double _gameTimeSec;
    private ProbeState? _probe;
    private double _stepBoundaryTimeSec;
    private ProbeState? _stepBoundaryProbe;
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

        _sides = new SideId[world.Sides.Count];
        for (var index = 0; index < world.Sides.Count; index++)
        {
            _sides[index] = new SideId(world.Sides[index].Id);
        }

        _knownSides = [.. _sides];

        if (world.Probe is { } probeDefinition)
        {
            _probe = probeDefinition.Resolve(_system, _ephemeris, _ephemerisOffsetSec);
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
    /// Досрочный возврат означает остановку (окончание боя); повторный вызов продолжает к той же цели.
    /// Время цели не дробит полные шаги: они идут от границы шага, а состояние на цель получается
    /// частичным шагом, который не меняет дальнейшую траекторию.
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

        if (gameTimeSec >= _world.TimeLimitSeconds)
        {
            AdvanceToTarget(_world.TimeLimitSeconds);
            _ended = true;
            Emit(SimEventKind.BattleEnded, side: null, orderKind: null, message: "Лимит времени сценария исчерпан.");
            return new AdvanceResult(_gameTimeSec, AdvanceStop.BattleEnded);
        }

        AdvanceToTarget(gameTimeSec);
        return new AdvanceResult(_gameTimeSec, AdvanceStop.ReachedTarget);
    }

    /// <summary>Единственный способ изменить мир: приказ, отданный данными.</summary>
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

        Emit(
            SimEventKind.OrderRejected,
            order.Side,
            order.Kind,
            $"Приказ «{DataNames.Of(order.Kind)}» не поддерживается на этом этапе: мир не изменён.");
    }

    /// <summary>Сенсорная картина стороны. Истинных положений чужих объектов здесь нет.</summary>
    public Observation Observe(SideId side)
    {
        if (!_knownSides.Contains(side))
        {
            throw new ArgumentException($"Сторона «{side}» не участвует в сценарии.", nameof(side));
        }

        return new Observation { Side = side, GameTimeSec = _gameTimeSec };
    }

    /// <summary>Истинное состояние мира: сохранение, тесты, отладочный слой показа.</summary>
    public WorldSnapshot Snapshot()
    {
        var stepSec = ChooseStepSec();
        var stateHash = StateHash.Compute(
            _world,
            _system,
            _sides,
            _gameTimeSec,
            _seed,
            _ended,
            _probe,
            _stepBoundaryTimeSec,
            _stepBoundaryProbe,
            stepSec,
            _config);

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
            StepBoundaryGameTimeSec = _stepBoundaryTimeSec,
            StepBoundaryProbe = _stepBoundaryProbe,
            StepSec = stepSec,
            Bodies = Array.AsReadOnly(BuildBodies()),
            Ended = _ended,
            StateHash = stateHash,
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
    /// Продвинуть состояние целыми шагами, не переходя цель, и получить состояние на цели
    /// одним частичным шагом. Целые шаги идут только от границы шага, поэтому их
    /// последовательность не зависит от того, какие цели называл клиент.
    /// </summary>
    private void AdvanceToTarget(double targetSec)
    {
        if (_probe is not null)
        {
            while (true)
            {
                var stepSec = ChooseStepSec();
                if (!(stepSec > 0) || _stepBoundaryTimeSec + stepSec > targetSec)
                {
                    break;
                }

                _stepBoundaryProbe = Integrate(_stepBoundaryProbe!.Value, _stepBoundaryTimeSec, stepSec);
                _stepBoundaryTimeSec += stepSec;
            }

            var remainderSec = targetSec - _stepBoundaryTimeSec;
            _probe = remainderSec > 0
                ? Integrate(_stepBoundaryProbe!.Value, _stepBoundaryTimeSec, remainderSec)
                : _stepBoundaryProbe;
        }

        _gameTimeSec = targetSec;
    }

    private ProbeState Integrate(ProbeState state, double startTimeSec, double stepSec)
    {
        var position = state.PositionM;
        var velocity = state.VelocityMS;

        SymplecticIntegrator.Step(ref position, ref velocity, startTimeSec, stepSec, _field);

        return new ProbeState(position, velocity);
    }

    /// <summary>
    /// Правило шага: <c>dt = min(κ / max_i ω_i, 6 ч)</c>, где <c>ω_i = sqrt(μ_i / r_i³)</c> —
    /// угловая скорость круговой орбиты у тела i. Шаг считается от границы полного шага,
    /// то есть из состояния, с которого движок действительно начнёт следующий шаг.
    /// </summary>
    private double ChooseStepSec()
    {
        if (_stepBoundaryProbe is not { } probe)
        {
            return 0;
        }

        var position = probe.PositionM;
        var ephemerisTime = _stepBoundaryTimeSec + _ephemerisOffsetSec;
        var maxAngularRate = AngularRate(_system.Star.MassKg, _system.Star.RadiusM, position.Length);

        for (var index = 0; index < _ephemeris.BodyCount; index++)
        {
            var body = _system.Bodies[index];
            var distance = position.DistanceTo(_ephemeris.StateAt(index, ephemerisTime).PositionM);
            maxAngularRate = Math.Max(maxAngularRate, AngularRate(body.MassKg, body.RadiusM, distance));
        }

        if (!(maxAngularRate > 0) || !double.IsFinite(maxAngularRate))
        {
            return _config.MaxStepSec;
        }

        var stepSec = Math.Min(_config.Kappa / maxAngularRate, _config.MaxStepSec);
        return Math.Max(1e-3, stepSec);
    }

    /// <summary>Угловая скорость круговой орбиты у тела; внутри радиуса тела расстояние не уменьшается.</summary>
    private static double AngularRate(double massKg, double radiusM, double distanceM)
    {
        var distance = Math.Max(distanceM, radiusM);
        var gravitationalParameter = PhysicsConstants.GravitationalConstant * massKg;
        return Math.Sqrt(gravitationalParameter / (distance * distance * distance));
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
