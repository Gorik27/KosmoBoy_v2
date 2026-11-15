using System.Globalization;
using KosmoBoy.Cli;

namespace KosmoBoy.Sim.Tests;

public sealed class CliTests
{
    [Fact]
    public void Repeated_runs_print_identical_report() // T21 через консоль
    {
        var first = CliHarness.Run(SandboxScenario.FilePath);
        var second = CliHarness.Run(SandboxScenario.FilePath);

        Assert.Equal(CliRunner.ExitOk, first.ExitCode);
        Assert.Equal(string.Empty, first.Error);
        Assert.Equal(first.Output, second.Output);
        Assert.NotEmpty(first.Output);
    }

    [Fact]
    public void Report_has_time_hash_and_event_count()
    {
        var world = SandboxScenario.Load();
        var report = SandboxScenario.Run(world);

        var result = CliHarness.Run(SandboxScenario.FilePath);

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Contains("Сценарий: sandbox-default", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Отпечаток сценария: {world.Fingerprint}", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Зерно: {CliRunner.DefaultSeed.ToString(CultureInfo.InvariantCulture)}", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Игровое время: {Seconds(world.TimeLimitSeconds)} с", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Состояние мира: {report.StateHash}", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Событий: {report.EventCount.ToString(CultureInfo.InvariantCulture)}", result.Output, StringComparison.Ordinal);
        Assert.Contains("Бой: окончен", result.Output, StringComparison.Ordinal);
        Assert.Contains("battle_started", result.Output, StringComparison.Ordinal);
        Assert.Contains("battle_ended", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Until_limits_advance()
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--until", "3600");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Contains($"Игровое время: {Seconds(3600)} с", result.Output, StringComparison.Ordinal);
        Assert.Contains("Событий: 1", result.Output, StringComparison.Ordinal);
        Assert.Contains("Бой: идёт", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Seed_changes_state_hash()
    {
        var first = CliHarness.Run(SandboxScenario.FilePath, "--seed", "1");
        var second = CliHarness.Run(SandboxScenario.FilePath, "--seed", "2");

        Assert.Equal(CliRunner.ExitOk, first.ExitCode);
        Assert.Equal(CliRunner.ExitOk, second.ExitCode);
        Assert.NotEqual(HashOf(first.Output), HashOf(second.Output));
        Assert.Contains("Зерно: 2", second.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Help_prints_usage()
    {
        var result = CliHarness.Run("--help");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Contains("Использование", result.Output, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Error);
    }

    [Fact]
    public void No_arguments_is_usage_error()
    {
        var result = CliHarness.Run();

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("Использование", result.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void Unknown_argument_is_usage_error()
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--bogus");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("Неизвестный аргумент", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_file_is_usage_error()
    {
        var missing = Path.Combine(AppContext.BaseDirectory, "content", "scenarios", "missing.json");

        var result = CliHarness.Run(missing);

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("не найден", result.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void Invalid_scenario_is_reported_without_run()
    {
        var result = CliHarness.Run(SandboxScenario.InvalidFilePath);

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("Ошибка сценария", result.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Output);
    }

    private static string HashOf(string output)
    {
        const string prefix = "Состояние мира: ";
        var line = output
            .Split('\n')
            .Single(item => item.StartsWith(prefix, StringComparison.Ordinal));
        return line[prefix.Length..];
    }

    private static string Seconds(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
