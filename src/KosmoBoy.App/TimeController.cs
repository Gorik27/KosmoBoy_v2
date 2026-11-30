using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Управление временем интерфейса: пауза, множитель, «до события» и потолок.
/// Множитель живёт здесь, а не в ядре: на расчёт он не влияет, он лишь задаёт, насколько
/// далеко вперёд клиент просит продвинуть мир за кадр. Шаг интегрирования выбирает движок.
/// </summary>
internal sealed class TimeController
{
    /// <summary>Ступени множителя от замедления боя до максимального ускорения перелёта.</summary>
    public static readonly IReadOnlyList<double> Steps =
    [
        0.1, 0.25, 0.5, 1, 2, 5, 10, 50, 100, 500, 1_000, 5_000, 10_000, 50_000, 100_000, 1_000_000, 10_000_000,
    ];

    /// <summary>Сколько игрового времени «до события» просить за кадр: события всё равно дробят шаг.</summary>
    public const double UntilEventChunkSec = 6 * 3600;

    private int _stepIndex = 3;

    public bool Paused { get; private set; }

    public bool UntilEvent { get; private set; }

    public double Multiplier => Steps[_stepIndex];

    public WarpStatus? Ceiling { get; set; }

    /// <summary>Множитель с учётом потолка: интерфейс не просит время быстрее, чем разрешает мир.</summary>
    public double EffectiveMultiplier => Ceiling is { } ceiling
        ? Math.Min(Multiplier, ceiling.Ceiling)
        : Multiplier;

    /// <summary>Последнее сообщение об остановке; панель статуса показывает его, пока его не сменят.</summary>
    public string? StopMessage { get; private set; }

    public void TogglePause()
    {
        Paused = !Paused;
        UntilEvent = false;
        StopMessage = null;
    }

    public void SetPaused(bool paused)
    {
        Paused = paused;
        if (paused)
        {
            UntilEvent = false;
        }
    }

    public void RunAtBaseSpeed()
    {
        _stepIndex = IndexOf(1);
        Paused = false;
        UntilEvent = false;
        StopMessage = null;
    }

    /// <summary>
    /// Выход из режима «до события» без паузы и без смены множителя (тикет 94):
    /// у времени узла манёвра расчёт останавливается, темп игрок ведёт сам.
    /// </summary>
    public void StopUntilEvent()
    {
        UntilEvent = false;
        StopMessage = null;
    }

    /// <summary>
    /// Ограничение множителя сверху (тикет 94): при превышении порога темп падает
    /// до ближайшей меньшей ступени из <see cref="Steps"/>; если порог ниже первой
    /// ступени — до самой ступени. При множителе в пределах порога ничего не меняет.
    /// </summary>
    public void CapMultiplier(double cap)
    {
        if (Multiplier <= cap)
        {
            return;
        }

        var index = 0;
        for (var candidate = Steps.Count - 1; candidate >= 0; candidate--)
        {
            if (Steps[candidate] <= cap)
            {
                index = candidate;
                break;
            }
        }

        _stepIndex = index;
    }

    public void RunUntilEvent()
    {
        Paused = false;
        UntilEvent = true;
        StopMessage = null;
    }

    public void Slower()
    {
        _stepIndex = Math.Max(0, _stepIndex - 1);
        UntilEvent = false;
    }

    public void Faster()
    {
        _stepIndex = Math.Min(Steps.Count - 1, _stepIndex + 1);
        UntilEvent = false;
    }

    /// <summary>Запрошенное абсолютное время на этот кадр; null — время не идёт.</summary>
    public double? TargetGameTimeSec(double gameTimeSec, double realDeltaSec)
    {
        if (Paused)
        {
            return null;
        }

        if (UntilEvent)
        {
            return gameTimeSec + UntilEventChunkSec;
        }

        var delta = Math.Clamp(realDeltaSec, 0, 0.25) * EffectiveMultiplier;
        return delta > 0 ? gameTimeSec + delta : null;
    }

    /// <summary>Остановка движка — это пауза и сообщение с причиной, а не молчаливое продолжение.</summary>
    public void Stopped(AdvanceStop reason)
    {
        if (reason == AdvanceStop.ReachedTarget)
        {
            return;
        }

        Paused = true;
        UntilEvent = false;
        StopMessage = reason switch
        {
            AdvanceStop.Order => "Остановка: пришло время приказа.",
            AdvanceStop.Resource => "Остановка: кончился ресурс.",
            AdvanceStop.Detection => "Остановка: обнаружение.",
            AdvanceStop.Launch => "Остановка: пуск ракеты.",
            AdvanceStop.Impact => "Остановка: поражение.",
            AdvanceStop.Alarm => "Остановка: будильник программы.",
            AdvanceStop.Collision => "Остановка: столкновение с телом.",
            _ => "Остановка времени.",
        };
    }

    public void ClearStopMessage() => StopMessage = null;

    private static int IndexOf(double value)
    {
        for (var index = 0; index < Steps.Count; index++)
        {
            if (Math.Abs(Steps[index] - value) < 1e-9)
            {
                return index;
            }
        }

        return 3;
    }
}
