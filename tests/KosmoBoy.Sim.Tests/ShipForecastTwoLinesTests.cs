using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Две прогнозируемые траектории корабля (тикет 58): баллистическая — по текущей скорости без
/// отложенных приказов, расчётная — с ними. Совпадают (приказов нет) — расчётная не строится.
/// Тело рамки обеих линий задаёт вызывающий по уровню вида (тикет 59); без явного тела —
/// прежнее якорное правило (доминирующее тело корабля на момент якоря).
/// </summary>
public sealed class ShipForecastTwoLinesTests
{
    private const double HourSec = 3600;

    [Fact]
    public void Ballistic_producer_rebuilds_the_arc_when_the_burn_starts_after_the_cache_was_built()
    {
        // Дефект тикета 61: продюсер скользил по кэшу, построенному до начала прожига
        // (поколение поднимается при принятии приказа, фаза тогда ещё Waiting), и баллистическая
        // линия навсегда держала до-прожиговую дугу будущего — «вокруг планеты» даже после ухода.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(5_700));
        // Маневр принят (поколение поднято), фаза Waiting/Turning: прожиг ещё не идёт.
        SandboxScenario.AdvanceThrough(simulation, 10);
        var producer = new ShipForecastProducer();
        const string Hash = "two-lines-hash";
        var preJob = simulation.CaptureBallisticShipForecastJob(
            ShipOrders.Player, 2 * HourSec, Hash, frameBodyId: "earth");
        _ = producer.Produce(preJob);

        // Середина прожига: та же генерация, тот же продюсер — кэш скользит, а не пересобирается.
        SandboxScenario.AdvanceThrough(simulation, 1500);
        var state = Assert.Single(
            simulation.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State;
        Assert.True(state.Maneuver is { Phase: ManeuverPhase.Burning }, "Ожидалась середина прожига.");
        var midJob = simulation.CaptureBallisticShipForecastJob(
            ShipOrders.Player, 2 * HourSec, Hash, frameBodyId: "earth");
        var slid = producer.Produce(midJob);
        var fresh = new ShipForecastProducer().Produce(midJob);

        Assert.Equal("earth", slid.FrameBodyId);
        Assert.Equal("earth", fresh.FrameBodyId);
        // Обе линии стартуют из одного состояния с идущим прожигом, значит их концы (в одной
        // земной рамке) обязаны совпадать. Залипший до-прожиговой coast даёт расхождение в
        // десятки тысяч километров.
        var gapM = slid.Nodes[^1].RelativePositionM.DistanceTo(fresh.Nodes[^1].RelativePositionM);
        Assert.True(gapM <= 1000, $"Скользящая баллистика разошлась со свежей на {gapM:0} м к концу горизонта.");
    }

    [Fact]
    public void Ballistic_line_during_burn_is_a_coast_and_differs_from_the_planned_line()
    {
        // Тикет 62: баллистическая линия учитывает только ускорение, накопленное к якорю.
        // Идущий прожиг стрипается вместе с будущими фазами: линия — чистый coast из текущего
        // состояния, без продолжения тяги, поэтому линии во время прожига различны.
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(5_700));
        SandboxScenario.AdvanceThrough(simulation, 1_510);
        var ship = Assert.Single(
            simulation.Snapshot().Ships,
            candidate => candidate.State.Side == ShipOrders.Player).State;
        Assert.True(ship.Maneuver is { Phase: ManeuverPhase.Burning }, "Ожидался идущий прожиг.");

        var ballistic = simulation.PredictShipBallistic(ShipOrders.Player, 1_200);
        var planned = simulation.PredictShip(ShipOrders.Player, 1_200, stepBudget: null);

        // Ни грамма топлива за баллистическую линию: остаток прожига в неё не входит.
        var anchorFillKg = ballistic.Nodes[0].State.Tanks.Sum(tank => tank.FillKg);
        var ballisticFillKg = ballistic.Nodes[^1].State.Tanks.Sum(tank => tank.FillKg);
        Assert.Equal(anchorFillKg, ballisticFillKg);

        // Расчётная линия продолжает прожиг и потому тратит топливо и уходит от баллистической.
        var plannedFillKg = planned.Nodes[^1].State.Tanks.Sum(tank => tank.FillKg);
        Assert.True(plannedFillKg < anchorFillKg, "Расчётная линия не продолжила прожиг.");
        var gapM = ballistic.Nodes[^1].State.Motion.PositionM.DistanceTo(
            planned.Nodes[^1].State.Motion.PositionM);
        Assert.True(gapM > 1000, $"Линии совпали во время прожига: расхождение {gapM:0} м.");
    }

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
    public void StripPlannedOrders_during_a_burn_leaves_a_pure_coast_state()
    {
        // Тикет 62, ядро механизма: идущий прожиг стрипается, как и будущие фазы, —
        // баллистическая линия стартует из состояния «тяга прекратилась на якоре».
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(5_700));
        SandboxScenario.AdvanceThrough(simulation, 1_510);
        var midBurn = Assert.Single(
            simulation.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State;
        Assert.True(midBurn.Maneuver is { Phase: ManeuverPhase.Burning }, "Ожидалась середина прожига.");

        var coast = ShipForecastBuilder.StripPlannedOrders(midBurn);
        Assert.Null(coast.Maneuver);
        Assert.Null(coast.Manual);
        Assert.Equal(midBurn.Motion, coast.Motion);
        Assert.Equal(midBurn.Tanks, coast.Tanks);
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
    public void Forecast_lines_use_the_explicit_view_level_frame_body()
    {
        // Корабль на околоземной орбите 2·10⁸ м с приказом разгона. Явное тело рамки задаётся
        // вызывающим по уровню вида (тикет 59): гелиоцентрический уровень — Солнце, и обе
        // линии обязаны взять его, а не якорное правило. Без явного тела — прежнее якорное
        // правило: доминирующее тело корабля (Земля — орбита замкнутая, энергия отрицательна).
        var scenario = SensorScenarios.TwoShips(
            "forecast-view-level-frame",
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

        const double HorizonSec = 4 * HourSec;
        // Публикация — живое представление кэша: смена рамки перебазирует уже опубликованные
        // узлы, поэтому солнечный срез фиксируем до прогноза в якорной рамке (порядок важен).
        var plannedSun = simulation.PredictShip(
            ShipOrders.Player,
            HorizonSec,
            stepBudget: null,
            frameBodyId: "sun");
        var sunLastRelative = plannedSun.Nodes[^1].RelativePositionM;
        var ballisticSun = simulation.PredictShipBallistic(
            ShipOrders.Player,
            HorizonSec,
            frameBodyId: "sun");
        var plannedDefault = simulation.PredictShip(ShipOrders.Player, HorizonSec, stepBudget: null);
        var ballisticDefault = simulation.PredictShipBallistic(ShipOrders.Player, HorizonSec);

        Assert.True(simulation.HasPlannedOrders(ShipOrders.Player));
        Assert.Equal("sun", plannedSun.FrameBodyId);
        Assert.Equal("sun", ballisticSun.FrameBodyId);
        Assert.Equal("earth", plannedDefault.FrameBodyId);
        Assert.Equal("earth", ballisticDefault.FrameBodyId);

        // Смена рамки реальна, а не формальна: относительные положения узлов разные.
        Assert.NotEqual(sunLastRelative, plannedDefault.Nodes[^1].RelativePositionM);

        // Неизвестное тело — ошибка аргумента, а не молчаливое якорное правило.
        Assert.Throws<ArgumentException>(
            () => simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "moon"));
    }

    [Fact]
    public void Anchor_node_gives_the_ship_world_position_in_any_frame()
    {
        // Система отсчёта «покоящегося тела» (тикет 59): узел хранит ship(t) − frameBody(t),
        // поэтому прибавление положения тела рамки обязано давать мировую позицию корабля.
        // Звезда покоится в начале координат, так что в солнечной рамке относительное положение
        // узла — сразу мировая позиция; сверяем с свободным полётом без приказов.
        var scenario = SensorScenarios.TwoShips(
            "forecast-frame-world-position",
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
        const double HorizonSec = 4 * HourSec;
        var simulation = Simulation.Create(scenario, SandboxScenario.Seed);
        var prediction = simulation.PredictShip(
            ShipOrders.Player,
            HorizonSec,
            frameBodyId: "sun");

        // Якорный узел — мировая позиция корабля на момент снимка (сценарий с двумя кораблями,
        // берём корабль игрока).
        var shipNow = Assert.Single(
            simulation.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State.Motion.PositionM;
        var anchorErrorM = prediction.Nodes[0].RelativePositionM.DistanceTo(shipNow);
        Assert.True(anchorErrorM <= 1, $"Якорный узел солнечной рамки разошёлся с кораблём на {anchorErrorM:0.###} м.");

        // Финальный узел — мировая позиция корабля в конце свободного полёта той же длительности.
        var freeFlight = Simulation.Create(scenario, SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(freeFlight, HorizonSec);
        var shipEnd = Assert.Single(
            freeFlight.Snapshot().Ships,
            ship => ship.State.Side == ShipOrders.Player).State.Motion.PositionM;
        var endErrorM = prediction.Nodes[^1].RelativePositionM.DistanceTo(shipEnd);
        Assert.True(endErrorM <= 100, $"Конец линии солнечной рамки разошёлся со свободным полётом на {endErrorM:0.###} м.");

        // В рамке Земли те же узлы — другие числа (перебазирование по эфемеридам реально),
        // но их количество и покрытие не меняются.
        var sunLastRelative = prediction.Nodes[^1].RelativePositionM;
        var earthFrame = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "earth");
        Assert.Equal("earth", earthFrame.FrameBodyId);
        Assert.Equal(prediction.Nodes.Count, earthFrame.Nodes.Count);
        Assert.NotEqual(sunLastRelative, earthFrame.Nodes[^1].RelativePositionM);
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
        var planned = simulation.PredictShip(ShipOrders.Player, HourSec, stepBudget: null);
        var ballistic = simulation.PredictShipBallistic(ShipOrders.Player, HourSec);

        Assert.False(simulation.HasPlannedOrders(ShipOrders.Player));
        Assert.Equal(ballistic.FrameBodyId, planned.FrameBodyId);
        var errorM = planned.Nodes[^1].State.Motion.PositionM.DistanceTo(
            ballistic.Nodes[^1].State.Motion.PositionM);
        Assert.True(errorM <= 100, $"Линии разошлись после завершения маневра на {errorM:0.###} м.");
    }
}
