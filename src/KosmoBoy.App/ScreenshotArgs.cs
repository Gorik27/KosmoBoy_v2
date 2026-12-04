using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KosmoBoy.App;

/// <summary>Разобранные аргументы режима --screenshot (тикет 51).</summary>
internal sealed record ScreenshotOptions(
    string ScenarioPath,
    string OutputPath,
    double TimeSec,
    JsonObject? Order,
    JsonObject? Node,
    int Width,
    int Height,
    ViewLevel View,
    double? MetersPerPixel,
    bool SettlePrediction,
    int LiveFrames,
    string? TargetBodyId = null);

/// <summary>
/// Разбор командной строки headless-скриншота:
/// <c>KosmoBoy --screenshot &lt;scenario.json&gt; --out &lt;shot.png&gt; [--time сек] [--order json]
/// [--node json] [--size WxH] [--view ship|planet|helio] [--mpp м/пкс] [--settle-prediction]
/// [--live-frames N]</c>.
/// </summary>
internal static class ScreenshotArgs
{
    public const int DefaultWidth = 1400;
    public const int DefaultHeight = 860;

    public static bool IsRequested(IReadOnlyList<string> args) =>
        args.Contains("--screenshot", StringComparer.Ordinal);

    public static bool TryParse(IReadOnlyList<string> args, out ScreenshotOptions? options, out string error)
    {
        options = null;
        error = string.Empty;
        string? scenario = null;
        string? output = null;
        var timeSec = 0.0;
        JsonObject? order = null;
        JsonObject? node = null;
        var width = DefaultWidth;
        var height = DefaultHeight;
        var view = ViewLevel.Ship;
        double? metersPerPixel = null;
        var settle = false;
        var liveFramesCount = 0;
        string? targetBodyId = null;

        var index = 0;
        while (index < args.Count)
        {
            var argument = args[index];
            switch (argument)
            {
                case "--screenshot":
                    if (!TryValue(args, ref index, argument, out var scenarioValue, ref error))
                    {
                        return false;
                    }

                    scenario = scenarioValue;
                    break;

                case "--out":
                    if (!TryValue(args, ref index, argument, out var outputValue, ref error))
                    {
                        return false;
                    }

                    output = outputValue;
                    break;

                case "--time":
                    if (!TryValue(args, ref index, argument, out var timeValue, ref error))
                    {
                        return false;
                    }

                    if (!double.TryParse(timeValue, NumberStyles.Float, CultureInfo.InvariantCulture, out timeSec)
                        || !double.IsFinite(timeSec)
                        || timeSec < 0)
                    {
                        error = $"--time expects a non-negative number of seconds, got '{timeValue}'.";
                        return false;
                    }

                    break;

                case "--order":
                    if (!TryValue(args, ref index, argument, out var orderValue, ref error))
                    {
                        return false;
                    }

                    if (!TryParseOrder(orderValue, out order, out error))
                    {
                        return false;
                    }

                    break;

                case "--node":
                    if (!TryValue(args, ref index, argument, out var nodeValue, ref error))
                    {
                        return false;
                    }

                    if (!TryParseJson(nodeValue, "--node", out node, out error))
                    {
                        return false;
                    }

                    break;

                case "--size":
                    if (!TryValue(args, ref index, argument, out var sizeValue, ref error))
                    {
                        return false;
                    }

                    var parts = sizeValue.Split('x');
                    if (parts.Length != 2
                        || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out width)
                        || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out height)
                        || width < 100
                        || width > 16384
                        || height < 100
                        || height > 16384)
                    {
                        error = $"--size expects WxH with both sides in 100..16384, got '{sizeValue}'.";
                        return false;
                    }

                    break;

                case "--view":
                    if (!TryValue(args, ref index, argument, out var viewValue, ref error))
                    {
                        return false;
                    }

                    view = viewValue switch
                    {
                        "ship" => ViewLevel.Ship,
                        "planet" => ViewLevel.Planet,
                        "helio" => ViewLevel.Heliocentric,
                        _ => (ViewLevel)(-1),
                    };
                    if ((int)view == -1)
                    {
                        error = $"--view expects ship, planet or helio, got '{viewValue}'.";
                        return false;
                    }

                    break;

                case "--mpp":
                    if (!TryValue(args, ref index, argument, out var mppValue, ref error))
                    {
                        return false;
                    }

                    if (!double.TryParse(mppValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var mpp)
                        || !double.IsFinite(mpp)
                        || mpp <= 0)
                    {
                        error = $"--mpp expects a positive number of meters per pixel, got '{mppValue}'.";
                        return false;
                    }

                    metersPerPixel = mpp;
                    break;

                case "--settle-prediction":
                    settle = true;
                    break;

                // Прогноз живой веткой (тикет 107): N кадров асинхронного прогноза вместо
                // синхронного расчёта — детерминированное воспроизведение живого окна.
                case "--live-frames":
                    if (!TryValue(args, ref index, argument, out var liveValue, ref error))
                    {
                        return false;
                    }

                    if (!int.TryParse(liveValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var liveFrames)
                        || liveFrames < 0)
                    {
                        error = $"--live-frames expects a non-negative integer, got '{liveValue}'.";
                        return false;
                    }

                    liveFramesCount = liveFrames;
                    break;

                // Прототип тикета 103: цель маркеров в headless-кадре — тело карты по id.
                case "--target":
                    if (!TryValue(args, ref index, argument, out var targetValue, ref error))
                    {
                        return false;
                    }

                    targetBodyId = targetValue;
                    break;

                default:
                    if (argument.StartsWith("--", StringComparison.Ordinal))
                    {
                        error = $"Unknown option '{argument}'.";
                        return false;
                    }

                    if (scenario is not null)
                    {
                        error = $"Unexpected extra argument '{argument}'.";
                        return false;
                    }

                    scenario = argument;
                    break;
            }

            index++;
        }

        if (scenario is null)
        {
            error = "--screenshot requires a scenario path.";
            return false;
        }

        if (output is null)
        {
            error = "--out is required in --screenshot mode.";
            return false;
        }

        // Взаимоисключающие режимы прогноза (тикет 107): settle считает синхронно, live-frames —
        // живой веткой; сочетание молча теряло бы семантику settle.
        if (settle && liveFramesCount > 0)
        {
            error = "--settle-prediction and --live-frames are mutually exclusive.";
            return false;
        }

        options = new ScreenshotOptions(
            scenario, output, timeSec, order, node, width, height, view, metersPerPixel, settle,
            liveFramesCount, targetBodyId);
        return true;
    }

    /// <summary>JSON-значение опции — либо литерал JSON, либо путь к JSON-файлу с ним.</summary>
    private static bool TryParseJson(string value, string option, out JsonObject? node, out string error)
    {
        node = null;
        error = string.Empty;
        string json;
        var trimmed = value.TrimStart();
        if (trimmed.StartsWith('{'))
        {
            json = value;
        }
        else
        {
            if (!File.Exists(value))
            {
                error = $"{option} expects inline JSON or a path to an existing JSON file, got '{value}'.";
                return false;
            }

            json = File.ReadAllText(value);
        }

        try
        {
            if (JsonNode.Parse(json) is not JsonObject parsed)
            {
                error = $"{option} JSON must be an object.";
                return false;
            }

            node = parsed;
            return true;
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            error = $"{option} is not valid JSON: {exception.Message}";
            return false;
        }
    }

    /// <summary>Приказ — либо литерал JSON, либо путь к JSON-файлу с ним.</summary>
    private static bool TryParseOrder(string value, out JsonObject? order, out string error) =>
        TryParseJson(value, "--order", out order, out error) && order is not null;

    private static bool TryValue(
        IReadOnlyList<string> args,
        ref int index,
        string option,
        out string value,
        ref string error)
    {
        value = string.Empty;
        if (index + 1 >= args.Count)
        {
            error = $"{option} expects a value.";
            return false;
        }

        value = args[index + 1];
        index++;
        return true;
    }
}
