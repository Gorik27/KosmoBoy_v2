using System.Text.Json.Nodes;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Командный слой: приказ со временем дробит шаг, приказ без времени ждёт ближайшей границы,
/// конфликт одного вида решает последний поданный, накопленные приказы исполняются все.
/// Все проверки — через фасад: снимок, поток событий и причина остановки.
/// </summary>
public sealed class OrderTests
{
    private static WorldDefinition KorvetWorld => SandboxScenario.Load("ship-korvet");

    [Fact]
    public void Timed_order_splits_the_step_and_applies_at_its_time()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(100, atGameTimeSec: 600));

        var result = simulation.AdvanceTo(1000);

        Assert.Equal(AdvanceStop.Order, result.Reason);
        Assert.Equal(600, result.ReachedGameTimeSec, 6);
        Assert.Equal(600, simulation.Snapshot().StepBoundaryGameTimeSec, 6);
        Assert.Empty(simulation.Snapshot().PendingOrders);

        var ship = simulation.Snapshot().Ships[0];
        Assert.NotNull(ship.State.Maneuver);
        Assert.Equal(100, ship.State.Maneuver!.DeltaVTargetMS, 6);
    }

    [Fact]
    public void Order_without_time_applies_at_the_next_step_boundary()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.AdvanceTo(5);
        var stepSec = simulation.Snapshot().StepSec;
        Assert.True(stepSec > 0);

        simulation.Submit(ShipOrders.Burn(100));

        var pending = Assert.Single(simulation.Snapshot().PendingOrders);
        Assert.Equal(stepSec, pending.DueGameTimeSec, 6);
        Assert.Null(simulation.Snapshot().Ships[0].State.Maneuver);

        var result = simulation.AdvanceTo(1000);

        Assert.Equal(AdvanceStop.Order, result.Reason);
        Assert.Equal(stepSec, result.ReachedGameTimeSec, 6);
        Assert.NotNull(simulation.Snapshot().Ships[0].State.Maneuver);
    }

    [Fact]
    public void Immediate_order_mid_step_replaces_the_active_maneuver_at_the_boundary()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(100));
        simulation.AdvanceTo(5.05);

        var before = simulation.Snapshot().Ships[0].State.Maneuver;
        Assert.NotNull(before);
        Assert.Equal(ManeuverKind.Burn, before!.Kind);

        simulation.Submit(ShipOrders.Attitude(1.0));

        // Новый приказ снимает старый маневр сразу, но собственный маневр планирует
        // только на ближайшей границе шага.
        var afterSubmit = simulation.Snapshot();
        Assert.Null(afterSubmit.Ships[0].State.Maneuver);
        var pending = Assert.Single(afterSubmit.PendingOrders);
        Assert.Equal(OrderKind.Attitude, pending.Kind);
        Assert.Contains(simulation.DrainEvents(), item => item.Kind == SimEventKind.OrderReplaced);

        var result = simulation.AdvanceTo(pending.DueGameTimeSec + 100);

        Assert.Equal(AdvanceStop.Order, result.Reason);
        Assert.Equal(pending.DueGameTimeSec, result.ReachedGameTimeSec, 6);
        Assert.Equal(ManeuverKind.Attitude, simulation.Snapshot().Ships[0].State.Maneuver!.Kind);
    }

    [Fact]
    public void Conflict_of_one_kind_is_resolved_by_the_last_submitted()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Burn(200, atGameTimeSec: 600));
        simulation.Submit(ShipOrders.Burn(50, atGameTimeSec: 600));

        Assert.Single(simulation.Snapshot().PendingOrders);
        var replaced = Assert.Single(simulation.DrainEvents(), item => item.Kind == SimEventKind.OrderReplaced);
        Assert.Equal(OrderKind.Burn, replaced.OrderKind);

        var result = simulation.AdvanceTo(700);

        Assert.Equal(AdvanceStop.Order, result.Reason);
        Assert.Equal(600, result.ReachedGameTimeSec, 6);
        Assert.Equal(50, simulation.Snapshot().Ships[0].State.Maneuver!.DeltaVTargetMS, 6);
    }

    [Fact]
    public void Attitude_order_replaces_a_pending_burn()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Burn(200, atGameTimeSec: 600));
        simulation.Submit(ShipOrders.Attitude(1.0, atGameTimeSec: 600));

        Assert.Single(simulation.Snapshot().PendingOrders);
        Assert.Contains(simulation.DrainEvents(), item => item.Kind == SimEventKind.OrderReplaced);

        SandboxScenario.AdvanceThrough(simulation, 620);

        var maneuver = simulation.Snapshot().Ships[0].State.Maneuver;
        Assert.NotNull(maneuver);
        Assert.Equal(ManeuverKind.Attitude, maneuver!.Kind);
    }

    [Fact]
    public void Accumulating_orders_all_execute()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Jettison(0, atGameTimeSec: 600));
        simulation.Submit(ShipOrders.Jettison(1, atGameTimeSec: 600));

        Assert.Equal(2, simulation.Snapshot().PendingOrders.Count);

        var result = simulation.AdvanceTo(700);

        Assert.Equal(AdvanceStop.Order, result.Reason);
        Assert.Equal(600, result.ReachedGameTimeSec, 6);

        var ship = simulation.Snapshot().Ships[0];
        Assert.True(ship.Tanks[0].Jettisoned);
        Assert.True(ship.Tanks[1].Jettisoned);
        Assert.Equal(85_600, ship.Performance.WetMassKg, 3); // +1500 кг гиродина ГД-15, тикет 69
        Assert.DoesNotContain(simulation.DrainEvents(), item => item.Kind == SimEventKind.OrderReplaced);
    }

    [Fact]
    public void Invalid_order_arguments_are_rejected_and_world_stays()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(new Order
        {
            Kind = OrderKind.Burn,
            Side = ShipOrders.Player,
            Arguments = new JsonObject { ["preset"] = "prograde" },
        });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("delta_v_m_s", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
        Assert.Empty(simulation.Snapshot().PendingOrders);
    }

    [Fact]
    public void Order_with_two_directions_is_rejected()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(new Order
        {
            Kind = OrderKind.Burn,
            Side = ShipOrders.Player,
            Arguments = new JsonObject
            {
                ["delta_v_m_s"] = 100,
                ["direction_rad"] = 1.0,
                ["preset"] = "prograde",
            },
        });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("ровно одно", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
    }

    [Fact]
    public void Tank_order_must_be_a_permutation()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.TankOrder(new[] { 0, 0, 1 }));

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("повторяется", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
        Assert.Empty(simulation.Snapshot().PendingOrders);
    }

    [Fact]
    public void Refuel_restores_fuel_and_delta_v_after_a_burn()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var initial = Assert.Single(simulation.Snapshot().Ships);

        simulation.Submit(ShipOrders.Burn(100));
        // Сначала разворот корпуса (тяга нулевая), потом прожиг: отводим час с запасом.
        for (var step = 0; step < 6; step++)
        {
            simulation.AdvanceTo(simulation.GameTimeSec + 600);
        }

        var afterBurn = Assert.Single(simulation.Snapshot().Ships);
        Assert.Equal(0, afterBurn.Performance.CurrentThrustN, 3);
        Assert.Equal(ManeuverPhase.Completed, afterBurn.State.Maneuver!.Phase);
        Assert.True(
            afterBurn.Performance.MainPropellantKg < initial.Performance.MainPropellantKg,
            $"fuel after burn: {afterBurn.Performance.MainPropellantKg} vs {initial.Performance.MainPropellantKg}, thrust={afterBurn.Performance.CurrentThrustN}, maneuver={afterBurn.State.Maneuver != null}");
        Assert.True(afterBurn.Performance.DeltaVWithoutJettisonMS < initial.Performance.DeltaVWithoutJettisonMS);

        simulation.DrainEvents();
        simulation.Submit(ShipOrders.Refuel());
        var pending = Assert.Single(simulation.Snapshot().PendingOrders);
        Assert.Equal(OrderKind.Refuel, pending.Kind);
        var result = simulation.AdvanceTo(pending.DueGameTimeSec + 1);

        Assert.Equal(AdvanceStop.Order, result.Reason);
        Assert.Equal(pending.DueGameTimeSec, result.ReachedGameTimeSec, 6);

        var refueled = Assert.Single(simulation.Snapshot().Ships);
        Assert.Equal(initial.Performance.MainPropellantKg, refueled.Performance.MainPropellantKg, 3);
        Assert.Equal(initial.Performance.DeltaVWithoutJettisonMS, refueled.Performance.DeltaVWithoutJettisonMS, 2);

        var applied = Assert.Single(simulation.DrainEvents(), item => item.Kind == SimEventKind.OrderApplied);
        Assert.Equal(OrderKind.Refuel, applied.OrderKind);
        Assert.Contains("Баки пополнены", applied.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Refuel_with_an_extra_argument_is_rejected()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(new Order
        {
            Kind = OrderKind.Refuel,
            Side = ShipOrders.Player,
            Arguments = new JsonObject { ["fuel"] = 1 },
        });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("fuel", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
        Assert.Empty(simulation.Snapshot().PendingOrders);
    }

    [Fact]
    public void Unsupported_order_kind_on_a_ship_is_rejected()
    {
        var simulation = Simulation.Create(KorvetWorld, SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(new Order { Kind = OrderKind.Launch, Side = ShipOrders.Player });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("не поддерживается", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
    }

    [Fact]
    public void Order_on_a_scenario_without_a_ship_is_rejected()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("orbit-earth-low"), SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Burn(100));

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("нет корабля", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
    }
}
