extern alias KosmoBoyApp;

using KosmoBoy.Sim;
using ViewLevel = KosmoBoyApp::KosmoBoy.App.ViewLevel;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Разбор аргументов headless-скриншота (тикет 51): значения по умолчанию, форматы опций и
/// сообщения об ошибках. Код возврата и сам PNG проверяются вручную по приёмке тикета —
/// здесь только чистый разбор строки.
/// </summary>
public sealed class ScreenshotArgsTests
{
    private static (KosmoBoyApp::KosmoBoy.App.ScreenshotOptions? Options, string Error) Parse(
        params string[] args)
    {
        var ok = KosmoBoyApp::KosmoBoy.App.ScreenshotArgs.TryParse(
            args, out var options, out var error);
        return (options, error);
    }

    [Fact]
    public void IsRequested_MatchesOnlyTheFlag()
    {
        Assert.True(KosmoBoyApp::KosmoBoy.App.ScreenshotArgs.IsRequested(["--screenshot"]));
        Assert.False(KosmoBoyApp::KosmoBoy.App.ScreenshotArgs.IsRequested(["--screenshotx"]));
        Assert.False(KosmoBoyApp::KosmoBoy.App.ScreenshotArgs.IsRequested([]));
    }

    [Fact]
    public void Parse_MinimalCommand_UsesDefaults()
    {
        var (options, error) = Parse("--screenshot", "scenarios/ship-korvet.json", "--out", "shot.png");

        Assert.Equal(string.Empty, error);
        var value = Assert.IsType<KosmoBoyApp::KosmoBoy.App.ScreenshotOptions>(options);
        Assert.Equal("scenarios/ship-korvet.json", value.ScenarioPath);
        Assert.Equal("shot.png", value.OutputPath);
        Assert.Equal(0, value.TimeSec);
        Assert.Null(value.Order);
        Assert.Equal(KosmoBoyApp::KosmoBoy.App.ScreenshotArgs.DefaultWidth, value.Width);
        Assert.Equal(KosmoBoyApp::KosmoBoy.App.ScreenshotArgs.DefaultHeight, value.Height);
        Assert.Equal(ViewLevel.Ship, value.View);
        Assert.Null(value.MetersPerPixel);
        Assert.False(value.SettlePrediction);
    }

    [Fact]
    public void Parse_AllOptions()
    {
        var (options, error) = Parse(
            "--screenshot", "s.json",
            "--out", "o.png",
            "--time", "3800",
            "--order", """{"kind":"burn","arguments":{"preset":"prograde","delta_v_m_s":5000}}""",
            "--size", "800x600",
            "--view", "planet",
            "--mpp", "1250.5",
            "--settle-prediction");

        Assert.Equal(string.Empty, error);
        var value = Assert.IsType<KosmoBoyApp::KosmoBoy.App.ScreenshotOptions>(options);
        Assert.Equal(3800, value.TimeSec);
        Assert.NotNull(value.Order);
        Assert.Equal("burn", value.Order!["kind"]!.GetValue<string>());
        Assert.Equal(800, value.Width);
        Assert.Equal(600, value.Height);
        Assert.Equal(ViewLevel.Planet, value.View);
        Assert.Equal(1250.5, value.MetersPerPixel);
        Assert.True(value.SettlePrediction);
    }

    [Theory]
    [InlineData("--out")]
    [InlineData("--screenshot")]
    public void Parse_MissingValue_Reports(string option)
    {
        var (_, error) = Parse(option);
        Assert.Equal($"{option} expects a value.", error);
    }

    [Fact]
    public void Parse_MissingOut_Reports()
    {
        var (_, error) = Parse("--screenshot", "s.json");
        Assert.Equal("--out is required in --screenshot mode.", error);
    }

    [Fact]
    public void Parse_UnknownOption_Reports()
    {
        var (_, error) = Parse("--screenshot", "s.json", "--out", "o.png", "--wat", "1");
        Assert.Equal("Unknown option '--wat'.", error);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("abc")]
    public void Parse_BadTime_Reports(string time)
    {
        var (_, error) = Parse("--screenshot", "s.json", "--out", "o.png", "--time", time);
        Assert.StartsWith("--time expects a non-negative number of seconds", error);
    }

    [Theory]
    [InlineData("900x0")]
    [InlineData("100")]
    [InlineData("ax600")]
    public void Parse_BadSize_Reports(string size)
    {
        var (_, error) = Parse("--screenshot", "s.json", "--out", "o.png", "--size", size);
        Assert.StartsWith("--size expects WxH", error);
    }

    [Fact]
    public void Parse_BadView_Reports()
    {
        var (_, error) = Parse("--screenshot", "s.json", "--out", "o.png", "--view", "side");
        Assert.Equal("--view expects ship, planet or helio, got 'side'.", error);
    }

    [Fact]
    public void Parse_ViewWords_Accepted()
    {
        foreach (var (word, level) in new[]
        {
            ("ship", ViewLevel.Ship),
            ("planet", ViewLevel.Planet),
            ("helio", ViewLevel.Heliocentric),
        })
        {
            var (options, error) = Parse("--screenshot", "s.json", "--out", "o.png", "--view", word);
            Assert.Equal(string.Empty, error);
            Assert.Equal(level, options!.View);
        }
    }

    [Fact]
    public void Parse_NonPositiveMpp_Reports()
    {
        var (_, error) = Parse("--screenshot", "s.json", "--out", "o.png", "--mpp", "0");
        Assert.StartsWith("--mpp expects a positive number of meters per pixel", error);
    }

    [Fact]
    public void Parse_BadOrderJson_Reports()
    {
        var (_, error) = Parse("--screenshot", "s.json", "--out", "o.png", "--order", "{");
        Assert.StartsWith("--order is not valid JSON", error);
    }

    [Fact]
    public void Parse_OrderMissingFile_Reports()
    {
        var (_, error) = Parse(
            "--screenshot", "s.json", "--out", "o.png",
            "--order", "no/such/order.json");
        Assert.StartsWith("--order expects inline JSON or a path to an existing JSON file", error);
    }
}
