using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Поперечная (радиальная) ось базиса Δv узла — «наружу» от тела отсчёта (тикет 138):
/// знак оси выбирается по относительному положению, а не направлением витка.
/// </summary>
public sealed class NodeRadialOutwardTests
{
    private const double EarthMu = 3.986004418e14;
    private const double LeoRadiusM = 6.7e6;
    private const double SunMu = 1.32712440018e20;

    [Fact]
    public void Circular_orbit_outward_axis_points_away_from_body_in_both_spin_directions()
    {
        var ccw = Frame(CircularState(LeoRadiusM, counterclockwise: true));
        var cw = Frame(CircularState(LeoRadiusM, counterclockwise: false));

        AssertOutward(ccw);
        AssertOutward(cw);
    }

    [Fact]
    public void Elliptic_orbit_outward_axis_points_away_from_body_at_several_points()
    {
        // Эллипсы обоих направлений витка: разгон и торможение на круговой орбите.
        var (p0, v0) = CircularState(LeoRadiusM, counterclockwise: true);
        var ccwElements = ManeuverNodeMath.ElementsFromState(EarthMu, p0, v0 + (Unit(v0) * 100), 0)!;
        var cwElements = ManeuverNodeMath.ElementsFromState(
            EarthMu, p0, MirrorVelocity(v0 + (Unit(v0) * 100)), 0)!;

        var periodCcw = ccwElements.PeriodSec!.Value;
        for (var fraction = 0.0; fraction < 1.0; fraction += 0.17)
        {
            var ccwState = ManeuverNodeMath.StateAtTime(ccwElements, EarthMu, fraction * periodCcw);
            AssertOutward(Frame((ccwState.PositionM, ccwState.VelocityMS)));

            var cwState = ManeuverNodeMath.StateAtTime(cwElements, EarthMu, fraction * periodCcw);
            AssertOutward(Frame((cwState.PositionM, cwState.VelocityMS)));
        }
    }

    [Fact]
    public void Strictly_radial_velocity_keeps_plus_ninety_degree_sign()
    {
        // Вырожденный случай: скорость строго радиальна, оба перпендикуляра равно удалены
        // от тела — знак прежний, поворот на +90°, детерминированный.
        var position = new Vec2(LeoRadiusM, 0);
        var velocity = new Vec2(1000, 0);
        var frame = TestNodeFrames.Earth(velocity, position);
        var (along, radial) = ManeuverNodeMath.DvBasis(frame);

        Assert.Equal(1, along.Length, 12);
        Assert.Equal(new Vec2(0, 1).X, radial.X, 12);
        Assert.Equal(new Vec2(0, 1).Y, radial.Y, 12);
    }

    [Fact]
    public void Dv_vector_round_trip_holds_for_both_spin_directions()
    {
        var ccw = Frame(CircularState(LeoRadiusM, counterclockwise: true));
        var cw = Frame(CircularState(LeoRadiusM, counterclockwise: false));

        foreach (var frame in new[] { ccw, cw })
        {
            var world = ManeuverNodeMath.DvVector(frame, dvAlong: 40, dvPerp: 7);
            var (dvAlong, dvPerp) = ManeuverNodeMath.ToAlongPerp(frame, world);
            Assert.Equal(40, dvAlong, 9);
            Assert.Equal(7, dvPerp, 9);
        }
    }

    [Fact]
    public void Fixed_angle_plan_with_perp_component_burns_outward_in_both_spin_directions()
    {
        foreach (var state in new[]
                 {
                     CircularState(LeoRadiusM, counterclockwise: true),
                     CircularState(LeoRadiusM, counterclockwise: false),
                 })
        {
            var frame = Frame(state);
            var plan = ManeuverNodeMath.BuildOrders(
                nodeTimeSec: 1234.56, dvAlongMS: 100, dvPerpMS: 90, frame: frame, turnStartTimeSec: 900);

            Assert.NotNull(plan);
            Assert.False(plan.IsPreset);
            // Направление прожига — на внешней стороне орбиты: прочь от тела отсчёта.
            var dir = new Vec2(Math.Cos(plan.DirectionRad), Math.Sin(plan.DirectionRad));
            Assert.True(Dot(dir, frame.RelativePositionM) > 0);
        }
    }

    [Fact]
    public void Zero_perp_node_plan_is_unchanged_by_the_outward_rule()
    {
        foreach (var state in new[]
                 {
                     CircularState(LeoRadiusM, counterclockwise: true),
                     CircularState(LeoRadiusM, counterclockwise: false),
                 })
        {
            var frame = Frame(state);
            var plan = ManeuverNodeMath.BuildOrders(
                nodeTimeSec: 1234.56, dvAlongMS: 100, dvPerpMS: 0, frame: frame, turnStartTimeSec: 900);

            Assert.NotNull(plan);
            Assert.True(plan.IsPreset);
            Assert.True(plan.PresetPrograde);
            Assert.Equal(100.0, plan.DeltaVMS, 9);
        }
    }

    private static void AssertOutward(NodeFrameInfo frame)
    {
        var (along, radial) = ManeuverNodeMath.DvBasis(frame);
        Assert.Equal(1, along.Length, 12);
        Assert.Equal(1, radial.Length, 12);
        // Ось перпендикулярна скорости и направлена наружу: скалярное произведение
        // с относительным положением положительно (правило тикета 138).
        Assert.Equal(0, Dot(radial, Unit(frame.RelativeVelocityMS)), 12);
        Assert.True(Dot(radial, frame.RelativePositionM) > 0);
    }

    private static (Vec2 Position, Vec2 Velocity) CircularState(double radiusM, bool counterclockwise)
    {
        const double angleRad = 0.35;
        var speed = Math.Sqrt(EarthMu / radiusM);
        var position = new Vec2(radiusM * Math.Cos(angleRad), radiusM * Math.Sin(angleRad));
        var velocity = counterclockwise
            ? new Vec2(-speed * Math.Sin(angleRad), speed * Math.Cos(angleRad))
            : new Vec2(speed * Math.Sin(angleRad), -speed * Math.Cos(angleRad));
        return (position, velocity);
    }

    private static NodeFrameInfo Frame((Vec2 Position, Vec2 Velocity) state) =>
        TestNodeFrames.Earth(state.Velocity, state.Position);

    private static Vec2 MirrorVelocity(Vec2 velocity) => new(velocity.X, -velocity.Y);

    private static Vec2 Unit(Vec2 v) => v / v.Length;

    private static double Dot(Vec2 a, Vec2 b) => (a.X * b.X) + (a.Y * b.Y);
}
