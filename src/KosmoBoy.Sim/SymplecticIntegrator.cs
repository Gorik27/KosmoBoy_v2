namespace KosmoBoy.Sim;

/// <summary>
/// Симплектический интегратор четвёртого порядка (Йошида / Форест — Рут).
/// Композиция трёх шагов «дрейф — толчок — дрейф» с коэффициентами w1, w0, w1;
/// сила считается три раза за шаг, шаг на участке фиксирован.
/// </summary>
internal static class SymplecticIntegrator
{
    private static readonly double CubeRootOfTwo = Math.Cbrt(2);
    private static readonly double W1 = 1.0 / (2.0 - CubeRootOfTwo);
    private static readonly double W0 = -CubeRootOfTwo * W1;

    private static readonly double HalfFirstDrift = 0.5 * W1;
    private static readonly double HalfMiddleDrift = 0.5 * (W1 + W0);

    /// <summary>Продвинуть состояние на шаг <paramref name="stepSec"/> с моментом времени <paramref name="timeSec"/> в начале шага.</summary>
    public static void Step(ref Vec2 positionM, ref Vec2 velocityMS, double timeSec, double stepSec, GravityField field)
    {
        positionM += velocityMS * (HalfFirstDrift * stepSec);
        var time = timeSec + (HalfFirstDrift * stepSec);
        velocityMS += field.Acceleration(positionM, time) * (W1 * stepSec);

        positionM += velocityMS * (HalfMiddleDrift * stepSec);
        time += HalfMiddleDrift * stepSec;
        velocityMS += field.Acceleration(positionM, time) * (W0 * stepSec);

        positionM += velocityMS * (HalfMiddleDrift * stepSec);
        time += HalfMiddleDrift * stepSec;
        velocityMS += field.Acceleration(positionM, time) * (W1 * stepSec);

        positionM += velocityMS * (HalfFirstDrift * stepSec);
    }
}
