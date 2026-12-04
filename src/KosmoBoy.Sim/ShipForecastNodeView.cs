namespace KosmoBoy.Sim;

using System.Collections;

/// <summary>
/// Срез узлов кэша прогноза без копирования (тикет 42): при пределе 200 000 шагов каждый
/// снимок прогноза в виде массива стоил бы ~50 МБ мусора на кадр и провоцировал бы сборки
/// Gen2. Вью отдаёт первые <c>count</c> узлов списка кэша по индексу; <c>Count</c> всегда
/// ограничен текущей длиной списка, поэтому мутации кэша между публикацией и чтением снимка
/// не ломают его: срез хвоста приказом лишь укорачивает вид (сегменты следуют за ним лениво —
/// <see cref="ShipForecastSegmentView"/>, тикет 112), продление добавляет узлы за пределами
/// зафиксированного <c>count</c>. Снимок живёт один кадр интерфейса; содержательные чтения
/// после мутации кэша видят уже пересчитанную линию, а не прежнюю.
/// </summary>
internal sealed class ShipForecastNodeView(IReadOnlyList<ShipPredictionNode> source, int count)
    : IReadOnlyList<ShipPredictionNode>
{
    public int Count => Math.Min(count, source.Count);

    public ShipPredictionNode this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            return source[index];
        }
    }

    public IEnumerator<ShipPredictionNode> GetEnumerator()
    {
        var limit = Count;
        for (var index = 0; index < limit; index++)
        {
            yield return source[index];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
