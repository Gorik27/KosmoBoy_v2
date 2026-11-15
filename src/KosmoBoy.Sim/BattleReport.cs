namespace KosmoBoy.Sim;

/// <summary>
/// Детерминированная сводка прогона для консоли, разбора боя и полигона.
/// Поля берутся из снимка мира, поэтому отчёт не может разойтись с истиной.
/// </summary>
public sealed record BattleReport
{
    public required string ScenarioId { get; init; }

    public required string ScenarioFingerprint { get; init; }

    public required string SystemId { get; init; }

    public required string SystemFingerprint { get; init; }

    public required ulong Seed { get; init; }

    public required double GameTimeSec { get; init; }

    public required string StateHash { get; init; }

    public required bool Ended { get; init; }

    public required int EventCount { get; init; }

    public required IReadOnlyList<SimEvent> Timeline { get; init; }

    /// <summary>Сводка на момент снимка: время, хеш и признаки берутся у мира, а не пересчитываются.</summary>
    public static BattleReport From(WorldSnapshot snapshot, IReadOnlyList<SimEvent> timeline)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(timeline);

        return new BattleReport
        {
            ScenarioId = snapshot.ScenarioId,
            ScenarioFingerprint = snapshot.ScenarioFingerprint,
            SystemId = snapshot.SystemId,
            SystemFingerprint = snapshot.SystemFingerprint,
            Seed = snapshot.Seed,
            GameTimeSec = snapshot.GameTimeSec,
            StateHash = snapshot.StateHash,
            Ended = snapshot.Ended,
            EventCount = timeline.Count,
            Timeline = timeline,
        };
    }
}
