using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Уровень предупреждения. Три уровня — это защита от «ёлки из тридцати сигналов» (тикет 10):
/// «информация» живёт только в журнале, «внимание» добавляет строку в статус и иконку у края карты,
/// «опасность» — баннер, автоматическую остановку времени и метку на карте.
/// </summary>
internal enum WarningLevel
{
    /// <summary>Только запись в журнал: игроку не нужно реагировать.</summary>
    Information = 0,

    /// <summary>Строка в статусе и иконка у края карты: решение за игроком, исправимо позже.</summary>
    Attention = 1,

    /// <summary>Баннер, остановка времени и метка на карте: исправить позже нельзя.</summary>
    Danger = 2,
}

/// <summary>
/// Предупреждение панели: уровень, текст, игровое время события и момент показа.
/// Игровое время нужно строке статуса, реальное — тому, сколько предупреждение живёт на экране.
/// </summary>
internal sealed record Warning(WarningLevel Level, string Text, double GameTimeSec, double RealTimeSec)
{
    /// <summary>Сколько секунд экранного времени предупреждение считается свежим.</summary>
    public const double LifetimeSec = 60;
}

/// <summary>
/// Правила уровней. В «опасность» попадает только то, что нельзя исправить позже (спека § 12):
/// кончившийся ресурс и факт обнаружения нас противником. Всё, что можно исправить следующим
/// приказом, — «внимание»; остальное — «информация».
///
/// Часть пунктов спеки ждёт своих подсистем и здесь отсутствует осознанно: курса на столкновение
/// нет без модели столкновений, «пуск по нам» и «потеря цели при летящей ракете» — без ракет
/// (тикеты 24–25), «топливо ниже нужного на торможение» — без планировщика торможения.
/// </summary>
internal static class WarningRules
{
    /// <summary>Доля бака, ниже которой топливо считается иссякающим: 10 %.</summary>
    public const double LowFuelShare = 0.10;

    /// <summary>Короткая метка уровня для строки панели.</summary>
    public static string LevelMark(WarningLevel level) => level switch
    {
        WarningLevel.Danger => "!!",
        WarningLevel.Attention => "!",
        _ => "·",
    };

    /// <summary>Уровень события журнала, когда событие принадлежит игроку или миру.</summary>
    public static WarningLevel ForPlayerEvent(SimEventKind kind) => kind switch
    {
        // Ресурс кончился или корабль погиб: вернуть ничего нельзя, это точки невозврата.
        SimEventKind.ResourceExhausted
            or SimEventKind.ShipDestroyed => WarningLevel.Danger,

        // Всё это исправляется следующим приказом или повторной попыткой.
        SimEventKind.OrderRejected
            or SimEventKind.BurnCutoffError
            or SimEventKind.AutopilotLate
            or SimEventKind.TrackLost => WarningLevel.Attention,

        _ => WarningLevel.Information,
    };
}

/// <summary>
/// Текст записи журнала. Движок не у всех событий пишет сообщение, поэтому панель подставляет
/// русскую подпись вида события, а не повторяет его имя в данных.
/// </summary>
internal static class JournalText
{
    public static string For(SimEventKind kind, string kindName, string? message) =>
        message is { Length: > 0 } && !string.Equals(message, kindName, StringComparison.Ordinal)
            ? message
            : Label(kind, kindName);

    private static string Label(SimEventKind kind, string kindName) => kind switch
    {
        SimEventKind.BattleStarted => "Бой начат.",
        SimEventKind.BattleEnded => "Бой окончен.",
        SimEventKind.OrderApplied => "Приказ применён.",
        SimEventKind.OrderRejected => "Приказ отклонён.",
        SimEventKind.OrderReplaced => "Приказ заменён последним поданным.",
        SimEventKind.TankJettisoned => "Бак сброшен.",
        SimEventKind.AttitudeTurnStarted => "Автопилот начал разворот корпуса.",
        SimEventKind.AttitudeTurnCompleted => "Автопилот довернул корпус.",
        SimEventKind.BurnStarted => "Двигатель включён.",
        SimEventKind.BurnCompleted => "Прожиг окончен.",
        SimEventKind.TrackDetected => "Обнаружен контакт.",
        SimEventKind.TrackLost => "Контакт потерян.",
        SimEventKind.DecoyLaunched => "Приманка отстрелена.",
        SimEventKind.DecoyExpired => "Приманка сгорела.",
        SimEventKind.ShipDestroyed => "Корабль уничтожен.",
        SimEventKind.DecoyDestroyed => "Приманка уничтожена.",
        _ => kindName,
    };
}
