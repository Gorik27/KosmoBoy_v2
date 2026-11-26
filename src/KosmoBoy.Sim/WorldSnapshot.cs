namespace KosmoBoy.Sim;

/// <summary>Истинное состояние мира: источник сохранения, тестов и отладочного слоя показа.</summary>
public sealed record WorldSnapshot
{
    public const int CurrentFormatVersion = 4;

    public required int FormatVersion { get; init; }

    /// <summary>Игровое время, на которое запрошено состояние. Может лежать между границами полных шагов.</summary>
    public required double GameTimeSec { get; init; }

    public required ulong Seed { get; init; }

    public required string ScenarioId { get; init; }

    public required string ScenarioFingerprint { get; init; }

    public required string SystemId { get; init; }

    public required string SystemFingerprint { get; init; }

    public required IReadOnlyList<SideId> Sides { get; init; }

    /// <summary>
    /// Поколения траекторий по сторонам, в порядке <see cref="Sides"/>: счётчик, который растёт при
    /// каждом изменении будущей траектории стороны (принятый приказ прожига, разворота, сброса
    /// бака, порядок баков, отстрел приманки). Продвижение времени и сенсорная картина поколение
    /// не поднимают. Прогноз, чьё поколение меньше, догоняет изменённый мир и показывается
    /// «устаревшим», пока не достроит хвост.
    /// </summary>
    public required IReadOnlyList<int> TrajectoryGenerations { get; init; }

    /// <summary>Пробное тело на момент снимка; null — в мире нет пробного тела.</summary>
    public required ProbeState? Probe { get; init; }

    /// <summary>Корабли сторон на момент снимка; порядок совпадает с порядком сторон.</summary>
    public required IReadOnlyList<ShipSnapshot> Ships { get; init; }

    /// <summary>
    /// Приманки в мире на момент снимка: физические объекты, а не отметки. Живут по сроку,
    /// не маневрируют и станут целью оружия, когда оно появится.
    /// </summary>
    public required IReadOnlyList<DecoySnapshot> Decoys { get; init; }

    /// <summary>
    /// Сенсорные картины сторон — объявленное состояние подсистемы сенсоров: режим радара и треки.
    /// Порядок совпадает с <see cref="Ships"/>: картина принадлежит кораблю стороны.
    /// </summary>
    public required IReadOnlyList<SensorSnapshot> Sensors { get; init; }

    /// <summary>
    /// Время последней границы полного шага — якорь расчёта. Следующий шаг движок делает
    /// именно отсюда, поэтому граница входит в состояние мира и в его хеш.
    /// </summary>
    public required double StepBoundaryGameTimeSec { get; init; }

    /// <summary>Состояние пробного тела на границе полного шага: то, с чего начнётся следующий шаг.</summary>
    public required ProbeState? StepBoundaryProbe { get; init; }

    /// <summary>Состояние кораблей на границе полного шага, без производных величин.</summary>
    public required IReadOnlyList<ShipState> StepBoundaryShips { get; init; }

    /// <summary>Приманки на границе полного шага: с них начнётся следующий шаг.</summary>
    public required IReadOnlyList<DecoySnapshot> StepBoundaryDecoys { get; init; }

    /// <summary>
    /// Буфер прошлых состояний для задержки света: узлы, из которых сенсоры берут положение
    /// цели в момент, когда свет покинул её. Часть состояния мира и потому входит в сохранение.
    /// </summary>
    public required IReadOnlyList<HistoryNodeSnapshot> History { get; init; }

    /// <summary>Приказы, ждущие своего момента; порядок — по времени применения, затем по подаче.</summary>
    public required IReadOnlyList<PendingOrderSnapshot> PendingOrders { get; init; }

    /// <summary>
    /// Объявленное состояние расписаний программ борткомпьютеров: будильники и тики (тикет 88).
    /// В хеш состояния не входит: при повторном прогоне расписание выводится заново из программ.
    /// </summary>
    public required IReadOnlyList<ScriptProgramScheduleSnapshot> Scripts { get; init; }

    /// <summary>Шаг, с которым движок сделает следующий шаг от границы; 0 — интегрировать нечего.</summary>
    public required double StepSec { get; init; }

    /// <summary>Тела карты на момент снимка, первым идёт звезда. Положения — из эфемерид, не из интегратора.</summary>
    public required IReadOnlyList<BodySnapshot> Bodies { get; init; }

    public required bool Ended { get; init; }

    /// <summary>Короткий хеш канонической формы состояния: 16 hex-цифр в нижнем регистре.</summary>
    public required string StateHash { get; init; }
}
