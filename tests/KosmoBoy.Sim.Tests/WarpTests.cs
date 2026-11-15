using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Потолок ускорения времени и доминирующее тело отдаются фасадом: интерфейс показывает
/// и то и другое с причиной, но сам решает только, насколько далеко просить время вперёд.
/// </summary>
public sealed class WarpTests
{
    [Fact]
    public void Transit_ceiling_is_reported_with_its_reason()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var status = simulation.WarpStatus(ShipOrders.Player);

        Assert.Equal(1e5, status.Ceiling);
        Assert.Equal(WarpCeilingReason.Transit, status.Reason);
        Assert.Contains("перелёт", status.ReasonText, StringComparison.Ordinal);
        Assert.Equal(status.Ceiling, simulation.WarpCeiling(ShipOrders.Player));
    }

    [Fact]
    public void Warp_ceiling_is_configurable()
    {
        var config = new SimulationConfig { WarpCeilingTransit = 50_000 };
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed, config);

        Assert.Equal(50_000, simulation.WarpCeiling(ShipOrders.Player));
    }

    [Fact]
    public void Warp_ceiling_rejects_an_unknown_side()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        Assert.Throws<ArgumentException>(() => simulation.WarpCeiling(new SideId("nobody")));
    }

    [Fact]
    public void Dominant_body_is_the_one_with_the_greatest_gravitational_acceleration()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var ship = Assert.Single(simulation.Snapshot().Ships);

        var nearShip = simulation.DominantBodyAt(ship.State.Motion.PositionM);
        var atStar = simulation.DominantBodyAt(Vec2.Zero);

        Assert.Equal("earth", nearShip.Id);
        Assert.True(nearShip.AccelerationMPerS2 > 0);
        Assert.Equal("sun", atStar.Id);
        Assert.True(atStar.AccelerationMPerS2 > nearShip.AccelerationMPerS2);
    }
}
