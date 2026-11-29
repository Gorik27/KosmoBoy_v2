namespace KosmoBoy.Sim;

/// <summary>
/// Кэш скользящего прогноза корабля (тикет 40): посчитанные узлы и события от якоря до покрытия,
/// которое карта доращивает шаг за шагом. Каждый вызов <c>Simulation.PredictShip</c> скользит
/// кэшем к текущему моменту (прошедшие узлы выбрасываются) и продлевает его от последнего узла;
/// пересчитывать линию с нуля не нужно.
///
/// Узлы хранятся с относительными положениями, выровненными на текущее тело рамки: при смене
/// тела рамки <c>ShipForecastBuilder.RebaseFrameBody</c> пересчитывает их по эфемеридам, не
/// переинтегрируя траекторию.
/// </summary>
internal sealed class ShipForecastCache
{
    /// <summary>Сторона, чей корабль прогнозируется; часть ключа кэша.</summary>
    public required SideId Side { get; init; }

    /// <summary>Тело сближения, для которого искались события; null — события не ищутся; часть ключа кэша.</summary>
    public required string? ApproachBodyId { get; init; }

    /// <summary>Тело рамки, в системе отсчёта которого построены все узлы кэша (тикет 93).</summary>
    public required EventBody FrameBody { get; set; }

    /// <summary>Узлы по возрастанию времени; первый — состояние на якоре, последний — край покрытия.</summary>
    public List<ShipPredictionNode> Nodes { get; } = [];

    /// <summary>События по возрастанию времени; выбрасываются вместе с хвостом узлов.</summary>
    public List<PredictedEvent> Events { get; } = [];

    /// <summary>Покрытие: до какого игрового момента кэш действительно посчитан (край последнего узла).</summary>
    public double CoveredUntilGameTimeSec { get; set; }

    /// <summary>Конец горизонта последнего запрошенного расчёта; нужен, чтобы понять, что покрытие уже достигало горизонта.</summary>
    public double LastHorizonEndGameTimeSec { get; set; }

    /// <summary>
    /// Поколение траектории, при котором покрытие в последний раз достигало запрошенного горизонта.
    /// Пока оно отстаёт от текущего поколения, хвост после изменения траектории ещё недостроен.
    /// </summary>
    public int CompleteGeneration { get; set; }

    /// <summary>Чем закончилось последнее продление.</summary>
    public PredictionStop LastStop { get; set; } = PredictionStop.ReachedHorizon;

    /// <summary>
    /// Тело, с которым траектория столкнулась (тикет 67); null — столкновения нет и хвост
    /// продолжает доращиваться. Пока не null, продление за точку столкновения не возобновляется.
    /// </summary>
    public EventBody? ImpactBody { get; set; }

    /// <summary>Сколько шагов израсходовало последнее продление.</summary>
    public int LastStepCount { get; set; }

    /// <summary>
    /// Ключ пересборки (тикет 81): строка-подпись входов, меняющих траекторию без смены
    /// поколения мира — например, параметры виртуального маневра предпросмотра узла.
    /// Смена ключа между вызовами означает, что кэш обязан быть пересобран с якоря.
    /// null — обычная линия, живёт на поколениях.
    /// </summary>
    public string? RebuildKey { get; set; }
}
