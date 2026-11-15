namespace KosmoBoy.Sim;

/// <summary>
/// Суммарное гравитационное поле тел карты. Вклад тела точен внутри
/// <c>R0 = sqrt(μ/ε_a)</c>, плавно гасится полиномом пятой степени (квинтикой) до нуля
/// на <c>R1 = 2·R0</c> и дальше не действует. Квинтика выбрана за то, что её первая и вторая
/// производные на концах равны нулю (гладкость C²): сила не имеет разрывов. Гашение радиальное,
/// поэтому поле остаётся потенциальным и не ломает симплектичность.
/// </summary>
internal sealed class GravityField
{
    private readonly IEphemeris _ephemeris;
    private readonly double _ephemerisOffsetSec;
    private readonly GravitySource _star;
    private readonly GravitySource[] _bodies;

    public GravityField(
        StarSystemDefinition system,
        IEphemeris ephemeris,
        double ephemerisOffsetSec,
        double accelerationBudgetMPerS2)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(ephemeris);

        _ephemeris = ephemeris;
        _ephemerisOffsetSec = ephemerisOffsetSec;
        _star = GravitySource.Of(system.Star.MassKg, accelerationBudgetMPerS2);

        _bodies = new GravitySource[ephemeris.BodyCount];
        for (var index = 0; index < _bodies.Length; index++)
        {
            _bodies[index] = GravitySource.Of(system.Bodies[index].MassKg, accelerationBudgetMPerS2);
        }
    }

    /// <summary>Ускорение от всех тел в точке <paramref name="positionM"/> на игровое время <paramref name="gameTimeSec"/>.</summary>
    public Vec2 Acceleration(Vec2 positionM, double gameTimeSec)
    {
        var acceleration = _star.AccelerationAt(positionM, Vec2.Zero);

        var ephemerisTime = gameTimeSec + _ephemerisOffsetSec;
        for (var index = 0; index < _bodies.Length; index++)
        {
            var bodyPosition = _ephemeris.StateAt(index, ephemerisTime).PositionM;
            acceleration += _bodies[index].AccelerationAt(positionM, bodyPosition);
        }

        return acceleration;
    }

    /// <summary>Вклад одного тела: <c>μ</c> и радиус начала гашения.</summary>
    private readonly record struct GravitySource(double GravitationalParameter, double DampingRadius)
    {
        public static GravitySource Of(double massKg, double accelerationBudgetMPerS2) =>
            new(
                PhysicsConstants.GravitationalConstant * massKg,
                Math.Sqrt(PhysicsConstants.GravitationalConstant * massKg / accelerationBudgetMPerS2));

        public Vec2 AccelerationAt(Vec2 positionM, Vec2 bodyPositionM)
        {
            var delta = bodyPositionM - positionM;
            var distance = delta.Length;
            if (distance <= 0)
            {
                return Vec2.Zero;
            }

            if (distance >= 2 * DampingRadius)
            {
                return Vec2.Zero;
            }

            var factor = distance <= DampingRadius
                ? 1.0
                : Quintic((distance - DampingRadius) / DampingRadius);

            return delta * (GravitationalParameter * factor / (distance * distance * distance));
        }

        /// <summary>Квинтика: 1 в нуле, 0 в единице, первая и вторая производные на концах равны нулю.</summary>
        private static double Quintic(double value)
        {
            var square = value * value;
            var cube = square * value;
            return 1 - (10 * cube) + (15 * square * square) - (6 * square * cube);
        }
    }
}
