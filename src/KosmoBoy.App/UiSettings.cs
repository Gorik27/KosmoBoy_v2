using System.Text.Json;
using Avalonia;
using Avalonia.Input;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Привязки клавиш из текстового файла <c>ui/keybindings.json</c>. Файл рядом с <c>.exe</c>;
/// неизвестная клавиша не ломает запуск, а попадает в список предупреждений панели статуса.
/// Клавиши — физические (тикет 100): <see cref="PhysicalKey"/>, позиция на клавиатуре,
/// не зависящая от раскладки; имена в файле — те же строки, что и раньше.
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
            ["view.orientation"] = "V",
            ["rcs.toggle"] = "R",
            ["view.fitSystem"] = "H",
            ["center.ship"] = "F",
            ["center.target"] = "T",
            ["center.level"] = "C",
            ["time.pause"] = "P",
            ["time.untilEvent"] = "E",
            ["time.slower"] = "OemComma",
            ["time.faster"] = "OemPeriod",
            ["time.base"] = "OemQuestion", // физическая клавиша «/» (позиция английской раскладки)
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
            ["node.cancel"] = "Back",
            ["debug.eye"] = "F2",
            ["debug.refuel"] = "F3",
            ["help.toggle"] = "F1",
        };

    /// <summary>
    /// Дополнительные клавиши действий (тикет 81): одно действие — несколько клавиш.
    /// Основная клавиша живёт в <see cref="Defaults"/> и видна в таблице <c>Keys</c>,
    /// дополнительные добавляются в <c>ActionFor</c> наравне с основной.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> DefaultExtraKeys =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["node.cancel"] = ["Delete"],
        };

    /// <summary>
    /// Имена формата 1, у которых не совпадают названия перечислений <see cref="Key"/> и
    /// <see cref="PhysicalKey"/> (тикет 100): строки файла остаются прежними, при разборе
    /// они переводятся в физические клавиши. Совпадающие имена (буквы, F1–F24, Space, …)
    /// в таблице не нуждаются.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> LegacyKeyAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["D0"] = "Digit0",
            ["D1"] = "Digit1",
            ["D2"] = "Digit2",
            ["D3"] = "Digit3",
            ["D4"] = "Digit4",
            ["D5"] = "Digit5",
            ["D6"] = "Digit6",
            ["D7"] = "Digit7",
            ["D8"] = "Digit8",
            ["D9"] = "Digit9",
            ["OemComma"] = "Comma",
            ["OemPeriod"] = "Period",
            ["OemQuestion"] = "Slash",
            ["OemMinus"] = "Minus",
            ["OemPlus"] = "Equal",
            ["OemSemicolon"] = "Semicolon",
            ["OemQuotes"] = "Quote",
            ["OemOpenBrackets"] = "BracketLeft",
            ["OemCloseBrackets"] = "BracketRight",
            ["OemPipe"] = "Backslash",
            ["OemTilde"] = "Backquote",
            ["Up"] = "ArrowUp",
            ["Down"] = "ArrowDown",
            ["Left"] = "ArrowLeft",
            ["Right"] = "ArrowRight",
            ["Back"] = "Backspace",
            ["Return"] = "Enter",
        };

    private readonly Dictionary<PhysicalKey, string> _actionsByKey = [];

    private Keymap(
        IReadOnlyDictionary<string, PhysicalKey> keys,
        IReadOnlyList<string> warnings,
        IReadOnlyDictionary<string, IReadOnlyList<PhysicalKey>>? extraKeys = null)
    {
        Keys = keys;
        Warnings = warnings;
        foreach (var (action, key) in keys)
        {
            _actionsByKey[key] = action;
        }

        if (extraKeys is not null)
        {
            foreach (var (action, keysList) in extraKeys)
            {
                foreach (var key in keysList)
                {
                    _actionsByKey[key] = action;
                }
            }
        }
    }

    public IReadOnlyDictionary<string, PhysicalKey> Keys { get; }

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

            var keys = new Dictionary<string, PhysicalKey>(StringComparer.Ordinal);
            var extraKeys = new Dictionary<string, IReadOnlyList<PhysicalKey>>(StringComparer.Ordinal);
            foreach (var action in Defaults.Keys)
            {
                keys[action] = Parse(Defaults[action], action, warnings);
            }

            ApplyDefaultExtraKeys(extraKeys, warnings);

            foreach (var binding in bindings.EnumerateObject())
            {
                if (!keys.ContainsKey(binding.Name))
                {
                    warnings.Add($"Привязка «{binding.Name}» неизвестна и пропущена.");
                    continue;
                }

                var texts = ReadKeyTexts(binding.Value);
                if (texts.Count == 0)
                {
                    warnings.Add($"Привязка «{binding.Name}»: ожидается имя клавиши или их список.");
                    continue;
                }

                var parsed = texts.Select(text => Parse(text, binding.Name, warnings)).Where(key => key != PhysicalKey.None).ToList();
                if (parsed.Count == 0)
                {
                    continue;
                }

                keys[binding.Name] = parsed[0];
                if (parsed.Count > 1)
                {
                    extraKeys[binding.Name] = parsed;
                }
            }

            return new Keymap(keys, warnings, extraKeys);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
        {
            warnings.Add($"Не удалось прочитать привязки «{path}»: {exception.Message}. Взяты значения по умолчанию.");
            return FromDefaults(warnings);
        }
    }

    public string? ActionFor(PhysicalKey key) => _actionsByKey.TryGetValue(key, out var action) ? action : null;

    private static IReadOnlyList<string> ReadKeyTexts(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString() ?? string.Empty],
        JsonValueKind.Array => value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? string.Empty)
            .Where(text => text.Length > 0)
            .ToList(),
        _ => [],
    };

    private static PhysicalKey Parse(string text, string action, List<string> warnings)
    {
        // Имя формата 1 сначала пробуется как имя PhysicalKey, затем — через таблицу
        // несовпадающих имён (тикет 100); незнакомое остаётся предупреждением.
        if (Enum.TryParse<PhysicalKey>(text, ignoreCase: true, out var key) && key != PhysicalKey.None)
        {
            return key;
        }

        if (LegacyKeyAliases.TryGetValue(text, out var physical)
            && Enum.TryParse<PhysicalKey>(physical, ignoreCase: true, out var aliased)
            && aliased != PhysicalKey.None)
        {
            return aliased;
        }

        warnings.Add($"Привязка «{action}»: клавиша «{text}» не распознана.");
        return PhysicalKey.None;
    }

    private static Keymap FromDefaults(List<string> warnings)
    {
        var keys = new Dictionary<string, PhysicalKey>(StringComparer.Ordinal);
        var extraKeys = new Dictionary<string, IReadOnlyList<PhysicalKey>>(StringComparer.Ordinal);
        foreach (var (action, text) in Defaults)
        {
            keys[action] = Parse(text, action, warnings);
        }

        ApplyDefaultExtraKeys(extraKeys, warnings);

        return new Keymap(keys, warnings, extraKeys);
    }

    /// <summary>Дополнительные клавиши (вторая и далее) для действий из умолчаний.</summary>
    private static void ApplyDefaultExtraKeys(
        Dictionary<string, IReadOnlyList<PhysicalKey>> extraKeys,
        List<string> warnings)
    {
        foreach (var (action, extra) in DefaultExtraKeys)
        {
            var parsed = extra.Select(text => Parse(text, action, warnings)).Where(key => key != PhysicalKey.None).ToList();
            if (parsed.Count > 0)
            {
                extraKeys[action] = parsed;
            }
        }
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

    public static readonly string[] KnownPanels = ["status", "ship", "navigation", "target", "events", "maneuver", "node", "loss"];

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
                    ["node"] = new(0.48, 0.50, 0.24, 0.49),
                    ["loss"] = new(0.35, 0.24, 0.36, 0.12),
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
                    ["node"] = new(0.36, 0.52, 0.28, 0.47),
                    ["loss"] = new(0.34, 0.24, 0.34, 0.12),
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
                    ["node"] = new(0.28, 0.26, 0.22, 0.44),
                    ["target"] = new(0.74, 0.02, 0.24, 0.30),
                    ["events"] = new(0.74, 0.33, 0.24, 0.45),
                    ["loss"] = new(0.52, 0.02, 0.20, 0.12),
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

    // Состояние панелей (тикет 98) читает места тем же форматом, что и пресеты раскладок.
    internal static bool TryReadPlacement(JsonElement element, out PanelPlacement placement, out string error)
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

