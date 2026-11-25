namespace KosmoBoy.Sim;

/// <summary>
/// Система отсчёта узла манёвра (тикет 81): тело, в системе которого задан вектор состояния
/// корабля в точке узла, и его параметры. Компоненты Δv узла задаются относительно скорости
/// у этого тела — как пресеты приказов prograde/retrograde.
/// </summary>
/// <param name="BodyId">Идентификатор тела.</param>
/// <param name="BodyName">Отображаемое имя тела.</param>
/// <param name="BodyRadiusM">Радиус тела, м — для предупреждения о перицентре под поверхностью.</param>
/// <param name="RelativePositionM">Положение корабля относительно тела в точке узла, м.</param>
/// <param name="RelativeVelocityMS">Скорость корабля относительно тела в точке узла, м/с.</param>
/// <param name="GravitationalParameterM3PerS2">Гравитационный параметр тела μ, м³/с².</param>
public sealed record NodeFrameInfo
{
    public required string BodyId { get; init; }

    public required string BodyName { get; init; }

    public required double BodyRadiusM { get; init; }

    public required Vec2 RelativePositionM { get; init; }

    public required Vec2 RelativeVelocityMS { get; init; }

    public required double GravitationalParameterM3PerS2 { get; init; }
}
