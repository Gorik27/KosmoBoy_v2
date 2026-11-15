namespace KosmoBoy.Sim;

/// <summary>Вид события журнала.</summary>
public enum SimEventKind
{
    /// <summary>Сценарий начат.</summary>
    BattleStarted = 0,

    /// <summary>Бой окончен по правилам сценария.</summary>
    BattleEnded = 1,

    /// <summary>Приказ отклонён и мир не изменён.</summary>
    OrderRejected = 2,
}

/// <summary>
/// Событие журнала: то, что клиенты показывают, а запись боя хранит.
/// Молчаливых отказов нет — отклонение приказа тоже событие.
/// </summary>
public sealed record SimEvent
{
    public required SimEventKind Kind { get; init; }

    public required double GameTimeSec { get; init; }

    public SideId? Side { get; init; }

    public OrderKind? OrderKind { get; init; }

    public string? Message { get; init; }

    /// <summary>Имя вида в данных (snake_case): одно и то же в журнале и в файлах.</summary>
    public string KindName => DataNames.Of(Kind);
}
