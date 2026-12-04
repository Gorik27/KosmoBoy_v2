using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Прототип тикета 103: маркеры сближения («а») и пересечения орбит («б») на линиях прогноза
/// корабля. Throwaway-код ветки <c>prototype/approach-markers</c>: в основную ветку не мержится,
/// решения о видах и подписях принимаются по живым кадрам и headless-скриншотам.
///
/// «а» — минимум |Δr(t)| с учётом времени: положение цели берётся из эфемериды на каждый узел
/// прогноза, локальные минимумы дистанции уточняются делением пополам по скорости изменения
/// расстояния. Порог показа — сфера гравитационного доминирования тела (SOI), её радиус
/// a·(μ/μ★)^0,4 считает интерфейс.
///
/// «б» — геометрическое пересечение линии прогноза с орбитальной линией тела (кривой тикета 65)
/// без учёта времени: знак нормированного уравнения эллипса меняется между соседними узлами —
/// корень уточняется делением пополам; момент прохода корабля через точку пересечения —
/// интерполяция времён узлов.
/// </summary>
internal static class ApproachMarkerMath
{
    /// <summary>
    /// Маркер сближения: индекс узла, уточнённый момент, дистанция, относительная скорость
    /// и положение цели в этот момент (для второго маркера пары — на орбитальной линии цели).
    /// </summary>
    internal readonly record struct Approach(
        int NodeIndex,
        double TimeSec,
        double DistanceM,
        double RelativeSpeedMS,
        Vec2 TargetPositionM);

    /// <summary>Маркер пересечения орбит: индекс узла и момент прохождения корабля через точку.</summary>
    internal readonly record struct Crossing(int NodeIndex, double TimeSec);

    /// <summary>Кинематика корабля в момент t: позиция и скорость (линейная интерполяция узлов).</summary>
    private readonly record struct Kinematic(Vec2 PositionM, Vec2 VelocityMS);

    private const int BisectionIterations = 40;

    /// <summary>
    /// Максимальное число маркеров пересечения («б») на одной линии прогноза (решение по
    /// тикету 103: это данные, а не правило физики — показываются самые ранние пересечения).
    /// </summary>
    internal const int MaxCrossings = 10;

    /// <summary>
    /// Максимальное число маркеров сближения («а») на одной линии прогноза (решение по тикету
    /// 103, симметрично лимиту «б»): показываются самые ранние сближения в пределах порога.
    /// </summary>
    internal const int MaxApproaches = 10;

    /// <summary>
    /// Дистанция интереса маркера «а» — порог показа минимумов, шире SOI (решение по тикету
    /// 103): точка минимума вне SOI не место торможения (эффект Оберта работает у перицентра,
    /// внутри сферы доминирования), но это якорь планирования встречи — к ней ведёт коррекция
    /// траектории, и в её окрестности происходит вход в SOI. Значение — доля большой полуоси
    /// орбиты цели (решение заказчика от 12-01-2100: увеличить в 10 раз — 2,5 радиуса орбиты);
    /// дальнейшие минимумы отбрасываются. Данные, а не правило физики.
    /// </summary>
    internal const double ApproachInterestOrbitFraction = 2.5;

    /// <summary>
    /// Локальные минимумы дистанции «корабль по линии прогноза — движущаяся цель».
    /// targetStateAt возвращает состояние цели на момент t (эфемерида); узлы дальше
    /// lastIndex игнорируются; минимумы дальше thresholdM не попадают в результат.
    /// </summary>
    public static List<Approach> FindClosestApproaches(
        IReadOnlyList<ShipPredictionNode> nodes,
        int lastIndex,
        Func<double, BodyState?> targetStateAt,
        double thresholdM)
    {
        var result = new List<Approach>();
        if (nodes.Count < 3 || lastIndex < 2)
        {
            return result;
        }

        var count = Math.Min(lastIndex + 1, nodes.Count);
        var distances = new double[count];
        for (var index = 0; index < count; index++)
        {
            var target = targetStateAt(nodes[index].GameTimeSec);
            if (target is null)
            {
                return result;
            }

            distances[index] = nodes[index].State.Motion.PositionM.DistanceTo(target.Value.PositionM);
        }

        for (var index = 1; index < count - 1; index++)
        {
            if (!(distances[index] < distances[index - 1]) || !(distances[index] <= distances[index + 1]))
            {
                continue;
            }

            var leftTimeSec = nodes[index - 1].GameTimeSec;
            var rightTimeSec = nodes[index + 1].GameTimeSec;
            if (!TryBisectApproach(nodes, leftTimeSec, rightTimeSec, targetStateAt, out var approach))
            {
                continue;
            }

            if (approach.DistanceM <= thresholdM)
            {
                result.Add(approach);
                if (result.Count >= MaxApproaches)
                {
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Пересечения линии прогноза (абсолютные гелиоцентрические положения узлов) с орбитальной
    /// линией тела — элементами <see cref="OrbitElements"/>, той же параметризацией, что
    /// рисует <c>GameView.DrawBodyOrbits</c>. Время цели при пересечении не учитывается:
    /// важен сам факт и момент прохода корабля через точку по его прогнозу.
    /// </summary>
    public static List<Crossing> FindOrbitCrossings(
        IReadOnlyList<ShipPredictionNode> nodes,
        int lastIndex,
        OrbitElements orbit)
    {
        var result = new List<Crossing>();
        if (nodes.Count < 2 || lastIndex < 1)
        {
            return result;
        }

        var count = Math.Min(lastIndex + 1, nodes.Count);
        var semiMinorM = orbit.SemiMajorAxisM * Math.Sqrt(1 - (orbit.Eccentricity * orbit.Eccentricity));
        var (sinW, cosW) = Math.SinCos(orbit.PeriapsisLongitudeRad);

        // Нормированное уравнение эллипса: центр в (−a·e, 0) перифокала, поворот на ω.
        // f < 0 — внутри орбитальной линии, f > 0 — снаружи, f = 0 — на линии.
        double SignedDistance(Vec2 p)
        {
            var x = (p.X * cosW) + (p.Y * sinW);
            var y = (-p.X * sinW) + (p.Y * cosW);
            var u = (x + (orbit.SemiMajorAxisM * orbit.Eccentricity)) / orbit.SemiMajorAxisM;
            var v = y / semiMinorM;
            return (u * u) + (v * v) - 1;
        }

        var previous = SignedDistance(nodes[0].State.Motion.PositionM);
        for (var index = 1; index < count; index++)
        {
            var current = SignedDistance(nodes[index].State.Motion.PositionM);
            if ((previous < 0 && current > 0) || (previous > 0 && current < 0))
            {
                var timeSec = BisectCrossingTime(nodes, index - 1, SignedDistance);
                result.Add(new Crossing(index, timeSec));
                if (result.Count >= MaxCrossings)
                {
                    break;
                }
            }

            previous = current;
        }

        return result;
    }

    /// <summary>Уточнение минимума: скорость изменения расстояния меняет знак в точке минимума.</summary>
    private static bool TryBisectApproach(
        IReadOnlyList<ShipPredictionNode> nodes,
        double leftTimeSec,
        double rightTimeSec,
        Func<double, BodyState?> targetStateAt,
        out Approach approach)
    {
        var lo = leftTimeSec;
        var hi = rightTimeSec;
        var leftRate = Rate(nodes, lo, targetStateAt);
        var rightRate = Rate(nodes, hi, targetStateAt);
        if (!(leftRate < 0) || !(rightRate > 0))
        {
            approach = default;
            return false;
        }

        for (var iteration = 0; iteration < BisectionIterations; iteration++)
        {
            var mid = lo + ((hi - lo) / 2);
            var rate = Rate(nodes, mid, targetStateAt);
            if (rate < 0)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        var state = Interpolate(nodes, hi, out var nodeIndex);
        var target = targetStateAt(hi);
        if (target is null || state is null)
        {
            approach = default;
            return false;
        }

        var delta = state.Value.PositionM - target.Value.PositionM;
        var relativeVelocity = state.Value.VelocityMS - target.Value.VelocityMS;
        approach = new Approach(nodeIndex, hi, delta.Length, relativeVelocity.Length, target.Value.PositionM);
        return true;
    }

    /// <summary>Скорость изменения расстояния до цели в момент t (линейная интерполяция узлов).</summary>
    private static double Rate(
        IReadOnlyList<ShipPredictionNode> nodes,
        double timeSec,
        Func<double, BodyState?> targetStateAt)
    {
        var state = Interpolate(nodes, timeSec, out _);
        var target = targetStateAt(timeSec);
        if (state is null || target is null)
        {
            return double.NaN;
        }

        var delta = state.Value.PositionM - target.Value.PositionM;
        var relativeVelocity = state.Value.VelocityMS - target.Value.VelocityMS;
        var distance = delta.Length;
        return distance > 0 ? delta.Dot(relativeVelocity) / distance : 0;
    }

    /// <summary>Момент прохождения через смену знака на сегменте между узлами leftIndex и +1.</summary>
    private static double BisectCrossingTime(
        IReadOnlyList<ShipPredictionNode> nodes,
        int leftIndex,
        Func<Vec2, double> signedDistance)
    {
        var lo = 0.0;
        var hi = 1.0;
        var left = nodes[leftIndex];
        var right = nodes[leftIndex + 1];
        var leftIsInside = signedDistance(left.State.Motion.PositionM) < 0;
        for (var iteration = 0; iteration < BisectionIterations; iteration++)
        {
            var mid = (lo + hi) / 2;
            var position = Lerp(left.State.Motion.PositionM, right.State.Motion.PositionM, mid);
            var isInside = signedDistance(position) < 0;
            if (isInside == leftIsInside)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return left.GameTimeSec + ((right.GameTimeSec - left.GameTimeSec) * hi);
    }

    private static Vec2 Lerp(Vec2 a, Vec2 b, double s) => a + ((b - a) * s);

    /// <summary>Линейная интерполяция кинематики корабля; index — левый узел сегмента.</summary>
    private static Kinematic? Interpolate(
        IReadOnlyList<ShipPredictionNode> nodes,
        double timeSec,
        out int index)
    {
        index = 0;
        while (index + 1 < nodes.Count && nodes[index + 1].GameTimeSec <= timeSec)
        {
            index++;
        }

        var left = nodes[index];
        var right = nodes[Math.Min(index + 1, nodes.Count - 1)];
        var span = right.GameTimeSec - left.GameTimeSec;
        var s = span > 0 ? (timeSec - left.GameTimeSec) / span : 0;
        return new Kinematic(
            Lerp(left.State.Motion.PositionM, right.State.Motion.PositionM, s),
            Lerp(left.State.Motion.VelocityMS, right.State.Motion.VelocityMS, s));
    }
}
