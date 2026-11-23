namespace KosmoBoy.Sim;

/// <summary>Тело карты в проверке столкновений: положение в момент проверки и радиус из карты.</summary>
internal readonly record struct CollisionBody(string Id, string Name, Vec2 PositionM, double RadiusM);

/// <summary>Найденное столкновение: тело, в которое вошёл объект, и сам объект.</summary>
internal sealed record CollisionHit(
    string BodyId,
    string BodyName,
    bool IsShip,
    int ShipIndex,
    int DecoyId);

/// <summary>
/// Столкновения движущихся объектов с телами карты (тикет 66). Объект — точка: столкновение есть
/// пересечение радиуса тела. Механизм общий для всех списков движущихся точек — корабли, приманки
/// и будущие ракеты проверяются одним кодом. Тела не интегрируются: их положение даёт эфемерида.
/// </summary>
internal static class CollisionSystem
{
    /// <summary>
    /// Найти первое столкновение среди живых объектов: кораблей (с пропуском уничтоженных по
    /// индексу) и приманок. Порядок проверки: корабли по индексу, затем приманки — детерминирован.
    /// </summary>
    public static CollisionHit? Find(
        IReadOnlyList<ShipState> ships,
        IReadOnlyList<DecoyState> decoys,
        IReadOnlyList<CollisionBody> bodies)
    {
        for (var shipIndex = 0; shipIndex < ships.Count; shipIndex++)
        {
            var ship = ships[shipIndex];
            if (ship.Destroyed)
            {
                continue;
            }

            if (FindBody(ship.Motion.PositionM, bodies) is { } body)
            {
                return new CollisionHit(body.Id, body.Name, IsShip: true, shipIndex, DecoyId: 0);
            }
        }

        for (var decoyIndex = 0; decoyIndex < decoys.Count; decoyIndex++)
        {
            var decoy = decoys[decoyIndex];
            if (FindBody(decoy.Motion.PositionM, bodies) is { } body)
            {
                return new CollisionHit(body.Id, body.Name, IsShip: false, ShipIndex: -1, decoy.Id);
            }
        }

        return null;
    }

    /// <summary>Тело, внутри которого лежит точка, или null.</summary>
    private static CollisionBody? FindBody(Vec2 positionM, IReadOnlyList<CollisionBody> bodies)
    {
        foreach (var body in bodies)
        {
            if (positionM.DistanceTo(body.PositionM) < body.RadiusM)
            {
                return body;
            }
        }

        return null;
    }
}
