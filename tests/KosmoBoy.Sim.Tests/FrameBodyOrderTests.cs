using System.Text.Json.Nodes;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Тело отсчёта пресета — необязательный аргумент frame_body_id приказов прожига и доворота
/// (тикет 137): живое направление «по/против хода» отсчитывается от заданного тела, приказ
/// без тела — от доминирующего, как раньше. Тело отсчёта узла — тело рамки баллистической
/// линии: операция «решить план узла» берёт идентификатор с линии, а подача плана
/// фиксирует его в обоих приказах. Манёвр без тела хешируется как раньше.
/// </summary>
public sealed class FrameBodyOrderTests
{
    private const double OrbitRadiusM = 4e8; // дальше границы доминирования Земли (d·√(μ_пл/μ_★) ≈ 2.6e8 м)
    private const double HorizonSec = 400_000;
    private const double NodeTime = 100_000;

    private static (Simulation Simulation, SideId Player, ShipPrediction Ballistic) Fixture(string? frameBodyId)
    {
        var scenario = SensorScenarios.TwoShips(
            "frame-body-order",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: OrbitRadiusM,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);
        var player = ShipOrders.Player;
        return (simulation, player, simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: frameBodyId));
    }

    private static ShipSnapshot ShipOf(Simulation simulation, SideId side) =>
        simulation.Snapshot().Ships.Single(ship => ship.State.Side == side);

    private static double Norm2Pi(double angleRad)
    {
        var normalized = angleRad % (2 * Math.PI);
        return normalized < 0 ? normalized + 2 * Math.PI : normalized;
    }

    private static void AssertAngleClose(double actualRad, double expectedRad) =>
        Assert.True(
            Math.Abs(Norm2Pi(actualRad - expectedRad)) < 1e-9,
            $"угол {actualRad} не совпал с ожидаемым {expectedRad}");

    private static void SubmitRetrograde(Simulation simulation, SideId side, string? frameBodyId)
    {
        var arguments = new JsonObject
        {
            ["delta_v_m_s"] = 100.0,
            ["preset"] = "retrograde",
        };
        if (frameBodyId is not null)
        {
            arguments["frame_body_id"] = frameBodyId;
        }

        simulation.Submit(new Order { Kind = OrderKind.Burn, Side = side, Arguments = arguments });
        Assert.DoesNotContain(simulation.DrainEvents(), item => item.Kind == SimEventKind.OrderRejected);
    }

    // ==== Направление пресета ====

    [Fact]
    public void Retrograde_with_frame_body_aims_against_that_body_velocity()
    {
        var (simulation, player, _) = Fixture("earth");
        var ship = ShipOf(simulation, player).State.Motion;
        Assert.Equal("sun", ShipOf(simulation, player).DominantBodyId); // вне границы доминирования Земли
        var earth = simulation.BodyStateAtTime("earth", simulation.GameTimeSec)
            ?? throw new InvalidOperationException("Body 'earth' is missing.");

        SubmitRetrograde(simulation, player, "earth");

        var maneuver = ShipOf(simulation, player).State.Maneuver!;
        var relativeVelocity = ship.VelocityMS - earth.VelocityMS;
        AssertAngleClose(maneuver.DirectionRad, Math.Atan2(relativeVelocity.Y, relativeVelocity.X) + Math.PI);
    }

    [Fact]
    public void Retrograde_without_frame_body_aims_against_dominant_body_velocity()
    {
        var (simulation, player, _) = Fixture(null);
        var ship = ShipOf(simulation, player).State.Motion;
        Assert.Equal("sun", ShipOf(simulation, player).DominantBodyId);

        SubmitRetrograde(simulation, player, null);

        var maneuver = ShipOf(simulation, player).State.Maneuver!;
        // Звезда покоится в начале координат: доминирующее тело здесь — звезда.
        AssertAngleClose(maneuver.DirectionRad, Math.Atan2(ship.VelocityMS.Y, ship.VelocityMS.X) + Math.PI);
    }

    [Fact]
    public void Frame_body_changes_the_burn_direction_of_the_same_order()
    {
        var (withBody, player, _) = Fixture("earth");
        SubmitRetrograde(withBody, player, "earth");
        var (withoutBody, _, _) = Fixture(null);
        SubmitRetrograde(withoutBody, player, null);

        var withDirection = ShipOf(withBody, player).State.Maneuver!.DirectionRad;
        var withoutDirection = ShipOf(withoutBody, player).State.Maneuver!.DirectionRad;
        Assert.NotEqual(Norm2Pi(withDirection), Norm2Pi(withoutDirection), 6);
    }

    // ==== Мир и прогноз ====

    [Fact]
    public void Frame_body_changes_both_world_and_forecast()
    {
        // Обе машины — мир (Simulation.BurnGuidanceFor) и прогноз (ShipForecastBuilder.LiveGuidance) —
        // берут тело из манёвра: с заданным телом и мир, и прогноз расходятся с теми же без тела.
        // Совпадение тел мира и прогноза обеспечено общим швом BurnGuidance.Resolve (не меняется).
        var (withBody, player, _) = Fixture("earth");
        SubmitRetrograde(withBody, player, "earth");
        var withWorld = withBody.AdvanceTo(withBody.GameTimeSec + 3600).ReachedGameTimeSec;
        var withForecast = withBody.PredictShip(player, HorizonSec);

        var (withoutBody, _, _) = Fixture(null);
        SubmitRetrograde(withoutBody, player, null);
        withoutBody.AdvanceTo(withoutBody.GameTimeSec + 3600);
        var withoutForecast = withoutBody.PredictShip(player, HorizonSec);

        // Мир: состояние после прожига различается.
        var withShip = ShipOf(withBody, player).State.Motion;
        var withoutShip = ShipOf(withoutBody, player).State.Motion;
        Assert.True((withShip.VelocityMS - withoutShip.VelocityMS).LengthSquared > 1e-6);
        // Прогноз: линия планового прогноза тоже различается — прогноз видел тело отсчёта.
        var withFinal = withForecast.Nodes[^1];
        var withoutFinal = withoutForecast.Nodes[^1];
        Assert.True(
            (withFinal.State.Motion.VelocityMS - withoutFinal.State.Motion.VelocityMS).LengthSquared > 1e-6);
    }

    // ==== Тело отсчёта узла — с линии ====

    [Fact]
    public void Node_plan_takes_frame_body_from_the_ballistic_line()
    {
        var (simulation, player, ballistic) = Fixture("earth");
        Assert.Equal("sun", ShipOf(simulation, player).DominantBodyId);

        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, NodeTime, dvAlongMS: 100, dvPerpMS: 0)!;

        // Тело рамки линии, а не доминирующее тело в точке узла.
        Assert.Equal("earth", solution.Frame.BodyId);
    }

    [Fact]
    public void Node_plan_with_star_line_uses_the_star()
    {
        var (simulation, player, ballistic) = Fixture("sun");
        var solution = simulation.ResolveNodePlan(
            player, ballistic, simulation.GameTimeSec, NodeTime, dvAlongMS: 100, dvPerpMS: 0)!;

        Assert.Equal("sun", solution.Frame.BodyId);
    }

    [Fact]
    public void Node_plan_with_unknown_line_body_falls_back_to_dominant()
    {
        // Линию с неизвестным телом рамки через фасад не получить (Require отвергает);
        // запасной путь операции — защита ядра: подменяем идентификатор на линии.
        var (simulation, player, ballistic) = Fixture("earth");
        var unknown = ballistic with { FrameBodyId = "not-a-body" };
        var solution = simulation.ResolveNodePlan(
            player, unknown, simulation.GameTimeSec, NodeTime, dvAlongMS: 100, dvPerpMS: 0)!;

        Assert.Equal(ShipOf(simulation, player).DominantBodyId, solution.Frame.BodyId);
    }

    [Fact]
    public void Submit_node_plan_fixes_frame_body_id_in_both_orders()
    {
        var (simulation, player, ballistic) = Fixture("earth");
        var now = simulation.GameTimeSec;
        var solution = simulation.ResolveNodePlan(
            player, ballistic, now, NodeTime, dvAlongMS: -100, dvPerpMS: 0)!;

        var submitted = simulation.SubmitNodePlan(player, solution, now);

        Assert.Equal(2, submitted.Count);
        Assert.Equal("earth", (string?)submitted[0].Arguments!["frame_body_id"]);
        Assert.Equal("earth", (string?)submitted[1].Arguments!["frame_body_id"]);
    }

    [Fact]
    public void Submit_node_plan_with_explicit_frame_body_fixes_it_in_both_orders()
    {
        // Тело отсчёта узла задаёт окно (тикет 141): план решён с телом Солнце, хотя
        // тело рамки линии — Земля; в приказах уходит тело узла.
        var (simulation, player, ballistic) = Fixture("earth");
        var now = simulation.GameTimeSec;
        var solution = simulation.ResolveNodePlan(
            player, ballistic, now, NodeTime, dvAlongMS: -100, dvPerpMS: 0, frameBodyId: "sun")!;

        var submitted = simulation.SubmitNodePlan(player, solution, now);

        Assert.Equal(2, submitted.Count);
        Assert.Equal("sun", (string?)submitted[0].Arguments!["frame_body_id"]);
        Assert.Equal("sun", (string?)submitted[1].Arguments!["frame_body_id"]);
    }

    // ==== Разбор приказов ====

    [Fact]
    public void Unknown_frame_body_id_is_rejected_as_argument_error()
    {
        var (simulation, player, _) = Fixture("earth");
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(new Order
        {
            Kind = OrderKind.Burn,
            Side = player,
            Arguments = new JsonObject
            {
                ["delta_v_m_s"] = 100.0,
                ["preset"] = "prograde",
                ["frame_body_id"] = "no-such-body",
            },
        });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("frame_body_id", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
    }

    [Fact]
    public void Frame_body_id_must_be_a_string()
    {
        var (simulation, player, _) = Fixture("earth");
        simulation.DrainEvents();

        simulation.Submit(new Order
        {
            Kind = OrderKind.Attitude,
            Side = player,
            Arguments = new JsonObject { ["direction_rad"] = 1.0, ["frame_body_id"] = 42 },
        });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("строкой", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Frame_body_id_combines_with_preset_and_with_direction_rad()
    {
        var (simulation, player, _) = Fixture("earth");
        simulation.DrainEvents();

        simulation.Submit(new Order
        {
            Kind = OrderKind.Burn,
            Side = player,
            Arguments = new JsonObject { ["delta_v_m_s"] = 100.0, ["preset"] = "retrograde", ["frame_body_id"] = "earth" },
        });

        Assert.DoesNotContain(
            simulation.DrainEvents(), item => item.Kind == SimEventKind.OrderRejected);
        var burn = ShipOf(simulation, player).State.Maneuver!;
        Assert.Equal("earth", burn.FrameBodyId);
        Assert.Equal(DirectionPreset.Retrograde, burn.Preset);
    }

    // ==== Хеш состояния ====

    [Fact]
    public void Maneuver_without_body_is_hashed_as_before_and_body_changes_the_hash()
    {
        var (withoutBody, player, _) = Fixture(null);
        SubmitRetrograde(withoutBody, player, null);
        var (replayed, _, _) = Fixture(null);
        SubmitRetrograde(replayed, player, null);
        var (withBody, _, _) = Fixture("earth");
        SubmitRetrograde(withBody, player, "earth");

        // Манёвр без тела: прежний хеш — повтор записи боя без аргумента совпадает.
        Assert.Equal(withoutBody.Snapshot().StateHash, replayed.Snapshot().StateHash);
        // Заданное тело попадает в каноническую форму: хеш меняется.
        Assert.NotEqual(withoutBody.Snapshot().StateHash, withBody.Snapshot().StateHash);
    }

    // ==== Граница доминирования ====

    /// <summary>Карта «звезда + планета земной массы» для проверки границы доминирования:
    /// граница <c>d·√(μ_пл/μ_★)</c> на орбите 1 а.е. — около 1.74e8 м.</summary>
    private const string BoundarySystemJson =
        """
        {
          "format_version": 1,
          "id": "frame-boundary",
          "name": "Звезда и планета",
          "epoch_unix_s": 4102444800,
          "star": {
            "id": "sun",
            "name": "Звезда",
            "mass_kg": 1.98847e30,
            "radius_m": 6.957e8
          },
          "bodies": [
            {
              "id": "rock",
              "name": "Планета",
              "mass_kg": 5.97e24,
              "radius_m": 6.371e6,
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

    [Fact]
    public void Frame_body_keeps_guidance_body_across_dominance_boundary()
    {
        // С телом отсчёта тело наведения одно по обе стороны границы доминирования
        // (прожиг направление не меняет); без тела — доминирующее, то есть меняет
        // (характеризация прежнего правила).
        var system = StarSystemDefinition.Parse(BoundarySystemJson);
        var catalog = new BodyCatalog(system, system.CreateEphemeris(), 0);
        var planet = catalog.StateAt(catalog.Require("rock"), 0).PositionM;
        var outside = planet + new Vec2(3e8, 0); // дальше границы ≈ 1.74e8 м — доминирует звезда
        var inside = planet + new Vec2(1e8, 0);  // ближе границы — доминирует планета

        Assert.NotEqual(
            catalog.GuidanceStateAt(null, outside, 0).PositionM,
            catalog.GuidanceStateAt(null, inside, 0).PositionM);

        Assert.Equal(
            catalog.StateAt(catalog.Require("rock"), 0).PositionM,
            catalog.GuidanceStateAt("rock", outside, 0).PositionM);
        Assert.Equal(
            catalog.StateAt(catalog.Require("rock"), 0).PositionM,
            catalog.GuidanceStateAt("rock", inside, 0).PositionM);
    }
}
