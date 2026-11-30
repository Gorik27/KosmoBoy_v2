extern alias KosmoBoyApp;

using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Клампы множителя и выход из «до события» в TimeController (тикет 94): опасность и
/// остановка у узла больше не паузят и не роняют темп, ручной поворот ограничивает сверху.
/// </summary>
public class TimeControllerTests
{
    [Fact]
    public void StopUntilEvent_leaves_multiplier_and_clears_until_event() // тикет 94
    {
        var time = new KosmoBoyApp::KosmoBoy.App.TimeController();
        time.Faster();
        time.Faster();
        time.RunUntilEvent();
        Assert.True(time.UntilEvent);

        time.StopUntilEvent();

        Assert.False(time.UntilEvent);
        Assert.False(time.Paused);
        Assert.Equal(5, time.Multiplier);
    }

    [Fact]
    public void CapMultiplier_drops_to_the_nearest_lesser_step() // тикет 94
    {
        var time = new KosmoBoyApp::KosmoBoy.App.TimeController();
        for (var index = 0; index < 8; index++)
        {
            time.Faster();
        }

        Assert.Equal(5000, time.Multiplier);

        time.CapMultiplier(6);

        Assert.Equal(5, time.Multiplier);
    }

    [Fact]
    public void CapMultiplier_keeps_multiplier_within_the_cap() // тикет 94
    {
        var time = new KosmoBoyApp::KosmoBoy.App.TimeController();
        time.Faster();

        time.CapMultiplier(5);

        Assert.Equal(2, time.Multiplier);
        Assert.False(time.Paused);
    }

    [Fact]
    public void CapMultiplier_clamps_cap_below_first_step_to_the_slowest_step() // тикет 94
    {
        var time = new KosmoBoyApp::KosmoBoy.App.TimeController();
        time.Faster();

        time.CapMultiplier(0.01);

        Assert.Equal(0.1, time.Multiplier);
    }

    [Fact]
    public void RunAtBaseSpeed_resets_to_one_without_pause() // тикет 94: опасность использует его вместо паузы
    {
        var time = new KosmoBoyApp::KosmoBoy.App.TimeController();
        for (var index = 0; index < 6; index++)
        {
            time.Faster();
        }

        time.RunAtBaseSpeed();

        Assert.Equal(1, time.Multiplier);
        Assert.False(time.Paused);
    }
}

/// <summary>Загрузка ui/settings.json (тикет 94): дефолт без файла, безопасный разбор.</summary>
public class InterfaceSettingsTests
{
    private static string TempPath(string content)
    {
        var directory = Path.Combine(Path.GetTempPath(), "kosmoboy-tests");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"settings-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Missing_file_gives_defaults_without_warnings() // тикет 94
    {
        var settings = KosmoBoyApp::KosmoBoy.App.InterfaceSettings.Load(null);

        Assert.Equal(5, settings.ManualAttitudeWarpCap);
        Assert.Empty(settings.Warnings);
    }

    [Fact]
    public void Cap_is_read_from_json() // тикет 94
    {
        var path = TempPath("""{"format_version": 1, "manual_attitude_warp_cap": 50}""");

        var settings = KosmoBoyApp::KosmoBoy.App.InterfaceSettings.Load(path);

        Assert.Equal(50, settings.ManualAttitudeWarpCap);
        Assert.Empty(settings.Warnings);
    }

    [Fact]
    public void Invalid_cap_falls_back_to_default_with_a_warning() // тикет 94
    {
        var path = TempPath("""{"format_version": 1, "manual_attitude_warp_cap": "fast"}""");

        var settings = KosmoBoyApp::KosmoBoy.App.InterfaceSettings.Load(path);

        Assert.Equal(5, settings.ManualAttitudeWarpCap);
        Assert.Single(settings.Warnings);
    }

    [Fact]
    public void Broken_json_falls_back_to_defaults_with_a_warning() // тикет 94
    {
        var path = TempPath("{ not json");

        var settings = KosmoBoyApp::KosmoBoy.App.InterfaceSettings.Load(path);

        Assert.Equal(5, settings.ManualAttitudeWarpCap);
        Assert.Single(settings.Warnings);
    }
}
