namespace KosmoBoy.Sim;

/// <summary>
/// Узел прогноза корабля: игровой момент, полное состояние в нём и положение относительно тела
/// рамки на время этого узла. Полное состояние нужно карте (положение), а тестам и будущим
/// панелям — ещё и запасы с маневром: прогноз обязан учитывать уже запланированный прожиг,
/// а не только баллистику. Относительное положение нужно интерфейсу, чтобы рисовать линию
/// прогноза вокруг маркера тела рамки, а не в гелиоцентрической системе.
/// </summary>
public readonly record struct ShipPredictionNode(double GameTimeSec, ShipState State, Vec2 RelativePositionM);

/// <summary>
/// Прогноз траектории своего корабля тем же интегратором и тем же правилом шага, что и мир.
/// В отличие от <see cref="Prediction"/> он учитывает маневр корабля: разворот, тягу и расход
/// топлива. Прогноз — чтение, а не изменение мира: в состояние и хеш он не входит.
/// </summary>
public sealed record ShipPrediction
{
    /// <summary>Игровое время, от которого посчитан прогноз.</summary>
    public required double AnchorGameTimeSec { get; init; }

    /// <summary>Хеш состояния мира, от которого посчитан прогноз.</summary>
    public required string AnchorStateHash { get; init; }

    /// <summary>Запрошенный конец горизонта — абсолютное игровое время.</summary>
    public required double HorizonEndGameTimeSec { get; init; }

    /// <summary>До какого момента прогноз действительно посчитан.</summary>
    public required double ComputedUntilGameTimeSec { get; init; }

    /// <summary>Почему расчёт закончился.</summary>
    public required PredictionStop Stop { get; init; }

    /// <summary>Сколько шагов интегратора израсходовано.</summary>
    public required int StepCount { get; init; }

    /// <summary>Узлы по возрастанию времени; первый узел — состояние в начале прогноза.</summary>
    public required IReadOnlyList<ShipPredictionNode> Nodes { get; init; }

    /// <summary>
    /// События, найденные на посчитанном участке, по возрастанию времени. Пусто, если тело сближения
    /// не задано: панель «События» показывает то, что предрасчёт действительно искал, а не догадку.
    /// </summary>
    public required IReadOnlyList<PredictedEvent> Events { get; init; }

    /// <summary>Тело сближения, для которого искались события; null — события на этом прогнозе не искались.</summary>
    public string? ApproachBodyId { get; init; }

    /// <summary>
    /// Тело рамки — тело, в системе отсчёта которого рисуется линия прогноза. Это доминирующее
    /// тело в точке корабля на момент якоря; в худшем случае — звезда системы.
    /// </summary>
    public required string FrameBodyId { get; init; }

    /// <summary>Сторона, чей корабль прогнозируется.</summary>
    public required SideId Side { get; init; }

    /// <summary>Ревизия состояния мира, к которой привязан прогноз; клиенту не нужна.</summary>
    internal int AnchorRevision { get; init; }

    /// <summary>Правда ли, что прогноз короче запрошенного горизонта из-за предела шагов.</summary>
    public bool IsTruncated => Stop == PredictionStop.StepLimit;

    /// <summary>Годится ли прогноз как кэш для того же мира и того же вопроса.</summary>
    internal bool Matches(int stateRevision, SideId side, double anchorGameTimeSec, double horizonEndGameTimeSec) =>
        AnchorRevision == stateRevision
        && Side == side
        && AnchorGameTimeSec == anchorGameTimeSec
        && HorizonEndGameTimeSec == horizonEndGameTimeSec;
}
