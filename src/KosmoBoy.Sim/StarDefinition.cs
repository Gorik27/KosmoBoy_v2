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
