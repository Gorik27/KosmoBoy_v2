using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Тело рамки линий прогноза по узлу (тикет 82, решения тикета 80): рамка назначается каждому
/// узлу на его время, стык на границе доминирования уточняется делением пополам до 0,1 с,
/// гелиоцентрический уровень вида держит звезду до первого входа в доминирование планеты,
/// а потолок гиперболы больше не подрезается выходом из доминирования планеты.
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
    public void PerNode_frames_follow_the_dominant_body_on_planet_level()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        var prediction = simulation.PredictShip(ShipOrders.Player, 5685, frameMode: ShipForecastFrameMode.PerNode);

        // Низкая орбита: доминирование Земли не меняется, рамка каждого узла — Земля,
        // стыков нет; относительные положения остаются орбитой постоянного радиуса.
        Assert.All(prediction.Nodes, node => Assert.Equal("earth", node.FrameBodyId));
        Assert.DoesNotContain(prediction.Nodes, node => node.IsFrameJunction);
        Assert.All(
            prediction.Nodes,
            node => Assert.True(
                Math.Abs(node.RelativePositionM.Length - 6_678_000) <= 10,
                $"Radius relative to Earth is {node.RelativePositionM.Length:0.###} m."));
    }

    [Fact]
    public void Anchor_mode_keeps_a_single_frame_for_the_whole_line()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);

        var prediction = simulation.PredictShip(ShipOrders.Player, 5685);

        Assert.All(prediction.Nodes, node => Assert.Equal(prediction.FrameBodyId, node.FrameBodyId));
        Assert.Equal("earth", prediction.FrameBodyId);
        Assert.DoesNotContain(prediction.Nodes, node => node.IsFrameJunction);
    }

    [Fact]
    public void PerNode_line_splits_at_dominance_boundary_with_refined_junction()
    {
        var simulation = StretchedEarthOrbit();
        const double HorizonSec = 600_000;

        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameMode: ShipForecastFrameMode.PerNode);

        // Первый стык: рамка меняется Земля → Солнце; стыковой узел — общая точка сегментов.
        var junctionIndex = IndexOfJunction(prediction);
        Assert.True(junctionIndex > 0, "Линия не нашла стыкового узла на границе доминирования.");
        var junction = prediction.Nodes[junctionIndex];
        Assert.Equal("sun", junction.FrameBodyId);
        Assert.Equal("earth", prediction.Nodes[junctionIndex - 1].FrameBodyId);
        Assert.True(prediction.Nodes.Count > junctionIndex + 1);

        // Точность стыка: доминирование вдоль траектории меняется в пределах секунд от
        // стыкового узла. Проверяем прогоном мира (детерминированный полёт совпадает
        // с предрасчётом): за 2 с до стыка — Земля, через 2 с после — Солнце.
        AssertDominanceAt(junction.GameTimeSec - 2, "earth");
        AssertDominanceAt(junction.GameTimeSec + 2, "sun");

        // Сегменты не пересекают смену рамки: у каждого — одна рамка; соседние сегменты
        // с разными рамками стыкуются на узле-стыке.
        Assert.Contains(prediction.Segments, segment => segment.FrameBodyId == "earth");
        Assert.Contains(prediction.Segments, segment => segment.FrameBodyId == "sun");
        for (var index = 1; index < prediction.Segments.Count; index++)
        {
            var previousSegment = prediction.Segments[index - 1];
            var segment = prediction.Segments[index];
            if (!string.Equals(previousSegment.FrameBodyId, segment.FrameBodyId, StringComparison.Ordinal))
            {
                Assert.True(
                    prediction.Nodes[segment.StartIndex].IsFrameJunction,
                    "Смена рамки между сегментами без стыкового узла.");
            }
        }
    }

    private static int IndexOfJunction(ShipPrediction prediction)
    {
        for (var index = 0; index < prediction.Nodes.Count; index++)
        {
            if (prediction.Nodes[index].IsFrameJunction)
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Доминирующее тело у корабля в заданный момент прогона: мир доводится до момента
    /// свежей симуляцией того же сценария (прогноз и полёт совпадают в пределах метров).
    /// </summary>
    private static void AssertDominanceAt(double timeSec, string expectedBodyId)
    {
        var simulation = Simulation.Create(StretchedEarthWorld(), SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(simulation, timeSec);
        // Первая сторона — игрок, чья орбита вытянута; вражеский корабль на солнечной орбите
        // в этих проверках не участвует.
        var ship = simulation.Snapshot().Ships[0];
        Assert.Equal(expectedBodyId, simulation.DominantBodyAt(ship.State.Motion.PositionM).Id);
    }

    [Fact]
    public void Helio_view_keeps_parking_phase_in_star_frame_until_first_entry()
    {
        var simulation = StretchedEarthOrbit();
        const double HorizonSec = 600_000;

        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameMode: ShipForecastFrameMode.Helio);

        // Якорь внутри доминирования Земли (парковочная фаза при уходе): до первого входа
        // в доминирование планеты все узлы — в звезде, в том числе внутри доминирования Земли.
        var junctionIndex = IndexOfJunction(prediction);
        Assert.True(junctionIndex > 0, "Гелио-линия не нашла входа в доминирование планеты.");
        for (var index = 0; index < junctionIndex; index++)
        {
            Assert.Equal("sun", prediction.Nodes[index].FrameBodyId);
        }

        // Вход — смена доминирования со звезды на планету: после стыка действует правило по узлу.
        Assert.Equal("earth", prediction.Nodes[junctionIndex].FrameBodyId);
    }

    [Fact]
    public void Helio_view_flyby_switches_frames_twice_entry_and_exit()
    {
        var simulation = StretchedEarthOrbit();
        // Виток вытянутой орбиты ~10,3 сут: горизонт покрывает вход (звезда → планета),
        // выход (планета → звезда) и повторный вход у следующего перицентра (звезда → планета)
        // — двойную смену рамки пролёта мимо планеты (тикет 82, решения 80: после входа
        // действует правило по узлу).
        const double HorizonSec = 1_600_000;

        var prediction = simulation.PredictShip(ShipOrders.Player, HorizonSec, frameMode: ShipForecastFrameMode.Helio);

        var junctions = prediction.Nodes
            .Select((node, index) => (node, index))
            .Where(pair => pair.node.IsFrameJunction)
            .ToList();
        Assert.True(junctions.Count >= 3, $"Ожидалось не меньше трёх стыков (вход-выход-вход), найдено {junctions.Count}.");

        // Чередование рамок: земля → солнце → земля …, каждый стык — первый узел новой рамки.
        for (var j = 1; j < junctions.Count; j++)
        {
            var previous = prediction.Nodes[junctions[j - 1].index].FrameBodyId;
            var current = prediction.Nodes[junctions[j].index].FrameBodyId;
            Assert.NotEqual(previous, current);
            Assert.Equal(
                prediction.Nodes[junctions[j].index - 1].FrameBodyId,
                previous);
        }

        // До первого стыка — парковка в звезде (правило Helio), дальше — по узлу.
        Assert.Equal("sun", prediction.Nodes[0].FrameBodyId);
    }

    [Fact]
    public void Helio_escape_stays_in_star_frame_and_extends_beyond_dominance()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(13_000));
        // Прожиг на НОО: через ~16 минут корабль уходит с орбиты Земли на солнечную гиперболу.
        SandboxScenario.AdvanceThrough(simulation, 1200);

        var prediction = simulation.PredictShip(
            ShipOrders.Player,
            10 * 86400,
            frameMode: ShipForecastFrameMode.Helio);

        // Парковка при уходе на гелиовиде остаётся в звезде; выход из доминирования Земли
        // рамку не меняет и линию не обрывает: расчёт дотягивает до горизонта.
        Assert.All(prediction.Nodes, node => Assert.Equal("sun", node.FrameBodyId));
        Assert.DoesNotContain(prediction.Nodes, node => node.IsFrameJunction);
        Assert.Equal(PredictionStop.ReachedHorizon, prediction.Stop);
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
