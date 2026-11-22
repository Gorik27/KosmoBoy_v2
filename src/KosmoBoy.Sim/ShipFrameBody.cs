namespace KosmoBoy.Sim;

/// <summary>
/// Тело рамки прогноза в кэше (тикет 58): либо тело карты (<see cref="Body"/>), либо вариант
/// «корабль» — перенос от позиции корабля на момент якоря (<see cref="ShipAnchorPositionM"/>).
/// Узлы кэша хранят <c>PositionM − якорь</c>: для тела карты якорь берётся из эфемерид на время
/// узла, для корабля — фиксированный вектор позиции якоря. Значение <see cref="ShipAnchorPositionM"/>
/// обновляется при каждом <c>ShipForecastBuilder.RebaseFrameBody</c> позицией корабля из задания.
/// </summary>
internal readonly record struct ShipFrameBody(EventBody? Body, Vec2 ShipAnchorPositionM)
{
    /// <summary>Идентификатор корабельной рамки в <see cref="ShipPrediction.FrameBodyId"/>.</summary>
    public const string ShipId = "ship";

    /// <summary>Вариант «корабль»: тела карты нет, узлы считаются от позиции якоря.</summary>
    public bool IsShip => Body is null;

    /// <summary>Идентификатор рамки: идентификатор тела или <see cref="ShipId"/>.</summary>
    public string Id => Body?.Id ?? ShipId;
}
