using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Карта звёздной системы: звезда и тела с массами, радиусами и орбитальными элементами.
/// Формат 1, строгий JSON в UTF-8, значения в СИ. Движок не знает имён тел и констант системы:
/// новая карта — новый файл, а не новый код.
/// </summary>
public sealed class StarSystemDefinition
{
    public const int CurrentFormatVersion = 1;

    private string? _fingerprint;

    /// <summary>Момент, на который заданы орбитальные элементы, в секундах от 1970-01-01T00:00:00Z.</summary>
    public const double DefaultEpochUnixSeconds = WorldDefinition.DefaultEpochUnixSeconds;

    [JsonPropertyName("format_version")]
    public required int FormatVersion { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("epoch_unix_s")]
    public double EpochUnixSeconds { get; init; } = DefaultEpochUnixSeconds;

    [JsonPropertyName("star")]
    public required StarDefinition Star { get; init; }

    [JsonPropertyName("bodies")]
    public required IReadOnlyList<BodyDefinition> Bodies { get; init; }

    /// <summary>Короткий отпечаток канонической формы файла карты.</summary>
    [JsonIgnore]
    public string Fingerprint => _fingerprint ??= Hashing.Short(CanonicalJson());

    public static StarSystemDefinition Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        return ParseCore(() => JsonSerializer.Deserialize<StarSystemDefinition>(json, StrictJson.Options));
    }

    public static StarSystemDefinition Parse(Stream utf8Stream)
    {
        ArgumentNullException.ThrowIfNull(utf8Stream);

        return ParseCore(() => JsonSerializer.Deserialize<StarSystemDefinition>(utf8Stream, StrictJson.Options));
    }

    internal IEphemeris CreateEphemeris() => new KeplerEphemeris(this);

    internal void Validate()
    {
        if (FormatVersion != CurrentFormatVersion)
        {
            throw new ContentFormatException(
                $"Неподдерживаемая версия формата карты: {FormatVersion}. Поддерживается версия {CurrentFormatVersion}.");
        }

        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("В карте не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException("В карте не задано имя (name).");
        }

        if (!double.IsFinite(EpochUnixSeconds))
        {
            throw new ContentFormatException("Эпоха карты (epoch_unix_s) должна быть конечным числом.");
        }

        if (Star is null)
        {
            throw new ContentFormatException($"В карте «{Id}» не задана звезда (star).");
        }

        Star.Validate();

        if (Bodies is null)
        {
            throw new ContentFormatException($"В карте «{Id}» не задан список тел (bodies).");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal) { Star.Id };
        foreach (var body in Bodies)
        {
            if (body is null)
            {
                throw new ContentFormatException($"В списке тел карты «{Id}» есть пустая запись.");
            }

            body.Validate();

            if (!seen.Add(body.Id))
            {
                throw new ContentFormatException($"Тело «{body.Id}» встречается в карте «{Id}» больше одного раза.");
            }
        }
    }

    private static StarSystemDefinition ParseCore(Func<StarSystemDefinition?> deserialize)
    {
        var system = StrictJson.Parse(deserialize, "карты");
        system.Validate();
        return system;
    }

    private string CanonicalJson()
    {
        var star = new JsonObject
        {
            ["id"] = Star.Id,
            ["name"] = Star.Name,
            ["mass_kg"] = Star.MassKg,
            ["radius_m"] = Star.RadiusM,
        };

        // Необязательное поле входит в отпечаток только когда задано: карты без него
        // сохраняют свою идентичность.
        if (Star.LuminosityW is { } luminosity)
        {
            star["luminosity_w"] = luminosity;
        }

        return JsonSerializer.Serialize(new
        {
            format_version = FormatVersion,
            id = Id,
            name = Name,
            epoch_unix_s = EpochUnixSeconds,
            star,
            bodies = Bodies.Select(body => new
            {
                id = body.Id,
                name = body.Name,
                mass_kg = body.MassKg,
                radius_m = body.RadiusM,
                orbit = body.Orbit.Canonical(),
            }).ToArray(),
        });
    }
}
