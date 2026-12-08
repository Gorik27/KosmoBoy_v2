namespace KosmoBoy.Sim;

/// <summary>
/// Каталог тел карты (тикет 124): одно место свёртки «звезда или планета» для ядра. Владеет
/// картой, эфемеридами и сдвигом эфемеридного времени; создаётся в конструкторе
/// <see cref="Simulation"/> и передаётся <see cref="ShipForecastBuilder"/>. Только читает:
/// мир остаётся прежним. Ориентир по доступности и стилю — <see cref="DominantBodySearch"/>.
/// </summary>
internal sealed class BodyCatalog
{
    private readonly StarSystemDefinition _system;
    private readonly IEphemeris _ephemeris;
    private readonly double _ephemerisOffsetSec;

    public BodyCatalog(StarSystemDefinition system, IEphemeris ephemeris, double ephemerisOffsetSec)
    {
        _system = system;
        _ephemeris = ephemeris;
        _ephemerisOffsetSec = ephemerisOffsetSec;
        StarBody = new EventBody(system.Star.Id, system.Star.Name, EphemerisIndex: null);
        Bodies = [.. system.Bodies.Select((definition, index) => new EventBody(definition.Id, definition.Name, index))];
    }

    /// <summary>Звезда карты: покоится в начале координат, индекса эфемерид не имеет.</summary>
    public EventBody StarBody { get; }

    /// <summary>Тела карты с индексами эфемерид, в порядке карты.</summary>
    public IReadOnlyList<EventBody> Bodies { get; }

    /// <summary>
    /// Тело карты по идентификатору без ошибки: идентификатор null или неизвестный — тела нет (null).
    /// </summary>
    public EventBody? Find(string? bodyId)
    {
        if (bodyId is null)
        {
            return null;
        }

        return StarBody.Id == bodyId ? StarBody : Bodies.FirstOrDefault(body => body.Id == bodyId);
    }

    /// <summary>
    /// Тело карты по идентификатору, обязательное: неизвестный идентификатор — ошибка аргумента
    /// с идентификатором тела и идентификатором карты в тексте.
    /// </summary>
    public EventBody Require(string bodyId)
    {
        return Find(bodyId)
            ?? throw new ArgumentException($"Unknown body id '{bodyId}' in system '{_system.Id}'.");
    }

    /// <summary>
    /// Вектор состояния тела на игровое время: звезда покоится в начале координат, планета —
    /// эфемериды со сдвигом времени.
    /// </summary>
    public BodyState StateAt(EventBody body, double gameTimeSec) =>
        body.EphemerisIndex is { } index
            ? _ephemeris.StateAt(index, gameTimeSec + _ephemerisOffsetSec)
            : new BodyState(Vec2.Zero, Vec2.Zero);

    /// <summary>
    /// Доминирующее тело в точке на момент (тикет 67): то же правило
    /// <see cref="DominantBodySearch.Find"/> — наибольшее ускорение <c>μ/r²</c>, в худшем
    /// случае звезда.
    /// </summary>
    public DominantBodyChoice DominantBodyAt(Vec2 positionM, double gameTimeSec) =>
        DominantBodySearch.Find(_system, _ephemeris, _ephemerisOffsetSec, positionM, gameTimeSec);

    /// <summary>Тело наведения пресета (тикет 137): заданное в приказе тело отсчёта
    /// (<c>frame_body_id</c>), иначе — доминирующее тело в точке, как у приказов без тела.
    /// Один выбор для мира и прогноза: тела наведения не могут разойтись (ADR 0006).
    /// Неизвестный идентификатор сюда не доходит: разбор приказа его отвергает.</summary>
    public BodyState GuidanceStateAt(string? frameBodyId, Vec2 positionM, double gameTimeSec) =>
        Find(frameBodyId) is { } body
            ? StateAt(body, gameTimeSec)
            : DominantBodyAt(positionM, gameTimeSec).State;

    /// <summary>Радиус тела карты: звезды или планеты.</summary>
    public double RadiusM(EventBody body) =>
        body.EphemerisIndex is { } index ? _system.Bodies[index].RadiusM : _system.Star.RadiusM;

    /// <summary>Гравитационный параметр тела карты: звезды или планеты.</summary>
    public double GravitationalParameter(EventBody body) =>
        body.EphemerisIndex is { } index
            ? PhysicsConstants.GravitationalConstant * _system.Bodies[index].MassKg
            : PhysicsConstants.GravitationalConstant * _system.Star.MassKg;
}
