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

    /// <summary>Область карты в координатах окна.</summary>
    public Rect Viewport { get; set; } = new(0, 0, 1280, 720);

    public double Scale => 1 / MetersPerPixel;

    public void SetMetersPerPixel(double value) =>
        MetersPerPixel = Math.Clamp(value, MinimumMetersPerPixel, MaximumMetersPerPixel);

    /// <summary>Точка мира в координатах окна.</summary>
    public Point WorldToScreen(Vec2 world)
    {
        var (cosine, sine) = Math.SinCos(RotationRad);
        var dx = world.X - CenterM.X;
        var dy = world.Y - CenterM.Y;
        var rotatedX = (dx * cosine) - (dy * sine);
        var rotatedY = (dx * sine) + (dy * cosine);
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

    /// <summary>Зум к курсору: точка мира под курсором остаётся под курсором.</summary>
    public void ZoomAt(Point cursor, double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0)
        {
            return;
        }

        var world = ScreenToWorld(cursor);
        SetMetersPerPixel(MetersPerPixel / factor);
        RecenterPreserving(world, cursor);
    }

    /// <summary>Панорама: сдвиг мыши в пикселях переводится в сдвиг камеры по миру.</summary>
    public void PanBy(Vector screenDelta)
    {
        var (cosine, sine) = Math.SinCos(RotationRad);
        var rotatedX = screenDelta.X * MetersPerPixel;
        var rotatedY = -screenDelta.Y * MetersPerPixel;
        var worldX = (rotatedX * cosine) + (rotatedY * sine);
        var worldY = (-rotatedX * sine) + (rotatedY * cosine);
        CenterM = new Vec2(CenterM.X - worldX, CenterM.Y - worldY);
    }

    /// <summary>Повернуть карту вокруг центра экрана.</summary>
    public void RotateBy(double deltaRad)
    {
        RotationRad = Math.IEEERemainder(RotationRad + deltaRad, 2 * Math.PI);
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

        var (cosine, sine) = Math.SinCos(RotationRad);
        var rotatedX = (worldDelta.X * cosine) - (worldDelta.Y * sine);
        var rotatedY = (worldDelta.X * sine) + (worldDelta.Y * cosine);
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
        var (cosine, sine) = Math.SinCos(RotationRad);
        var center = Viewport.Center;
        var rotatedX = (screen.X - center.X) * MetersPerPixel;
        var rotatedY = -(screen.Y - center.Y) * MetersPerPixel;
        return new Vec2(
            (rotatedX * cosine) + (rotatedY * sine),
            (-rotatedX * sine) + (rotatedY * cosine));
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
