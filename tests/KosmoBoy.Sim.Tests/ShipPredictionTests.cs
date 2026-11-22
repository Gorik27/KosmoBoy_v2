extern alias KosmoBoyApp;

using KosmoBoy.Sim;
using ForecastHorizon = KosmoBoyApp::KosmoBoy.App.ForecastHorizon;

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
    public void Ship_prediction_slides_and_keeps_the_future_grid()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var first = simulation.PredictShip(ShipOrders.Player, HourSec);

        // Повторный вызов на полном покрытии не интегрирует вовсе: снимок новый, хвост тот же.
        var second = simulation.PredictShip(ShipOrders.Player, HourSec);
        Assert.Equal(0, second.StepCount);
        Assert.Equal(0, second.AnchorGameTimeSec, 6);
        Assert.Equal(first.Nodes[^1].GameTimeSec, second.Nodes[^1].GameTimeSec, 6);

        // Скольжение: якорь уходит вперёд, прошедшие узлы выбрасываются, будущее
        // переиспользуется узел в узел — переинтегрирования нет.
        simulation.AdvanceTo(60);
        var after = simulation.PredictShip(ShipOrders.Player, HourSec);

        Assert.Equal(60, after.AnchorGameTimeSec, 6);
        Assert.Equal(60 + HourSec, after.Nodes[^1].GameTimeSec, 6);
        Assert.Equal(60 + HourSec, after.ComputedUntilGameTimeSec, 6);
        Assert.All(after.Nodes, node => Assert.True(node.GameTimeSec >= 60 - 1e-6));
        foreach (var node in first.Nodes.Where(node => node.GameTimeSec >= 60))
        {
            var kept = Assert.Single(
                after.Nodes,
                candidate => Math.Abs(candidate.GameTimeSec - node.GameTimeSec) <= 1e-6);
            Assert.Equal(node.State, kept.State);
        }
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
        Assert.Contains("has no ship", exception.Message, StringComparison.Ordinal);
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

    [Fact]
    public void Ship_prediction_rebases_frame_body_without_reintegration()
    {
        // Вытянутая околоземная орбита: у старта рамка — Земля (8,6e-3 против 5,9e-3 м/с²),
        // у апоапсиса (299 000 км) земное притяжение слабее солнечного, и тело рамки меняется.
        var scenario = SensorScenarios.TwoShips(
            "forecast-frame-swap",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: 2e8,
                eccentricity: 0.5,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: Math.PI / 2),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);

        const double HorizonSec = 600_000;
        var before = simulation.PredictShip(ShipOrders.Player, HorizonSec);
        Assert.Equal("earth", before.FrameBodyId);

        // За 240 000 с корабль доходит до окрестности апоапсиса, где рамкой становится Солнце.
        simulation.AdvanceTo(240_000);
        var after = simulation.PredictShip(ShipOrders.Player, HorizonSec);

        Assert.Equal("sun", after.FrameBodyId);
        Assert.Equal(after.AnchorGameTimeSec, after.Nodes[0].GameTimeSec, 6);

        // Будущие узлы переиспользованы: состояния те же экземпляры, переинтегрирования нет,
        // изменились только относительные положения — пересчёт по эфемеридам на Солнце.
        foreach (var node in before.Nodes.Where(node => node.GameTimeSec >= after.AnchorGameTimeSec + 1).ToList())
        {
            var kept = Assert.Single(
                after.Nodes,
                candidate => Math.Abs(candidate.GameTimeSec - node.GameTimeSec) <= 1e-6);
            Assert.Same(node.State, kept.State);
        }

        // Звезда карты стоит в нуле, поэтому радиус узла относительно Солнца равен длине
        // абсолютного положения: пересчёт рамки не сдвинул точку линии.
        var last = after.Nodes[^1];
        var sunDistanceM = last.State.Motion.PositionM.Length;
        Assert.True(
            Math.Abs(last.RelativePositionM.Length - sunDistanceM) <= 1000,
            $"Радиус узла относительно Солнца {last.RelativePositionM.Length:0} м вместо {sunDistanceM:0} м.");
    }

    [Fact]
    public void Ship_prediction_drops_past_nodes_and_events()
    {
        var scenario = SensorScenarios.TwoShips(
            "forecast-past-events",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: 6_800_000,
                eccentricity: 0.15,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: Math.PI),
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: 42_000_000,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);

        var first = simulation.PredictShip(ShipOrders.Player, 4_000, approachBodyId: "earth");
        var approach = Assert.Single(first.Events);
        Assert.True(approach.GameTimeSec > 60, "Событие должно быть заведомо позже якоря прогона.");

        // Прогноз обновляется каждый кадр; после продвижения времени прошедшее выбрасывается,
        // и панель «События» не показывает узлы и события раньше якоря.
        SandboxScenario.AdvanceThrough(simulation, approach.GameTimeSec + 60);
        var later = simulation.PredictShip(ShipOrders.Player, 4_000, approachBodyId: "earth");

        Assert.True(
            later.AnchorGameTimeSec >= approach.GameTimeSec + 60 - 1e-6,
            $"Якорь {later.AnchorGameTimeSec:0.###} с не дошёл до {approach.GameTimeSec + 60:0.###} с.");
        Assert.All(later.Nodes, node => Assert.True(node.GameTimeSec >= later.AnchorGameTimeSec - 1e-6));
        Assert.All(
            later.Events,
            item => Assert.True(item.GameTimeSec >= later.AnchorGameTimeSec - 1e-6));
        Assert.DoesNotContain(
            later.Events,
            item => Math.Abs(item.GameTimeSec - approach.GameTimeSec) <= 1);
    }

    [Fact]
    public void Ship_prediction_zoom_keeps_the_future_grid_without_integration()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var full = simulation.PredictShip(ShipOrders.Player, 5685);

        // Приближение: горизонт срезает кэш, интегрирование не тратится.
        var zoomIn = simulation.PredictShip(ShipOrders.Player, 600);
        Assert.Equal(0, zoomIn.StepCount);
        Assert.Equal(600, zoomIn.ComputedUntilGameTimeSec, 6);
        Assert.Equal(PredictionStop.ReachedHorizon, zoomIn.Stop);
        Assert.All(zoomIn.Nodes, node => Assert.True(node.GameTimeSec <= 600 + 1e-6));
        foreach (var node in zoomIn.Nodes)
        {
            var kept = Assert.Single(
                full.Nodes,
                candidate => Math.Abs(candidate.GameTimeSec - node.GameTimeSec) <= 1e-6);
            Assert.Equal(node.State, kept.State);
        }

        // Отдаление: покрытие сохранилось, хвост отдаётся из кэша без единого шага.
        var zoomOut = simulation.PredictShip(ShipOrders.Player, 5685);
        Assert.Equal(0, zoomOut.StepCount);
        Assert.Equal(5685, zoomOut.ComputedUntilGameTimeSec, 6);
        Assert.Equal(full.Nodes.Count, zoomOut.Nodes.Count);
    }

    [Fact]
    public void Ship_prediction_extended_in_chunks_matches_a_full_recomputation()
    {
        const double horizonSec = 5685;
        var full = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var expected = full.PredictShip(ShipOrders.Player, horizonSec, approachBodyId: "earth");

        // Приёмка требует разные бюджеты: продление кусками обязано давать ту же
        // сетку шагов и те же события, что и полный расчёт от того же якоря.
        int[] chunkBudgets = [3, 7, 50, 250];
        foreach (var chunkSteps in chunkBudgets)
        {
            // Продление кусками: каждый вызов тратит не больше бюджета шагов. Ключ
            // кэша (сторона, тело сближения) тот же, что у полного расчёта.
            var chunked = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
            ShipPrediction chunk;
            do
            {
                chunk = chunked.PredictShip(ShipOrders.Player, horizonSec, approachBodyId: "earth", stepBudget: chunkSteps);
            }
            while (chunk.Stop == PredictionStop.StepBudget);

            var actual = chunked.PredictShip(ShipOrders.Player, horizonSec, approachBodyId: "earth");

            Assert.Equal(PredictionStop.ReachedHorizon, actual.Stop);
            Assert.Equal(horizonSec, actual.ComputedUntilGameTimeSec, 6);
            Assert.Equal(expected.Nodes.Count, actual.Nodes.Count);
            for (var index = 0; index < expected.Nodes.Count; index++)
            {
                Assert.Equal(expected.Nodes[index].GameTimeSec, actual.Nodes[index].GameTimeSec, 6);
                Assert.True(
                    SameShipState(expected.Nodes[index].State, actual.Nodes[index].State),
                    $"States diverge at node {index} (t = {expected.Nodes[index].GameTimeSec:0.###} с) with budget {chunkSteps}.");
                Assert.True(
                    expected.Nodes[index].RelativePositionM.DistanceTo(actual.Nodes[index].RelativePositionM) <= 1e-6,
                    $"Relative positions diverge at node {index} with budget {chunkSteps}.");
            }

            Assert.Equal(expected.Events.Count, actual.Events.Count);
            for (var index = 0; index < expected.Events.Count; index++)
            {
                Assert.Equal(expected.Events[index].GameTimeSec, actual.Events[index].GameTimeSec, 6);
                Assert.Equal(expected.Events[index].DistanceM, actual.Events[index].DistanceM, 6);
            }
        }
    }

    [Fact]
    public void Ship_prediction_burn_cuts_the_tail_from_the_change_point()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var before = simulation.PredictShip(ShipOrders.Player, 1200);

        simulation.Submit(ShipOrders.Burn(500, atGameTimeSec: 600));

        // Бюджет мал: сразу после приказа хвост отрастает лишь немного, не пересекая
        // даже момент прожига, — но префикс не переинтегрируется и остаётся в прогнозе.
        var stale = simulation.PredictShip(ShipOrders.Player, 1200, stepBudget: 5);

        Assert.True(stale.ComputedUntilGameTimeSec < 600, "Хвост после приказа не срезался до точки изменения.");
        Assert.Equal(PredictionStop.StepBudget, stale.Stop);
        Assert.True(stale.Nodes.Count > 5, "Префикс прогноза потерян: кэш пересобирается с нуля.");

        // Префикс (до 300 с, заведомо до точки изменения) сохранён узел в узел: состояния
        // совпадают с прогнозом до приказа, переинтегрирования нет. Maneuver не сравнивается:
        // якорный узел заменён показанным состоянием, которое уже несёт запланированный
        // маневр; массивы в ShipState сравниваются по полям, не по ссылке.
        foreach (var node in stale.Nodes.Where(node => node.GameTimeSec <= 300).ToList())
        {
            var kept = Assert.Single(
                before.Nodes,
                candidate => Math.Abs(candidate.GameTimeSec - node.GameTimeSec) <= 1e-6);
            Assert.True(
                SameShipState(node.State, kept.State, ignoreManeuver: true),
                $"Prefix state diverges at t = {node.GameTimeSec:0.###} с.");
        }

        // Достроенный хвост физически совпадает с честным пересчётом от показанного состояния.
        var expected = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        expected.Submit(ShipOrders.Burn(500, atGameTimeSec: 600));
        var rebuilt = expected.PredictShip(ShipOrders.Player, 1200);

        var grown = simulation.PredictShip(ShipOrders.Player, 1200);
        Assert.Equal(PredictionStop.ReachedHorizon, grown.Stop);
        Assert.Equal(1200, grown.ComputedUntilGameTimeSec, 6);

        // Сетки хвостов не обязаны совпадать узел за узлом: сохранённый префикс держит старую
        // сетку до начала разворота, а пересчёт стартует от якоря. Сверяется край прогноза:
        // расхождение больше ошибки интегратора означало бы потерю прожига в хвосте.
        var grownEnd = grown.Nodes[^1].State;
        var rebuiltEnd = rebuilt.Nodes[^1].State;
        Assert.Equal(rebuilt.Nodes[^1].GameTimeSec, grown.Nodes[^1].GameTimeSec, 6);
        var errorM = grownEnd.Motion.PositionM.DistanceTo(rebuiltEnd.Motion.PositionM);
        Assert.True(
            errorM <= 100,
            $"Хвост после приказа разошёлся с пересчётом на {errorM:0.###} м при допуске 100 м.");
        var errorV = grownEnd.Motion.VelocityMS.DistanceTo(rebuiltEnd.Motion.VelocityMS);
        Assert.True(
            errorV <= 0.1,
            $"Скорость конца прогноза разошлась с пересчётом на {errorV:0.####} м/с при допуске 0,1 м/с.");
        var grownPropellantKg = grownEnd.Tanks.Sum(tank => tank.FillKg);
        var rebuiltPropellantKg = rebuiltEnd.Tanks.Sum(tank => tank.FillKg);
        Assert.True(
            Math.Abs(grownPropellantKg - rebuiltPropellantKg) <= 1,
            $"Расход топлива в хвосте разошёлся с пересчётом на {Math.Abs(grownPropellantKg - rebuiltPropellantKg):0.####} кг.");
    }

    [Fact]
    public void Ship_prediction_jettison_cuts_the_tail_from_the_boundary() // T06
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.PredictShip(ShipOrders.Player, 1200);

        // Сброс подаётся на границе шага (старт сценария) и применяется сразу:
        // точка изменения — эта граница, удержанный хвост срезается целиком, кэш
        // начинается с показанного состояния после сброса (масса упала скачком).
        simulation.Submit(ShipOrders.Jettison(0));

        var stale = simulation.PredictShip(ShipOrders.Player, 1200, stepBudget: 5);

        Assert.Equal(0, stale.AnchorGameTimeSec, 6);
        Assert.True(stale.ComputedUntilGameTimeSec < 1200, "Хвост после сброса не срезан до границы шага.");
        Assert.Equal(PredictionStop.StepBudget, stale.Stop);
        var restart = stale.Nodes[0];
        Assert.True(restart.State.Tanks[0].Jettisoned, "Узел рестарта не несёт сброшенный бак.");
        Assert.Equal(0, restart.State.Tanks[0].FillKg, 3);

        // Достроенный хвост физически совпадает с честным пересчётом после сброса.
        var expected = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        expected.Submit(ShipOrders.Jettison(0));
        var rebuilt = expected.PredictShip(ShipOrders.Player, 1200);

        var grown = simulation.PredictShip(ShipOrders.Player, 1200);
        Assert.Equal(PredictionStop.ReachedHorizon, grown.Stop);
        Assert.Equal(1200, grown.ComputedUntilGameTimeSec, 6);

        var grownEnd = grown.Nodes[^1].State;
        var rebuiltEnd = rebuilt.Nodes[^1].State;
        Assert.Equal(rebuilt.Nodes[^1].GameTimeSec, grown.Nodes[^1].GameTimeSec, 6);
        var errorM = grownEnd.Motion.PositionM.DistanceTo(rebuiltEnd.Motion.PositionM);
        Assert.True(
            errorM <= 100,
            $"Хвост после сброса разошёлся с пересчётом на {errorM:0.###} м при допуске 100 м.");
        var errorV = grownEnd.Motion.VelocityMS.DistanceTo(rebuiltEnd.Motion.VelocityMS);
        Assert.True(
            errorV <= 0.1,
            $"Скорость конца прогноза разошлась с пересчётом на {errorV:0.####} м/с при допуске 0,1 м/с.");
        var grownPropellantKg = grownEnd.Tanks.Sum(tank => tank.FillKg);
        var rebuiltPropellantKg = rebuiltEnd.Tanks.Sum(tank => tank.FillKg);
        Assert.True(
            Math.Abs(grownPropellantKg - rebuiltPropellantKg) <= 1,
            $"Расход топлива в хвосте разошёлся с пересчётом на {Math.Abs(grownPropellantKg - rebuiltPropellantKg):0.####} кг.");
    }

    [Fact]
    public void Ship_prediction_far_order_keeps_the_line_and_integrates_the_turn()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var before = simulation.PredictShip(ShipOrders.Player, 1200);

        // Точка изменения (начало разворота) за пределами нарисованного участка:
        // линия не режется, поколение растёт, но каждый нарисованный узел и так
        // отвечает новому поколению — «устарел» честно не горит.
        simulation.Submit(ShipOrders.Burn(500, atGameTimeSec: 3000));

        var sameHorizon = simulation.PredictShip(ShipOrders.Player, 1200);
        Assert.Equal(before.Nodes.Count, sameHorizon.Nodes.Count);
        Assert.Equal(1200, sameHorizon.ComputedUntilGameTimeSec, 6);
        Assert.Equal(0, sameHorizon.StepCount);

        var snapshot = simulation.Snapshot();
        Assert.Single(snapshot.Sides);
        Assert.Equal(1, snapshot.TrajectoryGenerations[0]);
        Assert.Equal(snapshot.TrajectoryGenerations[0], sameHorizon.Generation);

        // Зум наружу: продление через точку изменения интегрирует разворот и прожиг.
        var grown = simulation.PredictShip(ShipOrders.Player, 4200);
        Assert.Equal(PredictionStop.ReachedHorizon, grown.Stop);
        Assert.Equal(4200, grown.ComputedUntilGameTimeSec, 6);
        Assert.Equal(snapshot.TrajectoryGenerations[0], grown.Generation);

        var expected = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        expected.Submit(ShipOrders.Burn(500, atGameTimeSec: 3000));
        var rebuilt = expected.PredictShip(ShipOrders.Player, 4200);

        Assert.Equal(rebuilt.Nodes.Count, grown.Nodes.Count);
        var grownEnd = grown.Nodes[^1].State;
        var rebuiltEnd = rebuilt.Nodes[^1].State;
        Assert.Equal(rebuilt.Nodes[^1].GameTimeSec, grown.Nodes[^1].GameTimeSec, 6);
        var errorM = grownEnd.Motion.PositionM.DistanceTo(rebuiltEnd.Motion.PositionM);
        Assert.True(
            errorM <= 100,
            $"Хвост после зума разошёлся с пересчётом на {errorM:0.###} м при допуске 100 м.");
        var errorV = grownEnd.Motion.VelocityMS.DistanceTo(rebuiltEnd.Motion.VelocityMS);
        Assert.True(
            errorV <= 0.1,
            $"Скорость конца прогноза разошлась с пересчётом на {errorV:0.####} м/с при допуске 0,1 м/с.");
        var grownPropellantKg = grownEnd.Tanks.Sum(tank => tank.FillKg);
        var rebuiltPropellantKg = rebuiltEnd.Tanks.Sum(tank => tank.FillKg);
        Assert.True(
            Math.Abs(grownPropellantKg - rebuiltPropellantKg) <= 1,
            $"Расход топлива в хвосте разошёлся с пересчётом на {Math.Abs(grownPropellantKg - rebuiltPropellantKg):0.####} кг.");
    }

    [Fact]
    public void Ship_prediction_is_stale_only_while_the_tail_is_rebuilding()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        // Время и сенсорная картина поколение не поднимают: «устарел» не горит.
        _ = simulation.PredictShip(ShipOrders.Player, HourSec);
        simulation.AdvanceTo(60);
        var fresh = simulation.PredictShip(ShipOrders.Player, HourSec);
        Assert.Equal(0, simulation.Snapshot().TrajectoryGenerations[0]);
        Assert.Equal(0, fresh.Generation);

        // Приказ поднимает поколение: недостроенный хвост отвечает старому поколению.
        simulation.Submit(ShipOrders.Burn(500, atGameTimeSec: 600));
        var stale = simulation.PredictShip(ShipOrders.Player, HourSec, stepBudget: 5);
        Assert.Equal(1, simulation.Snapshot().TrajectoryGenerations[0]);
        Assert.Equal(0, stale.Generation);

        // Хвост достраивается следующими вызовами, после чего прогноз снова свежий.
        var complete = simulation.PredictShip(ShipOrders.Player, HourSec);
        while (complete.Stop == PredictionStop.StepBudget)
        {
            complete = simulation.PredictShip(ShipOrders.Player, HourSec, stepBudget: 100);
        }

        Assert.Equal(PredictionStop.ReachedHorizon, complete.Stop);
        Assert.Equal(1, complete.Generation);
    }

    [Fact]
    public void World_snapshot_publishes_trajectory_generations()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var snapshot = simulation.Snapshot();

        Assert.Equal(snapshot.Sides.Count, snapshot.TrajectoryGenerations.Count);
        Assert.All(snapshot.TrajectoryGenerations, generation => Assert.Equal(0, generation));

        simulation.Submit(ShipOrders.Burn(500, atGameTimeSec: 600));
        Assert.Equal(1, simulation.Snapshot().TrajectoryGenerations[0]);

        simulation.AdvanceTo(120);
        Assert.Equal(1, simulation.Snapshot().TrajectoryGenerations[0]);
    }

    [Fact]
    public void Ship_prediction_closes_at_the_same_rate_regardless_of_warp()
    {
        // Каденция интерфейса: каждый кадр — AdvanceTo на frameGameSec игрового времени
        // и один вызов прогноза в бюджете секунд реального времени (тикет 50). Горизонт —
        // 1,05 периода LEO, тело сближения — Земля. Замыкание линии обязано занимать
        // считанные вызовы при любом ускорении времени, включая кадр «до события»
        // (21600 с игрового времени за кадр): хвост растёт от свободного процессорного
        // времени, а не от ускорения игры.
        const int callCap = 50;
        const int closeCallsBound = 5;
        // Бюджет щедрее интерфейсного (0,008 с): тест держит независимость замыкания от
        // ускорения, а абсолютную скорость продления меряет пробник каденции.
        const double wallClockBudgetSec = 0.25;
        double[] frameGameSecs = [1.0 / 60.0, 21600.0];

        foreach (var frameGameSec in frameGameSecs)
        {
            var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

            // Горизонт — 1,05 периода орбиты, как в интерфейсе (GameView.UpdateShipPrediction).
            var orbitPeriodSec = simulation.Snapshot().Ships[0].Orbit.PeriodSec;
            Assert.NotNull(orbitPeriodSec);
            var horizonSec = orbitPeriodSec.Value * 1.05;

            // Приказ прожига, как из интерфейса: Δv — double в JSON, иначе парсер не примет.
            simulation.Submit(ShipOrders.Burn(50.0));
            Assert.Contains(
                simulation.DrainEvents(),
                simEvent => simEvent.Kind == SimEventKind.OrderApplied);

            var calls = 0;
            ShipPrediction last;
            do
            {
                simulation.AdvanceTo(simulation.GameTimeSec + frameGameSec);
                last = simulation.PredictShip(
                    ShipOrders.Player,
                    horizonSec,
                    approachBodyId: "earth",
                    stepBudget: null,
                    wallClockBudgetSec: wallClockBudgetSec,
                    wallClockSec: WallClockSec);
                calls++;
            }
            while (last.Stop != PredictionStop.ReachedHorizon && calls < callCap);

            Assert.True(
                last.Stop == PredictionStop.ReachedHorizon,
                $"Prediction did not close within {callCap} calls at frame {frameGameSec:G6} s: " +
                $"stop {last.Stop}, coverage ahead {last.ComputedUntilGameTimeSec - last.AnchorGameTimeSec:0.#} s " +
                $"of horizon {horizonSec:0.#} s.");
            Assert.True(
                calls <= closeCallsBound,
                $"Prediction at frame {frameGameSec:G6} s closed in {calls} calls, " +
                $"expected within {closeCallsBound}: closing rate must not depend on warp.");
        }
    }

    [Fact]
    public void Ship_prediction_with_step_budget_never_closes_at_until_event_warp()
    {
        // Механизм тикета 50, закреплён шаговым бюджетом: кадр «до события» сдвигает якорь
        // на 21600 с, а бюджет в 100 шагов покрывает лишь ~1800 с за вызов — якорь обгоняет
        // хвост, и линия не замыкается. Ровно от этого спасает бюджет секунд реального
        // времени в тесте выше.
        const double frameGameSec = 21600.0;
        const int callCap = 300;

        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        // Горизонт — 1,05 периода орбиты, как в интерфейсе (GameView.UpdateShipPrediction).
        var orbitPeriodSec = simulation.Snapshot().Ships[0].Orbit.PeriodSec;
        Assert.NotNull(orbitPeriodSec);
        var horizonSec = orbitPeriodSec.Value * 1.05;

        // Приказ прожига, как из интерфейса: Δv — double в JSON, иначе парсер не примет.
        simulation.Submit(ShipOrders.Burn(50.0));
        Assert.Contains(
            simulation.DrainEvents(),
            simEvent => simEvent.Kind == SimEventKind.OrderApplied);

        var calls = 0;
        ShipPrediction last;
        do
        {
            simulation.AdvanceTo(simulation.GameTimeSec + frameGameSec);
            last = simulation.PredictShip(
                ShipOrders.Player,
                horizonSec,
                approachBodyId: "earth",
                stepBudget: 100);
            calls++;
        }
        while (last.Stop != PredictionStop.ReachedHorizon && calls < callCap);

        Assert.True(
            last.Stop != PredictionStop.ReachedHorizon,
            $"Step-budget prediction unexpectedly closed in {calls} calls at frame {frameGameSec:G6} s: " +
            "the warp-dependence this suite pins would be gone.");
    }

    [Fact]
    public void Forecast_horizon_uses_planet_period_under_planet_dominance()
    {
        // Тикет 56: на околопланетной орбите горизонт замыкается планетным периодом,
        // а не солнечным годом тикета 53 — иначе линия пропадала после загрузки.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var ship = Assert.Single(simulation.Snapshot().Ships);

        Assert.Equal("earth", ship.DominantBodyId);
        var planetPeriodSec = ship.Orbit.PeriodSec;
        Assert.NotNull(planetPeriodSec);
        Assert.NotEqual(ship.SolarOrbit.PeriodSec, planetPeriodSec);

        Assert.Equal(planetPeriodSec, ForecastHorizon.ClosedPeriodSec(ship, "sun"));
    }

    [Fact]
    public void Ship_prediction_segments_cover_all_nodes_with_tight_boxes()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(ShipOrders.Player, HourSec);

        Assert.NotEmpty(prediction.Segments);
        var index = 0;
        foreach (var segment in prediction.Segments)
        {
            Assert.Equal(index, segment.StartIndex);
            Assert.True(segment.NodeCount <= PredictionSegment.NodeCountPerSegment);
            Assert.Equal(prediction.Nodes[segment.StartIndex].GameTimeSec, segment.StartTimeSec, 6);
            Assert.Equal(
                prediction.Nodes[segment.StartIndex + segment.NodeCount - 1].GameTimeSec,
                segment.EndTimeSec,
                6);

            // Габарит охватывает все относительные положения своих узлов.
            for (var node = segment.StartIndex; node < segment.StartIndex + segment.NodeCount; node++)
            {
                var position = prediction.Nodes[node].RelativePositionM;
                Assert.True(position.X >= segment.MinRelativeM.X - 1e-6);
                Assert.True(position.X <= segment.MaxRelativeM.X + 1e-6);
                Assert.True(position.Y >= segment.MinRelativeM.Y - 1e-6);
                Assert.True(position.Y <= segment.MaxRelativeM.Y + 1e-6);
            }

            index += segment.NodeCount;
        }

        Assert.Equal(prediction.Nodes.Count, index);
    }

    [Fact]
    public void Forecast_producer_republishes_the_same_instance_when_nothing_changed()
    {
        // Тикет 56: повторное задание с тем же якорем и тем же срезом (пауза) обязано вернуть
        // прежний экземпляр прогноза, не собирая массив узлов заново.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var producer = new ShipForecastProducer();
        var job = simulation.CaptureShipForecastJob(
            ShipOrders.Player,
            "earth",
            HourSec,
            "anchor-hash",
            wallClockSec: WallClockSec);

        var first = producer.Produce(job);
        while (first.Stop == PredictionStop.StepBudget)
        {
            first = producer.Produce(job);
        }

        Assert.Equal(PredictionStop.ReachedHorizon, first.Stop);
        var second = producer.Produce(job);

        Assert.Same(first, second);
        Assert.Same(first.Nodes, second.Nodes);
    }

    [Fact]
    public void Ship_prediction_user_frame_bypasses_the_dominant_body()
    {
        // Тикет 58: выбор пользователя сильнее доминирования. Корабль доминируется Землёй,
        // но явная рамка Венеры выравнивает узлы относительно Венеры (она движется, поэтому
        // узлы считаются по её эфемериде на время узла).
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(ShipOrders.Player, HourSec, frame: ForecastFrame.Body("venus"));

        Assert.Equal("venus", prediction.FrameBodyId);
        Assert.False(prediction.FrameIsShip);
        // Если бы узлы остались в земной рамке, вычитание позиции Венеры сместило бы якорный
        // узел с нуля — линия обязана покоиться именно относительно выбранного тела.
        var venus = simulation.Snapshot().Bodies.First(body => body.Id == "venus");
        var anchorErrorM = prediction.Nodes[0].RelativePositionM.DistanceTo(
            prediction.Nodes[0].State.Motion.PositionM - venus.PositionM);
        Assert.True(anchorErrorM <= 1e-6, $"Anchor node is off the Venus frame by {anchorErrorM:0.###} m.");
    }

    [Fact]
    public void View_level_frame_changes_without_reintegration()
    {
        // Тикет 58: выбор рамки уровнем вида (1/2/3) переиспользует кэш — меняются только
        // относительные положения, покрытия и шаги интегратора остаются прежними.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        const double horizonSec = 5685;
        var auto = simulation.PredictShip(ShipOrders.Player, horizonSec);
        Assert.Equal("earth", auto.FrameBodyId);
        Assert.Equal(horizonSec, auto.ComputedUntilGameTimeSec, 6);

        var helio = simulation.PredictShip(ShipOrders.Player, horizonSec, frame: ForecastFrame.Body("sun"));
        Assert.Equal("sun", helio.FrameBodyId);
        Assert.False(helio.FrameIsShip);
        Assert.Equal(0, helio.StepCount);
        Assert.Equal(horizonSec, helio.ComputedUntilGameTimeSec, 6);
        Assert.Equal(auto.Nodes.Count, helio.Nodes.Count);
        foreach (var node in helio.Nodes)
        {
            var kept = Assert.Single(
                auto.Nodes,
                candidate => Math.Abs(candidate.GameTimeSec - node.GameTimeSec) <= 1e-6);
            Assert.Same(kept.State, node.State);
        }

        var planet = simulation.PredictShip(ShipOrders.Player, horizonSec, frame: ForecastFrame.Body("earth"));
        Assert.Equal("earth", planet.FrameBodyId);
        Assert.Equal(0, planet.StepCount);

        var ship = simulation.PredictShip(ShipOrders.Player, horizonSec, frame: ForecastFrame.Ship);
        Assert.Equal("ship", ship.FrameBodyId);
        Assert.True(ship.FrameIsShip);
        Assert.Equal(0, ship.StepCount);
        Assert.Equal(horizonSec, ship.ComputedUntilGameTimeSec, 6);
        Assert.Equal(auto.Nodes.Count, ship.Nodes.Count);
    }

    [Fact]
    public void Ship_frame_translates_the_whole_line_by_the_anchor_position()
    {
        // Тикет 58: корабельная рамка — жёсткий перенос: RelativePositionM = pos(t) − позиция
        // корабля на якоре, у якорного узла относительное положение равно нулю.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var prediction = simulation.PredictShip(ShipOrders.Player, HourSec, frame: ForecastFrame.Ship);

        Assert.True(prediction.FrameIsShip);
        var anchorPositionM = prediction.Nodes[0].State.Motion.PositionM;
        Assert.Equal(Vec2.Zero, prediction.Nodes[0].RelativePositionM);
        Assert.All(
            prediction.Nodes,
            node =>
            {
                var errorM = (node.RelativePositionM + anchorPositionM).DistanceTo(node.State.Motion.PositionM);
                Assert.True(
                    errorM <= 1e-6,
                    $"Ship-frame node deviates from a pure translation by {errorM:0.###} m.");
            });
    }

    [Fact]
    public void Forecast_producer_republishes_the_same_instance_when_the_view_level_returns()
    {
        // Тикет 58: переключение уровня вида туда-обратно не пересобирает кэш — после
        // возврата к прежней рамке публикуется тот же экземпляр прогноза, что и в первый раз.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var producer = new ShipForecastProducer();
        var planetJob = simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", HourSec, "anchor-hash", wallClockSec: WallClockSec, frame: ForecastFrame.Body("earth"));
        var sunJob = simulation.CaptureShipForecastJob(
            ShipOrders.Player, "earth", HourSec, "anchor-hash", wallClockSec: WallClockSec, frame: ForecastFrame.Body("sun"));

        var planet = producer.Produce(planetJob);
        while (planet.Stop == PredictionStop.StepBudget)
        {
            planet = producer.Produce(planetJob);
        }

        var sun = producer.Produce(sunJob);
        Assert.Equal("sun", sun.FrameBodyId);

        var planetAgain = producer.Produce(planetJob);
        Assert.Equal("earth", planetAgain.FrameBodyId);

        // Первый экземпляр заменён: шорткат публикации сверяется с последней опубликованной
        // рамкой, а она была солнечной. Но узлы не переинтегрированы (состояния те же
        // экземпляры), а повторное задание без изменений возвращает тот же экземпляр снова.
        Assert.Equal(0, planetAgain.StepCount);
        Assert.All(
            planetAgain.Nodes,
            node => Assert.Contains(
                planet.Nodes,
                candidate => candidate.GameTimeSec == node.GameTimeSec && SameShipState(candidate.State, node.State)));
        Assert.Same(planetAgain, producer.Produce(planetJob));
    }

    [Fact]
    public void Escaped_ship_prediction_uses_the_star_frame_with_a_closed_solar_orbit()
    {
        // Тикет 58: корабль уходит с околоземной орбиты в солнечную — физическая рамка
        // (уровень «гелио») становится Солнцем, и линия прогноза замыкается без спиралей.
        var scenario = SensorScenarios.TwoShips(
            "forecast-escape",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: 2e8,
                eccentricity: 0.5,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: Math.PI / 2),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);

        simulation.AdvanceTo(240_000);
        // В сценарии два корабля: прогноз и автопереключение относятся к кораблю игрока.
        var ship = simulation.Snapshot().Ships.First(candidate => candidate.State.Side.Equals(ShipOrders.Player));
        var prediction = simulation.PredictShip(ShipOrders.Player, 600_000);

        Assert.True(ship.SolarOrbit.IsClosed);
        Assert.Equal("sun", prediction.FrameBodyId);
        // Звезда карты стоит в нуле: относительное положение узла равно его абсолютному —
        // эллипс вокруг Солнца, а не спираль между системами отсчёта.
        Assert.All(
            prediction.Nodes,
            node => Assert.True(
                node.RelativePositionM.DistanceTo(node.State.Motion.PositionM) <= 1000,
                $"Node at {node.GameTimeSec:0} s is not sun-relative."));
    }

    /// <summary>
    /// по ссылке, поэтому два состояния с равными значениями, собранные в разных симуляциях,
    /// записью не равны. ignoreManeuver нужен для якорного и сохранённых префиксных узлов,
    /// где поле Maneuver — учётная пометка о ещё не начавшемся маневре, а не физика.
    /// </summary>
    private static bool SameShipState(ShipState a, ShipState b, bool ignoreManeuver = false) =>
        a.Side.Equals(b.Side)
        && a.Motion.Equals(b.Motion)
        && a.AngleRad.Equals(b.AngleRad)
        && a.AngularVelocityRadPerSec.Equals(b.AngularVelocityRadPerSec)
        && a.Tanks.SequenceEqual(b.Tanks)
        && a.TankOrder.SequenceEqual(b.TankOrder)
        && a.AmmoCount == b.AmmoCount
        && a.DecoyCount == b.DecoyCount
        && (ignoreManeuver || Nullable.Equals(a.Maneuver, b.Maneuver));

    /// <summary>
    /// Монотонные секунды реального времени для бюджета прогноза: ядро своих часов не имеет,
    /// поэтому тест, как и интерфейс, подаёт их снаружи.
    /// </summary>
    private static double WallClockSec() =>
        System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency;
}
