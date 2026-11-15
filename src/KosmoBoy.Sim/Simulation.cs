namespace KosmoBoy.Sim;

/// <summary>
/// Единственный фасад симуляции: его интерфейс и есть граница мира.
/// Интерфейс, консоль, тесты, ИИ и скрипты — равноправные клиенты этого класса;
/// другого способа прочитать мир или изменить его нет.
///
/// Состояние милестоуна 0: физики ещё нет — время просто продвигается, а мир состоит
/// из сценария, его сторон и правил окончания. Каркас доказывает шов, а не механику:
/// его тесты — повторяемость (T21), отказ приказа без изменения мира и отсутствие
/// обращений к часам, файлам и сети в расчёте.
/// </summary>
public sealed class Simulation
{
    private readonly WorldDefinition _world;
    private readonly ulong _seed;
    private readonly SideId[] _sides;
    private readonly HashSet<SideId> _knownSides;
    private readonly List<SimEvent> _timeline = [];
    private int _returnedEventCount;
    private double _gameTimeSec;
    private bool _ended;

    private Simulation(WorldDefinition world, ulong seed)
    {
        _world = world;
        _seed = seed;
        _sides = new SideId[world.Sides.Count];
        for (var index = 0; index < world.Sides.Count; index++)
        {
            _sides[index] = new SideId(world.Sides[index].Id);
        }

        _knownSides = [.. _sides];
    }

    /// <summary>Создать мир по сценарию и зерну случайности.</summary>
    public static Simulation Create(WorldDefinition world, ulong seed)
    {
        ArgumentNullException.ThrowIfNull(world);
        world.Validate();

        var simulation = new Simulation(world, seed);
        simulation.Emit(SimEventKind.BattleStarted, side: null, orderKind: null, message: null);
        return simulation;
    }

    public double GameTimeSec => _gameTimeSec;

    /// <summary>
    /// Проиграть мир до указанного игрового времени. Шаг выбирает движок, клиент задаёт цель.
    /// Досрочный возврат означает остановку (окончание боя); повторный вызов продолжает к той же цели.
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
            _gameTimeSec = _world.TimeLimitSeconds;
            _ended = true;
            Emit(SimEventKind.BattleEnded, side: null, orderKind: null, message: "Лимит времени сценария исчерпан.");
            return new AdvanceResult(_gameTimeSec, AdvanceStop.BattleEnded);
        }

        _gameTimeSec = gameTimeSec;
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
        var stateHash = StateHash.Compute(_world, _sides, _gameTimeSec, _seed, _ended);

        return new WorldSnapshot
        {
            FormatVersion = WorldSnapshot.CurrentFormatVersion,
            GameTimeSec = _gameTimeSec,
            Seed = _seed,
            ScenarioId = _world.Id,
            ScenarioFingerprint = _world.Fingerprint,
            Sides = Array.AsReadOnly(_sides),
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
