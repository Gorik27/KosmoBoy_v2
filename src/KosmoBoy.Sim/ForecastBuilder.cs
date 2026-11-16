namespace KosmoBoy.Sim;

/// <summary>
/// Прогон предрасчёта: те же интегратор и правило шага, что у мира, узлы на каждом шаге и поиск
/// событий на участке шага. Событие дробит шаг: найденный корень становится узлом, и расчёт
/// продолжается от него к горизонту. Предел числа шагов обрывает прогноз и помечает его обрезанным.
///
/// Неизменные зависимости мира (правило шага, поле, эфемериды, параметры) передаются один раз
/// в конструктор; на каждый вызов остаются только состояние, горизонт и тело сближения.
/// </summary>
internal sealed class ForecastBuilder
{
    private readonly StepRule _stepRule;
    private readonly GravityField _field;
    private readonly Func<EventBody, double, BodyState> _bodyStateAt;
    private readonly SimulationConfig _config;

    public ForecastBuilder(
        StepRule stepRule,
        GravityField field,
        Func<EventBody, double, BodyState> bodyStateAt,
        SimulationConfig config)
    {
        _stepRule = stepRule;
        _field = field;
        _bodyStateAt = bodyStateAt;
        _config = config;
    }

    public Prediction Compute(
        ProbeState startState,
        double startTimeSec,
        double horizonSec,
        EventBody? approachBody,
        string anchorStateHash,
        int anchorRevision)
    {
        var horizonEndSec = startTimeSec + horizonSec;
        var nodes = new List<PredictionNode> { new(startTimeSec, startState) };
        var events = new List<PredictedEvent>();
        var timeSec = startTimeSec;
        var state = startState;
        var stepCount = 0;
        var stop = PredictionStop.ReachedHorizon;

        while (horizonEndSec - timeSec > 0)
        {
            if (stepCount >= _config.PredictionMaxStepCount)
            {
                stop = PredictionStop.StepLimit;
                break;
            }

            var stepSec = Math.Min(_stepRule.Choose(state, timeSec), horizonEndSec - timeSec);
            var endTimeSec = timeSec + stepSec;
            if (!(stepSec > 0) || !(endTimeSec > timeSec))
            {
                break;
            }

            var endState = OrbitPropagator.Step(state, timeSec, stepSec, _field);
            stepCount++;

            var found = approachBody is null
                ? null
                : ClosestApproachEvent.Find(
                    state,
                    timeSec,
                    endState,
                    endTimeSec,
                    approachBody,
                    _bodyStateAt,
                    (sampleState, sampleStartSec, deltaSec) =>
                        OrbitPropagator.Step(sampleState, sampleStartSec, deltaSec, _field),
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
                nodes.Add(new PredictionNode(closest.GameTimeSec, closest.State));
                events.Add(new PredictedEvent
                {
                    Kind = PredictedEventKind.ClosestApproach,
                    GameTimeSec = closest.GameTimeSec,
                    BodyId = approachBody!.Id,
                    BodyName = approachBody.Name,
                    DistanceM = closest.DistanceM,
                });
                timeSec = closest.GameTimeSec;
                state = closest.State;
            }
            else
            {
                nodes.Add(new PredictionNode(endTimeSec, endState));
                timeSec = endTimeSec;
                state = endState;
            }
        }

        return new Prediction
        {
            AnchorGameTimeSec = startTimeSec,
            AnchorStateHash = anchorStateHash,
            HorizonEndGameTimeSec = horizonEndSec,
            ComputedUntilGameTimeSec = nodes[^1].GameTimeSec,
            Stop = stop,
            StepCount = stepCount,
            Nodes = nodes.AsReadOnly(),
            Events = events.AsReadOnly(),
            ApproachBodyId = approachBody?.Id,
            AnchorRevision = anchorRevision,
        };
    }
}
