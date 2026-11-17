namespace KosmoBoy.Sim;

/// <summary>
/// Прогон прогноза корабля: то же правило шага, что у мира, и та же динамика
/// <see cref="ShipDynamics"/>. Перед каждым шагом маневр переводится на новую фазу так же, как это
/// делает мир на границе шага: ожидание → разворот → удержание → прожиг. Поэтому линия прогноза
/// совпадает с траекторией, которой корабль действительно полетит после принятого приказа.
///
/// Если задано тело сближения, на каждом шаге ищется минимальное сближение с ним той же событийной
/// функцией, что и у пробного тела (тикет 17). Пробы внутри шага идут той же динамикой корабля
/// с уже запланированным маневром, а найденный корень дробит шаг: узел ставится в момент события.
/// </summary>
internal sealed class ShipForecastBuilder
{
    private readonly StepRule _stepRule;
    private readonly GravityField _field;
    private readonly StarSystemDefinition _system;
    private readonly IEphemeris _ephemeris;
    private readonly double _ephemerisOffsetSec;
    private readonly Func<EventBody, double, BodyState> _bodyStateAt;
    private readonly SimulationConfig _config;

    public ShipForecastBuilder(
        StepRule stepRule,
        GravityField field,
        StarSystemDefinition system,
        IEphemeris ephemeris,
        double ephemerisOffsetSec,
        Func<EventBody, double, BodyState> bodyStateAt,
        SimulationConfig config)
    {
        _stepRule = stepRule;
        _field = field;
        _system = system;
        _ephemeris = ephemeris;
        _ephemerisOffsetSec = ephemerisOffsetSec;
        _bodyStateAt = bodyStateAt;
        _config = config;
    }

    public ShipPrediction Compute(
        ShipState startState,
        ShipModel model,
        double startTimeSec,
        double horizonSec,
        EventBody? approachBody,
        string anchorStateHash,
        int anchorRevision)
    {
        var horizonEndSec = startTimeSec + horizonSec;
        var frameBody = ChooseFrameBody(startState.Motion.PositionM, startTimeSec);
        var nodes = new List<(double GameTimeSec, ShipState State)> { (startTimeSec, startState) };
        var events = new List<PredictedEvent>();
        var state = startState;
        var timeSec = startTimeSec;
        var stepCount = 0;
        var stop = PredictionStop.ReachedHorizon;

        while (horizonEndSec - timeSec > 0)
        {
            if (stepCount >= _config.PredictionMaxStepCount)
            {
                stop = PredictionStop.StepLimit;
                break;
            }

            state = AdvanceManeuverBoundary(state, model, timeSec);

            var stepSec = Math.Min(_stepRule.Choose(state.Motion.PositionM, timeSec), horizonEndSec - timeSec);
            stepSec = Math.Min(stepSec, NextManeuverEventSec(state, model, timeSec) - timeSec);

            if (state.Maneuver is { Phase: ManeuverPhase.Turning }
                && model.RcsPropellantKg(state) > 0)
            {
                // Пока автопилот доворачивает корпус, мир не делает шагов длиннее кванта:
                // иначе за шаг в часы корпус прокрутился бы много раз. Прогноз повторяет это правило.
                stepSec = Math.Min(stepSec, _config.AttitudeQuantumSec);
            }

            if (!(stepSec > 0))
            {
                break;
            }

            var endState = ShipDynamics.Step(
                state,
                model,
                timeSec,
                stepSec,
                _field,
                _config.AttitudeQuantumSec,
                _config.MinimumStepSec).State;

            stepCount++;

            var endTimeSec = timeSec + stepSec;
            var found = approachBody is null
                ? null
                : ClosestApproachEvent.Find(
                    state.Motion,
                    timeSec,
                    endState.Motion,
                    endTimeSec,
                    approachBody,
                    _bodyStateAt,
                    (sampleState, sampleStartSec, deltaSec) => ShipDynamics.Step(
                        state with { Motion = sampleState },
                        model,
                        sampleStartSec,
                        deltaSec,
                        _field,
                        _config.AttitudeQuantumSec,
                        _config.MinimumStepSec).State.Motion,
                    _config.EventToleranceSec);

            // Событие, уже найденное на прошлом шаге, не записывается второй раз: правая граница
            // корня может дать смену знака ещё раз на микроскопическом удалении от узла.
            if (found is { } repeated
                && events.Count > 0
                && repeated.GameTimeSec - events[^1].GameTimeSec <= _config.EventToleranceSec)
            {
                found = null;
            }

            if (found is { } closest)
            {
                // Событие дробит шаг: состояние доводится до момента сближения той же динамикой,
                // поэтому узел прогноза и запасы в нём остаются согласованными.
                state = ShipDynamics.Step(
                    state,
                    model,
                    timeSec,
                    closest.GameTimeSec - timeSec,
                    _field,
                    _config.AttitudeQuantumSec,
                    _config.MinimumStepSec).State;
                timeSec = closest.GameTimeSec;
                nodes.Add((timeSec, state));
                events.Add(new PredictedEvent
                {
                    Kind = PredictedEventKind.ClosestApproach,
                    GameTimeSec = closest.GameTimeSec,
                    BodyId = approachBody!.Id,
                    BodyName = approachBody.Name,
                    DistanceM = closest.DistanceM,
                });
            }
            else
            {
                state = endState;
                timeSec = endTimeSec;
                nodes.Add((timeSec, state));
            }
        }

        // После прогона досчитываем положение узлов в системе тела рамки на время каждого узла.
        // Относительный вектор нужен только отрисовке: состояние узла остаётся гелиоцентрическим.
        var relativeNodes = nodes
            .Select(node => new ShipPredictionNode(
                node.GameTimeSec,
                node.State,
                RelativePosition(node.State.Motion.PositionM, frameBody, node.GameTimeSec)))
            .ToArray();

        return new ShipPrediction
        {
            AnchorGameTimeSec = startTimeSec,
            AnchorStateHash = anchorStateHash,
            HorizonEndGameTimeSec = horizonEndSec,
            ComputedUntilGameTimeSec = nodes[^1].GameTimeSec,
            Stop = stop,
            StepCount = stepCount,
            Nodes = relativeNodes,
            Events = events.AsReadOnly(),
            ApproachBodyId = approachBody?.Id,
            FrameBodyId = frameBody.Id,
            Side = startState.Side,
            AnchorRevision = anchorRevision,
        };
    }

    /// <summary>
    /// Тело рамки прогноза — доминирующее тело в точке корабля на момент якоря; правило общее
    /// с <see cref="DominantBodySearch"/>. В худшем случае это звезда, поэтому null не возвращается.
    /// </summary>
    private EventBody ChooseFrameBody(Vec2 positionM, double gameTimeSec)
    {
        var found = DominantBodySearch.Find(_system, _ephemeris, _ephemerisOffsetSec, positionM, gameTimeSec);
        return new EventBody(found.Id, found.Name, found.EphemerisIndex);
    }

    /// <summary>Положение узла в системе отсчёта тела рамки на время этого узла.</summary>
    private Vec2 RelativePosition(Vec2 absolutePositionM, EventBody frameBody, double gameTimeSec) =>
        absolutePositionM - _bodyStateAt(frameBody, gameTimeSec).PositionM;

    /// <summary>
    /// Перевести маневр на фазу, которая наступает на границе шага. Мир делает то же самое
    /// в <c>Simulation.HandleManeuverBoundaries</c>; события и предупреждения прогнозу не нужны.
    /// </summary>
    private static ShipState AdvanceManeuverBoundary(ShipState state, ShipModel model, double timeSec)
    {
        if (state.Maneuver is not { } maneuver)
        {
            return state;
        }

        var phase = maneuver.Phase;
        var startTimeSec = maneuver.StartTimeSec;
        var changed = false;

        if (phase == ManeuverPhase.Waiting && maneuver.TurnStartTimeSec <= timeSec + 1e-9)
        {
            phase = ManeuverPhase.Turning;
            changed = true;
        }

        if (phase == ManeuverPhase.Turning
            && ShipDynamics.IsAligned(maneuver.DirectionRad, state.AngleRad, state.AngularVelocityRadPerSec))
        {
            phase = ManeuverPhase.Holding;
            startTimeSec = Math.Max(maneuver.OrderTimeSec, timeSec);
            changed = true;
        }

        if (maneuver.Kind == ManeuverKind.Burn
            && phase is ManeuverPhase.Turning or ManeuverPhase.Holding
            && startTimeSec <= timeSec + 1e-9
            && ShipDynamics.IsAligned(maneuver.DirectionRad, state.AngleRad, state.AngularVelocityRadPerSec))
        {
            phase = ManeuverPhase.Burning;
            changed = true;
        }

        if (!changed)
        {
            return state;
        }

        return state with
        {
            Maneuver = maneuver with { Phase = phase, StartTimeSec = startTimeSec },
        };
    }

    /// <summary>Ближайшая смена фазы маневра; дальше шаг дробить незачем. +∞ — событий нет.</summary>
    private static double NextManeuverEventSec(ShipState state, ShipModel model, double timeSec)
    {
        if (state.Maneuver is not { } maneuver)
        {
            return double.PositiveInfinity;
        }

        var next = double.PositiveInfinity;
        switch (maneuver.Phase)
        {
            case ManeuverPhase.Waiting:
                next = maneuver.TurnStartTimeSec;
                break;

            case ManeuverPhase.Turning:
                if (maneuver.Kind == ManeuverKind.Burn)
                {
                    next = maneuver.StartTimeSec;
                }

                break;

            case ManeuverPhase.Holding:
                if (maneuver.Kind == ManeuverKind.Burn)
                {
                    next = maneuver.StartTimeSec;
                }

                break;

            case ManeuverPhase.Burning:
                var timeToTargetSec = model.BurnTimeForDeltaVMS(state, maneuver.DeltaVRemainingMS, maneuver.Throttle);
                if (timeToTargetSec > 0)
                {
                    next = timeSec + timeToTargetSec;
                }

                var massFlowKgPerSec = model.MainMassFlowKgPerSecAt(maneuver.Throttle);
                if (massFlowKgPerSec > 0)
                {
                    var timeToFuelSec = model.MainPropellantKg(state) / massFlowKgPerSec;
                    if (timeToFuelSec > 0)
                    {
                        next = Math.Min(next, timeSec + timeToFuelSec);
                    }
                }

                break;
        }

        return next > timeSec + 1e-9 ? next : double.PositiveInfinity;
    }
}
