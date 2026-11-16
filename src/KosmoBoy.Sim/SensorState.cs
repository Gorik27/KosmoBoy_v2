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

/// <summary>Измерение канала или слияние каналов: то, из чего строится трек.</summary>
internal readonly record struct ChannelMeasurement
{
    /// <summary>Канал, давший лучшую оценку: радар, если он дал дальность, иначе канал с лучшим пеленгом.</summary>
    public required TrackSource Source { get; init; }

    /// <summary>Самое сильное принятое отношение сигнал/порог: по нему копятся улики.</summary>
    public required double EvidenceRatio { get; init; }

    public required double BearingRad { get; init; }

    public required double BearingSigmaRad { get; init; }

    /// <summary>Дальность и её σ; null — ни один канал её не измерил.</summary>
    public double? RangeM { get; init; }

    public double? RangeSigmaM { get; init; }

    /// <summary>Радиальная скорость; null — канал её не измеряет.</summary>
    public double? RadialVelocityMS { get; init; }

    public TrackSourceType? SourceType { get; init; }

    /// <summary>Состояние цели, наблюдаемое сигналами: факел, радиаторы, излучатель.</summary>
    public required TrackStateFlags Flags { get; init; }
}

/// <summary>Накопленное состояние трека: улики, оценки, ступень идентификации.</summary>
internal sealed record TrackState
{
    public required int Id { get; init; }

    /// <summary>Индекс корабля-цели в массиве кораблей мира. Наружу не отдаётся: трек не знает истины.</summary>
    public required int TargetIndex { get; init; }

    public required double BearingRad { get; init; }

    public required double BearingSigmaRad { get; init; }

    public double? RangeM { get; init; }

    public double? RangeSigmaM { get; init; }

    public double? RadialVelocityMS { get; init; }

    public required TrackSource Source { get; init; }

    public TrackSourceType? SourceType { get; init; }

    public required TrackClass Class { get; init; }

    /// <summary>Накопленные улики <c>Q = Σ q·Δt</c> в единицах «отношение сигнал/порог × секунда».</summary>
    public required double EvidenceSec { get; init; }

    public required double LastUpdateSec { get; init; }

    public required TrackStateFlags StateFlags { get; init; }
}

/// <summary>Состояние сенсоров стороны — часть состояния мира: режим радара и треки.</summary>
internal sealed class SensorSideState
{
    public bool RadarActive { get; set; }

    public List<TrackState> Tracks { get; } = [];

    public int NextTrackId { get; set; } = 1;
}
