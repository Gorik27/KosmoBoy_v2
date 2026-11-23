namespace KosmoBoy.App;

/// <summary>
/// Выбор периода для замыкания горизонта прогноза (тикет 56). Тикет 53 брал период только
/// с гелиоцентрической орбиты, и на обычной околопланетной орбите горизонт раздувался с
/// минут до года: линия пропадала на секунды после загрузки и тормозила кадр. Правило:
/// пока корабль доминируется не звездой и его орбита вокруг этого тела замкнута, период —
/// планетный (как до тикета 53); иначе — солнечный (звезда в роли доминирующего тела, либо
/// уход от планеты при сохранной связи со звездой: линия обязана замкнуться солнечным
/// эллипсом сразу после маневра). Незамкнутая солнечная орбита даёт null — интерфейс
/// спускается в гиперболическую ветку тикета 53.
/// </summary>
internal static class ForecastHorizon
{
    /// <summary>
    /// Период орбиты, которым замыкается горизонт прогноза; null — замкнутой орбиты нет.
    /// </summary>
    /// <param name="ship">Снимок своего корабля с орбитами вокруг доминирующего тела и Солнца.</param>
    /// <param name="starId">Идентификатор звезды карты; null — звезды нет в картине.</param>
    public static double? ClosedPeriodSec(KosmoBoy.Sim.ShipSnapshot ship, string? starId) =>
        ship.DominantBodyId != starId && ship.Orbit.PeriodSec is { } planetPeriodSec
            ? planetPeriodSec
            : ship.SolarOrbit.PeriodSec;

    /// <summary>
    /// Отображаемый горизонт прогноза (тикет 60). Расчёт остаётся с запасом 1,05 периода,
    /// но рисуется ровно один виток: если экранная ветка не длиннее периода, отображаемый
    /// горизонт — период; если экранная ветка длиннее (крупный экран или медленная орбита),
    /// линия рисуется до неё, и обрезка повторного витка не применяется. Незамкнутая орбита
    /// (null) отображаемого горизонта не имеет — гипербола рисуется целиком.
    /// </summary>
    /// <param name="closedPeriodSec">Период замкнутой орбиты; null — замкнутой орбиты нет.</param>
    /// <param name="screenBranchSec">Длина экранной ветки горизонта, с.</param>
    public static double? DisplayHorizonSec(double? closedPeriodSec, double screenBranchSec) =>
        closedPeriodSec is { } periodSec && screenBranchSec <= periodSec ? periodSec : null;

    /// <summary>
    /// Индекс последнего узла прогноза, который разрешено рисовать (тикет 60): при заданном
    /// отображаемом горизонте это последний узел с временем не позже «якорь + горизонт».
    /// Узлы дальше не рисуются ни как линия, ни как стыковая хорда, ни как точка «прогноз».
    /// Без отображаемого горизонта (гипербола или экранная ветка длиннее периода) рисуется
    /// весь прогноз.
    /// </summary>
    public static int LastDrawableNodeIndex(
        IReadOnlyList<KosmoBoy.Sim.ShipPredictionNode> nodes,
        double anchorGameTimeSec,
        double? displayHorizonSec)
    {
        if (displayHorizonSec is not { } horizonSec)
        {
            return nodes.Count - 1;
        }

        var cutoffGameTimeSec = anchorGameTimeSec + horizonSec;
        var lastIndex = nodes.Count - 1;
        while (lastIndex > 0 && nodes[lastIndex].GameTimeSec > cutoffGameTimeSec)
        {
            lastIndex--;
        }

        return lastIndex;
    }
}
