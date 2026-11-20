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
}
