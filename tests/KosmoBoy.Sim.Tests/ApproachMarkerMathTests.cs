extern alias KosmoBoyApp;

using ApproachMarkerMath = KosmoBoyApp::KosmoBoy.App.ApproachMarkerMath;
using OrbitElements = KosmoBoy.Sim.OrbitElements;
using ProbeState = KosmoBoy.Sim.ProbeState;
using ShipPredictionNode = KosmoBoy.Sim.ShipPredictionNode;
using ShipState = KosmoBoy.Sim.ShipState;
using BodyState = KosmoBoy.Sim.BodyState;
using SideId = KosmoBoy.Sim.SideId;
using TankState = KosmoBoy.Sim.TankState;
using Vec2 = KosmoBoy.Sim.Vec2;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Чистая математика прототипа тикета 103: локальные минимумы дистанции до движущейся цели
/// (маркер «а») и пересечения линии прогноза с орбитальной линией тела (маркер «б»).
/// Сценарии — прямолинейное равномерное движение корабля, где минимумы и корни считаются руками.
/// </summary>
public sealed class ApproachMarkerMathTests
{
    private static ShipState State(Vec2 positionM, Vec2 velocityMS) => new()
    {
        Side = new SideId("player"),
        Motion = new ProbeState(positionM, velocityMS),
        AngleRad = 0,
        AngularVelocityRadPerSec = 0,
        Tanks = [new TankState(0, false)],
        TankOrder = [0],
        AmmoCount = 0,
        DecoyCount = 0,
    };

    private static List<ShipPredictionNode> StraightLineNodes(
        Vec2 startM,
        Vec2 velocityMS,
        int count,
        double stepSec)
    {
        var nodes = new List<ShipPredictionNode>(count);
        for (var index = 0; index < count; index++)
        {
            var timeSec = index * stepSec;
            nodes.Add(new ShipPredictionNode(
                timeSec,
                State(startM + (velocityMS * timeSec), velocityMS),
                startM + (velocityMS * timeSec)));
        }

        return nodes;
    }

    [Fact]
    public void ApproachFindsSingleMinimumForStationaryTarget()
    {
        // Корабль летит по +X мимо неподвижной цели в (1e6, 5e4): минимум на x=1e6, t=100.
        var nodes = StraightLineNodes(new Vec2(0, 0), new Vec2(1e4, 0), 201, 1);
        BodyState? Target(double _) => new(new Vec2(1e6, 5e4), Vec2.Zero);

        var approach = ApproachMarkerMath.FindClosestApproaches(
            nodes, nodes.Count - 1, Target, thresholdM: 1e9);

        var single = Assert.Single(approach);
        Assert.Equal(100, single.TimeSec, 6);
        Assert.Equal(5e4, single.DistanceM, 4);
    }

    [Fact]
    public void ApproachUsesMovingTargetTime()
    {
        // Цель движется навстречу: точка сближения сдвигается к середине и дистанция мала.
        var nodes = StraightLineNodes(new Vec2(0, 0), new Vec2(1e3, 0), 101, 1);
        BodyState? Target(double timeSec) => new(new Vec2(1e5 - (5e2 * timeSec), 0), new Vec2(-5e2, 0));

        var approach = ApproachMarkerMath.FindClosestApproaches(
            nodes, nodes.Count - 1, Target, thresholdM: 1e9);

        var single = Assert.Single(approach);
        // Встреча в t≈66.7 c (корабль 1000 м/с, цель навстречу 500 м/с с дистанции 1e5 м).
        Assert.Equal(200.0 / 3.0, single.TimeSec, 1);
        Assert.True(single.DistanceM < 1e3);
        // Относительная скорость — сумма модулей встречных скоростей.
        Assert.Equal(1.5e3, single.RelativeSpeedMS, 3);
    }

    [Fact]
    public void ApproachUsesInterestDistanceBeyondSoi()
    {
        // Минимум дальше SOI, но в пределах дистанции интереса: маркер показывается
        // (двухуровневая схема тикета 103 — стиль решает вызывающий код по SOI).
        var nodes = StraightLineNodes(new Vec2(0, 0), new Vec2(1e4, 0), 201, 1);
        BodyState? Target(double _) => new(new Vec2(1e6, 4e6), Vec2.Zero);

        var approach = ApproachMarkerMath.FindClosestApproaches(
            nodes, nodes.Count - 1, Target, thresholdM: 5e6);

        var single = Assert.Single(approach);
        Assert.Equal(100, single.TimeSec, 6);
        Assert.True(single.DistanceM > 3e6);
    }

    [Fact]
    public void ApproachFiltersByThreshold()
    {
        var nodes = StraightLineNodes(new Vec2(0, 0), new Vec2(1e4, 0), 201, 1);
        BodyState? Target(double _) => new(new Vec2(1e6, 5e4), Vec2.Zero);

        var approach = ApproachMarkerMath.FindClosestApproaches(
            nodes, nodes.Count - 1, Target, thresholdM: 4e4);

        Assert.Empty(approach);
    }

    [Fact]
    public void CrossingFindsBothCirclePassages()
    {
        // Прямая y=0 через окружность радиуса 1e6 (центр в нуле). Шаг 9 900 м/с выбран так,
        // чтобы корни (x=±1e6) лежали между узлами: строгий знак в узле — пропущенное пересечение.
        var nodes = StraightLineNodes(new Vec2(-2e6, 0), new Vec2(9.9e3, 0), 401, 1);
        var circle = new OrbitElements
        {
            SemiMajorAxisM = 1e6,
            Eccentricity = 0,
            PeriapsisLongitudeRad = 0,
            MeanAnomalyRad = 0,
        };

        var crossing = ApproachMarkerMath.FindOrbitCrossings(nodes, nodes.Count - 1, circle);

        Assert.Equal(2, crossing.Count);
        // x=−1e6 при t≈101,01; x=+1e6 при t≈303,03.
        Assert.Equal(101.0101, crossing[0].TimeSec, 2);
        Assert.Equal(303.0303, crossing[1].TimeSec, 2);
    }

    [Fact]
    public void CrossingRespectsPeriapsisRotation()
    {
        // Та же окружность, повёрнутая на 90°: траектория по +Y, корни опять между узлами.
        var nodes = StraightLineNodes(new Vec2(0, -2e6), new Vec2(0, 9.9e3), 401, 1);
        var circle = new OrbitElements
        {
            SemiMajorAxisM = 1e6,
            Eccentricity = 0,
            PeriapsisLongitudeRad = Math.PI / 2,
            MeanAnomalyRad = 0,
        };

        var crossing = ApproachMarkerMath.FindOrbitCrossings(nodes, nodes.Count - 1, circle);

        Assert.Equal(2, crossing.Count);
        Assert.Equal(101.0101, crossing[0].TimeSec, 2);
        Assert.Equal(303.0303, crossing[1].TimeSec, 2);
    }

    [Fact]
    public void ApproachIsCappedAtMaxApproaches()
    {
        // Неподвижный корабль, цель ходит по оси X синусоидой (нули каждые 10 с): дистанция
        // обращается в минимум каждые 10 с, минимумов больше лимита — показываются первые.
        var nodes = StraightLineNodes(new Vec2(0, 0), new Vec2(0, 0), 401, 1);
        BodyState? Target(double timeSec)
        {
            var angle = (2 * Math.PI * timeSec) / 20;
            return new BodyState(
                new Vec2(5e5 * Math.Sin(angle), 0),
                new Vec2(5e5 * (2 * Math.PI / 20) * Math.Cos(angle), 0));
        }

        var approach = ApproachMarkerMath.FindClosestApproaches(
            nodes, nodes.Count - 1, Target, thresholdM: 1e9);

        Assert.Equal(ApproachMarkerMath.MaxApproaches, approach.Count);
        Assert.Equal(10, approach[0].TimeSec, 2);
    }

    [Fact]
    public void CrossingIsCappedAtMaxCrossings()
    {
        // Зигзаг через орбитальную линию: смена знака на каждом сегменте, корней много,
        // результат ограничен константой MaxCrossings.
        var nodes = new List<ShipPredictionNode>(401);
        for (var index = 0; index < 401; index++)
        {
            var position = new Vec2(index * 1e4, index % 2 == 0 ? 0 : 3e6);
            nodes.Add(new ShipPredictionNode(
                index,
                State(position, new Vec2(1e4, index % 2 == 0 ? 3e6 : -3e6)),
                position));
        }

        var circle = new OrbitElements
        {
            SemiMajorAxisM = 1e6,
            Eccentricity = 0,
            PeriapsisLongitudeRad = 0,
            MeanAnomalyRad = 0,
        };

        var crossing = ApproachMarkerMath.FindOrbitCrossings(nodes, nodes.Count - 1, circle);

        Assert.Equal(ApproachMarkerMath.MaxCrossings, crossing.Count);
    }

    [Fact]
    public void CrossingIgnoresNodesBeyondLastIndex()
    {
        // Линия пересекает окружность, но lastIndex обрезает прогноз до первого пересечения.
        var nodes = StraightLineNodes(new Vec2(-2e6, 0), new Vec2(1e4, 0), 401, 1);
        var circle = new OrbitElements
        {
            SemiMajorAxisM = 1e6,
            Eccentricity = 0,
            PeriapsisLongitudeRad = 0,
            MeanAnomalyRad = 0,
        };

        var crossing = ApproachMarkerMath.FindOrbitCrossings(nodes, 50, circle);

        Assert.Empty(crossing);
    }

    [Fact]
    public void CrossingWithoutSignChangeIsEmpty()
    {
        // Прямая вне окружности — пересечений нет.
        var nodes = StraightLineNodes(new Vec2(-2e6, 2e6), new Vec2(1e4, 0), 401, 1);
        var circle = new OrbitElements
        {
            SemiMajorAxisM = 1e6,
            Eccentricity = 0,
            PeriapsisLongitudeRad = 0,
            MeanAnomalyRad = 0,
        };

        var crossing = ApproachMarkerMath.FindOrbitCrossings(nodes, nodes.Count - 1, circle);

        Assert.Empty(crossing);
    }
}

