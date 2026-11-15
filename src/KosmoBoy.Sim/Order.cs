using System.Text.Json.Nodes;

namespace KosmoBoy.Sim;

/// <summary>
/// Приказ: вид, сторона, игровое время и аргументы. Приказ — данные, а не вызов подсистемы,
/// поэтому интерфейс, ИИ и программы отдают его одним и тем же путём.
/// </summary>
public sealed record Order
{
    public required OrderKind Kind { get; init; }

    public required SideId Side { get; init; }

    /// <summary>Абсолютное игровое время; null — «на ближайшей границе шага».</summary>
    public double? AtGameTimeSec { get; init; }

    /// <summary>Аргументы вида приказа: JSON-совместимые данные.</summary>
    public JsonObject? Arguments { get; init; }
}
