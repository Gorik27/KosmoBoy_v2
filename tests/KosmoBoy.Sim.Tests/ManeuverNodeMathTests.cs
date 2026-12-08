using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Математика узла манёвра (тикет 81) — эквивалент смок-стенда smoke49.js прототипа 49:
/// элементы орбиты из состояния и обратно, дуга после узла стартует в узле, знаковая аномалия
/// гиперболы, пресеты Δv, план приказов, время доворота.
/// </summary>
public sealed class ManeuverNodeMathTests
{
    private const double EarthMu = 3.986004418e14;
    private const double SunMu = 1.32712440018e20;
    private const double LeoRadiusM = 6.7e6;

    private static (Vec2 Position, Vec2 Velocity) CircularState(double radiusM, double angleRad = 0.35)
    {
        var speed = Math.Sqrt(EarthMu / radiusM);
        return (new Vec2(radiusM * Math.Cos(angleRad), radiusM * Math.Sin(angleRad)),
                new Vec2(-speed * Math.Sin(angleRad), speed * Math.Cos(angleRad)));
    }

    [Fact]
    public void Circular_orbit_gives_zero_eccentricity_and_period_5458_seconds()
    {
        var (position, velocity) = CircularState(LeoRadiusM);
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, position, velocity, 1000);

        Assert.NotNull(elements);
        Assert.Equal(NodeOrbitKind.Ellipse, elements.Kind);
        Assert.Equal(0, elements.Eccentricity, 9);
        Assert.Equal(LeoRadiusM, elements.SemiMajorAxisM, 1);
        Assert.True(elements.CounterClockwise);
        // 2·π·sqrt(r³/μ) ≈ 5458 c — известное число орбиты МКС-высоты.
        Assert.Equal(5458, elements.PeriodSec!.Value, 0);
        Assert.Equal(1000, elements.PeriapsisTimeSec, 1);
    }

    [Fact]
    public void Elements_and_state_at_time_round_trip_several_orbit_shapes()
    {
        const double t0 = 4321;
        // Круговая, эллипс по/против часовой, гипербола.
        var cases = new List<(double Mu, Vec2 Position, Vec2 Velocity)>
        {
            Make(CircularState(LeoRadiusM)),
            Make(ProgradeBurn(100)),
            Make(RetrogradeBurn(100)),
            Make(ClockwiseState()),
            Make(EscapeState(1.05)),
        };
        foreach (var (mu, position, velocity) in cases)
        {
            var elements = ManeuverNodeMath.ElementsFromState(mu, position, velocity, t0);
            Assert.NotNull(elements);
            var back = ManeuverNodeMath.StateAtTime(elements, mu, t0);
            Assert.Equal(position.X, back.PositionM.X, 3);
            Assert.Equal(position.Y, back.PositionM.Y, 3);
            Assert.Equal(velocity.X, back.VelocityMS.X, 6);
            Assert.Equal(velocity.Y, back.VelocityMS.Y, 6);
        }
    }

    [Fact]
    public void Prograde_burn_at_circular_orbit_makes_the_burn_point_the_periapsis()
    {
        var (position, velocity) = ProgradeBurn(100);
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, position, velocity, 0);

        Assert.NotNull(elements);
        // Точка разгона по движению на круговой орбите становится перицентром нового эллипса.
        Assert.Equal(LeoRadiusM, elements.PeriapsisRadiusM, 0);
        Assert.True(elements.ApoapsisRadiusM!.Value > LeoRadiusM);
        // Энергия: v²/2 − μ/r = −μ/(2a).
        var v2 = velocity.LengthSquared;
        var expectedA = 1 / ((2 / LeoRadiusM) - (v2 / EarthMu));
        Assert.Equal(expectedA, elements.SemiMajorAxisM, 1);
    }

    [Fact]
    public void Retrograde_burn_lowers_the_periapsis_to_about_6_point_36_megameters()
    {
        var (position, velocity) = RetrogradeBurn(100);
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, position, velocity, 0);

        Assert.NotNull(elements);
        // Точка торможения — апоцентр нового эллипса.
        Assert.Equal(LeoRadiusM, elements.ApoapsisRadiusM!.Value, 0);
        Assert.Equal((2 * elements.SemiMajorAxisM) - LeoRadiusM, elements.PeriapsisRadiusM, 0);
        Assert.True(elements.PeriapsisRadiusM < LeoRadiusM);
        // В момент перицентра радиус совпадает с расчётным.
        var atPeri = ManeuverNodeMath.StateAtTime(elements, EarthMu, elements.PeriapsisTimeSec);
        Assert.Equal(elements.PeriapsisRadiusM, atPeri.RadiusM, 0);
    }

    [Fact]
    public void Clockwise_orbit_keeps_period_and_round_trips()
    {
        var (position, velocity) = ClockwiseState();
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, position, velocity, 1000);

        Assert.NotNull(elements);
        Assert.False(elements.CounterClockwise);
        Assert.Equal(5458, elements.PeriodSec!.Value, 0);
        var back = ManeuverNodeMath.StateAtTime(elements, EarthMu, 1000);
        Assert.Equal(position.X, back.PositionM.X, 3);
        Assert.Equal(velocity.Y, back.VelocityMS.Y, 6);
    }

    [Fact]
    public void Escape_orbit_is_hyperbola_with_signed_forward_time()
    {
        var (position, velocity) = EscapeState(1.05);
        var t0 = 10_000;
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, position, velocity, t0);

        Assert.NotNull(elements);
        Assert.Equal(NodeOrbitKind.Hyperbola, elements.Kind);
        Assert.True(elements.SemiMajorAxisM < 0);
        Assert.Null(elements.PeriodSec);
        Assert.Null(elements.ApoapsisRadiusM);

        // Время полёта вперёд: от аномалии в t0 до аномалии в t0+600 — ровно 600 с.
        var now = ManeuverNodeMath.StateAtTime(elements, EarthMu, t0);
        var later = ManeuverNodeMath.StateAtTime(elements, EarthMu, t0 + 600);
        var flightSec = ManeuverNodeMath.ForwardSec(elements, now.TrueAnomalyRad, later.TrueAnomalyRad);
        Assert.Equal(600, flightSec, 3);

        // Дуга после узла обязана начинаться в узле: полёт от своей же аномалии в момент t0 — ноль.
        Assert.Equal(0, ManeuverNodeMath.ForwardSec(elements, now.TrueAnomalyRad, now.TrueAnomalyRad), 6);
    }

    [Fact]
    public void Hyperbola_anomaly_before_periapsis_is_negative()
    {
        // Состояние за 600 с до прохождения перицентра гиперболы.
        var escape = EscapeState(1.05);
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, escape.Position, escape.Velocity, 0);
        Assert.NotNull(elements);
        var before = ManeuverNodeMath.StateAtTime(elements, EarthMu, elements.PeriapsisTimeSec - 600);

        Assert.True(before.TrueAnomalyRad < 0, "До перицентра гиперболы аномалия обязана быть отрицательной.");
        // Знаковая аномалия точки совпадает с аномалией состояния.
        var pointAnomaly = ManeuverNodeMath.AnomalyAtPoint(elements, before.PositionM);
        Assert.Equal(before.TrueAnomalyRad, pointAnomaly, 9);
        // А в перицентре — ноль.
        var atPeri = ManeuverNodeMath.StateAtTime(elements, EarthMu, elements.PeriapsisTimeSec);
        Assert.Equal(0, ManeuverNodeMath.AnomalyAtPoint(elements, atPeri.PositionM), 9);
    }

    [Fact]
    public void Ellipse_anomaly_at_point_reads_direction_from_periapsis()
    {
        var (position, velocity) = CircularState(LeoRadiusM, angleRad: 0);
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, position, velocity, 0);
        Assert.NotNull(elements);
        // Аргумент перицентра круговой орбиты — направление радиуса (0).
        Assert.Equal(0, elements.PeriapsisArgumentRad, 9);
        // Точка на луче +90° против часовой (обход ccw) — аномалия +π/2.
        var point = new Vec2(0, LeoRadiusM);
        Assert.Equal(Math.PI / 2, ManeuverNodeMath.AnomalyAtPoint(elements, point), 9);
    }

    [Fact]
    public void Forward_sec_covers_exactly_one_period_around_the_loop()
    {
        var (position, velocity) = ProgradeBurn(100);
        var elements = ManeuverNodeMath.ElementsFromState(EarthMu, position, velocity, 0);
        Assert.NotNull(elements);
        // От перицентра вперёд и от аномалии π/2 обратно к перицентру — вместе полный оборот.
        var there = ManeuverNodeMath.ForwardSec(elements, 0, Math.PI / 2);
        var back = ManeuverNodeMath.ForwardSec(elements, Math.PI / 2, 0);
        Assert.Equal(elements.PeriodSec!.Value, there + back, 3);
    }

    [Fact]
    public void Interplanetary_prograde_burn_raises_apoapsis_by_vis_viva()
    {
        const double r0 = 1.55e11;
        var vCirc = Math.Sqrt(SunMu / r0);
        var position = new Vec2(r0, 0);
        var velocity = new Vec2(0, vCirc + 3000);
        var elements = ManeuverNodeMath.ElementsFromState(SunMu, position, velocity, 0);

        Assert.NotNull(elements);
        // vis-viva: a = 1/(2/r − v²/μ).
        var expectedA = 1 / ((2 / r0) - ((vCirc + 3000) * (vCirc + 3000) / SunMu));
        Assert.Equal(expectedA, elements.SemiMajorAxisM, 0);
        Assert.Equal((2 * expectedA) - r0, elements.ApoapsisRadiusM!.Value, 0);
        Assert.Equal(2 * Math.PI * Math.Sqrt(Math.Pow(expectedA, 3) / SunMu), elements.PeriodSec!.Value, 0);
    }

    [Fact]
    public void Dv_basis_and_vector_round_trip()
    {
        var (_, velocity) = ProgradeBurn(0);
        var frame = NodeFrame(velocity);
        var (along, radial) = ManeuverNodeMath.DvBasis(frame);
        Assert.Equal(1, along.Length, 12);
        Assert.Equal(1, radial.Length, 12);
        // Радиальная ось — перпендикуляр к скорости, направленный наружу от тела отсчёта (тикет 138).
        Assert.Equal(0, (along.X * radial.X) + (along.Y * radial.Y), 12);
        Assert.True(((radial.X * frame.RelativePositionM.X) + (radial.Y * frame.RelativePositionM.Y)) > 0);
        var world = ManeuverNodeMath.DvVector(frame, dvAlong: 40, dvPerp: 7);
        var (dvAlong, dvPerp) = ManeuverNodeMath.ToAlongPerp(frame, world);
        Assert.Equal(40, dvAlong, 9);
        Assert.Equal(7, dvPerp, 9);
    }

    [Fact]
    public void Dv_basis_is_a_function_of_the_node_frame()
    {
        // Одинаковая относительная скорость у разных тел: базис тот же, тело рамки — своё (тикет 136).
        var (_, velocity) = CircularState(LeoRadiusM);
        var earth = NodeFrame(velocity, bodyId: "earth");
        var moon = NodeFrame(velocity, bodyId: "moon");
        var (earthAlong, earthRadial) = ManeuverNodeMath.DvBasis(earth);
        var (moonAlong, moonRadial) = ManeuverNodeMath.DvBasis(moon);
        Assert.Equal(earthAlong.X, moonAlong.X, 12);
        Assert.Equal(earthAlong.Y, moonAlong.Y, 12);
        Assert.Equal(earthRadial.X, moonRadial.X, 12);
        Assert.Equal(earthRadial.Y, moonRadial.Y, 12);
        Assert.NotEqual(earth.BodyId, moon.BodyId);
        // Другое направление относительной скорости — другой базис.
        var other = NodeFrame(new Vec2(-velocity.Y, velocity.X));
        var (otherAlong, _) = ManeuverNodeMath.DvBasis(other);
        Assert.NotEqual(earthAlong.X, otherAlong.X, 9);
    }

    [Fact]
    public void Build_orders_uses_preset_for_pure_prograde_and_rounds_values()
    {
        var (_, velocity) = CircularState(LeoRadiusM);
        var plan = ManeuverNodeMath.BuildOrders(
            nodeTimeSec: 1234.56, dvAlongMS: 100, dvPerpMS: 0, frame: NodeFrame(velocity), turnStartTimeSec: 999.94);

        Assert.NotNull(plan);
        Assert.True(plan.IsPreset);
        Assert.True(plan.PresetPrograde);
        Assert.Equal(100.0, plan.DeltaVMS, 9);
        Assert.Equal(1234.6, plan.BurnAtGameTimeSec, 9);
        Assert.Equal(999.9, plan.AttitudeAtGameTimeSec, 9);
    }

    [Fact]
    public void Build_orders_uses_retrograde_preset_and_fixed_direction_for_radial_component()
    {
        var (_, velocity) = CircularState(LeoRadiusM);
        var frame = NodeFrame(velocity);
        var retro = ManeuverNodeMath.BuildOrders(1234.56, -100, 0, frame, 900);
        Assert.NotNull(retro);
        Assert.True(retro.IsPreset);
        Assert.False(retro.PresetPrograde);

        // Заметная радиальная компонента — инерциальный угол вместо пресета.
        var mixed = ManeuverNodeMath.BuildOrders(1234.56, 100, 5, frame, 900);
        Assert.NotNull(mixed);
        Assert.False(mixed.IsPreset);
        var expected = Math.Atan2(ManeuverNodeMath.DvVector(frame, 100, 5).Y, ManeuverNodeMath.DvVector(frame, 100, 5).X);
        Assert.Equal(Math.Round(expected * 10000) / 10000, mixed.DirectionRad, 12);
        Assert.Equal(Math.Sqrt((100 * 100) + (5 * 5)), mixed.DeltaVMS, 1);
    }

    [Fact]
    public void Build_orders_returns_null_for_zero_delta_v()
    {
        var (_, velocity) = CircularState(LeoRadiusM);
        Assert.Null(ManeuverNodeMath.BuildOrders(100, 0, 0, NodeFrame(velocity), 50));
    }

    [Fact]
    public void Circular_preset_reaches_circular_speed_with_zero_radial_component()
    {
        var (position, velocity) = RetrogradeBurn(100); // эллипс: точка — апоцентр
        var frame = NodeFrame(velocity, position);
        var (dvAlong, dvPerp) = ManeuverNodeMath.PresetCircular(frame);
        var world = ManeuverNodeMath.DvVector(frame, dvAlong, dvPerp);
        var burned = velocity + world;

        Assert.Equal(Math.Sqrt(EarthMu / position.Length), burned.Length, 0);
        // У круговой орбиты в этой точке радиальная скорость нулевая.
        var rHat = position / position.Length;
        Assert.Equal(0, (burned.X * rHat.X) + (burned.Y * rHat.Y), 6);
    }

    [Fact]
    public void Angle_norms_wrap_into_expected_ranges()
    {
        Assert.Equal(0, ManeuverNodeMath.Norm2Pi(2 * Math.PI), 12);
        Assert.Equal(Math.PI, ManeuverNodeMath.Norm2Pi(-Math.PI), 12);
        Assert.Equal(-Math.PI / 2, ManeuverNodeMath.NormPi(-Math.PI / 2), 12);
        Assert.Equal(-Math.PI / 2, ManeuverNodeMath.NormPi(1.5 * Math.PI), 12);
    }

    [Fact]
    public void Eccentric_to_true_wraps_backward_anomaly_without_doubling()
    {
        // Регресс прототипа: преобразование E→ν не должно удваивать аномалию в задней полуокружности.
        // Для e = 0 преобразование тождественно, включая 3π/2.
        Assert.Equal(1.5 * Math.PI, ManeuverNodeMath.EccentricToTrue(1.5 * Math.PI, 0), 9);
        // Для e = 0.3 аномалии различаются: E = 3π/2 → ν ≈ 4.4077 рад (остаётся в (π; 2π)).
        Assert.Equal(4.4077, ManeuverNodeMath.EccentricToTrue(1.5 * Math.PI, 0.3), 2);
        // Обратное преобразование возвращает исходную эксцентрическую аномалию.
        var e = ManeuverNodeMath.TrueToEccentric(ManeuverNodeMath.EccentricToTrue(1.5 * Math.PI, 0.3), 0.3);
        Assert.Equal(1.5 * Math.PI, e, 9);
    }

    private static (double Mu, Vec2 Position, Vec2 Velocity) Make((Vec2 Position, Vec2 Velocity) state) =>
        (EarthMu, state.Position, state.Velocity);

    /// <summary>Рамка Δv узла (тикет 136): одна фабрика — <see cref="TestNodeFrames"/>, метод делегирует.</summary>
    private static NodeFrameInfo NodeFrame(Vec2 velocityMS, Vec2? positionM = null, string bodyId = "earth") =>
        bodyId == "earth"
            ? TestNodeFrames.Earth(velocityMS, positionM)
            : TestNodeFrames.Node(bodyId, bodyId, velocityMS, positionM);

    private static (Vec2 Position, Vec2 Velocity) ProgradeBurn(double dvMS)
    {
        var (position, velocity) = CircularState(LeoRadiusM);
        var unit = velocity / velocity.Length;
        return (position, velocity + (unit * dvMS));
    }

    private static (Vec2 Position, Vec2 Velocity) RetrogradeBurn(double dvMS) => ProgradeBurn(-dvMS);

    private static (Vec2 Position, Vec2 Velocity) ClockwiseState()
    {
        // Та же круговая орбита радиусом 6,7e6 м, но обход по часовой: скорость повёрнута зеркально.
        const double angleRad = 0.35;
        var speed = Math.Sqrt(EarthMu / LeoRadiusM);
        return (new Vec2(LeoRadiusM * Math.Cos(angleRad), LeoRadiusM * Math.Sin(angleRad)),
                new Vec2(speed * Math.Sin(angleRad), -speed * Math.Cos(angleRad)));
    }

    private static (Vec2 Position, Vec2 Velocity) EscapeState(double factor)
    {
        var (position, velocity) = CircularState(LeoRadiusM);
        var parabolic = factor * Math.Sqrt((2 * EarthMu) / LeoRadiusM);
        var unit = velocity / velocity.Length;
        return (position, unit * parabolic);
    }
}
