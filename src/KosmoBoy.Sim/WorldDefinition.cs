using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Определение мира: файл сценария формата 1. Строгий JSON в UTF-8, ключи — snake_case,
/// значения — в СИ. Неизвестные поля и пропущенные обязательные отвергаются;
/// необязательное поле получает значение по умолчанию, а не ошибку.
/// </summary>
public sealed class WorldDefinition
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Эпоха по умолчанию — 2100-01-01T00:00:00Z в секундах от 1970-01-01.</summary>
    public const double DefaultEpochUnixSeconds = 4102444800;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    private string? _fingerprint;

    [JsonPropertyName("format_version")]
    public required int FormatVersion { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Эпоха сценария: секунды от 1970-01-01T00:00:00Z. Календарь — принадлежность интерфейса.</summary>
    [JsonPropertyName("epoch_unix_s")]
    public double EpochUnixSeconds { get; init; } = DefaultEpochUnixSeconds;

    /// <summary>Лимит времени боя: при его достижении бой заканчивается вничью по времени.</summary>
    [JsonPropertyName("time_limit_s")]
    public required double TimeLimitSeconds { get; init; }

    [JsonPropertyName("sides")]
    public required IReadOnlyList<SideDefinition> Sides { get; init; }

    /// <summary>Короткий хеш канонической формы файла: входит в манифест сохранения и в отчёт.</summary>
    [JsonIgnore]
    public string Fingerprint => _fingerprint ??= Hashing.Short(CanonicalJson());

    public static WorldDefinition Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        return ParseCore(() => JsonSerializer.Deserialize<WorldDefinition>(json, JsonOptions));
    }

    public static WorldDefinition Parse(Stream utf8Stream)
    {
        ArgumentNullException.ThrowIfNull(utf8Stream);

        return ParseCore(() => JsonSerializer.Deserialize<WorldDefinition>(utf8Stream, JsonOptions));
    }

    internal void Validate()
    {
        if (FormatVersion != CurrentFormatVersion)
        {
            throw new ContentFormatException(
                $"Неподдерживаемая версия формата сценария: {FormatVersion}. Поддерживается версия {CurrentFormatVersion}.");
        }

        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new ContentFormatException("В сценарии не задан идентификатор (id).");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new ContentFormatException("В сценарии не задано имя (name).");
        }

        if (!double.IsFinite(EpochUnixSeconds))
        {
            throw new ContentFormatException("Эпоха сценария (epoch_unix_s) должна быть конечным числом.");
        }

        if (!double.IsFinite(TimeLimitSeconds) || TimeLimitSeconds <= 0)
        {
            throw new ContentFormatException("Лимит времени сценария (time_limit_s) должен быть положительным конечным числом.");
        }

        if (Sides is null || Sides.Count == 0)
        {
            throw new ContentFormatException("В сценарии нет ни одной стороны (sides).");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var side in Sides)
        {
            if (side is null)
            {
                throw new ContentFormatException("В списке сторон (sides) есть пустая запись.");
            }

            side.Validate();

            if (!seen.Add(side.Id))
            {
                throw new ContentFormatException($"Сторона «{side.Id}» встречается в сценарии больше одного раза.");
            }
        }
    }

    private static WorldDefinition ParseCore(Func<WorldDefinition?> deserialize)
    {
        WorldDefinition world;
        try
        {
            world = deserialize() ?? throw new ContentFormatException("Файл сценария пуст.");
        }
        catch (JsonException exception)
        {
            throw FormatError(exception);
        }

        world.Validate();
        return world;
    }

    private static ContentFormatException FormatError(JsonException exception)
    {
        var place = exception.LineNumber is { } line
            ? $"строка {(line + 1).ToString(CultureInfo.InvariantCulture)}, " +
              $"позиция {((exception.BytePositionInLine ?? 0) + 1).ToString(CultureInfo.InvariantCulture)}"
            : "место не указано";
        var field = exception.Path is null or "" or "$" ? string.Empty : $", поле {exception.Path}";

        return new ContentFormatException($"Файл сценария не соответствует формату: {place}{field}.", exception);
    }

    private string CanonicalJson() => JsonSerializer.Serialize(new
    {
        format_version = FormatVersion,
        id = Id,
        name = Name,
        epoch_unix_s = EpochUnixSeconds,
        time_limit_s = TimeLimitSeconds,
        sides = Sides.Select(side => new { id = side.Id, name = side.Name }).ToArray(),
    });
}
