using System.Text.Json.Nodes;
using KosmoBoy.Cli;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Сенсоры и треки: три канала по формулам тикета 05, сигнатура по ракурсу, лестница
/// идентификации по накопленным уликам и «включённый радар выдаёт себя». Проверки идут
/// через фасад: снимок мира как истина для сверки, картина стороны как то, что видит игрок.
/// </summary>
public sealed class SensorTests
{
    /// <summary>Радиус околоземной орбиты для геометрии на постоянной дистанции, м.</summary>
    private const double GeoRadiusM = 42_000_000;

    private const double AuM = 149_597_870_700;

    // T09: радар видит цель на дальности из уравнения радиолокации (≈700 км при τ = 1 с)
    // и даёт дальность и радиальную скорость. 690 км — внутри формулы, 730 км — снаружи.
    // Сенсор только радарный: иначе пассивный канал завёл бы трек и радар мог бы обновлять
    // его дальность по гистерезису — это отдельная проверка ниже.
    [Theory]
    [InlineData(690_000, true)]
    [InlineData(730_000, false)]
    public void Radar_sees_at_the_formula_range_and_gives_range_and_radial_velocity(
        double chordM,
        bool radarSees)
    {
        var simulation = CreateSameOrbitContact("radar", chordM, SensorScenarios.RadarOnlyShip());
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(simulation, 30);

        var tracks = simulation.Observe(SensorScenarios.Player).Sensors.Tracks;

        if (radarSees)
        {
            var track = Assert.Single(tracks);
            Assert.Equal(TrackSource.Radar, track.Source);
            Assert.NotNull(track.RangeM);
            Assert.InRange(track.RangeM!.Value, chordM - 1_000, chordM + 1_000);
            Assert.NotNull(track.RangeSigmaM);
            Assert.InRange(track.RangeSigmaM!.Value, 0.01, 100);
            Assert.NotNull(track.RadialVelocityMS);
            Assert.InRange(track.RadialVelocityMS!.Value, -1, 1);
        }
        else
        {
            Assert.Empty(tracks);
        }
    }

    // T09 и T10: радар не заводит трек ниже порога обнаружения, но уже заведённый трек
    // продолжает получать от него дальность, пока отношение не упало ниже порога потери.
    [Theory]
    [InlineData(730_000, true)]
    [InlineData(900_000, false)]
    public void Existing_track_keeps_radar_range_between_detection_and_loss(double chordM, bool hasRadarRange)
    {
        var simulation = CreateSameOrbitContact("hysteresis", chordM);
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(simulation, 30);

        var track = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        if (hasRadarRange)
        {
            Assert.Equal(TrackSource.Radar, track.Source);
            Assert.InRange(track.RangeM!.Value, chordM - 1_000, chordM + 1_000);
        }
        else
        {
            Assert.Equal(TrackSource.PassiveEo, track.Source);
            Assert.Null(track.RangeM);
        }
    }

    // T09, второе накопление: τ = 100 с даёт дальность в 100^(1/4) ≈ 3,16 раза больше.
    [Theory]
    [InlineData(2_100_000, true)]
    [InlineData(2_320_000, false)]
    public void Long_accumulation_radar_sees_farther(double chordM, bool radarSees)
    {
        var simulation = CreateSameOrbitContact(
            "radar-long",
            chordM,
            SensorScenarios.RadarOnlyLongShip());
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(simulation, 30);

        var tracks = simulation.Observe(SensorScenarios.Player).Sensors.Tracks;

        if (radarSees)
        {
            var track = Assert.Single(tracks);
            Assert.Equal(TrackSource.Radar, track.Source);
            Assert.NotNull(track.RangeM);
            Assert.InRange(track.RangeM!.Value, chordM - 5_000, chordM + 5_000);
        }
        else
        {
            Assert.Empty(tracks);
        }
    }

    /// <summary>Квант сенсоров ограничивает шаг мира у контакта: 0,25 с в ближнем бою.</summary>
    [Fact]
    public void Sensor_quantum_caps_the_step_near_contact()
    {
        var simulation = CreateSameOrbitContact("quantum", 690_000);

        Assert.Equal(0.25, simulation.Snapshot().StepSec, 6);
    }

    // Сигнатура зависит от ракурса: нос (2 м²) не виден радаром на 650 км, борт (10 м²) — виден.
    [Fact]
    public void Signature_depends_on_aspect_so_radar_sees_the_side_but_not_the_nose()
    {
        const double chordM = 650_000;
        var meanAnomaly = SensorScenarios.MeanAnomalyForChord(GeoRadiusM, chordM);
        var lineOfSight = SensorScenarios.LineOfSightFromAheadShip(meanAnomaly);

        var world = SensorScenarios.TwoShips(
            "aspect",
            SensorScenarios.Orbit("earth", GeoRadiusM, 0, 0, 0),
            SensorScenarios.Orbit("earth", GeoRadiusM, 0, 0, meanAnomaly, lineOfSight));

        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(simulation, 10);

        var noseOn = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackSource.PassiveEo, noseOn.Source);
        Assert.Null(noseOn.RangeM);

        // Разворот корпуса на борт: сигнатура меняется, радар начинает видеть дальность.
        simulation.Submit(ShipOrders.Attitude(lineOfSight + (Math.PI / 2), side: SensorScenarios.Enemy));
        SandboxScenario.AdvanceThrough(simulation, 300);

        var sideOn = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackSource.Radar, sideOn.Source);
        Assert.NotNull(sideOn.RangeM);
        Assert.InRange(sideOn.RangeM!.Value, chordM - 2_000, chordM + 2_000);
    }

    // Пассивный канал видит радиаторы на дальности из фотометрии: 0,3 а.е. видно, 0,5 а.е. — нет.
    [Theory]
    [InlineData(0.3, true)]
    [InlineData(0.5, false)]
    public void Passive_channel_sees_radiators_at_the_formula_range(double chordAu, bool sees)
    {
        var simulation = CreateHeliocentricContact("radiators", chordAu * AuM);
        SandboxScenario.AdvanceThrough(simulation, 300);

        var tracks = simulation.Observe(SensorScenarios.Player).Sensors.Tracks;
        if (sees)
        {
            var track = Assert.Single(tracks);
            Assert.Equal(TrackSource.PassiveEo, track.Source);
            Assert.Equal(TrackSourceType.Radiator, track.SourceType);
            Assert.Null(track.RangeM);
        }
        else
        {
            Assert.Empty(tracks);
        }
    }

    // Факел виден через всю систему: на 1 а.е. дрейфующий корабль не виден, а горящий — виден.
    // Свет факела идёт 499 с, поэтому первое обнаружение приходит только после начала прожига.
    [Fact]
    public void Passive_channel_sees_a_plume_at_an_astronomical_distance()
    {
        var world = HeliocentricContactWorld("plume", AuM);

        var quiet = Simulation.Create(world, SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(quiet, 300);
        Assert.Empty(quiet.Observe(SensorScenarios.Player).Sensors.Tracks);

        var burning = Simulation.Create(world, SandboxScenario.Seed);
        burning.Submit(ShipOrders.Burn(500, side: SensorScenarios.Enemy));
        var result = burning.AdvanceTo(3000);

        Assert.Equal(AdvanceStop.Detection, result.Reason);

        // Первое измерение только заводит контакт: тип источника и состояние требуют улик.
        SandboxScenario.AdvanceThrough(burning, result.ReachedGameTimeSec + 100);

        var track = Assert.Single(burning.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackSource.PassiveEo, track.Source);
        Assert.Equal(TrackSourceType.Plume, track.SourceType);
        Assert.Null(track.RangeM);
        Assert.True(track.StateFlags.HasFlag(TrackStateFlags.Burning), "Факел должен распознаваться как горящий двигатель.");
        Assert.False(
            track.StateFlags.HasFlag(TrackStateFlags.RadiatorsHot),
            "Радиаторы на 1 а.е. ниже порога: трек не должен их различать.");
    }

    // Лестница идентификации: засветка → тип источника → класс идёт по накопленным уликам.
    [Fact]
    public void Identification_ladder_grows_with_accumulated_evidence()
    {
        var simulation = CreateHeliocentricContact("ladder", 0.3 * AuM);
        Assert.Empty(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);

        SandboxScenario.AdvanceThrough(simulation, 100);
        var early = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackClass.Unknown, early.Class);
        Assert.InRange(early.Confidence, 0, 0.5);
        Assert.Equal(TrackSource.PassiveEo, early.Source);
        Assert.Null(early.SourceType);

        SandboxScenario.AdvanceThrough(simulation, 300);
        var middle = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackClass.Source, middle.Class);
        Assert.Equal(TrackSourceType.Radiator, middle.SourceType);
        Assert.True(middle.Confidence > early.Confidence, "Уверенность должна расти с уликами.");

        SandboxScenario.AdvanceThrough(simulation, 1000);
        var known = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.Equal(TrackClass.Ship, known.Class);
        Assert.Equal(1, known.Confidence, 6);

        SandboxScenario.AdvanceThrough(simulation, 2000);
        var state_ = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
        Assert.True(state_.StateFlags.HasFlag(TrackStateFlags.RadiatorsHot));
    }

    // Включённый радар выдаёт себя пассивному приёмнику противника; молчащий — нет.
    // Свет от включения радара идёт до противника 499 с, поэтому проверка идёт после этого.
    [Fact]
    public void Active_radar_reveals_itself_to_the_enemy_receiver()
    {
        var world = HeliocentricContactWorld("rwr", AuM);

        var silent = Simulation.Create(world, SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(silent, 1200);
        Assert.Empty(silent.Observe(SensorScenarios.Enemy).Sensors.Tracks);
        Assert.False(silent.Observe(SensorScenarios.Player).Sensors.RadarActive);

        var active = Simulation.Create(world, SandboxScenario.Seed);
        active.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(active, 1200);

        Assert.True(active.Observe(SensorScenarios.Player).Sensors.RadarActive);
        Assert.Empty(active.Observe(SensorScenarios.Player).Sensors.Tracks);

        var track = Assert.Single(active.Observe(SensorScenarios.Enemy).Sensors.Tracks);
        Assert.Equal(TrackSource.Rwr, track.Source);
        Assert.Equal(TrackSourceType.Emitter, track.SourceType);
        Assert.Null(track.RangeM);
        Assert.True(track.StateFlags.HasFlag(TrackStateFlags.RadarActive));
    }

    /// <summary>Появление трека — событие: продвижение времени останавливается с причиной «обнаружение».</summary>
    [Fact]
    public void First_detection_stops_the_advance()
    {
        var simulation = CreateHeliocentricContact("detection-stop", 0.3 * AuM);

        var result = simulation.AdvanceTo(300);

        Assert.Equal(AdvanceStop.Detection, result.Reason);
        Assert.InRange(result.ReachedGameTimeSec, 1, 299);
        Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);
    }

    /// <summary>Трек сверяется с истиной по снимку мира: пеленг, дальность, радиальная скорость, возраст.</summary>
    [Fact]
    public void Track_matches_the_true_geometry_and_carries_age_source_and_class()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("detection-approach"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        SandboxScenario.AdvanceThrough(simulation, 4800);

        var snapshot = simulation.Snapshot();
        var player = SensorScenarios.BoundaryState(snapshot, SensorScenarios.Player);
        var enemy = SensorScenarios.BoundaryState(snapshot, SensorScenarios.Enemy);

        var track = Assert.Single(simulation.Observe(SensorScenarios.Player).Sensors.Tracks);

        // Трек указывает туда, где цель была в момент, когда свет покинул её: положение
        // на 4800 с отстоит от истинного на скорость, умноженную на задержку света.
        var retarded = enemy.PositionM - (enemy.VelocityMS * track.LightDelaySec);
        var delta = retarded - player.PositionM;
        var rangeM = delta.Length;
        var bearingRad = Math.Atan2(delta.Y, delta.X);
        var radialVelocityMS = delta.Dot(enemy.VelocityMS - player.VelocityMS) / rangeM;

        Assert.Equal(TrackSource.Radar, track.Source);
        Assert.Equal(TrackSourceType.Radiator, track.SourceType);
        Assert.NotNull(track.RangeM);
        Assert.InRange(track.RangeM!.Value, rangeM - 1, rangeM + 1);
        Assert.True(
            Math.Abs(SensorScenarios.AngleDelta(track.BearingRad, bearingRad)) < 1e-9,
            $"Пеленг трека {track.BearingRad:0.########} не совпал с истинным {bearingRad:0.########}.");
        Assert.True(track.BearingSigmaRad > 0);
        Assert.NotNull(track.RadialVelocityMS);
        Assert.InRange(track.RadialVelocityMS!.Value, radialVelocityMS - 0.01, radialVelocityMS + 0.01);
        Assert.InRange(track.Confidence, 0, 1);
        Assert.NotEqual(TrackClass.Unknown, track.Class);
        Assert.Equal(TrackStatus.Tracked, track.Status);
        Assert.Equal(track.LastUpdateSec + track.AgeSec, snapshot.GameTimeSec, 9);
        Assert.True(track.AgeSec >= 0);
        Assert.Equal(SensorScenarios.Player, track.Side);
        Assert.InRange(track.LightDelaySec, 0, 0.01);
    }

    /// <summary>У корабля без сенсорного модуля картины нет, а приказ сенсоров отклоняется.</summary>
    [Fact]
    public void Ship_without_a_sensor_module_sees_nothing_and_cannot_order_sensors()
    {
        var ship = SensorScenarios.ShipWithoutSensor();
        var chordM = 100_000;
        var meanAnomaly = SensorScenarios.MeanAnomalyForChord(GeoRadiusM, chordM);
        var world = SensorScenarios.TwoShips(
            "no-sensor",
            SensorScenarios.Orbit("earth", GeoRadiusM, 0, 0, 0),
            SensorScenarios.Orbit("earth", GeoRadiusM, 0, 0, meanAnomaly),
            ship: ship);

        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(simulation, 30);

        var picture = simulation.Observe(SensorScenarios.Player).Sensors;
        Assert.False(picture.HasSensorModule);
        Assert.Empty(picture.Tracks);

        simulation.Submit(ShipOrders.Radar(active: true, side: SensorScenarios.Player));
        var rejection = Assert.Single(
            simulation.DrainEvents(),
            simEvent => simEvent.Kind == SimEventKind.OrderRejected);
        Assert.Contains("сенсорного модуля", rejection.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Console_prints_the_sensor_picture_of_the_approach()
    {
        var scenarioPath = Path.Combine(SandboxScenario.ContentRoot, "scenarios", "detection-approach.json");

        var result = CliHarness.Run(
            scenarioPath,
            "--radar", "active",
            "--checkpoint", "4800",
            "--until", "5000");

        Assert.Equal(CliRunner.ExitOk, result.ExitCode);
        Assert.Equal(string.Empty, result.Error);
        Assert.Contains("Сенсоры player: радар включён", result.Output, StringComparison.Ordinal);
        Assert.Contains("Сенсоры enemy: радар молчит", result.Output, StringComparison.Ordinal);
        Assert.Contains("Трек 1", result.Output, StringComparison.Ordinal);
        Assert.Contains("источник radar", result.Output, StringComparison.Ordinal);
        Assert.Contains("источник passive_eo", result.Output, StringComparison.Ordinal);
        Assert.Contains("радиальная скорость", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_radar_mode_is_a_usage_error()
    {
        var result = CliHarness.Run(SandboxScenario.FilePath, "--radar", "sometimes");

        Assert.Equal(CliRunner.ExitUsage, result.ExitCode);
        Assert.Contains("--radar", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Sensor_tracking_without_decoy_clues_uses_defaults()
    {
        // Старый файл сенсора без новых полей обязан читаться: они необязательные.
        var sensor = ModuleDefinition.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sensor-long.json")));

        Assert.NotNull(sensor.Tracking);
        Assert.Null(sensor.Tracking!.DecoyEvidence);
        Assert.Null(sensor.Tracking.DecoyLengthM);
        Assert.Equal(TrackingDefinition.DefaultDecoyEvidence, sensor.Tracking.DecoyEvidenceThreshold);
        Assert.Equal(TrackingDefinition.DefaultDecoyLengthM, sensor.Tracking.DecoyLengthThreshold);
    }

    [Fact]
    public void Sensor_module_without_channels_is_rejected()
    {
        var exception = Assert.Throws<ContentFormatException>(() => ModuleDefinition.Parse(
            """
            {
              "format_version": 1,
              "id": "bad-sensor",
              "name": "Плохой сенсор",
              "kind": "sensor",
              "dry_mass_kg": 10
            }
            """));

        Assert.Contains("channels", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Sensor_with_non_monotonic_evidence_thresholds_is_rejected()
    {
        var json = File.ReadAllText(Path.Combine(SandboxScenario.ContentRoot, "modules", "sensor.json"));
        var sensor = JsonNode.Parse(json)!.AsObject();
        sensor["tracking"]!.AsObject()["source_evidence"] = 5000;

        var exception = Assert.Throws<ContentFormatException>(() => ModuleDefinition.Parse(sensor.ToJsonString()));

        Assert.Contains("source_evidence", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ship_signature_with_albedo_above_one_is_rejected()
    {
        var json = File.ReadAllText(Path.Combine(SandboxScenario.ContentRoot, "ships", "korvet.json"));
        var ship = JsonNode.Parse(json)!.AsObject();
        ship["signature"]!.AsObject()["albedo"]!.AsObject()["side"] = 2;

        var exception = Assert.Throws<ContentFormatException>(() => ShipDefinition.Parse(ship.ToJsonString()));

        Assert.Contains("albedo", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Две стороны на одной круговой орбите вокруг Земли на заданном расстоянии по хорде.</summary>
    private static Simulation CreateSameOrbitContact(string scenarioId, double chordM, ShipDefinition? ship = null)
    {
        var meanAnomaly = SensorScenarios.MeanAnomalyForChord(GeoRadiusM, chordM);
        var lineOfSight = SensorScenarios.LineOfSightFromAheadShip(meanAnomaly);

        var world = SensorScenarios.TwoShips(
            scenarioId,
            SensorScenarios.Orbit("earth", GeoRadiusM, 0, 0, 0),
            SensorScenarios.Orbit("earth", GeoRadiusM, 0, 0, meanAnomaly, lineOfSight + (Math.PI / 2)),
            ship: ship);

        return Simulation.Create(world, SandboxScenario.Seed);
    }

    /// <summary>Две стороны на одной гелиоцентрической орбите на заданном расстоянии по хорде.</summary>
    private static WorldDefinition HeliocentricContactWorld(string scenarioId, double chordM)
    {
        var meanAnomaly = SensorScenarios.MeanAnomalyForChord(AuM, chordM);
        var lineOfSight = SensorScenarios.LineOfSightFromAheadShip(meanAnomaly);

        return SensorScenarios.TwoShips(
            scenarioId,
            SensorScenarios.Orbit(null, AuM, 0, 0, 0),
            SensorScenarios.Orbit(null, AuM, 0, 0, meanAnomaly, lineOfSight + (Math.PI / 2)));
    }

    private static Simulation CreateHeliocentricContact(string scenarioId, double chordM) =>
        Simulation.Create(HeliocentricContactWorld(scenarioId, chordM), SandboxScenario.Seed);
}
