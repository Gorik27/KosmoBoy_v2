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

    /// <summary>Скорость света в вакууме, м/с: задаёт задержку наблюдения и квант дальних сенсоров.</summary>
    public const double SpeedOfLightMS = 299_792_458;

    /// <summary>Постоянная Больцмана, Дж/К: переводит шумовую температуру приёмника в мощность шума.</summary>
    public const double BoltzmannConstantJPerK = 1.380649e-23;

    /// <summary>
    /// Светимость звезды по умолчанию, Вт: значение для карты, где <c>luminosity_w</c> не задано.
    /// Постоянная относится к звезде вообще, а не к Солнечной системе; конкретная карта может
    /// задать своё число.
    /// </summary>
    public const double DefaultStarLuminosityW = 3.828e26;
}
