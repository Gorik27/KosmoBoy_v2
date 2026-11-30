extern alias KosmoBoyApp;

using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Сохранение состояния панелей в ui/layouts.json (тикет 98): секция panels_state рядом
/// с пресетами раскладок, переживание старого содержимого файла, восстановление при старте.
/// </summary>
public class PanelUiStateTests
{
    private static string TempPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kosmoboy-tests");
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, $"panels-{Guid.NewGuid():N}.json");
    }

    [Fact]
    public void Save_then_load_round_trips_state() // тикет 98
    {
        var path = TempPath();
        try
        {
            var placement = new KosmoBoyApp::KosmoBoy.App.PanelPlacement(0.1, 0.2, 0.3, 0.4);
            KosmoBoyApp::KosmoBoy.App.PanelUiState.Save(
                path,
                [],
                ["ship", "events"],
                new Dictionary<string, double>(StringComparer.Ordinal) { ["ship"] = 123.5 },
                new Dictionary<string, KosmoBoyApp::KosmoBoy.App.PanelPlacement>(StringComparer.Ordinal)
                {
                    ["ship"] = placement,
                });

            var state = KosmoBoyApp::KosmoBoy.App.PanelUiState.Load(path);

            Assert.Equal(["ship", "events"], state.Collapsed);
            Assert.Equal(123.5, state.StripY["ship"], 9);
            Assert.Equal(placement, state.Placements["ship"]);
            Assert.Empty(state.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Missing_file_loads_empty_without_warnings() // тикет 98
    {
        var state = KosmoBoyApp::KosmoBoy.App.PanelUiState.Load(TempPath());
        Assert.Empty(state.Collapsed);
        Assert.Empty(state.StripY);
        Assert.Empty(state.Placements);
        Assert.Empty(state.Warnings);
    }

    [Fact]
    public void Save_keeps_layout_presets_and_layout_parser_ignores_state_section() // тикет 98
    {
        var path = TempPath();
        try
        {
            File.WriteAllText(
                path,
                """
                {
                  "format_version": 1,
                  "presets": [
                    {
                      "id": "transfer",
                      "name": "Перелёт",
                      "panels": {
                        "status": { "x": 0.02, "y": 0.02, "width": 0.96, "height": 0.20 },
                        "ship": { "x": 0.02, "y": 0.22, "width": 0.25, "height": 0.35 }
                      }
                    }
                  ]
                }
                """);

            KosmoBoyApp::KosmoBoy.App.PanelUiState.Save(
                path,
                [],
                ["target"],
                new Dictionary<string, double>(StringComparer.Ordinal) { ["target"] = 40.0 },
                new Dictionary<string, KosmoBoyApp::KosmoBoy.App.PanelPlacement>(StringComparer.Ordinal));

            var layouts = KosmoBoyApp::KosmoBoy.App.LayoutSettings.Load(path);
            // Парсер раскладок дополняет список до трёх встроенных пресетов; записанный
            // стоит первым и целиком сохранён.
            Assert.Equal("Перелёт", layouts.Presets[0].Name);
            Assert.Equal(0.22, layouts.Presets[0].Panels["ship"].Y, 9);
            // Парсер раскладок не считает секцию состояния ошибкой: предупреждений нет.
            Assert.DoesNotContain(layouts.Warnings, warning => warning.Contains("panels_state"));

            var state = KosmoBoyApp::KosmoBoy.App.PanelUiState.Load(path);
            Assert.Equal(["target"], state.Collapsed);
            Assert.Equal(40.0, state.StripY["target"], 9);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void State_without_section_loads_empty() // тикет 98: старый файл раскладок без секции
    {
        var path = TempPath();
        try
        {
            File.WriteAllText(path, """{ "format_version": 1, "presets": [] }""");
            var state = KosmoBoyApp::KosmoBoy.App.PanelUiState.Load(path);
            Assert.Empty(state.Collapsed);
            Assert.Empty(state.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Malformed_placements_are_skipped_with_warning() // тикет 98
    {
        var path = TempPath();
        try
        {
            File.WriteAllText(
                path,
                """
                {
                  "format_version": 1,
                  "panels_state": {
                    "format_version": 1,
                    "collapsed": ["ship"],
                    "strip_y": { "ship": 15 },
                    "placements": { "ship": { "x": 0.1, "y": 0.2, "width": 0.3 } }
                  }
                }
                """);

            var state = KosmoBoyApp::KosmoBoy.App.PanelUiState.Load(path);
            Assert.Equal(["ship"], state.Collapsed);
            Assert.Equal(15, state.StripY["ship"], 9);
            Assert.DoesNotContain("ship", state.Placements.Keys);
            Assert.NotEmpty(state.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
