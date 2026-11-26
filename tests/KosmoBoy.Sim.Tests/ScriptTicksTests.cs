namespace KosmoBoy.Sim.Tests;

/// <summary>Математика тиков программ (тикет 88, правило тикета 09 § 8) — без интерпретатора.</summary>
public sealed class ScriptTicksTests
{
    [Fact]
    public void Without_warp_the_effective_period_is_the_requested_one()
    {
        Assert.Equal(0.25, ScriptTicks.EffectivePeriodSec(0.25, 1));
        Assert.Equal(60, ScriptTicks.EffectivePeriodSec(60, 1));
        Assert.Equal(300, ScriptTicks.EffectivePeriodSec(300, 1));
        // Множитель ниже 1 и нечисловой трактуется как 1.
        Assert.Equal(0.25, ScriptTicks.EffectivePeriodSec(0.25, 0.5));
        Assert.Equal(60, ScriptTicks.EffectivePeriodSec(60, double.NaN));
        Assert.Equal(60, ScriptTicks.EffectivePeriodSec(60, -5));
    }

    [Fact]
    public void Ticks_thin_by_warp_divided_by_sixty()
    {
        // ×6000 → тики не чаще раза в 100 с игрового времени.
        Assert.Equal(100, ScriptTicks.EffectivePeriodSec(0.25, 6000));
        // ×10⁵ → раз в ~28 минут (тикет 09 § 8): 100000/60 = 1666.67 с.
        Assert.Equal(1e5 / 60.0, ScriptTicks.EffectivePeriodSec(300, 1e5), 2);
        // Большой период остаётся большим: прореживание не ускоряет тики.
        Assert.Equal(300, ScriptTicks.EffectivePeriodSec(300, 6000));
    }

    [Fact]
    public void Period_is_clamped_to_quarter_second_floor()
    {
        Assert.Equal(0.25, ScriptTicks.ClampPeriodSec(0.25));
        Assert.Equal(0.25, ScriptTicks.ClampPeriodSec(0.01));
        Assert.Equal(60, ScriptTicks.ClampPeriodSec(60));
        Assert.Equal(ScriptTicks.MinPeriodSec, 0.25);
    }
}
