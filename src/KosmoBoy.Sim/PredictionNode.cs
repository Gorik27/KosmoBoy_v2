namespace KosmoBoy.Sim;

/// <summary>
/// Узел предрасчёта: игровой момент и точный вектор состояния в нём. Узлы идут по возрастанию
/// времени; между ними состояние получается интерполяцией, а не новым интегрированием.
/// </summary>
public readonly record struct PredictionNode(double GameTimeSec, ProbeState State);
