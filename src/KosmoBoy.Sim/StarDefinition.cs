using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>Звезда карты. Начало мировых координат — в звезде, её положение от времени не зависит.</summary>
public sealed record StarDefinition
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("mass_kg")]
    public required double MassKg { get; init; }

    [JsonPropertyName("radius_m")]
    public required double RadiusM { get; init; }

    /// <summary>
    /// Полная светимость звезды, Вт: задаёт облучённость тел и отражённый ими солнечный свет.
    /// Отсутствие — значение по умолчанию из справочника (<see cref="PhysicsConstants.DefaultStarLuminosityW"/>).
    /// </summary>
    [JsonPropertyName("luminosity_w")]
    public double? LuminosityW { get; init; }

    /// <summary>Светимость карты: заданная в данных или значение по умолчанию.</summary>
    [JsonIgnore]
    public double EffectiveLuminosityW => LuminosityW ?? PhysicsConstants.DefaultStarLuminosityW;

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("У звезды не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException($"У звезды «{Id}» не задано имя (name).");
        }

        ValidatePhysical(Id, MassKg, RadiusM);

        if (LuminosityW is { } luminosity && (!double.IsFinite(luminosity) || luminosity <= 0))
        {
            throw new ContentFormatException(
                $"У звезды «{Id}» светимость (luminosity_w) должна быть положительным конечным числом.");
        }
    }

    internal static void ValidatePhysical(string id, double massKg, double radiusM)
    {
        if (!double.IsFinite(massKg) || massKg <= 0)
        {
            throw new ContentFormatException($"У тела «{id}» масса (mass_kg) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(radiusM) || radiusM <= 0)
        {
            throw new ContentFormatException($"У тела «{id}» радиус (radius_m) должен быть положительным конечным числом.");
        }
    }
}
