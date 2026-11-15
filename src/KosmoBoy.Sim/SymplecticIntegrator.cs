namespace KosmoBoy.Sim;

/// <summary>
/// Тяга маршевого двигателя на участке шага. Тяга направлена по оси корпуса, масса падает
/// с постоянным расходом, поэтому ускорение на каждом толчке считается по массе в его момент,
/// а не по массе в начале шага: иначе Δv за длинный прожиг вышел бы меньше Циолковского.
/// Угловая скорость поворачивает ось корпуса, если автопилот ещё доворачивает во время тяги.
/// </summary>
internal readonly record struct ThrustSegment(
    double DirectionRad,
    double AngularVelocityRadPerSec,
    double ThrustN,
    double Mass0Kg,
    double MassFlowKgPerSec,
    double ActiveDurationSec)
{
    /// <summary>Ускорение тяги через <paramref name="offsetSec"/> секунд от начала шага.</summary>
    public Vec2 AccelerationAt(double offsetSec)
    {
        if (offsetSec < 0 || offsetSec > ActiveDurationSec || !(ThrustN > 0))
        {
            return Vec2.Zero;
        }

        var massKg = Mass0Kg - (MassFlowKgPerSec * offsetSec);
        if (!(massKg > 0))
        {
            return Vec2.Zero;
        }

        var angleRad = DirectionRad + (AngularVelocityRadPerSec * offsetSec);
        var (sine, cosine) = Math.SinCos(angleRad);

        return new Vec2(cosine, sine) * (ThrustN / massKg);
    }
}

/// <summary>
/// Симплектический интегратор четвёртого порядка (Йошида / Форест — Рут).
/// Композиция трёх шагов «дрейф — толчок — дрейф» с коэффициентами w1, w0, w1;
/// сила считается три раза за шаг, шаг на участке фиксирован. Тяга входит как внешняя сила
/// в те же толчки, поэтому шаг остаётся тем же, что и без двигателя.
/// </summary>
internal static class SymplecticIntegrator
{
    private static readonly double CubeRootOfTwo = Math.Cbrt(2);
    private static readonly double W1 = 1.0 / (2.0 - CubeRootOfTwo);
    private static readonly double W0 = -CubeRootOfTwo * W1;

    private static readonly double HalfFirstDrift = 0.5 * W1;
    private static readonly double HalfMiddleDrift = 0.5 * (W1 + W0);

    /// <summary>Продвинуть состояние на шаг <paramref name="stepSec"/> с моментом времени <paramref name="timeSec"/> в начале шага.</summary>
    public static void Step(ref Vec2 positionM, ref Vec2 velocityMS, double timeSec, double stepSec, GravityField field) =>
        Step(ref positionM, ref velocityMS, timeSec, stepSec, field, thrust: null);

    /// <summary>
    /// Продвинуть состояние на шаг с тягой <paramref name="thrust"/>; тяга может действовать
    /// только часть шага — тогда остаток шага идёт по инерции.
    /// </summary>
    public static void Step(
        ref Vec2 positionM,
        ref Vec2 velocityMS,
        double timeSec,
        double stepSec,
        GravityField field,
        ThrustSegment? thrust)
    {
        positionM += velocityMS * (HalfFirstDrift * stepSec);
        var time = timeSec + (HalfFirstDrift * stepSec);
        velocityMS += Acceleration(positionM, time, timeSec, field, thrust) * (W1 * stepSec);

        positionM += velocityMS * (HalfMiddleDrift * stepSec);
        time += HalfMiddleDrift * stepSec;
        velocityMS += Acceleration(positionM, time, timeSec, field, thrust) * (W0 * stepSec);

        positionM += velocityMS * (HalfMiddleDrift * stepSec);
        time += HalfMiddleDrift * stepSec;
        velocityMS += Acceleration(positionM, time, timeSec, field, thrust) * (W1 * stepSec);

        positionM += velocityMS * (HalfFirstDrift * stepSec);
    }

    private static Vec2 Acceleration(
        Vec2 positionM,
        double timeSec,
        double stepStartTimeSec,
        GravityField field,
        ThrustSegment? thrust)
    {
        var acceleration = field.Acceleration(positionM, timeSec);
        if (thrust is { } segment)
        {
            acceleration += segment.AccelerationAt(timeSec - stepStartTimeSec);
        }

        return acceleration;
    }
}
