using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>T21: повторный прогон того же сценария даёт тот же отчёт и хеш.</summary>
public sealed class DeterminismTests
{
    /// <summary>Конец прогона для тестов: лимита времени сценария больше нет, цель задаёт клиент.</summary>
    private const double UntilSec = 86_400;

    [Fact]
    public void Repeated_run_of_same_scenario_gives_same_report_and_hash()
    {
        var world = SandboxScenario.Load();

        var first = SandboxScenario.Run(world, UntilSec);
        var second = SandboxScenario.Run(world, UntilSec);

        Assert.Equal(first.StateHash, second.StateHash);
        Assert.Equal(first.GameTimeSec, second.GameTimeSec);
        Assert.Equal(first.ScenarioId, second.ScenarioId);
        Assert.Equal(first.ScenarioFingerprint, second.ScenarioFingerprint);
        Assert.Equal(first.Seed, second.Seed);
        Assert.Equal(first.Ended, second.Ended);
        Assert.Equal(first.EventCount, second.EventCount);
        Assert.Equal(
            first.Timeline.Select(item => (item.Kind, item.GameTimeSec, item.Side, item.OrderKind, item.Message)),
            second.Timeline.Select(item => (item.Kind, item.GameTimeSec, item.Side, item.OrderKind, item.Message)));
    }

    [Fact]
    public void New_scenario_instance_gives_the_same_hash()
    {
        var first = SandboxScenario.Run(SandboxScenario.Load(), UntilSec);
        var second = SandboxScenario.Run(SandboxScenario.Load(), UntilSec);

        Assert.Equal(first.StateHash, second.StateHash);
    }

    [Fact]
    public void Interrupted_and_uninterrupted_advance_reach_the_same_state()
    {
        var world = SandboxScenario.Load();

        var direct = Simulation.Create(world, SandboxScenario.Seed);
        direct.AdvanceTo(UntilSec);

        var interrupted = Simulation.Create(world, SandboxScenario.Seed);
        interrupted.AdvanceTo(UntilSec / 3);
        interrupted.AdvanceTo(UntilSec);

        Assert.Equal(direct.Snapshot().StateHash, interrupted.Snapshot().StateHash);
    }

    [Fact]
    public void Rejected_orders_do_not_change_state_hash()
    {
        var world = SandboxScenario.Load();

        var clean = Simulation.Create(world, SandboxScenario.Seed);
        clean.AdvanceTo(UntilSec);

        var noisy = Simulation.Create(world, SandboxScenario.Seed);
        noisy.AdvanceTo(UntilSec);
        noisy.Submit(new Order { Kind = OrderKind.Launch, Side = new SideId("player") });

        Assert.Equal(clean.Snapshot().StateHash, noisy.Snapshot().StateHash);
        Assert.NotEqual(clean.Report().EventCount, noisy.Report().EventCount);
    }

    [Fact]
    public void Scenario_fingerprint_is_stable_across_loads()
    {
        Assert.Equal(SandboxScenario.Load().Fingerprint, SandboxScenario.Load().Fingerprint);
    }
}
