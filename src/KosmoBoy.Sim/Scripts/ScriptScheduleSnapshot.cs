namespace KosmoBoy.Sim;

/// <summary>Поставленный будильник программы: имя и момент срабатывания (тикет 88).</summary>
public sealed record ScriptAlarmSnapshot
{
    /// <summary>Имя будильника — то, с каким его ставили и снимали.</summary>
    public required string Name { get; init; }

    /// <summary>Момент срабатывания в игровом времени, с.</summary>
    public required double TimeSec { get; init; }
}

/// <summary>
/// Объявленное состояние планировщика одной программы (тикет 88 по § 13 спеки): будильники
/// и тик. В хеш состояния мира не входит — при повторном прогоне расписание выводится заново
/// из той же программы; поле нужно для контрольных точек и отладки.
/// </summary>
public sealed record ScriptProgramScheduleSnapshot
{
    /// <summary>Имя программы.</summary>
    public required string Name { get; init; }

    /// <summary>Сторона, на борту которой работает программа.</summary>
    public required SideId Side { get; init; }

    /// <summary>Программа остановлена (сбой, отказ борткомпьютера) — расписание заморожено.</summary>
    public required bool Stopped { get; init; }

    /// <summary>Будильники, ожидающие срабатывания, по возрастанию момента.</summary>
    public required IReadOnlyList<ScriptAlarmSnapshot> Alarms { get; init; }

    /// <summary>Заявленный период тика, с (после клампа снизу); null — тик не заявлен или отменён.</summary>
    public required double? TickPeriodSec { get; init; }

    /// <summary>Момент последнего тика в игровом времени, с; null — тик ещё не был.</summary>
    public required double? LastTickSec { get; init; }
}
