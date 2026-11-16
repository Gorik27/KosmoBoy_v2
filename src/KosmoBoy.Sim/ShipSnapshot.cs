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

    public required ShipOrbit Orbit { get; init; }
}
