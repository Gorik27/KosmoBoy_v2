using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Ручное управление и поворот через фасад (тикеты 48 и 69, спека §7, тесты T26 и T27): приказы
/// rotate, set_throttle, engine_toggle и rcs_toggle меняют угловую скорость, тягу и расход как
/// обычные приказы; гиродин крутит без расхода, переключатель RCS добавляет свой момент,
/// жёсткая остановка — в обычном прогоне, релейное гашение — только при k = 1.
/// </summary>
public sealed class ManualControlTests
{
    private static WorldDefinition KorvetWorld => SandboxScenario.Load("ship-korvet");

    [Fact]
    public void Rotate_turns_by_the_gyro_for_free_and_hard_stops_on_release() // T27
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var rcsBeforeKg = simulation.Snapshot().Ships[0].Performance.RcsPropellantKg;
        Assert.False(simulation.Snapshot().Ships[0].State.RcsEnabled);
        simulation.DrainEvents();

        // Переключатель RCS по умолчанию выключен: крутит гиродин, топлива не тратит.
        simulation.Submit(ShipOrders.Rotate(1));
        var applied = simulation.DrainEvents();
        Assert.Contains(applied, item => item.Kind == SimEventKind.OrderApplied && item.OrderKind == OrderKind.Rotate);

        SandboxScenario.AdvanceThrough(simulation, 10);

        var spinning = simulation.Snapshot().Ships[0];
        Assert.True(
            spinning.State.AngularVelocityRadPerSec > 0.01,
            $"Гиродин должен раскрутить корпус, ω = {spinning.State.AngularVelocityRadPerSec:0.###} рад/с.");
        Assert.Equal(1, spinning.State.Manual!.TorqueCommand);
        Assert.Equal(
            rcsBeforeKg,
            spinning.Performance.RcsPropellantKg,
            9);

        // Жёсткая остановка (тикет 69): отпускание обнуляет ω сразу, без расхода.
        simulation.Submit(ShipOrders.Rotate(0));
        SandboxScenario.AdvanceThrough(simulation, 11);

        var settled = simulation.Snapshot().Ships[0];
        Assert.Equal(0, settled.State.AngularVelocityRadPerSec);
        Assert.False(settled.State.Manual!.Damping);
        Assert.Equal(rcsBeforeKg, settled.Performance.RcsPropellantKg, 9);

        SandboxScenario.AdvanceThrough(simulation, 700);
        var idle = simulation.Snapshot().Ships[0];
        Assert.Equal(0, idle.State.AngularVelocityRadPerSec);
        Assert.Equal(rcsBeforeKg, idle.Performance.RcsPropellantKg, 9);
    }

    [Fact]
    public void Rcs_toggle_sums_the_torque_and_spends_propellant() // T27
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        // Гиродин один: 2 с от состояния покоя.
        simulation.Submit(ShipOrders.Rotate(1));
        SandboxScenario.AdvanceThrough(simulation, 2);
        var gyroOnly = simulation.Snapshot().Ships[0];
        var gyroOnlyOmega = gyroOnly.State.AngularVelocityRadPerSec;
        var fuelWithGyroOnlyKg = gyroOnly.Performance.RcsPropellantKg;

        simulation.Submit(ShipOrders.Rotate(0));
        simulation.Submit(ShipOrders.RcsToggle());
        var applied = simulation.DrainEvents();
        Assert.Contains(applied, item => item.Kind == SimEventKind.OrderApplied && item.OrderKind == OrderKind.RcsToggle);
        Assert.True(simulation.Snapshot().Ships[0].State.RcsEnabled);

        // Сумма гиродин + RCS: 15000 + 150000 = 165000 Н·м — разгон примерно в 11 раз быстрее,
        // и RCS-топливо расходуется по ṁ = |τ_rcs|/(плечо · Isp · g0).
        simulation.Submit(ShipOrders.Rotate(1));
        var fuelBeforeKg = simulation.Snapshot().Ships[0].Performance.RcsPropellantKg;
        SandboxScenario.AdvanceThrough(simulation, 4);

        var withSum = simulation.Snapshot().Ships[0];
        Assert.True(
            withSum.State.AngularVelocityRadPerSec > 10 * gyroOnlyOmega,
            $"Сумма моментов должна крутить заметно быстрее гиродина: " +
            $"{withSum.State.AngularVelocityRadPerSec:0.###} против {gyroOnlyOmega:0.###} рад/с.");
        Assert.True(
            withSum.Performance.RcsPropellantKg < fuelBeforeKg,
            "Включённый RCS должен тратить топливо при повороте.");
        Assert.Equal(fuelWithGyroOnlyKg, fuelBeforeKg, 9);

        // Тумблер выключается обратно: снова только гиродин, без расхода.
        simulation.Submit(ShipOrders.Rotate(0));
        simulation.Submit(ShipOrders.RcsToggle());
        Assert.False(simulation.Snapshot().Ships[0].State.RcsEnabled);
    }

    [Fact]
    public void Ironman_relay_damping_stops_the_spin_with_the_available_sum() // T27
    {
        // Ironman-прогон создаётся с k = 1: отпускание включает релейное автогашение
        // доступной суммой актуаторов — гиродин гасит бесплатно, RCS с расходом.
        var simulation = Simulation.Create(
            KorvetWorld,
            SandboxScenario.Seed,
            new SimulationConfig { AttitudeInertiaDivisor = 1 });
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.RcsToggle());
        Assert.True(simulation.Snapshot().Ships[0].State.RcsEnabled);

        simulation.Submit(ShipOrders.Rotate(1));
        SandboxScenario.AdvanceThrough(simulation, 5);
        var spinning = simulation.Snapshot().Ships[0];
        var fuelAfterSpinKg = spinning.Performance.RcsPropellantKg;
        Assert.True(spinning.State.AngularVelocityRadPerSec > 0.01);

        simulation.Submit(ShipOrders.Rotate(0));
        SandboxScenario.AdvanceThrough(simulation, 120);

        var settled = simulation.Snapshot().Ships[0];
        Assert.True(
            Math.Abs(settled.State.AngularVelocityRadPerSec) <= 1e-4,
            $"Автогашение должно довести ω до нуля, ω = {settled.State.AngularVelocityRadPerSec} рад/с.");
        Assert.False(settled.State.Manual!.Damping);
        Assert.True(
            settled.Performance.RcsPropellantKg < fuelAfterSpinKg,
            "Релейное гашение при включённом RCS расходует топливо.");
    }

    [Fact]
    public void Ship_without_a_gyro_and_with_rcs_off_does_not_turn() // T27, вырожденный случай
    {
        var simulation = Simulation.Create(KorvetWorldWithoutGyro(), SandboxScenario.Seed);
        simulation.DrainEvents();

        var before = simulation.Snapshot().Ships[0];
        Assert.Equal(0, before.Performance.GyroTorqueNm, 6);

        simulation.Submit(ShipOrders.Rotate(1));
        SandboxScenario.AdvanceThrough(simulation, 5);

        var after = simulation.Snapshot().Ships[0];
        Assert.Equal(before.State.AngleRad, after.State.AngleRad, 12);
        Assert.Equal(before.State.AngularVelocityRadPerSec, after.State.AngularVelocityRadPerSec, 12);
    }

    [Fact]
    public void Empty_rcs_tank_leaves_the_gyro_turning_for_free() // T27
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.RcsToggle());
        simulation.Submit(ShipOrders.Rotate(1));

        // Крутим суммой, пока RCS-бак не выгорит: ~5 000 кг при 8,28 кг/с — около 10 минут.
        SandboxScenario.AdvanceThrough(simulation, 700);
        var drained = simulation.Snapshot().Ships[0];
        var omegaAtEmpty = drained.State.AngularVelocityRadPerSec;
        Assert.True(omegaAtEmpty > 0.01, $"Корпус должен вращаться, ω = {omegaAtEmpty:0.###} рад/с.");

        // Пустой бак даёт нулевой RCS-момент: остаётся гиродин — вращение продолжается,
        // топливо больше не убывает.
        var fuelAtEmptyKg = drained.Performance.RcsPropellantKg;
        Assert.Equal(0, fuelAtEmptyKg, 6);
        SandboxScenario.AdvanceThrough(simulation, 740);

        var later = simulation.Snapshot().Ships[0];
        Assert.True(
            later.State.AngularVelocityRadPerSec > omegaAtEmpty,
            "Гиродин должен продолжать разгон после опустошения RCS.");
        Assert.Equal(0, later.Performance.RcsPropellantKg, 9);
    }

    /// <summary>Корвет без ГД-15 в загрузке: тот же сценарий, но загрузка без гиродина.</summary>
    private static WorldDefinition KorvetWorldWithoutGyro()
    {
        var scenarioPath = Path.Combine(SandboxScenario.ContentRoot, "scenarios", "ship-korvet.json");
        var json = File.ReadAllText(KosmoBoy.Content.ContentFiles.ShipPathFor(scenarioPath, "korvet"));
        var withoutGyro = System.Text.RegularExpressions.Regex.Replace(
            json,
            "\\s*\\{\\s*\"module\":\\s*\"gd-15\"[^}]*\\},",
            string.Empty,
            RegexOptions.Singleline);
        var ship = ShipDefinition.Parse(withoutGyro);

        var modules = new Dictionary<string, ModuleDefinition>(StringComparer.Ordinal);
        foreach (var entry in ship.Loadout)
        {
            if (modules.ContainsKey(entry.ModuleId))
            {
                continue;
            }

            using var stream = File.OpenRead(KosmoBoy.Content.ContentFiles.ModulePathFor(scenarioPath, entry.ModuleId));
            modules[entry.ModuleId] = ModuleDefinition.Parse(stream);
        }

        return SandboxScenario.Load("ship-korvet").WithShips(
            new Dictionary<string, ShipDefinition>(StringComparer.Ordinal) { ["korvet"] = ship.WithModules(modules) });
    }

    [Fact]
    public void Throttle_ramps_smoothly_and_engine_toggle_switches_thrust()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.SetThrottle("up"));
        SandboxScenario.AdvanceThrough(simulation, 1);

        var manual = simulation.Snapshot().Ships[0].State.Manual!;
        Assert.True(
            manual.Throttle > 0.2 && manual.Throttle < 0.8,
            $"За 1 с дроссель должен пройти около половины диапазона, дроссель = {manual.Throttle:0.###}.");
        Assert.Equal(1, manual.ThrottleTarget, 6);

        SandboxScenario.AdvanceThrough(simulation, 2);
        Assert.Equal(1, simulation.Snapshot().Ships[0].State.Manual!.Throttle, 6);

        simulation.Submit(ShipOrders.EngineToggle());
        SandboxScenario.AdvanceThrough(simulation, 2.5);

        var burning = simulation.Snapshot().Ships[0];
        Assert.Equal(burning.Performance.ThrustN, burning.Performance.CurrentThrustN, 6);
        Assert.True(burning.Performance.MainPropellantKg < burning.Performance.MainPropellantCapacityKg);

        simulation.Submit(ShipOrders.EngineToggle());
        SandboxScenario.AdvanceThrough(simulation, 3);
        Assert.Equal(0, simulation.Snapshot().Ships[0].Performance.CurrentThrustN, 6);
    }

    [Fact]
    public void Manual_rotate_cancels_the_ordered_attitude_turn()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Attitude(1.0));
        SandboxScenario.AdvanceThrough(simulation, 60);
        Assert.Equal(ManeuverKind.Attitude, simulation.Snapshot().Ships[0].State.Maneuver!.Kind);

        simulation.Submit(ShipOrders.Rotate(1));
        var submitEvents = simulation.DrainEvents();
        SandboxScenario.AdvanceThrough(simulation, 60.5);
        var appliedEvents = simulation.DrainEvents();
        Assert.True(
            submitEvents.Concat(appliedEvents).Any(item => item.Kind == SimEventKind.OrderApplied && item.OrderKind == OrderKind.Rotate),
            "Приказ rotate должен примениться: " + string.Join("; ", submitEvents.Concat(appliedEvents).Select(item => $"{item.Kind}/{item.OrderKind}")));
        var ship = simulation.Snapshot().Ships[0];
        Assert.Null(ship.State.Maneuver);
        Assert.Equal(1, ship.State.Manual!.TorqueCommand);
    }

    [Fact]
    public void Ordered_burn_starts_once_the_nose_is_aligned_manually()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        const double directionRad = 0.5;
        simulation.Submit(ShipOrders.BurnToDirection(100, directionRad, atGameTimeSec: 600));

        // Мини-пилот теста: подаёт rotate, пока нос не довёрнут вручную, затем отпускает —
        // автогашение ставит ω = 0, и заказанный прожиг стартует по ручному наведению.
        var lastTorque = int.MinValue;
        while (true)
        {
            var ship = simulation.Snapshot().Ships[0];
            var errorRad = NormalizeAngle(directionRad - ship.State.AngleRad);
            // Как живой пилот: полный момент на доворот, в зоне допуска — отпустить клавишу;
            // отпускание ставит ω = 0 мгновенно (тикет 69), заказанный прожиг стартует по наведению.
            var torque = Math.Abs(errorRad) > 0.02 ? Math.Sign(errorRad) : 0;

            if (torque != lastTorque)
            {
                simulation.Submit(ShipOrders.Rotate(torque));
                lastTorque = torque;
            }

            var nextTimeSec = Math.Min(simulation.GameTimeSec + 0.5, 620);
            var stop = simulation.AdvanceTo(nextTimeSec);
            var events = simulation.DrainEvents();
            if (events.Any(item => item.Kind == SimEventKind.BurnStarted))
            {
                var started = events.Single(item => item.Kind == SimEventKind.BurnStarted);
                Assert.True(started.GameTimeSec >= 600 - 1, $"Прожиг начался раньше срока: {started.GameTimeSec:0.###} с.");
                break;
            }

            Assert.NotEqual(AdvanceStop.BattleEnded, stop.Reason);
            if (simulation.GameTimeSec >= 620)
            {
                var stuck = simulation.Snapshot().Ships[0];
                Assert.Fail(
                    "Прожиг не начался к сроку: ручное наведение не запустило заказанный прожиг. " +
                    $"t={simulation.GameTimeSec:0.##}, angle={stuck.State.AngleRad:0.####}, ω={stuck.State.AngularVelocityRadPerSec:0.####}, " +
                    $"maneuver={(stuck.State.Maneuver is null ? "null" : $"{stuck.State.Maneuver.Kind}/{stuck.State.Maneuver.Phase}")}, " +
                    $"manual={(stuck.State.Manual is null ? "null" : $"τ={stuck.State.Manual.TorqueCommand}, damp={stuck.State.Manual.Damping}")}");
            }
        }

        var final = simulation.Snapshot().Ships[0];
        Assert.True(
            Math.Abs(NormalizeAngle(directionRad - final.State.AngleRad)) <= 0.01,
            "К моменту прожига нос должен быть наведён на цель.");
    }

    private static double NormalizeAngle(double angleRad) => Math.IEEERemainder(angleRad, 2 * Math.PI);

    [Fact]
    public void Manual_control_does_not_lower_the_warp_ceiling()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var idle = simulation.WarpStatus(ShipOrders.Player);
        Assert.Equal(WarpCeilingReason.Transit, idle.Reason);
        Assert.Equal(1e7, idle.Ceiling);

        simulation.Submit(ShipOrders.Rotate(1));
        var active = simulation.WarpStatus(ShipOrders.Player);
        // Потолок ручного управления отменён (тикет 70): безопасность — правило шага, а не множитель.
        Assert.Equal(WarpCeilingReason.Transit, active.Reason);
        Assert.Equal(1e7, active.Ceiling);

        simulation.Submit(ShipOrders.Rotate(0));
        SandboxScenario.AdvanceThrough(simulation, 120);

        var settled = simulation.WarpStatus(ShipOrders.Player);
        Assert.Equal(WarpCeilingReason.Transit, settled.Reason);
        Assert.Equal(1e7, settled.Ceiling);
    }

    [Fact]
    public void Manual_orders_are_logged_and_replay_to_the_same_state()
    {
        // Прогон A: сценарий ручных приказов, аргументы каждого приказа сохраняются как JSON.
        var original = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        original.DrainEvents();
        var script = new (OrderKind Kind, JsonObject Arguments)[]
        {
            (OrderKind.Rotate, new JsonObject { ["torque"] = 1 }),
            (OrderKind.RcsToggle, []),
            (OrderKind.SetThrottle, new JsonObject { ["direction"] = "up" }),
            (OrderKind.EngineToggle, []),
        };
        var timeSec = 0.0;
        foreach (var (kind, arguments) in script)
        {
            original.Submit(new Order { Kind = kind, Side = ShipOrders.Player, Arguments = (JsonObject?)arguments.DeepClone() });
            timeSec += 2;
            SandboxScenario.AdvanceThrough(original, timeSec);
        }

        SandboxScenario.AdvanceThrough(original, timeSec + 20);

        // Лог прогона: все три ручных приказа видны как OrderApplied.
        var applied = original.Report().Timeline.Where(item => item.Kind == SimEventKind.OrderApplied).ToList();
        foreach (var (kind, _) in script)
        {
            Assert.Contains(applied, item => item.OrderKind == kind);
        }
        Assert.All(applied.Where(item => script.Any(s => s.Kind == item.OrderKind)), item => Assert.NotNull(item.Message));

        // Прогон B: те же приказы восстанавливаются из записанных аргументов (JSON) и повторяются.
        var replay = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        replay.DrainEvents();
        var replayTimeSec = 0.0;
        foreach (var (kind, arguments) in script)
        {
            replay.Submit(new Order { Kind = kind, Side = ShipOrders.Player, Arguments = (JsonObject?)arguments.DeepClone() });
            replayTimeSec += 2;
            SandboxScenario.AdvanceThrough(replay, replayTimeSec);
        }

        SandboxScenario.AdvanceThrough(replay, replayTimeSec + 20);

        var a = original.Snapshot().Ships[0];
        var b = replay.Snapshot().Ships[0];
        Assert.Equal(a.State.AngleRad, b.State.AngleRad, 9);
        Assert.Equal(a.State.AngularVelocityRadPerSec, b.State.AngularVelocityRadPerSec, 9);
        Assert.Equal(a.State.Manual!.Throttle, b.State.Manual!.Throttle, 9);
        Assert.Equal(a.State.Manual.EngineOn, b.State.Manual.EngineOn);
        Assert.Equal(a.State.RcsEnabled, b.State.RcsEnabled);
        Assert.Equal(a.Performance.RcsPropellantKg, b.Performance.RcsPropellantKg, 9);
        Assert.Equal(a.Performance.MainPropellantKg, b.Performance.MainPropellantKg, 9);
    }
}
