using KosmoBoy.Content;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Тесты каталога тел ядра (тикет 124): один поиск тела по идентификатору, одно место свёртки
/// «звезда или планета». Обязательный поиск бросает ArgumentException с единым английским
/// сообщением; поиск без ошибки возвращает null; состояние звезды — покой в начале координат,
/// планеты — эфемериды; доминирующее тело совпадает с Simulation.DominantBodyAt.
/// </summary>
public sealed class BodyCatalogTests
{
    private const double HourSec = 3600;

    /// <summary>Карта «звезда + камень»: звезда «sun», планета «rock» на круговой орбите.</summary>
    private const string CatalogSystemJson =
        """
        {
          "format_version": 1,
          "id": "catalog-test",
          "name": "Звезда и камень",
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

    private static readonly StarSystemDefinition System = StarSystemDefinition.Parse(CatalogSystemJson);

    private static BodyCatalog Catalog() => new(System, System.CreateEphemeris(), 0);

    /// <summary>Низкая околоземная орбита: доминирующее тело — Земля (якорное правило).</summary>
    private static Simulation CircularEarthOrbit() => Simulation.Create(
        SensorScenarios.TwoShips(
            "body-catalog",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: 7e6,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 0),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1)),
        SandboxScenario.Seed);

    // ——— обязательный поиск ———

    [Fact]
    public void Require_star_returns_body_without_ephemeris_index()
    {
        var body = Catalog().Require("sun");

        Assert.Equal("sun", body.Id);
        Assert.Null(body.EphemerisIndex);
    }

    [Fact]
    public void Require_planet_returns_body_with_ephemeris_index()
    {
        var body = Catalog().Require("rock");

        Assert.Equal("rock", body.Id);
        Assert.Equal(0, body.EphemerisIndex);
    }

    [Fact]
    public void Require_unknown_id_throws_with_body_and_system_ids()
    {
        var exception = Assert.Throws<ArgumentException>(() => Catalog().Require("nope"));

        Assert.StartsWith("Unknown body id 'nope' in system 'catalog-test'.", exception.Message);
    }

    // ——— поиск без ошибки ———

    [Fact]
    public void Find_null_id_returns_null()
    {
        Assert.Null(Catalog().Find(null));
    }

    [Fact]
    public void Find_unknown_id_returns_null()
    {
        Assert.Null(Catalog().Find("nope"));
    }

    // ——— состояние тела на игровой момент ———

    [Fact]
    public void Star_state_is_rest_at_origin_at_any_time()
    {
        var catalog = Catalog();
        var body = catalog.Require("sun");

        foreach (var gameTimeSec in new[] { 0.0, HourSec, 1e7 })
        {
            var state = catalog.StateAt(body, gameTimeSec);
            Assert.Equal(Vec2.Zero, state.PositionM);
            Assert.Equal(Vec2.Zero, state.VelocityMS);
        }
    }

    [Fact]
    public void Planet_state_at_current_time_matches_world_snapshot()
    {
        var simulation = CircularEarthOrbit();
        var catalog = simulation.Catalog;
        var snapshot = simulation.Snapshot();
        var earth = snapshot.Bodies.Single(body => body.Id == "earth");

        var state = catalog.StateAt(catalog.Require("earth"), simulation.GameTimeSec);

        Assert.Equal(earth.PositionM, state.PositionM);
    }

    // ——— доминирующее тело ———

    [Fact]
    public void Dominant_body_near_planet_is_planet_and_at_star_is_star()
    {
        var catalog = Catalog();
        var rockPositionM = catalog.StateAt(catalog.Require("rock"), 0).PositionM;

        Assert.Equal("rock", catalog.DominantBodyAt(rockPositionM, 0).Id);
        Assert.Equal("sun", catalog.DominantBodyAt(Vec2.Zero, 0).Id);
    }

    [Fact]
    public void Dominant_body_matches_simulation_for_several_points()
    {
        var simulation = CircularEarthOrbit();
        var catalog = simulation.Catalog;
        var snapshot = simulation.Snapshot();
        var earth = snapshot.Bodies.Single(body => body.Id == "earth");
        var sun = snapshot.Bodies.Single(body => body.IsStar);
        var gameTimeSec = simulation.GameTimeSec;

        foreach (var point in new[] { earth.PositionM, sun.PositionM, Vec2.Zero, new Vec2(1e11, 2e10) })
        {
            var expected = simulation.DominantBodyAt(point);
            var actual = catalog.DominantBodyAt(point, gameTimeSec);
            Assert.Equal(expected.Id, actual.Id);
            Assert.Equal(expected.PositionM, actual.State.PositionM);
        }
    }

    // ——— радиус тела ———

    [Fact]
    public void Radius_matches_definition_for_star_and_planet()
    {
        var catalog = Catalog();

        Assert.Equal(System.Star.RadiusM, catalog.RadiusM(catalog.Require("sun")));
        Assert.Equal(System.Bodies[0].RadiusM, catalog.RadiusM(catalog.Require("rock")));
    }

    // ——— Simulation.BodyStateAtTime: звезда — новое поведение, планета, неизвестный ———

    [Fact]
    public void BodyStateAtTime_star_returns_resting_state()
    {
        var simulation = CircularEarthOrbit();

        var state = simulation.BodyStateAtTime("sun", simulation.GameTimeSec + HourSec);

        Assert.Equal(new BodyState(Vec2.Zero, Vec2.Zero), state);
    }

    [Fact]
    public void BodyStateAtTime_planet_returns_state_and_unknown_returns_null()
    {
        var simulation = CircularEarthOrbit();

        Assert.True(simulation.BodyStateAtTime("earth", simulation.GameTimeSec) is not null);
        Assert.Null(simulation.BodyStateAtTime("nope", simulation.GameTimeSec));
    }

    // ——— ShipOrbitRelativeTo: неизвестный идентификатор — единое сообщение ———

    [Fact]
    public void ShipOrbitRelativeTo_unknown_id_throws_with_unified_message()
    {
        var simulation = CircularEarthOrbit();

        var exception = Assert.Throws<ArgumentException>(() =>
            simulation.ShipOrbitRelativeTo(ShipOrders.Player, "nope"));
        Assert.StartsWith("Unknown body id 'nope' in system", exception.Message);
    }
}
