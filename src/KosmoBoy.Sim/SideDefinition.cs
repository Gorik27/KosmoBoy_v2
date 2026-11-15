using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Сторона сценария в данных. Необязательное поле <c>ship</c> называет загрузку корабля,
/// а <c>start</c> задаёт его стартовое состояние; без них сторона участвует в сценарии,
/// но корабля не имеет (так живут сценарии с пробным телом).
/// </summary>
public sealed record SideDefinition
{
    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Идентификатор корабля из папки <c>ships/</c>; файл прикрепляет клиент.</summary>
    [JsonPropertyName("ship")]
    public string? ShipId { get; init; }

    /// <summary>Стартовое состояние корабля стороны.</summary>
    [JsonPropertyName("start")]
    public StartStateDefinition? Start { get; init; }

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

        if (ShipId is not null && string.IsNullOrWhiteSpace(ShipId))
        {
            throw new ContentFormatException($"У стороны «{Id}» пустой идентификатор корабля (ship).");
        }

        if (ShipId is null && Start is not null)
        {
            throw new ContentFormatException(
                $"У стороны «{Id}» задано стартовое состояние (start) без корабля (ship).");
        }

        if (ShipId is not null && Start is null)
        {
            throw new ContentFormatException(
                $"У стороны «{Id}» задан корабль (ship) без стартового состояния (start).");
        }

        Start?.Validate($"стартового состояния стороны «{Id}» (start)");
    }

    internal void ValidateAgainst(StarSystemDefinition system)
    {
        Start?.ValidateAgainst(system, $"стартового состояния стороны «{Id}» (start)");
    }

    /// <summary>
    /// Каноническая форма для отпечатка: необязательные поля добавляются только когда заданы.
    /// Сторона без корабля и старта сериализуется ровно как до появления этих полей,
    /// поэтому отпечатки старых сценариев не меняются.
    /// </summary>
    internal JsonObject Canonical()
    {
        var side = new JsonObject
        {
            ["id"] = Id,
            ["name"] = Name,
        };

        if (ShipId is not null)
        {
            side["ship"] = ShipId;
        }

        if (Start is not null)
        {
            side["start"] = JsonSerializer.SerializeToNode(Start.Canonical());
        }

        return side;
    }
}
