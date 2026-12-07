extern alias KosmoBoyApp;

using BodySnapshot = KosmoBoy.Sim.BodySnapshot;
using LevelFitMath = KosmoBoyApp::KosmoBoy.App.LevelFitMath;
using ProbeState = KosmoBoy.Sim.ProbeState;
using ShipOrbit = KosmoBoy.Sim.ShipOrbit;
using ShipPerformance = KosmoBoy.Sim.ShipPerformance;
using ShipSnapshot = KosmoBoy.Sim.ShipSnapshot;
using ShipState = KosmoBoy.Sim.ShipState;
using SideId = KosmoBoy.Sim.SideId;
using ViewLevel = KosmoBoyApp::KosmoBoy.App.ViewLevel;
using Vec2 = KosmoBoy.Sim.Vec2;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Чистое правило «тело рамки прогноза по уровню вида» (тикет 121): тело правила вынесено из
/// <c>GameView.UpdateForecastFrameBody</c> в <see cref="LevelFitMath.ForecastFrameBodyId"/>,
/// поведение — в точности прежнее. Тела и корабль собираются вручную, по образцу
/// LevelFitMathTests.
/// </summary>
public sealed class ForecastFrameBodyRuleTests
{
    private static BodySnapshot Body(string id, double xM, double yM, bool isStar = false) => new()
    {
        Id = id,
        Name = id,
        MassKg = 1e20,
        RadiusM = 1000,
        PositionM = new Vec2(xM, yM),
        VelocityMS = Vec2.Zero,
        IsStar = isStar,
    };

    private static ShipSnapshot Ship(double xM, double yM, string dominantBodyId) => new()
    {
        State = new ShipState
        {
            Side = new SideId("player"),
            Motion = new ProbeState(new Vec2(xM, yM), Vec2.Zero),
            AngleRad = 0,
            AngularVelocityRadPerSec = 0,
            Tanks = [],
            TankOrder = [],
            AmmoCount = 0,
            DecoyCount = 0,
        },
        ShipId = "korvet",
        ShipName = "Корвет",
        DefinitionFingerprint = "test",
        Tanks = [],
        Performance = new ShipPerformance
        {
            WetMassKg = 1000,
            DryMassKg = 900,
            AmmoMassKg = 0,
            DecoyCount = 0,
            DecoyMassKg = 0,
            MainPropellantKg = 0,
            MainPropellantCapacityKg = 0,
            RcsPropellantKg = 0,
            RcsPropellantCapacityKg = 0,
            DeltaVWithJettisonMS = 0,
            DeltaVWithoutJettisonMS = 0,
            FullThrustTimeSec = 0,
            FullThrustAccelerationMPerS2 = 0,
            ThrustN = 0,
            MainMassFlowKgPerSec = 0,
            MomentOfInertiaKgM2 = 0,
            CurrentThrustN = 0,
            CurrentAccelerationMPerS2 = 0,
            RcsTorqueNm = 0,
            RcsEnabled = false,
            RcsMassFlowKgPerSecPerNm = 0,
            RcsHalfTurnPropellantKg = 0,
            RcsHalfTurnCount = 0,
            GyroTorqueNm = 0,
        },
        DominantBodyId = dominantBodyId,
        RelativeState = new ProbeState(Vec2.Zero, Vec2.Zero),
        Orbit = new ShipOrbit
        {
            BodyId = dominantBodyId,
            BodyName = dominantBodyId,
            IsClosed = true,
            SemiMajorAxisM = 1e7,
            Eccentricity = 0,
            PeriapsisRadiusM = 1e7,
            ApoapsisRadiusM = 1e7,
            PeriapsisLongitudeRad = 0,
            MeanAnomalyRad = 0,
            PeriodSec = 3600,
        },
        SolarOrbit = new ShipOrbit
        {
            BodyId = "sun",
            BodyName = "sun",
            IsClosed = true,
            SemiMajorAxisM = 1.496e11,
            Eccentricity = 0,
            PeriapsisRadiusM = 1.496e11,
            ApoapsisRadiusM = 1.496e11,
            PeriapsisLongitudeRad = 0,
            MeanAnomalyRad = 0,
            PeriodSec = 3.15e7,
        },
    };

    /// <summary>Мир: звезда в нуле, маленькое близкое тело и далёкая тяжёлая планета —
    /// ближайшее тело не совпадает с доминирующим.</summary>
    private static List<BodySnapshot> Bodies() =>
    [
        Body("sun", 0, 0, isStar: true),
        Body("far", 1e11, 0),
        Body("near", 1e6, 0),
    ];

    // ——— корабельный уровень ———

    [Fact]
    public void Ship_level_takes_the_nearest_body_even_when_it_is_not_dominant()
    {
        var ship = Ship(2e6, 0, dominantBodyId: "far");

        var bodyId = LevelFitMath.ForecastFrameBodyId(
            ViewLevel.Ship, Bodies(), ship, previousBodyId: "sun");

        // Ближайшее маленькое тело ближе, но гравитационно доминирует далёкая планета:
        // корабельный уровень выбирает по расстоянию, не по доминированию.
        Assert.Equal("near", bodyId);
    }

    [Fact]
    public void Ship_level_without_own_ship_keeps_the_previous_value()
    {
        var bodyId = LevelFitMath.ForecastFrameBodyId(
            ViewLevel.Ship, Bodies(), ship: null, previousBodyId: "earth");

        Assert.Equal("earth", bodyId);
    }

    // ——— планетный уровень ———

    [Fact]
    public void Planet_level_takes_the_planet_anchor_even_when_dominant_body_differs()
    {
        var ship = Ship(2e6, 0, dominantBodyId: "far");

        var bodyId = LevelFitMath.ForecastFrameBodyId(
            ViewLevel.Planet, Bodies(), ship, previousBodyId: "far");

        // Тикет 132: тело рамки планетного уровня — якорь планетного уровня, а не
        // доминирующее тело: рамка совпадает с якорем камеры (ближайшая планета).
        Assert.Equal("near", bodyId);
    }

    [Fact]
    public void Planet_level_without_planets_takes_the_star()
    {
        List<BodySnapshot> bodies = [Body("sun", 0, 0, isStar: true)];
        var ship = Ship(2e6, 0, dominantBodyId: "sun");

        Assert.Equal("sun", LevelFitMath.ForecastFrameBodyId(
            ViewLevel.Planet, bodies, ship, previousBodyId: "sun"));
    }

    [Fact]
    public void Planet_level_without_own_ship_returns_null()
    {
        Assert.Null(LevelFitMath.ForecastFrameBodyId(
            ViewLevel.Planet, Bodies(), ship: null, previousBodyId: "earth"));
    }

    // ——— гелиоцентрический уровень ———

    [Fact]
    public void Heliocentric_level_takes_the_star()
    {
        var ship = Ship(2e6, 0, dominantBodyId: "near");

        Assert.Equal("sun", LevelFitMath.ForecastFrameBodyId(
            ViewLevel.Heliocentric, Bodies(), ship, previousBodyId: "earth"));
    }

    [Fact]
    public void Heliocentric_level_without_a_star_returns_null()
    {
        List<BodySnapshot> bodies = [Body("far", 1e11, 0)];

        Assert.Null(LevelFitMath.ForecastFrameBodyId(
            ViewLevel.Heliocentric, bodies, ship: null, previousBodyId: "earth"));
    }
}
