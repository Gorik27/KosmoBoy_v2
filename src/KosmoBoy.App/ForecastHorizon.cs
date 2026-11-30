namespace KosmoBoy.App;

using KosmoBoy.Sim;

/// <summary>
/// Выбор периода для замыкания горизонта прогноза (тикет 56). Тикет 53 брал период только
/// с гелиоцентрической орбиты, и на обычной околопланетной орбите горизонт раздувался с
/// минут до года: линия пропадала на секунды после загрузки и тормозила кадр. Правило:
/// пока корабль доминируется не звездой и его орбита вокруг этого тела замкнута, период —
/// планетный (как до тикета 53); иначе — солнечный (звезда в роли доминирующего тела, либо
/// уход от планеты при сохранной связи со звездой: линия обязана замкнуться солнечным
/// эллипсом сразу после маневра). Незамкнутая солнечная орбита даёт null — интерфейс
/// спускается в гиперболическую ветку тикета 53.
/// </summary>
internal static class ForecastHorizon
{
    /// <summary>
    /// Период орбиты, которым замыкается горизонт прогноза; null — замкнутой орбиты нет.
    /// </summary>
    /// <param name="ship">Снимок своего корабля с орбитами вокруг доминирующего тела и Солнца.</param>
    /// <param name="starId">Идентификатор звезды карты; null — звезды нет в картине.</param>
    public static double? ClosedPeriodSec(KosmoBoy.Sim.ShipSnapshot ship, string? starId) =>
        ship.DominantBodyId != starId && ship.Orbit.PeriodSec is { } planetPeriodSec
            ? planetPeriodSec
            : ship.SolarOrbit.PeriodSec;

    /// <summary>
    /// Отображаемый горизонт прогноза (тикеты 60, 63). Расчёт остаётся с запасом 1,05 периода,
    /// но рисуется ровно один виток: на замкнутой орбите отображаемый горизонт — период
    /// всегда. Экранная ветка длиннее периода означала бы, что орбита целиком видна на
    /// экране: повторные витки детерминированного эллипса накладываются сами на себя и
    /// становятся шумом, поэтому прежняя уступка экранной ветке (тикет 60, требование 5)
    /// упразднена. Незамкнутая орбита (null) отображаемого горизонта не имеет — гипербола
    /// рисуется целиком.
    /// </summary>
    /// <param name="closedPeriodSec">Период замкнутой орбиты; null — замкнутой орбиты нет.</param>
    public static double? DisplayHorizonSec(double? closedPeriodSec) => closedPeriodSec;

    /// <summary>
    /// Индекс последнего узла прогноза, который разрешено рисовать (тикет 60): при заданном
    /// отображаемом горизонте это последний узел с временем не позже «якорь + горизонт».
    /// Узлы дальше не рисуются ни как линия, ни как стыковая хорда, ни как точка «прогноз».
    /// Без отображаемого горизонта (гипербола) рисуется весь прогноз.
    /// </summary>
    public static int LastDrawableNodeIndex(
        IReadOnlyList<KosmoBoy.Sim.ShipPredictionNode> nodes,
        double anchorGameTimeSec,
        double? displayHorizonSec)
    {
        if (displayHorizonSec is not { } horizonSec)
        {
            return nodes.Count - 1;
        }

        var cutoffGameTimeSec = anchorGameTimeSec + horizonSec;
        var lastIndex = nodes.Count - 1;
        while (lastIndex > 0 && nodes[lastIndex].GameTimeSec > cutoffGameTimeSec)
        {
            lastIndex--;
        }

        return lastIndex;
    }

    /// <summary>
    /// Минимальное опережение якоря, после которого разрешён поиск повторного прохождения
    /// долготы (тикет 101): отсекает шумовые пересечения стартовой долготы в первые секунды
    /// прогноза, когда узлы ещё плотные, а орбита не успела наметить виток.
    /// </summary>
    public const double RevolutionMinLeadSec = 3_600;

    /// <summary>
    /// Числовой период обращения вокруг тела рамки по узлам прогноза (тикет 101, требование 2):
    /// первый после <paramref name="anchorGameTimeSec"/> + <paramref name="minLeadSec"/>
    /// повторного прохождения долготы якоря в ту же сторону, что и стартовое движение.
    /// Кеплеровская оценка не используется — замыкание определяется самими узлами численного
    /// прогноза, поэтому эпициклы (корабль в доминировании планеты, но в рамке звезды)
    /// и вытянутые орбиты меряются честно. Узлы должны быть в рамке этого тела
    /// (<c>RelativePositionM</c> относительно него). Правило применимо к обеим линиям:
    /// повторная долгота якоря — и есть точка, где нарисованный эллипс замыкается.
    /// Пересечение не найдено (гипербола, короткий горизонт) — null: линия рисуется целиком.
    /// </summary>
    public static double? RevolutionPeriodSecFromAnchor(
        IReadOnlyList<ShipPredictionNode> nodes,
        double anchorGameTimeSec,
        double minLeadSec = RevolutionMinLeadSec)
    {
        if (nodes.Count < 3)
        {
            return null;
        }

        var startAngleRad = Angle(nodes[0].RelativePositionM);
        var direction = TravelDirection(nodes, startAngleRad);
        if (direction == 0)
        {
            return null;
        }

        for (var index = 1; index < nodes.Count; index++)
        {
            var previous = nodes[index - 1];
            var current = nodes[index];
            if (previous.GameTimeSec <= anchorGameTimeSec + minLeadSec)
            {
                continue;
            }

            var previousOffsetRad = AngleOffset(previous.RelativePositionM, startAngleRad);
            var currentOffsetRad = AngleOffset(current.RelativePositionM, startAngleRad);
            var stepRad = AngleOffset(current.RelativePositionM, previous.RelativePositionM);
            // Прохождение нуля в сторону движения: смещение меняет знак, локальный шаг
            // мал (не скачок через противоположную сторону) и совпадает по направлению.
            if (previousOffsetRad * currentOffsetRad <= 0
                && Math.Abs(previousOffsetRad) <= Math.PI / 2
                && Math.Abs(currentOffsetRad) <= Math.PI / 2
                && Math.Abs(stepRad) < Math.PI
                && Math.Sign(stepRad) == direction)
            {
                var fraction = previousOffsetRad / (previousOffsetRad - currentOffsetRad);
                var crossingSec = previous.GameTimeSec
                    + (fraction * (current.GameTimeSec - previous.GameTimeSec));
                var periodSec = crossingSec - anchorGameTimeSec;
                if (periodSec > minLeadSec)
                {
                    return periodSec;
                }
            }
        }

        return null;
    }

    private static double Angle(Vec2 positionM) => Math.Atan2(positionM.Y, positionM.X);

    /// <summary>Знаковое смещение угла точки (радианы) относительно <paramref name="baseAngleRad"/>,
    /// свёрнутое в (−π, π].</summary>
    private static double AngleOffset(Vec2 positionM, double baseAngleRad)
    {
        var offsetRad = Angle(positionM) - baseAngleRad;
        while (offsetRad > Math.PI)
        {
            offsetRad -= 2 * Math.PI;
        }

        while (offsetRad <= -Math.PI)
        {
            offsetRad += 2 * Math.PI;
        }

        return offsetRad;
    }

    private static double AngleOffset(Vec2 positionM, Vec2 basePositionM) =>
        AngleOffset(positionM, Angle(basePositionM));

    /// <summary>Направление обхода долготы по первым осмысленным угловым шагам: +1 или −1;
    /// 0 — движение по углу не обнаружено.</summary>
    private static int TravelDirection(IReadOnlyList<ShipPredictionNode> nodes, double startAngleSec)
    {
        for (var index = 1; index < nodes.Count; index++)
        {
            var step = AngleOffset(nodes[index].RelativePositionM, nodes[index - 1].RelativePositionM);
            if (Math.Abs(step) is > 1e-12 and < Math.PI)
            {
                return Math.Sign(step);
            }
        }

        return 0;
    }
}
