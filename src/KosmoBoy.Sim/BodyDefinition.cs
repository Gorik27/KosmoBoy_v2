using System.Text.Json;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Тело карты: масса, радиус и орбитальные элементы орбиты вокруг звезды.
/// Тело не интегрируется в рантайме — его положение берётся из эфемерид.
/// </summary>
public sealed record BodyDefinition
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("mass_kg")]
    public required double MassKg { get; init; }

    [JsonPropertyName("radius_m")]
    public required double RadiusM { get; init; }

    [JsonPropertyName("orbit")]
    public required OrbitElements Orbit { get; init; }

    /// <summary>Зарезервировано под атмосферу и сопротивление: секция принимается, но не читается.</summary>
    [JsonPropertyName("atmosphere")]
    public JsonElement? Atmosphere { get; init; }

    /// <summary>Зарезервировано под несферичность гравитации J₂: секция принимается, но не читается.</summary>
    [JsonPropertyName("j2")]
    public JsonElement? J2 { get; init; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("У тела не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException($"У тела «{Id}» не задано имя (name).");
        }

        StarDefinition.ValidatePhysical(Id, MassKg, RadiusM);

        if (Orbit is null)
        {
            throw new ContentFormatException($"У тела «{Id}» не задана орбита (orbit).");
        }

        Orbit.Validate($"тело «{Id}»");
    }
}
