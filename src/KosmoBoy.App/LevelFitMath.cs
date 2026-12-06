using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Чистые правила смены уровня вида (тикет 44): якорь планетного уровня — ближайшая к кораблю
/// планета, «радиус кадра» — половина меньшей стороны экрана в метрах мира, и формулы подбора
/// масштаба по уровню. Все функции читают только переданные данные, ничего не двигают и не
/// знают про камеру — тестируются по образцу OrientationMath (тикет 43).
/// </summary>
internal static class LevelFitMath
{
    /// <summary>Запас при вкладывании всей орбиты в кадр; разрешённый диапазон тикета 0,2–0,4.</summary>
    public const double OrbitFitMargin = 0.3;

    /// <summary>
    /// Ближайшая планета: тело карты без <see cref="BodySnapshot.IsStar"/> с минимальным
    /// расстоянием центр–центр до корабля; при равенстве — тело с меньшим Id. Планет нет — null
    /// (якорь планетного уровня тогда звезда).
    /// </summary>
    public static BodySnapshot? NearestPlanet(IReadOnlyList<BodySnapshot> bodies, Vec2 shipPositionM)
    {
        BodySnapshot? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var body in bodies)
        {
            if (body.IsStar)
            {
                continue;
            }

            var distance = body.PositionM.DistanceTo(shipPositionM);
            if (distance < bestDistance
                || (distance == bestDistance && best is not null && string.CompareOrdinal(body.Id, best.Id) < 0))
            {
                bestDistance = distance;
                best = body;
            }
        }

        return best;
    }

    /// <summary>
    /// Ближайшее тело карты — любое, включая звезду: масштаб корабельного уровня вкладывает его
    /// в кадр целиком (астероиды и луны попадут сюда автоматически, когда появятся).
    /// </summary>
    public static BodySnapshot? NearestBody(IReadOnlyList<BodySnapshot> bodies, Vec2 shipPositionM)
    {
        BodySnapshot? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var body in bodies)
        {
            var distance = body.PositionM.DistanceTo(shipPositionM);
            if (distance < bestDistance
                // При равных расстояниях выбирается тело с меньшим Id (тикет 93):
                // выбор детерминирован, не зависит от порядка тел в списке.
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

    /// <summary>
    /// Тело рамки обеих линий прогноза по уровню вида (тикет 93; вынесено из
    /// <c>GameView</c> в тикете 121, с тикета 122 правило вызывается модулем
    /// <see cref="ForecastFrameBody"/>): корабельный уровень — ближайшее
    /// к кораблю тело карты (<see cref="NearestBody"/>, включая звезду), планетный —
    /// доминирующее тело корабля, гелиоцентрический — звезда системы. Без своего корабля
    /// корабельный уровень сохраняет прежнее значение; планетный без корабля и гелиоцентрический
    /// без звезды — null. Функция чистая: читает только переданный снимок, ничего не хранит.
    /// </summary>
    public static string? ForecastFrameBodyId(ViewLevel level, IReadOnlyList<BodySnapshot> bodies, ShipSnapshot? ship, string? previousBodyId) =>
        level switch
        {
            ViewLevel.Ship when ship is not null => NearestBody(bodies, ship.State.Motion.PositionM)?.Id,
            ViewLevel.Planet => ship?.DominantBodyId,
            ViewLevel.Heliocentric => bodies.FirstOrDefault(body => body.IsStar)?.Id,
            _ => previousBodyId,
        };

    /// <summary>
    /// Радиус кадра планетного уровня: замкнутая орбита корабля относительно якоря — вся орбита
    /// (эллипс целиком лежит в круге радиуса апоцентра вокруг фокуса), иначе гиперболический
    /// пролёт или орбита вокруг другого тела — якорь в центре, корабль в кадре с запасом 50 %.
    /// </summary>
    public static double PlanetFrameRadius(ShipOrbit orbitRelativeToAnchor, double anchorShipDistanceM) =>
        FrameRadiusForOrbit(orbitRelativeToAnchor, anchorShipDistanceM);

    /// <summary>
    /// Радиус кадра гелиоцентрического уровня: та же формула, что у планетного, относительно
    /// звезды — замкнутая солнечная орбита вкладывается целиком, уход — запас 50 %.
    /// </summary>
    public static double HeliocentricFrameRadius(ShipOrbit solarOrbit, double starShipDistanceM) =>
        FrameRadiusForOrbit(solarOrbit, starShipDistanceM);

    /// <summary>
    /// Радиус кадра корабельного уровня: цель-трек ближе ближайшего тела — оба в кадре с запасом
    /// 50 % дальности; иначе ближайшее тело целиком в кадре плюс запас 50 % расстояния до него.
    /// Цель-тело масштаб не меняет.
    /// </summary>
    public static double ShipFrameRadius(
        double? targetRangeM,
        double nearestBodyDistanceM,
        double nearestBodyRadiusM) =>
        targetRangeM is { } range && range < nearestBodyDistanceM
            ? 1.5 * range
            : nearestBodyDistanceM + nearestBodyRadiusM + (0.5 * nearestBodyDistanceM);

    /// <summary>«Радиус кадра» → метры на пиксель: круг радиуса R вписан в меньшую сторону экрана.</summary>
    public static double MetersPerPixel(double frameRadiusM, double viewportMinSidePx) =>
        (2 * frameRadiusM) / Math.Max(1, viewportMinSidePx);

    /// <summary>S-образный ход «разгон–торможение» анимации перехода.</summary>
    public static double Smoothstep(double t)
    {
        var clamped = Math.Clamp(t, 0, 1);
        return clamped * clamped * (3 - (2 * clamped));
    }

    /// <summary>Линейная интерполяция.</summary>
    public static double Lerp(double from, double to, double t) => from + ((to - from) * Math.Clamp(t, 0, 1));

    /// <summary>Логарифмическая интерполяция масштаба: зум мультипликативен, середина — корень.</summary>
    public static double LerpMetersPerPixel(double from, double to, double t) =>
        Math.Exp(Lerp(Math.Log(from), Math.Log(to), t));

    private static double FrameRadiusForOrbit(ShipOrbit orbit, double anchorShipDistanceM) =>
        orbit.IsClosed && orbit.ApoapsisRadiusM is { } apoapsisRadiusM
            ? (1 + OrbitFitMargin) * apoapsisRadiusM
            : 1.5 * anchorShipDistanceM;
}
