namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Рамка Δv узла (node Δv frame, тикет 136) для ручных планов в тестах прогноза: тело — Земля,
/// состояние корабля в точке узла задаёт вызывающий. Одна фабрика вместо копий
/// сборки <see cref="NodeFrameInfo"/> по тестам.
/// </summary>
internal static class TestNodeFrames
{
    public const double EarthMu = 3.986004418e14;

    public static NodeFrameInfo Earth(Vec2 velocityMS, Vec2? positionM = null) =>
        Node("earth", "Earth", velocityMS, positionM);

    public static NodeFrameInfo Node(string bodyId, string bodyName, Vec2 velocityMS, Vec2? positionM = null) => new()
    {
        BodyId = bodyId,
        BodyName = bodyName,
        BodyRadiusM = 6.371e6,
        RelativePositionM = positionM ?? new Vec2(3_000, 0),
        RelativeVelocityMS = velocityMS,
        GravitationalParameterM3PerS2 = EarthMu,
    };
}
