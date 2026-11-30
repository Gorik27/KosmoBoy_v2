extern alias KosmoBoyApp;

using Avalonia;
using KosmoBoy.Sim;
using MapCamera = KosmoBoyApp::KosmoBoy.App.MapCamera;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Семантика поворота камеры: RotationRad — это угол против часовой стрелки,
/// на который мир поворачивается перед показом. Тесты закрепляют её на уровне
/// координат: север при R = 0 — вверх экрана, положительный R доворачивает мир
/// против часовой стрелки, прямое и обратное преобразования взаимно обратны.
/// Регрессия тикета 43: Math.SinCos возвращает (sin, cos), и перепутанные имена
/// превращали поворот на R в поворот на π/2 − R.
/// </summary>
public sealed class MapCameraTests
{
    private static MapCamera Camera(double rotationRad)
    {
        var camera = new MapCamera
        {
            CenterM = new Vec2(0, 0),
            RotationRad = rotationRad,
            Viewport = new Rect(0, 0, 200, 100),
        };
        camera.SetMetersPerPixel(1);
        return camera;
    }

    [Fact]
    public void Without_rotation_north_is_above_center()
    {
        var camera = Camera(0);

        var screen = camera.WorldToScreen(new Vec2(0, 40));

        Assert.Equal(100, screen.X, 9);
        Assert.Equal(10, screen.Y, 9);
    }

    [Fact]
    public void Quarter_turn_moves_north_to_the_left_edge()
    {
        var camera = Camera(Math.PI / 2);

        var screen = camera.WorldToScreen(new Vec2(0, 40));

        Assert.Equal(60, screen.X, 9);
        Assert.Equal(50, screen.Y, 9);
    }

    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(90.0, 0.0, 90.0)]
    [InlineData(0.0, 90.0, 90.0)]
    [InlineData(45.0, -30.0, 15.0)]
    [InlineData(200.0, 179.0, 19.0)]
    public void ScreenDirection_turns_world_direction_by_rotation(
        double worldDeg, double rotationDeg, double expectedDeg)
    {
        var camera = Camera(rotationDeg * Math.PI / 180);
        var worldRad = worldDeg * Math.PI / 180;
        var world = new Vec2(Math.Cos(worldRad), Math.Sin(worldRad));

        var direction = camera.ScreenDirection(world);

        // Математическая конвенция: 0° — вправо, 90° — вверх по экрану.
        var screenDeg = Math.Atan2(-direction.Y, direction.X) * 180 / Math.PI;
        AngleAssert.EqualDegrees(expectedDeg, screenDeg);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.7)]
    [InlineData(Math.PI / 2)]
    [InlineData(2.3)]
    public void ScreenToWorld_inverts_WorldToScreen(double rotationRad)
    {
        var camera = Camera(rotationRad);
        var world = new Vec2(123.4, -567.8);

        var screen = camera.WorldToScreen(world);
        var back = camera.ScreenToWorld(screen);

        Assert.Equal(world.X, back.X, 6);
        Assert.Equal(world.Y, back.Y, 6);
    }

    [Fact]
    public void Zoom_in_tracking_mode_keeps_world_point_under_screen_center()
    {
        // Тикет 95: без ручного сдвига зум идёт вокруг центра экрана,
        // слежение за объектом уровня не срывается.
        var camera = Camera(0);
        camera.ZoomAt(new Point(30, 70), 2);

        var centerWorld = camera.ScreenToWorld(camera.Viewport.Center);

        Assert.Equal(0, centerWorld.X, 6);
        Assert.Equal(0, centerWorld.Y, 6);
    }

    [Fact]
    public void Zoom_out_in_tracking_mode_also_keeps_world_point_under_screen_center()
    {
        var camera = Camera(0);
        camera.ZoomAt(new Point(30, 70), 0.5);

        var centerWorld = camera.ScreenToWorld(camera.Viewport.Center);

        Assert.Equal(0, centerWorld.X, 6);
        Assert.Equal(0, centerWorld.Y, 6);
    }

    [Fact]
    public void Zoom_after_pan_keeps_world_point_under_cursor()
    {
        var camera = Camera(0);
        camera.PanBy(new Vector(-30, -20));

        var cursor = new Point(150, 25);
        var world = camera.ScreenToWorld(cursor);
        camera.ZoomAt(cursor, 2);

        var back = camera.ScreenToWorld(cursor);
        Assert.Equal(world.X, back.X, 6);
        Assert.Equal(world.Y, back.Y, 6);
    }

    [Fact]
    public void Clear_manual_offset_restores_center_zoom()
    {
        var camera = Camera(0);
        camera.PanBy(new Vector(-30, -20));
        camera.ClearManualOffset();

        camera.ZoomAt(new Point(30, 70), 2);

        var centerWorld = camera.ScreenToWorld(camera.Viewport.Center);
        // Панорама (−30, −20) пикселей сдвинула центр мира на (+30, −20) при 1 м/пиксель.
        Assert.Equal(30, centerWorld.X, 6);
        Assert.Equal(-20, centerWorld.Y, 6);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.4)]
    public void RotateBy_does_not_change_manual_offset_mode(double deltaRad)
    {
        var camera = Camera(0);
        camera.RotateBy(deltaRad);
        Assert.False(camera.IsManuallyOffset);

        camera.PanBy(new Vector(10, 10));
        camera.RotateBy(deltaRad);
        Assert.True(camera.IsManuallyOffset);
    }

    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(0.0, 90.0, -90.0)]
    [InlineData(90.0, 0.0, -90.0)]
    [InlineData(0.0, -90.0, 90.0)]
    public void ScreenAngle_adds_rotation_in_pixel_convention(
        double worldDeg, double rotationDeg, double expectedDeg)
    {
        var camera = Camera(rotationDeg * Math.PI / 180);

        var screenDeg = camera.ScreenAngle(worldDeg * Math.PI / 180) * 180 / Math.PI;

        // Пиксельная конвенция ScreenAngle: 0° — вправо, +90° — ВНИЗ по экрану,
        // «вверх на экране» — это −90°.
        AngleAssert.EqualDegrees(expectedDeg, screenDeg);
    }
}
