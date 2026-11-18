namespace KosmoBoy.Sim.Tests;

/// <summary>Сравнение углов в градусах с точностью до целого числа оборотов.</summary>
internal static class AngleAssert
{
    /// <summary>
    /// Проверяет равенство углов: разница приводится к (−180°, 180°] и должна быть меньше 1e-6°.
    /// </summary>
    public static void EqualDegrees(double expectedDeg, double actualDeg)
    {
        var deltaDeg = Math.IEEERemainder(actualDeg - expectedDeg, 360);

        Assert.True(
            Math.Abs(deltaDeg) < 1e-6,
            $"ожидался угол {expectedDeg}°, получен {actualDeg}°");
    }
}
