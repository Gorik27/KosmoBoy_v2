namespace KosmoBoy.Sim;

/// <summary>Уровень записи отдельного лога скриптов (тикет 31).</summary>
public enum ScriptLogLevel
{
    /// <summary>Обычная запись: вывод <c>ctx.log</c> и служебные события хоста.</summary>
    Log = 0,

    /// <summary>Предупреждение: часть состояния не сохранится и тому подобное.</summary>
    Warning = 1,

    /// <summary>Ошибка с трассировкой: хук упал или программа остановлена.</summary>
    Error = 2,
}

/// <summary>
/// Запись отдельного лога скриптов: игровое время, программа, уровень и текст. Вместо панели
/// отладки первой версии (ревизия 0.1.0) — отдельные логи: клиент забирает записи дренированием
/// и пишет в файл, трассировки ошибок не роняют прогон.
/// </summary>
public sealed record ScriptLogEntry
{
    /// <summary>Игровое время записи, с.</summary>
    public required double GameTimeSec { get; init; }

    /// <summary>Имя программы, оставившей запись.</summary>
    public required string Program { get; init; }

    public required ScriptLogLevel Level { get; init; }

    public required string Message { get; init; }
}
