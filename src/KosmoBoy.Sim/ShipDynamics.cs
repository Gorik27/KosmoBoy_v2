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
/// в неё с малой угловой скоростью. Контур ориентации не выключается на время горения (тикет 89):
/// он активен в развороте, удержании и прожиге; цель у скоростных пресетов живая — угол и
/// угловая скорость планетоцентрического направления тяги (<see cref="BurnGuidance"/>), у
/// <c>Fixed</c> — заданный мировой угол. Последний прожиг не дробится меньше
/// <c>MinimumStepSec</c>: остаток Δv ниже минимального импульса шага не дожигается, а
/// показывается как ошибка отсечки.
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
        double minimumStepSec,
        double manualThrottleRatePerSec,
        BurnGuidance burnGuidance)
    {
        if (!(stepSec > 0))
        {
            return new ShipStepResult(state, Array.Empty<ShipStepEvent>(), ResourceExhausted: false);
        }

        var tanks = state.Tanks.ToArray();
        // Ориентация на начало шага — она же старт интерполяции сегмента тяги (тикет 89):
        // контур доворачивает корпус в течение шага, а тяга за это время ведёт себя по углу
        // и скорости начала шага. Без контура в прожиге значения совпадают с прежними до бита.
        var thrustAngleRad = state.AngleRad;
        var thrustAngularVelocityRadPerSec = state.AngularVelocityRadPerSec;
        var angle = state.AngleRad;
        var angularVelocity = state.AngularVelocityRadPerSec;
        var events = new List<ShipStepEvent>();
        var resourceExhausted = false;
        var manual = state.Manual;

        // Ручной поворот имеет приоритет над доворотом автопилота: пока клавиша зажата или
        // идёт автогашение, автопилот не борется с игроком за корпус (тикет 48). Заказанный
        // прожиг это не отменяет: он стартует, как только нос окажется наведён — хоть вручную.
        var manualAttitudeActive = manual is { } m && (m.TorqueCommand != 0 || m.Damping);

        if (state.Maneuver is { Phase: ManeuverPhase.Turning } maneuver && !manualAttitudeActive)
        {
            var (newAngle, newAngularVelocity, completed, exhausted, completedAtSec) = IntegrateAttitude(
                state,
                model,
                maneuver,
                AttitudeTarget(maneuver, burnGuidance),
                stopOnAligned: true,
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
        else if (state.Maneuver is { Kind: ManeuverKind.Burn, Phase: ManeuverPhase.Holding or ManeuverPhase.Burning } burnHull
                 && !manualAttitudeActive)
        {
            // Контур ориентации в удержании и на горении (тикет 89): у скоростных пресетов
            // корпус сопровождает поворачивающееся направление тяги, у Fixed — держит заданный
            // угол (в мёртвой зоне реле молчит, поэтому траектории Fixed без ручного
            // вмешательства побитово прежние). Событий контур здесь не плодит: разворот уже
            // завершён; исчерпание актуаторов прожиг не останавливает — корпус перестаёт
            // доворачивать, тяга продолжает идти по текущей оси.
            var (newAngle, newAngularVelocity, _, _, _) = IntegrateAttitude(
                state,
                model,
                burnHull,
                AttitudeTarget(burnHull, burnGuidance),
                stopOnAligned: false,
                startTimeSec,
                stepSec,
                angle,
                angularVelocity,
                tanks,
                attitudeQuantumSec);

            angle = newAngle;
            angularVelocity = newAngularVelocity;
        }

        if (manualAttitudeActive && manual is { } manualAttitude)
        {
            var (manualAngle, manualAngularVelocity, manualAfter, exhausted) = IntegrateManualAttitude(
                state,
                model,
                manualAttitude,
                startTimeSec,
                stepSec,
                angle,
                angularVelocity,
                tanks,
                attitudeQuantumSec);

            angle = manualAngle;
            angularVelocity = manualAngularVelocity;
            manual = manualAfter;

            if (exhausted)
            {
                resourceExhausted = true;
                events.Add(new ShipStepEvent(
                    startTimeSec + stepSec,
                    ShipStepEventKind.ResourceExhausted,
                    "RCS-топливо кончилось: ручной поворот и автогашение прекратились."));
            }
        }

        // Плавный дроссель: текущая доля тяги движется к цели со скоростью из конфига,
        // весь диапазон 0…1 — за 1/rate секунд (спека §7: 2 секунды при 0.5 1/с).
        if (manual is { Throttle: var throttle, ThrottleTarget: var target } && throttle != target)
        {
            var delta = manualThrottleRatePerSec * stepSec;
            manual = manual with
            {
                Throttle = target > throttle ? Math.Min(target, throttle + delta) : Math.Max(target, throttle - delta),
            };
        }

        var current = state with
        {
            Tanks = tanks,
            AngleRad = angle,
            AngularVelocityRadPerSec = angularVelocity,
            Manual = manual,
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
                resourceExhausted,
                thrustAngleRad,
                thrustAngularVelocityRadPerSec);
        }

        if (current.Manual is { EngineOn: true, Throttle: > 0 } manualBurn)
        {
            return StepManualBurn(
                current,
                manualBurn,
                model,
                startTimeSec,
                stepSec,
                field,
                eventList,
                resourceExhausted);
        }

        var motion = OrbitPropagator.Step(state.Motion, startTimeSec, stepSec, field);

        return new ShipStepResult(
            current with { Motion = motion },
            eventList,
            resourceExhausted);
    }

    /// <summary>
    /// Активно ли ручное управление: зажат поворот, идёт автогашение, дроссель движется к цели
    /// или горит ручной двигатель. По этому признаку шаг дробится до кванта автопилота,
    /// а потолок ускорения времени опускается до ×1.
    /// </summary>
    public static bool IsManualActive(ShipState state, ShipModel model) =>
        state.Manual is { } manual
        && (manual.TorqueCommand != 0
            || manual.Damping
            || Math.Abs(manual.Throttle - manual.ThrottleTarget) > 1e-12
            || (manual.EngineOn
                && manual.Throttle > 0
                && state.Maneuver is not { Phase: ManeuverPhase.Burning }
                && model.MainPropellantKg(state) > 0));

    /// <summary>
    /// Ограничить шаг квантом автопилота, если корабль под ручным управлением: реле поворота
    /// и движение дросселя не должны проскакивать между границами больших шагов. Единое
    /// правило для фактического прогона и прогноза (тикет 48).
    /// </summary>
    public static double ApplyManualStepQuantum(ShipState state, ShipModel model, double stepSec, double attitudeQuantumSec) =>
        IsManualActive(state, model) ? Math.Min(stepSec, attitudeQuantumSec) : stepSec;

    /// <summary>
    /// Ручной поворот: полный момент RCS со знаком, пока клавиша зажата; автогашение —
    /// релейное торможение до <c>ω = 0</c> после отпускания, после чего признак сбрасывается
    /// и RCS-топливо перестаёт тратиться. Инерция за игроком не сохраняется: отпустил — гасится.
    /// </summary>
    private static (double Angle, double AngularVelocity, ShipManualControl Manual, bool Exhausted)
        IntegrateManualAttitude(
            ShipState state,
            ShipModel model,
            ShipManualControl manual,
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

            // Активаторы поворота: гиродин всегда (бесплатно), RCS — при включённом
            // переключателе и непустом баке (тикет 69). Пустой RCS-бак даёт нулевой RCS-момент.
            var availableNm = model.AttitudeTorqueNm(current);
            var rcsAvailableNm = model.RcsTorqueAvailableNm(current);
            var inertiaKgM2 = model.MomentOfInertiaKgM2(current);
            var alphaMaxRadPerS2 = availableNm / inertiaKgM2;
            double torqueNm = 0;

            if (manual.Damping)
            {
                if (availableNm <= 0)
                {
                    // Гасить нечем (вырожденный случай, тикет 69): признак сбрасывается,
                    // корпус дрейфует с постоянной угловой скоростью.
                    manual = manual with { Damping = false };
                }
                else
                {
                    // Релейное торможение: полный момент против вращения; в последнем подшаге
                    // скорость гасится точно до нуля, чтобы реле не «дрожало» вокруг нуля.
                    torqueNm = angularVelocity switch
                    {
                        > 0 => -availableNm,
                        < 0 => availableNm,
                        _ => 0,
                    };

                    if (Math.Abs(angularVelocity) <= alphaMaxRadPerS2 * chunkSec)
                    {
                        torqueNm = -inertiaKgM2 * angularVelocity / chunkSec;
                    }
                }
            }

            if (!manual.Damping && manual.TorqueCommand != 0)
            {
                torqueNm = Math.Sign(manual.TorqueCommand) * availableNm;
            }

            var torqueDurationSec = chunkSec;

            if (torqueNm != 0)
            {
                // Расход только с RCS-части суммы: гиродин топлива не тратит (тикет 69).
                var rcsShareNm = Math.Sign(torqueNm) * Math.Min(Math.Abs(torqueNm), rcsAvailableNm);
                var requestedKg = model.RcsMassFlowKgPerSec(rcsShareNm) * chunkSec;
                var consumedKg = model.ConsumeRcsPropellant(current, requestedKg, tanks);
                var rcsExhausted = requestedKg > 0 && consumedKg < requestedKg;
                if (rcsExhausted)
                {
                    torqueDurationSec = chunkSec * (consumedKg / requestedKg);
                }

                var alpha = torqueNm / inertiaKgM2;
                angle += (angularVelocity * torqueDurationSec)
                         + (0.5 * alpha * torqueDurationSec * torqueDurationSec);
                angularVelocity += alpha * torqueDurationSec;

                if (torqueDurationSec < chunkSec)
                {
                    // RCS-часть выгорела: с гиродином поворот продолжается бесплатно на
                    // оставшейся части шага, без отмены команды (тикет 69). Гасить нечем —
                    // только если момента не осталось вовсе.
                    var gyroShareNm = Math.Sign(torqueNm) * Math.Min(Math.Abs(torqueNm), model.GyroTorqueNm);
                    if (gyroShareNm != 0)
                    {
                        var restSec = chunkSec - torqueDurationSec;
                        var alphaGyro = gyroShareNm / inertiaKgM2;
                        angle += (angularVelocity * restSec)
                                 + (0.5 * alphaGyro * restSec * restSec);
                        angularVelocity += alphaGyro * restSec;
                        elapsedSec += chunkSec;
                        return (angle, angularVelocity, manual, false);
                    }

                    angle += angularVelocity * (chunkSec - torqueDurationSec);
                    return (angle, angularVelocity, manual with { TorqueCommand = 0, Damping = false }, true);
                }
            }
            else
            {
                angle += angularVelocity * chunkSec;
            }

            elapsedSec += chunkSec;
            remainingSec -= chunkSec;

            if (manual.Damping && Math.Abs(angularVelocity) <= AngularVelocityDeadZoneRadPerSec)
            {
                angularVelocity = 0;
                manual = manual with { Damping = false };
                break;
            }
        }

        return (angle, angularVelocity, manual, false);
    }

    /// <summary>
    /// Ручной прожиг: тяга <c>F = throttle·Σthrust</c> по оси корпуса без отсечки по Δv —
    /// двигатель горит до пуска/остановки (Space) или до пустого бака. Автопилотный прожиг
    /// приоритетен и в эту ветку не попадает.
    /// </summary>
    private static ShipStepResult StepManualBurn(
        ShipState state,
        ShipManualControl manual,
        ShipModel model,
        double startTimeSec,
        double stepSec,
        GravityField field,
        IReadOnlyList<ShipStepEvent> attitudeEvents,
        bool resourceExhausted)
    {
        var tanks = state.Tanks.ToArray();
        var throttle = Math.Clamp(manual.Throttle, 0, 1);
        var thrustN = model.ThrustN(throttle);
        var massFlowKgPerSec = model.MainMassFlowKgPerSecAt(throttle);
        var massBeforeKg = model.WetMassKg(state);
        var fuelKg = model.MainPropellantKg(state);
        var timeToFuelSec = massFlowKgPerSec > 0 ? fuelKg / massFlowKgPerSec : 0;
        var burnDurationSec = Math.Min(stepSec, timeToFuelSec);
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

        var events = new List<ShipStepEvent>(attitudeEvents);
        var exhausted = resourceExhausted;
        var engineOn = manual.EngineOn;

        if (model.MainPropellantKg(state with { Tanks = tanks }) <= 0)
        {
            engineOn = false;
            exhausted = true;
            events.Add(new ShipStepEvent(
                startTimeSec + burnDurationSec,
                ShipStepEventKind.ResourceExhausted,
                "Маршевое топливо кончилось: ручной двигатель заглох."));
        }

        return new ShipStepResult(
            state with
            {
                Motion = new ProbeState(position, velocity),
                Tanks = tanks,
                Manual = manual with { EngineOn = engineOn },
            },
            events,
            exhausted);
    }

    /// <summary>
    /// Цель контура для маневра (тикет 89): у скоростного прожига — живая цель от вызывающего
    /// (угол и скорость планетоцентрического направления тяги), у Fixed и доворотов — застывший
    /// угол из плана маневра.
    /// </summary>
    private static BurnGuidance AttitudeTarget(ShipManeuver maneuver, BurnGuidance liveTarget) =>
        BurnGuidance.NeedsLiveTarget(maneuver) ? liveTarget : BurnGuidance.Frozen(maneuver);

    /// <summary>
    /// Доворот корпуса к цели с разгоном, торможением и мёртвой зоной; расход RCS-топлива.
    /// Цель — пара «угол, угловая скорость» (<see cref="BurnGuidance"/>): реле работает в
    /// относительных координатах (ошибка угла и разность угловых скоростей), поэтому одна и та
    /// же математика доводит корпус и до покоящегося угла (Fixed, довороты — прежнее поведение
    /// до бита), и до вращающегося направления тяги (тикет 89). Подвижная цель внутри шага
    /// движется линейно с угловой скоростью направления; коррекция расхождения — на границах
    /// шага. <paramref name="stopOnAligned"/> выключает выход по выравниванию: на горении контур
    /// сопровождает цель до конца шага, а не останавливается в ней.
    /// </summary>
    private static (double Angle, double AngularVelocity, bool Completed, bool Exhausted, double CompletedAtSec)
        IntegrateAttitude(
            ShipState state,
            ShipModel model,
            ShipManeuver maneuver,
            BurnGuidance target,
            bool stopOnAligned,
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

            // Активаторы доворота: сумма гиродин + RCS (если включён и есть топливо), тикет 69.
            var availableNm = model.AttitudeTorqueNm(current);
            if (availableNm <= 0)
            {
                // Вырожденный случай: без гиродина и с выключенным (или пустым) RCS крутить нечем.
                // Гиродин есть, а топливо кончилось — ресурс исчерпан, как раньше при пустом RCS.
                return (
                    angle,
                    angularVelocity,
                    Completed: false,
                    Exhausted: model.GyroTorqueNm <= 0 && state.RcsEnabled,
                    startTimeSec + elapsedSec);
            }

            var rcsAvailableNm = model.RcsTorqueAvailableNm(current);
            var inertiaKgM2 = model.MomentOfInertiaKgM2(current);
            var alphaMaxRadPerS2 = availableNm / inertiaKgM2;

            // Кап подшага (тикет 69): релейное торможение меняет ω на α·h за чанк, и при большом
            // моменте (RCS поверх гиродина) шаг 0.1 с перескакивает мёртвую зону: реле не попадает
            // в неё и крутится вокруг цели, расходуя RCS. Кап sqrt(2·дзоны/α) гарантирует, что
            // смещение за подшаг α·h²/2 ≤ дзоны — в зону можно попасть и затормозить в ней.
            // Для слабых активаторов (гиродин один, Ironman) кап больше кванта и ничего не меняет.
            var arrivalCapSec = Math.Sqrt(2 * AttitudeDeadZoneRad / alphaMaxRadPerS2);
            chunkSec = Math.Min(chunkSec, arrivalCapSec);

            // Цель на конец подшага: живая цель движется с угловой скоростью направления,
            // у застывшей скорость нулевая и формула вырождается в прежний постоянный угол
            // (тикет 89). Реле сравнивает корпус с целью в относительных координатах: ошибка
            // угла и разность угловых скоростей — до нуля, как раньше угол и скорость до нуля.
            var targetAngleRad = target.TargetAngleRad
                + (target.TargetAngularVelocityRadPerSec * (elapsedSec + chunkSec));
            var relativeAngularVelocityRadPerSec = angularVelocity - target.TargetAngularVelocityRadPerSec;
            var errorRad = NormalizeAngle(targetAngleRad - angle);
            var torqueNm = TorqueCommand(errorRad, relativeAngularVelocityRadPerSec, alphaMaxRadPerS2, availableNm);

            // Точная посадка (тикет 69): когда торможение в этом подшаге выводит в мёртвую зону
            // (|error + ω·h/2| ≤ дзоны) и скорость погасится за подшаг (|ω| ≤ α·h), тормозим
            // ровно до ω = 0: на границе зоны останавливаемся без предельного цикла.
            var stopErrorRad = errorRad + (relativeAngularVelocityRadPerSec * chunkSec * 0.5);
            var landsInDeadZone = Math.Abs(stopErrorRad) <= AttitudeDeadZoneRad
                && Math.Abs(relativeAngularVelocityRadPerSec) <= alphaMaxRadPerS2 * chunkSec;
            if (landsInDeadZone)
            {
                torqueNm = -inertiaKgM2 * relativeAngularVelocityRadPerSec / chunkSec;
            }

            // Применить участок момента длительностью durationSec с расходом RCS (гиродин
            // бесплатен). Вернуть false — топливо кончилось посреди участка: хвост чанка
            // доезжается выбегом, разворот не завершён.
            bool ApplyTorqueSegment(double startOffsetSec, double durationSec, double segmentTorqueNm)
            {
                var rcsShareNm = Math.Sign(segmentTorqueNm) * Math.Min(Math.Abs(segmentTorqueNm), rcsAvailableNm);
                var requestedKg = model.RcsMassFlowKgPerSec(rcsShareNm) * durationSec;
                var consumedKg = model.ConsumeRcsPropellant(current, requestedKg, tanks);
                var appliedSec = durationSec;
                if (requestedKg > 0 && consumedKg < requestedKg)
                {
                    appliedSec = durationSec * (consumedKg / requestedKg);
                }

                var alpha = segmentTorqueNm / inertiaKgM2;
                angle += (angularVelocity * appliedSec)
                         + (0.5 * alpha * appliedSec * appliedSec);
                angularVelocity += alpha * appliedSec;

                if (appliedSec < durationSec)
                {
                    angle += angularVelocity * (chunkSec - startOffsetSec - appliedSec);
                    return false;
                }

                return true;
            }

            // Точное прибытие (тикет 79): реле с квантом пересекает кривую торможения
            // |e| = ω²/2α внутри чанка, прожимает полный чанк с перелётом и ходит дискретным
            // предельным циклом вокруг цели, не попадая в мёртвые зоны (диагноз — тикет 78).
            // Чанк режется моментом начала торможения и моментом остановки в цели (ω/α),
            // хвост чанка доезжается выбегом: торможение от кривой сохраняет равенство
            // |e| = ω²/2α и сажает корпус ровно в цель за конечное число чанков. План
            // строится из фактического состояния, поэтому прогон и прогноз сходятся одинаково.
            var exhaustedNow = false;
            var chunkIntegrated = false;

            if (!landsInDeadZone && torqueNm != 0)
            {
                var stoppingAngleRad = (relativeAngularVelocityRadPerSec * relativeAngularVelocityRadPerSec)
                    / (2 * alphaMaxRadPerS2);

                if (Math.Abs(errorRad) > stoppingAngleRad)
                {
                    // Реле ещё разгоняет к цели: если кривая торможения достигается внутри
                    // чанка, разгон обрывается на ней, дальше — торможение до нулевой скорости.
                    var approachSide = errorRad > 0 ? 1.0 : -1.0;
                    var velocityToTargetRadPerSec = approachSide * relativeAngularVelocityRadPerSec;
                    var velocityAtBrakeRadPerSec = Math.Sqrt(
                        velocityToTargetRadPerSec * velocityToTargetRadPerSec / 2
                        + alphaMaxRadPerS2 * Math.Abs(errorRad));
                    var brakeStartSec =
                        (velocityAtBrakeRadPerSec - velocityToTargetRadPerSec) / alphaMaxRadPerS2;
                    if (brakeStartSec >= 0 && brakeStartSec <= chunkSec)
                    {
                        exhaustedNow = !ApplyTorqueSegment(0, brakeStartSec, approachSide * availableNm);
                        if (!exhaustedNow)
                        {
                            var restSec = chunkSec - brakeStartSec;
                            var stopSec = Math.Abs(relativeAngularVelocityRadPerSec) / alphaMaxRadPerS2;
                            exhaustedNow = !ApplyTorqueSegment(
                                brakeStartSec, Math.Min(stopSec, restSec), -approachSide * availableNm);
                            if (!exhaustedNow)
                            {
                                angle += angularVelocity * (restSec - Math.Min(stopSec, restSec));
                            }
                        }

                        chunkIntegrated = true;
                    }
                }
                else if (relativeAngularVelocityRadPerSec != 0)
                {
                    // Реле тормозит: если скорость гасится внутри чанка — резать чанк по
                    // моменту остановки, хвост — выбегом (посадка ровно в ω цели).
                    var stopSec = Math.Abs(relativeAngularVelocityRadPerSec) / alphaMaxRadPerS2;
                    if (stopSec <= chunkSec)
                    {
                        exhaustedNow = !ApplyTorqueSegment(0, stopSec, torqueNm);
                        if (!exhaustedNow)
                        {
                            angle += angularVelocity * (chunkSec - stopSec);
                        }

                        chunkIntegrated = true;
                    }
                }
            }

            if (exhaustedNow)
            {
                return (angle, angularVelocity, Completed: false, Exhausted: true, startTimeSec + elapsedSec + chunkSec);
            }

            if (!chunkIntegrated)
            {
                var torqueDurationSec = chunkSec;

                if (torqueNm != 0)
                {
                    // Расход только с RCS-части суммы: гиродин топлива не тратит (тикет 69).
                    var rcsShareNm = Math.Sign(torqueNm) * Math.Min(Math.Abs(torqueNm), rcsAvailableNm);
                    var requestedKg = model.RcsMassFlowKgPerSec(rcsShareNm) * chunkSec;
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
            }

            elapsedSec += chunkSec;
            remainingSec -= chunkSec;

            // Выход по выравниванию — только там, где контур передаёт корпус дальше (разворот
            // закончен): на горении и в удержании сопровождение идёт до конца шага (тикет 89).
            // Относительная скорость берётся ПОСЛЕ интегрирования чанка: точная посадка гасит
            // ω внутри чанка, и устаревшее до-чанковое значение ломало завершение разворота.
            if (stopOnAligned && IsAligned(
                    targetAngleRad,
                    angle,
                    angularVelocity - target.TargetAngularVelocityRadPerSec))
            {
                angle += angularVelocity * remainingSec;
                return (angle, angularVelocity, Completed: true, Exhausted: false, startTimeSec + elapsedSec);
            }
        }

        return (angle, angularVelocity, Completed: false, Exhausted: false, startTimeSec + elapsedSec);
    }

    /// <summary>
    /// Прожиг: тяга по оси корпуса, расход по Циолковскому и отсечка по накопленной Δv.
    /// Ось тяги — ориентация на начало шага и её угловая скорость (тикет 89): контур
    /// доворачивает корпус в течение того же шага, сегмент тяги интерполирует угол+ω от старта.
    /// </summary>
    private static ShipStepResult StepBurn(
        ShipState state,
        ShipManeuver maneuver,
        ShipModel model,
        double startTimeSec,
        double stepSec,
        GravityField field,
        double minimumStepSec,
        IReadOnlyList<ShipStepEvent> attitudeEvents,
        bool resourceExhausted,
        double thrustAngleRad,
        double thrustAngularVelocityRadPerSec)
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
            thrustAngleRad,
            thrustAngularVelocityRadPerSec,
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
