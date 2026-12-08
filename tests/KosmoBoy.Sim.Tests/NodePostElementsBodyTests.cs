using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Тело элементов орбиты «после узла» (тикет 140): правило одного выбора тела —
/// тело-кандидат доминирующее в точке узла; замкнутая орбита вокруг кандидата — оно и есть
/// тело элементов, незамкнутая (узел выводит из сферы влияния) — элементы относительно
/// звезды. Тело рамки узла (тикеты 137–138) на выбор тела элементов не влияет.
/// </summary>
public sealed class NodePostElementsBodyTests
{
    private const double HorizonSec = 10_000;
    private const double NodeTimeSec = 2000;

    /// <summary>Мир сценария «ship-korvet»: игрок «Корвет» на низкой орбите Земли.</summary>
    private static Simulation KorvetScenario()
    {
        var world = SandboxScenario.Load("ship-korvet");
        return Simulation.Create(world, SandboxScenario.Seed, SimulationConfig.Default);
    }

    /// <summary>Два корвета: игрок на гелиоцентрической орбите (1 а. е.), противник у Земли.</summary>
    private static Simulation HelioScenario()
    {
        var scenario = SensorScenarios.TwoShips(
            "node-post-elements-body",
            SensorScenarios.Orbit(null, 1.496e11, 0, 0, 1),
            SensorScenarios.Orbit("earth", 1e7, 0, 0, 0));
        return Simulation.Create(scenario, SandboxScenario.Seed);
    }

    private static NodePlanSolution Resolved(
        Simulation simulation, double dvAlongMS, string? frameBodyId)
    {
        var ballistic = simulation.PredictShipBallistic(
            ShipOrders.Player, HorizonSec, frameBodyId: frameBodyId);
        return simulation.ResolveNodePlan(
            ShipOrders.Player, ballistic, simulation.GameTimeSec, NodeTimeSec, dvAlongMS, 0)!;
    }

    [Fact]
    public void Small_dv_with_sun_frame_body_keeps_planetocentric_elements()
    {
        // Узел +50 м/с «вдоль» при теле рамки Солнце (гелиоцентрический вид): корабль
        // остаётся привязан к Земле — элементы планетоцентрические, а не гелиоцентрические.
        var solution = Resolved(KorvetScenario(), 50, frameBodyId: "sun");
        Assert.Equal("sun", solution.Frame.BodyId);
        Assert.Equal("earth", solution.ElementsBodyId);
        Assert.Equal(NodeOrbitKind.Ellipse, solution.PostElements.Kind);
        // Перицентр — радиус низкой орбиты Земли, порядка 6 678 км, не «1 а. е.».
        Assert.True(solution.PostElements.PeriapsisRadiusM is > 6.3e6 and < 7.4e6,
            $"Перицентр {solution.PostElements.PeriapsisRadiusM:R} м вместо низкой орбиты Земли.");
    }

    [Fact]
    public void Escape_dv_with_sun_frame_body_gives_star_elements()
    {
        // Узел с Δv больше скорости освобождения: гипербола вокруг Земли — элементы
        // относительно звезды (гелиоцентрическая переходная орбита).
        var solution = Resolved(KorvetScenario(), 4000, frameBodyId: "sun");
        Assert.Equal("sun", solution.Frame.BodyId);
        Assert.Equal("sun", solution.ElementsBodyId);
        Assert.Equal(NodeOrbitKind.Ellipse, solution.PostElements.Kind);
        Assert.True(solution.PostElements.PeriapsisRadiusM > 1e10,
            $"Перицентр {solution.PostElements.PeriapsisRadiusM:R} м вместо гелиоцентрической орбиты.");
    }

    [Fact]
    public void Escape_dv_with_planet_frame_body_also_gives_star_elements()
    {
        // Тело рамки — Земля (планетный уровень): правило то же, незамкнутая орбита вокруг
        // Земли — элементы относительно звезды.
        var solution = Resolved(KorvetScenario(), 4000, frameBodyId: "earth");
        Assert.Equal("earth", solution.Frame.BodyId);
        Assert.Equal("sun", solution.ElementsBodyId);
        Assert.Equal(NodeOrbitKind.Ellipse, solution.PostElements.Kind);
        Assert.True(solution.PostElements.PeriapsisRadiusM > 1e10);
    }

    [Fact]
    public void Small_dv_from_heliocentric_orbit_keeps_star_body()
    {
        // Корабль на гелиоцентрической орбите: доминирующее тело — звезда, замкнутый эллипс
        // вокруг неё — тело элементов звезда.
        var solution = Resolved(HelioScenario(), 50, frameBodyId: "sun");
        Assert.Equal("sun", solution.Frame.BodyId);
        Assert.Equal("sun", solution.ElementsBodyId);
        Assert.Equal(NodeOrbitKind.Ellipse, solution.PostElements.Kind);
    }
}
