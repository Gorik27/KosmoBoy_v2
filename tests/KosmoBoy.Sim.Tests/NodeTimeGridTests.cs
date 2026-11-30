extern alias KosmoBoyApp;

using NodeTimeGrid = KosmoBoyApp::KosmoBoy.App.NodeTimeGrid;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Шаг сетки времени узла манёвра от экранного масштаба (тикет 96): шаг = StepPx px ×
/// метры на пиксель / скорость вдоль линии. Закреплены: арифметика, отказ от сетки
/// при нулевой скорости и мусорном вводе, квантование к якорю, идемпотентность.
/// </summary>
public sealed class NodeTimeGridTests
{
    private const double Px = NodeTimeGrid.StepPx;

    [Fact]
    public void Step_is_pixels_times_meters_per_pixel_over_speed()
    {
        // StepPx px при 1000 м/px и скорости 100 м/с — StepPx × 10 с.
        Assert.Equal(Px * 10, NodeTimeGrid.StepSec(1000, 100), 9);
        // StepPx px при 1e9 м/px и скорости 30 000 м/с (гелиоцентрический масштаб).
        Assert.Equal(Px * 1e9 / 30000, NodeTimeGrid.StepSec(1e9, 30000), 9);
    }

    [Fact]
    public void Step_shrinks_with_zoom_in()
    {
        var coarse = NodeTimeGrid.StepSec(1e9, 30000);
        var fine = NodeTimeGrid.StepSec(1e7, 30000);
        Assert.True(fine < coarse);
        Assert.Equal(coarse / 100, fine, 9);
    }

    [Fact]
    public void Zero_or_garbage_inputs_disable_grid()
    {
        Assert.Equal(0, NodeTimeGrid.StepSec(0, 100), 9);
        Assert.Equal(0, NodeTimeGrid.StepSec(-5, 100), 9);
        Assert.Equal(0, NodeTimeGrid.StepSec(double.NaN, 100), 9);
        Assert.Equal(0, NodeTimeGrid.StepSec(double.PositiveInfinity, 100), 9);
        Assert.Equal(0, NodeTimeGrid.StepSec(1000, 0), 9);
        Assert.Equal(0, NodeTimeGrid.StepSec(1000, NodeTimeGrid.MinSpeedMS / 2), 9);
        Assert.Equal(0, NodeTimeGrid.StepSec(1000, double.NaN), 9);
    }

    [Fact]
    public void Snap_moves_time_to_nearest_grid_point()
    {
        // Якорь 0, шаг 100: 149 → 100, 150 → 200 (banker's rounding не на полушаге).
        Assert.Equal(100, NodeTimeGrid.SnapSec(149, 0, 100), 9);
        Assert.Equal(200, NodeTimeGrid.SnapSec(150.0001, 0, 100), 6);
        // Якорь 3600, шаг 60: точка сетки остаётся на месте.
        Assert.Equal(3600, NodeTimeGrid.SnapSec(3600, 3600, 60), 9);
        Assert.Equal(3720, NodeTimeGrid.SnapSec(3695, 3600, 60), 9);
    }

    [Fact]
    public void Snap_without_grid_keeps_time()
    {
        Assert.Equal(1234.5, NodeTimeGrid.SnapSec(1234.5, 0, 0), 9);
    }

    [Fact]
    public void Snap_is_idempotent()
    {
        var snapped = NodeTimeGrid.SnapSec(1237.3, 3600, 60);
        Assert.Equal(snapped, NodeTimeGrid.SnapSec(snapped, 3600, 60), 9);
    }
}
