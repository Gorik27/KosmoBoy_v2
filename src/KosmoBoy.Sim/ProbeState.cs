namespace KosmoBoy.Sim;

/// <summary>Вектор состояния пробного тела в гелиоцентрических координатах, СИ.</summary>
public readonly record struct ProbeState(Vec2 PositionM, Vec2 VelocityMS);
