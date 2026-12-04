namespace KosmoBoy.Sim;

using System.Collections;

/// <summary>
/// Сегменты опубликованного синхронного прогноза, согласованные с видом узлов кэша
/// (тикет 112): при публикации сегменты считаются по текущему числу узлов, но принятый
/// приказ срезает хвост кэша под уже выданным снимком — список узлов укорачивается.
/// Сегменты пересчитываются лениво, как только число узлов вида перестанет совпадать
/// с числом, под которым они были построены, и запоминаются: чтение ранее опубликованного
/// прогноза после среза не бросает исключений, а сегменты не ссылаются за пределы
/// <see cref="ShipForecastNodeView.Count"/> узлов. Пока кэш не мутирует, пересчёта нет —
/// повторные чтения отдают запомненный массив.
/// </summary>
internal sealed class ShipForecastSegmentView(ShipForecastNodeView nodes)
    : IReadOnlyList<PredictionSegment>
{
    private PredictionSegment[] _segments = [];
    private int _builtForNodeCount = -1;

    public int Count => GetSegments().Length;

    public PredictionSegment this[int index]
    {
        get
        {
            var segments = GetSegments();
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, segments.Length);
            return segments[index];
        }
    }

    public IEnumerator<PredictionSegment> GetEnumerator()
    {
        foreach (var segment in GetSegments())
        {
            yield return segment;
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private PredictionSegment[] GetSegments()
    {
        var nodeCount = nodes.Count;
        // Ключ пересчёта — число узлов вида. Снимок живёт один кадр, и за время его жизни
        // число узлов меняется только срезом хвоста приказа (вниз), поэтому повторного
        // совпадения с уже построенным числом при живом снимке не бывает (тикет 112).
        if (_builtForNodeCount != nodeCount)
        {
            _segments = PredictionSegment.Build(nodes, nodeCount);
            _builtForNodeCount = nodeCount;
        }

        return _segments;
    }
}
