namespace KosmoBoy.Sim;

/// <summary>Вид события, которое родилось внутри шага корабля.</summary>
internal enum ShipStepEventKind
{
    TurnCompleted,
    BurnCompleted,
    BurnCutoffError,
    ResourceExhausted,
}

/// <summary>Событие шага корабля с моментом игрового времени.</summary>
internal readonly record struct ShipStepEvent(double TimeSec, ShipStepEventKind Kind, string Message);

/// <summary>Результат шага корабля: новое состояние, события и признак исчерпанного ресурса.</summary>
internal readonly record struct ShipStepResult(
    ShipState State,
    IReadOnlyList<ShipStepEvent> Events,
    bool ResourceExhausted);

/// <summary>
/// Динамика корабля на шаге: доворот корпуса автопилотом с расходом RCS-топлива, тяга маршевого
/// двигателя с расходом по Циолковскому, отсечка по накопленной Δv дроблением шага под момент,
/// когда остаток стал меньше минимального импульса. Тяга направлена по оси корпуса; момент
/// инерции <c>I = m·r_g²</c> пересчитывается по текущей массе, поэтому по мере выгорания
/// разворот ускоряется.
///
/// Автопилот — разгон, торможение и мёртвая зона: корпус доворачивается к цели, пока не войдёт
/// в неё с малой угловой скоростью. Последний прожиг не дробится меньше <c>MinimumStepSec</c>:
/// остаток Δv ниже минимального импульса шага не дожигается, а показывается как ошибка отсечки.
/// </summary>
internal static class ShipDynamics
{
    /// <summary>Мёртвая зона по углу, рад: внутри неё автопилот не тратит RCS-топливо.</summary>
    public const double AttitudeDeadZoneRad = 1e-3;

    /// <summary>Мёртвая зона по угловой скорости, рад/с.</summary>
    public const double AngularVelocityDeadZoneRadPerSec = 1e-4;

    /// <summary>Продвинуть корабль на шаг, не меняя переданное состояние.</summary>
    public static ShipStepResult Step(
        ShipState state,
        ShipModel model,
        double startTimeSec,
        double stepSec,
        GravityField field,
        double attitudeQuantumSec,
        double minimumStepSec)
    {
        if (!(stepSec > 0))
        {
            return new ShipStepResult(state, Array.Empty<ShipStepEvent>(), ResourceExhausted: false);
        }

        var tanks = state.Tanks.ToArray();
        var angle = state.AngleRad;
        var angularVelocity = state.AngularVelocityRadPerSec;
        var events = new List<ShipStepEvent>();
        var resourceExhausted = false;

        if (state.Maneuver is { Phase: ManeuverPhase.Turning } maneuver)
        {
            var (newAngle, newAngularVelocity, completed, exhausted, completedAtSec) = IntegrateAttitude(
                state,
                model,
                maneuver,
                startTimeSec,
                stepSec,
                angle,
                angularVelocity,
                tanks,
                attitudeQuantumSec);

            angle = newAngle;
            angularVelocity = newAngularVelocity;

            if (completed)
            {
                events.Add(new ShipStepEvent(
                    completedAtSec,
                    ShipStepEventKind.TurnCompleted,
                    $"Разворот корпуса завершён: угол {Radians(angle)} рад, осталось RCS-топлива {Kilograms(model.RcsPropellantKg(state with { Tanks = tanks }))}."));
            }

            if (exhausted)
            {
                resourceExhausted = true;
                events.Add(new ShipStepEvent(
                    startTimeSec + stepSec,
                    ShipStepEventKind.ResourceExhausted,
                    "RCS-топливо кончилось: разворот корпуса не завершён, прожиг не начнётся."));
            }
        }

        var current = state with
        {
            Tanks = tanks,
            AngleRad = angle,
            AngularVelocityRadPerSec = angularVelocity,
            Maneuver = resourceExhausted && state.Maneuver is { } exhaustedManeuver
                ? exhaustedManeuver with { Phase = ManeuverPhase.Completed }
                : state.Maneuver,
        };

        var eventList = (IReadOnlyList<ShipStepEvent>)events;
        if (current.Maneuver is { Phase: ManeuverPhase.Burning } burning)
        {
            return StepBurn(
                current,
                burning,
                model,
                startTimeSec,
                stepSec,
                field,
                minimumStepSec,
                eventList,
                resourceExhausted);
        }

        var motion = OrbitPropagator.Step(state.Motion, startTimeSec, stepSec, field);

        return new ShipStepResult(
            current with { Motion = motion },
            eventList,
            resourceExhausted);
    }

    /// <summary>Доворот корпуса с разгоном, торможением и мёртвой зоной; расход RCS-топлива.</summary>
    private static (double Angle, double AngularVelocity, bool Completed, bool Exhausted, double CompletedAtSec)
        IntegrateAttitude(
            ShipState state,
            ShipModel model,
            ShipManeuver maneuver,
            double startTimeSec,
            double stepSec,
            double angle,
            double angularVelocity,
            TankState[] tanks,
            double attitudeQuantumSec)
    {
        var remainingSec = stepSec;
        var elapsedSec = 0.0;

        while (remainingSec > 0)
        {
            var chunkSec = Math.Min(remainingSec, attitudeQuantumSec);
            var current = state with
            {
                Tanks = tanks,
                AngleRad = angle,
                AngularVelocityRadPerSec = angularVelocity,
            };

            if (!(model.RcsPropellantKg(current) > 0))
            {
                return (angle, angularVelocity, Completed: false, Exhausted: true, startTimeSec + elapsedSec);
            }

            var inertiaKgM2 = model.MomentOfInertiaKgM2(current);
            var alphaMaxRadPerS2 = model.RcsTorqueNm / inertiaKgM2;
            var errorRad = NormalizeAngle(maneuver.DirectionRad - angle);
            var torqueNm = TorqueCommand(errorRad, angularVelocity, alphaMaxRadPerS2, model.RcsTorqueNm);

            // Внутри мёртвой зоны по углу скорость гасится за один подшаг, а не «перещёлкивается»
            // с ±α·dt: иначе автопилот качается вокруг цели и жжёт RCS без конца.
            if (Math.Abs(errorRad) <= AttitudeDeadZoneRad
                && Math.Abs(angularVelocity) <= alphaMaxRadPerS2 * chunkSec)
            {
                torqueNm = -inertiaKgM2 * angularVelocity / chunkSec;
            }

            var torqueDurationSec = chunkSec;

            if (torqueNm != 0)
            {
                var requestedKg = model.RcsMassFlowKgPerSec(torqueNm) * chunkSec;
                var consumedKg = model.ConsumeRcsPropellant(current, requestedKg, tanks);
                if (requestedKg > 0 && consumedKg < requestedKg)
                {
                    torqueDurationSec = chunkSec * (consumedKg / requestedKg);
                }

                var alpha = torqueNm / inertiaKgM2;
                angle += (angularVelocity * torqueDurationSec)
                         + (0.5 * alpha * torqueDurationSec * torqueDurationSec);
                angularVelocity += alpha * torqueDurationSec;

                if (torqueDurationSec < chunkSec)
                {
                    angle += angularVelocity * (chunkSec - torqueDurationSec);
                    return (angle, angularVelocity, Completed: false, Exhausted: true, startTimeSec + elapsedSec + chunkSec);
                }
            }
            else
            {
                angle += angularVelocity * chunkSec;
            }

            elapsedSec += chunkSec;
            remainingSec -= chunkSec;

            if (IsAligned(maneuver.DirectionRad, angle, angularVelocity))
            {
                angle += angularVelocity * remainingSec;
                return (angle, angularVelocity, Completed: true, Exhausted: false, startTimeSec + elapsedSec);
            }
        }

        return (angle, angularVelocity, Completed: false, Exhausted: false, startTimeSec + elapsedSec);
    }

    /// <summary>Прожиг: тяга по оси корпуса, расход по Циолковскому и отсечка по накопленной Δv.</summary>
    private static ShipStepResult StepBurn(
        ShipState state,
        ShipManeuver maneuver,
        ShipModel model,
        double startTimeSec,
        double stepSec,
        GravityField field,
        double minimumStepSec,
        IReadOnlyList<ShipStepEvent> attitudeEvents,
        bool resourceExhausted)
    {
        var tanks = state.Tanks.ToArray();
        var throttle = Math.Clamp(maneuver.Throttle, 0, 1);
        var thrustN = model.ThrustN(throttle);
        var massFlowKgPerSec = model.MainMassFlowKgPerSecAt(throttle);
        var massBeforeKg = model.WetMassKg(state);
        var timeToTargetSec = model.BurnTimeForDeltaVMS(state, maneuver.DeltaVRemainingMS, throttle);
        var fuelKg = model.MainPropellantKg(state);
        var timeToFuelSec = massFlowKgPerSec > 0 ? fuelKg / massFlowKgPerSec : 0;

        var finishing = timeToTargetSec <= stepSec;
        var burnDurationSec = Math.Min(stepSec, Math.Min(timeToTargetSec, timeToFuelSec));

        if (finishing)
        {
            // Последний участок не дробится меньше нижней границы шага: остаток меньше
            // минимального импульса шага не дожигается и показывается как ошибка отсечки.
            var wholeSteps = Math.Floor(timeToTargetSec / minimumStepSec);
            burnDurationSec = Math.Min(burnDurationSec, wholeSteps * minimumStepSec);
        }

        if (!(burnDurationSec > 0))
        {
            burnDurationSec = 0;
        }

        var segment = new ThrustSegment(
            state.AngleRad,
            state.AngularVelocityRadPerSec,
            thrustN,
            massBeforeKg,
            massFlowKgPerSec,
            burnDurationSec);

        var position = state.Motion.PositionM;
        var velocity = state.Motion.VelocityMS;
        SymplecticIntegrator.Step(ref position, ref velocity, startTimeSec, stepSec, field, segment);

        var requestedKg = massFlowKgPerSec * burnDurationSec;
        var consumedKg = model.ConsumeMainPropellant(state, requestedKg, tanks);
        var massAfterKg = massBeforeKg - consumedKg;
        var achievedDeltaVMS = consumedKg > 0 && massAfterKg > 0
            ? model.IspEffectiveS * PhysicsConstants.StandardGravity * Math.Log(massBeforeKg / massAfterKg)
            : 0;
        var remainingDeltaVMS = Math.Max(0, maneuver.DeltaVRemainingMS - achievedDeltaVMS);

        var events = new List<ShipStepEvent>(attitudeEvents);
        var exhausted = resourceExhausted;
        var phase = maneuver.Phase;

        var fuelLeftKg = model.MainPropellantKg(state with { Tanks = tanks });
        if (finishing || remainingDeltaVMS <= 1e-9)
        {
            phase = ManeuverPhase.Completed;
            var achievedTotalMS = maneuver.DeltaVTargetMS - remainingDeltaVMS;
            events.Add(new ShipStepEvent(
                startTimeSec + burnDurationSec,
                ShipStepEventKind.BurnCompleted,
                $"Прожиг окончен: задано {MetersPerSecond(maneuver.DeltaVTargetMS)}, получено {MetersPerSecond(achievedTotalMS)}, остаток {MetersPerSecond(remainingDeltaVMS)}."));

            if (remainingDeltaVMS > 0)
            {
                var minimumImpulseMS = model.FullThrustAccelerationMPerS2(state with { Tanks = tanks }) * minimumStepSec;
                events.Add(new ShipStepEvent(
                    startTimeSec + burnDurationSec,
                    ShipStepEventKind.BurnCutoffError,
                    $"Отсечка по Δv с ошибкой: остаток {MetersPerSecond(remainingDeltaVMS)} меньше минимального импульса шага " +
                    $"{MetersPerSecond(minimumImpulseMS)}; недожжённая Δv не копится."));
            }
        }
        else if (fuelLeftKg <= 0)
        {
            phase = ManeuverPhase.Completed;
            exhausted = true;
            events.Add(new ShipStepEvent(
                startTimeSec + burnDurationSec,
                ShipStepEventKind.ResourceExhausted,
                $"Маршевое топливо кончилось: прожиг прерван, остаток Δv {MetersPerSecond(remainingDeltaVMS)}."));
        }

        var nextManeuver = maneuver with { DeltaVRemainingMS = remainingDeltaVMS, Phase = phase };

        return new ShipStepResult(
            state with
            {
                Motion = new ProbeState(position, velocity),
                Tanks = tanks,
                Maneuver = nextManeuver,
            },
            events,
            exhausted);
    }

    /// <summary>Время разворота на угол при заданном предельном угловом ускорении, с.</summary>
    public static double TurnTimeSec(double angleErrorRad, double angularVelocityRadPerSec, double alphaMaxRadPerS2)
    {
        var angle = Math.Abs(angleErrorRad);
        if (angle <= AttitudeDeadZoneRad
            && Math.Abs(angularVelocityRadPerSec) <= AngularVelocityDeadZoneRadPerSec)
        {
            return 0;
        }

        if (!(alphaMaxRadPerS2 > 0))
        {
            return double.PositiveInfinity;
        }

        // Непрерывный минимум релейного разворота (bang-bang: полный момент на разгон, затем
        // полный момент на торможение) плюс запас 10 %: дискретный автопилот с квантом и мёртвой
        // зоной доворачивает на несколько процентов дольше, а упреждение должно оставлять корпус
        // довёрнутым к сроку, а не опаздывать на эти проценты.
        return ((angle > 0 ? 2 * Math.Sqrt(angle / alphaMaxRadPerS2) : 0)
                + (Math.Abs(angularVelocityRadPerSec) / alphaMaxRadPerS2)) * 1.1;
    }

    /// <summary>Готов ли корпус к тяге: ошибка и угловая скорость в мёртвой зоне.</summary>
    public static bool IsAligned(double targetAngleRad, double angleRad, double angularVelocityRadPerSec) =>
        Math.Abs(NormalizeAngle(targetAngleRad - angleRad)) <= AttitudeDeadZoneRad
        && Math.Abs(angularVelocityRadPerSec) <= AngularVelocityDeadZoneRadPerSec;

    /// <summary>Привести угол к отрезку (−π; π]: разворот всегда идёт короткой дугой.</summary>
    public static double NormalizeAngle(double angleRad)
    {
        var normalized = Math.IEEERemainder(angleRad, 2 * Math.PI);
        return normalized;
    }

    /// <summary>
    /// Момент RCS по правилу «разгон — торможение»: пока тормозной путь меньше ошибки, корпус
    /// разгоняется к цели, иначе тормозится. Внутри мёртвой зоны момент нулевой.
    /// </summary>
    private static double TorqueCommand(
        double errorRad,
        double angularVelocityRadPerSec,
        double alphaMaxRadPerS2,
        double torqueNm)
    {
        if (Math.Abs(errorRad) <= AttitudeDeadZoneRad
            && Math.Abs(angularVelocityRadPerSec) <= AngularVelocityDeadZoneRadPerSec)
        {
            return 0;
        }

        var stopAngleRad = (angularVelocityRadPerSec * angularVelocityRadPerSec) / (2 * alphaMaxRadPerS2);
        if (Math.Abs(errorRad) <= stopAngleRad)
        {
            return angularVelocityRadPerSec switch
            {
                > 0 => -torqueNm,
                < 0 => torqueNm,
                _ => Math.Sign(errorRad) * torqueNm,
            };
        }

        return Math.Sign(errorRad) * torqueNm;
    }

    private static string MetersPerSecond(double value)
    {
        var magnitude = Math.Abs(value);
        return magnitude is > 0 and < 1e-4
            ? value.ToString("0.###e+0", System.Globalization.CultureInfo.InvariantCulture) + " м/с"
            : value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture) + " м/с";
    }

    private static string Kilograms(double value) =>
        value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " кг";

    private static string Radians(double value) =>
        value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
}
