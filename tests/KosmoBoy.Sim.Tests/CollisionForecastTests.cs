using KosmoBoy.Content;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Прогноз до точки столкновения (тикет 67): линия доводится до радиуса тела и не строится
/// дальше, событие body_impact фиксирует тело; HasPlannedOrders погибшего корабля не бросает.
/// Повторно используется карта «звезда + камень» из CollisionTests.
/// </summary>
public sealed class CollisionForecastTests
{
    private const double DaySec = 86400;

    private const double RockRadiusM = 1.5e6;

    private static WorldDefinition RockImpactCourse()
    {
        var json =
            """
            {
              "format_version": 2,
              "id": "collision-course",
              "name": "Курс столкновения",
              "system": "rock-system",
              "sides": [
                {
                  "id": "player",
                  "name": "Игрок",
                  "ship": "korvet",
                  "start": {
                    "around": "rock",
                    "orbit": {
                      "semi_major_axis_m": 3e6,
                      "eccentricity": 0.6,
                      "periapsis_longitude_rad": 0,
                      "mean_anomaly_rad": 3.141592653589793
                    }
                  }
                }
              ]
            }
            """;
        var ships = new Dictionary<string, ShipDefinition>(StringComparer.Ordinal)
        {
            ["korvet"] = ContentFiles.LoadShip(SandboxScenario.FilePath, "korvet"),
        };
        return WorldDefinition.Parse(json)
            .WithSystem(CollisionTests.TestRockSystem)
            .WithShips(ships);
    }

    private static readonly IEphemeris RockEphemeris = CollisionTests.TestRockSystem.CreateEphemeris();

    private static double RockDistanceAt(ShipPredictionNode node) =>
        node.State.Motion.PositionM.DistanceTo(RockEphemeris.StateAt(0, node.GameTimeSec).PositionM);

    [Fact]
    public void Planned_forecast_stops_at_the_impact() // критерий 2
    {
        var simulation = Simulation.Create(
            RockImpactCourse(),
            SandboxScenario.Seed,
            SimulationConfig.Default);

        var prediction = simulation.PredictShip(ShipOrders.Player, 2 * DaySec);

        Assert.Equal(PredictionStop.BodyImpact, prediction.Stop);
        var impact = Assert.Single(
            prediction.Events,
            @event => @event.Kind == PredictedEventKind.BodyImpact);
        Assert.Equal("rock", impact.BodyId);
        Assert.Equal("Камень", impact.BodyName);
        Assert.Equal(impact.GameTimeSec, prediction.Nodes[^1].GameTimeSec, 6);

        // Последний узел — на радиусе камня: вошёл внутрь, но не пролетел сквозь на полный шаг.
        var lastDistance = RockDistanceAt(prediction.Nodes[^1]);
        Assert.InRange(lastDistance, RockRadiusM - 1_000, RockRadiusM);

        // Предпоследний узел ещё снаружи: линия действительно обрывается о тело.
        Assert.True(
            RockDistanceAt(prediction.Nodes[^2]) > RockRadiusM,
            $"Предпоследний узел внутри тела: {RockDistanceAt(prediction.Nodes[^2]):0} м.");
    }

    [Fact]
    public void Ballistic_forecast_stops_at_the_impact() // критерий 2
    {
        var simulation = Simulation.Create(
            RockImpactCourse(),
            SandboxScenario.Seed,
            SimulationConfig.Default);

        var prediction = simulation.PredictShipBallistic(ShipOrders.Player, 2 * DaySec);

        Assert.Equal(PredictionStop.BodyImpact, prediction.Stop);
        Assert.Single(prediction.Events, @event => @event.Kind == PredictedEventKind.BodyImpact);
        Assert.InRange(RockDistanceAt(prediction.Nodes[^1]), RockRadiusM - 1_000, RockRadiusM);
    }

    [Fact]
    public void Impact_survives_sliding_and_does_not_resume() // продление за столкновение
    {
        var simulation = Simulation.Create(
            RockImpactCourse(),
            SandboxScenario.Seed,
            SimulationConfig.Default);
        var first = simulation.PredictShip(ShipOrders.Player, 2 * DaySec);
        Assert.Equal(PredictionStop.BodyImpact, first.Stop);

        simulation.AdvanceTo(600);
        var second = simulation.PredictShip(ShipOrders.Player, 2 * DaySec);

        Assert.Equal(PredictionStop.BodyImpact, second.Stop);
        Assert.Equal(first.Nodes[^1].GameTimeSec, second.Nodes[^1].GameTimeSec, 6);
        Assert.Equal(first.Nodes.Count, second.Nodes.Count);
        Assert.Single(second.Events, @event => @event.Kind == PredictedEventKind.BodyImpact);
    }

    [Fact]
    public void Has_planned_orders_of_destroyed_ship_is_false() // критерий 3
    {
        var simulation = Simulation.Create(
            RockImpactCourse(),
            SandboxScenario.Seed,
            SimulationConfig.Default);
        SandboxScenario.AdvanceThrough(simulation, 2 * DaySec);
        Assert.True(simulation.Snapshot().Ships.Single().State.Destroyed);

        Assert.False(simulation.HasPlannedOrders(ShipOrders.Player));
    }

    [Fact]
    public void Snapshot_carries_destroying_body_id() // критерий 4
    {
        var simulation = Simulation.Create(
            RockImpactCourse(),
            SandboxScenario.Seed,
            SimulationConfig.Default);
        SandboxScenario.AdvanceThrough(simulation, 2 * DaySec);

        Assert.Equal("rock", simulation.Snapshot().Ships.Single().State.DestroyedByBodyId);
    }
}
