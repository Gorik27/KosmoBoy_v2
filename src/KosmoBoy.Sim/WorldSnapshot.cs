namespace KosmoBoy.Sim;

/// <summary>Истинное состояние мира: источник сохранения, тестов и отладочного слоя показа.</summary>
public sealed record WorldSnapshot
{
    public const int CurrentFormatVersion = 1;

    public required int FormatVersion { get; init; }

    public required double GameTimeSec { get; init; }

    public required ulong Seed { get; init; }

    public required string ScenarioId { get; init; }

    public required string ScenarioFingerprint { get; init; }

    public required IReadOnlyList<SideId> Sides { get; init; }

    public required bool Ended { get; init; }

    /// <summary>Короткий хеш канонической формы состояния: 16 hex-цифр в нижнем регистре.</summary>
    public required string StateHash { get; init; }
}
