namespace KosmoBoy.Sim;

/// <summary>
/// Разобранная загрузка корабля: экземпляры баков, двигатели, RCS, пусковые и правила массы.
/// Все числа выводятся из данных: масса, Δv по Циолковскому, время работы на полной тяге,
/// момент инерции <c>I = m·r_g²</c> и расход RCS. Порядок баков — рантайм-параметр,
/// баки одного типа расходуются по порядку и могут сбрасываться.
/// </summary>
internal sealed class ShipModel
{
    private readonly ShipTank[] _tanks;
    private readonly ShipEngine[] _engines;
    private readonly ShipLauncher[] _launchers;
    private readonly double _hullDryMassKg;
    private readonly double _moduleDryMassKg;

    public ShipModel(ShipDefinition definition, double attitudeInertiaDivisor)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!double.IsFinite(attitudeInertiaDivisor) || attitudeInertiaDivisor < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(attitudeInertiaDivisor),
                attitudeInertiaDivisor,
                "Множитель инерции поворота должен быть конечным числом не меньше 1.");
        }

        Definition = definition;
        AttitudeInertiaDivisor = attitudeInertiaDivisor;
        _hullDryMassKg = definition.Hull.DryMassKg;

        var tanks = new List<ShipTank>();
        var engines = new List<ShipEngine>();
        var launchers = new List<ShipLauncher>();
        var decoyLaunchers = new List<ShipDecoyLauncher>();
        ShipRcs? rcs = null;
        double gyroTorqueNm = 0;
        ModuleDefinition? sensorModule = null;
        var sensorCount = 0;
        var radiatorHeatRejectionW = 0.0;
        var moduleDryMassKg = 0.0;
        double? engineMaxContinuousSec = null;
        double? engineLifeSec = null;
        double? maxTemperatureK = null;

        foreach (var entry in definition.Loadout)
        {
            var module = definition.Modules[entry.ModuleId];
            moduleDryMassKg += module.DryMassKg * entry.Count;
            radiatorHeatRejectionW += (module.HeatRejectionW ?? 0) * entry.Count;
            maxTemperatureK = MinimumLimit(maxTemperatureK, module.MaxTemperatureK);

            switch (module.Kind)
            {
                case ModuleKind.Tank:
                    for (var index = 0; index < entry.Count; index++)
                    {
                        tanks.Add(new ShipTank(
                            module.Id,
                            module.Name,
                            module.DryMassKg,
                            module.Propellant!,
                            module.CapacityKg!.Value,
                            module.FillKg ?? module.CapacityKg!.Value,
                            module.Jettisonable));
                    }

                    break;

                case ModuleKind.Engine:
                    engines.Add(new ShipEngine(
                        module.Id,
                        module.Propellant!,
                        module.ThrustN!.Value,
                        module.IspS!.Value,
                        module.ThrottleMin ?? 0,
                        entry.Count));
                    engineMaxContinuousSec = MinimumLimit(engineMaxContinuousSec, module.EngineMaxContinuousSec);
                    engineLifeSec = MinimumLimit(engineLifeSec, module.EngineLifeSec);
                    break;

                case ModuleKind.Rcs:
                    rcs = rcs is null
                        ? new ShipRcs(
                            module.Id,
                            module.Propellant!,
                            module.TorqueNm!.Value * entry.Count,
                            module.ArmM!.Value,
                            module.IspS!.Value,
                            module.ThrustN ?? 0,
                            entry.Count)
                        : rcs.Add(module, entry.Count);
                    break;

                case ModuleKind.Gyro:
                    gyroTorqueNm += module.TorqueNm!.Value * entry.Count;
                    break;

                case ModuleKind.Launcher:
                    launchers.Add(new ShipLauncher(
                        module.Id,
                        module.MissileMassKg!.Value,
                        module.MissileCapacity!.Value,
                        entry.Count));
                    break;

                case ModuleKind.DecoyLauncher:
                    decoyLaunchers.Add(new ShipDecoyLauncher(
                        module.Id,
                        module.Decoy!,
                        module.Decoy!.Capacity,
                        entry.Count));
                    break;

                case ModuleKind.Sensor:
                    sensorCount += entry.Count;
                    sensorModule = module;
                    break;
            }
        }

        _tanks = [.. tanks];
        _engines = [.. engines];
        _launchers = [.. launchers];
        _moduleDryMassKg = moduleDryMassKg;
        EngineMaxContinuousSec = engineMaxContinuousSec;
        EngineLifeSec = engineLifeSec;
        MaxTemperatureK = maxTemperatureK;

        if (_engines.Length == 0)
        {
            throw new ContentFormatException($"У корабля «{definition.Id}» нет маршевого двигателя.");
        }

        Rcs = rcs ?? throw new ContentFormatException($"У корабля «{definition.Id}» нет модуля RCS.");
        GyroTorqueNm = gyroTorqueNm;

        var mainPropellant = _engines[0].Propellant;
        foreach (var engine in _engines)
        {
            if (!string.Equals(engine.Propellant, mainPropellant, StringComparison.Ordinal))
            {
                throw new ContentFormatException(
                    $"У корабля «{definition.Id}» двигатели с разными типами топлива: «{mainPropellant}» и «{engine.Propellant}». " +
                    "Первая версия считает одну маршевую ступень с одним типом топлива.");
            }
        }

        MainPropellant = mainPropellant;

        if (!_tanks.Any(tank => string.Equals(tank.Propellant, MainPropellant, StringComparison.Ordinal)))
        {
            throw new ContentFormatException(
                $"У корабля «{definition.Id}» нет бака с топливом «{MainPropellant}» для двигателя.");
        }

        if (!_tanks.Any(tank => string.Equals(tank.Propellant, Rcs.Propellant, StringComparison.Ordinal)))
        {
            throw new ContentFormatException(
                $"У корабля «{definition.Id}» нет бака с топливом «{Rcs.Propellant}» для RCS.");
        }

        if (sensorCount > 1)
        {
            throw new ContentFormatException(
                $"У корабля «{definition.Id}» больше одного сенсорного модуля: первая версия считает один сенсор.");
        }

        Sensor = sensorModule is null
            ? null
            : new SensorSuite(sensorModule.Channels!, sensorModule.Tracking!);
        Signature = new ShipSignature(definition.Signature ?? SignatureDefinition.Default, radiatorHeatRejectionW);

        TankCount = _tanks.Length;
        InitialTankOrder = definition.TankOrder?.ToArray() ?? [.. Enumerable.Range(0, TankCount)];

        MainThrustN = _engines.Sum(engine => engine.ThrustN * engine.Count);
        MainMassFlowKgPerSec = _engines.Sum(
            engine => engine.ThrustN * engine.Count / (engine.IspS * PhysicsConstants.StandardGravity));
        IspEffectiveS = MainMassFlowKgPerSec > 0
            ? MainThrustN / (MainMassFlowKgPerSec * PhysicsConstants.StandardGravity)
            : 0;
        ThrottleMin = _engines.Length == 0 ? 0 : _engines.Max(engine => engine.ThrottleMin);

        AmmoCount = _launchers.Sum(launcher => launcher.Capacity * launcher.Count);
        AmmoMassKg = _launchers.Sum(
            launcher => launcher.MissileMassKg * launcher.Capacity * launcher.Count);

        var missileMasses = _launchers
            .Select(launcher => launcher.MissileMassKg)
            .Distinct()
            .ToArray();
        if (missileMasses.Length > 1)
        {
            throw new ContentFormatException(
                $"У корабля «{definition.Id}» пусковые с ракетами разной массы: первая версия считает боекомплект одним типом ракет.");
        }

        AmmoMassPerMissileKg = missileMasses.Length == 1 ? missileMasses[0] : 0;

        if (decoyLaunchers.Count > 0)
        {
            var decoyType = decoyLaunchers[0].Definition.Type;
            if (decoyLaunchers.Any(launcher =>
                    !string.Equals(launcher.Definition.Type, decoyType, StringComparison.Ordinal)))
            {
                throw new ContentFormatException(
                    $"У корабля «{definition.Id}» отстрельщики с приманками разных типов: первая версия " +
                    "считает один тип приманки.");
            }

            DecoyLauncher = decoyLaunchers[0].Definition;
            DecoyCapacity = decoyLaunchers.Sum(launcher => launcher.Capacity * launcher.Count);
        }

        MainPropellantCapacityKg = _tanks
            .Where(tank => string.Equals(tank.Propellant, MainPropellant, StringComparison.Ordinal))
            .Sum(tank => tank.CapacityKg);
        RcsPropellantCapacityKg = _tanks
            .Where(tank => string.Equals(tank.Propellant, Rcs.Propellant, StringComparison.Ordinal))
            .Sum(tank => tank.CapacityKg);
    }

    public ShipDefinition Definition { get; }

    public int TankCount { get; }

    public string MainPropellant { get; }

    public double MainThrustN { get; }

    public double MainMassFlowKgPerSec { get; }

    public double IspEffectiveS { get; }

    /// <summary>Нижняя граница тяги двигателей, доля от полной; ниже неё приказ прожига отклоняется.</summary>
    public double ThrottleMin { get; }

    public double AmmoMassKg { get; }

    public double AmmoMassPerMissileKg { get; }

    public int AmmoCount { get; }

    /// <summary>Приманка в отстрельщике; null — отстрельщика в загрузке нет.</summary>
    public DecoyLauncherDefinition? DecoyLauncher { get; }

    /// <summary>Начальное число приманок в отстрельщиках, штук.</summary>
    public int DecoyCapacity { get; }

    /// <summary>Масса одной приманки, кг; без отстрельщика — 0.</summary>
    public double DecoyMassPerUnitKg => DecoyLauncher?.MassKg ?? 0;

    public double MainPropellantCapacityKg { get; }

    public double RcsPropellantCapacityKg { get; }

    /// <summary>Предел непрерывной работы двигателя, с: самый строгий из данных; null — не задан.</summary>
    public double? EngineMaxContinuousSec { get; }

    /// <summary>Назначенный ресурс двигателя, с: самый строгий из данных; null — не задан.</summary>
    public double? EngineLifeSec { get; }

    /// <summary>Самая низкая предельная температура среди модулей, К; null — не задана ни у одного.</summary>
    public double? MaxTemperatureK { get; }

    public ShipRcs Rcs { get; }

    /// <summary>Суммарный момент гиродинов загрузки, Н·м; гиродин топлива не тратит (тикет 69).</summary>
    public double GyroTorqueNm { get; }

    /// <summary>Есть ли гиродин в загрузке.</summary>
    public bool HasGyro => GyroTorqueNm > 0;

    /// <summary>Множитель инерции поворота k: <c>I_eff = I/k</c>; часть прогона, не состояния.</summary>
    public double AttitudeInertiaDivisor { get; }

    /// <summary>Сенсорные средства корабля; null — сенсорного модуля в загрузке нет.</summary>
    public SensorSuite? Sensor { get; }

    /// <summary>Сигнатура корабля для сенсоров: сектора и теплоотвод из модулей.</summary>
    public ShipSignature Signature { get; }

    public int[] InitialTankOrder { get; }

    /// <summary>Сухая масса — корпус, модули и сброшенные баки; без топлива, RCS-топлива и боеприпасов.</summary>
    public double DryMassKg(ShipState state)
    {
        var jettisonedDryMassKg = 0.0;
        for (var index = 0; index < _tanks.Length; index++)
        {
            if (state.Tanks[index].Jettisoned)
            {
                jettisonedDryMassKg += _tanks[index].DryMassKg;
            }
        }

        return _hullDryMassKg + _moduleDryMassKg - jettisonedDryMassKg;
    }

    /// <summary>Текущая масса: сухая, запасы всех баков и боеприпасы.</summary>
    public double WetMassKg(ShipState state)
    {
        var propellantKg = 0.0;
        foreach (var tank in state.Tanks)
        {
            propellantKg += tank.FillKg;
        }

        return DryMassKg(state) + propellantKg
               + (state.AmmoCount * AmmoMassPerMissileKg)
               + (state.DecoyCount * DecoyMassPerUnitKg);
    }

    /// <summary>
    /// Эффективный момент инерции <c>I_eff = m·r_g²/k</c>, кг·м² (тикет 69): единственный шов
    /// для всех потребителей — ручной поворот, упреждение автопилота, цена разворота 180°
    /// и предрасчёты согласованы автоматически.
    /// </summary>
    public double MomentOfInertiaKgM2(ShipState state) =>
        WetMassKg(state) * Definition.Hull.RadiusOfGyrationM * Definition.Hull.RadiusOfGyrationM
        / AttitudeInertiaDivisor;

    /// <summary>
    /// Момент RCS, доступный переключателем и топливом, Н·м: включённый RCS с непустым баком —
    /// полный момент, иначе 0. Расход топлива считается только по этой части суммы.
    /// </summary>
    public double RcsTorqueAvailableNm(ShipState state) =>
        state.RcsEnabled && RcsPropellantKg(state) > 0 ? RcsTorqueNm : 0;

    /// <summary>
    /// Доступная сумма моментов актуаторов, Н·м: гиродин всегда (бесплатно), RCS — при
    /// включённом переключателе и непустом баке. Вырожденный случай — без гиродина и с
    /// выключенным RCS сумма нулевая: корабль не поворачивается и не гасится.
    /// </summary>
    public double AttitudeTorqueNm(ShipState state) => GyroTorqueNm + RcsTorqueAvailableNm(state);

    public double MainPropellantKg(ShipState state) => PropellantKg(state, MainPropellant);

    public double RcsPropellantKg(ShipState state) => PropellantKg(state, Rcs.Propellant);

    private double PropellantKg(ShipState state, string propellant)
    {
        var total = 0.0;
        for (var index = 0; index < _tanks.Length; index++)
        {
            if (IsTankPropellant(index, state, propellant))
            {
                total += state.Tanks[index].FillKg;
            }
        }

        return total;
    }

    /// <summary>Ускорение на полной тяге при текущей массе, м/с².</summary>
    public double FullThrustAccelerationMPerS2(ShipState state) => MainThrustN / WetMassKg(state);

    /// <summary>Время работы на полной тяге на остатке маршевого топлива, с.</summary>
    public double FullThrustTimeSec(ShipState state) =>
        MainMassFlowKgPerSec > 0 ? MainPropellantKg(state) / MainMassFlowKgPerSec : 0;

    /// <summary>
    /// Запас Δv по Циолковскому по бакам в порядке расхода. <paramref name="jettisonEmpty"/> —
    /// считать сброс каждого сбрасываемого бака после его выработки, иначе — без сбросов.
    /// </summary>
    public double DeltaVMS(ShipState state, bool jettisonEmpty)
    {
        var massKg = WetMassKg(state);
        var deltaVMS = 0.0;

        foreach (var tankIndex in state.TankOrder)
        {
            var tank = state.Tanks[tankIndex];
            if (tank.Jettisoned || !string.Equals(_tanks[tankIndex].Propellant, MainPropellant, StringComparison.Ordinal))
            {
                continue;
            }

            if (tank.FillKg > 0)
            {
                var afterKg = massKg - tank.FillKg;
                if (!(afterKg > 0))
                {
                    break;
                }

                deltaVMS += IspEffectiveS * PhysicsConstants.StandardGravity * Math.Log(massKg / afterKg);
                massKg = afterKg;
            }

            if (jettisonEmpty && _tanks[tankIndex].Jettisonable)
            {
                massKg -= _tanks[tankIndex].DryMassKg;
            }
        }

        return deltaVMS;
    }

    /// <summary>
    /// Время прожига, за которое двигатель на <paramref name="throttle"/> израсходует заданную Δv.
    /// Считается по Циолковскому от текущей массы, а не по линейному приближению.
    /// </summary>
    public double BurnTimeForDeltaVMS(ShipState state, double deltaVMS, double throttle)
    {
        if (!(deltaVMS > 0) || !(throttle > 0) || !(MainMassFlowKgPerSec > 0) || !(IspEffectiveS > 0))
        {
            return 0;
        }

        var massKg = WetMassKg(state);
        var finalMassKg = massKg / Math.Exp(deltaVMS / (IspEffectiveS * PhysicsConstants.StandardGravity));
        return (massKg - finalMassKg) / (MainMassFlowKgPerSec * throttle);
    }

    /// <summary>Тяга на текущем режиме, Н.</summary>
    public double ThrustN(double throttle) => MainThrustN * throttle;

    /// <summary>Тяга на текущем режиме: автопилотный прожиг или ручной двигатель (тикет 48).</summary>
    public double CurrentThrustN(ShipState state)
    {
        if (state.Maneuver is { Kind: ManeuverKind.Burn, Phase: ManeuverPhase.Burning } maneuver)
        {
            return ThrustN(maneuver.Throttle);
        }

        return state.Manual is { EngineOn: true, Throttle: > 0 } manual ? ThrustN(manual.Throttle) : 0;
    }

    /// <summary>
    /// Стоимость разворота корпуса на 180° в RCS-топливе, кг. Разворот — разгон моментом до половины
    /// угла и торможение тем же моментом: <c>θ = (τ/I)·t²</c>, значит <c>t = √(π·I/τ)</c>,
    /// а расход за разгон и торможение — <c>2·τ·t·(ṁ/τ)</c> по правилу тикета 18.
    /// </summary>
    public double RcsHalfTurnPropellantKg(ShipState state)
    {
        var torque = Rcs.TorqueNm;
        var momentOfInertiaKgM2 = MomentOfInertiaKgM2(state);
        if (!(torque > 0) || !(momentOfInertiaKgM2 > 0))
        {
            return 0;
        }

        var turnSec = Math.Sqrt(Math.PI * momentOfInertiaKgM2 / torque);
        return 2 * torque * turnSec * Rcs.MassFlowPerTorqueKgPerSecPerNm;
    }

    /// <summary>Расход маршевого топлива на текущем режиме, кг/с.</summary>
    public double MainMassFlowKgPerSecAt(double throttle) => MainMassFlowKgPerSec * throttle;

    /// <summary>Расход RCS-топлива на заданном моменте, кг/с.</summary>
    public double RcsMassFlowKgPerSec(double torqueNm) =>
        Math.Abs(torqueNm) * Rcs.MassFlowPerTorqueKgPerSecPerNm;

    /// <summary>Момент RCS на полной тяге, Н·м.</summary>
    public double RcsTorqueNm => Rcs.TorqueNm;

    /// <summary>
    /// Израсходовать маршевое топливо из баков в порядке расхода. Возвращает фактически
    /// израсходованную массу: если топлива меньше запрошенного, баки опустеют, и расход меньше.
    /// </summary>
    public double ConsumeMainPropellant(ShipState state, double requestedKg, TankState[] tanks) =>
        ConsumePropellant(state, MainPropellant, requestedKg, tanks);

    /// <summary>Израсходовать RCS-топливо; возвращает фактически израсходованную массу.</summary>
    public double ConsumeRcsPropellant(ShipState state, double requestedKg, TankState[] tanks) =>
        ConsumePropellant(state, Rcs.Propellant, requestedKg, tanks);

    private double ConsumePropellant(
        ShipState state,
        string propellant,
        double requestedKg,
        TankState[] tanks)
    {
        var remaining = requestedKg;
        foreach (var tankIndex in state.TankOrder)
        {
            if (!(remaining > 0))
            {
                break;
            }

            if (!IsTankPropellant(tankIndex, tanks, propellant))
            {
                continue;
            }

            var taken = Math.Min(remaining, tanks[tankIndex].FillKg);
            tanks[tankIndex] = tanks[tankIndex] with { FillKg = tanks[tankIndex].FillKg - taken };
            remaining -= taken;
        }

        return requestedKg - remaining;
    }

    /// <summary>Состояние на старте: полные баки, боекомплект и заданный порядок расхода.</summary>
    public ShipState CreateInitialState(SideId side, ProbeState motion, double angleRad)
    {
        var tanks = new TankState[_tanks.Length];
        for (var index = 0; index < _tanks.Length; index++)
        {
            tanks[index] = new TankState(_tanks[index].InitialFillKg, Jettisoned: false);
        }

        return new ShipState
        {
            Side = side,
            Motion = motion,
            AngleRad = angleRad,
            AngularVelocityRadPerSec = 0,
            Tanks = tanks,
            TankOrder = [.. InitialTankOrder],
            AmmoCount = AmmoCount,
            DecoyCount = DecoyCapacity,
        };
    }

    public ShipTank TankAt(int index) => _tanks[index];

    /// <summary>Самый строгий из заданных пределов: у нескольких модулей действует минимальный.</summary>
    private static double? MinimumLimit(double? current, double? candidate) => (current, candidate) switch
    {
        ({ } left, { } right) => Math.Min(left, right),
        ({ } left, null) => left,
        (null, { } right) => right,
        _ => null,
    };

    private bool IsTankPropellant(int tankIndex, ShipState state, string propellant) =>
        IsTankPropellant(tankIndex, state.Tanks, propellant);

    private bool IsTankPropellant(int tankIndex, IReadOnlyList<TankState> tanks, string propellant) =>
        !tanks[tankIndex].Jettisoned
        && string.Equals(_tanks[tankIndex].Propellant, propellant, StringComparison.Ordinal);

    /// <summary>Бак в разобранной загрузке: параметры модуля и начальный запас.</summary>
    internal sealed record ShipTank(
        string ModuleId,
        string Name,
        double DryMassKg,
        string Propellant,
        double CapacityKg,
        double InitialFillKg,
        bool Jettisonable);

    private sealed record ShipEngine(
        string ModuleId,
        string Propellant,
        double ThrustN,
        double IspS,
        double ThrottleMin,
        int Count);

    private sealed record ShipLauncher(string ModuleId, double MissileMassKg, int Capacity, int Count);

    /// <summary>Отстрельщик приманок: определение приманки и её число в загрузке.</summary>
    private sealed record ShipDecoyLauncher(
        string ModuleId,
        DecoyLauncherDefinition Definition,
        int Capacity,
        int Count);

    /// <summary>RCS: момент, плечо и удельный импульс; несколько модулей складываются по моменту.</summary>
    internal sealed record ShipRcs(
        string ModuleId,
        string Propellant,
        double TorqueNm,
        double ArmM,
        double IspS,
        double ThrustN,
        int Count)
    {
        public double MassFlowPerTorqueKgPerSecPerNm =>
            1 / (ArmM * IspS * PhysicsConstants.StandardGravity);

        public ShipRcs Add(ModuleDefinition module, int count)
        {
            if (!string.Equals(module.Propellant, Propellant, StringComparison.Ordinal))
            {
                throw new ContentFormatException(
                    $"Модули RCS с разными типами топлива: «{Propellant}» и «{module.Propellant}».");
            }

            return this with
            {
                TorqueNm = TorqueNm + (module.TorqueNm!.Value * count),
                Count = Count + count,
            };
        }
    }
}
