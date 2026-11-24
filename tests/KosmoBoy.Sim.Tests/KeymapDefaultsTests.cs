extern alias KosmoBoyApp;

using Avalonia.Input;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Привязки клавиш по умолчанию: имена действий и их клавиши (тикет 55).
/// Таблица в docs/ui-controls.md зеркалит эти значения.
/// </summary>
public class KeymapDefaultsTests
{
    [Fact]
    public void Debug_refuel_is_bound_to_F3()
    {
        var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Default;
        Assert.Equal(Key.F3, keymap.Keys["debug.refuel"]);
        Assert.Equal("debug.refuel", keymap.ActionFor(Key.F3));
    }

    [Fact]
    public void Manual_control_and_moved_defaults_match_the_ticket_48_layout()
    {
        var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Default;
        Assert.Equal(Key.A, keymap.Keys["rotate.left"]);
        Assert.Equal(Key.D, keymap.Keys["rotate.right"]);
        Assert.Equal(Key.W, keymap.Keys["throttle.up"]);
        Assert.Equal(Key.S, keymap.Keys["throttle.down"]);
        Assert.Equal(Key.Space, keymap.Keys["engine.toggle"]);
        Assert.Equal("rotate.left", keymap.ActionFor(Key.A));
        Assert.Equal("rotate.right", keymap.ActionFor(Key.D));

        // Переезд с освобождённых клавиш: Пробел теперь пуск двигателя,
        // Базовая скорость — «/» (в англ. раскладке), сближение — X (спека §12).
        Assert.Equal(Key.OemQuestion, keymap.Keys["time.base"]); // клавиша «/» в Avalonia — Key.OemQuestion
        Assert.Equal(Key.X, keymap.Keys["approach.toggle"]);
    }

    [Fact]
    public void R_switches_rcs_and_view_inertial_is_gone() // тикет 69
    {
        var keymap = KosmoBoyApp::KosmoBoy.App.Keymap.Default;
        Assert.Equal(Key.R, keymap.Keys["rcs.toggle"]);
        Assert.Equal("rcs.toggle", keymap.ActionFor(Key.R));
        Assert.False(keymap.Keys.ContainsKey("view.inertial"));
    }
}
