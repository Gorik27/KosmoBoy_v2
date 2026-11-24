using KosmoBoy.Sim;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Датчик числа внутренних шагов AdvanceTo (тикет 72, диагностическое логирование):
/// счётчик отражает проделанную работу, на расчёт и траектории не влияет.
/// </summary>
public sealed class AdvanceStepCountTests
{
    [Fact]
    public void Advance_counts_internal_steps_and_resets_per_call()
    {
        // Низкая орбита: шаг мелкий, продвижение на 600 с обязательно дробится на шаги.
        // (sandbox-default шагает крупными шагами и 600 с покрывает одним шагом — шаг 0.)
        var simulation = Simulation.Create(SandboxScenario.Load("orbit-earth-low"), SandboxScenario.Seed);

        // Прогон до времени идёт серией вызовов (остановки на событиях); шаги должны
        // считаться суммарно, а последний вызов может дорисовывать нулём шагов.
        var results = SandboxScenario.AdvanceWithStops(simulation, untilSec: 600);
        Assert.True(
            results.Sum(result => result.StepCount) > 0,
            $"прогон обязан сделать хотя бы один шаг интегрирования; вызовов: {results.Count}, "
            + $"шаги: {string.Join(", ", results.Select(result => result.StepCount))}, "
            + $"причины: {string.Join(", ", results.Select(result => result.Reason.ToString()))}");

        // Вызов на уже достигнутом времени не шагает: счётчик обнуляется на каждом вызове.
        var idle = simulation.AdvanceTo(simulation.GameTimeSec);
        Assert.Equal(0, idle.StepCount);
        Assert.Equal(AdvanceStop.ReachedTarget, idle.Reason);

        // Дальнейшее продвижение снова шагает.
        var more = SandboxScenario.AdvanceWithStops(simulation, untilSec: 1_200);
        Assert.True(more.Sum(result => result.StepCount) > 0);
    }
}
