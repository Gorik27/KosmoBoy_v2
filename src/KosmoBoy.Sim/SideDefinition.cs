using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>Сторона сценария в данных.</summary>
public sealed record SideDefinition
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("У стороны не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException($"У стороны «{Id}» не задано имя (name).");
        }
    }
}
