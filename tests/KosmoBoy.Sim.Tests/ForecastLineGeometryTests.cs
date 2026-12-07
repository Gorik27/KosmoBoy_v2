extern alias KosmoBoyApp;

using Avalonia;
using BodySnapshot = KosmoBoy.Sim.BodySnapshot;
using ForecastLine = KosmoBoyApp::KosmoBoy.App.ForecastLine;
using ForecastLineGeometry = KosmoBoyApp::KosmoBoy.App.ForecastLineGeometry;
using MapCamera = KosmoBoyApp::KosmoBoy.App.MapCamera;
using PredictionSegment = KosmoBoy.Sim.PredictionSegment;
using PredictedEvent = KosmoBoy.Sim.PredictedEvent;
using PredictionStop = KosmoBoy.Sim.PredictionStop;
using ShipPrediction = KosmoBoy.Sim.ShipPrediction;
using ShipSnapshot = KosmoBoy.Sim.ShipSnapshot;
using DecoySnapshot = KosmoBoy.Sim.DecoySnapshot;
using SensorSnapshot = KosmoBoy.Sim.SensorSnapshot;
using HistoryNodeSnapshot = KosmoBoy.Sim.HistoryNodeSnapshot;
using PendingOrderSnapshot = KosmoBoy.Sim.PendingOrderSnapshot;
using ScriptProgramScheduleSnapshot = KosmoBoy.Sim.ScriptProgramScheduleSnapshot;
using WorldSnapshot = KosmoBoy.Sim.WorldSnapshot;
using ProbeState = KosmoBoy.Sim.ProbeState;
using ShipPredictionNode = KosmoBoy.Sim.ShipPredictionNode;
using ShipState = KosmoBoy.Sim.ShipState;
using SideId = KosmoBoy.Sim.SideId;
using Vec2 = KosmoBoy.Sim.Vec2;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Геометрия линии прогноза (тикет 127): узлы вокруг момента, точка и состояние в момент,
/// скорость вдоль нарисованной линии, мировая точка узла и hit-test указателя — по образцам
/// синтетической линии с известными моментами и позициями. Числа закреплены как сегодня:
/// линейная интерполяция, конвенция уровня вида, прежняя видимая область и разрежение.
/// </summary>
public sealed class ForecastLineGeometryTests
{
    // Рамка линии, не совпадающая с началом координат: конвенции уровней обязаны дать
    // разные точки отрисовки (гелио — абсолютная, планетный/корабельный — рамка + относительная).
    private static readonly BodySnapshot FrameBody = Body("planet", 7000, 3000);

    /// <summary>Прямая равномерная линия: t = i × 100 с, абсолютная позиция (i × 1000, 500) м,
    /// относительная (i × 1000, 0) м — абсолютная и относительная ломаные не аффинны,
    /// поэтому конвенции дают разные точки. Скорость вдоль линии — 10 м/с.</summary>
    private static ForecastLine Line(int nodeCount, bool withSegments)
    {
        var nodes = new List<ShipPredictionNode>();
        for (var i = 0; i < nodeCount; i++)
        {
            nodes.Add(Node(i));
        }

        return new ForecastLine(
            nodes,
            withSegments ? PredictionSegment.Build(nodes, nodes.Count) : Array.Empty<PredictionSegment>(),
            nodes[0].GameTimeSec);
    }

    private static ShipPredictionNode Node(int i) => new(
        i * 100.0,
        State(new Vec2(i * 1000.0, 500), new Vec2(10, 0)),
        new Vec2(i * 1000.0, 0));

    private static ShipState State(Vec2 positionM, Vec2 velocityMS) => new()
    {
        Side = new SideId("player"),
        Motion = new ProbeState(positionM, velocityMS),
        AngleRad = 0,
        AngularVelocityRadPerSec = 0,
        Tanks = [],
        TankOrder = [],
        AmmoCount = 0,
        DecoyCount = 0,
    };

    private static BodySnapshot Body(string id, double xM, double yM) => new()
    {
        Id = id,
        Name = id,
        MassKg = 1e20,
        RadiusM = 1000,
        PositionM = new Vec2(xM, yM),
        VelocityMS = Vec2.Zero,
        IsStar = false,
    };

    private static MapCamera StraightCamera() => new()
    {
        CenterM = new Vec2(1500, 500),
        RotationRad = 0,
    };

    // ==== Узлы вокруг момента ====

    [Fact]
    public void Moment_on_node_gives_that_node()
    {
        var line = Line(5, withSegments: true);
        Assert.True(ForecastLineGeometry.TryNodesAroundMoment(line, 200, out var before, out var after, out var fraction));
        Assert.Equal(200, before.GameTimeSec, 9);
        Assert.Equal(300, after.GameTimeSec, 9);
        Assert.Equal(0, fraction, 9);
    }

    [Fact]
    public void Moment_between_nodes_gives_fraction()
    {
        var line = Line(5, withSegments: false);
        Assert.True(ForecastLineGeometry.TryNodesAroundMoment(line, 150, out var before, out var after, out var fraction));
        Assert.Equal(100, before.GameTimeSec, 9);
        Assert.Equal(200, after.GameTimeSec, 9);
        Assert.Equal(0.5, fraction, 9);
    }

    [Fact]
    public void Moment_outside_line_is_none()
    {
        var line = Line(5, withSegments: true);
        Assert.False(ForecastLineGeometry.TryNodesAroundMoment(line, -1, out _, out _, out _));
        Assert.False(ForecastLineGeometry.TryNodesAroundMoment(line, 500.0001, out _, out _, out _));
    }

    // ==== Точка и состояние в момент ====

    [Fact]
    public void Sample_on_node_gives_node_state()
    {
        var line = Line(5, withSegments: true);
        Assert.True(ForecastLineGeometry.TrySample(line, 200, null, followsEphemeris: true, out var sample));
        Assert.Equal(new Vec2(2000, 500), sample.WorldPositionM);
        Assert.Equal(new Vec2(10, 0), sample.WorldVelocityMS);
    }

    [Fact]
    public void Sample_midway_is_arithmetic_mean()
    {
        var line = Line(5, withSegments: false);
        Assert.True(ForecastLineGeometry.TrySample(line, 150, null, followsEphemeris: true, out var sample));
        Assert.Equal(new Vec2(1500, 500), sample.WorldPositionM);
        Assert.Equal(new Vec2(10, 0), sample.WorldVelocityMS);
    }

    [Fact]
    public void Conventions_give_different_draw_points_each_by_its_rule()
    {
        var line = Line(5, withSegments: true);
        Assert.True(ForecastLineGeometry.TrySample(line, 150, null, followsEphemeris: true, out var helio));
        Assert.True(ForecastLineGeometry.TrySample(line, 150, FrameBody, followsEphemeris: false, out var planet));
        // Гелио — абсолютная позиция; планетный — тело рамки сейчас + относительное.
        Assert.Equal(new Vec2(1500, 500), helio.DrawPositionM);
        Assert.Equal(new Vec2(7000, 3000) + new Vec2(1500, 0), planet.DrawPositionM);
        Assert.NotEqual(helio.DrawPositionM, planet.DrawPositionM);
        // Мировые состояние и позиция не зависят от конвенции отрисовки.
        Assert.Equal(helio.WorldPositionM, planet.WorldPositionM);
        Assert.Equal(helio.WorldVelocityMS, planet.WorldVelocityMS);
    }

    [Fact]
    public void Sample_without_frame_body_draws_at_absolute_position()
    {
        var line = Line(5, withSegments: true);
        Assert.True(ForecastLineGeometry.TrySample(line, 150, null, followsEphemeris: false, out var sample));
        Assert.Equal(new Vec2(1500, 500), sample.DrawPositionM);
    }

    [Fact]
    public void Segments_and_no_segments_give_same_result()
    {
        var withSegments = Line(5, withSegments: true);
        var withoutSegments = Line(5, withSegments: false);
        foreach (var t in new[] { 0, 50, 130, 200, 400 })
        {
            Assert.True(ForecastLineGeometry.TryNodesAroundMoment(withSegments, t, out var bA, out var aA, out var fA));
            Assert.True(ForecastLineGeometry.TryNodesAroundMoment(withoutSegments, t, out var bB, out var aB, out var fB));
            Assert.Equal(bA, bB);
            Assert.Equal(aA, aB);
            Assert.Equal(fA, fB, 9);
            Assert.True(ForecastLineGeometry.TrySample(withSegments, t, FrameBody, followsEphemeris: false, out var sA));
            Assert.True(ForecastLineGeometry.TrySample(withoutSegments, t, FrameBody, followsEphemeris: false, out var sB));
            Assert.Equal(sA, sB);
        }
    }

    // ==== Скорость вдоль нарисованной линии ====

    [Fact]
    public void Speed_on_uniform_straight_line_is_known_value_in_both_conventions()
    {
        var line = Line(5, withSegments: true);
        // Обе ломаные равномерны: 1000 м за 100 с — 10 м/с.
        Assert.Equal(10, ForecastLineGeometry.SpeedAt(line, 150, followsEphemeris: true), 9);
        Assert.Equal(10, ForecastLineGeometry.SpeedAt(line, 150, followsEphemeris: false), 9);
        Assert.Equal(10, ForecastLineGeometry.SpeedAt(line, 0, followsEphemeris: true), 9);
        Assert.Equal(10, ForecastLineGeometry.SpeedAt(line, 400, followsEphemeris: false), 9);
    }

    [Fact]
    public void Speed_outside_line_is_zero()
    {
        var line = Line(5, withSegments: true);
        Assert.Equal(0, ForecastLineGeometry.SpeedAt(line, -1, followsEphemeris: true), 9);
        Assert.Equal(0, ForecastLineGeometry.SpeedAt(line, 500.0001, followsEphemeris: false), 9);
    }

    // ==== Мировая точка узла ====

    [Fact]
    public void Node_world_heliocentric_is_absolute_position()
    {
        var node = Node(3);
        Assert.Equal(new Vec2(3000, 500), ForecastLineGeometry.NodeWorld(node, FrameBody, followsEphemeris: true));
    }

    [Fact]
    public void Node_world_ship_and_planet_levels_are_frame_body_plus_relative()
    {
        var node = Node(3);
        Assert.Equal(
            new Vec2(7000, 3000) + new Vec2(3000, 0),
            ForecastLineGeometry.NodeWorld(node, FrameBody, followsEphemeris: false));
    }

    [Fact]
    public void Node_world_without_frame_body_is_absolute_position()
    {
        var node = Node(3);
        Assert.Equal(new Vec2(3000, 500), ForecastLineGeometry.NodeWorld(node, null, followsEphemeris: false));
    }

    [Fact]
    public void To_world_follows_level_convention()
    {
        Assert.Equal(new Vec2(3000, 500), ForecastLineGeometry.ToWorld(new Vec2(3000, 500), FrameBody, followsEphemeris: true));
        Assert.Equal(new Vec2(7000, 3000) + new Vec2(3000, 0), ForecastLineGeometry.ToWorld(new Vec2(3000, 0), FrameBody, followsEphemeris: false));
        Assert.Equal(new Vec2(3000, 0), ForecastLineGeometry.ToWorld(new Vec2(3000, 0), null, followsEphemeris: false));
    }

    [Fact]
    public void Frame_origin_follows_level_convention()
    {
        Assert.Equal(Vec2.Zero, ForecastLineGeometry.FrameOrigin(FrameBody, followsEphemeris: true));
        Assert.Equal(new Vec2(7000, 3000), ForecastLineGeometry.FrameOrigin(FrameBody, followsEphemeris: false));
        Assert.Equal(Vec2.Zero, ForecastLineGeometry.FrameOrigin(null, followsEphemeris: false));
    }

    // ==== Hit-test указателя ====

    /// <summary>Камера без поворота, 0,5 м/px: узлы i × 1000 м ложатся на экране
    /// через 500 px на горизонтали y = 360 (окно 1000 × 800, центр (640, 360)).</summary>
    private static (MapCamera Camera, Size Window) HitTestSetup()
    {
        var camera = StraightCamera();
        camera.SetMetersPerPixel(0.5);
        return (camera, new Size(1000, 800));
    }

    private static ForecastLine HitTestLine() => Line(4, withSegments: true);

    [Fact]
    public void Pointer_on_line_gives_projected_moment()
    {
        var (camera, window) = HitTestSetup();
        var line = HitTestLine();
        // Мир (1500, 500) → экран (640, 360) — середина между узлами t = 100 и t = 200.
        Assert.True(ForecastLineGeometry.TryProjectPointer(
            line, new Point(640, 360), 5, camera, window, displayHorizonSec: null,
            followsEphemeris: true, frameBody: null, out var timeSec, out var drawPosition));
        Assert.Equal(150, timeSec, 6);
        Assert.Equal(new Vec2(1500, 500), drawPosition);
    }

    [Fact]
    public void Pointer_farther_than_tolerance_is_none()
    {
        var (camera, window) = HitTestSetup();
        var line = HitTestLine();
        // 6 px над линией при допуске 5 px.
        Assert.False(ForecastLineGeometry.TryProjectPointer(
            line, new Point(640, 354), 5, camera, window, displayHorizonSec: null,
            followsEphemeris: true, frameBody: null, out _, out _));
    }

    [Fact]
    public void Time_window_excludes_second_pass_through_same_screen_area()
    {
        var (camera, window) = HitTestSetup();
        // Линия идёт вправо до x = 4000 и возвращается: экран (640, 360) она пересекает
        // в t = 150 и t = 650. Окно 100–200 обязано оставить первый проход.
        var nodes = new List<ShipPredictionNode>();
        for (var i = 0; i < 9; i++)
        {
            var x = i < 4 ? i * 1000.0 : (8 - i) * 1000.0;
            nodes.Add(new ShipPredictionNode(
                i * 100.0,
                State(new Vec2(x, 500), new Vec2(10, 0)),
                new Vec2(x, 0)));
        }

        var line = new ForecastLine(nodes, PredictionSegment.Build(nodes, nodes.Count), 0);
        Assert.True(ForecastLineGeometry.TryProjectPointer(
            line, new Point(640, 360), 5, camera, window, displayHorizonSec: null,
            followsEphemeris: true, frameBody: null, out var timeSec, out _,
            minTimeSec: 100, maxTimeSec: 200));
        Assert.Equal(150, timeSec, 6);
        // Окно, до которого не дотягивается ни одна хорда у указателя (проходы у него —
        // 600–700 и 700–800), не находит ничего.
        Assert.False(ForecastLineGeometry.TryProjectPointer(
            line, new Point(640, 360), 5, camera, window, displayHorizonSec: null,
            followsEphemeris: true, frameBody: null, out _, out _,
            minTimeSec: 400, maxTimeSec: 500));
    }

    [Fact]
    public void Moment_beyond_displayable_range_is_none()
    {
        var (camera, window) = HitTestSetup();
        var line = HitTestLine();
        // Горизонт 120 с при якоре 0: рисовать разрешено только узлы t ≤ 120 (хорда 0–1);
        // указатель над хордой 2–3 (t = 250) — «нет».
        Assert.False(ForecastLineGeometry.TryProjectPointer(
            line, new Point(2140, 360), 5, camera, window, displayHorizonSec: 120,
            followsEphemeris: true, frameBody: null, out _, out _));
        // Та же точка без горизонта находится: хорда 2–3 (2000 px, от 1640 до 3640),
        // проекция в четверть хорды — момент 225.
        Assert.True(ForecastLineGeometry.TryProjectPointer(
            line, new Point(2140, 360), 5, camera, window, displayHorizonSec: null,
            followsEphemeris: true, frameBody: null, out var timeSec, out _));
        Assert.Equal(225, timeSec, 6);
    }

    [Fact]
    public void Zero_length_screen_chord_gives_chord_start()
    {
        var (camera, window) = HitTestSetup();
        camera.SetMetersPerPixel(1e9); // вся линия сжимается в одну точку экрана
        // Два узла — одна хорда, победитель не зависит от шума расстояний.
        var line = Line(2, withSegments: true);
        // Все узлы проецируются в центр (640, 360); хорда нулевой длины → момент её начала.
        Assert.True(ForecastLineGeometry.TryProjectPointer(
            line, new Point(640, 360), 5, camera, window, displayHorizonSec: null,
            followsEphemeris: true, frameBody: null, out var timeSec, out _));
        Assert.Equal(0, timeSec, 6);
    }

    // --- Свежесть прогноза относительно поколения мира (тикет 129) ---

    /// <summary>Минимальный снимок мира: важны только стороны и их поколения траекторий.</summary>
    private static WorldSnapshot Snapshot(SideId[] sides, int[] generations) => new()
    {
        FormatVersion = WorldSnapshot.CurrentFormatVersion,
        GameTimeSec = 0,
        Seed = 0,
        ScenarioId = "test",
        ScenarioFingerprint = "fp",
        SystemId = "system",
        SystemFingerprint = "fp",
        Sides = sides,
        TrajectoryGenerations = generations,
        Probe = null,
        Ships = Array.Empty<ShipSnapshot>(),
        Decoys = Array.Empty<DecoySnapshot>(),
        Sensors = Array.Empty<SensorSnapshot>(),
        StepBoundaryGameTimeSec = 0,
        StepBoundaryProbe = null,
        StepBoundaryShips = Array.Empty<ShipState>(),
        StepBoundaryDecoys = Array.Empty<DecoySnapshot>(),
        History = Array.Empty<HistoryNodeSnapshot>(),
        PendingOrders = Array.Empty<PendingOrderSnapshot>(),
        Scripts = Array.Empty<ScriptProgramScheduleSnapshot>(),
        StepSec = 0,
        Bodies = Array.Empty<BodySnapshot>(),
        Ended = false,
        StateHash = "hash",
    };

    /// <summary>Минимальный прогноз: важно только поколение, на которое он построен.</summary>
    private static ShipPrediction Prediction(int generation) => new()
    {
        AnchorGameTimeSec = 0,
        AnchorStateHash = "hash",
        HorizonEndGameTimeSec = 1000,
        ComputedUntilGameTimeSec = 1000,
        Stop = PredictionStop.ReachedHorizon,
        StepCount = 1,
        Nodes = Array.Empty<ShipPredictionNode>(),
        Segments = Array.Empty<PredictionSegment>(),
        Events = Array.Empty<PredictedEvent>(),
        FrameBodyId = "star",
        Side = new SideId("player"),
        Generation = generation,
    };

    private static readonly SideId Player = new("player");
    private static readonly SideId Enemy = new("enemy");

    [Fact]
    public void Prediction_generation_equal_to_world_generation_is_current()
    {
        var prediction = Prediction(3);
        Assert.True(ForecastLineGeometry.IsCurrent(prediction, 3));
    }

    [Fact]
    public void Prediction_generation_behind_world_generation_is_stale()
    {
        var prediction = Prediction(2);
        Assert.False(ForecastLineGeometry.IsCurrent(prediction, 3));
    }

    [Fact]
    public void Prediction_generation_ahead_of_world_generation_is_current()
    {
        var prediction = Prediction(4);
        Assert.True(ForecastLineGeometry.IsCurrent(prediction, 3));
    }

    [Fact]
    public void Player_generation_taken_from_side_at_index_zero()
    {
        var snapshot = Snapshot([Player, Enemy], [7, 9]);
        Assert.Equal(7, ForecastLineGeometry.PlayerGeneration(snapshot, Player));
    }

    [Fact]
    public void Player_generation_taken_from_side_at_later_index()
    {
        var snapshot = Snapshot([Enemy, Player], [9, 7]);
        Assert.Equal(7, ForecastLineGeometry.PlayerGeneration(snapshot, Player));
    }

    [Fact]
    public void Absent_player_side_gives_generation_zero()
    {
        var snapshot = Snapshot([Enemy], [9]);
        Assert.Equal(0, ForecastLineGeometry.PlayerGeneration(snapshot, Player));
    }

    [Fact]
    public void Null_snapshot_gives_generation_zero()
    {
        Assert.Equal(0, ForecastLineGeometry.PlayerGeneration(null, Player));
    }

    [Fact]
    public void Side_listed_twice_first_occurrence_wins()
    {
        var snapshot = Snapshot([Enemy, Player, Player], [9, 7, 5]);
        Assert.Equal(7, ForecastLineGeometry.PlayerGeneration(snapshot, Player));
    }

    [Fact]
    public void Current_prediction_by_snapshot_freshness()
    {
        var snapshot = Snapshot([Enemy, Player], [9, 3]);
        var playerGeneration = ForecastLineGeometry.PlayerGeneration(snapshot, Player);
        Assert.True(ForecastLineGeometry.IsCurrent(Prediction(3), playerGeneration));
        Assert.False(ForecastLineGeometry.IsCurrent(Prediction(2), playerGeneration));
    }
}
