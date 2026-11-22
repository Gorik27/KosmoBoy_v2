using System.Text.Json;
using Avalonia;
using Avalonia.Input;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Привязки клавиш из текстового файла <c>ui/keybindings.json</c>. Файл рядом с <c>.exe</c>;
/// неизвестная клавиша не ломает запуск, а попадает в список предупреждений панели статуса.
/// </summary>
internal sealed class Keymap
{
    public const int CurrentFormatVersion = 1;

    private static readonly IReadOnlyDictionary<string, string> Defaults =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["view.ship"] = "D1",
            ["view.planet"] = "D2",
            ["view.heliocentric"] = "D3",
            ["view.inertial"] = "R",
            ["view.orientation"] = "V",
            ["view.fitSystem"] = "H",
            ["center.ship"] = "F",
            ["center.target"] = "T",
            ["center.level"] = "C",
            ["time.pause"] = "P",
            ["time.untilEvent"] = "E",
            ["time.slower"] = "OemComma",
            ["time.faster"] = "OemPeriod",
            ["time.base"] = "Back", // Key.Back — Backspace
            ["rotate.left"] = "A",
            ["rotate.right"] = "D",
            ["throttle.up"] = "W",
            ["throttle.down"] = "S",
            ["engine.toggle"] = "Space",
            ["layout.preset1"] = "F5",
            ["layout.preset2"] = "F6",
            ["layout.preset3"] = "F7",
            ["grid.toggle"] = "G",
            ["approach.toggle"] = "X",
            ["burn.execute"] = "Enter",
            ["burn.preset"] = "B",
            ["burn.magnitudeUp"] = "Up",
            ["burn.magnitudeDown"] = "Down",
            ["debug.eye"] = "F2",
            ["debug.refuel"] = "F3",
            ["help.toggle"] = "F1",
        };

    private readonly Dictionary<Key, string> _actionsByKey = [];

    private Keymap(IReadOnlyDictionary<string, Key> keys, IReadOnlyList<string> warnings)
    {
        Keys = keys;
        Warnings = warnings;
        foreach (var (action, key) in keys)
        {
            _actionsByKey[key] = action;
        }
    }

    public IReadOnlyDictionary<string, Key> Keys { get; }

    public IReadOnlyList<string> Warnings { get; }

    public static Keymap Default { get; } = FromDefaults([]);

    public static Keymap Load(string? path)
    {
        var warnings = new List<string>();
        if (path is null)
        {
            warnings.Add("Файл привязок клавиш не найден: взяты значения по умолчанию.");
            return FromDefaults(warnings);
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format_version", out var version)
                || version.GetInt32() != CurrentFormatVersion)
            {
                warnings.Add($"Файл привязок «{path}»: ожидается формат {CurrentFormatVersion}.");
                return FromDefaults(warnings);
            }

            if (!root.TryGetProperty("bindings", out var bindings) || bindings.ValueKind != JsonValueKind.Object)
            {
                warnings.Add($"Файл привязок «{path}»: нет объекта bindings.");
                return FromDefaults(warnings);
            }

            var keys = new Dictionary<string, Key>(StringComparer.Ordinal);
            foreach (var action in Defaults.Keys)
            {
                keys[action] = Parse(Defaults[action], action, warnings);
            }

            foreach (var binding in bindings.EnumerateObject())
            {
                if (!keys.ContainsKey(binding.Name))
                {
                    warnings.Add($"Привязка «{binding.Name}» неизвестна и пропущена.");
                    continue;
                }

                var text = ReadKeyText(binding.Value);
                if (text is null)
                {
                    warnings.Add($"Привязка «{binding.Name}»: ожидается имя клавиши или их список.");
                    continue;
                }

                keys[binding.Name] = Parse(text, binding.Name, warnings);
            }

            return new Keymap(keys, warnings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
        {
            warnings.Add($"Не удалось прочитать привязки «{path}»: {exception.Message}. Взяты значения по умолчанию.");
            return FromDefaults(warnings);
        }
    }

    public string? ActionFor(Key key) => _actionsByKey.TryGetValue(key, out var action) ? action : null;

    private static string? ReadKeyText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Array when value.GetArrayLength() > 0 && value[0].ValueKind == JsonValueKind.String
            => value[0].GetString(),
        _ => null,
    };

    private static Key Parse(string text, string action, List<string> warnings)
    {
        if (Enum.TryParse<Key>(text, ignoreCase: true, out var key) && key != Key.None)
        {
            return key;
        }

        warnings.Add($"Привязка «{action}»: клавиша «{text}» не распознана.");
        return Key.None;
    }

    private static Keymap FromDefaults(List<string> warnings)
    {
        var keys = new Dictionary<string, Key>(StringComparer.Ordinal);
        foreach (var (action, text) in Defaults)
        {
            keys[action] = Parse(text, action, warnings);
        }

        return new Keymap(keys, warnings);
    }
}

/// <summary>Положение панели в долях окна: 0 — левый/верхний край, 1 — правый/нижний.</summary>
internal sealed record PanelPlacement(double X, double Y, double Width, double Height)
{
    public Rect ToRect(Rect bounds) => new(
        bounds.X + (bounds.Width * X),
        bounds.Y + (bounds.Height * Y),
        Math.Max(1, bounds.Width * Width),
        Math.Max(1, bounds.Height * Height));

    public static PanelPlacement Default => new(0.02, 0.02, 0.3, 0.3);
}

/// <summary>Пресет раскладки: имя и места панелей. Переключается только вручную.</summary>
internal sealed record LayoutPreset(
    string Id,
    string Name,
    IReadOnlyDictionary<string, PanelPlacement> Panels);

/// <summary>
/// Раскладки из <c>ui/layouts.json</c>. Шесть панелей милестоуна 4 — статус, корабль, навигация,
/// цель, события и прожиг; борткомпьютер (тикет 26) и скрипты (тикет 32) добавятся своими именами,
/// а файл уже сейчас принимает незнакомые имена и сообщает, что панель пока не показывается.
/// </summary>
internal sealed class LayoutSettings
{
    public const int CurrentFormatVersion = 1;

    public static readonly string[] KnownPanels = ["status", "ship", "navigation", "target", "events", "maneuver"];

    private LayoutSettings(IReadOnlyList<LayoutPreset> presets, IReadOnlyList<string> warnings)
    {
        Presets = presets;
        Warnings = warnings;
    }

    public IReadOnlyList<LayoutPreset> Presets { get; }

    public IReadOnlyList<string> Warnings { get; }

    public static LayoutSettings Default { get; } = new(
        [
            new LayoutPreset(
                "transfer",
                "Перелёт",
                new Dictionary<string, PanelPlacement>(StringComparer.Ordinal)
                {
                    ["status"] = new(0.02, 0.02, 0.96, 0.20),
                    ["ship"] = new(0.02, 0.22, 0.25, 0.35),
                    ["navigation"] = new(0.02, 0.58, 0.25, 0.39),
                    ["target"] = new(0.73, 0.22, 0.25, 0.24),
                    ["events"] = new(0.73, 0.47, 0.25, 0.24),
                    ["maneuver"] = new(0.73, 0.72, 0.25, 0.26),
                }),
            new LayoutPreset(
                "combat",
                "Бой",
                new Dictionary<string, PanelPlacement>(StringComparer.Ordinal)
                {
                    ["status"] = new(0.02, 0.02, 0.96, 0.20),
                    ["target"] = new(0.02, 0.22, 0.30, 0.30),
                    ["events"] = new(0.02, 0.53, 0.30, 0.44),
                    ["ship"] = new(0.70, 0.22, 0.28, 0.28),
                    ["navigation"] = new(0.70, 0.51, 0.28, 0.24),
                    ["maneuver"] = new(0.70, 0.76, 0.28, 0.22),
                }),
            new LayoutPreset(
                "scripts",
                "Отладка скриптов",
                new Dictionary<string, PanelPlacement>(StringComparer.Ordinal)
                {
                    ["status"] = new(0.02, 0.80, 0.96, 0.18),
                    ["ship"] = new(0.02, 0.02, 0.24, 0.36),
                    ["navigation"] = new(0.02, 0.39, 0.24, 0.39),
                    ["maneuver"] = new(0.28, 0.02, 0.22, 0.22),
                    ["target"] = new(0.74, 0.02, 0.24, 0.30),
                    ["events"] = new(0.74, 0.33, 0.24, 0.45),
                }),
        ],
        []);

    public static LayoutSettings Load(string? path)
    {
        var warnings = new List<string>();
        if (path is null)
        {
            warnings.Add("Файл раскладок не найден: взяты пресеты по умолчанию.");
            return AppendWarnings(Default, warnings);
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format_version", out var version)
                || version.GetInt32() != CurrentFormatVersion)
            {
                warnings.Add($"Файл раскладок «{path}»: ожидается формат {CurrentFormatVersion}.");
                return AppendWarnings(Default, warnings);
            }

            if (!root.TryGetProperty("presets", out var presetsElement) || presetsElement.ValueKind != JsonValueKind.Array)
            {
                warnings.Add($"Файл раскладок «{path}»: нет массива presets.");
                return AppendWarnings(Default, warnings);
            }

            var presets = new List<LayoutPreset>();
            foreach (var element in presetsElement.EnumerateArray())
            {
                if (!element.TryGetProperty("id", out var idElement)
                    || !element.TryGetProperty("name", out var nameElement)
                    || !element.TryGetProperty("panels", out var panelsElement)
                    || panelsElement.ValueKind != JsonValueKind.Object)
                {
                    warnings.Add("Пресет раскладки пропущен: нужны id, name и panels.");
                    continue;
                }

                var panels = new Dictionary<string, PanelPlacement>(StringComparer.Ordinal);
                foreach (var panel in panelsElement.EnumerateObject())
                {
                    if (!KnownPanels.Contains(panel.Name, StringComparer.Ordinal))
                    {
                        warnings.Add($"Панель «{panel.Name}» в раскладке пока не показывается.");
                        continue;
                    }

                    if (TryReadPlacement(panel.Value, out var placement, out var error))
                    {
                        panels[panel.Name] = placement;
                    }
                    else
                    {
                        warnings.Add($"Панель «{panel.Name}»: {error} Взято место по умолчанию.");
                    }
                }

                var index = presets.Count;
                foreach (var known in KnownPanels)
                {
                    if (!panels.ContainsKey(known))
                    {
                        panels[known] = Default.Presets[Math.Min(index, Default.Presets.Count - 1)].Panels[known];
                    }
                }

                presets.Add(new LayoutPreset(
                    idElement.GetString() ?? $"preset{index + 1}",
                    nameElement.GetString() ?? $"Пресет {index + 1}",
                    panels));
            }

            if (presets.Count == 0)
            {
                warnings.Add("В файле раскладок нет ни одного пригодного пресета: взяты значения по умолчанию.");
                return AppendWarnings(Default, warnings);
            }

            while (presets.Count < 3)
            {
                var missing = Default.Presets[presets.Count];
                warnings.Add($"Пресет «{missing.Name}» добавлен из значений по умолчанию.");
                presets.Add(missing);
            }

            return new LayoutSettings(presets, warnings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
        {
            warnings.Add($"Не удалось прочитать раскладки «{path}»: {exception.Message}. Взяты значения по умолчанию.");
            return AppendWarnings(Default, warnings);
        }
    }

    private static bool TryReadPlacement(JsonElement element, out PanelPlacement placement, out string error)
    {
        placement = PanelPlacement.Default;
        error = string.Empty;

        if (element.ValueKind != JsonValueKind.Object
            || !TryReadNumber(element, "x", out var x)
            || !TryReadNumber(element, "y", out var y)
            || !TryReadNumber(element, "width", out var width)
            || !TryReadNumber(element, "height", out var height))
        {
            error = "нужны числа x, y, width и height.";
            return false;
        }

        if (x is < -0.01 or > 1.01 || y is < -0.01 or > 1.01 || width <= 0 || height <= 0
            || width > 1.01 || height > 1.01)
        {
            error = "координаты и размеры должны быть в долях окна от 0 до 1.";
            return false;
        }

        placement = new PanelPlacement(
            Math.Clamp(x, 0, 1),
            Math.Clamp(y, 0, 1),
            Math.Clamp(width, 0.01, 1),
            Math.Clamp(height, 0.01, 1));
        return true;
    }

    private static bool TryReadNumber(JsonElement element, string name, out double value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    private static LayoutSettings AppendWarnings(LayoutSettings source, List<string> warnings) =>
        new(source.Presets, [.. source.Warnings, .. warnings]);
}

/// <summary>
/// Временная настройка прогноза из <c>ui/forecast.json</c> (тикет 58): правило выбора тела рамки
/// расчётной линии. Режим <c>planned</c> (по умолчанию) — рамка по состоянию на финальный маневр;
/// режим <c>ballistic</c> — рамка по баллистической линии (доминирующее тело в точке корабля на
/// момент якоря). Постоянные настройки интерфейса появятся отдельным тикетом.
/// </summary>
internal sealed class ForecastUiSettings
{
    public const int CurrentFormatVersion = 1;

    private ForecastUiSettings(ShipForecastFrameMode frameMode, IReadOnlyList<string> warnings)
    {
        FrameMode = frameMode;
        Warnings = warnings;
    }

    /// <summary>Правило выбора тела рамки расчётной линии прогноза.</summary>
    public ShipForecastFrameMode FrameMode { get; }

    public IReadOnlyList<string> Warnings { get; }

    public static ForecastUiSettings Default { get; } = new(ShipForecastFrameMode.FinalManeuver, []);

    public static ForecastUiSettings Load(string? path)
    {
        var warnings = new List<string>();
        if (path is null)
        {
            // Файл необязателен: без него работает режим по умолчанию.
            return Default;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("format_version", out var version)
                || version.GetInt32() != CurrentFormatVersion)
            {
                warnings.Add($"Файл прогноза «{path}»: ожидается формат {CurrentFormatVersion}.");
                return AppendWarnings(Default, warnings);
            }

            if (!root.TryGetProperty("frameMode", out var modeElement) || modeElement.ValueKind != JsonValueKind.String)
            {
                warnings.Add($"Файл прогноза «{path}»: нет строки frameMode.");
                return AppendWarnings(Default, warnings);
            }

            ShipForecastFrameMode? mode = modeElement.GetString() switch
            {
                "planned" => ShipForecastFrameMode.FinalManeuver,
                "ballistic" => ShipForecastFrameMode.AnchorBody,
                _ => null,
            };
            if (mode is null)
            {
                warnings.Add($"Файл прогноза «{path}»: frameMode ожидается «planned» или «ballistic».");
                return AppendWarnings(Default, warnings);
            }

            return new ForecastUiSettings(mode.Value, warnings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
        {
            warnings.Add($"Не удалось прочитать прогноз «{path}»: {exception.Message}. Взяты значения по умолчанию.");
            return AppendWarnings(Default, warnings);
        }
    }

    private static ForecastUiSettings AppendWarnings(ForecastUiSettings source, List<string> warnings) =>
        new(source.FrameMode, [.. source.Warnings, .. warnings]);
}
