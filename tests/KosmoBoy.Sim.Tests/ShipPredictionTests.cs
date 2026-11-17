using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Прогноз траектории своего корабля (тикет 19). Он строится тем же интегратором и тем же
/// правилом шага, что мир, и обязан учитывать уже запланированный маневр: иначе линия на карте
/// показывала бы баллистику, которой корабль не полетит.
/// </summary>
public sealed class ShipPredictionTests
{
    private const double HourSec = 3600;

    [Fact]
    public void Ship_prediction_starts_at_the_current_state_and_reaches_the_horizon()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var state = Assert.Single(simulation.Snapshot().Ships).State;

        var prediction = simulation.PredictShip(ShipOrders.Player, HourSec);

        Assert.Equal(0, prediction.AnchorGameTimeSec);
        Assert.Equal(HourSec, prediction.HorizonEndGameTimeSec);
        Assert.Equal(HourSec, prediction.ComputedUntilGameTimeSec, 6);
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        Assert.False(prediction.IsTruncated);
        Assert.Equal(prediction.Nodes[0].State, state);
        Assert.All(prediction.Nodes, node => Assert.True(node.GameTimeSec >= 0));
        Assert.True(prediction.Nodes.Count > 2);
    }

    [Fact]
    public void Passive_ship_prediction_matches_a_direct_flight()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(ShipOrders.Player, HourSec);

        SandboxScenario.AdvanceThrough(simulation, HourSec);
        var actual = Assert.Single(simulation.Snapshot().Ships).State;

        var errorM = prediction.Nodes[^1].State.Motion.PositionM.DistanceTo(actual.Motion.PositionM);
        Assert.True(errorM <= 100, $"Прогноз корабля разошёлся с прогоном на {errorM:0.###} м при допуске 100 м.");
    }

    [Fact]
    public void Planned_burn_is_part_of_the_ship_prediction()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(500, atGameTimeSec: 600));
        var initialMassKg = Assert.Single(simulation.Snapshot().Ships).Performance.WetMassKg;

        var prediction = simulation.PredictShip(ShipOrders.Player, 1200);
        var predictedEnd = prediction.Nodes[^1].State;
        var predictedMassKg = predictedEnd.Tanks.Sum(tank => tank.FillKg);

        // Маневр уже запланирован, поэтому прогноз обязан израсходовать топливо и изменить орбиту.
        Assert.True(predictedMassKg < initialMassKg, "Прогноз не учёл запланированный прожиг.");
        Assert.NotEqual(
            prediction.Nodes[0].State.Motion.PositionM,
            prediction.Nodes[^1].State.Motion.PositionM);

        SandboxScenario.AdvanceThrough(simulation, 1200);
        var actual = Assert.Single(simulation.Snapshot().Ships);
        var errorM = predictedEnd.Motion.PositionM.DistanceTo(actual.State.Motion.PositionM);
        Assert.True(errorM <= 100, $"Прогноз с прожигом разошёлся с прогоном на {errorM:0.###} м при допуске 100 м.");
        Assert.Equal(actual.Performance.WetMassKg, predictedEnd.Tanks.Sum(tank => tank.FillKg)
            + actual.Performance.DryMassKg + actual.Performance.AmmoMassKg + actual.Performance.DecoyMassKg, 0);
    }

    [Fact]
    public void Ship_prediction_after_a_finished_burn_matches_a_direct_flight()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(100));
        SandboxScenario.AdvanceThrough(simulation, 180);

        var prediction = simulation.PredictShip(ShipOrders.Player, HourSec);
        SandboxScenario.AdvanceThrough(simulation, 180 + HourSec);
        var actual = Assert.Single(simulation.Snapshot().Ships).State;

        var errorM = prediction.Nodes[^1].State.Motion.PositionM.DistanceTo(actual.Motion.PositionM);
        Assert.True(
            errorM <= 100,
            $"Прогноз после завершённого прожига разошёлся с прогоном на {errorM:0.###} м при допуске 100 м.");
    }

    [Fact]
    public void Ship_prediction_is_cached_until_the_world_changes()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var first = simulation.PredictShip(ShipOrders.Player, HourSec);

        Assert.Same(first, simulation.PredictShip(ShipOrders.Player, HourSec));
        Assert.Equal(simulation.Snapshot().StateHash, first.AnchorStateHash);

        simulation.AdvanceTo(60);
        var after = simulation.PredictShip(ShipOrders.Player, HourSec);

        Assert.NotSame(first, after);
        Assert.Equal(60, after.AnchorGameTimeSec, 6);
        Assert.Equal(simulation.Snapshot().StateHash, after.AnchorStateHash);
    }

    [Fact]
    public void Ship_prediction_is_truncated_by_the_step_limit()
    {
        var config = new SimulationConfig { PredictionMaxStepCount = 10 };
        var prediction = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed, config)
            .PredictShip(ShipOrders.Player, HourSec);

        Assert.True(prediction.IsTruncated);
        Assert.Equal(PredictionStop.StepLimit, prediction.Stop);
        Assert.Equal(10, prediction.StepCount);
        Assert.Equal(11, prediction.Nodes.Count);
        Assert.True(prediction.ComputedUntilGameTimeSec < prediction.HorizonEndGameTimeSec);
    }

    [Fact]
    public void Ship_prediction_does_not_change_the_world()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var before = simulation.Snapshot();

        _ = simulation.PredictShip(ShipOrders.Player, HourSec);

        var after = simulation.Snapshot();
        Assert.Equal(before.StateHash, after.StateHash);
        Assert.Equal(before.Ships[0].State, after.Ships[0].State);
    }

    [Fact]
    public void Ship_prediction_without_a_ship_is_rejected()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);

        var exception = Assert.Throws<InvalidOperationException>(
            () => simulation.PredictShip(ShipOrders.Player, HourSec));
        Assert.Contains("нет корабля", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ship_prediction_rejects_an_unknown_side()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        Assert.Throws<ArgumentException>(
            () => simulation.PredictShip(new SideId("nobody"), HourSec));
    }

    [Fact]
    public void Ship_prediction_rejects_a_negative_or_non_finite_horizon()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.PredictShip(ShipOrders.Player, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.PredictShip(ShipOrders.Player, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => simulation.PredictShip(ShipOrders.Player, double.PositiveInfinity));
    }

    [Fact]
    public void Ship_prediction_has_frame_body_matching_dominant_body()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(ShipOrders.Player, 5685);

        Assert.Equal("earth", prediction.FrameBodyId);
    }

    [Fact]
    public void Ship_prediction_relative_position_keeps_constant_orbit_radius()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(ShipOrders.Player, 5685);
        const double expectedRadiusM = 6_678_000;

        // Точность интегратора на горизонте 1,05 периода даёт расхождение радиуса меньше метра;
        // запас взят на накопление ошибки. Если бы вычиталась Земля на момент якоря, а не на
        // время узла, радиус к концу горизонта вырос бы до сотен тысяч километров.
        const double RadiusToleranceM = 10;

        Assert.All(
            prediction.Nodes,
            node =>
            {
                var deviationM = Math.Abs(node.RelativePositionM.Length - expectedRadiusM);
                Assert.True(
                    deviationM <= RadiusToleranceM,
                    $"Radius relative to Earth is {node.RelativePositionM.Length:0.###} m, off the orbital radius by {deviationM:0.###} m.");
            });
    }

    [Fact]
    public void Ship_prediction_frame_body_is_independent_of_approach_body()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(ShipOrders.Player, 4000, approachBodyId: "mars");

        Assert.Equal("earth", prediction.FrameBodyId);
        Assert.Equal("mars", prediction.ApproachBodyId);
    }
}
