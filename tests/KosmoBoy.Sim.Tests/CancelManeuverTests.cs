using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Приказ <c>cancel_maneuver</c> (тикет 81): обнуляет маневр корабля и отзывает заказанный
/// доворот и прожиг. Подводные камни: скольжение по старой траектории и мёртвый приказ
/// без маневра.
/// </summary>
public sealed class CancelManeuverTests
{
    [Fact]
    public void Cancel_removes_a_pending_timed_burn_and_no_fuel_is_spent()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));
        Assert.True(simulation.HasPlannedOrders(ShipOrders.Player));

        simulation.Submit(ShipOrders.CancelManeuver());
        Assert.False(simulation.HasPlannedOrders(ShipOrders.Player));

        // Прошли момент отменённого прожига: маневра нет, топливо цело.
        SandboxScenario.AdvanceThrough(simulation, 1_200);
        var state = Assert.Single(
            simulation.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State;
        Assert.Null(state.Maneuver);
        var freeFlight = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(freeFlight, 1_200);
        var expectedFillKg = Assert.Single(freeFlight.Snapshot().Ships).State.Tanks.Sum(tank => tank.FillKg);
        Assert.Equal(expectedFillKg, state.Tanks.Sum(tank => tank.FillKg), 6);
    }

    [Fact]
    public void Cancel_mid_turn_stops_the_turn_and_the_ship_coasts()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 1_500));
        SandboxScenario.AdvanceThrough(simulation, 1_300);
        var state = Assert.Single(
            simulation.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State;
        // До прожига маневр жив: Waiting или Turning — зависит от начального доворота.
        Assert.True(state.Maneuver is { Phase: ManeuverPhase.Waiting or ManeuverPhase.Turning },
            "Ожидался запланированный маневр до момента прожига.");

        simulation.Submit(ShipOrders.CancelManeuver());
        SandboxScenario.AdvanceThrough(simulation, 2_000);
        var after = Assert.Single(
            simulation.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State;
        Assert.Null(after.Maneuver);
        var freeFlight = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(freeFlight, 2_000);
        // Отменённый маневр не потратил ни грамма топлива: траектория — свободный полёт.
        Assert.Equal(
            Assert.Single(freeFlight.Snapshot().Ships).State.Tanks.Sum(tank => tank.FillKg),
            after.Tanks.Sum(tank => tank.FillKg), 6);
    }

    [Fact]
    public void Cancel_without_a_maneuver_is_accepted_and_changes_nothing()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.CancelManeuver());
        SandboxScenario.AdvanceThrough(simulation, 100);
        var state = Assert.Single(
            simulation.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State;
        Assert.Null(state.Maneuver);
    }

    [Fact]
    public void Cancel_with_extraneous_arguments_is_rejected()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(new Order
        {
            Kind = OrderKind.CancelManeuver,
            Side = ShipOrders.Player,
            Arguments = new System.Text.Json.Nodes.JsonObject { ["why"] = "test" },
        });

        Assert.Contains(
            simulation.DrainEvents(),
            @event => @event.Kind == SimEventKind.OrderRejected && @event.OrderKind == OrderKind.CancelManeuver);
    }

    [Fact]
    public void Cancel_removes_a_pending_attitude_order_and_the_burn_with_it()
    {
        // Узел подаёт два приказа: attitude, затем burn (замена). Отмена обязана убрать всё.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Attitude(1.2, atGameTimeSec: 400));
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 900));
        Assert.True(simulation.HasPlannedOrders(ShipOrders.Player));

        simulation.Submit(ShipOrders.CancelManeuver());
        Assert.False(simulation.HasPlannedOrders(ShipOrders.Player));
        SandboxScenario.AdvanceThrough(simulation, 1_500);
        Assert.Null(Assert.Single(
            simulation.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State.Maneuver);
    }
}
