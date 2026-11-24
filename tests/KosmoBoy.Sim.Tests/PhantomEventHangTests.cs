using KosmoBoy.Sim;
using Xunit;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Регрессия тикета 75: фантомное событие отсечки на границе шага. Хвост Δv после отсечки
/// (сетка последнего участка 1e-3 с, тикет 74) даёт время отсечки ~1.24e-9 с, которое на
/// t ≈ 3.2e7 с (ULP double 3.7e-9 с) округляется обратно в границу шага: событие нельзя
/// коммитить, а пересчёт возвращает его же — внешний цикл <c>AdvanceToTarget</c> крутится
/// без прогресса. Предохранитель в <c>NextInternalEventTime</c> возвращает +∞ для события
/// в допуске от границы; маневр доводит штатная ветка границы через завершение прожига.
/// Стенд тикета 74: ship-korvet, отложенный прожиг 2000 м/с prograde на 32 000 000 с.
/// </summary>
public class PhantomEventHangTests
{
    [Fact]
    public void DelayedBurn_PhantomCutoffEventAtStepBoundary_ManeuverCompletes()
    {
        var world = SandboxScenario.Load("ship-korvet");
        var simulation = Simulation.Create(world, SandboxScenario.Seed);

        simulation.Submit(ShipOrders.Burn(2000, atGameTimeSec: 32_000_000, preset: "prograde"));
        SandboxScenario.AdvanceThrough(simulation, 40_000_000);

        // До фикса прогон замерзал на t = 32000747.830894 с (зависание тикета 74).
        Assert.True(
            simulation.GameTimeSec > 32_000_747.83,
            $"Мир не перевалил момент фантомного события: t = {simulation.GameTimeSec:0.000000}");

        var maneuver = simulation.Snapshot().Ships[0].State.Maneuver;
        Assert.Equal(ManeuverPhase.Completed, maneuver?.Phase);
    }
}
