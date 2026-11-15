using System.Text.Json;

namespace KosmoBoy.Sim;

/// <summary>Имена видов в данных: snake_case, как в JSON и в журнале.</summary>
internal static class DataNames
{
    public static string Of<TEnum>(TEnum value)
        where TEnum : struct, Enum =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
}
