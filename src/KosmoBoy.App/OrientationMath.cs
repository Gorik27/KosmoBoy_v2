namespace KosmoBoy.App;

/// <summary>
/// Ориентация карты: сколько повернуть мир, чтобы опорное направление режима смотрело вверх экрана.
/// «Вверх» — это поворот на π/2 минус опорный угол: после поворота вектор лежит в +Y мира,
/// а экранная ось Y направлена вниз, поэтому на экране он оказывается выше центра.
/// </summary>
internal static class OrientationMath
{
    /// <summary>
    /// Поворот камеры для режима ориентации. ProgradeUp прижимает вверх вектор скорости
    /// относительно доминирующего тела, FacingUp — нос корабля, Inertial не вращает мир.
    /// </summary>
    public static double RotationRad(MapOrientation mode, double progradeDirectionRad, double facingAngleRad)
    {
        return mode switch
        {
            MapOrientation.ProgradeUp => UpReferenceRotationRad(progradeDirectionRad),
            MapOrientation.FacingUp => UpReferenceRotationRad(facingAngleRad),
            _ => 0,
        };
    }

    /// <summary>Поворот, при котором направление <paramref name="referenceAngleRad"/> смотрит вверх экрана.</summary>
    private static double UpReferenceRotationRad(double referenceAngleRad) =>
        Math.IEEERemainder(Math.PI / 2 - referenceAngleRad, 2 * Math.PI);
}
