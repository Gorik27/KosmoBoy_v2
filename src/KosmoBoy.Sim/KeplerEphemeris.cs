namespace KosmoBoy.Sim;

/// <summary>
/// Аналитические кеплеровские эфемериды: орбитальные элементы тела, среднее движение
/// и решение уравнения Кеплера. Замена на предвычисленную таблицу n-тел — вторая реализация
/// интерфейса <see cref="IEphemeris"/>, а не переделка мира.
/// </summary>
internal sealed class KeplerEphemeris : IEphemeris
{
    private readonly OrbitalBody[] _bodies;

    public KeplerEphemeris(StarSystemDefinition system)
    {
        ArgumentNullException.ThrowIfNull(system);

        _bodies = new OrbitalBody[system.Bodies.Count];
        for (var index = 0; index < system.Bodies.Count; index++)
        {
            _bodies[index] = new OrbitalBody(system.Star.MassKg, system.Bodies[index]);
        }
    }

    public int BodyCount => _bodies.Length;

    public BodyState StateAt(int bodyIndex, double secondsFromEpoch) =>
        _bodies[bodyIndex].StateAt(secondsFromEpoch);

    private sealed class OrbitalBody
    {
        private readonly double _semiMajorAxisM;
        private readonly double _eccentricity;
        private readonly double _cosPeriapsisLongitude;
        private readonly double _sinPeriapsisLongitude;
        private readonly double _meanMotionRadPerSec;
        private readonly double _meanAnomalyAtEpochRad;

        public OrbitalBody(double starMassKg, BodyDefinition body)
        {
            var orbit = body.Orbit;
            var gravitationalParameter = PhysicsConstants.GravitationalConstant * (starMassKg + body.MassKg);
            var periapsis = Math.SinCos(orbit.PeriapsisLongitudeRad);

            _semiMajorAxisM = orbit.SemiMajorAxisM;
            _eccentricity = orbit.Eccentricity;
            _cosPeriapsisLongitude = periapsis.Cos;
            _sinPeriapsisLongitude = periapsis.Sin;
            _meanMotionRadPerSec = OrbitMath.MeanMotion(gravitationalParameter, orbit.SemiMajorAxisM);
            _meanAnomalyAtEpochRad = orbit.MeanAnomalyRad;
        }

        public BodyState StateAt(double secondsFromEpoch)
        {
            // Средняя аномалия приводится к [-π, π]: за долгие прогоны угол не растёт до потери точности.
            var meanAnomaly = Math.IEEERemainder(
                _meanAnomalyAtEpochRad + (_meanMotionRadPerSec * secondsFromEpoch),
                2 * Math.PI);

            return OrbitMath.RelativeState(
                _semiMajorAxisM,
                _eccentricity,
                _cosPeriapsisLongitude,
                _sinPeriapsisLongitude,
                _meanMotionRadPerSec,
                meanAnomaly);
        }
    }
}
