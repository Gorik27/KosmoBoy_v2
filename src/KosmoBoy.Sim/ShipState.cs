namespace KosmoBoy.Sim;

/// <summary>Состояние одного бака: остаток и признак сброса.</summary>
public readonly record struct TankState(double FillKg, bool Jettisoned);

/// <summary>Вид маневра: прожиг маршевым двигателем или только доворот корпуса.</summary>
public enum ManeuverKind
{
    Burn,
    Attitude,
}

/// <summary>Фаза маневра: ожидание, разворот, удержание, прожиг, завершение.</summary>
public enum ManeuverPhase
{
    /// <summary>Маневр принят, но время начала разворота ещё не пришло.</summary>
    Waiting,

    /// <summary>Автопилот разворачивает корпус и тратит RCS-топливо.</summary>
    Turning,

    /// <summary>Корпус довёрнут; идёт ожидание времени прожига или удержание направления.</summary>
    Holding,

    /// <summary>Маршевый двигатель работает.</summary>
    Burning,

    /// <summary>Маневр закончен; остаток Δv хранится как ошибка отсечки.</summary>
    Completed,
}

/// <summary>Пресет направления прожига: по вектору скорости, против него или заданный угол.</summary>
public enum DirectionPreset
{
    /// <summary>Направление задано углом в инерциальной системе.</summary>
    Fixed,

    /// <summary>По вектору скорости — разгон вдоль движения.</summary>
    Prograde,

    /// <summary>Против вектора скорости — торможение.</summary>
    Retrograde,
}

/// <summary>
/// Маневр корабля: прожиг с отсечкой по Δv или только доворот корпуса. Маневр планируется
/// при приёме приказа, поэтому автопилот успевает развернуть корпус к заданному времени:
/// разворот начинается за время разворота до прожига, а не в его момент.
/// </summary>
public sealed record ShipManeuver
{
    public required ManeuverKind Kind { get; init; }

    /// <summary>Пресет направления; <see cref="DirectionPreset.Fixed"/> — направление из угла.</summary>
    public required DirectionPreset Preset { get; init; }

    /// <summary>Разрешённое направление тяги в инерциальной системе, рад.</summary>
    public required double DirectionRad { get; init; }

    /// <summary>Заданная Δv прожига, м/с; у доворота — 0.</summary>
    public required double DeltaVTargetMS { get; init; }

    /// <summary>Остаток Δv; после отсечки — её ошибка.</summary>
    public required double DeltaVRemainingMS { get; init; }

    /// <summary>Тяга двигателя, доля от полной.</summary>
    public required double Throttle { get; init; }

    /// <summary>Запрошенное время начала прожига (или доворота), абсолютное игровое время.</summary>
    public required double OrderTimeSec { get; init; }

    /// <summary>
    /// У приказа есть срок: только тогда «автопилот не успевает» — ошибка. У приказа без времени
    /// срока нет, и предупреждение об опоздании не выдаётся.
    /// </summary>
    public required bool HasDeadline { get; init; }

    /// <summary>Момент начала разворота, посчитанный с упреждением.</summary>
    public required double TurnStartTimeSec { get; init; }

    /// <summary>Планируемый момент окончания разворота и начала прожига.</summary>
    public required double StartTimeSec { get; init; }

    public required ManeuverPhase Phase { get; init; }

    /// <summary>Предупреждение «разворот не успевает к сроку» уже выдано.</summary>
    public bool WarnedLate { get; init; }

    /// <summary>
    /// Тело отсчёта пресета (тикет 137): тело, относительно которого живое направление
    /// «по/против хода» отсчитывается. null — доминирующее тело, как у приказов без аргумента.
    /// </summary>
    public string? FrameBodyId { get; init; }
}

/// <summary>
/// Ручное управление кораблём (тикет 48): момент RCS под зажатой клавишей поворота,
/// автогашение после отпускания, плавный дроссель и маршевый двигатель. Ручные действия
/// идут тем же командным слоем, что и автопилот: приказы <c>rotate</c>, <c>set_throttle</c>
/// и <c>engine_toggle</c> меняют эти поля на границе шага.
/// </summary>
public sealed record ShipManualControl
{
    /// <summary>Знак момента RCS, пока клавиша поворота зажата: −1, 0 или +1.</summary>
    public int TorqueCommand { get; init; }

    /// <summary>
    /// Автогашение после отпускания клавиши: релейное торможение полным моментом до
    /// <c>ω = 0</c>, после чего признак сбрасывается и RCS-топливо больше не тратится.
    /// </summary>
    public bool Damping { get; init; }

    /// <summary>Текущий дроссель — доля полной тяги двигателя, 0…1.</summary>
    public double Throttle { get; init; }

    /// <summary>Цель дросселя: текущий дроссель плавно движется к ней (скорость — конфиг).</summary>
    public double ThrottleTarget { get; init; }

    /// <summary>Маршевый двигатель пущен: тяга <c>F = throttle·Σthrust</c> по оси корпуса.</summary>
    public bool EngineOn { get; init; }
}

/// <summary>
/// Состояние корабля стороны — часть состояния мира: движение, ориентация, запасы и маневр.
/// Масса, Δv и момент инерции не хранятся, а считаются из загрузки и запасов, поэтому не могут
/// разойтись с ними.
/// </summary>
public sealed record ShipState
{
    public required SideId Side { get; init; }

    /// <summary>Положение и скорость в гелиоцентрических координатах, СИ.</summary>
    public required ProbeState Motion { get; init; }

    /// <summary>Угол корпуса в инерциальной системе, рад: 0 — ось +X.</summary>
    public required double AngleRad { get; init; }

    public required double AngularVelocityRadPerSec { get; init; }

    /// <summary>Запасы баков в порядке загрузки (индекс — экземпляр бака), кг.</summary>
    public required IReadOnlyList<TankState> Tanks { get; init; }

    /// <summary>Порядок расхода баков: перестановка индексов <see cref="Tanks"/>.</summary>
    public required IReadOnlyList<int> TankOrder { get; init; }

    /// <summary>Ракеты в пусковых, штук.</summary>
    public required int AmmoCount { get; init; }

    /// <summary>Приманки в отстрельщиках, штук: отстрел уменьшает массу корабля.</summary>
    public required int DecoyCount { get; init; }

    /// <summary>
    /// Переключатель RCS (тикет 69, как в KSP): включённый RCS добавляет свой момент к гиродину
    /// с расходом топлива, выключенный оставляет только гиродин. По умолчанию выключен —
    /// сохранения без миграции. Приказ <c>rcs_toggle</c> переключает; тумблером распоряжаются
    /// и автопилотные правила, поэтому поле не зависит от <see cref="Manual"/>.
    /// </summary>
    public bool RcsEnabled { get; init; }

    public ShipManeuver? Maneuver { get; init; }

    /// <summary>
    /// Ручное управление; null — им не пользовались. Поле необязательное: старые сохранения
    /// открываются без миграции (тикет 48).
    /// </summary>
    public ShipManualControl? Manual { get; init; }

    /// <summary>
    /// Корабль погиб в столкновении с телом карты (тикет 66): из физики, сенсоров и приёмов
    /// приказов исключён, состояние замирает в точке гибели. По умолчанию false — сохранения
    /// без миграции.
    /// </summary>
    public bool Destroyed { get; init; }

    /// <summary>
    /// Идентификатор тела, погубившего корабль (тикет 67); null у живого корабля. Имя тела
    /// интерфейс решает по списку тел снимка. По умолчанию null — сохранения без миграции.
    /// </summary>
    public string? DestroyedByBodyId { get; init; }
}
