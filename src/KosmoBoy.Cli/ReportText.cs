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
        else
        {
            text.Append("  Пробного тела нет: интегрировать нечего\n");
        }

        text.Append("  Шаг: ").Append(Seconds(snapshot.StepSec)).Append(" с\n");
        return text.ToString();
    }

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

    private static string Seconds(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
