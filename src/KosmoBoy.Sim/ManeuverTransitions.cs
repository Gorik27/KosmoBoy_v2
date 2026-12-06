namespace KosmoBoy.Sim;

/// <summary>
/// Переходы маневра на одной границе шага, найденные машиной фаз <see cref="ManeuverTransitions"/>.
/// Мир превращает их в события журнала; прогноз (<c>ShipForecastBuilder</c>) зовёт решатель с тем же
/// параметром и берёт из результата только обновлённую запись <c>ShipManeuver</c> (тикет 116).
/// <see cref="TurnStarted"/> выставляется и при
/// нулевой оценке разворота (корпус уже выровнен — маневр сразу попадает в Holding).
/// </summary>
[Flags]
internal enum ManeuverTransition
{
    None = 0,

    /// <summary>Маневр ушёл из Waiting: план разворота пересчитан, <c>TurnStartTimeSec</c> — граница.</summary>
    TurnStarted = 1,

    /// <summary>Разворот завершён: Turning → Holding, <c>StartTimeSec</c> — не раньше времени приказа.</summary>
    TurnCompleted = 2,

    /// <summary>Начало прожига: Holding или Turning → Burning.</summary>
    BurnStarted = 4,

    /// <summary>План на старте разворота не успевает к времени приказа (<see cref="ManeuverTransitions.LateThresholdSec"/>).</summary>
    LateAtTurnStart = 8,

    /// <summary>Время приказа наступило, корпус не выровнен: предупреждение без начала прожига.</summary>
    LateAtBurnStart = 16,
}

/// <summary>Результат машины фаз на границе шага.</summary>
internal sealed record ManeuverTransitionResult
{
    public required ShipManeuver Maneuver { get; init; }

    /// <summary>Переходы, случившиеся на этой границе; <see cref="ManeuverTransition.None"/> — маневр не менялся.</summary>
    public ManeuverTransition Transitions { get; init; }

    /// <summary>
    /// Оценка времени разворота, взятая в план на старте разворота (для текста события
    /// <c>AttitudeTurnStarted</c>); ноль, если разворот на этой границе не начинался.
    /// </summary>
    public double TurnTimeSec { get; init; }

    /// <summary>
    /// Плановое начало прожига с пересчёта на старте разворота (для текста события
    /// <c>AutopilotLate</c>); ноль, если разворот на этой границе не начинался.
    /// </summary>
    public double PlannedStartTimeSec { get; init; }
}

/// <summary>
/// Решатель (solver) переходов маневра — единая машина фаз мира и планового прогноза (тикет 116).
/// Отвечает на два вопроса
/// по состоянию корабля на границе шага: каким маневр становится на этой границе (какие переходы
/// случились, что с планом разворота) и когда наступит ближайшее событие маневра.
/// Правила, которые здесь живут: начало разворота с упреждением и перепланированием по текущей
/// массе; завершение разворота по общему предикату выравнивания <see cref="BurnGuidance.IsAlignedToManeuver"/>
/// (у прогноза тот же предикат — расхождение копий недопустимо, тикет 89); начало прожига
/// по готовности, но не раньше времени приказа; предупреждения об опоздании. Журнал и его тексты —
/// забота мира. Завершение прожига внутри шага (отсечка по Δv, ресурс) и отмена маневра сюда не входят.
/// </summary>
internal static class ManeuverTransitions
{
    /// <summary>
    /// Порог опоздания плана, с: плановое начало прожига превышает время приказа больше чем на
    /// эту величину — автопилот предупреждает (один раз за маневр). Значение зафиксировано тикетом 115.
    /// </summary>
    internal const double LateThresholdSec = 1e-6;

    /// <summary>
    /// План разворота по текущей массе: время разворота до цели контура ориентации и момент
    /// начала прожига. Если разворот не успевает к заказу, прожиг начинается позже; для приказа
    /// без времени сроком служит граница. Цель — пара «угол, угловая скорость» (тикет 89): план
    /// учитывает не только доводку угла, но и захват угловой скорости направления (ω цели/α) —
    /// иначе в ironman план занижен и предупреждение об опоздании срабатывает ложно.
    /// </summary>
    public static (double TurnTimeSec, double StartTimeSec) PlanTurn(
        ShipState state,
        ShipModel model,
        BurnGuidance target,
        double orderTimeSec,
        double boundaryTimeSec)
    {
        var turnTimeSec = TurnTimeToTarget(state, model, target.TargetAngleRad, target.TargetAngularVelocityRadPerSec);
        return (turnTimeSec, Math.Max(orderTimeSec, boundaryTimeSec + turnTimeSec));
    }

    /// <summary>
    /// Единая оценка времени разворота корпуса к цели контура ориентации, с (тикет 119): та же,
    /// что в плане автопилота, — её берёт и редактор узла через <c>Simulation.EstimateTurnTimeSec</c>.
    /// Входы: состояние корабля (угол и угловая скорость корпуса), характеристики корабля
    /// (эффективный момент инерции с делителем режима, сумма моментов актуаторов — гиродин и RCS
    /// по правилу модели: переключатель включён и бак непуст), цель — пара «угол, угловая скорость».
    /// Ошибка угла нормируется <see cref="ShipDynamics.NormalizeAngle"/>, разворот — короткой дугой.
    /// </summary>
    internal static double TurnTimeToTarget(
        ShipState state,
        ShipModel model,
        double targetAngleRad,
        double targetAngularVelocityRadPerSec)
    {
        // Та же сумма актуаторов, что в шаге: гиродин + RCS при включённом переключателе (тикет 69).
        var alphaMaxRadPerS2 = model.AttitudeTorqueNm(state) / model.MomentOfInertiaKgM2(state);
        var errorRad = ShipDynamics.NormalizeAngle(targetAngleRad - state.AngleRad);
        var relativeOmegaRadPerSec = state.AngularVelocityRadPerSec - targetAngularVelocityRadPerSec;
        return ShipDynamics.TurnTimeSec(errorRad, relativeOmegaRadPerSec, alphaMaxRadPerS2);
    }

    /// <summary>
    /// Начать разворот сейчас: пересчитать план по текущей массе и, если автопилот не успевает
    /// к запрошенному времени, сдвинуть начало прожига и предупредить (один раз). Нулевая оценка
    /// (корпус уже на цели) сразу даёт Holding. Только старт: завершение разворота и начало
    /// прожига ищет <see cref="Advance"/> — мир вызывает её и тогда, когда ставит маневр на
    /// границу через эту функцию (тот же вызов цикла шагов обрабатывает границу снова).
    /// </summary>
    public static ManeuverTransitionResult StartTurn(
        ShipManeuver maneuver,
        ShipState state,
        ShipModel model,
        BurnGuidance guidance,
        double boundaryTimeSec)
    {
        var (turnTimeSec, startTimeSec) = PlanTurn(state, model, guidance, maneuver.OrderTimeSec, boundaryTimeSec);
        var transitions = ManeuverTransition.TurnStarted;
        var warnedLate = maneuver.WarnedLate;

        if (maneuver.HasDeadline && !warnedLate && startTimeSec > maneuver.OrderTimeSec + LateThresholdSec)
        {
            warnedLate = true;
            transitions |= ManeuverTransition.LateAtTurnStart;
        }

        return new ManeuverTransitionResult
        {
            Maneuver = maneuver with
            {
                TurnStartTimeSec = boundaryTimeSec,
                StartTimeSec = startTimeSec,
                Phase = turnTimeSec > 0 ? ManeuverPhase.Turning : ManeuverPhase.Holding,
                WarnedLate = warnedLate,
            },
            Transitions = transitions,
            TurnTimeSec = turnTimeSec,
            PlannedStartTimeSec = startTimeSec,
        };
    }

    /// <summary>
    /// Граница шага: переходы маневра каскадом, в порядке <c>Waiting → Turning → Holding → Burning</c>,
    /// до трёх за одну границу (упреждение закончилось на выровненном корпусе с наступившим
    /// временем приказа — сразу начало прожига). Доворот мог закончиться раньше оценки: тогда прожиг
    /// начинается по готовности, но не раньше запрошенного времени. Время приказа наступило,
    /// а корпус не выровнен — предупреждение об опоздании (один раз, только у приказа со сроком),
    /// фаза не меняется. <paramref name="guidance"/> — цель контура ориентации, решённая миром
    /// по состоянию корабля до переходов; <paramref name="timeEpsilonSec"/> — допуск времени мира.
    /// </summary>
    public static ManeuverTransitionResult Advance(
        ShipManeuver maneuver,
        ShipState state,
        ShipModel model,
        BurnGuidance guidance,
        double boundaryTimeSec,
        double timeEpsilonSec)
    {
        var updated = maneuver;
        var transitions = ManeuverTransition.None;
        var turnTimeSec = 0.0;
        var plannedStartTimeSec = 0.0;

        if (updated.Phase == ManeuverPhase.Waiting && updated.TurnStartTimeSec <= boundaryTimeSec + timeEpsilonSec)
        {
            var start = StartTurn(updated, state, model, guidance, boundaryTimeSec);
            updated = start.Maneuver;
            transitions |= start.Transitions;
            turnTimeSec = start.TurnTimeSec;
            plannedStartTimeSec = start.PlannedStartTimeSec;
        }

        if (updated.Phase == ManeuverPhase.Turning && BurnGuidance.IsAlignedToManeuver(updated, state, guidance))
        {
            updated = updated with
            {
                Phase = ManeuverPhase.Holding,
                StartTimeSec = Math.Max(updated.OrderTimeSec, boundaryTimeSec),
            };
            transitions |= ManeuverTransition.TurnCompleted;
        }

        if (updated.Kind == ManeuverKind.Burn
            && updated.StartTimeSec <= boundaryTimeSec + timeEpsilonSec
            && updated.Phase is ManeuverPhase.Holding or ManeuverPhase.Turning)
        {
            if (BurnGuidance.IsAlignedToManeuver(updated, state, guidance))
            {
                updated = updated with { Phase = ManeuverPhase.Burning };
                transitions |= ManeuverTransition.BurnStarted;
            }
            else if (updated.HasDeadline && !updated.WarnedLate)
            {
                updated = updated with { WarnedLate = true };
                transitions |= ManeuverTransition.LateAtBurnStart;
            }
        }

        return new ManeuverTransitionResult
        {
            Maneuver = updated,
            Transitions = transitions,
            TurnTimeSec = turnTimeSec,
            PlannedStartTimeSec = plannedStartTimeSec,
        };
    }

    /// <summary>
    /// Момент ближайшего события маневра, ради которого мир дробит шаг: время разворота у ждущего
    /// маневра, время начала прожига у маневра в развороте или удержании, отсечка по Δv и
    /// исчерпание маршевого топлива у горящего. Бесконечность — события нет (в том числе когда
    /// оно ближе к границе, чем <paramref name="timeEpsilonSec"/>: такое событие невозможно
    /// коммитить, тикет 75).
    /// </summary>
    public static double NextEventSec(
        ShipManeuver maneuver,
        ShipState state,
        ShipModel model,
        double boundaryTimeSec,
        double timeEpsilonSec)
    {
        var next = double.PositiveInfinity;

        switch (maneuver.Phase)
        {
            case ManeuverPhase.Waiting:
                if (maneuver.TurnStartTimeSec > boundaryTimeSec + timeEpsilonSec)
                {
                    next = maneuver.TurnStartTimeSec;
                }

                break;

            case ManeuverPhase.Turning:
            case ManeuverPhase.Holding:
                if (maneuver.Kind == ManeuverKind.Burn && maneuver.StartTimeSec > boundaryTimeSec + timeEpsilonSec)
                {
                    next = maneuver.StartTimeSec;
                }

                break;

            case ManeuverPhase.Burning:
                var timeToTargetSec = model.BurnTimeForDeltaVMS(state, maneuver.DeltaVRemainingMS, maneuver.Throttle);
                if (timeToTargetSec > timeEpsilonSec)
                {
                    next = boundaryTimeSec + timeToTargetSec;
                }

                // Без точного события по топливу шаг в часы перепрыгнул бы момент, когда двигатель глохнет.
                var massFlowKgPerSec = model.MainMassFlowKgPerSecAt(maneuver.Throttle);
                if (massFlowKgPerSec > 0)
                {
                    var timeToFuelSec = model.MainPropellantKg(state) / massFlowKgPerSec;
                    if (timeToFuelSec > timeEpsilonSec)
                    {
                        next = Math.Min(next, boundaryTimeSec + timeToFuelSec);
                    }
                }

                break;
        }

        return next;
    }
}
