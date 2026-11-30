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

        // За 240 000 с корабль доходит до окрестности апоапсиса, где доминирует Солнце:
        // null — якорное правило на каждый вызов, тело рамки становится Солнцем (тикет 93).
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

        // Явная смена тела рамки — RebaseFrameBody по эфемеридам: те же экземпляры состояний,
        // изменились только относительные положения — пересчёт рамки на Солнце.
        var sun = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "sun");
        Assert.Equal("sun", sun.FrameBodyId);
        foreach (var node in after.Nodes.Where(node => node.GameTimeSec >= sun.AnchorGameTimeSec + 1).ToList())
        {
            var kept = Assert.Single(
                sun.Nodes,
                candidate => Math.Abs(candidate.GameTimeSec - node.GameTimeSec) <= 1e-6);
            Assert.Same(node.State, kept.State);
        }

        // Звезда карты стоит в нуле, поэтому радиус узла относительно Солнца равен длине
        // абсолютного положения: пересчёт рамки не сдвинул точку линии.
        var last = sun.Nodes[^1];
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
                // Перицентр 6800 км над центром Земли — над поверхностью: столкновение (тикет 66)
                // иначе погубило бы корабль до сближения.
                semiMajorAxisM: 8_000_000,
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

        // Продление через границу горизонта режет сетку шагов на 1200 с, и фаза последующих
        // границ может сместиться на один узел относительно пересчёта с нуля: допускаем ±1 узел
        // при равном времени хвоста (тикет 69).
        Assert.InRange(grown.Nodes.Count - rebuilt.Nodes.Count, -1, 1);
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
    public void Rotate_order_does_not_bump_trajectory_generation()
    {
        // Тикет 71: поворот корпуса не меняет траекторию центра масс — подача и отпускание
        // rotate в обычном прогоне (гиродин, жёсткая остановка) поколение не поднимают
        // и прогноз «устаревшим» не помечают.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        simulation.Submit(ShipOrders.Rotate(1));
        Assert.Equal(0, simulation.Snapshot().TrajectoryGenerations[0]);

        simulation.AdvanceTo(2);
        simulation.Submit(ShipOrders.Rotate(0));
        Assert.Equal(0, simulation.Snapshot().TrajectoryGenerations[0]);

        var after = simulation.PredictShip(ShipOrders.Player, HourSec);
        Assert.Equal(simulation.Snapshot().TrajectoryGenerations[0], after.Generation);

        // Линия осталась той же: конец прогноза совпадает с прогоном без поворотов.
        // Допуск — сетка шага во время ручного поворота мельче (квант 0,1 с), интеграл
        // расходится с эталоном на субмиллиметровом уровне.
        var reference = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        reference.AdvanceTo(2);
        var referenceForecast = reference.PredictShip(ShipOrders.Player, HourSec);
        Assert.Equal(0, referenceForecast.Nodes[^1].State.Motion.PositionM.DistanceTo(after.Nodes[^1].State.Motion.PositionM), 0.001);
    }

    [Fact]
    public void Rotate_cancelling_the_ordered_attitude_turn_bumps_generation()
    {
        // Отменённый заказанный доворот: плановый прожиг не стартует — траектория меняется.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Attitude(directionRad: 1.0, atGameTimeSec: 600));
        Assert.Equal(1, simulation.Snapshot().TrajectoryGenerations[0]);

        simulation.Submit(ShipOrders.Rotate(1));
        Assert.Equal(2, simulation.Snapshot().TrajectoryGenerations[0]);
    }

    [Fact]
    public void Rotate_with_a_pending_maneuver_bumps_generation()
    {
        // Незавершённый маневр: ручной поворот имеет приоритет над доворотом и сдвигает
        // старт прожига — траектория меняется.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(500, atGameTimeSec: 600));
        Assert.Equal(1, simulation.Snapshot().TrajectoryGenerations[0]);

        simulation.Submit(ShipOrders.Rotate(1));
        Assert.Equal(2, simulation.Snapshot().TrajectoryGenerations[0]);
    }

    [Fact]
    public void Rotate_release_with_relay_damping_bumps_generation()
    {
        // Ironman (divisor = 1): отпускание запускает релейное гашение RCS-топливом —
        // масса меняется, поколение поднимается.
        var simulation = Simulation.Create(
            SandboxScenario.Load("ship-korvet"),
            SandboxScenario.Seed,
            new SimulationConfig { AttitudeInertiaDivisor = 1 });
        simulation.Submit(ShipOrders.Rotate(1));
        Assert.Equal(0, simulation.Snapshot().TrajectoryGenerations[0]);

        simulation.AdvanceTo(2);
        simulation.Submit(ShipOrders.Rotate(0));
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
    public void Frame_switch_rebases_without_reintegrating_and_toggle_republishes_the_same_instance()
    {
        // Тикет 93: смена тела рамки по уровню вида — RebaseFrameBody по эфемеридам, без
        // переинтегрирования: шагов нет, покрытие и поколение сохраняются. Переключение рамки
        // туда-обратно возвращает прежнее содержимое прогноза.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var producer = new ShipForecastProducer();
        var earthJob = simulation.CaptureShipForecastJob(
            ShipOrders.Player,
            "earth",
            HourSec,
            "anchor-hash",
            wallClockSec: WallClockSec,
            frameBodyId: "earth");

        var earth = producer.Produce(earthJob);
        while (earth.Stop == PredictionStop.StepBudget)
        {
            earth = producer.Produce(earthJob);
        }

        Assert.Equal(PredictionStop.ReachedHorizon, earth.Stop);
        Assert.Equal("earth", earth.FrameBodyId);

        var sunJob = simulation.CaptureShipForecastJob(
            ShipOrders.Player,
            "earth",
            HourSec,
            "anchor-hash",
            wallClockSec: WallClockSec,
            frameBodyId: "sun");
        var sun = producer.Produce(sunJob);

        // Смена рамки не тянет интегрирование: горизонт достигнут первым же вызовом.
        Assert.Equal(PredictionStop.ReachedHorizon, sun.Stop);
        Assert.Equal(0, sun.StepCount);
        Assert.Equal("sun", sun.FrameBodyId);
        Assert.Equal(earth.ComputedUntilGameTimeSec, sun.ComputedUntilGameTimeSec, 6);
        Assert.Equal(earth.Generation, sun.Generation);
        Assert.Equal(earth.Nodes.Count, sun.Nodes.Count);
        Assert.NotEqual(earth.Nodes[^1].RelativePositionM, sun.Nodes[^1].RelativePositionM);

        // Обратно в рамку Земли: защита публикации (_publishedFrameBodyId) корректно требует
        // переопубликовать срез после реальной смены рамки, поэтому экземпляр новый, но
        // содержимое идентично прежней публикации Земли, интегрирования нет (отклонение от
        // буквы приёмки «Assert.Same туда-обратно» — оно противоречит защите тикета 56).
        var back = producer.Produce(earthJob);
        Assert.Equal(PredictionStop.ReachedHorizon, back.Stop);
        Assert.Equal(0, back.StepCount);
        Assert.Equal("earth", back.FrameBodyId);
        Assert.Equal(earth.ComputedUntilGameTimeSec, back.ComputedUntilGameTimeSec, 6);
        Assert.Equal(earth.Generation, back.Generation);
        Assert.True(
            earth.Nodes.SequenceEqual(back.Nodes),
            "После переключения рамки туда-обратно узлы Земли изменились.");
    }

    [Fact]
    public void Display_horizon_slices_single_revolution_and_keeps_full_computation()
    {
        // Тикет 60: расчёт остаётся 1,05·P (запас гарантирует замыкание витка), но отрисовка
        // срезает узлы дальше «якорь + P» — линия делает ровно один виток.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var ship = Assert.Single(simulation.Snapshot().Ships);
        var periodNullable = ship.Orbit.PeriodSec;
        Assert.NotNull(periodNullable);
        var periodSec = periodNullable!.Value;
        var anchor = simulation.GameTimeSec;

        var prediction = simulation.PredictShip(ShipOrders.Player, periodSec * 1.05);

        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        // Кэш покрывает 1,05·P: за срезом есть узлы повторного витка.
        Assert.True(
            prediction.Nodes[^1].GameTimeSec > anchor + periodSec,
            "Расчёт должен покрывать 1,05·P, а не ровно P.");

        var lastIndex = ForecastHorizon.LastDrawableNodeIndex(
            prediction.Nodes, anchor, periodSec);
        Assert.InRange(lastIndex, 1, prediction.Nodes.Count - 2);
        Assert.True(prediction.Nodes[lastIndex].GameTimeSec <= anchor + periodSec);
        Assert.True(prediction.Nodes[lastIndex + 1].GameTimeSec > anchor + periodSec);

        // Без отображаемого горизонта (гипербола) рисуется весь прогноз.
        Assert.Equal(
            prediction.Nodes.Count - 1,
            ForecastHorizon.LastDrawableNodeIndex(prediction.Nodes, anchor, null));
    }

    [Fact]
    public void Display_horizon_is_always_one_revolution_on_closed_orbit()
    {
        // Тикет 63: на замкнутой орбите отображаемый горизонт — всегда период. Экранная
        // ветка длиннее периода означает, что орбита целиком видна: повторные витки
        // накладываются сами на себя и становятся шумом (bug report 2). Незамкнутая орбита
        // отображаемого горизонта не имеет — гипербола рисуется целиком.
        Assert.Equal(524d * 86_400, ForecastHorizon.DisplayHorizonSec(524d * 86_400));
        Assert.Null(ForecastHorizon.DisplayHorizonSec(null));
    }

    [Fact]
    public void Closed_orbit_period_for_state_matches_current_orbit()
    {
        // Тикет 64: фасад для текущего состояния корабля обязан давать тот же период,
        // что орбита снимка — база для горизонта плановой линии по финальной орбите.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var ship = Assert.Single(simulation.Snapshot().Ships);
        var periodNullable = ship.Orbit.PeriodSec;
        Assert.NotNull(periodNullable);

        Assert.Equal(
            periodNullable!.Value,
            simulation.ClosedOrbitPeriodSecForState(ship.State, simulation.GameTimeSec)!.Value,
            3);
    }

    [Fact]
    public void Closed_orbit_period_for_state_tracks_the_final_orbit_of_a_planned_burn()
    {
        // Тикет 64: маневр поднимает орбиту — период, вычисленный по финальному узлу
        // планового прогноза, больше периода текущей орбиты.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var currentPeriodSec = Assert.Single(simulation.Snapshot().Ships).Orbit.PeriodSec;
        Assert.NotNull(currentPeriodSec);
        simulation.Submit(ShipOrders.Burn(1500, preset: "prograde"));

        var prediction = simulation.PredictShip(ShipOrders.Player, 6 * HourSec);
        var last = prediction.Nodes[^1];
        var finalPeriodSec = simulation.ClosedOrbitPeriodSecForState(last.State, last.GameTimeSec);

        Assert.NotNull(finalPeriodSec);
        Assert.True(
            finalPeriodSec > currentPeriodSec!.Value * 1.2,
            $"Период финальной орбиты {finalPeriodSec:0} с не вырос из текущего {currentPeriodSec:0} с.");
    }

    [Fact]
    public void Closed_orbit_period_for_state_is_null_on_an_escape_trajectory()
    {
        // Тикет 64: незамкнутая орбита (истинный уход от Солнца) — фасад возвращает null,
        // интерфейс рисует линию целиком. Скорость искусственно повышена в 5 раз: при 1 а.е.
        // это заведомо выше солнечной параболической, а запас характеристик корабля (~5 км/с)
        // солнечную параболу не достижим, поэтому состояние собирается клоном.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var baseState = Assert.Single(simulation.Snapshot().Ships).State;
        var escapeState = baseState with
        {
            Motion = new ProbeState(
                baseState.Motion.PositionM,
                baseState.Motion.VelocityMS * 5),
        };

        Assert.Null(simulation.ClosedOrbitPeriodSecForState(escapeState, simulation.GameTimeSec));
    }

    [Fact]
    public void Revolution_period_from_anchor_matches_orbit_period_on_a_live_prediction()
    {
        // Тикет 101, требование 2: отображаемый период меряется по самим узлам численного
        // прогноза — первое повторное прохождение долготы якоря, без кеплеровской оценки.
        // Живая рамка Солнца в тесте не используется: год игрового времени околоземного
        // эпицикла — миллионы шагов интегратора, численный период на живой линии проверяем
        // в рамке Земли (период ~1,5 ч); солнечный случай покрывают синтетика и кадры.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var ship = Assert.Single(simulation.Snapshot().Ships);
        var periodSec = ship.Orbit.PeriodSec;
        Assert.NotNull(periodSec);

        var prediction = simulation.PredictShip(ShipOrders.Player, periodSec!.Value * 1.05);

        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        var numericPeriodSec = ForecastHorizon.RevolutionPeriodSecFromAnchor(
            prediction.Nodes, prediction.AnchorGameTimeSec);

        Assert.NotNull(numericPeriodSec);
        Assert.InRange(numericPeriodSec!.Value, periodSec.Value * 0.99, periodSec.Value * 1.01);
    }

    [Fact]
    public void Revolution_period_from_anchor_is_null_without_a_covered_revolution()
    {
        // Тикет 101: покрытие прогноза короче витка — пересечения нет, null
        // (линия рисуется целиком, интерфейс обязан продлить расчёт).
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var periodSec = Assert.Single(simulation.Snapshot().Ships).Orbit.PeriodSec;
        Assert.NotNull(periodSec);

        var prediction = simulation.PredictShip(ShipOrders.Player, periodSec!.Value * 0.5);

        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
        Assert.Null(ForecastHorizon.RevolutionPeriodSecFromAnchor(
            prediction.Nodes, prediction.AnchorGameTimeSec));
    }

    [Fact]
    public void Revolution_period_from_anchor_interpolates_a_synthetic_revolution()
    {
        // Тикет 101: на синтетической окружности (шаг 600 с, период сутки) численный период —
        // линейная интерполяция пересечения якорной долготы; на раскручивающейся спирали,
        // не замкнувшей виток, пересечения нет.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var state = Assert.Single(simulation.Snapshot().Ships).State;
        const double periodSec = 86_400;
        const double radiusM = 1_000_000;
        var startAngleRad = 0.3;

        List<ShipPredictionNode> Circle()
        {
            var nodes = new List<ShipPredictionNode>();
            for (var index = 0; index <= 200; index++)
            {
                var t = index * 600d;
                var angle = startAngleRad + 2 * Math.PI * t / periodSec;
                nodes.Add(new ShipPredictionNode(
                    t,
                    state,
                    new Vec2(radiusM * Math.Cos(angle), radiusM * Math.Sin(angle)),
                    "sun"));
            }

            return nodes;
        }

        var circle = Circle();
        var numericPeriodSec = ForecastHorizon.RevolutionPeriodSecFromAnchor(circle, 0);
        Assert.NotNull(numericPeriodSec);
        Assert.Equal(periodSec, numericPeriodSec!.Value, 1);

        var shortArc = Circle().Take(120).ToList();
        Assert.Null(ForecastHorizon.RevolutionPeriodSecFromAnchor(shortArc, 0));

        var spiral = new List<ShipPredictionNode>();
        for (var index = 0; index <= 200; index++)
        {
            var t = index * 600d;
            var angle = startAngleRad + 0.9 * t / periodSec;
            var radius = radiusM * (1 + t / periodSec);
            spiral.Add(new ShipPredictionNode(
                t,
                state,
                new Vec2(radius * Math.Cos(angle), radius * Math.Sin(angle)),
                "sun"));
        }

        Assert.Null(ForecastHorizon.RevolutionPeriodSecFromAnchor(spiral, 0));
    }

    /// <summary>
    /// Сравнение состояний по полям: запись ShipState сравнивает массивы баков и порядка баков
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
