extern alias KosmoBoyApp;

using MapOrientation = KosmoBoyApp::KosmoBoy.App.MapOrientation;
using OrientationMath = KosmoBoyApp::KosmoBoy.App.OrientationMath;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Соответствие «режим ориентации → поворот камеры» из тикета 43: Inertial не вращает мир,
/// ProgradeUp прижимает вверх вектор скорости, FacingUp — нос корабля.
/// </summary>
public sealed class OrientationMathTests
{
    [Theory]
    [InlineData(0.0)]    // θ_v = 0°:   вектор вправо, R = 90°
    [InlineData(30.0)]   // θ_v = 30°:  R = 60°
    [InlineData(90.0)]   // θ_v = 90°:  вектор вверх, R = 0°
    [InlineData(267.0)]  // θ_v = 267°: R = −177°
    public void ProgradeUp_pins_velocity_direction_up(double progradeDeg)
    {
        var progradeRad = progradeDeg * Math.PI / 180;

        var rotation = OrientationMath.RotationRad(MapOrientation.ProgradeUp, progradeRad, 0);

        AngleAssert.EqualDegrees(90 - progradeDeg, rotation * 180 / Math.PI);
    }

    [Theory]
    [InlineData(0.0)]    // φ = 0°:   нос вправо, R = 90°
    [InlineData(45.0)]   // φ = 45°:  R = 45°
    [InlineData(200.0)]  // φ = 200°: R = −110°
    public void FacingUp_pins_ship_nose_up(double facingDeg)
    {
        var facingRad = facingDeg * Math.PI / 180;

        var rotation = OrientationMath.RotationRad(MapOrientation.FacingUp, 0, facingRad);

        AngleAssert.EqualDegrees(90 - facingDeg, rotation * 180 / Math.PI);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(30.0)]
    [InlineData(90.0)]
    [InlineData(267.0)]
    public void Inertial_never_rotates_the_world(double progradeDeg)
    {
        var rotation = OrientationMath.RotationRad(
            MapOrientation.Inertial, progradeDeg * Math.PI / 180, 0);

        Assert.Equal(0.0, rotation, 9);
    }
}
