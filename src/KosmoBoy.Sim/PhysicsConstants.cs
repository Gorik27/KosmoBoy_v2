namespace KosmoBoy.Sim;

/// <summary>
/// Физические постоянные. Именованных констант Солнечной системы здесь нет и быть не должно:
/// массы, радиусы и орбиты тел приходят из данных карты.
/// </summary>
internal static class PhysicsConstants
{
    /// <summary>Гравитационная постоянная, м³/(кг·с²).</summary>
    public const double GravitationalConstant = 6.6743e-11;

    /// <summary>Стандартное ускорение свободного падения g₀, м/с²: переводит Isp в скорость истечения.</summary>
    public const double StandardGravity = 9.80665;
}
