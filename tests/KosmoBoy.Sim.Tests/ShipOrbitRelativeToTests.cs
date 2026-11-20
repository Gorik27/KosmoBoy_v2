using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Орбита корабля относительно произвольного тела карты (тикет 44): планетный уровень
/// подбирает масштаб по орбите относительно якоря, а не только относительно доминирующего тела.
/// Метод читающий: мир, время и хеш не меняются.
/// </summary>
public sealed class ShipOrbitRelativeToTests
{
    [Fact]
    public void Relative_to_sun_matches_solar_orbit_from_snapshot()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(simulation, 600);
        var ship = simulation.Observe(new SideId("player")).OwnShip
            ?? throw new InvalidOperationException("В сценарии ship-korvet нет своего корабля.");

        var relative = simulation.ShipOrbitRelativeTo(new SideId("player"), "sun");

        Assert.Equal(ship.SolarOrbit, relative);
    }

    [Fact]
    public void Relative_to_planet_names_that_body()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(simulation, 600);

        var relative = simulation.ShipOrbitRelativeTo(new SideId("player"), "earth");

        Assert.Equal("earth", relative.BodyId);
    }

    [Fact]
    public void Relative_orbit_is_reading_only()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(simulation, 600);
        var timeBefore = simulation.GameTimeSec;
        var hashBefore = simulation.Snapshot().StateHash;

        simulation.ShipOrbitRelativeTo(new SideId("player"), "earth");

        Assert.Equal(timeBefore, simulation.GameTimeSec);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
    }

    [Fact]
    public void Unknown_body_id_throws()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        Assert.Throws<ArgumentException>(
            () => simulation.ShipOrbitRelativeTo(new SideId("player"), "no-such-body"));
    }
}
