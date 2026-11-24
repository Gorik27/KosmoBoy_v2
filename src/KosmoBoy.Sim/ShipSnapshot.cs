namespace KosmoBoy.Sim;

/// <summary>
/// Производные характеристики корабля для панелей и отчёта: масса, запасы, Δv, тяга и момент
/// инерции. Считаются из загрузки и состояния, поэтому не входят в состояние мира отдельно.
/// </summary>
public sealed record ShipPerformance
{
    /// <summary>Текущая масса: сухая, запасы и боеприпасы, кг.</summary>
    public required double WetMassKg { get; init; }

    /// <summary>Сухая масса без топлива, RCS-топлива и боеприпасов, кг.</summary>
    public required double DryMassKg { get; init; }

    /// <summary>Масса боекомплекта, кг.</summary>
    public required double AmmoMassKg { get; init; }

    /// <summary>Приманки в отстрельщиках, штук.</summary>
    public required int DecoyCount { get; init; }

    /// <summary>Масса оставшихся приманок, кг.</summary>
    public required double DecoyMassKg { get; init; }

    /// <summary>Остаток маршевого топлива, кг.</summary>
    public required double MainPropellantKg { get; init; }

    /// <summary>Ёмкость маршевых баков, кг.</summary>
    public required double MainPropellantCapacityKg { get; init; }

    /// <summary>Остаток RCS-топлива, кг.</summary>
    public required double RcsPropellantKg { get; init; }

    /// <summary>Ёмкость баков RCS, кг.</summary>
    public required double RcsPropellantCapacityKg { get; init; }

    /// <summary>Запас Δv с предположением, что сбрасываемые баки сбрасываются после выработки, м/с.</summary>
    public required double DeltaVWithJettisonMS { get; init; }

    /// <summary>Запас Δv без сбросов, м/с.</summary>
    public required double DeltaVWithoutJettisonMS { get; init; }

    /// <summary>Время работы на полной тяге на остатке маршевого топлива, с.</summary>
    public required double FullThrustTimeSec { get; init; }

    /// <summary>Ускорение на полной тяге при текущей массе, м/с².</summary>
    public required double FullThrustAccelerationMPerS2 { get; init; }

    /// <summary>Тяга всех маршевых двигателей на полной тяге, Н.</summary>
    public required double ThrustN { get; init; }

    /// <summary>Расход маршевого топлива на полной тяге, кг/с.</summary>
    public required double MainMassFlowKgPerSec { get; init; }

    /// <summary>Момент инерции <c>I = m·r_g²</c>, кг·м².</summary>
    public required double MomentOfInertiaKgM2 { get; init; }

    /// <summary>Тяга на текущем режиме, Н; без работающего двигателя — 0.</summary>
    public required double CurrentThrustN { get; init; }

    /// <summary>Текущее ускорение от тяги при текущей массе, м/с²; без двигателя — 0.</summary>
    public required double CurrentAccelerationMPerS2 { get; init; }

    /// <summary>Момент RCS на полной тяге, Н·м.</summary>
    public required double RcsTorqueNm { get; init; }

    /// <summary>Момент гиродина, Н·м; гиродина в загрузке нет — 0 (тикет 69).</summary>
    public required double GyroTorqueNm { get; init; }

    /// <summary>Переключатель RCS включён: RCS добавляет свой момент к гиродину (тикет 69).</summary>
    public required bool RcsEnabled { get; init; }

    /// <summary>Расход RCS-топлива на единицу момента, кг/(с·Н·м).</summary>
    public required double RcsMassFlowKgPerSecPerNm { get; init; }

    /// <summary>Стоимость разворота корпуса на 180° в RCS-топливе, кг.</summary>
    public required double RcsHalfTurnPropellantKg { get; init; }

    /// <summary>Сколько разворотов на 180° хватит остатка RCS-топлива.</summary>
    public required double RcsHalfTurnCount { get; init; }

    /// <summary>Предел перегрузки по конструкции; этап 2–3 тикета 04, сейчас не действует.</summary>
    public double? HullStructuralGLimit { get; init; }

    /// <summary>Предел перегрузки экипажа; этап 2–3 тикета 04, сейчас не действует.</summary>
    public double? HullCrewGLimit { get; init; }

    /// <summary>Предел непрерывной работы двигателя, с; этап 2–3, сейчас не действует.</summary>
    public double? EngineMaxContinuousSec { get; init; }

    /// <summary>Назначенный ресурс двигателя, с; этап 2–3, сейчас не действует.</summary>
    public double? EngineLifeSec { get; init; }

    /// <summary>Самая низкая предельная температура среди модулей, К; этап 3, сейчас не действует.</summary>
    public double? MaxTemperatureK { get; init; }

    /// <summary>Перегрузка на полной тяге в единицах g₀.</summary>
    public double LoadFactor => FullThrustAccelerationMPerS2 / PhysicsConstants.StandardGravity;
}

/// <summary>Бак в снимке: параметры модуля и текущий запас.</summary>
public sealed record TankSnapshot
{
    public required int Index { get; init; }

    public required string ModuleId { get; init; }

    public required string Name { get; init; }

    public required string Propellant { get; init; }

    public required double FillKg { get; init; }

    public required double CapacityKg { get; init; }

    public required double DryMassKg { get; init; }

    public required bool Jettisonable { get; init; }

    public required bool Jettisoned { get; init; }
}

/// <summary>Корабль в снимке мира: состояние, параметры загрузки и производные величины.</summary>
public sealed record ShipSnapshot
{
    public required ShipState State { get; init; }

    /// <summary>Идентификатор загрузки из данных, например <c>korvet</c>.</summary>
    public required string ShipId { get; init; }

    public required string ShipName { get; init; }

    /// <summary>Отпечаток определения корабля вместе с прикреплёнными модулями.</summary>
    public required string DefinitionFingerprint { get; init; }

    public required IReadOnlyList<TankSnapshot> Tanks { get; init; }

    public required ShipPerformance Performance { get; init; }

    /// <summary>Тело с наибольшим гравитационным ускорением в точке корабля.</summary>
    public required string DominantBodyId { get; init; }

    /// <summary>
    /// Вектор состояния относительно доминирующего тела — тот, из которого считаются элементы
    /// орбиты. Панель «Навигация» показывает его как «вектор состояния», не трогая эфемериды.
    /// </summary>
    public required ProbeState RelativeState { get; init; }

    public required ShipOrbit Orbit { get; init; }

    /// <summary>
    /// Гелиоцентрическая орбита корабля относительно звезды карты, тем же расчётом элементов
    /// из вектора состояния. Горизонт прогноза интерфейса выбирает по ней, когда орбита вокруг
    /// доминирующего тела незамкнута, а корабль ещё связан со звездой (тикет 53). Звезда
    /// неподвижна в начале инерциальной системы, поэтому состояние относительно нее —
    /// абсолютное состояние корабля.
    /// </summary>
    public required ShipOrbit SolarOrbit { get; init; }
}
