namespace KosmoBoy.Sim;

/// <summary>
/// Тело карты в снимке мира: истинное положение и скорость на момент снимка.
/// Положение берётся из эфемерид и не зависит от шага и от того, интегрировалось ли что-то ещё.
/// </summary>
public sealed record BodySnapshot
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required double MassKg { get; init; }

    public required double RadiusM { get; init; }

    public required Vec2 PositionM { get; init; }

    public required Vec2 VelocityMS { get; init; }

    /// <summary>Признак звезды: её положение всегда в начале координат и от времени не зависит.</summary>
    public required bool IsStar { get; init; }

    /// <summary>
    /// Орбитальные элементы тела из карты системы — те же, по которым считает эфемерида
    /// (KeplerEphemeris). Звезда и тела без орбиты — null. Линия орбиты в интерфейсе
    /// строится по этим элементам (тикет 65); хеш состояния тела не включает.
    /// </summary>
    public OrbitElements? Orbit { get; init; }
}
