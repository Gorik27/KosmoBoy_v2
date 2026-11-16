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
/// Каждая ступень требует накопленных улик выше своего порога, поэтому класс не появляется
/// в момент обнаружения.
/// </summary>
public enum TrackClass
{
    /// <summary>Засветка: известен только пеленг.</summary>
    Unknown = 0,

    /// <summary>Известен тип источника: факел, радиатор, отражение или излучатель.</summary>
    Source = 1,

    /// <summary>Известен класс: это корабль.</summary>
    Ship = 2,

    /// <summary>Разрешён силуэт: угловое разрешение позволяет различить форму.</summary>
    Silhouette = 3,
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

    /// <summary>Излучатель: чужой работающий радар.</summary>
    Emitter = 3,
}

/// <summary>
/// Статус сопровождения. В этом милестоуне трек либо ведётся, либо исчезает; экстраполяция,
/// гистерезис потери и переходы в <see cref="Coasted"/> и <see cref="Stale"/> — тикет 21.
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
}

/// <summary>
/// Трек — то, как сторона видит чужой объект: пеленг и дальность с их σ, радиальная скорость,
/// класс и уверенность, источник, возраст. Дальности может не быть: пассивный канал её не даёт.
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

    /// <summary>Уверенность 0…1: растёт с накопленными уликами.</summary>
    public required double Confidence { get; init; }

    public required TrackStatus Status { get; init; }

    /// <summary>Распознанное состояние цели; пусто, пока улик на состояние не хватило.</summary>
    public required TrackStateFlags StateFlags { get; init; }

    /// <summary>Игровое время последнего обновления, с.</summary>
    public required double LastUpdateSec { get; init; }

    /// <summary>Возраст данных трека на момент картины, с.</summary>
    public required double AgeSec { get; init; }

    /// <summary>Имя канала в данных (snake_case): одно и то же в журнале и в файлах.</summary>
    public string SourceName => DataNames.Of(Source);

    /// <summary>Имя ступени идентификации в данных.</summary>
    public string ClassName => DataNames.Of(Class);

    /// <summary>Имя типа источника в данных; null — тип ещё не определён.</summary>
    public string? SourceTypeName => SourceType is { } type ? DataNames.Of(type) : null;

    /// <summary>Имя статуса в данных.</summary>
    public string StatusName => DataNames.Of(Status);

    /// <summary>Имена распознанных состояний в данных через запятую; пустая строка — ничего не известно.</summary>
    public string StateName => StateFlags == TrackStateFlags.None
        ? string.Empty
        : string.Join(
            ", ",
            new[] { TrackStateFlags.Burning, TrackStateFlags.RadiatorsHot, TrackStateFlags.RadarActive }
                .Where(flag => StateFlags.HasFlag(flag))
                .Select(DataNames.Of));
}

/// <summary>
/// Сенсорная картина стороны: режим радара и треки. Истинных положений чужих объектов здесь нет.
/// Задержка света, гистерезис потери и ложные треки — тикет 21.
/// </summary>
public sealed record SensorSnapshot
{
    public required SideId Side { get; init; }

    /// <summary>Есть ли у корабля сенсорный модуль; без него картина пуста.</summary>
    public required bool HasSensorModule { get; init; }

    /// <summary>Включён ли радар: включённый радар выдаёт себя чужим приёмникам облучения.</summary>
    public required bool RadarActive { get; init; }

    /// <summary>Треки стороны в порядке обнаружения.</summary>
    public required IReadOnlyList<TrackSnapshot> Tracks { get; init; }
}
