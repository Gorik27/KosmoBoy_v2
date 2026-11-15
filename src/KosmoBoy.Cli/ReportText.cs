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

    private static string Seconds(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
