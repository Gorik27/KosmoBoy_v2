using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Будильники, тики и пресеты (тикет 88) — E2E через подпроцесс CLI: pythonnet в процессе
/// тестов нестабилен. Проверяются правила приёмки тикета: будильник — точное событие с
/// дроблением шага и остановкой ускорения; тик — без дробления, с прореживанием на ускорении;
/// пресет подаёт тот же приказ, что прямой вызов; повторные прогоны воспроизводимы.
/// </summary>
public sealed class ScriptAlarmTickTests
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

    /// <summary>Хеш из блока «Состояние мира: &lt;hash&gt;» (отчёт или финальное состояние).</summary>
    private static string StateHashOf(string output)
    {
        var matches = Regex.Matches(output, @"Состояние мира: ([0-9a-f]{16})");
        Assert.True(matches.Count > 0, "В выводе нет хеша состояния:\n" + output);
        return matches[^1].Groups[1].Value;
    }

    private static IReadOnlyList<string> DiagLogText(string logDirectory)
    {
        var files = Directory.GetFiles(logDirectory, "log-*.txt");
        Assert.True(files.Length > 0, $"Нет диагностического лога в {logDirectory}");
        return [.. files.Select(File.ReadAllText)];
    }

    [Fact]
    public void Alarm_fires_exactly_at_set_time_and_splits_step()
    {
        // Шаг корвета на НОО ~17 с; будильник на 500,4 с не совпадает ни с одной
        // естественной границей шага: попадание в точность означает дробление шага.
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.alarm(ctx.now + 500.4, "осмотр")

            def on_alarm(ctx, name):
                ctx.log("будильник " + name + " сработал at=" + f"{ctx.now:.3f}")
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line =>
            line.Contains("сработал at=500.400", StringComparison.Ordinal)
            && line.Contains("[log]", StringComparison.Ordinal));
    }

    [Fact]
    public void Alarm_stops_advance_with_journal_record_and_stop_reason()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.alarm(ctx.now + 100, "стоп")
            """);
        var logDir = LogDir();
        // Без --nologs: причина остановки пишется в диагностический лог (stop=Alarm).
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        // Запись в журнале боя — причина остановки видна игроку.
        Assert.Contains("alarm (player): Будильник «стоп»", output, StringComparison.Ordinal);
        Assert.Contains("сработал", output, StringComparison.Ordinal);
        // Остановка продвижения с причиной Alarm (клиент показывает «ускорение остановлено»).
        Assert.Contains(DiagLogText(logDir), text => text.Contains("stop=Alarm", StringComparison.Ordinal));
    }

    [Fact]
    public void Alarm_in_past_is_refused_and_program_keeps_running()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.alarm(ctx.now - 100, "прошлое")
                ctx.alarm(ctx.now + 200, "будущее")

            def on_alarm(ctx, name):
                ctx.log("проснулись: " + name)
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "400", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        // Отказ — запись в журнале скриптов, не падение.
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line => line.Contains("[warning]", StringComparison.Ordinal)
            && line.Contains("Будильник «прошлое» не поставлен", StringComparison.Ordinal));
        // Программа жива: второй будильник сработал.
        Assert.Contains(lines, line => line.Contains("проснулись: будущее", StringComparison.Ordinal));
        // Отказ виден и в журнале боя.
        Assert.Contains("order_rejected", output, StringComparison.Ordinal);
        Assert.Contains("Будильник «прошлое» не поставлен", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancel_alarm_removes_pending_alarm_and_unknown_name_is_refused()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.alarm(ctx.now + 300, "не будет")
                ctx.cancel_alarm("не будет")
                ctx.cancel_alarm("не ставился")
                ctx.alarm(ctx.now + 200, "финал")

            def on_alarm(ctx, name):
                ctx.log("проснулись: " + name)
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "400", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line => line.Contains("Будильник «не будет» снят", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("[warning]", StringComparison.Ordinal)
            && line.Contains("Будильник «не ставился» не снят", StringComparison.Ordinal));
        // Снятый будильник не срабатывает, заявленный после снятия — срабатывает.
        Assert.DoesNotContain(lines, line => line.Contains("проснулись: не будет", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.Contains("проснулись: финал", StringComparison.Ordinal));
    }

    [Fact]
    public void Tick_does_not_change_world_and_does_not_split_step()
    {
        var (noopScript, _) = ScriptFile("""
            def on_start(ctx):
                pass
            """, "tick_noop");
        var (tickScript, tickProgram) = ScriptFile("""
            def on_start(ctx):
                ctx.log("api=" + str(ctx.api_version))
                ctx.tick(60)

            def on_tick(ctx, dt):
                ctx.log(f"тик dt={dt:.3f}")
            """, "tick_logging");

        var run = (string script) =>
        {
            var logDir = LogDir();
            var (code, output, error) = CliProcess.Run(
                ["content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script, "--nologs"], logDir);
            Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
            return (Hash: StateHashOf(output), LogDir: logDir, Output: output);
        };

        var noop = run(noopScript);
        var tick = run(tickScript);

        // Тики не меняют мир и не дробят шаг: траектория идентична прогону без тиков.
        Assert.Equal(noop.Hash, tick.Hash);
        // Тики шли: dt в границах max(период, шаг) — период 60 с, шаг ~17 с, granularity 4 витка.
        var lines = LogLines(tick.LogDir, tickProgram);
        Assert.Contains(lines, line => line.Contains("api=2", StringComparison.Ordinal));
        var intervals = lines
            .Where(line => line.Contains("тик dt=", StringComparison.Ordinal))
            .Select(line => double.Parse(line.Split("тик dt=")[1].Split(' ')[0], CultureInfo.InvariantCulture))
            .ToArray();
        Assert.True(intervals.Length >= 7, "тиков мало: " + string.Join(", ", intervals));
        Assert.All(intervals, dt => Assert.True(59.9 <= dt && dt <= 80, "интервал " + dt + " вне max(период, шаг)"));
    }

    [Fact]
    public void Ticks_thin_on_warp_multiplier()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.tick(5)

            def on_tick(ctx, dt):
                ctx.log(f"тик dt={dt:.3f}")
            """);

        var countTicks = (string? warp) =>
        {
            var logDir = LogDir();
            var args = new List<string>
            {
                "content/scenarios/ship-korvet.json", "--until", "600", "--seed", "1", "--script", script, "--nologs",
            };
            if (warp is not null)
            {
                args.Add("--script-warp");
                args.Add(warp);
            }

            var (code, output, error) = CliProcess.Run([.. args], logDir);
            Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
            return LogLines(logDir, program).Count(line => line.Contains("тик dt=", StringComparison.Ordinal));
        };

        var realTime = countTicks(null);      // эффективный период max(5, шаг ~17) — тик почти на каждом шаге
        var warpHour = countTicks("3600");    // эффективный период max(5, 60) = 60 с

        Assert.True(warpHour * 2 < realTime, $"прореживания нет: при ×1 — {realTime}, при ×3600 — {warpHour}");
    }

    [Fact]
    public void Preset_burn_dv_submits_same_order_as_direct_call()
    {
        var (presetScript, _) = ScriptFile("""
            import kosmoboy_presets

            def on_start(ctx):
                kosmoboy_presets.burn_dv(ctx, 20)
            """, "preset_burn");
        var (directScript, _) = ScriptFile("""
            def on_start(ctx):
                ctx.orders.burn(delta_v_m_s=20)
            """, "direct_burn");

        var run = (string script) =>
        {
            var logDir = LogDir();
            var (code, output, error) = CliProcess.Run(
                ["content/scenarios/ship-korvet.json", "--until", "400", "--seed", "1", "--script", script, "--nologs"], logDir);
            Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
            return StateHashOf(output);
        };

        // Пресет подаёт тот же приказ, что прямой вызов: одинаковый прогон до бита.
        Assert.Equal(run(directScript), run(presetScript));
    }

    [Fact]
    public void Preset_circularize_fires_burn_on_elliptic_orbit()
    {
        var (script, program) = ScriptFile("""
            def on_start(ctx):
                ctx.orders.burn(delta_v_m_s=50)
                ctx.alarm(ctx.now + 600, "округлить")

            def on_alarm(ctx, name):
                import kosmoboy_presets
                kosmoboy_presets.circularize(ctx)
            """);
        var logDir = LogDir();
        var (code, output, error) = CliProcess.Run(
            ["content/scenarios/ship-korvet.json", "--until", "900", "--seed", "1", "--script", script, "--nologs"], logDir);
        Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
        var lines = LogLines(logDir, program);
        Assert.Contains(lines, line => line.Contains("подан прожиг", StringComparison.Ordinal));
        // Прожиг применён: у корвета два прожига — разгон и вив-вива circularize.
        Assert.Equal(2, Regex.Matches(output, "burn_started").Count);
    }

    [Fact]
    public void Preset_hold_submits_same_order_as_direct_attitude()
    {
        var (presetScript, _) = ScriptFile("""
            import kosmoboy_presets

            def on_start(ctx):
                kosmoboy_presets.hold(ctx)
            """, "preset_hold");
        var (directScript, _) = ScriptFile("""
            def on_start(ctx):
                ctx.orders.attitude(direction_rad=ctx.ship["angle_rad"])
            """, "direct_hold");

        var run = (string script) =>
        {
            var logDir = LogDir();
            var (code, output, error) = CliProcess.Run(
                ["content/scenarios/ship-korvet.json", "--until", "300", "--seed", "1", "--script", script, "--nologs"], logDir);
            Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
            return StateHashOf(output);
        };

        // hold — тот же приказ attitude на текущий угол корпуса, что прямой вызов.
        Assert.Equal(run(directScript), run(presetScript));
    }

    [Fact]
    public void Repeated_run_with_alarms_and_ticks_gives_same_hash()
    {
        var (script, _) = ScriptFile("""
            def on_start(ctx):
                ctx.tick(30)
                ctx.alarm(ctx.now + 250, "коррекция")
                ctx.log("api=" + str(ctx.api_version))

            def on_alarm(ctx, name):
                ctx.orders.burn(delta_v_m_s=15, at=ctx.now + 100)
                ctx.alarm(ctx.now + 150, name + "-2")

            def on_tick(ctx, dt):
                ctx.state["последний тик"] = ctx.now
            """, "alarm_tick_combo");

        var run = () =>
        {
            var logDir = LogDir();
            var (code, output, error) = CliProcess.Run(
                ["content/scenarios/ship-korvet.json", "--until", "700", "--seed", "1", "--script", script, "--nologs"], logDir);
            Assert.True(code == 0, "код " + code + "\n" + output + "\n" + error);
            return StateHashOf(output);
        };

        Assert.Equal(run(), run());
    }
}
