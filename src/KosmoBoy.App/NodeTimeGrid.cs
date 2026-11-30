namespace KosmoBoy.App;

/// <summary>
/// Шаг сетки времени узла манёвра от экранного масштаба (тикет 96): соседние допустимые
/// положения узла отстоят вдоль линии прогноза на ~<see cref="StepPx"/> px экрана.
/// Шаг времени = (пиксели × метры на пиксель) / скорость вдоль линии. Возвращает 0 —
/// «сетки нет» (нулевая скорость или мусор на входе): время не квантуется, поведение прежнее.
/// </summary>
internal static class NodeTimeGrid
{
    /// <summary>Экранное расстояние между соседними допустимыми положениями узла, px.
    /// 1 px — по ощущению от живого окна: 10 px ощущались грубыми (тикет 96, правка игрока).</summary>
    public const double StepPx = 1;

    /// <summary>Скорости ниже порога не дают осмысленной сетки: 1 см/с вдоль линии.</summary>
    public const double MinSpeedMS = 0.01;

    public static double StepSec(double metersPerPixel, double speedMS)
    {
        if (!double.IsFinite(metersPerPixel) || metersPerPixel <= 0
            || !double.IsFinite(speedMS) || speedMS < MinSpeedMS)
        {
            return 0;
        }

        var step = (StepPx * metersPerPixel) / speedMS;
        return double.IsFinite(step) && step > 0 ? step : 0;
    }

    /// <summary>Квантование времени к сетке, привязанной к <paramref name="anchorSec"/>
    /// (начало витка при замкнутой орбите, иначе якорь прогноза).</summary>
    public static double SnapSec(double timeSec, double anchorSec, double stepSec)
        => stepSec > 0
            ? anchorSec + (Math.Round((timeSec - anchorSec) / stepSec) * stepSec)
            : timeSec;
}
