namespace KosmoBoy.Sim;

/// <summary>
/// Доминирующее тело в точке мира: тело с наибольшим гравитационным ускорением <c>μ/r²</c>.
/// Это выбор точки отсчёта для показа (планетная СО и орбита в панели «Навигация»), а не сфера
/// влияния и не решение физики.
/// </summary>
public sealed record DominantBodyInfo
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required Vec2 PositionM { get; init; }

    /// <summary>Гравитационное ускорение тела в выбранной точке, м/с².</summary>
    public required double AccelerationMPerS2 { get; init; }
}
