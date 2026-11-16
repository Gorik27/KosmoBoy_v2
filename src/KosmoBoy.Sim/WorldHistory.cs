namespace KosmoBoy.Sim;

/// <summary>Состояние объекта мира в узле буфера задержки света.</summary>
internal readonly record struct HistoryObject(
    int Id,
    ProbeState Motion,
    double AngleRad,
    double ThrustN,
    bool RadarActive,
    EcmMode EcmMode);

/// <summary>Узел буфера прошлых состояний в снимке мира: время и объекты на нём.</summary>
public sealed record HistoryNodeSnapshot
{
    public required double TimeSec { get; init; }

    public required IReadOnlyList<HistoryObjectSnapshot> Objects { get; init; }
}

/// <summary>Объект в узле буфера: корабль или приманка с движением и режимами излучения.</summary>
public sealed record HistoryObjectSnapshot
{
    public required int Id { get; init; }

    public required Vec2 PositionM { get; init; }

    public required Vec2 VelocityMS { get; init; }

    public required double AngleRad { get; init; }

    public required double ThrustN { get; init; }

    public required bool RadarActive { get; init; }

    public required EcmMode EcmMode { get; init; }
}

/// <summary>Узел буфера: игровое время и состояния объектов на нём.</summary>
internal sealed record HistoryNode(double TimeSec, IReadOnlyList<HistoryObject> Objects);

/// <summary>
/// Буфер прошлых состояний мира для задержки света. Наблюдатель видит объект там, где тот был
/// <c>R/c</c> назад, поэтому сенсоры берут положение цели из буфера и интерполируют между узлами.
/// Положения тел карты сюда не входят: они берутся из эфемерид на нужный момент.
///
/// Буфер — часть состояния мира: он входит в снимок и в хеш. Ёмкость задаётся конфигом и должна
/// покрывать задержку света: при кванте сенсоров <c>R/(10c)</c> одного светового времени хватает
/// десяти узлов, поэтому умолчания 64 узлов достаточно с запасом.
/// </summary>
internal sealed class WorldHistory
{
    private readonly int _capacity;
    private readonly List<HistoryNode> _nodes = [];

    public WorldHistory(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
    }

    public IReadOnlyList<HistoryNode> Nodes => _nodes;

    /// <summary>Записать состояние объектов на текущей границе шага.</summary>
    public void Record(double timeSec, IReadOnlyList<HistoryObject> objects)
    {
        ArgumentNullException.ThrowIfNull(objects);

        var node = new HistoryNode(timeSec, [.. objects]);
        if (_nodes.Count > 0 && _nodes[^1].TimeSec >= timeSec)
        {
            _nodes[^1] = node;
        }
        else
        {
            _nodes.Add(node);
        }

        while (_nodes.Count > _capacity)
        {
            _nodes.RemoveAt(0);
        }
    }

    /// <summary>
    /// Состояние объекта на заданный момент с линейной интерполяцией между узлами. За границами
    /// буфера берётся крайний узел: так первый контакт не теряется, а задержка честно укорачивается.
    /// </summary>
    public bool TrySample(int objectId, double timeSec, out HistoryObject sample, out double sampledTimeSec)
    {
        sample = default;
        sampledTimeSec = timeSec;

        if (_nodes.Count == 0)
        {
            return false;
        }

        if (timeSec <= _nodes[0].TimeSec)
        {
            return TryTake(_nodes[0], objectId, out sample, out sampledTimeSec);
        }

        if (timeSec >= _nodes[^1].TimeSec)
        {
            return TryTake(_nodes[^1], objectId, out sample, out sampledTimeSec);
        }

        var upper = 1;
        while (upper < _nodes.Count && _nodes[upper].TimeSec < timeSec)
        {
            upper++;
        }

        var lower = upper - 1;
        var before = _nodes[lower];
        var after = _nodes[upper];

        if (!TryFind(after, objectId, out var to) || !TryFind(before, objectId, out var from))
        {
            return TryTake(after, objectId, out sample, out sampledTimeSec);
        }

        var span = after.TimeSec - before.TimeSec;
        var fraction = span > 0 ? (timeSec - before.TimeSec) / span : 0;
        sample = new HistoryObject(
            objectId,
            new ProbeState(
                Lerp(from.Motion.PositionM, to.Motion.PositionM, fraction),
                Lerp(from.Motion.VelocityMS, to.Motion.VelocityMS, fraction)),
            InterpolateAngle(from.AngleRad, to.AngleRad, fraction),
            from.ThrustN + ((to.ThrustN - from.ThrustN) * fraction),
            to.RadarActive,
            to.EcmMode);
        sampledTimeSec = timeSec;
        return true;
    }

    private static bool TryTake(HistoryNode node, int objectId, out HistoryObject sample, out double sampledTimeSec)
    {
        if (TryFind(node, objectId, out sample))
        {
            sampledTimeSec = node.TimeSec;
            return true;
        }

        sampledTimeSec = node.TimeSec;
        return false;
    }

    private static bool TryFind(HistoryNode node, int objectId, out HistoryObject sample)
    {
        foreach (var item in node.Objects)
        {
            if (item.Id == objectId)
            {
                sample = item;
                return true;
            }
        }

        sample = default;
        return false;
    }

    private static Vec2 Lerp(Vec2 from, Vec2 to, double fraction) => new(
        from.X + ((to.X - from.X) * fraction),
        from.Y + ((to.Y - from.Y) * fraction));

    private static double InterpolateAngle(double from, double to, double fraction)
    {
        var delta = to - from;
        while (delta > Math.PI)
        {
            delta -= 2 * Math.PI;
        }

        while (delta <= -Math.PI)
        {
            delta += 2 * Math.PI;
        }

        return from + (delta * fraction);
    }
}
