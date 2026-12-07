namespace KosmoBoy.Sim;

/// <summary>
/// Правила поиска по списку тел снимка мира (тикет 125): ближайшее тело, ближайшая планета,
/// звезда и тело по идентификатору. Одно место для приложения и консоли вместо отдельных
/// копий в <c>LevelFitMath</c>, <c>GameView</c>, <c>ReportText</c> и <c>ForecastFrameBody</c>.
/// </summary>
public static class SnapshotBodySearch
{
    /// <summary>
    /// Ближайшее тело списка — любое, включая звезду: минимальное расстояние центр–центр до
    /// точки <paramref name="positionM"/>, в метрах. При равных расстояниях — тело с меньшим
    /// Id (порядковое сравнение строк, тикет 93): выбор детерминирован и не зависит от порядка
    /// тел в списке. Список пуст — null.
    /// </summary>
    public static BodySnapshot? NearestBody(IReadOnlyList<BodySnapshot> bodies, Vec2 positionM) =>
        Nearest(bodies, positionM, skipStars: false);

    /// <summary>
    /// Ближайшая планета — тело списка без <see cref="BodySnapshot.IsStar"/> с минимальным
    /// расстоянием центр–центр до точки <paramref name="positionM"/>, в метрах. При равных
    /// расстояниях — тело с меньшим Id (порядковое сравнение строк): выбор детерминирован и
    /// не зависит от порядка тел в списке. Планет нет, как и пустого списка — null.
    /// </summary>
    public static BodySnapshot? NearestPlanet(IReadOnlyList<BodySnapshot> bodies, Vec2 positionM) =>
        Nearest(bodies, positionM, skipStars: true);

    /// <summary>
    /// Якорь планетного уровня (тикет 132): ближайшая планета <see cref="NearestPlanet"/>;
    /// планет нет — звезда <see cref="Star"/>; нет ни планет, ни звезды — null. Одна функция
    /// и для камеры планетного уровня, и для правила тела рамки прогноза: второй записи
    /// «ближайшая планета или звезда» в приложении не остаётся.
    /// </summary>
    public static BodySnapshot? PlanetAnchor(IReadOnlyList<BodySnapshot> bodies, Vec2 positionM) =>
        NearestPlanet(bodies, positionM) ?? Star(bodies);

    /// <summary>Звезда списка (<see cref="BodySnapshot.IsStar"/>); звезды нет — null.</summary>
    public static BodySnapshot? Star(IReadOnlyList<BodySnapshot> bodies)
    {
        foreach (var body in bodies)
        {
            if (body.IsStar)
            {
                return body;
            }
        }

        return null;
    }

    /// <summary>
    /// Тело списка по идентификатору (сравнение строк порядковое). Идентификатор null или тела
    /// с таким идентификатором в списке нет — null.
    /// </summary>
    public static BodySnapshot? ById(IReadOnlyList<BodySnapshot> bodies, string? bodyId)
    {
        if (bodyId is null)
        {
            return null;
        }

        foreach (var body in bodies)
        {
            if (string.Equals(body.Id, bodyId, StringComparison.Ordinal))
            {
                return body;
            }
        }

        return null;
    }

    private static BodySnapshot? Nearest(IReadOnlyList<BodySnapshot> bodies, Vec2 positionM, bool skipStars)
    {
        BodySnapshot? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var body in bodies)
        {
            if (skipStars && body.IsStar)
            {
                continue;
            }

            var distance = body.PositionM.DistanceTo(positionM);
            if (distance < bestDistance
                || (distance == bestDistance
                    && best is not null
                    && string.CompareOrdinal(body.Id, best.Id) < 0))
            {
                bestDistance = distance;
                best = body;
            }
        }

        return best;
    }
}
