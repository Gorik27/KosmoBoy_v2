namespace KosmoBoy.Sim;

/// <summary>
/// Предрасчёт траектории: прогон вперёд того же интегратора и того же правила шага, что и у мира,
/// с сохранением узлов. Между узлами положение и скорость получаются кубической интерполяцией
/// Эрмита: она точна в узлах и непрерывна по скорости, поэтому линия прогноза не ломается.
///
/// Шаг, внутри которого сработала событийная функция, дробится: в найденный корень ставится узел,
/// и расчёт продолжается от него к горизонту. Любое изменение состояния мира аннулирует прежний
/// прогноз (см. <c>Simulation.Predict</c>): хвост от старого состояния больше не годится.
///
/// Прогноз не входит в состояние мира, не меняет его и не хранится в сохранении: он считается заново
/// из текущего состояния.
/// </summary>
public sealed record Prediction
{
    /// <summary>Игровое время, от которого посчитан прогноз.</summary>
    public required double AnchorGameTimeSec { get; init; }

    /// <summary>Хеш состояния мира, от которого посчитан прогноз: по нему видно, что прогноз устарел.</summary>
    public required string AnchorStateHash { get; init; }

    /// <summary>Запрошенный конец горизонта — абсолютное игровое время.</summary>
    public required double HorizonEndGameTimeSec { get; init; }

    /// <summary>
    /// До какого момента прогноз действительно посчитан. Меньше горизонта, если расчёт оборван
    /// пределом шагов; равен горизонту во всех остальных случаях.
    /// </summary>
    public required double ComputedUntilGameTimeSec { get; init; }

    /// <summary>Почему расчёт закончился.</summary>
    public required PredictionStop Stop { get; init; }

    /// <summary>Сколько шагов интегратора израсходовано, включая дроблённые под события.</summary>
    public required int StepCount { get; init; }

    /// <summary>Узлы по возрастанию времени; первый узел — состояние в начале прогноза.</summary>
    public required IReadOnlyList<PredictionNode> Nodes { get; init; }

    /// <summary>События, найденные на посчитанном участке, по возрастанию времени.</summary>
    public required IReadOnlyList<PredictedEvent> Events { get; init; }

    /// <summary>Тело сближения, для которого искались события; null — события на этом прогнозе не искались.</summary>
    public string? ApproachBodyId { get; init; }

    /// <summary>Ревизия состояния мира, к которой привязан прогноз; клиенту не нужна.</summary>
    internal int AnchorRevision { get; init; }

    /// <summary>Правда ли, что прогноз короче запрошенного горизонта из-за предела шагов.</summary>
    public bool IsTruncated => Stop == PredictionStop.StepLimit;

    /// <summary>
    /// Годится ли прогноз как кэш для того же мира: та же ревизия состояния, тот же момент,
    /// тот же конец горизонта и то же тело сближения.
    /// </summary>
    internal bool Matches(int stateRevision, double anchorGameTimeSec, double horizonEndGameTimeSec, string? approachBodyId) =>
        AnchorRevision == stateRevision
        && AnchorGameTimeSec == anchorGameTimeSec
        && HorizonEndGameTimeSec == horizonEndGameTimeSec
        && string.Equals(ApproachBodyId, approachBodyId, StringComparison.Ordinal);

    /// <summary>
    /// Состояние объекта на игровое время внутри посчитанного участка. В узлах возвращается
    /// сохранённое состояние, между узлами — интерполяция; за границами участка — отказ,
    /// а не догадка.
    /// </summary>
    public ProbeState StateAt(double gameTimeSec)
    {
        if (!double.IsFinite(gameTimeSec)
            || gameTimeSec < AnchorGameTimeSec
            || gameTimeSec > ComputedUntilGameTimeSec)
        {
            throw new ArgumentOutOfRangeException(
                nameof(gameTimeSec),
                gameTimeSec,
                $"Время вне посчитанного участка прогноза [{AnchorGameTimeSec}; {ComputedUntilGameTimeSec}].");
        }

        var nodes = Nodes;
        if (nodes.Count == 1)
        {
            return nodes[0].State;
        }

        var low = 0;
        var high = nodes.Count - 1;
        while (high - low > 1)
        {
            var middle = low + ((high - low) / 2);
            if (nodes[middle].GameTimeSec <= gameTimeSec)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        var left = nodes[low];
        var right = nodes[high];
        if (gameTimeSec == left.GameTimeSec)
        {
            return left.State;
        }

        if (gameTimeSec == right.GameTimeSec)
        {
            return right.State;
        }

        var spanSec = right.GameTimeSec - left.GameTimeSec;
        if (!(spanSec > 0))
        {
            // Узлы, неотсортированные по времени, — нарушение контракта прогноза
            // (тикет 112): интерполяция на такой паре узлов недопустима, молчаливый
            // возврат состояния правого узла маскирует ошибку расчёта.
            throw new InvalidOperationException(
                $"Prediction nodes are not sorted by time: node {low} at {left.GameTimeSec} sec, " +
                $"node {high} at {right.GameTimeSec} sec.");
        }

        return Interpolate(left.State, right.State, (gameTimeSec - left.GameTimeSec) / spanSec, spanSec);
    }

    /// <summary>
    /// Кубический Эрмит: положение по концам и скоростям, скорость — производная той же кубики.
    /// Поэтому скорость в узлах совпадает с узловой, а на стыке узлов линия гладкая.
    /// </summary>
    private static ProbeState Interpolate(ProbeState left, ProbeState right, double s, double spanSec)
    {
        var s2 = s * s;
        var s3 = s2 * s;

        var h00 = (2 * s3) - (3 * s2) + 1;
        var h10 = s3 - (2 * s2) + s;
        var h01 = (-2 * s3) + (3 * s2);
        var h11 = s3 - s2;

        var position =
            (left.PositionM * h00)
            + (left.VelocityMS * (h10 * spanSec))
            + (right.PositionM * h01)
            + (right.VelocityMS * (h11 * spanSec));

        var d00 = (6 * s2) - (6 * s);
        var d10 = (3 * s2) - (4 * s) + 1;
        var d01 = (-6 * s2) + (6 * s);
        var d11 = (3 * s2) - (2 * s);

        var velocity =
            ((left.PositionM * d00)
             + (left.VelocityMS * (d10 * spanSec))
             + (right.PositionM * d01)
             + (right.VelocityMS * (d11 * spanSec))) / spanSec;

        return new ProbeState(position, velocity);
    }
}
