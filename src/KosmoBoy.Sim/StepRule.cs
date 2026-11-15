namespace KosmoBoy.Sim;

/// <summary>
/// Правило шага: <c>dt = min(κ / max_i ω_i, предел шага)</c>, где <c>ω_i = sqrt(μ_i / r_i³)</c> —
/// угловая скорость круговой орбиты у тела i. Шаг зависит только от состояния и времени,
/// а не от множителя ускорения и не от того, как часто клиент спрашивает состояние.
/// Правило одно для мира и для предрасчёта: иначе прогноз и мир разошлись бы по построению.
/// </summary>
internal sealed class StepRule
{
    private readonly StarSystemDefinition _system;
    private readonly IEphemeris _ephemeris;
    private readonly double _ephemerisOffsetSec;
    private readonly double _kappa;
    private readonly double _maxStepSec;
    private readonly double _minimumStepSec;

    public StepRule(
        StarSystemDefinition system,
        IEphemeris ephemeris,
        double ephemerisOffsetSec,
        double kappa,
        double maxStepSec,
        double minimumStepSec)
    {
        _system = system;
        _ephemeris = ephemeris;
        _ephemerisOffsetSec = ephemerisOffsetSec;
        _kappa = kappa;
        _maxStepSec = maxStepSec;
        _minimumStepSec = minimumStepSec;
    }

    /// <summary>Шаг от состояния <paramref name="state"/> на игровое время <paramref name="gameTimeSec"/>.</summary>
    public double Choose(ProbeState state, double gameTimeSec) => Choose(state.PositionM, gameTimeSec);

    /// <summary>Шаг от положения <paramref name="positionM"/> на игровое время <paramref name="gameTimeSec"/>.</summary>
    public double Choose(Vec2 positionM, double gameTimeSec)
    {
        var position = positionM;
        var ephemerisTime = gameTimeSec + _ephemerisOffsetSec;
        var maxAngularRate = AngularRate(_system.Star.MassKg, _system.Star.RadiusM, position.Length);

        for (var index = 0; index < _ephemeris.BodyCount; index++)
        {
            var body = _system.Bodies[index];
            var distance = position.DistanceTo(_ephemeris.StateAt(index, ephemerisTime).PositionM);
            maxAngularRate = Math.Max(maxAngularRate, AngularRate(body.MassKg, body.RadiusM, distance));
        }

        if (!(maxAngularRate > 0) || !double.IsFinite(maxAngularRate))
        {
            return _maxStepSec;
        }

        return Math.Max(_minimumStepSec, Math.Min(_kappa / maxAngularRate, _maxStepSec));
    }

    /// <summary>Угловая скорость круговой орбиты у тела; внутри радиуса тела расстояние не уменьшается.</summary>
    private static double AngularRate(double massKg, double radiusM, double distanceM)
    {
        var distance = Math.Max(distanceM, radiusM);
        var gravitationalParameter = PhysicsConstants.GravitationalConstant * massKg;
        return Math.Sqrt(gravitationalParameter / (distance * distance * distance));
    }
}
