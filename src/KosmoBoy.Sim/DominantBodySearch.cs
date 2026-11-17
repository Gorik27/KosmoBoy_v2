namespace KosmoBoy.Sim;

/// <summary>
/// Результат поиска доминирующего тела: тело карты с наибольшим гравитационным ускорением
/// <c>μ/r²</c> в заданной точке на заданный момент.
/// </summary>
internal readonly record struct DominantBodyChoice(
    string Id,
    string Name,
    int? EphemerisIndex,
    BodyState State,
    double GravitationalParameter);

/// <summary>
/// Поиск доминирующего тела, общий для <see cref="Simulation"/> (панели и камера) и
/// <see cref="ShipForecastBuilder"/> (тело рамки прогноза): обеим ролям нужно одно и то же
/// правило — наибольшее ускорение <c>μ/r²</c>, а не наименьшее расстояние.
/// </summary>
internal static class DominantBodySearch
{
    /// <summary>
    /// Тело с наибольшим гравитационным ускорением <c>μ/r²</c> в точке <paramref name="positionM"/>
    /// на игровое время <paramref name="gameTimeSec"/>; в худшем случае это звезда системы.
    /// </summary>
    public static DominantBodyChoice Find(
        StarSystemDefinition system,
        IEphemeris ephemeris,
        double ephemerisOffsetSec,
        Vec2 positionM,
        double gameTimeSec)
    {
        var star = system.Star;
        var best = new DominantBodyChoice(
            star.Id,
            star.Name,
            EphemerisIndex: null,
            new BodyState(Vec2.Zero, Vec2.Zero),
            PhysicsConstants.GravitationalConstant * star.MassKg);

        var ephemerisTime = gameTimeSec + ephemerisOffsetSec;
        var starDistance = Math.Max(positionM.DistanceTo(Vec2.Zero), 1);
        var bestAcceleration = best.GravitationalParameter / (starDistance * starDistance);

        for (var index = 0; index < system.Bodies.Count; index++)
        {
            var definition = system.Bodies[index];
            var state = ephemeris.StateAt(index, ephemerisTime);
            var mu = PhysicsConstants.GravitationalConstant * definition.MassKg;
            var distance = Math.Max(state.PositionM.DistanceTo(positionM), 1);
            var acceleration = mu / (distance * distance);
            if (acceleration > bestAcceleration)
            {
                bestAcceleration = acceleration;
                best = new DominantBodyChoice(definition.Id, definition.Name, index, state, mu);
            }
        }

        return best;
    }
}
