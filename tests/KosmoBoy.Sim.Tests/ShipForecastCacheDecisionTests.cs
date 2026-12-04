using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Тесты решения «пересобрать кэш с якоря или скользить по нему» (тикет 111): решение — один
/// метод <see cref="ShipForecastCache.NeedsRebuildFromAnchor"/> для обоих путей, синхронного
/// (PredictShipCore) и фонового (ShipForecastProducer.Produce). Кэш хранит снимок входов, из
/// которых построен, — сторону, тело сближения, поколение, активность тяги, скорость и запас
/// топлива на якоре, ключ пересборки — и сравнивает с ним входы нового запроса.
/// </summary>
public sealed class ShipForecastCacheDecisionTests
{
    private const double HourSec = 3600;
    private const string Hash = "decision-hash";

    /// <summary>Мир двух кораблей, как в тестах публикации прогноза (тикет 109).</summary>
    private static Simulation CircularEarthOrbit() => Simulation.Create(
        SensorScenarios.TwoShips(
            "forecast-decision",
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

    private static Func<double> NoBudgetClock() => () => 0;

    private static ShipForecastJob ComputedJob(Simulation simulation) =>
        simulation.CaptureShipForecastJob(ShipOrders.Player, "earth", 2 * HourSec, Hash, wallClockSec: NoBudgetClock());

    /// <summary>Баллистическое задание: состояние якоря стрипнуто — Maneuver и Manual равны null.</summary>
    private static ShipForecastJob BallisticJob(Simulation simulation) =>
        simulation.CaptureBallisticShipForecastJob(ShipOrders.Player, 2 * HourSec, Hash, wallClockSec: NoBudgetClock());

    private static ShipForecastCache StartNew(Simulation simulation, ShipForecastJob job) =>
        ShipForecastCache.StartNew(
            job.Builder,
            job.ShipState,
            job.AnchorGameTimeSec,
            job.Side,
            job.ApproachBodyId,
            job.Generation,
            job.RebuildKey,
            job.FrameBody?.Id);

    private static bool NeedsRebuild(ShipForecastCache cache, ShipForecastJob job) =>
        cache.NeedsRebuildFromAnchor(
            job.ShipState, job.Side, job.ApproachBodyId, job.Generation, job.RebuildKey);

    /// <summary>Состояние якоря со сдвинутой скоростью — накопленный прожигом Δv.</summary>
    private static ShipState WithVelocity(ShipState state, double deltaVMS) =>
        state with
        {
            Motion = state.Motion with
            {
                VelocityMS = new Vec2(
                    state.Motion.VelocityMS.X + deltaVMS,
                    state.Motion.VelocityMS.Y),
            },
        };

    /// <summary>Состояние якоря с уменьшенным запасом топлива — признак прожига.</summary>
    private static ShipState WithSpentFill(ShipState state) =>
        state with
        {
            Tanks = state.Tanks.Select(tank => tank with { FillKg = tank.FillKg - 1 }).ToArray(),
        };

    // ------------------------------------------------------------------
    // Скольжение: те же входы — пересборка не нужна.
    // ------------------------------------------------------------------

    [Fact]
    public void Same_request_after_start_slides()
    {
        var simulation = CircularEarthOrbit();
        var job = ComputedJob(simulation);
        var cache = StartNew(simulation, job);

        Assert.False(NeedsRebuild(cache, job));
    }

    // ------------------------------------------------------------------
    // Поводы пересборки: сторона, тело сближения, поколение, тяга, ключ.
    // ------------------------------------------------------------------

    [Fact]
    public void Side_change_rebuilds()
    {
        var simulation = CircularEarthOrbit();
        var job = ComputedJob(simulation);
        var cache = StartNew(simulation, job);
        var otherSide = new SideId("opponent");

        Assert.True(NeedsRebuild(cache, JobWithSide(job, otherSide)));
    }

    [Fact]
    public void Approach_body_change_rebuilds()
    {
        var simulation = CircularEarthOrbit();
        var job = ComputedJob(simulation);
        var cache = StartNew(simulation, job);

        // «mars» в мире нет — задание без тела сближения это другой вход, события не ищутся.
        Assert.True(NeedsRebuild(cache, JobWithApproachBody(job, null)));
    }

    [Fact]
    public void Generation_change_rebuilds()
    {
        var simulation = CircularEarthOrbit();
        var job = ComputedJob(simulation);
        var cache = StartNew(simulation, job);

        Assert.True(NeedsRebuild(cache, JobWithGeneration(job, job.Generation + 1)));
    }

    [Fact]
    public void Thrust_mode_change_at_anchor_rebuilds()
    {
        var simulation = CircularEarthOrbit();
        var job = ComputedJob(simulation);
        var cache = StartNew(simulation, job);

        // Ручной двигатель включён с дросселем: режим тяги сменился без смены поколения.
        var burning = job.ShipState with
        {
            Manual = new ShipManualControl { EngineOn = true, Throttle = 1 },
        };
        var thrustJob = JobWithState(job, burning);

        Assert.True(NeedsRebuild(cache, thrustJob));
    }

    [Fact]
    public void Rebuild_key_change_rebuilds()
    {
        var simulation = CircularEarthOrbit();
        var job = ComputedJob(simulation);
        var cache = StartNew(simulation, job);

        Assert.True(NeedsRebuild(cache, JobWithRebuildKey(job, "other-key")));
    }

    // ------------------------------------------------------------------
    // Дрейф баллистической дуги (тикет 62): триггер — баллистический якорь,
    // изменившаяся масса и Δv сверх допуска.
    // ------------------------------------------------------------------

    [Fact]
    public void Ballistic_drift_beyond_tolerance_with_spent_fill_rebuilds()
    {
        var simulation = CircularEarthOrbit();
        var job = BallisticJob(simulation);
        var cache = StartNew(simulation, job);

        var drifted = WithSpentFill(WithVelocity(job.ShipState, 2));
        Assert.True(NeedsRebuild(cache, JobWithState(job, drifted)));
    }

    [Fact]
    public void Ballistic_drift_with_unchanged_fill_slides()
    {
        var simulation = CircularEarthOrbit();
        var job = BallisticJob(simulation);
        var cache = StartNew(simulation, job);

        // Чистая гравитация: скорость якоря ушла, масса на месте — триггер молчит.
        var coasting = WithVelocity(job.ShipState, 2);
        Assert.False(NeedsRebuild(cache, JobWithState(job, coasting)));
    }

    [Fact]
    public void Ballistic_drift_within_tolerance_slides()
    {
        var simulation = CircularEarthOrbit();
        var job = BallisticJob(simulation);
        var cache = StartNew(simulation, job);

        // Дрейф в пределах допуска 0,5 м/с — скольжение правомерно.
        var small = WithSpentFill(WithVelocity(job.ShipState, 0.1));
        Assert.False(NeedsRebuild(cache, JobWithState(job, small)));
    }

    [Fact]
    public void Computed_anchor_slides_despite_drift()
    {
        var simulation = CircularEarthOrbit();
        var job = ComputedJob(simulation);
        var cache = StartNew(simulation, job);

        // Расчётное задание скользит правомерно: его кэш интегрирует маневр целиком,
        // и дрейф скорости якоря его не пересобирает.
        var maneuver = new ShipManeuver
        {
            Kind = ManeuverKind.Burn,
            Preset = DirectionPreset.Prograde,
            DirectionRad = 0,
            DeltaVTargetMS = 100,
            DeltaVRemainingMS = 100,
            Throttle = 1,
            OrderTimeSec = job.AnchorGameTimeSec,
            HasDeadline = false,
            TurnStartTimeSec = job.AnchorGameTimeSec,
            StartTimeSec = job.AnchorGameTimeSec + 60,
            Phase = ManeuverPhase.Waiting,
        };
        var computedDrift = WithSpentFill(WithVelocity(job.ShipState, 2)) with { Maneuver = maneuver };
        Assert.False(NeedsRebuild(cache, JobWithState(job, computedDrift)));
    }

    // ------------------------------------------------------------------
    // Срез хвоста приказом обновляет поколение в снимке: синхронный кэш после среза
    // скользит, а не пересобирается.
    // ------------------------------------------------------------------

    [Fact]
    public void Slice_tail_refreshes_the_generation_and_the_next_one_rebuilds()
    {
        var simulation = CircularEarthOrbit();
        var job = ComputedJob(simulation);
        var cache = StartNew(simulation, job);

        // Принятый приказ: поколение выросло, хвост срезан — кэш отвечает новому поколению.
        cache.SliceTail(job.Builder, job.AnchorGameTimeSec + 2 * HourSec, null, null, job.Generation + 1);
        Assert.False(NeedsRebuild(cache, JobWithGeneration(job, job.Generation + 1)));
        Assert.True(NeedsRebuild(cache, JobWithGeneration(job, job.Generation + 2)));
    }

    [Fact]
    public void Slice_tail_mutes_the_anchor_drift_triggers()
    {
        var simulation = CircularEarthOrbit();
        var job = BallisticJob(simulation);
        var cache = StartNew(simulation, job);

        // Ответ синхронного пути на смену тяги — принятый приказ, срезающий хвост; после среза
        // триггеры якорного дрейфа (тяга, Δv с изменившейся массой) замолкают: непрерывный
        // переход маневра в фазу Burning без нового приказа не перестраивает кэш. Сравнение
        // поколения и ключа пересборки остаётся активным.
        cache.SliceTail(job.Builder, job.AnchorGameTimeSec + 2 * HourSec, null, null, job.Generation);
        var burning = job.ShipState with
        {
            Manual = new ShipManualControl { EngineOn = true, Throttle = 1 },
        };
        Assert.False(NeedsRebuild(cache, JobWithState(job, burning)));
        var drifted = WithSpentFill(WithVelocity(job.ShipState, 2));
        Assert.False(NeedsRebuild(cache, JobWithState(job, drifted)));
        Assert.True(NeedsRebuild(cache, JobWithRebuildKey(job, "other-key")));
    }

    // ------------------------------------------------------------------
    // Помощники: неизменяемые вариации задания.
    // ------------------------------------------------------------------

    private static ShipForecastJob JobWithState(ShipForecastJob job, ShipState state) => new(
        job.Builder, job.Model, job.ApproachBody, job.Side, state, job.AnchorGameTimeSec,
        job.HorizonEndGameTimeSec, job.Generation, job.AnchorStateHash,
        job.WallClockBudgetSec, job.WallClockSec, job.FrameBody, job.RebuildKey);

    private static ShipForecastJob JobWithSide(ShipForecastJob job, SideId side) => new(
        job.Builder, job.Model, job.ApproachBody, side, job.ShipState, job.AnchorGameTimeSec,
        job.HorizonEndGameTimeSec, job.Generation, job.AnchorStateHash,
        job.WallClockBudgetSec, job.WallClockSec, job.FrameBody, job.RebuildKey);

    private static ShipForecastJob JobWithApproachBody(ShipForecastJob job, string? approachBodyId) => new(
        job.Builder, job.Model, approachBodyId is null ? null : job.Builder.ResolveFrameBody(approachBodyId),
        job.Side, job.ShipState, job.AnchorGameTimeSec, job.HorizonEndGameTimeSec, job.Generation,
        job.AnchorStateHash, job.WallClockBudgetSec, job.WallClockSec, job.FrameBody, job.RebuildKey);

    private static ShipForecastJob JobWithGeneration(ShipForecastJob job, int generation) => new(
        job.Builder, job.Model, job.ApproachBody, job.Side, job.ShipState, job.AnchorGameTimeSec,
        job.HorizonEndGameTimeSec, generation, job.AnchorStateHash,
        job.WallClockBudgetSec, job.WallClockSec, job.FrameBody, job.RebuildKey);

    private static ShipForecastJob JobWithRebuildKey(ShipForecastJob job, string? rebuildKey) => new(
        job.Builder, job.Model, job.ApproachBody, job.Side, job.ShipState, job.AnchorGameTimeSec,
        job.HorizonEndGameTimeSec, job.Generation, job.AnchorStateHash,
        job.WallClockBudgetSec, job.WallClockSec, job.FrameBody, rebuildKey);
}
