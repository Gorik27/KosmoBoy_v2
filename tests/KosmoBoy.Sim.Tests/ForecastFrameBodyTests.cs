extern alias KosmoBoyApp;

using BodySnapshot = KosmoBoy.Sim.BodySnapshot;
using ForecastFrameBody = KosmoBoyApp::KosmoBoy.App.ForecastFrameBody;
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
/// Модуль «тело рамки прогноза» (тикет 122): состояния «якорное правило», «вход в уровень
/// отложен» и «тело зафиксировано», операции «войти в уровень», «идентификатор для ядра»,
/// «тело для стрелки скорости». Тела и корабль собираются вручную, по образцу
/// ForecastFrameBodyRuleTests (тикет 121).
/// </summary>
public sealed class ForecastFrameBodyTests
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
            BodyId = "sol",
            BodyName = "sol",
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

    private static readonly BodySnapshot[] Bodies =
    [
        Body("sol", 0, 0, isStar: true),
        Body("a", 100, 0),
        Body("b", 300, 0),
    ];

    [Fact]
    public void InitialState_IsAnchorRule()
    {
        var frame = new ForecastFrameBody();

        Assert.Null(frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));
        // Стрелка скорости без зафиксированного тела — доминирующее тело корабля.
        Assert.Equal("a", frame.VelocityFrameBody(Bodies, Ship(90, 0, "a"))?.Id);
    }

    [Fact]
    public void EnterLevel_FixesBodyByRule_ShipPlanetHelio()
    {
        var frame = new ForecastFrameBody();

        // Корабельный уровень — ближайшее тело, включая звезду.
        frame.EnterLevel(ViewLevel.Ship, Bodies, Ship(90, 0, "a"));
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));

        // Планетный — якорь планетного уровня: ближайшая планета (тикет 132), не «b».
        frame.EnterLevel(ViewLevel.Planet, Bodies, Ship(90, 0, "b"));
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "b")));

        // Гелиоцентрический — звезда.
        frame.EnterLevel(ViewLevel.Heliocentric, Bodies, Ship(90, 0, "a"));
        Assert.Equal("sol", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));
    }

    [Fact]
    public void ReEnterSameLevel_RecalculatesBody()
    {
        var frame = new ForecastFrameBody();
        frame.EnterLevel(ViewLevel.Ship, Bodies, Ship(90, 0, "a"));
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));

        // Корабль перелетел: ближайшим стало другое тело.
        frame.EnterLevel(ViewLevel.Ship, Bodies, Ship(290, 0, "b"));
        Assert.Equal("b", frame.CoreFrameBodyId(Bodies, Ship(290, 0, "b")));
    }

    [Fact]
    public void EnterLevelWithoutBody_DoesNotBreakPreviousState()
    {
        var frame = new ForecastFrameBody();
        frame.EnterLevel(ViewLevel.Ship, Bodies, Ship(90, 0, "a"));
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));

        // Корабельный уровень без своего корабля: правило сохраняет прежнее тело
        // (семантика previousBodyId чистой функции тикета 121).
        frame.EnterLevel(ViewLevel.Ship, Bodies, ship: null);
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));

        // Планетный уровень без корабля: правило не называет тела — вход отложен; запрос
        // без корабля даёт значение якорного правила, прежнее поведение не ломается.
        frame.EnterLevel(ViewLevel.Planet, Bodies, ship: null);
        Assert.Null(frame.CoreFrameBodyId(Bodies, ship: null));

        // При следующем запросе правило применяется снова: корабль есть — тело фиксируется.
        Assert.Equal("a", frame.VelocityFrameBody(Bodies, Ship(90, 0, "a"))?.Id);
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));

        // Модуль остаётся работоспособным: следующий успешный вход фиксирует тело.
        frame.EnterLevel(ViewLevel.Heliocentric, Bodies, Ship(90, 0, "a"));
        Assert.Equal("sol", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));
    }

    [Fact]
    public void CoreFrameBodyId_FixedBody_OrNullForAnchorRule()
    {
        var frame = new ForecastFrameBody();

        // Якорное правило: ядро получает null и само берёт доминирующее тело на момент якоря.
        Assert.Null(frame.CoreFrameBodyId(Bodies, Ship(90, 0, "b")));

        frame.EnterLevel(ViewLevel.Planet, Bodies, Ship(90, 0, "b"));
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "b")));
    }

    [Fact]
    public void VelocityFrameBody_MatchesCoreFrameBodyId()
    {
        var frame = new ForecastFrameBody();
        frame.EnterLevel(ViewLevel.Ship, Bodies, Ship(90, 0, "a"));

        Assert.Equal(
            frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")),
            frame.VelocityFrameBody(Bodies, Ship(90, 0, "a"))?.Id);

        frame.EnterLevel(ViewLevel.Heliocentric, Bodies, Ship(90, 0, "a"));
        Assert.Equal(
            frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")),
            frame.VelocityFrameBody(Bodies, Ship(90, 0, "a"))?.Id);
    }

    [Fact]
    public void PendingEntry_RetryOnRequest_FixesBodyOnceShipAppears()
    {
        var frame = new ForecastFrameBody();
        frame.EnterLevel(ViewLevel.Ship, Bodies, ship: null);

        // Пока корабля нет — значение якорного правила.
        Assert.Null(frame.CoreFrameBodyId(Bodies, ship: null));

        // Корабль появился: следующий запрос применяет правило снова и фиксирует тело.
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));

        // В полёте рамка не пересчитывается: корабль перелетел, тело прежнее.
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(290, 0, "b")));
    }

    [Fact]
    public void PendingEntry_VelocityBodyFallsBackToDominant_UntilFixed()
    {
        var frame = new ForecastFrameBody();
        frame.EnterLevel(ViewLevel.Planet, Bodies, ship: null);

        // Пока вход отложен и корабля нет: ядро — якорное правило (null), стрелке тела нет.
        Assert.Null(frame.CoreFrameBodyId(Bodies, ship: null));
        Assert.Null(frame.VelocityFrameBody(Bodies, ship: null));

        // Корабль появился: обе операции дают одно и то же тело. Планетный уровень —
        // якорь планетного уровня (тикет 132): ближайшая планета; запрос, применивший
        // правило, фиксирует тело.
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "b")));
        Assert.Equal("a", frame.VelocityFrameBody(Bodies, Ship(90, 0, "b"))?.Id);
    }

    [Fact]
    public void PlanetLevel_AnchorChange_ReentersAndFollowsTheAnchor()
    {
        var frame = new ForecastFrameBody();
        frame.EnterLevel(ViewLevel.Planet, Bodies, Ship(90, 0, "b"));
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "b")));

        // Якорь сменился (GameView.UpdatePlanetAnchor вызывает EnterLevel снова, тикет 132):
        // тело рамки следует за якорем — теперь ближайшая планета «b».
        frame.EnterLevel(ViewLevel.Planet, Bodies, Ship(290, 0, "a"));
        Assert.Equal("b", frame.CoreFrameBodyId(Bodies, Ship(290, 0, "a")));
    }

    [Fact]
    public void ShipLevel_NearestBodyChange_KeepsTheFixedFrameBody()
    {
        var frame = new ForecastFrameBody();
        frame.EnterLevel(ViewLevel.Ship, Bodies, Ship(90, 0, "a"));
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(90, 0, "a")));

        // На корабельном уровне рамка фиксируется на входе: смена ближайшего тела
        // без повторного входа её не двигает.
        Assert.Equal("a", frame.CoreFrameBodyId(Bodies, Ship(290, 0, "b")));
    }
}
