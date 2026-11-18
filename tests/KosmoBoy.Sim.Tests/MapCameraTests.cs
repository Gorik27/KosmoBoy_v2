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
