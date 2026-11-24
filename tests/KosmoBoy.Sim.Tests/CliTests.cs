using System.Globalization;
using KosmoBoy.Cli;
using KosmoBoy.Content;

namespace KosmoBoy.Sim.Tests;

public sealed class CliTests
{
    [Fact]
    public void Repeated_runs_print_identical_report() // T21 через консоль
    {
        var first = CliHarness.Run(SandboxScenario.FilePath, "--until", "86400");
        var second = CliHarness.Run(SandboxScenario.FilePath, "--until", "86400");

        Assert.Equal(CliRunner.ExitOk, first.ExitCode);
        Assert.Equal(string.Empty, first.Error);
        Assert.Equal(first.Output, second.Output);
        Assert.NotEmpty(first.Output);
    }

    [Fact]
    public void Report_has_time_hash_and_event_count()
    {
        var world = SandboxScenario.Load();
        var report = SandboxScenario.Run(world, 86400);

        var result = CliHarness.Run(SandboxScenario.FilePath, "--until", "86400");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Contains("Сценарий: sandbox-default", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Отпечаток сценария: {world.Fingerprint}", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Карта: {world.SystemId} (отпечаток {world.StarSystem!.Fingerprint})", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Зерно: {CliRunner.DefaultSeed.ToString(CultureInfo.InvariantCulture)}", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Игровое время: {Seconds(86400)} с", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Состояние мира: {report.StateHash}", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Событий: {report.EventCount.ToString(CultureInfo.InvariantCulture)}", result.Output, StringComparison.Ordinal);
        Assert.Contains("Бой: идёт", result.Output, StringComparison.Ordinal);
        Assert.Contains("battle_started", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("battle_ended", result.Output, StringComparison.Ordinal);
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
        var first = CliHarness.Run(SandboxScenario.FilePath, "--seed", "1", "--until", "86400");
        var second = CliHarness.Run(SandboxScenario.FilePath, "--seed", "2", "--until", "86400");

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

    [Fact]
    public void Run_without_checkpoints_prints_the_final_state()
    {
        var scenarioPath = Path.Combine(SandboxScenario.ContentRoot, "scenarios", "orbit-earth-geo.json");

        var result = CliHarness.Run(scenarioPath, "--until", "86400");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Equal(string.Empty, result.Error);
        Assert.Contains($"Конечное состояние на {Seconds(86400)} с", result.Output, StringComparison.Ordinal);
        Assert.Contains("Пробное тело", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Checkpoints_print_the_state_after_a_day_and_a_month()
    {
        var scenarioPath = Path.Combine(SandboxScenario.ContentRoot, "scenarios", "orbit-earth-low.json");

        var result = CliHarness.Run(
            scenarioPath,
            "--until", "2592000",
            "--checkpoint", "86400",
            "--checkpoint", "2592000");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Equal(string.Empty, result.Error);
        Assert.Contains("Контрольная точка 86400 с", result.Output, StringComparison.Ordinal);
        Assert.Contains("Контрольная точка 2592000 с", result.Output, StringComparison.Ordinal);
        Assert.Contains("Пробное тело", result.Output, StringComparison.Ordinal);
        Assert.Contains("Ближайшее тело: earth", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Игровое время: {Seconds(2592000)} с", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Checkpoint_after_run_end_is_usage_error()
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--until", "86400", "--checkpoint", "86401");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("позже конца прогона", result.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void Checkpoints_must_grow()
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--until", "3600", "--checkpoint", "600", "--checkpoint", "300");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("должны возрастать", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Predict_prints_the_forecast_and_the_closest_approach_event() // тикет 17
    {
        var scenarioPath = MapPath("event-perihelion");

        var result = CliHarness.Run(scenarioPath, "--until", "0", "--predict", "7776000", "--event", "star");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Equal(string.Empty, result.Error);
        Assert.Contains("Шаг: 21600 с", result.Output, StringComparison.Ordinal);
        Assert.Contains("Прогноз", result.Output, StringComparison.Ordinal);
        Assert.Contains("минимальное сближение с телом star", result.Output, StringComparison.Ordinal);

        var world = ContentFiles.LoadScenario(scenarioPath);
        var predicted = Assert.Single(
            Simulation.Create(world, CliRunner.DefaultSeed).Predict(7776000, "star").Events);
        Assert.Contains($"[{Seconds(predicted.GameTimeSec)} с]", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Predict_reports_truncation_by_the_step_limit() // тикет 17
    {
        var result = CliHarness.Run(MapPath("orbit-earth-low"), "--until", "0", "--predict", "10000000");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Equal(string.Empty, result.Error);
        Assert.Contains("оборван по пределу шагов", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Event_without_predict_is_usage_error()
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--event", "star");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("--event", result.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void Predict_with_unknown_event_body_is_usage_error()
    {
        var result = CliHarness.Run(MapPath("event-perihelion"), "--until", "0", "--predict", "3600", "--event", "moon");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("moon", result.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void Predict_without_a_probe_is_usage_error()
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--until", "0", "--predict", "3600");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("пробного тела", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Burn_from_the_cli_prints_the_new_orbit_mass_and_fuel() // тикет 18
    {
        var scenarioPath = Path.Combine(SandboxScenario.ContentRoot, "scenarios", "ship-korvet.json");

        var result = CliHarness.Run(scenarioPath, "--burn", "500", "--until", "600");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Equal(string.Empty, result.Error);
        Assert.Contains("Корабль player: Корвет", result.Output, StringComparison.Ordinal);
        Assert.Contains("Масса:", result.Output, StringComparison.Ordinal);
        Assert.Contains("Δv:", result.Output, StringComparison.Ordinal);
        Assert.Contains("Орбита вокруг earth", result.Output, StringComparison.Ordinal);
        Assert.Contains("attitude_turn_started", result.Output, StringComparison.Ordinal);
        Assert.Contains("burn_completed", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("Масса: 416000 кг", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Jettison_from_the_cli_prints_the_mass_drop() // тикет 18
    {
        var scenarioPath = Path.Combine(SandboxScenario.ContentRoot, "scenarios", "ship-korvet.json");

        var result = CliHarness.Run(scenarioPath, "--jettison", "0", "--until", "0");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Equal(string.Empty, result.Error);
        Assert.Contains("Масса: 251600 кг", result.Output, StringComparison.Ordinal); // 417600 − 166000 (бак 0), тикет 69
        Assert.Contains("сброшен", result.Output, StringComparison.Ordinal);
        Assert.Contains("tank_jettisoned", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Burn_on_a_scenario_without_a_ship_is_usage_error() // тикет 18
    {
        var result = CliHarness.Run(MapPath("orbit-earth-low"), "--burn", "100");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("нет ни одного корабля", result.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Output);
    }

    [Fact]
    public void Burn_arguments_require_a_burn() // тикет 18
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--burn-at", "10");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("только вместе с --burn", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Non_positive_burn_is_usage_error() // тикет 18
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--burn", "0");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("положительное", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_ship_file_is_reported_without_run() // тикет 18
    {
        var scenarioPath = Path.Combine(Path.GetDirectoryName(SandboxScenario.InvalidFilePath)!, "missing-ship.json");

        var result = CliHarness.Run(scenarioPath);

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("Ошибка сценария", result.Error, StringComparison.Ordinal);
        Assert.Contains("nonexistent", result.Error, StringComparison.Ordinal);
        Assert.Equal(string.Empty, result.Output);
    }

    private static string MapPath(string scenarioId) =>
        Path.Combine(SandboxScenario.ContentRoot, "scenarios", scenarioId + ".json");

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
