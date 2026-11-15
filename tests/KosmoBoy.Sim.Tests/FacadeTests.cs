using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

public sealed class FacadeTests
{
    [Fact]
    public void Create_starts_battle_and_emits_event()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);

        var simEvent = Assert.Single(simulation.DrainEvents());

        Assert.Equal(SimEventKind.BattleStarted, simEvent.Kind);
        Assert.Equal("battle_started", simEvent.KindName);
        Assert.Equal(0d, simEvent.GameTimeSec);
        Assert.Equal(0d, simulation.GameTimeSec);
    }

    [Fact]
    public void AdvanceTo_moves_world_to_requested_time()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);

        var result = simulation.AdvanceTo(3600);

        Assert.Equal(3600d, result.ReachedGameTimeSec);
        Assert.Equal(AdvanceStop.ReachedTarget, result.Reason);
        Assert.Equal(3600d, simulation.GameTimeSec);
        Assert.Equal(3600d, simulation.Snapshot().GameTimeSec);
        Assert.False(simulation.Snapshot().Ended);
    }

    [Fact]
    public void AdvanceTo_time_limit_ends_battle()
    {
        var world = SandboxScenario.Load();
        var simulation = Simulation.Create(world, SandboxScenario.Seed);

        var result = simulation.AdvanceTo(world.TimeLimitSeconds);

        Assert.Equal(world.TimeLimitSeconds, result.ReachedGameTimeSec);
        Assert.Equal(AdvanceStop.BattleEnded, result.Reason);
        Assert.True(simulation.Snapshot().Ended);

        var lastEvent = simulation.Report().Timeline[^1];
        Assert.Equal(SimEventKind.BattleEnded, lastEvent.Kind);
        Assert.Equal("battle_ended", lastEvent.KindName);
    }

    [Fact]
    public void Advancing_beyond_time_limit_stops_at_limit()
    {
        var world = SandboxScenario.Load();
        var simulation = Simulation.Create(world, SandboxScenario.Seed);

        var result = simulation.AdvanceTo(world.TimeLimitSeconds * 2);

        Assert.Equal(world.TimeLimitSeconds, result.ReachedGameTimeSec);
        Assert.Equal(AdvanceStop.BattleEnded, result.Reason);
        Assert.Equal(world.TimeLimitSeconds, simulation.GameTimeSec);
    }

    [Fact]
    public void AdvanceTo_after_battle_end_stays_put()
    {
        var world = SandboxScenario.Load();
        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        simulation.AdvanceTo(world.TimeLimitSeconds);

        var result = simulation.AdvanceTo(world.TimeLimitSeconds);

        Assert.Equal(AdvanceStop.BattleEnded, result.Reason);
        Assert.Equal(world.TimeLimitSeconds, simulation.GameTimeSec);
        Assert.Single(simulation.Report().Timeline, item => item.Kind == SimEventKind.BattleEnded);
    }

    [Fact]
    public void AdvanceTo_cannot_rewind_time()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);
        simulation.AdvanceTo(600);

        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.AdvanceTo(599));
        Assert.Equal(600d, simulation.GameTimeSec);
    }

    [Fact]
    public void AdvanceTo_rejects_non_finite_time()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);

        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.AdvanceTo(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => simulation.AdvanceTo(double.PositiveInfinity));
    }

    [Fact]
    public void Observe_gives_picture_of_the_side()
    {
        var world = SandboxScenario.Load();
        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        simulation.AdvanceTo(120);

        var observation = simulation.Observe(new SideId("player"));

        Assert.Equal(new SideId("player"), observation.Side);
        Assert.Equal(120d, observation.GameTimeSec);
    }

    [Fact]
    public void Observe_rejects_unknown_side()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);

        Assert.Throws<ArgumentException>(() => simulation.Observe(new SideId("nobody")));
    }

    [Fact]
    public void Order_from_unknown_side_is_rejected_and_world_stays()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(new Order { Kind = OrderKind.Burn, Side = new SideId("nobody") });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Equal(OrderKind.Burn, simEvent.OrderKind);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
    }

    [Fact]
    public void Unsupported_order_kind_is_rejected_and_world_stays()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);
        var hashBefore = simulation.Snapshot().StateHash;
        simulation.DrainEvents();

        simulation.Submit(new Order { Kind = OrderKind.Burn, Side = new SideId("player") });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.Equal("order_rejected", simEvent.KindName);
        Assert.NotNull(simEvent.Message);
        Assert.Contains("burn", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(hashBefore, simulation.Snapshot().StateHash);
    }

    [Fact]
    public void Order_with_past_time_is_rejected()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);
        simulation.AdvanceTo(600);
        simulation.DrainEvents();

        simulation.Submit(new Order
        {
            Kind = OrderKind.Burn,
            Side = new SideId("player"),
            AtGameTimeSec = 300,
        });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.NotNull(simEvent.Message);
        Assert.Contains("уже прошло", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void Order_after_battle_end_is_rejected()
    {
        var world = SandboxScenario.Load();
        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        simulation.AdvanceTo(world.TimeLimitSeconds);
        simulation.DrainEvents();

        simulation.Submit(new Order { Kind = OrderKind.Sensors, Side = new SideId("player") });

        var simEvent = Assert.Single(simulation.DrainEvents());
        Assert.Equal(SimEventKind.OrderRejected, simEvent.Kind);
        Assert.NotNull(simEvent.Message);
        Assert.Contains("Бой окончен", simEvent.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public void DrainEvents_returns_only_new_events()
    {
        var simulation = Simulation.Create(SandboxScenario.Load(), SandboxScenario.Seed);
        Assert.Single(simulation.DrainEvents());

        Assert.Empty(simulation.DrainEvents());

        simulation.AdvanceTo(60);
        simulation.Submit(new Order { Kind = OrderKind.Rcs, Side = new SideId("player") });

        Assert.Single(simulation.DrainEvents());
    }

    [Fact]
    public void Report_count_is_cumulative_and_matches_timeline()
    {
        var world = SandboxScenario.Load();
        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        simulation.AdvanceTo(world.TimeLimitSeconds);
        simulation.DrainEvents();

        var report = simulation.Report();

        Assert.Equal(2, report.EventCount);
        Assert.Equal(report.Timeline.Count, report.EventCount);
        Assert.Empty(simulation.DrainEvents());
    }

    [Fact]
    public void Report_matches_snapshot_of_the_same_moment()
    {
        var world = SandboxScenario.Load();
        var simulation = Simulation.Create(world, 42);
        simulation.AdvanceTo(900);

        var snapshot = simulation.Snapshot();
        var report = simulation.Report();

        Assert.Equal(snapshot.StateHash, report.StateHash);
        Assert.Equal(snapshot.GameTimeSec, report.GameTimeSec);
        Assert.Equal(snapshot.Seed, report.Seed);
        Assert.Equal(snapshot.ScenarioId, report.ScenarioId);
        Assert.Equal(snapshot.ScenarioFingerprint, report.ScenarioFingerprint);
        Assert.Equal(snapshot.Ended, report.Ended);
        Assert.Equal(world.Id, report.ScenarioId);
    }

    [Fact]
    public void State_hash_depends_on_time()
    {
        var world = SandboxScenario.Load();
        var simulation = Simulation.Create(world, SandboxScenario.Seed);
        var atStart = simulation.Snapshot().StateHash;

        simulation.AdvanceTo(60);
        var later = simulation.Snapshot().StateHash;

        Assert.NotEqual(atStart, later);
    }

    [Fact]
    public void State_hash_depends_on_seed()
    {
        var world = SandboxScenario.Load();

        var first = Simulation.Create(world, 1).Snapshot().StateHash;
        var second = Simulation.Create(world, 2).Snapshot().StateHash;

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Create_rejects_world_without_sides()
    {
        var broken = new WorldDefinition
        {
            FormatVersion = WorldDefinition.CurrentFormatVersion,
            Id = "broken",
            Name = "Сценарий без сторон",
            SystemId = "sol",
            EpochUnixSeconds = 0,
            TimeLimitSeconds = 60,
            Sides = Array.Empty<SideDefinition>(),
        };

        Assert.Throws<ContentFormatException>(() => Simulation.Create(broken, 1));
    }

    [Fact]
    public void Create_rejects_null_world()
    {
        Assert.Throws<ArgumentNullException>(() => Simulation.Create(null!, 1));
    }

    [Fact]
    public void Snapshot_identifies_scenario_and_version()
    {
        var world = SandboxScenario.Load();

        var snapshot = Simulation.Create(world, SandboxScenario.Seed).Snapshot();

        Assert.Equal(WorldSnapshot.CurrentFormatVersion, snapshot.FormatVersion);
        Assert.Equal(world.Id, snapshot.ScenarioId);
        Assert.Equal(world.Fingerprint, snapshot.ScenarioFingerprint);
        Assert.Equal(world.SystemId, snapshot.SystemId);
        Assert.Equal(world.StarSystem!.Fingerprint, snapshot.SystemFingerprint);
        Assert.Equal(new[] { new SideId("player"), new SideId("enemy") }, snapshot.Sides);
        Assert.Matches("^[0-9a-f]{16}$", snapshot.StateHash);
    }
}
