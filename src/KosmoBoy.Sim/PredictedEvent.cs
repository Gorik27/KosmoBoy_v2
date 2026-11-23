namespace KosmoBoy.Sim;

/// <summary>Вид предсказанного события: то, что прогноз нашёл на своём горизонте.</summary>
public enum PredictedEventKind
{
    /// <summary>Минимальное сближение с телом: расстояние перестало убывать и начало расти.</summary>
    ClosestApproach = 0,

    /// <summary>Столкновение с телом карты (тикет 67): траектория пересекает радиус тела.</summary>
    BodyImpact = 1,
}

/// <summary>
/// Событие, найденное предрасчётом: момент, тело и расстояние в этот момент.
/// Это не запись журнала: событие прогноза ещё не случилось и в состояние мира не входит.
/// </summary>
public sealed record PredictedEvent
{
    public required PredictedEventKind Kind { get; init; }

    public required double GameTimeSec { get; init; }

    public required string BodyId { get; init; }

    public required string BodyName { get; init; }

    /// <summary>Расстояние между объектом и телом в момент события, м.</summary>
    public required double DistanceM { get; init; }

    /// <summary>
    /// Имя вида в данных (snake_case): устойчивое имя для разбора и файлов.
    /// В журнал боя событие прогноза не попадает — оно ещё не случилось.
    /// </summary>
    public string KindName => DataNames.Of(Kind);
}
