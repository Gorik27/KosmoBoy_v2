using System.Text.Json;
using System.Text.Json.Nodes;

namespace KosmoBoy.App;

/// <summary>
/// Состояние панелей интерфейса (тикет 98): набор свёрнутых панелей, запомненные позиции
/// полосок и места развёрнутых панелей. Живёт секцией <c>panels_state</c> в
/// <c>ui/layouts.json</c> рядом с пресетами раскладок; старый парсер раскладок незнакомые
/// поля корня игнорирует, поэтому файл остаётся совместимым. Отсутствие секции — обычный
/// первый запуск: состояние пустое, без предупреждений.
/// </summary>
internal sealed record PanelUiState(
    IReadOnlyList<string> Collapsed,
    IReadOnlyDictionary<string, double> StripY,
    IReadOnlyDictionary<string, PanelPlacement> Placements,
    IReadOnlyList<string> Warnings)
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Пустое состояние: все панели развёрнуты, полоски стоят на проекциях.</summary>
    public static PanelUiState Empty(IReadOnlyList<string> warnings) =>
        new([], new Dictionary<string, double>(StringComparer.Ordinal), new Dictionary<string, PanelPlacement>(StringComparer.Ordinal), warnings);

    public static PanelUiState Load(string? path)
    {
        var warnings = new List<string>();
        if (path is null || !File.Exists(path))
        {
            return Empty(warnings);
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("panels_state", out var state))
            {
                return Empty(warnings);
            }

            if (state.ValueKind != JsonValueKind.Object)
            {
                warnings.Add($"Состояние панелей «{path}»: объект panels_state не распознан.");
                return Empty(warnings);
            }

            if (state.TryGetProperty("format_version", out var version)
                && (!version.TryGetInt32(out var formatVersion) || formatVersion != CurrentFormatVersion))
            {
                warnings.Add($"Состояние панелей «{path}»: ожидается формат {CurrentFormatVersion}.");
                return Empty(warnings);
            }

            var collapsed = new List<string>();
            if (state.TryGetProperty("collapsed", out var collapsedElement)
                && collapsedElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in collapsedElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String
                        && item.GetString() is { } name
                        && name.Length > 0)
                    {
                        collapsed.Add(name);
                    }
                }
            }

            var stripY = new Dictionary<string, double>(StringComparer.Ordinal);
            if (state.TryGetProperty("strip_y", out var stripElement)
                && stripElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var strip in stripElement.EnumerateObject())
                {
                    if (strip.Value.ValueKind == JsonValueKind.Number
                        && strip.Value.TryGetDouble(out var y)
                        && double.IsFinite(y))
                    {
                        stripY[strip.Name] = y;
                    }
                }
            }

            var placements = new Dictionary<string, PanelPlacement>(StringComparer.Ordinal);
            if (state.TryGetProperty("placements", out var placementsElement)
                && placementsElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var placement in placementsElement.EnumerateObject())
                {
                    if (!LayoutSettings.KnownPanels.Contains(placement.Name, StringComparer.Ordinal))
                    {
                        continue;
                    }

                    if (LayoutSettings.TryReadPlacement(placement.Value, out var value, out var error))
                    {
                        placements[placement.Name] = value;
                    }
                    else
                    {
                        warnings.Add($"Состояние панелей «{path}»: панель «{placement.Name}»: {error}");
                    }
                }
            }

            return new PanelUiState(collapsed, stripY, placements, warnings);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
        {
            warnings.Add($"Не удалось прочитать состояние панелей «{path}»: {exception.Message}. Панели развёрнуты по умолчанию.");
            return Empty(warnings);
        }
    }

    /// <summary>
    /// Запись состояния в <paramref name="path"/>: остальное содержимое файла (пресеты
    /// раскладок) переживает как есть, секция <c>panels_state</c> заменяется. Файла нет —
    /// создаётся с <c>format_version</c> и пресетами <paramref name="fallbackPresets"/>,
    /// чтобы читатели раскладок увидели тот же файл, что использовала игра.
    /// </summary>
    public static void Save(
        string path,
        IReadOnlyList<LayoutPreset> fallbackPresets,
        IReadOnlyList<string> collapsed,
        IReadOnlyDictionary<string, double> stripY,
        IReadOnlyDictionary<string, PanelPlacement> placements)
    {
        JsonObject? root = null;
        if (File.Exists(path))
        {
            try
            {
                root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            }
            catch (JsonException)
            {
                // Повреждённый файл раскладок перезаписывается заново — читатели его
                // всё равно не принимают.
            }
        }

        root ??= new JsonObject();
        if (root["format_version"] is null)
        {
            root["format_version"] = LayoutSettings.CurrentFormatVersion;
        }

        if (root["presets"] is null)
        {
            root["presets"] = SerializePresets(fallbackPresets);
        }

        root.Remove("panels_state");
        root["panels_state"] = Serialize(collapsed, stripY, placements);
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static JsonNode Serialize(
        IReadOnlyList<string> collapsed,
        IReadOnlyDictionary<string, double> stripY,
        IReadOnlyDictionary<string, PanelPlacement> placements)
    {
        var state = new JsonObject
        {
            ["format_version"] = CurrentFormatVersion,
            ["collapsed"] = new JsonArray([.. collapsed.Select(item => (JsonNode?)item)]),
        };

        var strip = new JsonObject();
        foreach (var (name, y) in stripY)
        {
            strip[name] = y;
        }

        state["strip_y"] = strip;

        var placementObjects = new JsonObject();
        foreach (var (name, placement) in placements)
        {
            placementObjects[name] = PlacementToJson(placement);
        }

        state["placements"] = placementObjects;
        return state;
    }

    private static JsonObject PlacementToJson(PanelPlacement placement) => new()
    {
        ["x"] = placement.X,
        ["y"] = placement.Y,
        ["width"] = placement.Width,
        ["height"] = placement.Height,
    };

    private static JsonNode SerializePresets(IReadOnlyList<LayoutPreset> presets)
    {
        var array = new JsonArray();
        foreach (var preset in presets)
        {
            var panels = new JsonObject();
            foreach (var (name, placement) in preset.Panels)
            {
                panels[name] = PlacementToJson(placement);
            }

            array.Add(new JsonObject
            {
                ["id"] = preset.Id,
                ["name"] = preset.Name,
                ["panels"] = panels,
            });
        }

        return array;
    }
}
