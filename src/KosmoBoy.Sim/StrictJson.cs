using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KosmoBoy.Sim;

/// <summary>
/// Разбор строгого JSON контента: неизвестные поля и пропущенные обязательные отвергаются,
/// ошибка называет строку, позицию и поле. Комментариев и хвостовых запятых нет.
/// </summary>
internal static class StrictJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        // Перечисления в контенте пишутся snake_case, как и имена полей: "engine", "rcs".
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static T Parse<T>(Func<T?> deserialize, string what)
        where T : class
    {
        T value;
        try
        {
            value = deserialize() ?? throw new ContentFormatException($"Файл {what} пуст.");
        }
        catch (JsonException exception)
        {
            throw FormatError(exception, what);
        }

        return value;
    }

    private static ContentFormatException FormatError(JsonException exception, string what)
    {
        var place = exception.LineNumber is { } line
            ? $"строка {(line + 1).ToString(CultureInfo.InvariantCulture)}, " +
              $"позиция {((exception.BytePositionInLine ?? 0) + 1).ToString(CultureInfo.InvariantCulture)}"
            : "место не указано";

        return new ContentFormatException($"Файл {what} не соответствует формату: {place}{FieldHint(exception)}.", exception);
    }

    /// <summary>
    /// Поле из пути JSON, а для пропущенных обязательных полей — их имена из сообщения
    /// <see cref="JsonException"/>: у такой ошибки путь один на весь объект.
    /// </summary>
    private static string FieldHint(JsonException exception)
    {
        if (exception.Path is { Length: > 1 } path)
        {
            return $", поле {path}";
        }

        const string marker = "missing required properties including: ";
        var index = exception.Message.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return string.Empty;
        }

        var names = exception.Message[(index + marker.Length)..].TrimEnd('.').Replace("'", string.Empty);
        return $", не заданы обязательные поля: {names}";
    }
}
