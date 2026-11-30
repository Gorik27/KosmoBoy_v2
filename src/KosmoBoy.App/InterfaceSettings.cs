using System.Text.Json;

namespace KosmoBoy.App;

/// <summary>
/// Настройки интерфейса из <c>ui/settings.json</c> (тикет 94): лёгкий файл по образцу
/// раскладок — загрузка через <see cref="AppPaths"/>, дефолт при отсутствии файла,
/// безопасный разбор с предупреждениями. Файл только читается: правит его игрок вручную.
/// </summary>
internal sealed class InterfaceSettings
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Порог множителя для ручного поворота: выше него темп сбрасывается к порогу.</summary>
    public const double DefaultManualAttitudeWarpCap = 5;

    private InterfaceSettings(double manualAttitudeWarpCap, IReadOnlyList<string> warnings)
    {
        ManualAttitudeWarpCap = manualAttitudeWarpCap;
        Warnings = warnings;
    }

    public double ManualAttitudeWarpCap { get; }

    public IReadOnlyList<string> Warnings { get; }

    public static InterfaceSettings Default { get; } = new(DefaultManualAttitudeWarpCap, []);

    public static InterfaceSettings Load(string? path)
    {
        if (path is null)
        {
            return Default;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return WithWarning(Default, $"Файл настроек «{path}»: ожидается JSON-объект.");
            }

            if (root.TryGetProperty("format_version", out var version)
                && (version.ValueKind != JsonValueKind.Number || version.GetInt32() != CurrentFormatVersion))
            {
                return WithWarning(Default, $"Файл настроек «{path}»: ожидается формат {CurrentFormatVersion}.");
            }

            var cap = Default.ManualAttitudeWarpCap;
            var warnings = new List<string>();
            if (root.TryGetProperty("manual_attitude_warp_cap", out var capElement))
            {
                if (capElement.ValueKind == JsonValueKind.Number
                    && capElement.TryGetDouble(out var value)
                    && double.IsFinite(value)
                    && value > 0)
                {
                    cap = value;
                }
                else
                {
                    warnings.Add(
                        $"Файл настроек «{path}»: manual_attitude_warp_cap должен быть положительным числом. Взято значение по умолчанию {Default.ManualAttitudeWarpCap}.");
                }
            }

            return new InterfaceSettings(cap, warnings);
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or JsonException
                or FormatException or InvalidOperationException)
        {
            return WithWarning(Default, $"Не удалось прочитать настройки «{path}»: {exception.Message}. Взяты значения по умолчанию.");
        }
    }

    private static InterfaceSettings WithWarning(InterfaceSettings source, string warning) =>
        new(source.ManualAttitudeWarpCap, [.. source.Warnings, warning]);
}
