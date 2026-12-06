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
    /// Корабль доминируется не звездой и имеет замкнутую орбиту вокруг доминирующего тела
    /// (тикет 56; в рамке звезды — эпицикл, тикет 105): виток такого корабля меряется
    /// планетой. Звезда без идентификатора (null) планетой не считается — предикат ложен.
    /// </summary>
    /// <param name="ship">Снимок своего корабля с орбитами вокруг доминирующего тела и Солнца.</param>
    /// <param name="starId">Идентификатор звезды карты; null — звезды нет в картине.</param>
    public static bool PlanetBound(KosmoBoy.Sim.ShipSnapshot ship, string? starId) =>
        ship.DominantBodyId != starId && ship.Orbit.PeriodSec is { };

    /// <summary>
    /// Период орбиты, которым замыкается горизонт прогноза; null — замкнутой орбиты нет.
    /// </summary>
    /// <param name="ship">Снимок своего корабля с орбитами вокруг доминирующего тела и Солнца.</param>
    /// <param name="starId">Идентификатор звезды карты; null — звезды нет в картине.</param>
    public static double? ClosedPeriodSec(KosmoBoy.Sim.ShipSnapshot ship, string? starId) =>
        PlanetBound(ship, starId) ? ship.Orbit.PeriodSec : ship.SolarOrbit.PeriodSec;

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
    /// Единый расчётный горизонт всех линий прогноза (тикет 104): баллистической, плановой,
    /// предпросмотра узла. Локальных формул горизонта вне этой функции не остаётся.
    /// Гипербола (нет замкнутой орбиты): не короче экранной ветки, с полом и потолком.
    /// Замкнутая орбита: <c>max(экранная ветка, 1,05·P)</c>, где P — максимум из периодов
    /// текущей и финальной орбит. Плюс <paramref name="extraLeadSec"/> — время до узла,
    /// чтобы маневр на любом витке попадал в линию.
    /// </summary>
    /// <param name="screenBranchSec">Экранная ветка: время, за которое корабль пересекает экран.</param>
    /// <param name="currentPeriodSec">Период текущей орбиты; null — замкнутой орбиты нет.</param>
    /// <param name="plannedPeriodSec">Период финальной орбиты плана; null — оценки нет.</param>
    /// <param name="plannedHasEstimate">Есть ли опубликованный план (финальная орбита оценена).</param>
    /// <param name="hyperbolicCeilingSec">Потолок гиперболы (предохранитель расчёта).</param>
    /// <param name="extraLeadSec">Время до узла; 0 для баллистики и автопилота.</param>
    public static double GoalSec(
        double screenBranchSec,
        double? currentPeriodSec,
        double? plannedPeriodSec,
        bool plannedHasEstimate,
        double hyperbolicCeilingSec,
        double extraLeadSec = 0)
    {
        var floorSec = HyperbolicFloorSec;
        var hasClosedOrbit = currentPeriodSec is not null || plannedPeriodSec is not null;
        if (!hasClosedOrbit)
        {
            // Гипербола: линия рисуется до края экрана; потолок — предохранитель.
            return Math.Clamp(Math.Max(screenBranchSec, floorSec), floorSec, hyperbolicCeilingSec)
                + extraLeadSec;
        }

        var goalSec = screenBranchSec;
        if (currentPeriodSec is { } currentPeriod)
        {
            goalSec = Math.Max(goalSec, currentPeriod * 1.05);
        }

        if (plannedPeriodSec is { } plannedPeriod)
        {
            goalSec = Math.Max(goalSec, plannedPeriod * 1.05);
        }

        if (plannedHasEstimate && plannedPeriodSec is null && currentPeriodSec is not null)
        {
            // Смешанный случай: маневр уводит с замкнутой орбиты на гиперболу — плановая линия
            // рисуется целиком, поэтому расчёт продлевается до потолка.
            goalSec = Math.Max(goalSec, hyperbolicCeilingSec);
        }

        return goalSec + extraLeadSec;
    }

    /// <summary>
    /// Точка входа политики горизонта (тикет 107): экранная ветка вычисляется здесь из
    /// экранного размаха и относительной скорости, а правило рамки звезды (тикеты 105, 106)
    /// применяется в одном месте — планетно-доминируемый корабль в гелио-рамке меряет виток
    /// планетой, и экранная ветка (при гелио-зуме — годовая дуга) в расчётный горизонт не
    /// входит, пока обе линии замыкаются орбитой вокруг планеты. Уход от планеты (горизонт
    /// узла с незамкнутой орбитой после узла, <paramref name="currentPeriodSec"/> — null)
    /// идёт прежним путём: линия после узла замыкается по правилам тикетов 53/82.
    /// </summary>
    /// <param name="ship">Снимок своего корабля с орбитами вокруг доминирующего тела и Солнца.</param>
    /// <param name="starId">Идентификатор звезды карты; null — звезды нет в картине.</param>
    /// <param name="frameBodyId">Тело рамки линии прогноза (по уровню вида, тикет 93).</param>
    /// <param name="screenSpanM">Экранный размах по большей стороне окна, метры.</param>
    /// <param name="relativeSpeedMS">Относительная скорость корабля в рамке, м/с.</param>
    /// <param name="currentPeriodSec">Период текущей орбиты (или орбиты после узла); null — незамкнута.</param>
    /// <param name="plannedPeriodSec">Период финальной орбиты плана; null — оценки нет.</param>
    /// <param name="plannedHasEstimate">Есть ли опубликованный план (финальная орбита оценена).</param>
    /// <param name="hyperbolicCeilingSec">Потолок гиперболы (предохранитель расчёта).</param>
    /// <param name="extraLeadSec">Время до узла; 0 для баллистики и плановой линии.</param>
    public static double HorizonGoalSec(
        KosmoBoy.Sim.ShipSnapshot ship,
        string? starId,
        string? frameBodyId,
        double screenSpanM,
        double relativeSpeedMS,
        double? currentPeriodSec,
        double? plannedPeriodSec,
        bool plannedHasEstimate,
        double hyperbolicCeilingSec,
        double extraLeadSec = 0)
    {
        var screenBranchSec = relativeSpeedMS > 1e-6 && screenSpanM > 0
            ? (screenSpanM * 2) / relativeSpeedMS
            : 0;
        var solarPlanetRule = starId is not null
            && string.Equals(frameBodyId, starId, StringComparison.Ordinal)
            && PlanetBound(ship, starId);
        return GoalSec(
            solarPlanetRule && currentPeriodSec is not null ? 0 : screenBranchSec,
            currentPeriodSec,
            plannedPeriodSec,
            plannedHasEstimate,
            hyperbolicCeilingSec,
            extraLeadSec);
    }

    /// <summary>Нижний пол горизонта гиперболы, секунды (тикет 101).</summary>
    public const double HyperbolicFloorSec = 3_600;

    /// <summary>
    /// Следующее задание горизонта при продлении (тикеты 91, 107, 120): удвоение с полом и
    /// потолком. Продление не понижает горизонт ниже уже рассчитанного — когда цель больше
    /// потолка (солнечный виток длиннее 10 суток), прежняя формула обрезала горизонт до
    /// потолка, и линия прогноза сворачивалась (тикет 120).
    /// </summary>
    /// <param name="goalSec">Текущее задание горизонта, секунды.</param>
    /// <param name="floorSec">Нижний пол продления, секунды.</param>
    /// <param name="capSec">Потолок продления, секунды.</param>
    public static double ExtendGoalSec(double goalSec, double floorSec, double capSec) =>
        Math.Max(goalSec, Math.Min(Math.Max(goalSec * 2, floorSec), capSec));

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
