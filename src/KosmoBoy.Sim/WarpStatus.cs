namespace KosmoBoy.Sim;

/// <summary>Причина потолка ускорения времени: чем занят мир, тем меньше можно ускорять.</summary>
public enum WarpCeilingReason
{
    /// <summary>Перелёт без контакта: ускорять можно сильнее всего.</summary>
    Transit = 0,

    /// <summary>Контакт есть, оружия в полёте нет.</summary>
    Contact = 1,

    /// <summary>В полёте оружие: ракеты или боевые блоки.</summary>
    WeaponsInFlight = 2,

    /// <summary>Ближний бой: нужно замедление, а не ускорение.</summary>
    CloseCombat = 3,

    /// <summary>Активно ручное управление своим кораблём: ускорение времени сброшено к ×1 (тикет 48).</summary>
    ManualControl = 4,
}

/// <summary>
/// Потолок ускорения времени для стороны и причина, по которой он такой. Потолок — состояние мира,
/// а не настройка интерфейса: клиент показывает его с причиной и не просит время дальше, чем нужно.
/// На милестоуне 3 сенсоров и оружия ещё нет, поэтому любой мир — перелёт.
/// </summary>
public sealed record WarpStatus
{
    public required double Ceiling { get; init; }

    public required WarpCeilingReason Reason { get; init; }

    /// <summary>Причина по-русски: её показывает панель статуса рядом с множителем.</summary>
    public string ReasonText => Reason switch
    {
        WarpCeilingReason.Transit => "перелёт: контакта нет",
        WarpCeilingReason.Contact => "контакт без оружия в полёте",
        WarpCeilingReason.WeaponsInFlight => "оружие в полёте",
        WarpCeilingReason.CloseCombat => "ближний бой",
        WarpCeilingReason.ManualControl => "ручное управление кораблём",
        _ => "неизвестное состояние",
    };
}
