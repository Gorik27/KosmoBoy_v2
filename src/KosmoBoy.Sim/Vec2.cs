namespace KosmoBoy.Sim;

/// <summary>
/// Вектор в плоскости мира. Внутри ядра — СИ: метры и метры в секунду, <c>double</c>.
/// Свой тип, а не готовая библиотека: он остаётся частью фасада при смене расчётного слоя.
/// </summary>
public readonly record struct Vec2(double X, double Y)
{
    public static Vec2 Zero => new(0, 0);

    public double LengthSquared => (X * X) + (Y * Y);

    public double Length => Math.Sqrt(LengthSquared);

    public static Vec2 operator +(Vec2 left, Vec2 right) => new(left.X + right.X, left.Y + right.Y);

    public static Vec2 operator -(Vec2 left, Vec2 right) => new(left.X - right.X, left.Y - right.Y);

    public static Vec2 operator *(Vec2 value, double factor) => new(value.X * factor, value.Y * factor);

    public static Vec2 operator *(double factor, Vec2 value) => value * factor;

    public static Vec2 operator /(Vec2 value, double divisor) => new(value.X / divisor, value.Y / divisor);

    public double Dot(Vec2 other) => (X * other.X) + (Y * other.Y);

    /// <summary>Векторное произведение в плоскости: единственная ненулевая компонента в 3D.</summary>
    public double Cross(Vec2 other) => (X * other.Y) - (Y * other.X);

    public double DistanceTo(Vec2 other) => (this - other).Length;
}
