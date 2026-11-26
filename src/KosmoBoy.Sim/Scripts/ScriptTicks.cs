namespace KosmoBoy.Sim;

/// <summary>
/// Математика тиков программ (тикет 88, правила тикета 09 § 8). Чистые функции без Python:
/// их зовёт ядро при каждом срабатывании тика, а юнит-тесты — напрямую, без интерпретатора.
/// </summary>
public static class ScriptTicks
{
    /// <summary>
    /// Нижняя граница периода тика (тикет 09 § 8): чаще четырёх раз в секунду игрового
    /// времени программы не тикают.
    /// </summary>
    public const double MinPeriodSec = 0.25;

    /// <summary>
    /// Прореживание на ускорении времени: тики не чаще раза в минуту реального времени,
    /// поэтому эффективный период сравнивается с множителем, делённым на 60.
    /// </summary>
    public const double WarpDilutionDivisorSec = 60.0;

    /// <summary>
    /// Эффективный период тика: max(период, max(1, множитель)/60). Множитель ниже 1 или
    /// нечисловой трактуется как 1 — без ускорения тики редеют только большим периодом.
    /// </summary>
    public static double EffectivePeriodSec(double periodSec, double warpMultiplier)
    {
        var warp = double.IsFinite(warpMultiplier) && warpMultiplier > 1 ? warpMultiplier : 1;
        return Math.Max(periodSec, warp / WarpDilutionDivisorSec);
    }

    /// <summary>Период тика после клампа снизу; верхней границы нет — редкий тик безвреден.</summary>
    public static double ClampPeriodSec(double periodSec) => Math.Max(MinPeriodSec, periodSec);
}
