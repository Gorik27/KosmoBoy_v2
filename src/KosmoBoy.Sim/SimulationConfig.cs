namespace KosmoBoy.Sim;

/// <summary>
/// Параметры расчёта: конфиг мира и замеров. Значения по умолчанию — из спеки;
/// клиент может их переопределить, но не подменить правило шага состоянием интерфейса.
/// </summary>
public sealed record SimulationConfig
{
    /// <summary>Значения по умолчанию: κ = 0,02, предел шага 6 ч, бюджет ускорения 10⁻⁸ м/с².</summary>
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
    }
}
