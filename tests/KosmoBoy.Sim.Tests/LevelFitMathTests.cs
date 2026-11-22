extern alias KosmoBoyApp;

using BodySnapshot = KosmoBoy.Sim.BodySnapshot;
using LevelFitMath = KosmoBoyApp::KosmoBoy.App.LevelFitMath;
using ShipOrbit = KosmoBoy.Sim.ShipOrbit;
using Vec2 = KosmoBoy.Sim.Vec2;
using ViewLevel = KosmoBoyApp::KosmoBoy.App.ViewLevel;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Чистые правила тикета 44: якорь планетного уровня, «радиус кадра» каждого уровня,
/// перевод радиуса в метры на пиксель и математика анимации перехода.
/// </summary>
public sealed class LevelFitMathTests
{
    private const int ShipLevel = (int)ViewLevel.Ship;
    private const int PlanetLevel = (int)ViewLevel.Planet;
    private const int HelioLevel = (int)ViewLevel.Heliocentric;

    private static BodySnapshot Body(string id, double xM, double yM, bool isStar = false, double radiusM = 1000) => new()
    {
        Id = id,
        Name = id,
        MassKg = 1e20,
        RadiusM = radiusM,
        PositionM = new Vec2(xM, yM),
        VelocityMS = Vec2.Zero,
        IsStar = isStar,
    };

    private static ShipOrbit Orbit(bool isClosed, double apoapsisRadiusM = 0) => new()
    {
        BodyId = "anchor",
        BodyName = "anchor",
        IsClosed = isClosed,
        SemiMajorAxisM = isClosed ? apoapsisRadiusM / 2 : double.NegativeInfinity,
        Eccentricity = isClosed ? 0.2 : 1.4,
        PeriapsisRadiusM = 1e7,
        ApoapsisRadiusM = isClosed ? apoapsisRadiusM : null,
        PeriapsisLongitudeRad = 0,
        MeanAnomalyRad = 0,
        PeriodSec = isClosed ? 3600 : null,
    };

    // ——— якорь планетного уровня ———

    [Fact]
    public void NearestPlanet_skips_the_star_and_takes_closest_body()
    {
        var bodies = new List<BodySnapshot>
        {
            Body("star", 0, 0, isStar: true),
            Body("far", 1e9, 0),
            Body("near", 1e6, 0),
        };

        var planet = LevelFitMath.NearestPlanet(bodies, new Vec2(2e6, 0));

        Assert.Equal("near", planet!.Id);
    }

    [Fact]
    public void NearestPlanet_breaks_tie_by_smaller_id()
    {
        var bodies = new List<BodySnapshot>
        {
            Body("beta", -1e6, 0),
            Body("alpha", 1e6, 0),
        };

        var planet = LevelFitMath.NearestPlanet(bodies, Vec2.Zero);

        Assert.Equal("alpha", planet!.Id);
    }

    [Fact]
    public void NearestPlanet_without_planets_returns_null()
    {
        var bodies = new List<BodySnapshot> { Body("star", 0, 0, isStar: true) };

        Assert.Null(LevelFitMath.NearestPlanet(bodies, Vec2.Zero));
        Assert.Null(LevelFitMath.NearestPlanet([], Vec2.Zero));
    }

    [Fact]
    public void NearestBody_includes_the_star()
    {
        var bodies = new List<BodySnapshot>
        {
            Body("planet", 1e9, 0),
            Body("star", 0, 0, isStar: true),
        };

        var body = LevelFitMath.NearestBody(bodies, new Vec2(1, 0));

        Assert.Equal("star", body!.Id);
    }

    // ——— радиус кадра ———

    [Fact]
    public void PlanetFrameRadius_fits_closed_orbit_with_margin()
    {
        var radius = LevelFitMath.PlanetFrameRadius(Orbit(isClosed: true, apoapsisRadiusM: 1e8), 5e7);

        Assert.Equal(1.3 * 1e8, radius, 3); // (1 + OrbitFitMargin 0.3) · апоцентр
    }

    [Fact]
    public void PlanetFrameRadius_for_escape_uses_distance_with_half_margin()
    {
        var radius = LevelFitMath.PlanetFrameRadius(Orbit(isClosed: false), 2e7);

        Assert.Equal(3e7, radius, 3); // 1.5 · d(якорь, корабль)
    }

    [Fact]
    public void HeliocentricFrameRadius_matches_planet_rule()
    {
        var starDistance = 1.5e11;

        Assert.Equal(
            LevelFitMath.PlanetFrameRadius(Orbit(isClosed: true, apoapsisRadiusM: starDistance), starDistance),
            LevelFitMath.HeliocentricFrameRadius(Orbit(isClosed: true, apoapsisRadiusM: starDistance), starDistance),
            3);
    }

    [Fact]
    public void ShipFrameRadius_prefers_target_track_when_closer_than_nearest_body()
    {
        var radius = LevelFitMath.ShipFrameRadius(targetRangeM: 4e6, nearestBodyDistanceM: 1e7, nearestBodyRadiusM: 1e5);

        Assert.Equal(6e6, radius, 3); // 1.5 · дальность до цели
    }

    [Fact]
    public void ShipFrameRadius_fits_nearest_body_when_track_is_absent_or_far()
    {
        Assert.Equal(1.5e7 + 1e5, LevelFitMath.ShipFrameRadius(null, 1e7, 1e5), 3);
        Assert.Equal(1.5e7 + 1e5, LevelFitMath.ShipFrameRadius(2e7, 1e7, 1e5), 3); // цель дальше тела — не влияет
    }

    // ——— масштаб и анимация ———

    [Theory]
    [InlineData(1000.0, 720.0, 2.77777777777778)] // 2·1000/720
    [InlineData(1000.0, 100.0, 20.0)]
    public void MetersPerPixel_inscribes_frame_radius_into_min_side(double radiusM, double minSidePx, double expected)
    {
        Assert.Equal(expected, LevelFitMath.MetersPerPixel(radiusM, minSidePx), 6);
    }

    [Fact]
    public void MetersPerPixel_never_divides_by_zero()
    {
        Assert.Equal(2000.0, LevelFitMath.MetersPerPixel(1000.0, 0), 6);
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(0.5, 0.5)]
    [InlineData(0.25, 0.15625)]
    public void Smoothstep_is_the_standard_s_curve(double t, double expected)
    {
        Assert.Equal(expected, LevelFitMath.Smoothstep(t), 9);
    }

    [Fact]
    public void Lerp_interpolates_and_clamps_t()
    {
        Assert.Equal(1.5, LevelFitMath.Lerp(1, 2, 0.5), 9);
        Assert.Equal(1.0, LevelFitMath.Lerp(1, 2, -0.5), 9);
        Assert.Equal(2.0, LevelFitMath.Lerp(1, 2, 1.5), 9);
    }

    [Fact]
    public void LerpMetersPerPixel_is_geometric_so_midpoint_is_the_root()
    {
        Assert.Equal(100.0, LevelFitMath.LerpMetersPerPixel(10.0, 1000.0, 0.5), 6);
        Assert.Equal(10.0, LevelFitMath.LerpMetersPerPixel(10.0, 1000.0, 0), 6);
        Assert.Equal(1000.0, LevelFitMath.LerpMetersPerPixel(10.0, 1000.0, 1), 6);
    }

    [Theory]
    [InlineData(PlanetLevel, false, true, HelioLevel)]   // Уход с орбиты планеты при замкнутой солнечной.
    [InlineData(HelioLevel, true, true, PlanetLevel)]    // Захват на орбиту планеты.
    public void AutoSwitchViewLevel_switches_on_orbit_transition(int current, bool planetClosed, bool solarClosed, int expected)
    {
        // Тикет 58: автопереключение уровня вида при смене орбитальной ситуации.
        // ViewLevel — внутренний тип приложения, в параметрах теста он передаётся числом.
        var result = LevelFitMath.AutoSwitchViewLevel((ViewLevel)current, planetClosed, solarClosed);

        Assert.Equal((ViewLevel)expected, result);
    }

    [Theory]
    [InlineData(PlanetLevel, true, true)]    // Орбита вокруг планеты ещё замкнута — переключения нет.
    [InlineData(PlanetLevel, false, false)]  // Солнечная орбита ещё не замкнулась — переключения нет.
    [InlineData(HelioLevel, false, false)]   // Планетной орбиты нет — переключения нет.
    [InlineData(ShipLevel, false, true)]     // Корабельный уровень не переключается вовсе.
    [InlineData(ShipLevel, true, true)]
    public void AutoSwitchViewLevel_keeps_the_level_when_no_transition(int current, bool planetClosed, bool solarClosed)
    {
        Assert.Null(LevelFitMath.AutoSwitchViewLevel((ViewLevel)current, planetClosed, solarClosed));
    }
}
