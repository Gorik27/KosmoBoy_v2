extern alias KosmoBoyApp;

using ForecastHorizon = KosmoBoyApp::KosmoBoy.App.ForecastHorizon;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Единый горизонт расчёта (тикет 104): одна функция <c>ForecastHorizon.GoalSec</c> для всех
/// линий — баллистической, плановой, предпросмотра узла. Узел задаёт <c>extraLeadSec</c>.
/// </summary>
public sealed class ForecastHorizonGoalTests
{
    private const double HyperbolicFloorSec = 3_600;
    private const double HyperbolicCeilingSec = 20 * 365.25 * 86_400;

    [Fact]
    public void Hyperbola_reaches_the_screen_branch_when_it_is_longer()
    {
        // Гипербола (периода нет): горизонт не короче экранной ветки — линия доходит до края.
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 50_000,
            currentPeriodSec: null,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(50_000, goal, 6);
    }

    [Fact]
    public void Hyperbola_is_capped_by_the_ceiling()
    {
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 1e12,
            currentPeriodSec: null,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(HyperbolicCeilingSec, goal, 6);
    }

    [Fact]
    public void Closed_orbit_is_1_05_period_or_the_screen_branch_whichever_is_longer()
    {
        const double periodSec = 10_000;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        Assert.Equal(periodSec * 1.05, goal, 6);
    }

    [Fact]
    public void Extra_lead_is_added_to_a_closed_orbit_horizon()
    {
        const double periodSec = 10_000;
        const double leadSec = 25_000;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: leadSec);
        Assert.Equal(periodSec * 1.05 + leadSec, goal, 6);
    }

    [Fact]
    public void Extra_lead_defaults_to_zero()
    {
        var withDefault = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: 10_000,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec);
        var explicitZero = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: 10_000,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: 0);
        Assert.Equal(withDefault, explicitZero, 6);
    }

    [Fact]
    public void Node_already_behind_the_anchor_leaves_only_the_orbit_closure()
    {
        // Узел позади якоря (прожиг начался): вызывающий код отсекает время до узла нулём,
        // поэтому горизонт равен 1,05·P — без отрицательного слагаемого (тикет 90, Д4).
        const double periodSec = 5_500;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 0,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: 0);
        Assert.Equal(periodSec * 1.05, goal, 6);
    }

    [Fact]
    public void Node_on_a_later_revolution_is_covered_by_the_horizon()
    {
        // Узел на несколько витков вперёд: горизонт не короче времени до узла плюс виток.
        const double periodSec = 10_000;
        const double nodeLeadSec = 3.5 * periodSec;
        var goal = ForecastHorizon.GoalSec(
            screenBranchSec: 1_000,
            currentPeriodSec: periodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: HyperbolicCeilingSec,
            extraLeadSec: nodeLeadSec);
        Assert.True(goal >= nodeLeadSec + periodSec,
            $"Горизонт {goal:0} с не покрывает узел на {nodeLeadSec:0} с плюс виток.");
    }
}
