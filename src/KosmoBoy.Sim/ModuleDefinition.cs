using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Вид модуля: двигатель, бак, RCS, гиродин, пусковая, отстрельщик приманок, сенсор, навигация
/// или жилой отсек. Имена членов в данных — snake_case.
/// </summary>
public enum ModuleKind
{
    Engine,
    Tank,
    Rcs,
    Gyro,
    Launcher,
    DecoyLauncher,
    Sensor,
    Navigation,
    Habitat,
}

/// <summary>
/// Модуль корабля — общее определение для разных кораблей (тикет 04, § 1). Поля своего типа
/// необязательны: двигателю нужны тяга и удельный импульс, баку — ёмкость и запас, RCS — момент
/// и плечо. Отсутствие обязательного для вида поля — ошибка данных, а не значение по умолчанию.
/// </summary>
public sealed record ModuleDefinition
{
    public const int CurrentFormatVersion = 1;

    private string? _fingerprint;

    [JsonPropertyName("format_version")]
    public required int FormatVersion { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("kind")]
    public required ModuleKind Kind { get; init; }

    /// <summary>Сухая масса одного экземпляра модуля, кг.</summary>
    [JsonPropertyName("dry_mass_kg")]
    public required double DryMassKg { get; init; }

    /// <summary>Тип рабочего тела: двигатель и RCS берут топливо только из баков своего типа.</summary>
    [JsonPropertyName("propellant")]
    public string? Propellant { get; init; }

    /// <summary>Тяга одного экземпляра двигателя, Н; у RCS — тяга поступательных пар, Н.</summary>
    [JsonPropertyName("thrust_n")]
    public double? ThrustN { get; init; }

    /// <summary>Удельный импульс, с.</summary>
    [JsonPropertyName("isp_s")]
    public double? IspS { get; init; }

    /// <summary>Нижняя граница тяги двигателя, доля от полной; отсутствие — 0.</summary>
    [JsonPropertyName("throttle_min")]
    public double? ThrottleMin { get; init; }

    /// <summary>Ёмкость бака, кг.</summary>
    [JsonPropertyName("capacity_kg")]
    public double? CapacityKg { get; init; }

    /// <summary>Начальный запас бака, кг; отсутствие — полная ёмкость.</summary>
    [JsonPropertyName("fill_kg")]
    public double? FillKg { get; init; }

    /// <summary>Можно ли сбросить бак в полёте.</summary>
    [JsonPropertyName("jettisonable")]
    public bool Jettisonable { get; init; }

    /// <summary>Момент RCS, Н·м.</summary>
    [JsonPropertyName("torque_nm")]
    public double? TorqueNm { get; init; }

    /// <summary>Плечо RCS, м: через него момент переводится в расход топлива.</summary>
    [JsonPropertyName("arm_m")]
    public double? ArmM { get; init; }

    /// <summary>Масса одной ракеты в пусковой, кг.</summary>
    [JsonPropertyName("missile_mass_kg")]
    public double? MissileMassKg { get; init; }

    /// <summary>Число ракет в одной пусковой.</summary>
    [JsonPropertyName("missile_capacity")]
    public int? MissileCapacity { get; init; }

    /// <summary>
    /// Описание приманки в отстрельщике: тип, масса, ёмкость, срок жизни, излучение, длина,
    /// скорость выброса и сигнатура. Обязательно для модуля вида <see cref="ModuleKind.DecoyLauncher"/>.
    /// </summary>
    [JsonPropertyName("decoy")]
    public DecoyLauncherDefinition? Decoy { get; init; }

    /// <summary>
    /// Каналы сенсорного модуля — пассивный оптико-электронный, радар и приёмник облучения.
    /// Обязательны для модуля вида <see cref="ModuleKind.Sensor"/>.
    /// </summary>
    [JsonPropertyName("channels")]
    public SensorChannelsDefinition? Channels { get; init; }

    /// <summary>
    /// Правила бортовой обработки треков: пороги улик идентификации. Обязательны для сенсора.
    /// </summary>
    [JsonPropertyName("tracking")]
    public TrackingDefinition? Tracking { get; init; }

    /// <summary>
    /// Зарезервированное поле эффектов модуля (тикет 04, § 1): принимается и не читается.
    /// Движок эффектов — отдельное решение, но формат данных под него готов.
    /// </summary>
    [JsonPropertyName("effects")]
    public JsonNode? Effects { get; init; }

    /// <summary>Предел непрерывной работы двигателя, с; в первой версии не действует.</summary>
    [JsonPropertyName("engine_max_continuous_s")]
    public double? EngineMaxContinuousSec { get; init; }

    /// <summary>Назначенный ресурс двигателя, с; в первой версии не действует.</summary>
    [JsonPropertyName("engine_life_s")]
    public double? EngineLifeSec { get; init; }

    /// <summary>Теплоёмкость модуля, Дж/К; в первой версии не действует.</summary>
    [JsonPropertyName("thermal_mass_j_per_k")]
    public double? ThermalMassJPerK { get; init; }

    /// <summary>Предельная температура модуля, К; в первой версии не действует.</summary>
    [JsonPropertyName("max_temperature_k")]
    public double? MaxTemperatureK { get; init; }

    /// <summary>Сброс тепла модулем, Вт; в первой версии не действует.</summary>
    [JsonPropertyName("heat_rejection_w")]
    public double? HeatRejectionW { get; init; }

    /// <summary>Короткий отпечаток канонической формы файла модуля.</summary>
    [JsonIgnore]
    public string Fingerprint => _fingerprint ??= Hashing.Short(CanonicalJson());

    public static ModuleDefinition Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        return ParseCore(() => JsonSerializer.Deserialize<ModuleDefinition>(json, StrictJson.Options));
    }

    public static ModuleDefinition Parse(Stream utf8Stream)
    {
        ArgumentNullException.ThrowIfNull(utf8Stream);

        return ParseCore(() => JsonSerializer.Deserialize<ModuleDefinition>(utf8Stream, StrictJson.Options));
    }

    internal void Validate()
    {
        if (FormatVersion != CurrentFormatVersion)
        {
            throw new ContentFormatException(
                $"Неподдерживаемая версия формата модуля: {FormatVersion}. Поддерживается версия {CurrentFormatVersion}.");
        }

        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("У модуля не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException($"У модуля «{Id}» не задано имя (name).");
        }

        RequireNonNegative(DryMassKg, "dry_mass_kg", "сухая масса");
        ValidateReservedLimits();

        switch (Kind)
        {
            case ModuleKind.Engine:
                RequirePropellant();
                RequirePositive(ThrustN, "thrust_n", "тяга");
                RequirePositive(IspS, "isp_s", "удельный импульс");
                ValidateThrottleMinimum();
                break;

            case ModuleKind.Tank:
                RequirePropellant();
                RequirePositive(CapacityKg, "capacity_kg", "ёмкость");
                var fill = FillKg ?? CapacityKg!.Value;
                if (!double.IsFinite(fill) || fill < 0 || fill > CapacityKg!.Value)
                {
                    throw new ContentFormatException(
                        $"У бака «{Id}» запас (fill_kg) должен быть в пределах [0; capacity_kg].");
                }

                break;

            case ModuleKind.Rcs:
                RequirePropellant();
                RequirePositive(TorqueNm, "torque_nm", "момент");
                RequirePositive(ArmM, "arm_m", "плечо");
                RequirePositive(IspS, "isp_s", "удельный импульс");
                if (ThrustN is { } thrust)
                {
                    RequirePositive(thrust, "thrust_n", "тяга");
                }

                break;

            case ModuleKind.Gyro:
                // Гиродин крутит без рабочего тела: топливо не требуется, нужен только момент.
                RequirePositive(TorqueNm, "torque_nm", "момент");
                break;

            case ModuleKind.Launcher:
                RequirePositive(MissileMassKg, "missile_mass_kg", "масса ракеты");
                if (MissileCapacity is not > 0)
                {
                    throw new ContentFormatException(
                        $"У пусковой «{Id}» число ракет (missile_capacity) должно быть положительным целым числом.");
                }

                break;

            case ModuleKind.DecoyLauncher:
                if (Decoy is null)
                {
                    throw new ContentFormatException($"У отстрельщика «{Id}» не задано описание приманки (decoy).");
                }

                Decoy.Validate(Id);
                break;

            case ModuleKind.Sensor:
                ValidateSensor();
                break;

            case ModuleKind.Navigation:
            case ModuleKind.Habitat:
                break;

            default:
                throw new ContentFormatException($"У модуля «{Id}» неизвестный вид (kind): {Kind}.");
        }
    }

    private void ValidateReservedLimits()
    {
        foreach (var (value, field, what) in new[]
                 {
                     (EngineMaxContinuousSec, "engine_max_continuous_s", "предел непрерывной работы"),
                     (EngineLifeSec, "engine_life_s", "ресурс двигателя"),
                     (ThermalMassJPerK, "thermal_mass_j_per_k", "теплоёмкость"),
                     (MaxTemperatureK, "max_temperature_k", "предельная температура"),
                     (HeatRejectionW, "heat_rejection_w", "сброс тепла"),
                 })
        {
            if (value is { } number && (!double.IsFinite(number) || number <= 0))
            {
                throw new ContentFormatException(
                    $"У модуля «{Id}» {what} ({field}) должен быть положительным конечным числом.");
            }
        }
    }

    private void RequirePropellant()
    {
        if (string.IsNullOrWhiteSpace(Propellant))
        {
            throw new ContentFormatException($"У модуля «{Id}» не задан тип рабочего тела (propellant).");
        }
    }

    private void ValidateSensor()
    {
        if (Channels is null)
        {
            throw new ContentFormatException($"У сенсора «{Id}» не заданы каналы (channels).");
        }

        if (Tracking is null)
        {
            throw new ContentFormatException($"У сенсора «{Id}» не заданы правила обработки треков (tracking).");
        }

        Channels.Validate(Id);
        Tracking.Validate(Id);
    }

    private void ValidateThrottleMinimum()
    {
        if (ThrottleMin is not { } minimum)
        {
            return;
        }

        if (!double.IsFinite(minimum) || minimum < 0 || minimum >= 1)
        {
            throw new ContentFormatException(
                $"У двигателя «{Id}» нижняя граница тяги (throttle_min) должна быть в пределах [0, 1).");
        }
    }

    private void RequirePositive(double? value, string field, string what)
    {
        if (value is not { } number || !double.IsFinite(number) || number <= 0)
        {
            throw new ContentFormatException(
                $"У модуля «{Id}» {what} ({field}) должна быть положительным конечным числом.");
        }
    }

    private void RequireNonNegative(double value, string field, string what)
    {
        if (!double.IsFinite(value) || value < 0)
        {
            throw new ContentFormatException(
                $"У модуля «{Id}» {what} ({field}) должна быть неотрицательным конечным числом.");
        }
    }

    private static ModuleDefinition ParseCore(Func<ModuleDefinition?> deserialize)
    {
        var module = StrictJson.Parse(deserialize, "модуля");
        module.Validate();
        return module;
    }

    private string CanonicalJson() => JsonSerializer.Serialize(new
    {
        format_version = FormatVersion,
        id = Id,
        name = Name,
        kind = DataNames.Of(Kind),
        dry_mass_kg = DryMassKg,
        propellant = Propellant,
        thrust_n = ThrustN,
        isp_s = IspS,
        throttle_min = ThrottleMin,
        capacity_kg = CapacityKg,
        fill_kg = FillKg,
        jettisonable = Jettisonable,
        torque_nm = TorqueNm,
        arm_m = ArmM,
        missile_mass_kg = MissileMassKg,
        missile_capacity = MissileCapacity,
        decoy = Decoy?.Canonical(),
        channels = Channels?.Canonical(),
        tracking = Tracking?.Canonical(),
        effects = Effects?.ToJsonString(),
        engine_max_continuous_s = EngineMaxContinuousSec,
        engine_life_s = EngineLifeSec,
        thermal_mass_j_per_k = ThermalMassJPerK,
        max_temperature_k = MaxTemperatureK,
        heat_rejection_w = HeatRejectionW,
    });
}
