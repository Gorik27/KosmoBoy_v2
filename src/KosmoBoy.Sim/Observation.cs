namespace KosmoBoy.Sim;

/// <summary>
/// Сенсорная картина стороны — единственное, что видят интерфейс, ИИ и скрипты.
/// Истинного состояния чужих объектов она не содержит по построению.
/// </summary>
public sealed record Observation
{
    public required SideId Side { get; init; }

    public required double GameTimeSec { get; init; }
}
