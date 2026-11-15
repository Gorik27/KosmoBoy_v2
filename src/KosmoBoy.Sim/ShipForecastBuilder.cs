namespace KosmoBoy.Sim;

/// <summary>
/// Прогон прогноза корабля: то же правило шага, что у мира, и та же динамика
/// <see cref="ShipDynamics"/>. Перед каждым шагом маневр переводится на новую фазу так же, как это
/// делает мир на границе шага: ожидание → разворот → удержание → прожиг. Поэтому линия прогноза
/// совпадает с траекторией, которой корабль действительно полетит после принятого приказа.
/// </summary>
internal sealed class ShipForecastBuilder
{
    private readonly StepRule _stepRule;
    private readonly GravityField _field;
    private readonly SimulationConfig _config;

    public ShipForecastBuilder(StepRule stepRule, GravityField field, SimulationConfig config)
    {
        _stepRule = stepRule;
        _field = field;
        _config = config;
    }

    public ShipPrediction Compute(
        ShipState startState,
        ShipModel model,
        double startTimeSec,
        double horizonSec,
        string anchorStateHash,
        int anchorRevision)
    {
        var horizonEndSec = startTimeSec + horizonSec;
        var nodes = new List<ShipPredictionNode> { new(startTimeSec, startState) };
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

            state = ShipDynamics.Step(
                state,
                model,
                timeSec,
                stepSec,
                _field,
                _config.AttitudeQuantumSec,
                _config.MinimumStepSec).State;

            timeSec += stepSec;
            stepCount++;
            nodes.Add(new ShipPredictionNode(timeSec, state));
        }

        return new ShipPrediction
        {
            AnchorGameTimeSec = startTimeSec,
            AnchorStateHash = anchorStateHash,
            HorizonEndGameTimeSec = horizonEndSec,
            ComputedUntilGameTimeSec = nodes[^1].GameTimeSec,
            Stop = stop,
            StepCount = stepCount,
            Nodes = nodes.AsReadOnly(),
            Side = startState.Side,
            AnchorRevision = anchorRevision,
        };
    }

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
