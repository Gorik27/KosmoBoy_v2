using System.Globalization;
using System.Text;
using KosmoBoy.Sim;

namespace KosmoBoy.Cli;

/// <summary>
/// Текст отчёта. Только инвариантная культура и «\n»: один и тот же прогон печатается
/// одинаково на любой машине, поэтому T21 сравнивает текст целиком.
/// </summary>
internal static class ReportText
{
    public static string Format(BattleReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var text = new StringBuilder();
        text.Append("KosmoBoy — отчёт о бое\n");
        text.Append("Сценарий: ").Append(report.ScenarioId).Append('\n');
        text.Append("Отпечаток сценария: ").Append(report.ScenarioFingerprint).Append('\n');
        text.Append("Карта: ").Append(report.SystemId)
            .Append(" (отпечаток ").Append(report.SystemFingerprint).Append(")\n");
        text.Append("Зерно: ").Append(report.Seed.ToString(CultureInfo.InvariantCulture)).Append('\n');
        text.Append("Игровое время: ").Append(Seconds(report.GameTimeSec)).Append(" с\n");
        text.Append("Состояние мира: ").Append(report.StateHash).Append('\n');
        text.Append("Событий: ").Append(report.EventCount.ToString(CultureInfo.InvariantCulture)).Append('\n');
        text.Append("Бой: ").Append(report.Ended ? "окончен" : "идёт").Append('\n');

        if (report.Timeline.Count > 0)
        {
            text.Append("События:\n");
            foreach (var simEvent in report.Timeline)
            {
                text.Append("  [").Append(Seconds(simEvent.GameTimeSec)).Append(" с] ").Append(simEvent.KindName);
                if (simEvent.Side is { } side)
                {
                    text.Append(" (").Append(side.Value).Append(')');
                }

                if (!string.IsNullOrEmpty(simEvent.Message))
                {
                    text.Append(": ").Append(simEvent.Message);
                }

                text.Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>Состояние мира на контрольный момент: то же, из чего считается отчёт, без журнала.</summary>
    public static string FormatCheckpoint(WorldSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return FormatState($"Контрольная точка {Seconds(snapshot.GameTimeSec)} с", snapshot);
    }

    /// <summary>Состояние мира в конце прогона: печатается, если последняя контрольная точка была раньше конца.</summary>
    public static string FormatFinalState(WorldSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        return FormatState($"Конечное состояние на {Seconds(snapshot.GameTimeSec)} с", snapshot);
    }

    private static string FormatState(string title, WorldSnapshot snapshot)
    {
        var text = new StringBuilder();
        text.Append(title).Append('\n');
        text.Append("  Состояние мира: ").Append(snapshot.StateHash).Append('\n');

        if (snapshot.Probe is { } probe)
        {
            text.Append("  Пробное тело: r = (")
                .Append(Seconds(probe.PositionM.X)).Append(", ")
                .Append(Seconds(probe.PositionM.Y)).Append(") м; v = (")
                .Append(Seconds(probe.VelocityMS.X)).Append(", ")
                .Append(Seconds(probe.VelocityMS.Y)).Append(") м/с\n");

            var nearest = NearestBody(snapshot, probe);
            if (nearest is { } body)
            {
                text.Append("  Ближайшее тело: ").Append(body.Id).Append(" — ")
                    .Append(Kilometers(body.PositionM.DistanceTo(probe.PositionM))).Append('\n');
            }
        }
        else if (snapshot.Ships.Count == 0)
        {
            text.Append("  Пробного тела нет: интегрировать нечего\n");
        }

        foreach (var ship in snapshot.Ships)
        {
            AppendShip(text, ship);
        }

        AppendDecoys(text, snapshot.Decoys);
        AppendSensors(text, snapshot.Sensors);

        text.Append("  Шаг: ").Append(Seconds(snapshot.StepSec)).Append(" с\n");
        return text.ToString();
    }

    /// <summary>
    /// Сенсорная картина стороны так, как её увидит игрок: режимы радара и помехи и треки
    /// с пеленгом, дальностью (может отсутствовать), их σ, классом, статусом, возрастом,
    /// задержкой света и эллипсом неопределённости.
    /// </summary>
    private static void AppendSensors(StringBuilder text, IReadOnlyList<SensorSnapshot> sensors)
    {
        foreach (var sensor in sensors)
        {
            text.Append("  Сенсоры ").Append(sensor.Side.Value).Append(": ");
            if (!sensor.HasSensorModule)
            {
                text.Append("сенсорного модуля нет, треков нет\n");
                continue;
            }

            text.Append("радар ").Append(sensor.RadarActive ? "включён" : "молчит")
                .Append(", помеха ").Append(EcmName(sensor.EcmMode))
                .Append(", треков: ").Append(sensor.Tracks.Count.ToString(CultureInfo.InvariantCulture))
                .Append('\n');

            foreach (var track in sensor.Tracks)
            {
                AppendTrack(text, track);
            }
        }
    }

    /// <summary>Приманки в мире: физические объекты со сроком жизни, а не отметки.</summary>
    private static void AppendDecoys(StringBuilder text, IReadOnlyList<DecoySnapshot> decoys)
    {
        if (decoys.Count == 0)
        {
            return;
        }

        text.Append("  Приманки: ").Append(decoys.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
        foreach (var decoy in decoys)
        {
            text.Append("    Приманка ").Append(decoy.Id.ToString(CultureInfo.InvariantCulture))
                .Append(": ").Append(decoy.Type)
                .Append(" (").Append(decoy.Side.Value).Append("), масса ").Append(Kilograms(decoy.MassKg))
                .Append(", живёт до ").Append(Seconds(decoy.ExpiresAtSec)).Append(" с, длина ")
                .Append(Meters(decoy.LengthM)).Append(", излучение ")
                .Append(Watts(decoy.RadiatedPowerW)).Append('\n');
        }
    }

    private static string EcmName(EcmMode mode) => mode switch
    {
        EcmMode.Noise => "шумовая",
        EcmMode.Deceive => "обманная",
        _ => "нет",
    };

    private static void AppendTrack(StringBuilder text, TrackSnapshot track)
    {
        text.Append("    Трек ").Append(track.Id.ToString(CultureInfo.InvariantCulture))
            .Append(": пеленг ").Append(Precise(track.BearingRad)).Append(" рад (σ ")
            .Append(SmallNumber(track.BearingSigmaRad)).Append(')');

        if (track.RangeM is { } rangeM)
        {
            text.Append(", дальность ").Append(Kilometers(rangeM));
            if (track.RangeSigmaM is { } rangeSigmaM)
            {
                text.Append(" (σ ").Append(Meters(rangeSigmaM)).Append(')');
            }
        }
        else
        {
            text.Append(", дальности нет");
        }

        if (track.RadialVelocityMS is { } radialVelocityMS)
        {
            text.Append(", радиальная скорость ").Append(Precise(radialVelocityMS)).Append(" м/с");
        }

        text.Append(", класс ").Append(track.ClassName)
            .Append(" (уверенность ").Append(track.Confidence.ToString("0.###", CultureInfo.InvariantCulture)).Append(')')
            .Append(", объект ").Append(track.KindName)
            .Append(", источник ").Append(track.SourceName);

        if (track.SourceTypeName is { } sourceType)
        {
            text.Append(", тип ").Append(sourceType);
        }

        if (track.StateName.Length > 0)
        {
            text.Append(", состояние ").Append(track.StateName);
        }

        text.Append(", статус ").Append(track.StatusName)
            .Append(", задержка света ").Append(Seconds(track.LightDelaySec)).Append(" с");

        if (track.Ellipse is { } ellipse)
        {
            text.Append(", эллипс ").Append(SmallNumber(ellipse.SemiMajorM)).Append("×")
                .Append(SmallNumber(ellipse.SemiMinorM)).Append(" м (")
                .Append(Precise(ellipse.AngleRad)).Append(" рад)");
        }

        if (track.IsFalse)
        {
            text.Append(", поддельная отметка");
        }

        text.Append(", возраст ").Append(Seconds(track.AgeSec)).Append(" с\n");
    }

    /// <summary>
    /// Корабль в отчёте: масса, запасы, Δv, тяга, момент инерции, баки, маневр и орбита вокруг
    /// доминирующего тела. Числа — в СИ с тремя значащими цифрами после запятой, инвариантная культура.
    /// </summary>
    private static void AppendShip(StringBuilder text, ShipSnapshot ship)
    {
        var performance = ship.Performance;
        var state = ship.State;

        text.Append("  Корабль ").Append(state.Side.Value).Append(": ").Append(ship.ShipName)
            .Append(" (").Append(ship.ShipId).Append(", отпечаток ").Append(ship.DefinitionFingerprint).Append(")\n");
        text.Append("    Масса: ").Append(Kilograms(performance.WetMassKg))
            .Append(" (сухая ").Append(Kilograms(performance.DryMassKg))
            .Append("), маршевое топливо ").Append(Kilograms(performance.MainPropellantKg))
            .Append('/').Append(Kilograms(performance.MainPropellantCapacityKg))
            .Append(", RCS-топливо ").Append(Kilograms(performance.RcsPropellantKg))
            .Append('/').Append(Kilograms(performance.RcsPropellantCapacityKg))
            .Append(", боекомплект ").Append(state.AmmoCount.ToString(CultureInfo.InvariantCulture))
            .Append(" (").Append(Kilograms(performance.AmmoMassKg)).Append("), приманки ")
            .Append(performance.DecoyCount.ToString(CultureInfo.InvariantCulture))
            .Append(" (").Append(Kilograms(performance.DecoyMassKg)).Append(")\n");
        text.Append("    Δv: ").Append(MetersPerSecond(performance.DeltaVWithJettisonMS))
            .Append(" со сбросом, ").Append(MetersPerSecond(performance.DeltaVWithoutJettisonMS))
            .Append(" без сброса; на полной тяге ").Append(Seconds(performance.FullThrustTimeSec)).Append(" с\n");
        text.Append("    Тяга: ").Append(Seconds(performance.ThrustN)).Append(" Н, ускорение ")
            .Append(Seconds(performance.FullThrustAccelerationMPerS2)).Append(" м/с², перегрузка ")
            .Append(performance.LoadFactor.ToString("0.####", CultureInfo.InvariantCulture)).Append('\n');
        text.Append("    Момент инерции: ").Append(Seconds(performance.MomentOfInertiaKgM2)).Append(" кг·м²; угол ")
            .Append(Precise(state.AngleRad)).Append(" рад, угловая скорость ")
            .Append(Precise(state.AngularVelocityRadPerSec)).Append(" рад/с\n");

        text.Append("    Баки: ");
        text.Append(string.Join(
            "; ",
            ship.Tanks.Select(tank =>
                $"{tank.Index} — {tank.Name} ({tank.Propellant}) {Seconds(tank.FillKg)}/{Seconds(tank.CapacityKg)} кг" +
                (tank.Jettisonable ? ", сбрасываемый" : string.Empty) +
                (tank.Jettisoned ? ", сброшен" : string.Empty))));
        text.Append('\n');
        text.Append("    Порядок баков: ").Append(string.Join(", ", state.TankOrder)).Append('\n');

        if (state.Maneuver is { } maneuver)
        {
            text.Append("    Маневр: ").Append(DescribeManeuverKind(maneuver.Kind))
                .Append(", задано ").Append(MetersPerSecond(maneuver.DeltaVTargetMS))
                .Append(", остаток ").Append(MetersPerSecond(maneuver.DeltaVRemainingMS))
                .Append(", фаза ").Append(DescribePhase(maneuver.Phase));
            if (maneuver.Kind == ManeuverKind.Burn && maneuver.Phase == ManeuverPhase.Completed
                && maneuver.DeltaVRemainingMS > 0)
            {
                text.Append(" (ошибка отсечки)");
            }

            text.Append('\n');
        }

        var orbit = ship.Orbit;
        text.Append("    Орбита вокруг ").Append(orbit.BodyId).Append(": ");
        if (orbit.IsClosed)
        {
            text.Append("a = ").Append(Kilometers(orbit.SemiMajorAxisM))
                .Append(", e = ").Append(orbit.Eccentricity.ToString("0.######", CultureInfo.InvariantCulture))
                .Append(", перицентр ").Append(Kilometers(orbit.PeriapsisRadiusM));
            if (orbit.ApoapsisRadiusM is { } apoapsis)
            {
                text.Append(", апоцентр ").Append(Kilometers(apoapsis));
            }
        }
        else
        {
            text.Append("незамкнутая, e = ").Append(orbit.Eccentricity.ToString("0.######", CultureInfo.InvariantCulture))
                .Append(", перицентр ").Append(Kilometers(orbit.PeriapsisRadiusM));
        }

        text.Append('\n');
    }

    private static string DescribeManeuverKind(ManeuverKind kind) => kind switch
    {
        ManeuverKind.Burn => "прожиг",
        ManeuverKind.Attitude => "доворот",
        _ => "маневр",
    };

    private static string DescribePhase(ManeuverPhase phase) => phase switch
    {
        ManeuverPhase.Waiting => "ожидание",
        ManeuverPhase.Turning => "разворот",
        ManeuverPhase.Holding => "удержание",
        ManeuverPhase.Burning => "прожиг",
        ManeuverPhase.Completed => "закончен",
        _ => "неизвестно",
    };

    /// <summary>
    /// Прогноз траектории: от какого момента и на какой горизонт он посчитан, сколько узлов,
    /// где кончился расчёт и какие события нашлись. Обрезанный прогноз говорит об этом прямо.
    /// </summary>
    public static string FormatPrediction(Prediction prediction)
    {
        ArgumentNullException.ThrowIfNull(prediction);

        var text = new StringBuilder();
        text.Append("Прогноз от ").Append(Seconds(prediction.AnchorGameTimeSec)).Append(" с на горизонт ")
            .Append(Seconds(prediction.HorizonEndGameTimeSec - prediction.AnchorGameTimeSec)).Append(" с\n");
        text.Append("  Узлов: ").Append(prediction.Nodes.Count.ToString(CultureInfo.InvariantCulture))
            .Append(", шагов: ").Append(prediction.StepCount.ToString(CultureInfo.InvariantCulture)).Append('\n');

        if (prediction.IsTruncated)
        {
            text.Append("  Расчёт оборван по пределу шагов: посчитано до ")
                .Append(Seconds(prediction.ComputedUntilGameTimeSec)).Append(" с из ")
                .Append(Seconds(prediction.HorizonEndGameTimeSec)).Append(" с\n");
        }
        else
        {
            text.Append("  Расчёт до ").Append(Seconds(prediction.ComputedUntilGameTimeSec)).Append(" с\n");
        }

        if (prediction.ApproachBodyId is not null)
        {
            if (prediction.Events.Count == 0)
            {
                text.Append("  События: нет\n");
            }
            else
            {
                text.Append("  События:\n");
                foreach (var predicted in prediction.Events)
                {
                    text.Append("    [").Append(Seconds(predicted.GameTimeSec)).Append(" с] ")
                        .Append(DescribeEvent(predicted)).Append('\n');
                }
            }
        }

        return text.ToString();
    }

    private static string DescribeEvent(PredictedEvent predicted) => predicted.Kind switch
    {
        PredictedEventKind.ClosestApproach =>
            $"минимальное сближение с телом {predicted.BodyId} ({predicted.BodyName}), расстояние {Kilometers(predicted.DistanceM)}",
        _ => "событие прогноза",
    };

    private static string Kilometers(double meters) =>
        (meters / 1000).ToString("0.###", CultureInfo.InvariantCulture) + " км";

    private static string Kilograms(double kilograms) =>
        kilograms.ToString("0.###", CultureInfo.InvariantCulture) + " кг";

    private static string MetersPerSecond(double value) =>
        SmallNumber(value) + " м/с";

    private static string Meters(double value) =>
        SmallNumber(value) + " м";

    private static string Watts(double value) =>
        SmallNumber(value) + " Вт";

    private static string SmallNumber(double value)
    {
        var magnitude = Math.Abs(value);
        return magnitude is > 0 and < 1e-4
            ? value.ToString("0.###e+0", CultureInfo.InvariantCulture)
            : value.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static BodySnapshot? NearestBody(WorldSnapshot snapshot, ProbeState probe)
    {
        BodySnapshot? nearest = null;
        var nearestDistance = double.PositiveInfinity;

        foreach (var body in snapshot.Bodies)
        {
            var distance = body.PositionM.DistanceTo(probe.PositionM);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = body;
            }
        }

        return nearest;
    }

    private static string Seconds(double value) =>
        (Math.Abs(value) < 1e-9 ? 0 : value).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Углы и угловые скорости: шесть знаков после запятой, чтобы малые значения не читались как «-0».</summary>
    private static string Precise(double value) =>
        (Math.Abs(value) < 1e-9 ? 0 : value).ToString("0.######", CultureInfo.InvariantCulture);
}
