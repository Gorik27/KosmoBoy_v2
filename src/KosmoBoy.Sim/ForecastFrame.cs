namespace KosmoBoy.Sim;

/// <summary>
/// Выбранная клиентом система отсчёта тела рамки прогноза (тикет 58): тело карты по
/// идентификатору, вариант «корабль» (перенос от текущей позиции корабля) или
/// <see cref="Auto"/> — прежний физический выбор по доминирующему телу
/// (<c>ShipForecastBuilder.ChooseFrameBody</c>). Значение по умолчанию — <see cref="Auto"/>:
/// консоль, тесты и headless без явного выбора СО сохраняют прежнее поведение.
/// Выбор рамки — свойство вида, а не физики: смена варианта переживается
/// <c>ShipForecastBuilder.RebaseFrameBody</c> без переинтегрирования траектории.
/// </summary>
public sealed record ForecastFrame(string? BodyId, bool IsShip)
{
    /// <summary>Выбор не задан: тело рамки выбирает ядро по доминирующему телу.</summary>
    public static readonly ForecastFrame Auto = new(null, false);

    /// <summary>Корабельная рамка: узлы хранят смещение от текущей позиции корабля.</summary>
    public static readonly ForecastFrame Ship = new(null, true);

    /// <summary>Рамка — тело карты по идентификатору (звезда или планета).</summary>
    public static ForecastFrame Body(string bodyId) => new(bodyId, false);
}
