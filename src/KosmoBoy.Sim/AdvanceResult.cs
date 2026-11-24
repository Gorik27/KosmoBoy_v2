namespace KosmoBoy.Sim;

/// <summary>Причина остановки продвижения времени.</summary>
public enum AdvanceStop
{
    /// <summary>Достигнуто запрошенное клиентом время.</summary>
    ReachedTarget = 0,

    /// <summary>Сценарий исчерпал лимит времени: бой окончен вничью по времени.</summary>
    BattleEnded = 1,

    /// <summary>Обнаружение, меняющее картину стороны.</summary>
    Detection = 2,

    /// <summary>Пуск ракеты.</summary>
    Launch = 3,

    /// <summary>Поражение цели.</summary>
    Impact = 4,

    /// <summary>Исчерпан ресурс: топливо, боеприпасы, RCS-топливо.</summary>
    Resource = 5,

    /// <summary>Сработал будильник программы.</summary>
    Alarm = 6,

    /// <summary>Дошло время приказа.</summary>
    Order = 7,

    /// <summary>Корабль или приманка столкнулись с телом карты: объект уничтожен (тикет 66).</summary>
    Collision = 8,
}

/// <summary>
/// Результат <see cref="Simulation.AdvanceTo"/>: достигнутое время, причина остановки и число
/// внутренних шагов интегрирования (датчик диагностического логирования, тикет 72; на расчёт
/// не влияет).
/// </summary>
public readonly record struct AdvanceResult(double ReachedGameTimeSec, AdvanceStop Reason, int StepCount);
