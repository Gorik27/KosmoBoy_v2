namespace KosmoBoy.Sim;

/// <summary>
/// Сенсорные средства корабля: три канала и правила обработки треков. Собирается из сенсорного
/// модуля загрузки; корабль без такого модуля ничего не видит.
/// </summary>
internal sealed record SensorSuite(SensorChannelsDefinition Channels, TrackingDefinition Tracking)
{
    /// <summary>Лучшее угловое разрешение каналов, рад: оптика точнее радара.</summary>
    public double BestAngularResolutionRad =>
        Math.Min(
            SensorRadiometry.AngularResolutionRad(Channels.PassiveEo.WavelengthM, Channels.PassiveEo.ApertureM),
            SensorRadiometry.AngularResolutionRad(Channels.Radar.WavelengthM, Channels.Radar.ApertureM));
}

/// <summary>Кем является объект для сенсоров: кораблём или физической приманкой.</summary>
internal enum SensorObjectKind
{
    Ship = 0,
    Decoy = 1,
}

/// <summary>
/// Объект, который может увидеть сенсор: корабль или приманка. Всё, что нужно каналам
/// и трекеру, собрано здесь, поэтому сенсоры не знают ни про загрузки, ни про приказы.
/// </summary>
internal sealed record SensorObject(
    int Id,
    SensorObjectKind Kind,
    SideId Side,
    ProbeState Motion,
    double AngleRad,
    double LengthM,
    ShipSignature Signature,
    double ThrustN,
    double IspSec,
    bool RadarActive,
    EcmMode EcmMode,
    double RadarTransmitPowerW,
    double RadarAntennaGain,
    bool Destroyed = false);

/// <summary>
/// Измерение канала или слияние каналов: то, из чего строится трек. Время измерения —
/// момент, когда свет покинул цель; задержка света — насколько оно старше текущего момента.
/// </summary>
internal readonly record struct ChannelMeasurement
{
    /// <summary>Канал, давший лучшую оценку: радар, если он дал дальность, иначе канал с лучшим пеленгом.</summary>
    public required TrackSource Source { get; init; }

    /// <summary>Самое сильное принятое отношение сигнал/порог: по нему копятся улики.</summary>
    public required double EvidenceRatio { get; init; }

    /// <summary>Прошло ли измерение порог обнаружения, а не только порог потери.</summary>
    public required bool ExceedsDetection { get; init; }

    public required double BearingRad { get; init; }

    public required double BearingSigmaRad { get; init; }

    /// <summary>Дальность и её σ; null — ни один канал её не измерил.</summary>
    public double? RangeM { get; init; }

    public double? RangeSigmaM { get; init; }

    /// <summary>Радиальная скорость; null — канал её не измеряет.</summary>
    public double? RadialVelocityMS { get; init; }

    /// <summary>Ошибка радиальной скорости, м/с: по ней растёт эллипс.</summary>
    public double? RadialVelocitySigmaMS { get; init; }

    public TrackSourceType? SourceType { get; init; }

    /// <summary>Состояние цели, наблюдаемое сигналами: факел, радиаторы, излучатель, помеха.</summary>
    public required TrackStateFlags Flags { get; init; }

    /// <summary>Игровое время, к которому относится измерение (свет покинул цель).</summary>
    public required double MeasurementTimeSec { get; init; }

    /// <summary>Задержка света измерения, с.</summary>
    public required double LightDelaySec { get; init; }

    /// <summary>Положение и скорость цели на момент измерения — оценка трекера, не истина «сейчас».</summary>
    public required ProbeState TargetState { get; init; }
}

/// <summary>Накопленное состояние трека: улики, оценки, ступень идентификации и статус.</summary>
internal sealed record TrackState
{
    public required int Id { get; init; }

    /// <summary>
    /// Номер объекта мира: индекс корабля (≥ 0) или номер приманки. У поддельной отметки
    /// номер отрицательный — объекта за ней нет. Наружу не отдаётся: трек не знает истины.
    /// </summary>
    public required int TargetId { get; init; }

    public required SensorObjectKind TargetKind { get; init; }

    /// <summary>Трек без объекта: поддельная отметка обманной помехи.</summary>
    public required bool IsFalse { get; init; }

    /// <summary>Последний измеренный пеленг; у трека с дальностью уточняется по оценке положения.</summary>
    public required double BearingRad { get; init; }

    public required double BearingSigmaRad { get; init; }

    /// <summary>Дальность последнего измерения; null — канал её не даёт.</summary>
    public double? RangeM { get; init; }

    public double? RangeSigmaM { get; init; }

    public double? RadialVelocityMS { get; init; }

    public double? RadialVelocitySigmaMS { get; init; }

    public required TrackSource Source { get; init; }

    public TrackSourceType? SourceType { get; init; }

    public required TrackClass Class { get; init; }

    /// <summary>Накопленные улики <c>Q = Σ q·Δt</c> в единицах «отношение сигнал/порог × секунда».</summary>
    public required double EvidenceSec { get; init; }

    /// <summary>Улика «это приманка»: накоплена разрешением силуэта и его малой длиной.</summary>
    public required double DecoyEvidenceSec { get; init; }

    /// <summary>Момент, когда свет покинул цель при последнем измерении, с.</summary>
    public required double LastUpdateSec { get; init; }

    /// <summary>Задержка света последнего измерения, с.</summary>
    public required double LightDelaySec { get; init; }

    public required TrackStateFlags StateFlags { get; init; }

    /// <summary>Было ли измерение на последней границе шага; иначе трек экстраполируется.</summary>
    public required bool Fresh { get; init; }

    /// <summary>Возраст, после которого трек считается устаревшим: <c>2R/c + 60 с</c>.</summary>
    public required double StaleAfterSec { get; init; }

    /// <summary>Оценка положения и скорости цели на момент <see cref="EstimateTimeSec"/>; null — дальности нет.</summary>
    public ProbeState? Estimate { get; init; }

    public double? EstimateTimeSec { get; init; }
}

/// <summary>Состояние сенсоров стороны — часть состояния мира: режимы, треки и улики.</summary>
internal sealed class SensorSideState
{
    public bool RadarActive { get; set; }

    public EcmMode EcmMode { get; set; }

    public List<TrackState> Tracks { get; } = [];

    public int NextTrackId { get; set; } = 1;
}

/// <summary>Событие картины: трек заведён или потерян.</summary>
internal readonly record struct SensorPictureEvent(SideId Side, int TrackId, bool Detected, string Message);
