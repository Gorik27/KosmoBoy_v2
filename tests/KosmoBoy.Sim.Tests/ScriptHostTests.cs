using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Запуск консольного прогона со скриптом в отдельном процессе: pythonnet
/// не инициализируется в процессе тестов (там он нестабилен), каждый тест
/// получает чистый процесс CLI и проверяет наблюдаемое поведение — коды
/// выхода, вывод и отдельные журналы скриптов.
/// </summary>
internal static class CliProcess
{
    public static (int Code, string Output, string Error) Run(string[] args, string? logDir = null)
    {
        var cliDll = Path.Combine(AppContext.BaseDirectory, "kosmoboy-cli.dll");
        Assert.True(File.Exists(cliDll), $"Нет сборки CLI: {cliDll}");
        var info = new ProcessStartInfo
        {
            FileName = "dotnet",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        if (logDir is not null)
        {
            info.EnvironmentVariables["KOSMOBOY_LOG_DIR"] = logDir;
        }

        info.ArgumentList.Add("exec");
        info.ArgumentList.Add(cliDll);
        foreach (var argument in args)
        {
            info.ArgumentList.Add(argument);
        }

        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync().GetAwaiter().GetResult();
        var error = process.StandardError.ReadToEndAsync().GetAwaiter().GetResult();
        Assert.True(process.WaitForExit(300_000), "Прогон CLI не завершился за 300 с");
        return (process.ExitCode, output, error);
    }
}

public sealed class ScriptHostTests
{
    private static string LogDir()
    {
        var directory = Path.Combine(Path.GetTempPath(), "kosmoboy-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <summary>Пишет программу во временный файл; имя файла = имя теста (это же имя программы и журнала).</summary>
    private static (string Path, string ProgramName) ScriptFile(string source, [CallerMemberName] string name = "")
    {
        var directory = Path.Combine(Path.GetTempPath(), "kosmoboy-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, name + ".py");
        File.WriteAllText(path, source, new UTF8Encoding(false));
        return (path, name);
    }

    private static IReadOnlyList<string> LogLines(string logDirectory, string programName)
    {
        var path = Path.Combine(logDirectory, "script-" + programName + ".log");
        Assert.True(File.Exists(path), $"Нет журнала скрипта: {path}");
        return File.ReadAllLines(path);
    }

    [Fact]
    public void Script_drives_ship_and_receives_events()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.orders.burn(delta_v_m_s=20)

            def on_event(ctx):
                if ctx.event["kind"] == "burn_started":
                    ctx.log("сожгли start")
                if ctx.event["kind"] == "burn_ended":
                    ctx.log("сожгли end")
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "400", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        Assert.Contains("burn_started", output, StringComparison.Ordinal);
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line => line.Contains("сожгли start", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("сожгли end", StringComparison.Ordinal));
        Assert.DoesNotContain("Предупреждение скрипта", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctx_state_survives_between_hooks_and_outside_is_warned()
    {
        var (script, program) = ScriptFile("""
            COUNTER = 0

            def on_start(ctx):
                ctx.state["calls"] = 1
                ctx.orders.burn(delta_v_m_s=20)
                global COUNTER
                COUNTER = COUNTER + 1

            def on_event(ctx):
                ctx.state["calls"] = ctx.state["calls"] + 1
                global COUNTER
                COUNTER = COUNTER + 1
                ctx.log("calls=" + str(ctx.state["calls"]))
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "400", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        var lines = LogLines(logDir, program);
        // on_start даёт calls=1, каждое событие увеличивает счётчик: после двух событий — 3.
        Assert.Contains(lines, line => line.Contains("calls=3", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("calls=4", StringComparison.Ordinal));
        // Запись в глобальную переменную — предупреждение при запуске.
        Assert.Contains("Предупреждение скрипта", error, StringComparison.Ordinal);
        Assert.Contains("COUNTER", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Program_sees_only_own_side_picture()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.log("ship=" + str(ctx.ship["name"]) + " pos=" + str(ctx.ship["position_m"]))
                ctx.orders.sensors(radar="active")

            def on_event(ctx):
                if ctx.event["kind"] != "contact_acquired":
                    return
                for track in ctx.tracks:
                    ctx.log("track keys=" + ",".join(sorted(track.keys())))
                    break
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/detection-approach.json", "--until", "7200", "--seed", "2", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line => line.Contains("ship=", StringComparison.Ordinal) && line.Contains("pos=", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("track keys=", StringComparison.Ordinal) && line.Contains("bearing_rad", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, line => line.Contains("position_m", StringComparison.Ordinal) && line.Contains("track", StringComparison.Ordinal));
    }

    [Fact]
    public void Instruction_budget_stops_program_but_not_run()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                x = 0
                while True:
                    x = x + 1
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line => line.Contains("бюджет инструкций", StringComparison.Ordinal));
        Assert.Contains("Конечное состояние", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Hook_error_is_logged_with_traceback_and_run_continues()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.log("до сбоя")
                raise RuntimeError("специальный сбой T16")
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line => line.Contains("до сбоя", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("RuntimeError", StringComparison.Ordinal) && line.Contains("специальный сбой T16", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("Traceback", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("Программа остановлена", StringComparison.Ordinal));
        Assert.Contains("Программа скриптов остановлена при запуске", error, StringComparison.Ordinal);
        Assert.Contains("Конечное состояние", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Program_can_define_classes_and_dataclasses()
    {
        var (script, program) = ScriptFile("""
            from dataclasses import dataclass


            @dataclass
            class Point:
                x: float
                y: float

            def on_start(ctx):
                point = Point(1.0, 2.0)
                ctx.state["last"] = [point.x, point.y]
                ctx.log("класс жив: " + str(point.x + point.y))
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "400", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line => line.Contains("класс жив: 3.0", StringComparison.Ordinal));
    }

    [Fact]
    public void Forbidden_import_is_rejected_at_load()
    {
        var (script, _) = ScriptFile("""
            import os

            def on_start(ctx):
                ctx.log("не должно дойти")
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 2, "код " + code + "\n" + output + "\n" + error);
        Assert.Contains("Запрещённый импорт отклонён при запуске", error, StringComparison.Ordinal);
        Assert.Contains("os", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Syntax_error_is_reported_with_file_and_line()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx
                pass
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 2, "код " + code + "\n" + output + "\n" + error);
        Assert.Contains("Программа скриптов не загружена", error, StringComparison.Ordinal);
        Assert.Contains("never closed", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Cli_with_missing_interpreter_fails_with_message()
    {
        var (script, _) = ScriptFile("""
            def on_start(ctx):
                ctx.log("нет")
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script, "--nologs",
             "--python", "C:/нет такого каталога/python399.dll"], logDir);
        Assert.True(code == 2, "код " + code + "\n" + output + "\n" + error);
        Assert.Contains("Интерпретатор Python не найден", error, StringComparison.Ordinal);
    }
}
