using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Величина сигнатуры по трём секторам — нос, борт и корма — с линейной интерполяцией по углу
/// между осью корпуса и направлением на наблюдателя (тикет 05). Нос — 0, борт — π/2, корма — π.
/// </summary>
public sealed record SignatureSectorDefinition
{
    /// <summary>Значение в секторе носа.</summary>
    [JsonPropertyName("nose")]
    public required double Nose { get; init; }

    /// <summary>Значение в секторе борта.</summary>
    [JsonPropertyName("side")]
    public required double Side { get; init; }

    /// <summary>Значение в секторе кормы.</summary>
    [JsonPropertyName("stern")]
    public required double Stern { get; init; }

    /// <summary>Значение для ракурса <paramref name="aspectRad"/> в пределах [0, π].</summary>
    public double At(double aspectRad)
    {
        var angle = Math.Clamp(aspectRad, 0, Math.PI);
        const double quarter = Math.PI / 2;

        return angle <= quarter
            ? Nose + ((Side - Nose) * (angle / quarter))
            : Side + ((Stern - Side) * ((angle - quarter) / quarter));
    }

    internal void Validate(string context, double min, double max)
    {
        var requirement = double.IsPositiveInfinity(max)
            ? "неотрицательным конечным числом"
            : $"в пределах [{min:0.###}; {max:0.###}]";

        foreach (var (value, field) in new[] { (Nose, "nose"), (Side, "side"), (Stern, "stern") })
        {
            if (!double.IsFinite(value) || value < min || value > max)
            {
                throw new ContentFormatException(
                    $"У сигнатуры ({context}) значение {field} должно быть {requirement}.");
            }
        }
    }

    internal object Canonical() => new { nose = Nose, side = Side, stern = Stern };
}

/// <summary>
/// Сигнатура корабля (тикет 05): эффективная площадь рассеяния, оптическое сечение и альбедо
/// по трём секторам, температура радиаторов и доля мощности факела, уходящая в излучение.
/// Теплоотвод берётся из модулей корабля: суммарный <c>heat_rejection_w</c>.
/// </summary>
public sealed record SignatureDefinition
{
    /// <summary>
    /// Значения по умолчанию из справочника: корабль без сигнатуры в данных всё равно виден.
    /// </summary>
    public static SignatureDefinition Default { get; } = new()
    {
        RcsM2 = new SignatureSectorDefinition { Nose = 10, Side = 10, Stern = 10 },
        OpticalCrossM2 = new SignatureSectorDefinition { Nose = 30, Side = 30, Stern = 30 },
        Albedo = new SignatureSectorDefinition { Nose = 0.4, Side = 0.4, Stern = 0.4 },
        RadiatorTemperatureK = 400,
        PlumeRadiatedFraction = 0.2,
    };

    /// <summary>Эффективная площадь рассеяния (RCS), м², по секторам.</summary>
    [JsonPropertyName("rcs_m2")]
    public required SignatureSectorDefinition RcsM2 { get; init; }

    /// <summary>Оптическое сечение — площадь силуэта, м², по секторам.</summary>
    [JsonPropertyName("optical_cross_m2")]
    public required SignatureSectorDefinition OpticalCrossM2 { get; init; }

    /// <summary>Доля отражённого солнечного света, 0…1, по секторам.</summary>
    [JsonPropertyName("albedo")]
    public required SignatureSectorDefinition Albedo { get; init; }

    /// <summary>Температура радиаторов, К: пока только в данных и в уликах идентификации.</summary>
    [JsonPropertyName("radiator_temperature_k")]
    public required double RadiatorTemperatureK { get; init; }

    /// <summary>
    /// Доля мощности реактивной струи, уходящая в излучение факела, 0…1: сила излучения факела
    /// считается как <c>fraction · P_реакт / (4π)</c>.
    /// </summary>
    [JsonPropertyName("plume_radiated_fraction")]
    public required double PlumeRadiatedFraction { get; init; }

    internal void Validate()
    {
        if (RcsM2 is null || OpticalCrossM2 is null || Albedo is null)
        {
            throw new ContentFormatException(
                "У сигнатуры не заданы сектора: нужны rcs_m2, optical_cross_m2 и albedo.");
        }

        RcsM2.Validate("rcs_m2", 0, double.PositiveInfinity);
        OpticalCrossM2.Validate("optical_cross_m2", 0, double.PositiveInfinity);
        Albedo.Validate("albedo", 0, 1);

        if (!double.IsFinite(RadiatorTemperatureK) || RadiatorTemperatureK <= 0)
        {
            throw new ContentFormatException(
                "У сигнатуры температура радиаторов (radiator_temperature_k) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(PlumeRadiatedFraction) || PlumeRadiatedFraction < 0 || PlumeRadiatedFraction > 1)
        {
            throw new ContentFormatException(
                "У сигнатуры доля излучения факела (plume_radiated_fraction) должна быть в пределах [0; 1].");
        }
    }

    internal object Canonical() => new
    {
        rcs_m2 = RcsM2.Canonical(),
        optical_cross_m2 = OpticalCrossM2.Canonical(),
        albedo = Albedo.Canonical(),
        radiator_temperature_k = RadiatorTemperatureK,
        plume_radiated_fraction = PlumeRadiatedFraction,
    };
}

/// <summary>
/// Сигнатура конкретного корабля: сектора из данных и теплоотвод, собранный из модулей.
/// Заодно считает силы излучения, по которым корабль замечают пассивные каналы.
/// </summary>
internal sealed class ShipSignature
{
    private readonly SignatureSectorDefinition _rcs;
    private readonly SignatureSectorDefinition _opticalCross;
    private readonly SignatureSectorDefinition _albedo;

    public ShipSignature(SignatureDefinition definition, double radiatorHeatRejectionW)
    {
        ArgumentNullException.ThrowIfNull(definition);

        _rcs = definition.RcsM2;
        _opticalCross = definition.OpticalCrossM2;
        _albedo = definition.Albedo;
        RadiatorTemperatureK = definition.RadiatorTemperatureK;
        PlumeRadiatedFraction = definition.PlumeRadiatedFraction;
        RadiatorHeatRejectionW = Math.Max(radiatorHeatRejectionW, 0);
    }

    public double RadiatorHeatRejectionW { get; }

    public double RadiatorTemperatureK { get; }

    public double PlumeRadiatedFraction { get; }

    /// <summary>Эффективная площадь рассеяния для ракурса, м².</summary>
    public double RcsM2(double aspectRad) => _rcs.At(aspectRad);

    /// <summary>Оптическое сечение для ракурса, м².</summary>
    public double OpticalCrossM2(double aspectRad) => _opticalCross.At(aspectRad);

    /// <summary>Альбедо для ракурса, 0…1.</summary>
    public double Albedo(double aspectRad) => _albedo.At(aspectRad);

    /// <summary>Сила излучения радиаторов, Вт/ср: <c>P_отх/(4π)</c>.</summary>
    public double RadiatorIntensityWPerSr => RadiatorHeatRejectionW / (4 * Math.PI);

    /// <summary>
    /// Сила излучения факела, Вт/ср: доля мощности реактивной струи <c>P_реакт = F·Isp·g₀/2</c>.
    /// Нулевая тяга — нулевой факел.
    /// </summary>
    public double PlumeIntensityWPerSr(double thrustN, double ispSec) =>
        thrustN > 0 && ispSec > 0
            ? PlumeRadiatedFraction * thrustN * ispSec * PhysicsConstants.StandardGravity / (2 * 4 * Math.PI)
            : 0;
}
