namespace KosmoBoy.Sim;

/// <summary>
/// Событийная функция минимального сближения: <c>g(t) = (Δr · Δv) / |Δr|</c> — скорость изменения
/// расстояния до тела. Смена знака с минуса на плюс означает, что расстояние перестало убывать
/// и начало расти, то есть наступило минимальное сближение. Корень ищется делением пополам
/// на участке между узлами: шаг дробится под событие, а не проверяется «попало ли событие
/// в границы шага» — при шаге в часы так события проскакивают.
///
/// Внутри шага берётся несколько проб: две соседние пробы со сменой знака ограничивают корень,
/// а проверка впадины отсекает вырожденный случай почти постоянного расстояния (круговая орбита),
/// где смена знака — только численный шум.
/// </summary>
internal static class ClosestApproachEvent
{
    private const int SamplesPerStep = 8;

    /// <summary>Впадина меньше этой доли расстояния считается численным шумом, а не событием.</summary>
    private const double MinimumDipRelative = 1e-10;

    /// <summary>
    /// Найти минимальное сближение с телом внутри шага [<paramref name="startTimeSec"/>;
    /// <paramref name="endTimeSec"/>]. Событие на самом конце шага возвращается на границе,
    /// у самого начала — не возвращается: его уже записал предыдущий шаг.
    ///
    /// <paramref name="propagate"/> продвигает состояние от начала шага на заданное время тем же
    /// способом, каким считался сам шаг: у пробного тела это <see cref="OrbitPropagator"/>,
    /// у корабля — <see cref="ShipDynamics"/> с уже запланированным маневром. Иначе пробы внутри
    /// шага принадлежали бы другому семейству траекторий, и корень искали бы не там.
    /// </summary>
    public static ClosestApproach? Find(
        ProbeState startState,
        double startTimeSec,
        ProbeState endState,
        double endTimeSec,
        EventBody body,
        Func<EventBody, double, BodyState> bodyStateAt,
        Func<ProbeState, double, double, ProbeState> propagate,
        double toleranceSec)
    {
        if (!(endTimeSec > startTimeSec))
        {
            return null;
        }

        // Пробы берутся тем же шагом от начала шага: проба — не интерполяция, поэтому
        // пределы корня принадлежат тому же семейству траекторий, что и деление пополам.
        if (SampleStep(startState, startTimeSec, endState, endTimeSec, body, bodyStateAt, propagate)
            is not { } samples)
        {
            return null;
        }

        for (var index = 0; index < SamplesPerStep; index++)
        {
            var leftRate = samples.Rates[index];
            var rightRate = samples.Rates[index + 1];
            if (!(leftRate < 0) || !(rightRate >= 0))
            {
                continue;
            }

            var leftTimeSec = samples.Times[index];
            var rightTimeSec = samples.Times[index + 1];
            var spanSec = rightTimeSec - leftTimeSec;
            if (!(spanSec > 0))
            {
                continue;
            }

            // Оценка впадины по квадратичной модели расстояния: у настоящего минимума вторая
            // производная положительна, а расстояние в пробах заметно больше вершины.
            var acceleration = (rightRate - leftRate) / spanSec;
            if (!(acceleration > 0))
            {
                continue;
            }

            var turningTimeSec = leftTimeSec - (leftRate / acceleration);
            if (turningTimeSec < leftTimeSec || turningTimeSec > rightTimeSec)
            {
                continue;
            }

            var offsetSec = turningTimeSec - leftTimeSec;
            var turningDistanceM = samples.Distances[index] + (leftRate * offsetSec)
                + (0.5 * acceleration * offsetSec * offsetSec);
            if (!(turningDistanceM > 0)
                || !IsVisibleDip(samples.Distances[index], samples.Distances[index + 1], turningDistanceM))
            {
                continue;
            }

            var candidate = Bisect(
                startState,
                startTimeSec,
                leftTimeSec,
                rightTimeSec,
                body,
                bodyStateAt,
                propagate,
                toleranceSec);
            if (candidate is not { } approach
                || !IsVisibleDip(samples.Distances[index], samples.Distances[index + 1], approach.DistanceM))
            {
                continue;
            }

            // Корень у самого конца шага записывается на границе, иначе следующий шаг начнётся
            // сразу за событием и смены знака уже не увидит.
            if (endTimeSec - approach.GameTimeSec <= toleranceSec)
            {
                return new ClosestApproach(endTimeSec, endState, samples.Distances[SamplesPerStep]);
            }

            if (!(approach.GameTimeSec > startTimeSec))
            {
                continue;
            }

            return approach;
        }

        return null;
    }

    /// <summary>Пробы шага: моменты, скорость изменения расстояния и само расстояние в каждой пробе.</summary>
    private static (double[] Times, double[] Rates, double[] Distances)? SampleStep(
        ProbeState startState,
        double startTimeSec,
        ProbeState endState,
        double endTimeSec,
        EventBody body,
        Func<EventBody, double, BodyState> bodyStateAt,
        Func<ProbeState, double, double, ProbeState> propagate)
    {
        var stepSec = endTimeSec - startTimeSec;
        var times = new double[SamplesPerStep + 1];
        var rates = new double[SamplesPerStep + 1];
        var distances = new double[SamplesPerStep + 1];

        for (var index = 0; index <= SamplesPerStep; index++)
        {
            var timeSec = index switch
            {
                0 => startTimeSec,
                SamplesPerStep => endTimeSec,
                _ => startTimeSec + (stepSec * index / SamplesPerStep),
            };
            var state = index switch
            {
                0 => startState,
                SamplesPerStep => endState,
                _ => propagate(startState, startTimeSec, timeSec - startTimeSec),
            };

            var (rate, distance) = Evaluate(state, timeSec, body, bodyStateAt);
            if (!double.IsFinite(rate) || !double.IsFinite(distance))
            {
                return null;
            }

            times[index] = timeSec;
            rates[index] = rate;
            distances[index] = distance;
        }

        return (times, rates, distances);
    }

    /// <summary>
    /// Видна ли впадина на фоне расстояния в пробах: шум почти постоянного расстояния сюда не проходит.
    /// </summary>
    private static bool IsVisibleDip(double leftDistanceM, double rightDistanceM, double bottomDistanceM)
    {
        var scaleM = Math.Max(leftDistanceM, rightDistanceM) * MinimumDipRelative;
        return Math.Max(leftDistanceM - bottomDistanceM, rightDistanceM - bottomDistanceM) > scaleM;
    }

    /// <summary>
    /// Деление пополам до точности события; <c>g</c> слева отрицательна, справа неотрицательна.
    /// Событием считается правая граница: тогда следующий шаг начинается там, где расстояние уже
    /// растёт, и то же событие не находится второй раз.
    /// </summary>
    private static ClosestApproach? Bisect(
        ProbeState startState,
        double startTimeSec,
        double leftTimeSec,
        double rightTimeSec,
        EventBody body,
        Func<EventBody, double, BodyState> bodyStateAt,
        Func<ProbeState, double, double, ProbeState> propagate,
        double toleranceSec)
    {
        while (rightTimeSec - leftTimeSec > toleranceSec)
        {
            var middleTimeSec = leftTimeSec + ((rightTimeSec - leftTimeSec) / 2);
            var middleState = propagate(startState, startTimeSec, middleTimeSec - startTimeSec);
            var (rate, distance) = Evaluate(middleState, middleTimeSec, body, bodyStateAt);
            if (!double.IsFinite(rate) || !double.IsFinite(distance))
            {
                return null;
            }

            if (rate < 0)
            {
                leftTimeSec = middleTimeSec;
            }
            else
            {
                rightTimeSec = middleTimeSec;
            }
        }

        var eventState = propagate(startState, startTimeSec, rightTimeSec - startTimeSec);
        var (_, eventDistanceM) = Evaluate(eventState, rightTimeSec, body, bodyStateAt);
        if (!double.IsFinite(eventDistanceM))
        {
            return null;
        }

        return new ClosestApproach(rightTimeSec, eventState, eventDistanceM);
    }

    /// <summary>Скорость изменения расстояния и само расстояние до тела в этот момент.</summary>
    private static (double Rate, double Distance) Evaluate(
        ProbeState state,
        double gameTimeSec,
        EventBody body,
        Func<EventBody, double, BodyState> bodyStateAt)
    {
        var bodyState = bodyStateAt(body, gameTimeSec);
        var delta = state.PositionM - bodyState.PositionM;
        var relativeVelocity = state.VelocityMS - bodyState.VelocityMS;
        var distance = delta.Length;

        return (distance > 0 ? delta.Dot(relativeVelocity) / distance : 0, distance);
    }

    /// <summary>Найденное сближение: момент, состояние объекта и расстояние до тела.</summary>
    internal readonly record struct ClosestApproach(double GameTimeSec, ProbeState State, double DistanceM);
}
