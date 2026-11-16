using KosmoBoy.Cli;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Полная сенсорная картина (тикет 21): задержка света, гистерезис обнаружения и потери,
/// возрастание и сужение эллипса, шумовая и обманная помеха, тепловая ловушка как объект мира
/// и «Всевидящее око» как свойство интерфейса, а не источника данных.
/// Проверки идут через фасад: снимок мира — истина, картина стороны — то, что видит игрок.
/// </summary>
public sealed class SensorPictureTests
{
    private const double GeoRadiusM = 42_000_000;
    private const double AuM = 149_597_870_700;
    private const double LightSpeedMS = 299_792_458;
    private const double GravitationalConstant = 6.6743e-11;

    // T11: на 1 а.е. трек указывает туда, где цель была 499 с назад, и возраст это повторяет.
    [Fact]
    public void Track_points_to_where_the_target_was_when_light_left_it_at_one_au() // T11
    {
        var world = SensorScenarios.TwoShips(
            "light-delay",
            SensorScenarios.Orbit(null, AuM, 0, 0, 0),
            SensorScenarios.Orbit(null, AuM, 0, 0, Math.PI / 3),
            timeLimitSec: 3000,
            ship: SensorScenarios.WidePassiveShip());

        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(simulation, 2000);

        var snapshot = simulation.Snapshot();
        var track = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);

        // 1 а.е. / c = 499 с: трек не может быть свежее этого.
        Assert.InRange(track.LightDelaySec, 495, 503);
        Assert.InRange(track.AgeSec, track.LightDelaySec - 1e-9, track.LightDelaySec + 60);
        Assert.Equal(TrackStatus.Tracked, track.Status);

        // Сверка с истиной: второй прогон до момента, когда свет покинул цель.
        var boundarySec = snapshot.StepBoundaryGameTimeSec;
        var player = SensorScenarios.BoundaryState(snapshot, SensorScenarios.Player);
        var past = Simulation.Create(world, SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(past, boundarySec - track.LightDelaySec);
        var enemyThen = SensorScenarios.SnapshotShip(past.Snapshot(), SensorScenarios.Enemy)
            .State.Motion.PositionM;

        var delta = enemyThen - player.PositionM;
        Assert.True(
            Math.Abs(SensorScenarios.AngleDelta(track.BearingRad, Math.Atan2(delta.Y, delta.X))) < 1e-6,
            "Пеленг трека должен указывать на положение цели в момент, когда свет покинул её.");

        // Пассивный канал дальности не даёт; на 1 а.е. работает пеленг и возраст.
        Assert.Null(track.RangeM);
        Assert.Equal(TrackSource.PassiveEo, track.Source);
    }

    // T10: гистерезис и статусы tracked → coasted → stale → lost, stale через 2R/c + 60 с.
    [Fact]
    public void Contact_is_coasted_then_stale_then_lost() // T10
    {
        var (simulation, lineOfSight) = CreateContact(
            "t10",
            chordM: 690_000,
            ship: SensorScenarios.RadarOnlyShip(),
            timeLimitSec: 1200,
            radarActive: true);

        SandboxScenario.AdvanceThrough(simulation, 30);
        var track = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackStatus.Tracked, track.Status);
        Assert.NotNull(track.RangeM);
        Assert.InRange(track.RangeM!.Value, 689_000, 691_000);

        // Разворот носом: RCS 2 м² вместо 10 — отношение 2,9 порога, ниже порога потери 5.
        simulation.Submit(ShipOrders.Attitude(lineOfSight, side: SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 100);

        track = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackStatus.Coasted, track.Status);
        Assert.True(track.AgeSec < 2 * track.RangeM!.Value / LightSpeedMS + 60);

        var staleAfterSec = (2 * track.RangeM!.Value / LightSpeedMS) + 60;
        SandboxScenario.AdvanceThrough(simulation, track.LastUpdateSec + staleAfterSec + 2);

        track = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackStatus.Stale, track.Status);
        Assert.True(track.AgeSec > staleAfterSec);
        Assert.NotNull(track.Ellipse);

        SandboxScenario.AdvanceThrough(simulation, track.LastUpdateSec + staleAfterSec + 60 + 5);

        Assert.Empty(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Contains(simulation.DrainEvents(), item => item.Kind == SimEventKind.TrackLost);
    }

    // T10: трек, заведённый при отношении выше 10, переживает просадку до 5–10.
    [Fact]
    public void Existing_track_survives_between_detection_and_loss_thresholds() // T10
    {
        var (simulation, lineOfSight) = CreateContact(
            "t10-hysteresis",
            chordM: 500_000,
            ship: SensorScenarios.RadarOnlyShip(),
            timeLimitSec: 900,
            radarActive: true);

        SandboxScenario.AdvanceThrough(simulation, 30);
        Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);

        simulation.Submit(ShipOrders.Attitude(lineOfSight, side: SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 300);

        var track = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackStatus.Tracked, track.Status);
        Assert.Equal(TrackSource.Radar, track.Source);
        Assert.InRange(track.RangeM!.Value, 499_000, 501_000);
    }

    // Эллипс растёт без обновлений и сужается от нового измерения.
    [Fact]
    public void Uncertainty_ellipse_grows_while_coasting_and_shrinks_on_a_new_measurement()
    {
        var (simulation, lineOfSight) = CreateContact(
            "ellipse",
            chordM: 690_000,
            ship: SensorScenarios.RadarOnlyShip(),
            timeLimitSec: 900,
            radarActive: true);

        SandboxScenario.AdvanceThrough(simulation, 30);
        var fresh = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.NotNull(fresh.Ellipse);

        simulation.Submit(ShipOrders.Attitude(lineOfSight, side: SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 85);
        var coasted = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackStatus.Coasted, coasted.Status);

        SandboxScenario.AdvanceThrough(simulation, 100);
        var older = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.True(
            older.Ellipse!.Value.SemiMajorM > coasted.Ellipse!.Value.SemiMajorM,
            "Без обновлений эллипс должен расти.");

        // Возврат бортом: радар снова видит цель, эллипс сужается свежим измерением.
        simulation.Submit(ShipOrders.Attitude(lineOfSight + (Math.PI / 2), side: SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 220);

        var refreshed = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackStatus.Tracked, refreshed.Status);
        Assert.True(
            refreshed.Ellipse!.Value.SemiMajorM < older.Ellipse!.Value.SemiMajorM,
            "Новое измерение должно сузить эллипс.");
    }

    // Шумовая помеха сокращает дальность радара, а глушащий слепнет сам.
    [Fact]
    public void Noise_jamming_kills_radar_detection_and_deafens_the_jammer()
    {
        var (clear, _) = CreateContact(
            "noise-clear",
            chordM: 690_000,
            ship: SensorScenarios.RadarOnlyShip(),
            timeLimitSec: 300,
            radarActive: true);
        SandboxScenario.AdvanceThrough(clear, 60);
        Assert.Single(clear.Observe(SensorScenarios.Player).Sensors.Tracks);

        var (jammed, _) = CreateContact(
            "noise-jammed",
            chordM: 690_000,
            ship: SensorScenarios.RadarOnlyShip(),
            timeLimitSec: 300,
            radarActive: true);
        jammed.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Enemy));
        jammed.Submit(ShipOrders.Ecm(EcmMode.Noise, SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(jammed, 60);
        Assert.Empty(jammed.Observe(SensorScenarios.Player).Sensors.Tracks);

        // «Пока глушишь, свой приём забит»: радар постановщика не видит ничего.
        var (selfDeaf, _) = CreateContact(
            "noise-self",
            chordM: 690_000,
            ship: SensorScenarios.RadarOnlyShip(),
            timeLimitSec: 300,
            radarActive: false);
        selfDeaf.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Enemy));
        selfDeaf.Submit(ShipOrders.Ecm(EcmMode.Noise, SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(selfDeaf, 60);
        Assert.Empty(selfDeaf.Observe(SensorScenarios.Enemy).Sensors.Tracks);
    }

    // Без радара шумовая помеха оставляет только пассивный пеленг: дальности нет.
    [Fact]
    public void Noise_jamming_leaves_only_a_passive_bearing()
    {
        var (simulation, _) = CreateContact("noise-passive", 300_000, ship: null, timeLimitSec: 300);
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Enemy));
        simulation.Submit(ShipOrders.Ecm(EcmMode.Noise, SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 60);

        var track = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackSource.PassiveEo, track.Source);
        Assert.Null(track.RangeM);
    }

    // T23: тепловая ловушка — объект мира с массой и сроком жизни, без двигателя.
    [Fact]
    public void Thermal_decoy_is_a_world_object_that_is_seen_identified_and_burns_out() // T23
    {
        var (simulation, _) = CreateContact("decoy", 300_000, ship: null, timeLimitSec: 600);
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(simulation, 20);

        var massBeforeKg = SnapshotShip(simulation, SensorScenarios.Enemy).Performance.WetMassKg;
        var countBefore = SnapshotShip(simulation, SensorScenarios.Enemy).State.DecoyCount;

        simulation.Submit(ShipOrders.Decoys(SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 22);

        var launched = simulation.Snapshot();
        var decoy = Assert.Single(launched.Decoys);
        var enemyShip = SnapshotShip(simulation, SensorScenarios.Enemy);
        Assert.Equal(5, decoy.MassKg, 3);
        Assert.Equal(countBefore - 1, enemyShip.State.DecoyCount);
        Assert.Equal(massBeforeKg - 5, enemyShip.Performance.WetMassKg, 3);
        Assert.Equal("thermal", decoy.Type);

        // Приманка не маневрирует: удельная энергия относительно Земли сохраняется.
        var earth = launched.Bodies.Single(body => body.Id == "earth");
        var energyAtLaunch = SpecificEnergy(decoy, earth);
        SandboxScenario.AdvanceThrough(simulation, 35);
        var later = Assert.Single(simulation.Snapshot().Decoys);
        var earthLater = simulation.Snapshot().Bodies.Single(body => body.Id == "earth");
        var energyLater = SpecificEnergy(later, earthLater);
        Assert.True(
            Math.Abs(energyLater - energyAtLaunch) <= 1_000,
            $"Энергия приманки изменилась на {energyLater - energyAtLaunch:0.###} Дж/кг: " +
            $"v1={(decoy.VelocityMS - earth.VelocityMS).Length:0.###}, r1={(decoy.PositionM - earth.PositionM).Length:0.###}, " +
            $"v2={(later.VelocityMS - earthLater.VelocityMS).Length:0.###}, r2={(later.PositionM - earthLater.PositionM).Length:0.###}");

        // Трек на приманке отличается от трека на корабле классом: она разрешается и мала.
        var picture = simulation.Observe(SensorScenarios.Player).Sensors.Tracks;
        var decoyTrack = Assert.Single(picture, track => track.Kind == TrackKind.Decoy);
        var shipTrack = Assert.Single(picture, track => track.Kind == TrackKind.Ship);
        Assert.NotNull(decoyTrack.RangeM);
        Assert.InRange(decoyTrack.RangeM!.Value, 299_000, 301_000);
        Assert.NotEqual(decoyTrack.Id, shipTrack.Id);

        // Срок жизни: приманка исчезает из мира, её трек переходит в экстраполяцию.
        SandboxScenario.AdvanceThrough(simulation, 45);
        Assert.Empty(simulation.Snapshot().Decoys);
        Assert.Contains(simulation.DrainEvents(), item => item.Kind == SimEventKind.DecoyExpired);

        var coastingTrack = Assert.Single(
            simulation.Observe(SensorScenarios.Player).Sensors.Tracks,
            track => track.Kind == TrackKind.Decoy);
        Assert.Equal(TrackStatus.Coasted, coastingTrack.Status);

        SandboxScenario.AdvanceThrough(simulation, 200);
        Assert.DoesNotContain(
            simulation.Observe(SensorScenarios.Player).Sensors.Tracks,
            track => track.Kind == TrackKind.Decoy);
        Assert.Contains(
            simulation.Observe(SensorScenarios.Player).Sensors.Tracks,
            track => track.Kind == TrackKind.Ship);
    }

    // T24: поддельная отметка без объекта, на пеленге постановщика, гаснет с выключением
    // помехи или своего радара и не портит настоящий трек.
    [Fact]
    public void Deception_adds_false_tracks_that_vanish_when_ecm_or_own_radar_turns_off() // T24
    {
        var (simulation, _) = CreateContact("deceive", 300_000, ship: null, timeLimitSec: 900);
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        simulation.Submit(ShipOrders.Ecm(EcmMode.Deceive, SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 5);

        var snapshot = simulation.Snapshot();
        var modelTracks = snapshot.Sensors[0].Tracks;
        var real = Assert.Single(modelTracks, track => !track.IsFalse);
        var fakes = modelTracks.Where(track => track.IsFalse).ToArray();
        Assert.Equal(2, fakes.Length);
        Assert.Empty(snapshot.Decoys);

        Assert.NotNull(real.RangeM);
        Assert.InRange(real.RangeM!.Value, 299_000, 301_000);

        foreach (var fake in fakes)
        {
            Assert.Equal(real.BearingRad, fake.BearingRad, 12);
            Assert.NotNull(fake.RangeM);
            Assert.True(fake.RangeM!.Value > real.RangeM!.Value, "Поддельная дальность сдвинута.");
            Assert.Equal(TrackSource.Radar, fake.Source);
        }

        // В картине стороны признак ложности скрыт: игрок видит обычные отметки.
        var visible = simulation.Observe(SensorScenarios.Player).Sensors.Tracks;
        Assert.Equal(3, visible.Count);
        Assert.All(visible, track => Assert.False(track.IsFalse));

        // Поддельные отметки не становятся настоящими и не получают тепловых состояний.
        SandboxScenario.AdvanceThrough(simulation, 100);
        var aged = simulation.Snapshot().Sensors[0].Tracks.Where(track => track.IsFalse).ToArray();
        Assert.Equal(2, aged.Length);
        Assert.All(aged, track =>
        {
            Assert.NotEqual(TrackClass.Silhouette, track.Class);
            Assert.Equal(TrackStateFlags.None, track.StateFlags);
        });
        Assert.Contains(
            simulation.Snapshot().Sensors[0].Tracks,
            track => !track.IsFalse && track.Kind == TrackKind.Ship);

        // Обманная помеха выключена — отметки гаснут сразу.
        simulation.Submit(ShipOrders.Ecm(EcmMode.Off, SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 110);
        Assert.DoesNotContain(simulation.Snapshot().Sensors[0].Tracks, track => track.IsFalse);
        Assert.Contains(simulation.Snapshot().Sensors[0].Tracks, track => !track.IsFalse);

        // Помеха снова включена, но свой радар выключен — повторять нечего, отметок нет.
        simulation.Submit(ShipOrders.Ecm(EcmMode.Deceive, SensorScenarios.Enemy));
        simulation.Submit(ShipOrders.Radar(active: false, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(simulation, 130);
        Assert.DoesNotContain(simulation.Snapshot().Sensors[0].Tracks, track => track.IsFalse);
        var passive = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackSource.PassiveEo, passive.Source);
    }

    [Fact]
    public void Ecm_order_requires_a_sensor_and_a_known_mode()
    {
        var (simulation, _) = CreateContact("ecm-validation", 300_000, ship: null);
        simulation.Submit(new Order
        {
            Kind = OrderKind.Ecm,
            Side = SensorScenarios.Player,
            Arguments = new System.Text.Json.Nodes.JsonObject { ["mode"] = "sometimes" },
        });

        var rejection = Assert.Single(simulation.DrainEvents(), item => item.Kind == SimEventKind.OrderRejected);
        Assert.Contains("режим помехи", rejection.Message ?? string.Empty, StringComparison.Ordinal);

        var (withoutSensor, _) = CreateContact(
            "ecm-no-sensor",
            300_000,
            ship: SensorScenarios.ShipWithoutSensor());
        withoutSensor.Submit(ShipOrders.Ecm(EcmMode.Noise, SensorScenarios.Player));
        var noSensor = Assert.Single(
            withoutSensor.DrainEvents(),
            item => item.Kind == SimEventKind.OrderRejected);
        Assert.Contains("сенсорного модуля", noSensor.Message ?? string.Empty, StringComparison.Ordinal);

        // Шумовая помеха ставится передатчиком радара: без радара приказ отклоняется.
        var (withoutRadar, _) = CreateContact("ecm-noise-no-radar", 300_000, ship: null);
        withoutRadar.Submit(ShipOrders.Ecm(EcmMode.Noise, SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(withoutRadar, 1);
        var noRadar = Assert.Single(
            withoutRadar.DrainEvents(),
            item => item.Kind == SimEventKind.OrderRejected);
        Assert.Contains("включите радар", noRadar.Message ?? string.Empty, StringComparison.Ordinal);

        // Выключение радара гасит шумовую помеху: передатчик больше не работает.
        var (cancel, _) = CreateContact("ecm-noise-cancel", 300_000, ship: null);
        cancel.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        cancel.Submit(ShipOrders.Ecm(EcmMode.Noise, SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(cancel, 1);
        Assert.Equal(EcmMode.Noise, cancel.Observe(SensorScenarios.Player).Sensors.EcmMode);

        cancel.Submit(ShipOrders.Radar(active: false, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(cancel, 2);
        Assert.Equal(EcmMode.Off, cancel.Observe(SensorScenarios.Player).Sensors.EcmMode);
    }

    [Fact]
    public void Decoys_order_requires_a_launcher_and_is_spent_one_at_a_time()
    {
        var (withoutLauncher, _) = CreateContact(
            "decoys-no-launcher",
            300_000,
            ship: SensorScenarios.ShipWithoutSensor());
        withoutLauncher.Submit(ShipOrders.Decoys(SensorScenarios.Player));
        var rejection = Assert.Single(
            withoutLauncher.DrainEvents(),
            item => item.Kind == SimEventKind.OrderRejected);
        Assert.Contains("отстрельщика", rejection.Message ?? string.Empty, StringComparison.Ordinal);

        var (simulation, _) = CreateContact("decoys-spent", 300_000, ship: null, timeLimitSec: 60);
        for (var index = 0; index < 9; index++)
        {
            simulation.Submit(ShipOrders.Decoys(SensorScenarios.Player));
        }

        SandboxScenario.AdvanceThrough(simulation, 1);

        Assert.Equal(0, SnapshotShip(simulation, SensorScenarios.Player).State.DecoyCount);
        Assert.Equal(8, simulation.Snapshot().Decoys.Count);
        Assert.Contains(
            simulation.DrainEvents(),
            item => item.Kind == SimEventKind.OrderRejected && (item.Message ?? string.Empty).Contains("кончились", StringComparison.Ordinal));
    }

    [Fact]
    public void Contact_lowers_the_warp_ceiling()
    {
        var (simulation, _) = CreateContact("warp-contact", 300_000, ship: null, timeLimitSec: 300);
        SandboxScenario.AdvanceThrough(simulation, 5);

        var status = simulation.WarpStatus(SensorScenarios.Player);
        Assert.Equal(WarpCeilingReason.Contact, status.Reason);
        Assert.Equal(1_000, status.Ceiling);
        Assert.Contains("контакт", status.ReasonText, StringComparison.Ordinal);
    }

    [Fact]
    public void Observation_has_no_truth_objects_or_flags()
    {
        // Структурная защита: у картины стороны нет ни приманок, ни буфера истины,
        // а признак ложности в ней всегда false (см. T24).
        Assert.Null(typeof(Observation).GetProperty("Decoys"));
        Assert.Null(typeof(Observation).GetProperty("History"));
        Assert.Null(typeof(Observation).GetProperty("Probe"));
    }

    [Fact]
    public void Console_prints_light_delay_track_status_decoys_and_contact_loss()
    {
        var scenarioPath = Path.Combine(
            SandboxScenario.ContentRoot,
            "scenarios",
            "detection-approach.json");

        var withDecoy = CliHarness.Run(
            scenarioPath,
            "--radar", "active",
            "--decoys",
            "--checkpoint", "10",
            "--checkpoint", "30",
            "--until", "300");

        Assert.Equal(CliRunner.ExitOk, withDecoy.ExitCode);
        Assert.Equal(string.Empty, withDecoy.Error);
        Assert.Contains("Приманка 1000", withDecoy.Output, StringComparison.Ordinal);
        Assert.Contains("задержка света", withDecoy.Output, StringComparison.Ordinal);
        Assert.Contains("статус coasted", withDecoy.Output, StringComparison.Ordinal);
        Assert.Contains("decoy_expired", withDecoy.Output, StringComparison.Ordinal);
        Assert.Contains("track_lost", withDecoy.Output, StringComparison.Ordinal);

        var withNoise = CliHarness.Run(
            scenarioPath,
            "--radar", "active",
            "--ecm", "noise",
            "--checkpoint", "4800",
            "--until", "5000");

        Assert.Equal(CliRunner.ExitOk, withNoise.ExitCode);
        Assert.Contains("помеха шумовая", withNoise.Output, StringComparison.Ordinal);
        Assert.Contains("дальности нет", withNoise.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_ecm_mode_is_a_usage_error()
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--ecm", "sometimes");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("--ecm", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Decoy_and_ecm_run_is_repeatable()
    {
        var first = RunWithEcmAndDecoy();
        var second = RunWithEcmAndDecoy();

        Assert.Equal(first.StateHash, second.StateHash);
        Assert.Equal(first.EventCount, second.EventCount);
        Assert.Equal(
            first.Timeline.Select(item => $"{item.GameTimeSec:R}:{item.KindName}:{item.Message}"),
            second.Timeline.Select(item => $"{item.GameTimeSec:R}:{item.KindName}:{item.Message}"));
    }

    private static BattleReport RunWithEcmAndDecoy()
    {
        var (simulation, _) = CreateContact("repeatable", 300_000, ship: null, timeLimitSec: 120);
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        simulation.Submit(ShipOrders.Ecm(EcmMode.Deceive, SensorScenarios.Enemy));
        simulation.Submit(ShipOrders.Decoys(SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(simulation, 60);
        return simulation.Report();
    }

    /// <summary>Две стороны на одной круговой орбите вокруг Земли на заданном расстоянии по хорде.</summary>
    private static (Simulation Simulation, double LineOfSightRad) CreateContact(
        string scenarioId,
        double chordM,
        ShipDefinition? ship,
        double timeLimitSec = 3600,
        bool radarActive = false)
    {
        var meanAnomaly = SensorScenarios.MeanAnomalyForChord(GeoRadiusM, chordM);
        var lineOfSight = SensorScenarios.LineOfSightFromAheadShip(meanAnomaly);

        var world = SensorScenarios.TwoShips(
            scenarioId,
            SensorScenarios.Orbit("earth", GeoRadiusM, 0, 0, 0),
            SensorScenarios.Orbit("earth", GeoRadiusM, 0, 0, meanAnomaly, lineOfSight + (Math.PI / 2)),
            timeLimitSec,
            ship);

        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        if (radarActive)
        {
            simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        }

        return (simulation, lineOfSight);
    }

    private static ShipSnapshot SnapshotShip(Simulation simulation, SideId side) =>
        simulation.Snapshot().Ships.Single(ship => ship.State.Side == side);

    /// <summary>Удельная энергия приманки относительно тела: <c>v²/2 − μ/r</c>, Дж/кг.</summary>
    private static double SpecificEnergy(DecoySnapshot decoy, BodySnapshot body)
    {
        var position = decoy.PositionM - body.PositionM;
        var velocity = decoy.VelocityMS - body.VelocityMS;
        var mu = GravitationalConstant * body.MassKg;
        return (velocity.LengthSquared / 2) - (mu / position.Length);
    }
}
