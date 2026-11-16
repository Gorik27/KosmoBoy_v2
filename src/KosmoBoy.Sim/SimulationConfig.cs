namespace KosmoBoy.Sim;

/// <summary>
/// Параметры расчёта: конфиг мира и замеров. Значения по умолчанию — из спеки;
/// клиент может их переопределить, но не подменить правило шага состоянием интерфейса.
/// Параметры предрасчёта не входят в состояние мира: прогноз считается заново и на бой не влияет.
/// </summary>
public sealed record SimulationConfig
{
    /// <summary>
    /// Значения по умолчанию: κ = 0,02, предел шага 6 ч, бюджет ускорения 10⁻⁸ м/с²,
    /// точность события 0,1 с (с запасом к 1 с из спеки), предел предрасчёта 10 000 шагов,
    /// нижняя граница шага 1 мс и квант автопилота 0,1 с.
    /// </summary>
    public static SimulationConfig Default { get; } = new();

    /// <summary>
    /// κ — доля локального динамического времени: шаг равен κ, делённому на наибольшую
    /// угловую скорость круговой орбиты у ближайшего тела.
    /// </summary>
    public double Kappa { get; init; } = 0.02;

    /// <summary>Глобальный предел шага, с; по умолчанию 6 ч.</summary>
    public double MaxStepSec { get; init; } = 21600;

    /// <summary>Бюджет ускорения ε_a, м/с²: за ним вклад тела гасится.</summary>
    public double AccelerationBudgetMPerS2 { get; init; } = 1e-8;

    /// <summary>
    /// Точность события, с: деление пополам останавливается, когда границы корня сблизились
    /// до этой величины. По спеке требуется не хуже 1 с, поэтому по умолчанию взят запас.
    /// </summary>
    public double EventToleranceSec { get; init; } = 0.1;

    /// <summary>
    /// Предел числа шагов предрасчёта. За ним прогноз обрывается и сообщает, что он обрезан:
    /// горизонт бывает больше, чем игра готова считать за один раз.
    /// </summary>
    public int PredictionMaxStepCount { get; init; } = 10_000;

    /// <summary>
    /// Нижняя граница шага интегрирования, с. Шаг меньше неё не дробится: она же задаёт
    /// минимальный импульс отсечки по Δv и минимальную длительность последнего прожига.
    /// </summary>
    public double MinimumStepSec { get; init; } = 1e-3;

    /// <summary>
    /// Квант автопилота разворота, с: пока корпус доворачивается, шаг мира не больше этой величины.
    /// Иначе за шаг в часы автопилот прокрутил бы корпус много раз.
    /// </summary>
    public double AttitudeQuantumSec { get; init; } = 0.1;

    /// <summary>
    /// Квант сенсоров в ближнем бою, с; на дистанции он растёт до <c>R/(10c)</c> (тикет 05).
    /// Пока есть на что смотреть, шаг мира не больше этого кванта.
    /// </summary>
    public double SensorQuantumSec { get; init; } = 0.25;

    /// <summary>
    /// Порог обнаружения в единицах порога канала: канал видит цель при отношении сигнал/порог
    /// не ниже этого числа (тикет 05, «обнаружение при 10»). Гистерезис потери при 5 —
    /// тикет 21. Дальность обнаружения из формулы канала отсчитывается от этого порога.
    /// </summary>
    public double SensorDetectionRatio { get; init; } = 10;

    /// <summary>
    /// Потолок ускорения времени в перелёте, когда контакта нет. Числа потолков — игровое
    /// ограничение, а не физическое; по спеке перелёт даёт ×10⁵, максимум настраивается до ×10⁶.
    /// </summary>
    public double WarpCeilingTransit { get; init; } = 1e5;

    internal void Validate()
    {
        if (!double.IsFinite(Kappa) || Kappa <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(Kappa), Kappa, "κ (Kappa) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(MaxStepSec) || MaxStepSec <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxStepSec), MaxStepSec, "Предел шага (MaxStepSec) должен быть положительным конечным числом.");
        }

        if (!double.IsFinite(AccelerationBudgetMPerS2) || AccelerationBudgetMPerS2 <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AccelerationBudgetMPerS2),
                AccelerationBudgetMPerS2,
                "Бюджет ускорения (AccelerationBudgetMPerS2) должен быть положительным конечным числом.");
        }

        if (!double.IsFinite(EventToleranceSec) || EventToleranceSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(EventToleranceSec),
                EventToleranceSec,
                "Точность события (EventToleranceSec) должна быть положительным конечным числом.");
        }

        if (PredictionMaxStepCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(PredictionMaxStepCount),
                PredictionMaxStepCount,
                "Предел шагов предрасчёта (PredictionMaxStepCount) должен быть положительным целым числом.");
        }

        if (!double.IsFinite(MinimumStepSec) || MinimumStepSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinimumStepSec),
                MinimumStepSec,
                "Нижняя граница шага (MinimumStepSec) должна быть положительным конечным числом.");
        }

        if (!double.IsFinite(AttitudeQuantumSec) || AttitudeQuantumSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(AttitudeQuantumSec),
                AttitudeQuantumSec,
                "Квант автопилота (AttitudeQuantumSec) должен быть положительным конечным числом.");
        }

        if (!double.IsFinite(WarpCeilingTransit) || WarpCeilingTransit < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(WarpCeilingTransit),
                WarpCeilingTransit,
                "Потолок ускорения в перелёте (WarpCeilingTransit) должен быть конечным числом не меньше 1.");
        }

        if (!double.IsFinite(SensorQuantumSec) || SensorQuantumSec <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SensorQuantumSec),
                SensorQuantumSec,
                "Квант сенсоров (SensorQuantumSec) должен быть положительным конечным числом.");
        }

        if (!double.IsFinite(SensorDetectionRatio) || SensorDetectionRatio <= 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SensorDetectionRatio),
                SensorDetectionRatio,
                "Порог обнаружения (SensorDetectionRatio) должен быть конечным числом больше единицы.");
        }
    }
}
