using System.Text.Json.Nodes;
using KosmoBoy.Content;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Столкновения кораблей и приманок с телами карты (тикет 66): контакт уничтожает, момент
/// дроблением пополам с точностью 0,1 с, погибший корабль не принимает приказов и не прогнозируется.
/// Тесты говорят только на языке фасада.
/// </summary>
public sealed class CollisionTests
{
    private const double DaySec = 86400;

    /// <summary>
    /// Карта «звезда + камень»: у камня радиус 1,5·10⁶ м — много больше корабля, но меньше
    /// земных масштабов, поэтому столкновение достигается за часы.
    /// </summary>
    private const string RockSystemJson =
        """
        {
          "format_version": 1,
          "id": "rock-system",
          "name": "Звезда и камень",
          "epoch_unix_s": 4102444800,
          "star": {
            "id": "star",
            "name": "Звезда",
            "mass_kg": 1.98847e30,
            "radius_m": 6.957e8
          },
          "bodies": [
            {
              "id": "rock",
              "name": "Камень",
              "mass_kg": 5e20,
              "radius_m": 1.5e6,
              "orbit": {
                "semi_major_axis_m": 1e11,
                "eccentricity": 0,
                "periapsis_longitude_rad": 0,
                "mean_anomaly_rad": 0
              }
            }
          ]
        }
        """;

    private static readonly StarSystemDefinition RockSystem = StarSystemDefinition.Parse(RockSystemJson);

    internal static StarSystemDefinition TestRockSystem => RockSystem;

    private static WorldDefinition WorldWithStart(string startJson)
    {
        var json =
            $$"""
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
                  "start": {{startJson}}
                }
              ]
            }
            """;
        var ships = new Dictionary<string, ShipDefinition>(StringComparer.Ordinal)
        {
            ["korvet"] = ContentFiles.LoadShip(SandboxScenario.FilePath, "korvet"),
        };
        return WorldDefinition.Parse(json).WithSystem(RockSystem).WithShips(ships);
    }

    /// <summary>Корабль на гиперболическом… нет, на эллиптическом BFS курсе: перицентр внутри камня.</summary>
    private static WorldDefinition RockImpactCourse() => WorldWithStart(
        """
        {
          "around": "rock",
          "orbit": {
            "semi_major_axis_m": 3e6,
            "eccentricity": 0.6,
            "periapsis_longitude_rad": 0,
            "mean_anomaly_rad": 3.141592653589793
          }
        }
        """);

    /// <summary>Корабль, уже находящийся внутри камня на старте.</summary>
    private static WorldDefinition RockStartInside() => WorldWithStart(
        """
        {
          "around": "rock",
          "orbit": {
            "semi_major_axis_m": 3e6,
            "eccentricity": 0.6,
            "periapsis_longitude_rad": 0,
            "mean_anomaly_rad": 0
          }
        }
        """);

    private static SimulationConfig FinerStep =>
        new() { Kappa = SimulationConfig.Default.Kappa / 10, MaxStepSec = SimulationConfig.Default.MaxStepSec / 10 };

    private static Simulation FreshRun(WorldDefinition world, SimulationConfig? config = null) =>
        Simulation.Create(world, SandboxScenario.Seed, config ?? SimulationConfig.Default);

    private static double ShipDestroyedTimeSec(Simulation simulation) =>
        simulation.Report().Timeline.Single(@event => @event.Kind == SimEventKind.ShipDestroyed).GameTimeSec;

    [Fact]
    public void Ship_on_impact_course_is_destroyed() // тикет 66, критерий 1
    {
        var simulation = FreshRun(RockImpactCourse());

        // Идём по остановкам: снимок нужен именно в момент столкновения — камень после
        // продолжения прогона уйдёт с точки гибели по своей орбите.
        WorldSnapshot? impactSnapshot = null;
        while (simulation.GameTimeSec < 2 * DaySec)
        {
            var result = simulation.AdvanceTo(2 * DaySec);
            if (result.Reason == AdvanceStop.Collision)
            {
                impactSnapshot = simulation.Snapshot();
            }
        }

        Assert.NotNull(impactSnapshot);
        var snapshot = impactSnapshot!;
        var ship = snapshot.Ships.Single();
        Assert.True(ship.State.Destroyed);
        Assert.Contains(
            "Камень",
            simulation.Report().Timeline.Single(@event => @event.Kind == SimEventKind.ShipDestroyed).Message,
            StringComparison.Ordinal);

        // Точка гибели внутри камня на момент столкновения: объект не пролетел сквозь тело.
        var rock = snapshot.Bodies.Single(body => body.Id == "rock");
        Assert.True(
            ship.State.Motion.PositionM.DistanceTo(rock.PositionM) < rock.RadiusM,
            "Точка гибели корабля должна лежать внутри радиуса тела.");
    }

    private static IReadOnlyList<SimEvent> TimelineOf(Simulation simulation) => simulation.Report().Timeline;

    [Fact]
    public void Impact_time_does_not_depend_on_the_step() // критерий 1: точность момента
    {
        var coarse = FreshRun(RockImpactCourse());
        var fine = FreshRun(RockImpactCourse(), FinerStep);

        SandboxScenario.AdvanceThrough(coarse, 2 * DaySec);
        SandboxScenario.AdvanceThrough(fine, 2 * DaySec);

        var difference = Math.Abs(ShipDestroyedTimeSec(coarse) - ShipDestroyedTimeSec(fine));
        Assert.True(
            difference <= 60,
            $"Момент столкновения разошёлся между шагами: {difference:0.###} с при допуске 60 с.");
    }

    [Fact]
    public void Ship_already_inside_body_is_destroyed_without_advancing() // граница шага
    {
        var simulation = FreshRun(RockStartInside());

        var result = simulation.AdvanceTo(1000);

        Assert.Equal(AdvanceStop.Collision, result.Reason);
        Assert.Equal(0, result.ReachedGameTimeSec, precision: 6);
        Assert.True(simulation.Snapshot().Ships.Single().State.Destroyed);
    }

    [Fact]
    public void Order_to_destroyed_ship_is_rejected() // критерий 3
    {
        var simulation = FreshRun(RockImpactCourse());
        SandboxScenario.AdvanceThrough(simulation, 2 * DaySec);
        Assert.True(simulation.Snapshot().Ships.Single().State.Destroyed);

        simulation.Submit(ShipOrders.Burn(100));

        var rejected = Assert.Single(
            simulation.Report().Timeline,
            @event => @event.Kind == SimEventKind.OrderRejected && @event.OrderKind == OrderKind.Burn);
        Assert.Contains("уничтожен", rejected.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Destroyed_ship_forecast_is_rejected() // критерий 4
    {
        var simulation = FreshRun(RockImpactCourse());
        SandboxScenario.AdvanceThrough(simulation, 2 * DaySec);

        var exception = Assert.Throws<InvalidOperationException>(
            () => simulation.PredictShip(ShipOrders.Player, horizonSec: 3600));
        Assert.Contains("destroyed", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Decoy_hitting_the_body_is_destroyed() // критерий 2
    {
        // Сначала прогон без приманки: узнаём момент гибели корабля.
        var reference = FreshRun(RockImpactCourse());
        SandboxScenario.AdvanceThrough(reference, 2 * DaySec);
        var impactTimeSec = ShipDestroyedTimeSec(reference);

        // Второй прогон: приманка отстреливается за 15 с до гибели корабля и входит в камень
        // рядом с ним — раньше или позже корабля, но внутри 20-секундного срока жизни.
        var simulation = FreshRun(RockImpactCourse());
        simulation.Submit(ShipOrders.Decoys(atGameTimeSec: impactTimeSec - 15));
        SandboxScenario.AdvanceThrough(simulation, 2 * DaySec);

        var timeline = simulation.Report().Timeline;
        Assert.Single(timeline, @event => @event.Kind == SimEventKind.ShipDestroyed);
        var decoyDestroyed = Assert.Single(timeline, @event => @event.Kind == SimEventKind.DecoyDestroyed);
        Assert.Contains("Камень", decoyDestroyed.Message, StringComparison.Ordinal);
        Assert.Empty(simulation.Snapshot().Decoys);
    }

    [Fact]
    public void Interruptions_do_not_change_the_collision() // критерий 5: детерминизм
    {
        var direct = FreshRun(RockImpactCourse());
        SandboxScenario.AdvanceThrough(direct, 2 * DaySec);

        var interrupted = FreshRun(RockImpactCourse());
        foreach (var stop in new[] { 1000.0, 40000.0, 88500.0 })
        {
            interrupted.AdvanceTo(stop);
        }

        SandboxScenario.AdvanceThrough(interrupted, 2 * DaySec);

        Assert.Equal(direct.Snapshot().StateHash, interrupted.Snapshot().StateHash);
        Assert.Equal(ShipDestroyedTimeSec(direct), ShipDestroyedTimeSec(interrupted), precision: 6);
    }
}
