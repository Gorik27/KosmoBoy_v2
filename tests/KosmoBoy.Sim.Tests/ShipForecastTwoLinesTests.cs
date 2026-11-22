using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Две прогнозируемые траектории корабля (тикет 58): баллистическая — по текущей скорости без
/// отложенных приказов, расчётная — с ними. Совпадают (приказов нет) — расчётная не строится;
/// рамка расчётной линии берётся по состоянию на финальный маневр, чтобы плановый уход на
/// солнечную орбиту не рисовался спиралью в рамке Земли.
/// </summary>
public sealed class ShipForecastTwoLinesTests
{
    private const double HourSec = 3600;

    [Fact]
    public void Ballistic_line_ignores_the_planned_maneuver_and_matches_a_free_flight()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(500, atGameTimeSec: 600));

        var ballistic = simulation.PredictShipBallistic(ShipOrders.Player, 1200);
        var planned = simulation.PredictShip(ShipOrders.Player, 1200);

        // Баллистическая не тратит топливо будущего маневра и уходит от расчётной линии.
        var ballisticEnd = ballistic.Nodes[^1].State;
        var plannedEnd = planned.Nodes[^1].State;
        Assert.True(
            plannedEnd.Tanks.Sum(tank => tank.FillKg) < ballisticEnd.Tanks.Sum(tank => tank.FillKg),
            "Баллистическая линия израсходовала топливо ещё не начавшегося маневра.");
        Assert.True(
            ballisticEnd.Motion.PositionM.DistanceTo(plannedEnd.Motion.PositionM) > 1000,
            "Баллистическая линия совпала с расчётной при отложенном маневре.");

        // Баллистическая линия — честный свободный полёт: совпадает с прогоном мира без приказов.
        var freeFlight = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(freeFlight, 1200);
        var actual = Assert.Single(freeFlight.Snapshot().Ships).State;
        var errorM = ballisticEnd.Motion.PositionM.DistanceTo(actual.Motion.PositionM);
        Assert.True(errorM <= 100, $"Баллистическая линия разошлась со свободным полётом на {errorM:0.###} м.");
    }

    [Fact]
    public void HasPlannedOrders_tracks_pending_and_completed_maneuvers()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        // Без приказов линии совпадают — расчётная не рисуется.
        Assert.False(simulation.HasPlannedOrders(ShipOrders.Player));

        simulation.Submit(ShipOrders.Burn(500, atGameTimeSec: 600));
        Assert.True(simulation.HasPlannedOrders(ShipOrders.Player));

        // Завершённый маневр остаётся в состоянии с фазой Completed, но приказом больше не
        // считается: линии совпадают и расчётная снова не рисуется.
        SandboxScenario.AdvanceThrough(simulation, 3600);
        Assert.False(simulation.HasPlannedOrders(ShipOrders.Player));
    }

    [Fact]
    public void Manual_attitude_is_planned_but_manual_burn_is_shared_physics()
    {
        // Ручной доворот — отложенное действие, баллистика его не учитывает.
        var attitude = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        attitude.Submit(ShipOrders.Rotate(1));
        Assert.True(attitude.HasPlannedOrders(ShipOrders.Player));

        // Ручной двигатель с дросселем — текущая физика: обе линии учитывают его одинаково.
        var burn = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        burn.Submit(ShipOrders.EngineToggle());
        Assert.False(burn.HasPlannedOrders(ShipOrders.Player));
    }

    [Fact]
    public void Planned_line_switches_frame_at_the_final_maneuver_instead_of_spiraling()
    {
        // Корабль на околоземной орбите 2·10⁸ м получает приказ разгона, выводящего на
        // гиперболическую солнечную орбиту. Рамка расчётной линии обязана смениться на Солнце
        // сразу — по состоянию на финальный маневр, — а не после того, как баллистическая
        // линия сама уйдёт от Земли. Орбита выбрана высокой, чтобы тяга заведомо превосходила
        // земное притяжение и гравитационные потери прожига не съедали Δv.
        var scenario = SensorScenarios.TwoShips(
            "forecast-final-maneuver-frame",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: 2e8,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 0),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));

        // Круговая скорость на 2·10⁸ м — 1 412 м/с, параболическая — 1 997 м/с,
        // поэтому после разгона на 1 000 м/с энергия относительно Земли положительна.
        const double HorizonSec = 4 * HourSec;
        var planned = simulation.PredictShip(
            ShipOrders.Player,
            HorizonSec,
            stepBudget: null,
            frameMode: ShipForecastFrameMode.FinalManeuver);
        var ballistic = simulation.PredictShipBallistic(ShipOrders.Player, HorizonSec);

        Assert.True(simulation.HasPlannedOrders(ShipOrders.Player));
        Assert.Equal("sun", planned.FrameBodyId);
        Assert.Equal("earth", ballistic.FrameBodyId);

        // Позиции рамок не совпадают, значит смена рамки реальна, а не формальна.
        Assert.NotEqual(planned.FrameBodyId, simulation.PredictShip(ShipOrders.Player, HorizonSec).FrameBodyId);
    }

    [Fact]
    public void Planned_and_ballistic_lines_merge_after_the_maneuver_completes()
    {
        var scenario = SensorScenarios.TwoShips(
            "forecast-lines-merge",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: 2e8,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 0),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(1_000, atGameTimeSec: 600));

        // Прожиг 4 000 м/с длится меньше двух часов; через три часа маневр завершён,
        // линии обязаны совпасть и в положениях, и в рамке.
        SandboxScenario.AdvanceThrough(simulation, 3 * HourSec);
        var planned = simulation.PredictShip(
            ShipOrders.Player,
            HourSec,
            stepBudget: null,
            frameMode: ShipForecastFrameMode.FinalManeuver);
        var ballistic = simulation.PredictShipBallistic(ShipOrders.Player, HourSec);

        Assert.False(simulation.HasPlannedOrders(ShipOrders.Player));
        Assert.Equal(ballistic.FrameBodyId, planned.FrameBodyId);
        var errorM = planned.Nodes[^1].State.Motion.PositionM.DistanceTo(
            ballistic.Nodes[^1].State.Motion.PositionM);
        Assert.True(errorM <= 100, $"Линии разошлись после завершения маневра на {errorM:0.###} м.");
    }
}
