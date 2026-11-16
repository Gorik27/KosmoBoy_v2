namespace KosmoBoy.Sim;

/// <summary>
/// Канал, давший трек. Приоритет при конфликте — по точности: радар даёт дальность,
/// пассивный оптико-электронный канал — тонкий пеленг, RWR — только пеленг на излучатель.
/// </summary>
public enum TrackSource
{
    /// <summary>Пассивный оптико-электронный канал: пеленг по излучению, без дальности.</summary>
    PassiveEo = 0,

    /// <summary>Радар: дальность и радиальная скорость; включённый радар выдаёт себя.</summary>
    Radar = 1,

    /// <summary>Приёмник предупреждения об облучении: пеленг на чужой работающий радар.</summary>
    Rwr = 2,
}

/// <summary>
/// Ступень лестницы идентификации: засветка → тип источника → класс → состояние → силуэт.
/// Ступень «класс» говорит, что объект опознан; кем именно — кораблём или приманкой — отвечает
/// <see cref="TrackKind"/>, потому что приманку выдают разрешение, спектр и динамика.
/// </summary>
public enum TrackClass
{
    /// <summary>Засветка: известен только пеленг.</summary>
    Unknown = 0,

    /// <summary>Известен тип источника: факел, радиатор, отражение или излучатель.</summary>
    Source = 1,

    /// <summary>Класс известен: объект опознан, но пока без подробностей.</summary>
    Ship = 2,

    /// <summary>Разрешён силуэт: угловое разрешение позволяет различить форму.</summary>
    Silhouette = 3,
}

/// <summary>
/// Кем оказался объект: кораблём или физической приманкой. До накопления улик неизвестно,
/// поэтому трек на приманке выглядит как корабль, пока разрешение и малая длина его не выдадут.
/// </summary>
public enum TrackKind
{
    /// <summary>Класс ещё не определён.</summary>
    Unknown = 0,

    /// <summary>Корабль.</summary>
    Ship = 1,

    /// <summary>Приманка: маленькая, без двигателя, гаснет.</summary>
    Decoy = 2,
}

/// <summary>Тип источника излучения, по которому построен трек.</summary>
public enum TrackSourceType
{
    /// <summary>Факел работающего двигателя — самый дальнобойный признак.</summary>
    Plume = 0,

    /// <summary>Тепло радиаторов.</summary>
    Radiator = 1,

    /// <summary>Отражённый солнечный свет.</summary>
    Reflection = 2,

    /// <summary>Излучатель: чужой работающий радар или помеха.</summary>
    Emitter = 3,
}

/// <summary>
/// Статус сопровождения: трек ведётся, экстраполируется, устарел или потерян. Переход
/// <see cref="Stale"/> наступает, когда обновлений нет дольше <c>2R/c + 60 с</c>;
/// <see cref="Lost"/> означает удаление трека из картины — такой статус в картину не попадает.
/// </summary>
public enum TrackStatus
{
    /// <summary>Трек обновляется измерениями.</summary>
    Tracked = 0,

    /// <summary>Обновлений нет, трек экстраполируется.</summary>
    Coasted = 1,

    /// <summary>Обновлений нет дольше <c>2R/c + 60 с</c>.</summary>
    Stale = 2,

    /// <summary>Контакт потерян, трек удалён из картины.</summary>
    Lost = 3,
}

/// <summary>Состояние цели, распознанное по накопленным уликам.</summary>
[Flags]
public enum TrackStateFlags
{
    None = 0,

    /// <summary>Работает маршевый двигатель: виден факел.</summary>
    Burning = 1,

    /// <summary>Радиаторы горячие: корабль отводит тепло.</summary>
    RadiatorsHot = 2,

    /// <summary>Работает чужой радар: его слышно приёмником облучения.</summary>
    RadarActive = 4,

    /// <summary>Работает чужая помеха: излучение слышно приёмником облучения.</summary>
    Jamming = 8,
}

/// <summary>
/// Эллипс неопределённости трека: большая и малая полуоси в метрах и угол большой полуоси
/// в инерциальной системе. Растёт без обновлений и сужается от новых измерений.
/// </summary>
public readonly record struct UncertaintyEllipse(
    double SemiMajorM,
    double SemiMinorM,
    double AngleRad);

/// <summary>
/// Трек — то, как сторона видит чужой объект: пеленг и дальность с их σ, радиальная скорость,
/// класс и уверенность, источник, возраст, задержка света и эллипс неопределённости.
/// Дальности может не быть: пассивный канал её не даёт. Истинного положения цели здесь нет:
/// пеленг и дальность указывают туда, где цель была <c>R/c</c> назад.
/// </summary>
public sealed record TrackSnapshot
{
    /// <summary>Номер трека в картине стороны; назначается при обнаружении.</summary>
    public required int Id { get; init; }

    /// <summary>Чья это картина.</summary>
    public required SideId Side { get; init; }

    /// <summary>Пеленг от своего корабля на цель, рад, от оси +X инерциальной системы.</summary>
    public required double BearingRad { get; init; }

    /// <summary>Среднеквадратичная ошибка пеленга, рад.</summary>
    public required double BearingSigmaRad { get; init; }

    /// <summary>Дальность, м; null — канал дальность не измеряет.</summary>
    public double? RangeM { get; init; }

    /// <summary>Среднеквадратичная ошибка дальности, м; null — дальности нет.</summary>
    public double? RangeSigmaM { get; init; }

    /// <summary>Радиальная скорость, м/с: положительная, когда дальность растёт.</summary>
    public double? RadialVelocityMS { get; init; }

    /// <summary>Канал, давший лучшую оценку трека.</summary>
    public required TrackSource Source { get; init; }

    /// <summary>Тип источника; null, пока улик не хватило на первую ступень.</summary>
    public TrackSourceType? SourceType { get; init; }

    /// <summary>Ступень идентификации.</summary>
    public required TrackClass Class { get; init; }

    /// <summary>Кем опознан объект: кораблём или приманкой; до класса — неизвестно.</summary>
    public required TrackKind Kind { get; init; }

    /// <summary>Уверенность 0…1: растёт с накопленными уликами.</summary>
    public required double Confidence { get; init; }

    public required TrackStatus Status { get; init; }

    /// <summary>Распознанное состояние цели; пусто, пока улик на состояние не хватило.</summary>
    public required TrackStateFlags StateFlags { get; init; }

    /// <summary>Игровое время последнего обновления, с: момент, когда свет покинул цель.</summary>
    public required double LastUpdateSec { get; init; }

    /// <summary>Возраст данных трека на момент картины, с.</summary>
    public required double AgeSec { get; init; }

    /// <summary>Задержка света последнего измерения, с: на 1 а.е. ≈ 499 с.</summary>
    public required double LightDelaySec { get; init; }

    /// <summary>Эллипс неопределённости; null — дальности нет и эллипс не определён.</summary>
    public UncertaintyEllipse? Ellipse { get; init; }

    /// <summary>
    /// Признак поддельной отметки обманной помехи. Виден только модели и отладочному слою:
    /// в картине стороны он всегда false, а в снимке мира — true у отметки без объекта.
    /// </summary>
    public bool IsFalse { get; init; }

    /// <summary>Имя канала в данных (snake_case): одно и то же в журнале и в файлах.</summary>
    public string SourceName => DataNames.Of(Source);

    /// <summary>Имя ступени идентификации в данных.</summary>
    public string ClassName => DataNames.Of(Class);

    /// <summary>Имя класса объекта в данных: ship, decoy или unknown.</summary>
    public string KindName => DataNames.Of(Kind);

    /// <summary>Имя типа источника в данных; null — тип ещё не определён.</summary>
    public string? SourceTypeName => SourceType is { } type ? DataNames.Of(type) : null;

    /// <summary>Имя статуса в данных.</summary>
    public string StatusName => DataNames.Of(Status);

    /// <summary>
    /// Скорость сближения, м/с: положительная, когда дистанция сокращается. Знак не зависит
    /// от того, кто к кому летит, поэтому панель «Цель» показывает одно и то же правило.
    /// null — радиальной скорости в треке нет.
    /// </summary>
    public double? ClosingSpeedMS => RadialVelocityMS is { } radialVelocityMS ? -radialVelocityMS : null;

    /// <summary>
    /// Время до минимального сближения по линейной оценке текущей скорости, с: <c>R/V</c>.
    /// Это не предрасчёт траектории цели, а именно линейная оценка по измерению; null —
    /// дальности нет (пассивный канал её не даёт) или объект не сближается.
    /// </summary>
    public double? TimeToClosestApproachSec =>
        RangeM is { } rangeM && ClosingSpeedMS is { } closingSpeedMS && closingSpeedMS > 0 && rangeM >= 0
            ? rangeM / closingSpeedMS
            : null;

    /// <summary>Имена распознанных состояний в данных через запятую; пустая строка — ничего не известно.</summary>
    public string StateName => StateFlags == TrackStateFlags.None
        ? string.Empty
        : string.Join(
            ", ",
            new[]
                {
                    TrackStateFlags.Burning,
                    TrackStateFlags.RadiatorsHot,
                    TrackStateFlags.RadarActive,
                    TrackStateFlags.Jamming,
                }
                .Where(flag => StateFlags.HasFlag(flag))
                .Select(DataNames.Of));
}

/// <summary>
/// Сенсорная картина стороны: режим радара, режим помехи и треки. Истинных положений чужих
/// объектов здесь нет; задержка света, возраст и эллипс показывают, насколько картина стара.
/// </summary>
public sealed record SensorSnapshot
{
    public required SideId Side { get; init; }

    /// <summary>Есть ли у корабля сенсорный модуль; без него картина пуста.</summary>
    public required bool HasSensorModule { get; init; }

    /// <summary>Включён ли радар: включённый радар выдаёт себя чужим приёмникам облучения.</summary>
    public required bool RadarActive { get; init; }

    /// <summary>Режим помехи: любое излучение, кроме <see cref="EcmMode.Off"/>, выдаёт корабль приёмникам.</summary>
    public required EcmMode EcmMode { get; init; }

    /// <summary>Треки стороны в порядке обнаружения.</summary>
    public required IReadOnlyList<TrackSnapshot> Tracks { get; init; }
}
