extern alias KosmoBoyApp;

using NodeMoment = KosmoBoyApp::KosmoBoy.App.NodeMoment;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Момент узла манёвра (тикет 128): разложение на витки и долю, сборка, сдвиг витков,
/// ползунок «момент в витке», квантование постановки, момент перетаскивания и зажим
/// к отображаемому диапазону. Числа закреплены как сегодня в GameView — поведение не меняется.
/// </summary>
public sealed class NodeMomentTests
{
    private const double Lead = NodeMoment.MinLeadSec; // 60 с
    private const double Now = 1000.0;
    private const double Period = 400.0;

    private static void AssertDecomposition(double timeSec, int revolutions, double fractionSec)
    {
        var actual = NodeMoment.Decompose(timeSec, Now, Period);
        Assert.Equal(revolutions, actual.Revolutions);
        Assert.Equal(fractionSec, actual.FractionSec, 10);
    }

    [Fact]
    public void Decompose_FirstRevolutionInsideRange_ReturnsRevolutionAndFraction()
    {
        // now + 0·period + 150 — внутри [упреждение; period − упреждение] = [60; 340].
        AssertDecomposition(Now + 150.0, 0, 150.0);
    }

    [Fact]
    public void Decompose_LaterRevolution_ReturnsThatRevolution()
    {
        AssertDecomposition(Now + 2 * Period + 250.0, 2, 250.0);
    }

    [Fact]
    public void Decompose_BeforeNow_ClampsToZeroAndLead()
    {
        AssertDecomposition(Now - 500.0, 0, Lead);
    }

    [Fact]
    public void Decompose_FractionBelowLead_ClampsToLead_SameRevolution()
    {
        AssertDecomposition(Now + Period + 10.0, 1, Lead);
    }

    [Fact]
    public void Decompose_FractionPastEnd_ClampsToPeriodMinusLead_SameRevolution()
    {
        AssertDecomposition(Now + Period + 390.0, 1, Period - Lead);
    }

    [Fact]
    public void FractionWithin_StoredRevolution_ClampsFractionToLead()
    {
        // Виток хранится в плане узла (2), а момент уже внутри предыдущего витка:
        // доля считается от хранящегося витка и зажимается к упреждению (как в GameView).
        Assert.Equal(Lead, NodeMoment.FractionWithin(13800.0, 5401.0, 5400.0, 2), 10);
    }

    [Fact]
    public void FractionWithin_InsideStoredRevolution_KeepsFraction()
    {
        Assert.Equal(150.0, NodeMoment.FractionWithin(Now + Period + 150.0, Now, Period, 1), 10);
    }

    [Fact]
    public void Decompose_WhenGameTimeAdvancedPastPlacement_DerivesRevolution()
    {
        // Тот же момент, что в FractionWithin_StoredRevolution_ClampsFractionToLead:
        // разложение выводит виток из момента — здесь это виток 1, доля 2999 с.
        var d = NodeMoment.Decompose(13800.0, 5401.0, 5400.0);
        Assert.Equal(1, d.Revolutions);
        Assert.Equal(2999.0, d.FractionSec, 10);
    }

    [Fact]
    public void FractionToSlider_OfStoredRevolutionFraction_IsZero_WhenDerivedRouteIsNot()
    {
        // Ползунок в GameView использует долю от хранящегося витка: зажим к упреждению → 0.
        var storedFraction = NodeMoment.FractionWithin(13800.0, 5401.0, 5400.0, 2);
        Assert.Equal(0.0, NodeMoment.FractionToSlider(storedFraction, 5400.0), 10);
        var derivedFraction = NodeMoment.Decompose(13800.0, 5401.0, 5400.0).FractionSec;
        Assert.True(NodeMoment.FractionToSlider(derivedFraction, 5400.0) > 0.55);
    }

    [Fact]
    public void Compose_IsInverseOfDecompose()
    {
        var d = NodeMoment.Decompose(Now + 3 * Period + 200.0, Now, Period);
        var composed = NodeMoment.Compose(Now, Period, d.Revolutions, d.FractionSec);
        AssertDecomposition(composed, d.Revolutions, d.FractionSec);
    }

    [Fact]
    public void ShiftRevolutions_Up_KeepsFraction_IncreasesRevolution()
    {
        var d = NodeMoment.Decompose(Now + Period + 120.0, Now, Period);
        var shifted = NodeMoment.ShiftRevolutions(d.Revolutions, 1);
        var composed = NodeMoment.Compose(Now, Period, shifted, d.FractionSec);
        Assert.Equal(2, shifted);
        AssertDecomposition(composed, 2, 120.0);
    }

    [Fact]
    public void ShiftRevolutions_Down_AtZero_StaysAtZero()
    {
        Assert.Equal(0, NodeMoment.ShiftRevolutions(0, -1));
    }

    [Fact]
    public void ShiftRevolutions_Down_AboveZero_Decreases()
    {
        Assert.Equal(1, NodeMoment.ShiftRevolutions(2, -1));
    }

    [Fact]
    public void FractionToSlider_AtLead_IsZero()
    {
        Assert.Equal(0.0, NodeMoment.FractionToSlider(Lead, Period), 10);
    }

    [Fact]
    public void FractionToSlider_AtPeriodMinusLead_IsOne()
    {
        Assert.Equal(1.0, NodeMoment.FractionToSlider(Period - Lead, Period), 10);
    }

    [Fact]
    public void FractionToSlider_AtMiddle_IsHalf()
    {
        Assert.Equal(0.5, NodeMoment.FractionToSlider(Period / 2, Period), 10);
    }

    [Fact]
    public void SliderRoundTrip_PlainFraction_ReturnsOriginal()
    {
        var fraction = 137.0;
        var slider = NodeMoment.FractionToSlider(fraction, Period);
        Assert.Equal(fraction, NodeMoment.SliderToFraction(slider, Period), 10);
    }

    [Fact]
    public void SliderToFraction_AtOne_IsPeriodMinusLead()
    {
        Assert.Equal(Period - Lead, NodeMoment.SliderToFraction(1.0, Period), 10);
    }

    [Fact]
    public void QuantizePlacement_StepZero_OnlyDecomposes()
    {
        var placement = NodeMoment.QuantizePlacement(Now + Period + 150.0, Now, Period, 0, Now);
        Assert.Equal(Now + Period + 150.0, placement.TimeSec, 10);
        Assert.Equal(1, placement.Revolutions);
    }

    [Fact]
    public void QuantizePlacement_WithStep_LandsOnGridThenDecomposes()
    {
        // Шаг 50 с от якоря Now: сырой момент Now + Period + 173 снапится к Now + Period + 150.
        var placement = NodeMoment.QuantizePlacement(Now + Period + 173.0, Now, Period, 50.0, Now);
        Assert.Equal(Now + Period + 150.0, placement.TimeSec, 10);
        Assert.Equal(1, placement.Revolutions);
    }

    [Fact]
    public void QuantizePlacement_OpenOrbit_ClampsToNowPlusLead_NoRevolutions()
    {
        var placement = NodeMoment.QuantizePlacement(Now - 300.0, Now, 0, 0, Now);
        Assert.Equal(Now + Lead, placement.TimeSec, 10);
        Assert.Equal(0, placement.Revolutions);
    }

    [Fact]
    public void QuantizePlacement_OpenOrbit_KeepsLaterMoment()
    {
        var placement = NodeMoment.QuantizePlacement(Now + 5000.0, Now, 0, 0, Now);
        Assert.Equal(Now + 5000.0, placement.TimeSec, 10);
        Assert.Equal(0, placement.Revolutions);
    }

    [Fact]
    public void DragMoment_SnapsFromRevolutionStart_ClampsFraction_KeepsRevolution()
    {
        // Виток 2, сырой момент чуть ниже упреждения внутри витка → доля зажата к 60 с.
        var moment = NodeMoment.DragMoment(Now + 2 * Period + 5.0, Now, Period, 2, 0);
        Assert.Equal(Now + 2 * Period + Lead, moment, 10);
    }

    [Fact]
    public void DragMoment_InsideRange_SnapsToGrid()
    {
        // Шаг 50 с от начала витка: сырой Now + 2·period + 173 → Now + 2·period + 150.
        var moment = NodeMoment.DragMoment(Now + 2 * Period + 173.0, Now, Period, 2, 50.0);
        Assert.Equal(Now + 2 * Period + 150.0, moment, 10);
    }

    [Fact]
    public void ClampToDrawable_BeyondLastDrawable_PullsToLastMinusLead()
    {
        var lastDrawable = 5000.0;
        Assert.Equal(lastDrawable - Lead, NodeMoment.ClampToDrawable(9000.0, lastDrawable), 10);
    }

    [Fact]
    public void ClampToDrawable_Negative_ClampsToZero()
    {
        Assert.Equal(0.0, NodeMoment.ClampToDrawable(-100.0, 5000.0), 10);
    }

    [Fact]
    public void ClampToDrawable_NoDrawableNodes_OnlyFloorAtZero()
    {
        Assert.Equal(0.0, NodeMoment.ClampToDrawable(-100.0, double.PositiveInfinity), 10);
    }
}
