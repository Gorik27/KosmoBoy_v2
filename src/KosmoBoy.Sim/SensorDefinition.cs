using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Пассивный канал — оптико-электронный (оптика и ИК вместе) или приёмник облучения: пороговая
/// облучённость за 1 с, время накопления, апертура и длина волны. По ним считаются дальность
/// обнаружения, угловая точность и дифракционный предел разрешения силуэта.
/// </summary>
public sealed record PassiveChannelDefinition
{
    /// <summary>Пороговая облучённость за 1 с накопления, Вт/м².</summary>
    [JsonPropertyName("threshold_irradiance_w_per_m2")]
    public required double ThresholdIrradianceWPerM2 { get; init; }

    /// <summary>Время накопления, с: обнаружение при <c>E·√τ ≥ S₀</c>.</summary>
    [JsonPropertyName("accumulation_s")]
    public required double AccumulationS { get; init; }

    /// <summary>Апертура приёмника, м.</summary>
    [JsonPropertyName("aperture_m")]
    public required double ApertureM { get; init; }

    /// <summary>Длина волны наблюдения, м.</summary>
    [JsonPropertyName("wavelength_m")]
    public required double WavelengthM { get; init; }

    /// <summary>Коэффициент угловой точности <c>k_θ</c>: <c>σ_θ = k_θ·θ_res/√SNR</c>.</summary>
    [JsonPropertyName("angular_accuracy_k")]
    public required double AngularAccuracyK { get; init; }

    internal void Validate(string moduleId)
    {
        SensorValidation.RequirePositive(ThresholdIrradianceWPerM2, "threshold_irradiance_w_per_m2", "пороговая облучённость", moduleId);
        SensorValidation.RequirePositive(AccumulationS, "accumulation_s", "время накопления", moduleId);
        SensorValidation.RequirePositive(ApertureM, "aperture_m", "апертура", moduleId);
        SensorValidation.RequirePositive(WavelengthM, "wavelength_m", "длина волны", moduleId);
        SensorValidation.RequirePositive(AngularAccuracyK, "angular_accuracy_k", "коэффициент угловой точности", moduleId);
    }

    internal object Canonical() => new
    {
        threshold_irradiance_w_per_m2 = ThresholdIrradianceWPerM2,
        accumulation_s = AccumulationS,
        aperture_m = ApertureM,
        wavelength_m = WavelengthM,
        angular_accuracy_k = AngularAccuracyK,
    };
}

/// <summary>
/// Радар: мощность передатчика, усиление антенны, длина волны, время накопления и шумовые
/// параметры приёмника. Дальность обнаружения — из уравнения радиолокации, точность дальности
/// и радиальной скорости — из полосы и времени накопления.
/// </summary>
public sealed record RadarChannelDefinition
{
    /// <summary>Средняя излучаемая мощность, Вт.</summary>
    [JsonPropertyName("transmit_power_w")]
    public required double TransmitPowerW { get; init; }

    /// <summary>Усиление антенны по мощности (линейное, не дБ).</summary>
    [JsonPropertyName("antenna_gain")]
    public required double AntennaGain { get; init; }

    /// <summary>Длина волны, м.</summary>
    [JsonPropertyName("wavelength_m")]
    public required double WavelengthM { get; init; }

    /// <summary>Время накопления, с.</summary>
    [JsonPropertyName("accumulation_s")]
    public required double AccumulationS { get; init; }

    /// <summary>Шумовая температура приёмной системы, К.</summary>
    [JsonPropertyName("noise_temperature_k")]
    public required double NoiseTemperatureK { get; init; }

    /// <summary>Коэффициент шума приёмника.</summary>
    [JsonPropertyName("noise_figure")]
    public required double NoiseFigure { get; init; }

    /// <summary>Отношение сигнал/шум в пороговой точке <c>S_min</c> (не в дБ).</summary>
    [JsonPropertyName("detection_snr")]
    public required double DetectionSnr { get; init; }

    /// <summary>Полоса сигнала, Гц: через неё считается точность дальности.</summary>
    [JsonPropertyName("bandwidth_hz")]
    public required double BandwidthHz { get; init; }

    /// <summary>Апертура антенны, м: дифракционный предел угловой точности.</summary>
    [JsonPropertyName("aperture_m")]
    public required double ApertureM { get; init; }

    /// <summary>Коэффициент угловой точности <c>k_θ</c>.</summary>
    [JsonPropertyName("angular_accuracy_k")]
    public required double AngularAccuracyK { get; init; }

    internal void Validate(string moduleId)
    {
        SensorValidation.RequirePositive(TransmitPowerW, "transmit_power_w", "мощность передатчика", moduleId);
        SensorValidation.RequirePositive(AntennaGain, "antenna_gain", "усиление антенны", moduleId);
        SensorValidation.RequirePositive(WavelengthM, "wavelength_m", "длина волны", moduleId);
        SensorValidation.RequirePositive(AccumulationS, "accumulation_s", "время накопления", moduleId);
        SensorValidation.RequirePositive(NoiseTemperatureK, "noise_temperature_k", "шумовая температура", moduleId);
        SensorValidation.RequirePositive(NoiseFigure, "noise_figure", "коэффициент шума", moduleId);
        SensorValidation.RequirePositive(DetectionSnr, "detection_snr", "отношение сигнал/шум", moduleId);
        SensorValidation.RequirePositive(BandwidthHz, "bandwidth_hz", "полоса сигнала", moduleId);
        SensorValidation.RequirePositive(ApertureM, "aperture_m", "апертура", moduleId);
        SensorValidation.RequirePositive(AngularAccuracyK, "angular_accuracy_k", "коэффициент угловой точности", moduleId);
    }

    internal object Canonical() => new
    {
        transmit_power_w = TransmitPowerW,
        antenna_gain = AntennaGain,
        wavelength_m = WavelengthM,
        accumulation_s = AccumulationS,
        noise_temperature_k = NoiseTemperatureK,
        noise_figure = NoiseFigure,
        detection_snr = DetectionSnr,
        bandwidth_hz = BandwidthHz,
        aperture_m = ApertureM,
        angular_accuracy_k = AngularAccuracyK,
    };
}

/// <summary>Три канала сенсора: пассивный оптико-электронный, радар и приёмник облучения.</summary>
public sealed record SensorChannelsDefinition
{
    [JsonPropertyName("passive_eo")]
    public required PassiveChannelDefinition PassiveEo { get; init; }

    [JsonPropertyName("radar")]
    public required RadarChannelDefinition Radar { get; init; }

    [JsonPropertyName("rwr")]
    public required PassiveChannelDefinition Rwr { get; init; }

    internal void Validate(string moduleId)
    {
        if (PassiveEo is null || Radar is null || Rwr is null)
        {
            throw new ContentFormatException(
                $"У сенсора «{moduleId}» не заданы все каналы: нужны passive_eo, radar и rwr.");
        }

        PassiveEo.Validate(moduleId);
        Radar.Validate(moduleId);
        Rwr.Validate(moduleId);
    }

    internal object Canonical() => new
    {
        passive_eo = PassiveEo.Canonical(),
        radar = Radar.Canonical(),
        rwr = Rwr.Canonical(),
    };
}

/// <summary>
/// Правила бортовой обработки треков: пороги накопленных улик для ступеней идентификации
/// (тип источника → класс → состояние → силуэт), порог уверенности и длина силуэта.
/// Улика — <c>Q = Σ q·Δt</c>, где <c>q</c> — отношение сигнал/порог, а <c>Δt</c> — интервал обновления.
/// </summary>
public sealed record TrackingDefinition
{
    /// <summary>Порог улики приманки по умолчанию, если поле в данных не задано.</summary>
    public const double DefaultDecoyEvidence = 300;

    /// <summary>Длина приманки по умолчанию, м, если поле в данных не задано.</summary>
    public const double DefaultDecoyLengthM = 20;

    /// <summary>Порог улики для типа источника.</summary>
    [JsonPropertyName("source_evidence")]
    public required double SourceEvidence { get; init; }

    /// <summary>Порог улики для класса.</summary>
    [JsonPropertyName("class_evidence")]
    public required double ClassEvidence { get; init; }

    /// <summary>Порог улики для состояния: горит ли, горячие ли радиаторы, работает ли радар.</summary>
    [JsonPropertyName("state_evidence")]
    public required double StateEvidence { get; init; }

    /// <summary>Порог улики для силуэта.</summary>
    [JsonPropertyName("silhouette_evidence")]
    public required double SilhouetteEvidence { get; init; }

    /// <summary>Улика, при которой уверенность достигает единицы.</summary>
    [JsonPropertyName("confidence_evidence")]
    public required double ConfidenceEvidence { get; init; }

    /// <summary>Длина силуэта, м: силуэт разрешается, когда <c>R·θ_res ≤ L</c>.</summary>
    [JsonPropertyName("silhouette_length_m")]
    public required double SilhouetteLengthM { get; init; }

    /// <summary>
    /// Улика «это приманка»: накапливается, когда разрешённый силуэт короче
    /// <see cref="DecoyLengthM"/>. Отличает тепловую ловушку от корабля разрешением.
    /// Необязательное поле: без него действует <see cref="DefaultDecoyEvidence"/>.
    /// </summary>
    [JsonPropertyName("decoy_evidence")]
    public double? DecoyEvidence { get; init; }

    /// <summary>
    /// Длина, ниже которой разрешённый объект считается приманкой, м. Необязательное поле:
    /// без него действует <see cref="DefaultDecoyLengthM"/>. Не входит в отпечаток, пока не задано.
    /// </summary>
    [JsonPropertyName("decoy_length_m")]
    public double? DecoyLengthM { get; init; }

    /// <summary>Порог улики приманки с учётом значения по умолчанию.</summary>
    [JsonIgnore]
    public double DecoyEvidenceThreshold => DecoyEvidence ?? DefaultDecoyEvidence;

    /// <summary>Длина приманки с учётом значения по умолчанию.</summary>
    [JsonIgnore]
    public double DecoyLengthThreshold => DecoyLengthM ?? DefaultDecoyLengthM;

    internal void Validate(string moduleId)
    {
        SensorValidation.RequirePositive(SourceEvidence, "source_evidence", "порог улики типа источника", moduleId);
        SensorValidation.RequirePositive(ClassEvidence, "class_evidence", "порог улики класса", moduleId);
        SensorValidation.RequirePositive(StateEvidence, "state_evidence", "порог улики состояния", moduleId);
        SensorValidation.RequirePositive(SilhouetteEvidence, "silhouette_evidence", "порог улики силуэта", moduleId);
        SensorValidation.RequirePositive(ConfidenceEvidence, "confidence_evidence", "порог уверенности", moduleId);
        SensorValidation.RequirePositive(SilhouetteLengthM, "silhouette_length_m", "длина силуэта", moduleId);

        if (DecoyEvidence is { } decoyEvidence)
        {
            SensorValidation.RequirePositive(decoyEvidence, "decoy_evidence", "порог улики приманки", moduleId);
        }

        if (DecoyLengthM is { } decoyLengthM)
        {
            SensorValidation.RequirePositive(decoyLengthM, "decoy_length_m", "длина приманки", moduleId);
        }

        if (!(SourceEvidence <= ClassEvidence && ClassEvidence <= StateEvidence && StateEvidence <= SilhouetteEvidence))
        {
            throw new ContentFormatException(
                $"У сенсора «{moduleId}» пороги улик должны расти: source_evidence ≤ class_evidence ≤ " +
                "state_evidence ≤ silhouette_evidence.");
        }

        if (DecoyLengthThreshold >= SilhouetteLengthM)
        {
            throw new ContentFormatException(
                $"У сенсора «{moduleId}» длина приманки (decoy_length_m) должна быть меньше длины силуэта " +
                "(silhouette_length_m): иначе приманку не отличить от корабля разрешением.");
        }
    }

    internal object Canonical()
    {
        var canonical = new JsonObject
        {
            ["source_evidence"] = SourceEvidence,
            ["class_evidence"] = ClassEvidence,
            ["state_evidence"] = StateEvidence,
            ["silhouette_evidence"] = SilhouetteEvidence,
            ["confidence_evidence"] = ConfidenceEvidence,
            ["silhouette_length_m"] = SilhouetteLengthM,
        };

        // Необязательное поле входит в отпечаток только когда задано: старые сенсорные
        // файлы сохраняют свою идентичность.
        if (DecoyEvidence is { } decoyEvidence)
        {
            canonical["decoy_evidence"] = decoyEvidence;
        }

        if (DecoyLengthM is { } decoyLengthM)
        {
            canonical["decoy_length_m"] = decoyLengthM;
        }

        return canonical;
    }
}

/// <summary>Общие проверки чисел сенсорных данных: ошибка называет и модуль, и поле.</summary>
internal static class SensorValidation
{
    public static void RequirePositive(double value, string field, string what, string moduleId)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ContentFormatException(
                $"У сенсора «{moduleId}» {what} ({field}) должна быть положительным конечным числом.");
        }
    }
}
