namespace KosmoBoy.Sim;

/// <summary>Вектор состояния тела: положение и скорость в гелиоцентрических координатах, СИ.</summary>
public readonly record struct BodyState(Vec2 PositionM, Vec2 VelocityMS);
