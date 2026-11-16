using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Описание приманки в отстрельщике (тикет 05, ревизия Q12): физический объект с массой,
/// сигнатурой по трём секторам и сроком жизни. Двигателя у приманки нет, поэтому она
/// не ускоряется и не маневрирует — это одновременно её предел и улика для различения.
/// В первой версии тип один — тепловая ловушка; дипольное облако, уголковый отражатель
/// и надувной имитатор будут пресетами этого же объекта.
/// </summary>
public sealed record DecoyLauncherDefinition
{
    /// <summary>Тип приманки в данных, например <c>thermal</c>.</summary>
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    /// <summary>Масса одной приманки, кг: отстрел уменьшает массу корабля.</summary>
    [JsonPropertyName("mass_kg")]
    public required double MassKg { get; init; }

    /// <summary>Число приманок в одном отстрельщике.</summary>
    [JsonPropertyName("capacity")]
    public required int Capacity { get; init; }

    /// <summary>Время жизни приманки, с: по истечении она сгорает и исчезает из мира.</summary>
    [JsonPropertyName("lifetime_s")]
    public required double LifetimeS { get; init; }

    /// <summary>Полная излучаемая мощность, Вт: сила излучения считается как <c>P/(4π)</c>.</summary>
    [JsonPropertyName("radiated_power_w")]
    public required double RadiatedPowerW { get; init; }

    /// <summary>Физическая длина приманки, м: по ней разрешается силуэт и работает различение.</summary>
    [JsonPropertyName("length_m")]
    public required double LengthM { get; init; }

    /// <summary>Скорость выброса относительно корабля, м/с. Малый импульс — приманка почти дрейфует.</summary>
    [JsonPropertyName("eject_speed_m_s")]
    public required double EjectSpeedMS { get; init; }

    /// <summary>Сигнатура приманки: RCS, оптическое сечение и альбедо по секторам, температура.</summary>
    [JsonPropertyName("signature")]
    public required SignatureDefinition Signature { get; init; }

    internal void Validate(string moduleId)
    {
        if (string.IsNullOrWhiteSpace(Type))
        {
            throw new ContentFormatException($"У отстрельщика «{moduleId}» не задан тип приманки (type).");
        }

        RequirePositive(MassKg, "mass_kg", "масса приманки", moduleId);
        RequirePositive(LifetimeS, "lifetime_s", "время жизни приманки", moduleId);
        RequirePositive(RadiatedPowerW, "radiated_power_w", "излучаемая мощность приманки", moduleId);
        RequirePositive(LengthM, "length_m", "длина приманки", moduleId);
        RequirePositive(EjectSpeedMS, "eject_speed_m_s", "скорость выброса приманки", moduleId);

        if (Capacity <= 0)
        {
            throw new ContentFormatException(
                $"У отстрельщика «{moduleId}» число приманок (capacity) должно быть положительным целым числом.");
        }

        if (Signature is null)
        {
            throw new ContentFormatException($"У отстрельщика «{moduleId}» не задана сигнатура приманки (signature).");
        }

        Signature.Validate();
    }

    internal object Canonical() => new
    {
        type = Type,
        mass_kg = MassKg,
        capacity = Capacity,
        lifetime_s = LifetimeS,
        radiated_power_w = RadiatedPowerW,
        length_m = LengthM,
        eject_speed_m_s = EjectSpeedMS,
        signature = Signature.Canonical(),
    };

    private static void RequirePositive(double value, string field, string what, string moduleId)
    {
        if (!double.IsFinite(value) || value <= 0)
        {
            throw new ContentFormatException(
                $"У отстрельщика «{moduleId}» {what} ({field}) должна быть положительным конечным числом.");
        }
    }
}
