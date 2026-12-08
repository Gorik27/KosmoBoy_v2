namespace KosmoBoy.Sim;

/// <summary>Состояние корабля в момент линии прогноза (тикет 133): мировые позиция и
/// скорость, линейно интерполированные между соседними узлами линии.</summary>
/// <param name="PositionM">Мировая позиция корабля в момент, м.</param>
/// <param name="VelocityMS">Мировая скорость корабля в момент, м/с.</param>
public readonly record struct ShipPredictionSample(Vec2 PositionM, Vec2 VelocityMS);

/// <summary>
/// Выборка состояния корабля в момент линии прогноза (тикет 133): один бинарный поиск
/// соседних узлов и одна линейная интерполяция мировых позиции и скорости — правила
/// переехали из окна (<c>ForecastLineGeometry</c>) в ядро, поведение прежнее. Поиск идёт
/// по сегментам, когда они есть (рамка одна на всю линию — тикет 93), иначе по всему
/// списку узлов (предпросмотр до публикации). Момент вне расчёта линии — «нет»; на
/// нулевом интервале между соседями берётся состояние «до».
/// </summary>
public static class ShipPredictionSampling
{
    /// <summary>
    /// Пара соседних узлов вокруг момента и доля момента между ними (0 — на «до», 1 — на
    /// «после»). Один бинарный поиск на вызов.
    /// </summary>
    public static bool TryNodesAroundMoment(
        IReadOnlyList<ShipPredictionNode> nodes,
        IReadOnlyList<PredictionSegment> segments,
        double timeSec,
        out ShipPredictionNode before,
        out ShipPredictionNode after,
        out double fraction)
    {
        before = default;
        after = default;
        fraction = 0;
        if (nodes.Count < 2 || timeSec < nodes[0].GameTimeSec || timeSec > nodes[^1].GameTimeSec)
        {
            return false;
        }

        var low = 0;
        var high = nodes.Count - 1;
        var foundInSegment = false;
        foreach (var segment in segments)
        {
            var segmentEnd = segment.StartIndex + segment.NodeCount - 1;
            if (timeSec < nodes[segment.StartIndex].GameTimeSec
                || timeSec > nodes[segmentEnd].GameTimeSec)
            {
                continue;
            }

            (low, high) = BinarySearchAround(nodes, segment.StartIndex, segmentEnd, timeSec);
            foundInSegment = true;
            break;
        }

        if (!foundInSegment)
        {
            (low, high) = BinarySearchAround(nodes, 0, nodes.Count - 1, timeSec);
        }

        before = nodes[low];
        after = nodes[high];
        var span = after.GameTimeSec - before.GameTimeSec;
        fraction = span > 1e-9 ? (timeSec - before.GameTimeSec) / span : 0;
        return true;
    }

    /// <summary>Линейная интерполяция мировых позиции и скорости между соседними узлами.</summary>
    public static ShipPredictionSample InterpolateState(
        ShipPredictionNode before, ShipPredictionNode after, double fraction) => new(
        before.State.Motion.PositionM
            + ((after.State.Motion.PositionM - before.State.Motion.PositionM) * fraction),
        before.State.Motion.VelocityMS
            + ((after.State.Motion.VelocityMS - before.State.Motion.VelocityMS) * fraction));

    /// <summary>Состояние корабля в момент линии; момент вне расчёта линии — false.</summary>
    public static bool TrySampleState(
        IReadOnlyList<ShipPredictionNode> nodes,
        IReadOnlyList<PredictionSegment> segments,
        double timeSec,
        out ShipPredictionSample sample)
    {
        sample = default;
        if (!TryNodesAroundMoment(nodes, segments, timeSec, out var before, out var after, out var fraction))
        {
            return false;
        }

        sample = InterpolateState(before, after, fraction);
        return true;
    }

    /// <summary>Один бинарный поиск узлов вокруг момента на низке [low, high]: возвращает
    /// пару соседних индексов, в промежутке которых лежит момент.</summary>
    private static (int Low, int High) BinarySearchAround(
        IReadOnlyList<ShipPredictionNode> nodes,
        int low,
        int high,
        double timeSec)
    {
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            if (nodes[middle].GameTimeSec <= timeSec)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        return (low, high);
    }
}
