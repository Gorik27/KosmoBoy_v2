using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Тело рамки линий прогноза — функция уровня вида, передаваемая идентификатором тела
/// (тикет 93, решения тикета 92): без явного тела — якорное правило (доминирующее тело
/// на момент якоря, без правила энергии), с явным телом — вся линия в одной рамке;
/// смена тела рамки — RebaseFrameBody по эфемеридам, без переинтегрирования.
/// </summary>
public sealed class ShipForecastFrameTests
{
    private const double HourSec = 3600;

    /// <summary>Вытянутая околоземная орбита: доминирование меняется Земля ↔ Солнце за виток.</summary>
    private static Simulation StretchedEarthOrbit() => Simulation.Create(StretchedEarthWorld(), SandboxScenario.Seed);

    private static WorldDefinition StretchedEarthWorld()
    {
        return SensorScenarios.TwoShips(
            "forecast-frame-node",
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
    }

    [Fact]
    public void Anchor_rule_keeps_the_dominant_body_at_anchor_without_energy_rule()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(13_000));
        // Прожиг на НОО: корабельная орбита гиперболическая (удельная энергия > 0),
        // но в момент якоря доминирует Земля — якорное правило энергии не знает.
        SandboxScenario.AdvanceThrough(simulation, 1200);

        var prediction = simulation.PredictShip(ShipOrders.Player, 10 * 86400);

        // Рамка — Земля на момент якоря; энергетическое правило ухода рамку не меняет:
        // вся линия, включая межпланетный участок, остаётся в системе Земли.
        Assert.Equal("earth", prediction.FrameBodyId);
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
    }

    [Fact]
    public void Explicit_frame_body_keeps_both_lines_in_a_single_frame()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(13_000));
        SandboxScenario.AdvanceThrough(simulation, 1200);

        var computed = simulation.PredictShip(ShipOrders.Player, 10 * 86400, frameBodyId: "earth");
        var ballistic = simulation.PredictShipBallistic(ShipOrders.Player, 10 * 86400, frameBodyId: "earth");

        // Уход из доминирования Земли рамку не меняет: обе линии целиком в Земле —
        // ни смены рамки на звезду, ни стыковых узлов.
        Assert.Equal("earth", computed.FrameBodyId);
        Assert.Equal("earth", ballistic.FrameBodyId);
        Assert.Equal(PredictionStop.ReachedHorizon, computed.Stop);
    }

    [Fact]
    public void Helio_frame_id_keeps_the_whole_line_in_the_star_frame()
    {
        var simulation = StretchedEarthOrbit();
        const double HorizonSec = 1_600_000;

        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "sun");

        // Гелио-рамка держит звезду на всей линии: виток вытянутой орбиты меняет
        // доминирование Земля ↔ Солнце несколько раз — рамку это не двигает.
        Assert.Equal("sun", prediction.FrameBodyId);
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
    }

    [Fact]
    public void Line_stays_in_one_frame_across_dominance_boundary()
    {
        var simulation = StretchedEarthOrbit();
        const double HorizonSec = 600_000;

        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "earth");

        // На границе доминирования (Земля → Солнце внутри горизонта) линия остаётся
        // единым рядом в одной рамке: стыковых узлов и смены сегментов по рамке нет.
        Assert.Equal("earth", prediction.FrameBodyId);
        Assert.All(prediction.Segments, segment => Assert.True(segment.NodeCount > 0));
    }

    [Fact]
    public void Star_to_planet_rebase_keeps_the_same_world_node_positions()
    {
        // Тикет 132: смена якоря планетного уровня меняет тело рамки «звезда → планета».
        // Перебаза узлов по эфемеридам даёт те же мировые положения.
        var simulation = StretchedEarthOrbit();
        const double HorizonSec = 600_000;

        var sun = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "sun");
        // Узлы кэша перебаза мутирует на месте: копия до второго запроса.
        var sunNodes = sun.Nodes
            .Select(node => (node.GameTimeSec, node.State.Motion.PositionM, node.RelativePositionM))
            .ToList();

        var earth = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "earth");

        Assert.Equal("earth", earth.FrameBodyId);
        Assert.Equal(sunNodes.Count, earth.Nodes.Count);
        for (var index = 0; index < earth.Nodes.Count; index++)
        {
            var before = sunNodes[index];
            var after = earth.Nodes[index];
            Assert.Equal(before.GameTimeSec, after.GameTimeSec, 9);
            Assert.Equal(before.PositionM.X, after.State.Motion.PositionM.X, 6);
            Assert.Equal(before.PositionM.Y, after.State.Motion.PositionM.Y, 6);
        }

        // Перебаза реальна: планета движется относительно звезды, относительные
        // положения узлов различаются.
        Assert.NotEqual(sunNodes[^1].RelativePositionM, earth.Nodes[^1].RelativePositionM);
    }

    [Fact]
    public void Frame_change_rebases_nodes_without_reintegration()
    {
        var simulation = StretchedEarthOrbit();
        const double HorizonSec = 600_000;

        var earth = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "earth");
        var earthNodes = earth.Nodes
            .Select(node => (node.GameTimeSec, node.State.Motion.PositionM, node.RelativePositionM))
            .ToList();

        var sun = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameBodyId: "sun");

        // Смена рамки — RebaseFrameBody: то же число узлов, те же моменты и абсолютные
        // положения (траектория не переинтегрирована), относительные — от новой рамки.
        Assert.Equal("sun", sun.FrameBodyId);
        Assert.Equal(earthNodes.Count, sun.Nodes.Count);
        for (var index = 0; index < sun.Nodes.Count; index++)
        {
            var before = earthNodes[index];
            var after = sun.Nodes[index];
            Assert.Equal(before.GameTimeSec, after.GameTimeSec, 9);
            Assert.Equal(before.PositionM.X, after.State.Motion.PositionM.X, 6);
            Assert.Equal(before.PositionM.Y, after.State.Motion.PositionM.Y, 6);
        }

        // Перебазирование реально: последний узел Земли и Солнца — разные точки отсчёта
        // (звезда покоится в нуле, поэтому солнечное относительное положение — мировое).
        Assert.NotEqual(earthNodes[^1].RelativePositionM, sun.Nodes[^1].RelativePositionM);
    }

    [Fact]
    public void Hyperbolic_ceiling_is_not_clipped_by_planet_dominance()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        // Корабль внутри доминирования Земли: прежний код возвращал оценку выхода из сферы
        // (~миллионы секунд), теперь потолок — только гиперболический максимум (тикет 82).
        Assert.Equal(
            SimulationConfig.Default.ShipPredictionHyperbolicHorizonMaxSec,
            simulation.HyperbolicForecastCeilingSec(ShipOrders.Player));
    }
}
