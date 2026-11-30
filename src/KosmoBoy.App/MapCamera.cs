using Avalonia;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Камера карты: точка мира в центре экрана, масштаб и поворот. Мир хранится в метрах,
/// на экран переводится только на границе отрисовки; начало координат «плавает» вместе
/// с камерой, поэтому большие гелиоцентрические числа не теряют точность в пикселях.
/// </summary>
internal sealed class MapCamera
{
    /// <summary>Пределы масштаба: от десятков метров до десятков астрономических единиц на экран.</summary>
    public const double MinimumMetersPerPixel = 0.01;

    public const double MaximumMetersPerPixel = 1e10;

    /// <summary>Точка мира в центре экрана.</summary>
    public Vec2 CenterM { get; set; }

    /// <summary>Сколько метров мира приходится на пиксель; больше — дальше камера.</summary>
    public double MetersPerPixel { get; private set; } = 20_000;

    /// <summary>Поворот карты: на этот угол мир повёрнут против часовой стрелки перед показом.</summary>
    public double RotationRad { get; set; }

    /// <summary>
    /// Ручной сдвиг камеры (тикет 95): true после панорамирования, false — камера следит
    /// за объектом уровня. В слежении зум идёт вокруг центра экрана, иначе — к курсору.
    /// </summary>
    public bool IsManuallyOffset { get; private set; }

    /// <summary>Область карты в координатах окна.</summary>
    public Rect Viewport { get; set; } = new(0, 0, 1280, 720);

    public double Scale => 1 / MetersPerPixel;

    public void SetMetersPerPixel(double value) =>
        MetersPerPixel = Math.Clamp(value, MinimumMetersPerPixel, MaximumMetersPerPixel);

    /// <summary>Точка мира в координатах окна.</summary>
    public Point WorldToScreen(Vec2 world)
    {
        var (rotatedX, rotatedY) = Rotate(RotationRad, world.X - CenterM.X, world.Y - CenterM.Y);
        var center = Viewport.Center;

        return new Point(
            center.X + (rotatedX / MetersPerPixel),
            center.Y - (rotatedY / MetersPerPixel));
    }

    /// <summary>Точка окна в мировых координатах.</summary>
    public Vec2 ScreenToWorld(Point screen)
    {
        var offset = WorldOffsetAt(screen);
        return new Vec2(CenterM.X + offset.X, CenterM.Y + offset.Y);
    }

    /// <summary>
    /// Зум: в режиме слежения — вокруг центра экрана (точка мира под центром остаётся
    /// в центре, тикет 95); после ручного панорамирования — к курсору (точка мира
    /// под курсором остаётся под курсором).
    /// </summary>
    public void ZoomAt(Point cursor, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            return;
        }

        if (!IsManuallyOffset)
        {
            SetMetersPerPixel(MetersPerPixel / factor);
            return;
        }

        var world = ScreenToWorld(cursor);
        SetMetersPerPixel(MetersPerPixel / factor);
        RecenterPreserving(world, cursor);
    }

    /// <summary>Панорама: сдвиг мыши в пикселях переводится в сдвиг камеры по миру.</summary>
    public void PanBy(Vector screenDelta)
    {
        var (worldX, worldY) = ScreenVectorToWorld(screenDelta.X, screenDelta.Y);
        CenterM = new Vec2(CenterM.X - worldX, CenterM.Y - worldY);
        IsManuallyOffset = true;
    }

    /// <summary>Сброс ручного сдвига: камера снова в режиме слежения (тикет 95).</summary>
    public void ClearManualOffset() => IsManuallyOffset = false;

    /// <summary>Повернуть карту вокруг центра экрана.</summary>
    public void RotateBy(double deltaRad)
    {
        RotationRad = Math.IEEERemainder(RotationRad + deltaRad, 2 * Math.PI);
    }

    /// <summary>Поворот дельты (x, y) на угол против часовой стрелки.</summary>
    private static (double X, double Y) Rotate(double angleRad, double x, double y)
    {
        // Math.SinCos возвращает (sin, cos): первый элемент — синус.
        var (sine, cosine) = Math.SinCos(angleRad);
        return ((x * cosine) - (y * sine), (x * sine) + (y * cosine));
    }

    /// <summary>
    /// Смещение в пикселях экрана — в мировые метры: переворот оси Y
    /// и поворот на угол, обратный повороту камеры.
    /// </summary>
    private Vec2 ScreenVectorToWorld(double dxPixels, double dyPixels)
    {
        var (worldX, worldY) = Rotate(
            -RotationRad,
            dxPixels * MetersPerPixel,
            -dyPixels * MetersPerPixel);
        return new Vec2(worldX, worldY);
    }

    /// <summary>
    /// Поставить камеру так, чтобы мировая точка оказалась под заданной точкой экрана.
    /// Так зум к курсору и переходы уровней не сдвигают фокус.
    /// </summary>
    public void RecenterPreserving(Vec2 world, Point screen)
    {
        var offset = WorldOffsetAt(screen);
        CenterM = new Vec2(world.X - offset.X, world.Y - offset.Y);
    }

    /// <summary>Единичное направление мирового вектора в экранных координатах.</summary>
    public Vector ScreenDirection(Vec2 worldDelta)
    {
        var length = worldDelta.Length;
        if (!(length > 0))
        {
            return default;
        }

        var (rotatedX, rotatedY) = Rotate(RotationRad, worldDelta.X, worldDelta.Y);
        return new Vector(rotatedX / length, -rotatedY / length);
    }

    /// <summary>
    /// Угол мирового направления в экранных координатах, рад: 0 — вправо, π/2 — вниз.
    /// Экранная ось Y направлена вниз, поэтому знак синуса меняется.
    /// </summary>
    public double ScreenAngle(double worldAngleRad)
    {
        var angle = worldAngleRad + RotationRad;
        return Math.Atan2(-Math.Sin(angle), Math.Cos(angle));
    }

    /// <summary>Смещение точки окна от центра камеры в мировых осях, метры.</summary>
    private Vec2 WorldOffsetAt(Point screen)
    {
        var center = Viewport.Center;
        return ScreenVectorToWorld(screen.X - center.X, screen.Y - center.Y);
    }

    /// <summary>Точка на краю карты по направлению от центра; нужна указателям за экраном.</summary>
    public Point ClampToEdge(Point screen, double margin = 28)
    {
        var center = Viewport.Center;
        var dx = screen.X - center.X;
        var dy = screen.Y - center.Y;
        if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9)
        {
            return center;
        }

        var halfWidth = Math.Max(1, (Viewport.Width / 2) - margin);
        var halfHeight = Math.Max(1, (Viewport.Height / 2) - margin);
        var scale = Math.Min(
            Math.Abs(dx) > 1e-9 ? halfWidth / Math.Abs(dx) : double.PositiveInfinity,
            Math.Abs(dy) > 1e-9 ? halfHeight / Math.Abs(dy) : double.PositiveInfinity);

        return new Point(center.X + (dx * scale), center.Y + (dy * scale));
    }
}
