using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Корабль из данных: масса, Δv по Циолковскому, время работы на полной тяге, порядок баков,
/// сброс бака и пересчёт момента инерции. T05 и T06 проверяются через фасад: снимок мира и
/// прогноз, без обращения к внутренностям модели.
/// </summary>
public sealed class ShipTests
{
    private const double KorvetWetMassKg = 417_600;
    private const double KorvetDryMassKg = 80_560;
    private const double KorvetMainPropellantKg = 320_000;
    private const double KorvetRcsPropellantKg = 5_000;
    private const double KorvetAmmoMassKg = 12_000;
    private const double KorvetDecoyMassKg = 40;
    private const double KorvetDeltaVWithJettisonMS = 13_181.83;
    private const double KorvetDeltaVWithoutJettisonMS = 12_829.86;
    private const double KorvetFullThrustTimeSec = 2_824.315;
    // Эффективный момент инерции I_eff = I/k при k = 100 (тикет 69), масса уже с ГД-15.
    private const double KorvetInertiaKgM2 = 417_600;

    [Fact]
    public void Korvet_loadout_gives_the_expected_mass_delta_v_and_burn_time() // T05
    {
        var snapshot = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed).Snapshot();

        var ship = Assert.Single(snapshot.Ships);
        var performance = ship.Performance;

        Assert.Equal(KorvetWetMassKg, performance.WetMassKg, 3);
        Assert.Equal(KorvetDryMassKg, performance.DryMassKg, 3);
        Assert.Equal(KorvetMainPropellantKg, performance.MainPropellantKg, 3);
        Assert.Equal(KorvetRcsPropellantKg, performance.RcsPropellantKg, 3);
        Assert.Equal(KorvetAmmoMassKg, performance.AmmoMassKg, 3);
        Assert.Equal(KorvetDecoyMassKg, performance.DecoyMassKg, 3);
        Assert.Equal(8, ship.State.AmmoCount);
        Assert.Equal(8, ship.State.DecoyCount);
        Assert.Equal(KorvetInertiaKgM2, performance.MomentOfInertiaKgM2, 0);
        Assert.Equal(15_000, performance.GyroTorqueNm, 6);
        Assert.False(performance.RcsEnabled);

        AssertRelative(performance.DeltaVWithJettisonMS, KorvetDeltaVWithJettisonMS, 0.005, "Δv со сбросом");
        AssertRelative(performance.DeltaVWithoutJettisonMS, KorvetDeltaVWithoutJettisonMS, 0.005, "Δv без сброса");
        AssertRelative(performance.FullThrustTimeSec, KorvetFullThrustTimeSec, 0.005, "время полной тяги");

        Assert.Equal(3, ship.Tanks.Count);
        Assert.Equal(new[] { "b-160", "b-160", "b-rcs-5" }, ship.Tanks.Select(tank => tank.ModuleId));
        Assert.Equal(new[] { 0, 1, 2 }, ship.State.TankOrder);
        Assert.All(ship.Tanks, tank => Assert.Equal(tank.CapacityKg, tank.FillKg, 3));
    }

    [Fact]
    public void Closed_orbit_reports_its_period_for_the_prediction_horizon()
    {
        var snapshot = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed).Snapshot();
        var orbit = Assert.Single(snapshot.Ships).Orbit;

        Assert.True(orbit.IsClosed);
        Assert.NotNull(orbit.PeriodSec);
        Assert.InRange(orbit.PeriodSec!.Value, 5_400, 5_460);
    }

    [Fact]
    public void Solar_orbit_is_bound_and_closed_for_a_ship_orbiting_earth() // T53
    {
        var snapshot = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed).Snapshot();
        var ship = Assert.Single(snapshot.Ships);

        Assert.Equal("sun", ship.SolarOrbit.BodyId);
        Assert.True(ship.SolarOrbit.IsClosed);
        Assert.NotNull(ship.SolarOrbit.PeriodSec);
        // Годовой период: корабль у Земли делит её орбитальный период вокруг Солнца.
        Assert.InRange(ship.SolarOrbit.PeriodSec!.Value, 30_000_000, 33_000_000);
    }

    [Fact]
    public void Escape_burn_leaves_earth_orbit_unclosed_but_solar_orbit_closed() // T53
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.Burn(5_000, preset: "prograde"));

        // Прожиг Δv 5 000 м/с длится заметно меньше двух часов; отводим четыре часа
        // с шагом 10 минут, чтобы маневр гарантированно завершился.
        for (var step = 0; step < 24; step++)
        {
            simulation.AdvanceTo(simulation.GameTimeSec + 600);
        }

        Assert.Equal(0, simulation.Snapshot().Ships[0].Performance.CurrentThrustN);
        var ship = Assert.Single(simulation.Snapshot().Ships);
        Assert.Null(ship.Orbit.PeriodSec);      // отлётная траектория от Земли
        Assert.True(ship.SolarOrbit.IsClosed);  // но звезда корабль ещё держит
        Assert.NotNull(ship.SolarOrbit.PeriodSec);
    }

    [Fact]
    public void Tank_jettison_changes_mass_in_a_jump_and_recomputes_delta_v_and_inertia() // T06
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var before = simulation.Snapshot();
        var beforeShip = Assert.Single(before.Ships);

        simulation.Submit(ShipOrders.Jettison(0));
        var after = simulation.Snapshot();
        var afterShip = Assert.Single(after.Ships);

        var massDropKg = beforeShip.Performance.WetMassKg - afterShip.Performance.WetMassKg;
        Assert.Equal(166_000, massDropKg, 3);
        Assert.Equal(74_560, afterShip.Performance.DryMassKg, 3);
        Assert.Equal(160_000, afterShip.Performance.MainPropellantKg, 3);
        Assert.Equal(251_600, afterShip.Performance.MomentOfInertiaKgM2, 0);
        Assert.Equal(8_917.856912, afterShip.Performance.DeltaVWithJettisonMS, 4);

        Assert.True(afterShip.Tanks[0].Jettisoned);
        Assert.Equal(0, afterShip.Tanks[0].FillKg, 3);
        Assert.Equal(beforeShip.State.Motion, afterShip.State.Motion);
        Assert.NotEqual(before.StateHash, after.StateHash);

        var jettisonEvent = Assert.Single(simulation.DrainEvents(), item => item.Kind == SimEventKind.TankJettisoned);
        Assert.Equal<SideId?>(ShipOrders.Player, jettisonEvent.Side);
        Assert.Contains("масса упала", jettisonEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("момент инерции пересчитан", jettisonEvent.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Tank_jettison_invalidates_the_forecast() // T06: аннулирование предрасчёта
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet-probe"), SandboxScenario.Seed);
        var forecast = simulation.Predict(3600);

        simulation.Submit(ShipOrders.Jettison(0));

        var after = simulation.Predict(3600);
        Assert.NotSame(forecast, after);
        Assert.NotEqual(forecast.AnchorStateHash, after.AnchorStateHash);
        Assert.Equal(simulation.Snapshot().StateHash, after.AnchorStateHash);
    }

    [Fact]
    public void Non_jettisonable_tank_jettison_is_rejected_and_world_stays()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(ShipOrders.Jettison(2));

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Contains("не сбрасываемый", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
    }

    [Fact]
    public void Tank_order_changes_which_tank_is_spent_first()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        simulation.Submit(ShipOrders.TankOrder(new[] { 1, 0, 2 }));

        Assert.Equal(new[] { 1, 0, 2 }, simulation.Snapshot().Ships[0].State.TankOrder);

        simulation.Submit(ShipOrders.Burn(100));
        SandboxScenario.AdvanceThrough(simulation, 500);

        var ship = simulation.Snapshot().Ships[0];
        Assert.True(ship.Tanks[1].FillKg < ship.Tanks[1].CapacityKg, "Бак 1 должен расходоваться первым.");
        Assert.Equal(ship.Tanks[0].CapacityKg, ship.Tanks[0].FillKg, 3);
    }

    [Fact]
    public void Timed_burn_is_repeatable_across_different_advance_interruptions()
    {
        var first = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        first.Submit(ShipOrders.Burn(250.5, atGameTimeSec: 600));
        SandboxScenario.AdvanceThrough(first, 1200);

        var second = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        second.Submit(ShipOrders.Burn(250.5, atGameTimeSec: 600));
        second.AdvanceTo(123);
        second.AdvanceTo(500);
        SandboxScenario.AdvanceThrough(second, 1200);

        Assert.Equal(first.Snapshot().StateHash, second.Snapshot().StateHash);
    }

    [Fact]
    public void Observation_returns_the_own_ship_exactly()
    {
        var simulation = Simulation.Create(SandboxScenario.Load("ship-korvet"), SandboxScenario.Seed);
        SandboxScenario.AdvanceThrough(simulation, 30);

        var observation = simulation.Observe(ShipOrders.Player);
        var snapshotShip = Assert.Single(simulation.Snapshot().Ships);

        Assert.NotNull(observation.OwnShip);
        Assert.Equal(ShipOrders.Player, observation.OwnShip!.State.Side);
        Assert.Equal(snapshotShip.State.Motion, observation.OwnShip.State.Motion);
        Assert.Equal(snapshotShip.Performance.WetMassKg, observation.OwnShip.Performance.WetMassKg, 3);

        var withoutShip = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);
        Assert.Null(withoutShip.Observe(ShipOrders.Player).OwnShip);
    }

    [Fact]
    public void Existing_scenario_fingerprint_is_stable_when_new_fields_are_absent()
    {
        // Отпечаток sandbox-default посчитан до появления у стороны полей ship/start и угла корпуса.
        // Необязательные поля не должны менять идентичность неизменённого контента.
        // Значение пересчитано в тикете 42: из канонической формы ушло поле time_limit_s.
        Assert.Equal("71a47b69ea79810e", SandboxScenario.Load().Fingerprint);
    }

    [Fact]
    public void Start_without_a_ship_is_rejected()
    {
        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(
            """
            {
              "format_version": 2,
              "id": "broken-side",
              "name": "Сторона без корабля",
              "system": "sol",
              "sides": [
                {
                  "id": "player",
                  "name": "Игрок",
                  "start": {
                    "around": "earth",
                    "orbit": {
                      "semi_major_axis_m": 6678000,
                      "eccentricity": 0,
                      "periapsis_longitude_rad": 0,
                      "mean_anomaly_rad": 0
                    }
                  }
                }
              ]
            }
            """));

        Assert.Contains("без корабля", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ship_without_a_start_is_rejected()
    {
        var exception = Assert.Throws<ContentFormatException>(() => WorldDefinition.Parse(
            """
            {
              "format_version": 2,
              "id": "broken-side",
              "name": "Сторона без старта",
              "system": "sol",
              "sides": [ { "id": "player", "name": "Игрок", "ship": "korvet" } ]
            }
            """));

        Assert.Contains("без стартового состояния", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Scenario_without_attached_ship_is_rejected()
    {
        var world = SandboxScenario.Load("ship-korvet");

        var exception = Assert.Throws<ContentFormatException>(
            () => Simulation.Create(world.WithShips(new Dictionary<string, ShipDefinition>()), SandboxScenario.Seed));

        Assert.Contains("не прикреплён корабль", exception.Message, StringComparison.Ordinal);
    }

    private static void AssertRelative(double actual, double expected, double tolerance, string what)
    {
        var error = Math.Abs(actual - expected) / expected;
        Assert.True(
            error <= tolerance,
            $"{what}: получено {actual:0.###}, ожидалось {expected:0.###} (относительная ошибка {error:0.###e+0} при допуске {tolerance:0.###}).");
    }
}
