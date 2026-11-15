namespace KosmoBoy.Sim;

/// <summary>
/// Кеплерово движение по эллиптическим элементам в плоскости.
/// Ровно один закон движения для аналитических эфемерид и для авторского описания стартовых состояний.
/// </summary>
internal static class OrbitMath
{
    private const int MaxKeplerIterations = 30;
    private const double KeplerTolerance = 1e-14;

    /// <summary>
    /// Вектор состояния относительно притягивающего центра. Долгота перицентра и истинная аномалия
    /// отсчитываются от оси +X; наклонения нет, все тела сведены в одну плоскость.
    /// </summary>
    public static BodyState RelativeState(
        double semiMajorAxisM,
        double eccentricity,
        double cosPeriapsisLongitude,
        double sinPeriapsisLongitude,
        double meanMotionRadPerSec,
        double meanAnomalyRad)
    {
        var eccentricAnomaly = SolveEccentricAnomaly(meanAnomalyRad, eccentricity);
        var (sine, cosine) = Math.SinCos(eccentricAnomaly);
        var minorFactor = Math.Sqrt(1 - (eccentricity * eccentricity));

        var xPerifocal = semiMajorAxisM * (cosine - eccentricity);
        var yPerifocal = semiMajorAxisM * minorFactor * sine;

        var anomalyRate = meanMotionRadPerSec / (1 - (eccentricity * cosine));
        var vxPerifocal = -semiMajorAxisM * sine * anomalyRate;
        var vyPerifocal = semiMajorAxisM * minorFactor * cosine * anomalyRate;

        return new BodyState(
            new Vec2(
                (xPerifocal * cosPeriapsisLongitude) - (yPerifocal * sinPeriapsisLongitude),
                (xPerifocal * sinPeriapsisLongitude) + (yPerifocal * cosPeriapsisLongitude)),
            new Vec2(
                (vxPerifocal * cosPeriapsisLongitude) - (vyPerifocal * sinPeriapsisLongitude),
                (vxPerifocal * sinPeriapsisLongitude) + (vyPerifocal * cosPeriapsisLongitude)));
    }

    /// <summary>
    /// Решение уравнения Кеплера <c>E − e·sin E = M</c> методом Ньютона.
    /// Начальное приближение — только от M и e, без памяти о прошлых вызовах: результат
    /// не зависит от того, какие ещё точки эфемерид спрашивали раньше.
    /// Для почти параболических орбит, где Ньютон может разойтись, — страховка делением пополам.
    /// </summary>
    public static double SolveEccentricAnomaly(double meanAnomalyRad, double eccentricity)
    {
        var estimate = meanAnomalyRad + (eccentricity * Math.Sin(meanAnomalyRad));
        for (var iteration = 0; iteration < MaxKeplerIterations; iteration++)
        {
            var (sine, cosine) = Math.SinCos(estimate);
            var residual = estimate - (eccentricity * sine) - meanAnomalyRad;
            var derivative = 1 - (eccentricity * cosine);
            if (Math.Abs(derivative) < 1e-12)
            {
                break;
            }

            var delta = residual / derivative;
            estimate -= delta;

            if (Math.Abs(delta) < KeplerTolerance)
            {
                return estimate;
            }
        }

        return SolveByBisection(meanAnomalyRad, eccentricity);
    }

    /// <summary>
    /// Корень на отрезке <c>[M − e, M + e]</c>: функция монотонна, а на концах отрезка
    /// принимает значения разных знаков при любом <c>0 ≤ e &lt; 1</c>.
    /// </summary>
    private static double SolveByBisection(double meanAnomalyRad, double eccentricity)
    {
        var low = meanAnomalyRad - eccentricity;
        var high = meanAnomalyRad + eccentricity;

        for (var iteration = 0; iteration < 200; iteration++)
        {
            var middle = 0.5 * (low + high);
            var residual = middle - (eccentricity * Math.Sin(middle)) - meanAnomalyRad;

            if (residual > 0)
            {
                high = middle;
            }
            else
            {
                low = middle;
            }
        }

        return 0.5 * (low + high);
    }

    /// <summary>Среднее движение эллиптической орбиты, рад/с.</summary>
    public static double MeanMotion(double gravitationalParameterMPerS2, double semiMajorAxisM) =>
        Math.Sqrt(gravitationalParameterMPerS2 / (semiMajorAxisM * semiMajorAxisM * semiMajorAxisM));
}
