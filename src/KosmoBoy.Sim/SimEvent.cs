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

    /// <summary>Приказ применён: пришло его игровое время.</summary>
    OrderApplied = 3,

    /// <summary>Приказ того же вида заменён последним поданным.</summary>
    OrderReplaced = 4,

    /// <summary>Бак сброшен: масса упала скачком, Δv пересчитан.</summary>
    TankJettisoned = 5,

    /// <summary>Автопилот начал разворот корпуса.</summary>
    AttitudeTurnStarted = 6,

    /// <summary>Автопилот довернул корпус и держит направление.</summary>
    AttitudeTurnCompleted = 7,

    /// <summary>Маршевый двигатель включён.</summary>
    BurnStarted = 8,

    /// <summary>Прожиг окончен.</summary>
    BurnCompleted = 9,

    /// <summary>Отсечка по Δv оставила недожжённый остаток.</summary>
    BurnCutoffError = 10,

    /// <summary>Кончился ресурс: маршевое топливо или RCS-топливо.</summary>
    ResourceExhausted = 11,

    /// <summary>Автопилот не успевает довернуть корпус к заданному времени.</summary>
    AutopilotLate = 12,

    /// <summary>Обнаружен новый контакт: в картине стороны появился трек.</summary>
    TrackDetected = 13,

    /// <summary>Контакт потерян: трек удалён из картины стороны.</summary>
    TrackLost = 14,

    /// <summary>Отстрелена приманка: физический объект с массой и сроком жизни.</summary>
    DecoyLaunched = 15,

    /// <summary>Приманка сгорела и исчезла из мира.</summary>
    DecoyExpired = 16,

    /// <summary>Корабль погиб: столкновение с телом карты.</summary>
    ShipDestroyed = 17,

    /// <summary>Приманка погибла: столкновение с телом карты.</summary>
    DecoyDestroyed = 18,

    /// <summary>Будильник программы борткомпьютера сработал (тикет 88).</summary>
    Alarm = 19,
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
