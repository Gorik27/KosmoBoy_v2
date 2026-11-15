namespace KosmoBoy.App;

/// <summary>Уровень вида карты: корабельная, планетная или гелиоцентрическая система отсчёта.</summary>
internal enum ViewLevel
{
    Ship = 0,
    Planet = 1,
    Heliocentric = 2,
}

/// <summary>Ориентация карты в корабельном уровне.</summary>
internal enum MapOrientation
{
    /// <summary>Инерциальная: направления на экране не меняются; вид по умолчанию.</summary>
    Inertial = 0,

    /// <summary>«Вверх» — вектор скорости своего корабля (prograde-up).</summary>
    ProgradeUp = 1,

    /// <summary>«Вверх» — направление носа корабля (facing-up).</summary>
    FacingUp = 2,
}

internal static class ViewLevelNames
{
    public static string Russian(this ViewLevel level) => level switch
    {
        ViewLevel.Ship => "корабельный",
        ViewLevel.Planet => "планетный",
        ViewLevel.Heliocentric => "гелиоцентрический",
        _ => "неизвестный",
    };

    public static string Russian(this MapOrientation orientation) => orientation switch
    {
        MapOrientation.Inertial => "инерциальный",
        MapOrientation.ProgradeUp => "по вектору скорости",
        MapOrientation.FacingUp => "по носу",
        _ => "неизвестный",
    };
}

/// <summary>Уровень важности записи журнала: подсказка, внимание, опасность.</summary>
internal enum JournalSeverity
{
    Information = 0,
    Warning = 1,
    Danger = 2,
}

/// <summary>Строка журнала: время, вид события и сообщение.</summary>
internal sealed record JournalEntry(double GameTimeSec, string Kind, string Message, JournalSeverity Severity)
{
    public override string ToString() => $"[{Formatting.Duration(GameTimeSec)}] {Kind}: {Message}";
}
