using System.Globalization;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Сценарии с двумя кораблями для проверки сенсоров: собираются из обычного контента
/// (карта, корабль «Корвет» с модулями) и стартовых состояний, поэтому тест говорит
/// на языке фасада и данных, а не внутренностей.
/// </summary>
internal static class SensorScenarios
{
    public static readonly SideId Player = new("player");
    public static readonly SideId Enemy = new("enemy");

    /// <summary>Два корабля «Корвет» на орбитах вокруг тел карты или звезды.</summary>
    public static WorldDefinition TwoShips(
        string scenarioId,
        string playerStartJson,
        string enemyStartJson,
        double timeLimitSec = 3600,
        ShipDefinition? ship = null)
    {
        ArgumentNullException.ThrowIfNull(scenarioId);

        var definition = ship ?? SandboxScenario.Load("ship-korvet").Ships["korvet"];
        var shipId = definition.Id;

        var json = $$"""
        {
          "format_version": 2,
          "id": {{Quote(scenarioId)}},
          "name": "Сенсорный тест",
          "system": "sol",
          "time_limit_s": {{Number(timeLimitSec)}},
          "sides": [
            {
              "id": "player",
              "name": "Игрок",
              "ship": {{Quote(shipId)}},
              "start": {{playerStartJson}}
            },
            {
              "id": "enemy",
              "name": "Противник",
              "ship": {{Quote(shipId)}},
              "start": {{enemyStartJson}}
            }
          ]
        }
        """;

        var ships = new Dictionary<string, ShipDefinition>(StringComparer.Ordinal)
        {
            [shipId] = definition,
        };

        return WorldDefinition.Parse(json)
            .WithSystem(SandboxScenario.LoadSystem("sol"))
            .WithShips(ships);
    }

    /// <summary>Стартовое состояние орбитой: вокруг тела карты или звезды (around = null).</summary>
    public static string Orbit(
        string? aroundBodyId,
        double semiMajorAxisM,
        double eccentricity,
        double periapsisLongitudeRad,
        double meanAnomalyRad,
        double angleRad = 0)
    {
        var aroundPart = aroundBodyId is null
            ? string.Empty
            : $"\"around\": {Quote(aroundBodyId)},";

        return $$"""
        {
          {{aroundPart}}
          "angle_rad": {{Number(angleRad)}},
          "orbit": {
            "semi_major_axis_m": {{Number(semiMajorAxisM)}},
            "eccentricity": {{Number(eccentricity)}},
            "periapsis_longitude_rad": {{Number(periapsisLongitudeRad)}},
            "mean_anomaly_rad": {{Number(meanAnomalyRad)}}
          }
        }
        """;
    }

    /// <summary>
    /// Разность средних аномалий для двух тел на одной круговой орбите радиуса
    /// <paramref name="radiusM"/>, расстояние между которыми по хорде равно <paramref name="chordM"/>.
    /// </summary>
    public static double MeanAnomalyForChord(double radiusM, double chordM) =>
        2 * Math.Asin(Math.Clamp(chordM / (2 * radiusM), -1, 1));

    /// <summary>
    /// Направление с корабля, стоящего впереди на угол <paramref name="meanAnomalyRad"/>,
    /// на второго корабля (второй — позади, на угле 0). Нос, повёрнутый этим углом, смотрит
    /// на наблюдателя; прибавив π/2, получаем борт.
    /// </summary>
    public static double LineOfSightFromAheadShip(double meanAnomalyRad) =>
        Math.Atan2(-Math.Sin(meanAnomalyRad), 1 - Math.Cos(meanAnomalyRad));

    /// <summary>Корабль с сенсором долгого накопления (τ = 100 с) из фикстуры теста.</summary>
    public static ShipDefinition LongAccumulationShip() => ShipWithSensorFixture("sensor-long.json");

    /// <summary>Корабль только с радаром (τ = 1 с): пассивный канал и RWR слепы.</summary>
    public static ShipDefinition RadarOnlyShip() => ShipWithSensorFixture("sensor-radar-only.json");

    /// <summary>Корабль только с радаром долгого накопления (τ = 100 с).</summary>
    public static ShipDefinition RadarOnlyLongShip() => ShipWithSensorFixture("sensor-radar-long-only.json");

    /// <summary>Корабль с широким пассивным каналом: радиаторы видны на 1 а.е. и дальше.</summary>
    public static ShipDefinition WidePassiveShip() => ShipWithSensorFixture("sensor-wide-passive.json");

    private static ShipDefinition ShipWithSensorFixture(string fixtureName)
    {
        var sensor = ModuleDefinition.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixtureName)));
        var korvet = SandboxScenario.Load("ship-korvet").Ships["korvet"];
        var modules = new Dictionary<string, ModuleDefinition>(korvet.Modules, StringComparer.Ordinal)
        {
            ["sensor"] = sensor,
        };

        return korvet.WithModules(modules);
    }

    /// <summary>Корабль «Корвет» без сенсорного модуля: он ничего не видит.</summary>
    public static ShipDefinition ShipWithoutSensor()
    {
        var korvet = SandboxScenario.Load("ship-korvet").Ships["korvet"];
        var json = """
        {
          "format_version": 1,
          "id": "korvet-nosensor",
          "name": "Корвет без сенсора",
          "hull": {
            "id": "korvet-hull",
            "name": "Корпус «Корвет»",
            "dry_mass_kg": 45000,
            "radius_of_gyration_m": 10
          },
          "loadout": [
            { "module": "rd-900", "count": 1 },
            { "module": "b-160", "count": 2 },
            { "module": "rsu-150", "count": 1 },
            { "module": "b-rcs-5", "count": 1 },
            { "module": "pu-4", "count": 2 },
            { "module": "navigation", "count": 1 },
            { "module": "habitat", "count": 1 }
          ],
          "tank_order": [0, 1, 2]
        }
        """;

        return ShipDefinition.Parse(json).WithModules(korvet.Modules);
    }

    /// <summary>Истинное положение и скорость корабля стороны на границе шага.</summary>
    public static (Vec2 PositionM, Vec2 VelocityMS) BoundaryState(WorldSnapshot snapshot, SideId side)
    {
        var ship = SnapshotShip(snapshot, side);
        foreach (var state in snapshot.StepBoundaryShips)
        {
            if (state.Side == side)
            {
                return (state.Motion.PositionM, state.Motion.VelocityMS);
            }
        }

        return (ship.State.Motion.PositionM, ship.State.Motion.VelocityMS);
    }

    /// <summary>Корабль стороны в снимке мира.</summary>
    public static ShipSnapshot SnapshotShip(WorldSnapshot snapshot, SideId side) =>
        snapshot.Ships.Single(ship => ship.State.Side == side);

    /// <summary>Разность углов в пределах (-π, π].</summary>
    public static double AngleDelta(double a, double b)
    {
        var delta = a - b;
        while (delta > Math.PI)
        {
            delta -= 2 * Math.PI;
        }

        while (delta <= -Math.PI)
        {
            delta += 2 * Math.PI;
        }

        return delta;
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Quote(string value) => $"\"{value}\"";
}
