extern alias KosmoBoyApp;

using Avalonia.Input;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Привязки клавиш по умолчанию: имена действий и их клавиши (тикет 55).
/// Клавиши — физические (тикет 100): управление не зависит от раскладки.
/// Таблица в docs/ui-controls.md зеркалит эти значения.
/// </summary>
public class KeymapDefaultsTests
{
    [Fact]
    public void Debug_refuel_is_bound_to_F3()
    {
        var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Default;
        Assert.Equal(PhysicalKey.F3, keymap.Keys["debug.refuel"]);
        Assert.Equal("debug.refuel", keymap.ActionFor(PhysicalKey.F3));
    }

    [Fact]
    public void Manual_control_and_moved_defaults_match_the_ticket_48_layout()
    {
        var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Default;
        Assert.Equal(PhysicalKey.A, keymap.Keys["rotate.left"]);
        Assert.Equal(PhysicalKey.D, keymap.Keys["rotate.right"]);
        Assert.Equal(PhysicalKey.W, keymap.Keys["throttle.up"]);
        Assert.Equal(PhysicalKey.S, keymap.Keys["throttle.down"]);
        Assert.Equal(PhysicalKey.Space, keymap.Keys["engine.toggle"]);
        Assert.Equal("rotate.left", keymap.ActionFor(PhysicalKey.A));
        Assert.Equal("rotate.right", keymap.ActionFor(PhysicalKey.D));

        // Переезд с освобождённых клавиш: Пробел теперь пуск двигателя,
        // Базовая скорость — «/» (физическая позиция английской раскладки), сближение — X (спека §12).
        Assert.Equal(PhysicalKey.Slash, keymap.Keys["time.base"]); // «/» в Avalonia — PhysicalKey.Slash
        Assert.Equal(PhysicalKey.X, keymap.Keys["approach.toggle"]);
    }

    [Fact]
    public void R_switches_rcs_and_view_inertial_is_gone() // тикет 69
    {
        var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Default;
        Assert.Equal(PhysicalKey.R, keymap.Keys["rcs.toggle"]);
        Assert.Equal("rcs.toggle", keymap.ActionFor(PhysicalKey.R));
        Assert.False(keymap.Keys.ContainsKey("view.inertial"));
    }

    // Тикет 100: все 32 привязки Defaults + дополнительная node.cancel = Delete
    // разбираются как физические клавиши — имена в файле остаются прежними.
    [Fact]
    public void Every_default_binding_parses_as_a_physical_key()
    {
        var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Default;
        Assert.All(keymap.Keys, pair => Assert.NotEqual(PhysicalKey.None, pair.Value));
        Assert.Equal(32, keymap.Keys.Count); // 32 привязки Defaults; node.cancel = Delete — только в ActionFor
        Assert.Equal("node.cancel", keymap.ActionFor(PhysicalKey.Delete));
    }

    // Тикет 100: строки формата 1, чьи имена Key и PhysicalKey не совпадают,
    // транслируются при разборе; файл остаётся совместимым с прежним форматом.
    [Fact]
    public void Legacy_format1_names_map_to_physical_keys()
    {
        var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Default;
        Assert.Equal(PhysicalKey.Digit1, keymap.Keys["view.ship"]);
        Assert.Equal(PhysicalKey.Digit2, keymap.Keys["view.planet"]);
        Assert.Equal(PhysicalKey.Digit3, keymap.Keys["view.heliocentric"]);
        Assert.Equal(PhysicalKey.Comma, keymap.Keys["time.slower"]);
        Assert.Equal(PhysicalKey.Period, keymap.Keys["time.faster"]);
        Assert.Equal(PhysicalKey.ArrowUp, keymap.Keys["burn.magnitudeUp"]);
        Assert.Equal(PhysicalKey.ArrowDown, keymap.Keys["burn.magnitudeDown"]);
        Assert.Equal("node.cancel", keymap.ActionFor(PhysicalKey.Backspace));
    }

    // Тикет 100: нераспознанное имя клавиши даёт предупреждение, а не падение.
    [Fact]
    public void Unknown_key_name_yields_warning_not_exception()
    {
        var path = Path.Combine(Path.GetTempPath(), $"keybindings-test-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{"format_version": 1, "bindings": {"rotate.left": "NotAKey"}}""");
        try
        {
            var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Load(path);
            Assert.Contains(keymap.Warnings, w => w.Contains("NotAKey"));
            Assert.Equal(PhysicalKey.A, keymap.Keys["rotate.left"]); // нераспознанная — умолчание
        }
        finally
        {
            File.Delete(path);
        }
    }
}
