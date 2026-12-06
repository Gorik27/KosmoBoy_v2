using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Единая оценка времени разворота корпуса (тикет 119): оценку собирает одна функция ядра —
/// <see cref="ManeuverTransitions.TurnTimeToTarget"/> — и её зовут и решатель
/// (<see cref="ManeuverTransitions.PlanTurn"/>, то есть автопилот), и фасад редактора узла
/// (<see cref="Simulation.EstimateTurnTimeSec"/>). Своей формулы с запасом 30 с у редактора
/// больше нет; запас везде один — 10 % внутри <see cref="ShipDynamics.TurnTimeSec"/>.
/// </summary>
public sealed class NodeTurnEstimateParityTests
{
    private const double BoundarySec = 100;

    /// <summary>Ошибка угла вне мёртвой зоны автопилота, рад.</summary>
    private const double TurnRad = Math.PI / 2;

    private sealed record Fixture(Simulation Simulation, ShipModel Model, ShipState State);

    private static Fixture Korvet(double inertiaDivisor)
    {
        var simulation = Simulation.Create(
            SandboxScenario.Load("ship-korvet"),
            SandboxScenario.Seed,
            SimulationConfig.Default with { AttitudeInertiaDivisor = inertiaDivisor });
        var job = simulation.CaptureShipForecastJob(ShipOrders.Player, "earth", 3600, "anchor");
        return new Fixture(simulation, job.Model, job.ShipState);
    }

    /// <summary>Корвет без гиродина: при выключенном RCS крутящего момента нет вовсе.</summary>
    private static Fixture KorvetWithoutGyro()
    {
        var world = SandboxScenario.Load("ship-korvet");
        var korvet = world.Ships["korvet"];
        var ships = new Dictionary<string, ShipDefinition>(world.Ships, StringComparer.Ordinal);
        ships["korvet"] = korvet with
        {
            Loadout = korvet.Loadout.Where(entry => entry.ModuleId != "gd-15").ToList(),
        };
        var simulation = Simulation.Create(world.WithShips(ships), SandboxScenario.Seed, SimulationConfig.Default);
        var job = simulation.CaptureShipForecastJob(ShipOrders.Player, "earth", 3600, "anchor");
        return new Fixture(simulation, job.Model, job.ShipState);
    }

    /// <summary>Состояние с опустошёнными баками: RCS включён, но крутить его моментом нечем.</summary>
    private static ShipState WithEmptyTanks(ShipState state) => state with
    {
        RcsEnabled = true,
        Tanks = state.Tanks.Select(tank => new TankState(0, Jettisoned: false)).ToList(),
    };

    private static double EditorEstimate(Fixture fixture, ShipState state, double targetAngleRad, double targetOmegaRadPerSec) =>
        ManeuverTransitions.TurnTimeToTarget(state, fixture.Model, targetAngleRad, targetOmegaRadPerSec);

    private static double AutopilotEstimate(Fixture fixture, ShipState state, double targetAngleRad, double targetOmegaRadPerSec) =>
        ManeuverTransitions.PlanTurn(
            state, fixture.Model, new BurnGuidance(targetAngleRad, targetOmegaRadPerSec), 0, 0).TurnTimeSec;

    private static void AssertParity(Fixture fixture, ShipState state, double targetAngleRad, double targetOmegaRadPerSec)
    {
        var editor = EditorEstimate(fixture, state, targetAngleRad, targetOmegaRadPerSec);
        var autopilot = AutopilotEstimate(fixture, state, targetAngleRad, targetOmegaRadPerSec);
        Assert.True(
            editor == autopilot,
            $"Оценка редактора {editor:R} разошлась с автопилотом {autopilot:R} " +
            $"(корпус {state.AngleRad:R}, ω {state.AngularVelocityRadPerSec:R}; цель {targetAngleRad:R}, ω {targetOmegaRadPerSec:R}).");
    }

    public static TheoryData<string, double, double, double, double> ParityRows =>
        new()
        {
            // имя, угол корпуса, ω корпуса, угол цели, ω цели
            { "фиксированный угол из покоя", 0, 0, TurnRad, 0 },
            { "вращающийся корпус по часовой", 0.3, 0.02, TurnRad, 0 },
            { "вращающийся корпус против часовой", 0.3, -0.02, TurnRad, 0 },
            { "вращающаяся цель (пресет на орбите)", 0, 0, 1.0, 0.001 },
            { "встречное вращение цели и корпуса", 0, -0.02, 1.0, 0.01 },
            { "цель дальше оборота — короткая дуга", 0, 0, TurnRad + 4 * Math.PI, 0 },
            { "мёртвая зона — разворот не нужен", 0, 0, 5e-4, 0 },
            { "одной угловой скорости вне мёртвой зоны достаточно", 0, 1e-3, 0, 0 },
        };

    [Theory]
    [MemberData(nameof(ParityRows))]
    public void Editor_estimate_equals_autopilot_estimate(
        string name,
        double hullAngleRad,
        double hullOmegaRadPerSec,
        double targetAngleRad,
        double targetOmegaRadPerSec)
    {
        var fixture = Korvet(SimulationConfig.Default.AttitudeInertiaDivisor);
        var state = fixture.State with
        {
            AngleRad = hullAngleRad,
            AngularVelocityRadPerSec = hullOmegaRadPerSec,
        };

        var editor = EditorEstimate(fixture, state, targetAngleRad, targetOmegaRadPerSec);
        var autopilot = AutopilotEstimate(fixture, state, targetAngleRad, targetOmegaRadPerSec);
        Assert.True(
            editor == autopilot,
            $"{name}: оценка редактора {editor:R} разошлась с автопилотом {autopilot:R}.");
    }

    [Fact]
    public void Rcs_states_parity_off_on_full_on_empty_tank()
    {
        var fixture = Korvet(SimulationConfig.Default.AttitudeInertiaDivisor);
        var target = (TurnRad, 0.0);

        // Выключен: только гиродин.
        AssertParity(fixture, fixture.State, target.Item1, target.Item2);

        // Включён с топливом: сумма моментов — разворот заметно короче.
        var rcsOn = fixture.State with { RcsEnabled = true };
        AssertParity(fixture, rcsOn, target.Item1, target.Item2);
        Assert.True(
            EditorEstimate(fixture, rcsOn, TurnRad, 0) < EditorEstimate(fixture, fixture.State, TurnRad, 0),
            "Включённый RCS с топливом должен сокращать оценку разворота.");

        // Включён с пустым баком: момент недоступен — оценка как у выключенного
        // (та же масса: пустые баки меняют инерцию, поэтому сравнение с «выключенным»
        // состоянием той же массы, а не с заправленным).
        var rcsEmptyOn = WithEmptyTanks(fixture.State);
        var rcsEmptyOff = rcsEmptyOn with { RcsEnabled = false };
        AssertParity(fixture, rcsEmptyOn, target.Item1, target.Item2);
        Assert.True(
            EditorEstimate(fixture, rcsEmptyOn, TurnRad, 0) == EditorEstimate(fixture, rcsEmptyOff, TurnRad, 0),
            "Пустой бак RCS не должен добавлять момент.");
    }

    [Fact]
    public void Ironman_estimate_is_ten_times_longer_for_the_same_turn()
    {
        var normal = Korvet(SimulationConfig.Default.AttitudeInertiaDivisor);
        var ironman = Korvet(1);

        var normalEstimate = EditorEstimate(normal, normal.State, TurnRad, 0);
        var ironmanEstimate = EditorEstimate(ironman, ironman.State, TurnRad, 0);

        AssertParity(ironman, ironman.State, TurnRad, 0);
        // Инерция в 100 раз больше — время релейного разворота в √100 = 10 раз дольше.
        Assert.Equal(10 * normalEstimate, ironmanEstimate, 9);
    }

    [Fact]
    public void No_available_torque_is_an_infinite_estimate()
    {
        var fixture = KorvetWithoutGyro();
        Assert.Equal(0, fixture.Model.AttitudeTorqueNm(fixture.State), 9);

        var editor = EditorEstimate(fixture, fixture.State, TurnRad, 0);
        var autopilot = AutopilotEstimate(fixture, fixture.State, TurnRad, 0);
        Assert.True(double.IsPositiveInfinity(editor), $"Оценка без момента {editor:R} вместо +∞.");
        Assert.True(double.IsPositiveInfinity(autopilot), $"Оценка автопилота без момента {autopilot:R} вместо +∞.");
    }

    [Fact]
    public void Facade_estimate_uses_the_same_rule_as_the_solver()
    {
        var fixture = Korvet(SimulationConfig.Default.AttitudeInertiaDivisor);
        var snapshotState = fixture.Simulation.Snapshot().Ships[0].State;

        // Фасад читает живое состояние корабля и зовёт ту же функцию ядра, что и решатель.
        Assert.Equal(
            EditorEstimate(fixture, snapshotState, TurnRad, 0.02),
            fixture.Simulation.EstimateTurnTimeSec(ShipOrders.Player, TurnRad, 0.02), 12);
        Assert.Equal(
            AutopilotEstimate(fixture, snapshotState, TurnRad, 0.02),
            fixture.Simulation.EstimateTurnTimeSec(ShipOrders.Player, TurnRad, 0.02), 12);
    }

    [Fact]
    public void Facade_estimate_requires_a_known_side()
    {
        var fixture = Korvet(SimulationConfig.Default.AttitudeInertiaDivisor);
        Assert.Throws<ArgumentException>(
            () => fixture.Simulation.EstimateTurnTimeSec(new SideId("nobody"), TurnRad, 0));
    }

    // ==== Вердикт «успеет к узлу» ====

    /// <summary>
    /// Предупреждение редактора («оценка больше времени до узла») возникает ровно тогда,
    /// когда <see cref="ManeuverTransitions.StartTurn"/> ставит WarnedLate: на границе
    /// «оценка равна времени до узла» — нет, в полосе между временем без запаса и оценкой
    /// с запасом — да, при заведомо коротком сроке — да, при заведомо длинном — нет.
    /// </summary>
    public static TheoryData<string, double> VerdictRows
    {
        get
        {
            var fixture = Korvet(SimulationConfig.Default.AttitudeInertiaDivisor);
            var estimateSec = EditorEstimate(fixture, fixture.State, TurnRad, 0);
            var bareSec = estimateSec / 1.1; // непрерывный минимум релейного разворота без запаса
            return new()
            {
                { "оценка равна времени до узла — граница без предупреждения", estimateSec },
                { "срок в полосе между минимумом и оценкой — предупреждение", (bareSec + estimateSec) / 2 },
                { "заведомо короткий срок — предупреждение", estimateSec / 2 },
                { "заведомо длинный срок — без предупреждения", estimateSec * 2 },
            };
        }
    }

    [Theory]
    [MemberData(nameof(VerdictRows))]
    public void Editor_warning_matches_autopilot_late_verdict(string name, double leadSec)
    {
        var fixture = Korvet(SimulationConfig.Default.AttitudeInertiaDivisor);
        var estimateSec = EditorEstimate(fixture, fixture.State, TurnRad, 0);
        var expectedWarning = estimateSec > leadSec + ManeuverTransitions.LateThresholdSec;
        var maneuver = new ShipManeuver
        {
            Kind = ManeuverKind.Burn,
            Preset = DirectionPreset.Prograde,
            DirectionRad = TurnRad,
            DeltaVTargetMS = 1000,
            DeltaVRemainingMS = 1000,
            Throttle = 1,
            OrderTimeSec = BoundarySec + leadSec,
            HasDeadline = true,
            TurnStartTimeSec = BoundarySec,
            StartTimeSec = BoundarySec + leadSec,
            Phase = ManeuverPhase.Waiting,
        };
        var result = ManeuverTransitions.StartTurn(
            maneuver, fixture.State, fixture.Model, new BurnGuidance(TurnRad, 0), BoundarySec);

        Assert.True(
            expectedWarning == result.Transitions.HasFlag(ManeuverTransition.LateAtTurnStart)
                && expectedWarning == result.Maneuver.WarnedLate,
            $"{name}: предупреждение редактора и WarnedLate автопилота разошлись.");
    }

    // ==== Предпросмотр узла ====

    [Fact]
    public void Late_preview_burn_starts_at_the_first_aligned_node()
    {
        var (simulation, player) = EarthOrbit();
        var (frame, _) = NodeContext(simulation, player);
        // Ретроградный узел: цель — против направления скорости, разворот заведомо длинный.
        var dvAlong = -300.0;
        var dvWorld = ManeuverNodeMath.DvVector(frame.RelativeVelocityMS, dvAlong, 0);
        // Цель наведения узла — живой пресет: угол относительной скорости (+π у ретроградного)
        // и скорость поворота этого направления.
        var targetAngle = Math.Atan2(frame.RelativeVelocityMS.Y, frame.RelativeVelocityMS.X) + Math.PI;
        var radiusSquared = frame.RelativePositionM.LengthSquared;
        var targetOmega = frame.RelativePositionM.Cross(frame.RelativeVelocityMS) / radiusSquared;
        var estimateSec = simulation.EstimateTurnTimeSec(player, targetAngle, targetOmega);
        Assert.True(estimateSec > NodeTime, $"Оценка {estimateSec:R} не больше срока {NodeTime:R} — план не опаздывающий.");

        // План редактора: доворот начинается за оценку до узла (но не раньше борта); срок
        // заведомо не укладывается — автопилот начнёт разворот сразу, прожиг — после доворота.
        var turnStartSec = Math.Max(1, NodeTime - estimateSec);
        var plan = ManeuverNodeMath.BuildOrders(NodeTime, dvAlong, 0, frame.RelativeVelocityMS, turnStartSec)!;
        var preview = simulation.PredictShipNodePreview(
            player,
            HorizonSec,
            Simulation.BuildNodePreviewManeuver(0, turnStartSec, NodeTime, plan),
            "parity-preview",
            frameBodyId: "earth");

        var burnIndex = -1;
        for (var index = 1; index < preview.Nodes.Count; index++)
        {
            if (preview.Nodes[index].State.Maneuver?.Phase == ManeuverPhase.Burning)
            {
                burnIndex = index;
                break;
            }
        }

        Assert.True(burnIndex > 0, "Предпросмотр не начал прожиг.");
        var burnTimeSec = preview.Nodes[burnIndex].GameTimeSec;
        // Прожиг начался позже объявленного узлом срока: разворот не уложился, автопилот
        // доворачивал после него — корпус к прожигу выровнен (иначе фаза не сменилась бы).
        Assert.True(burnTimeSec > NodeTime, $"Прожиг начался в {burnTimeSec:R} — раньше первого выровненного узла после срока {NodeTime:R}.");
        Assert.True(
            preview.Nodes[burnIndex - 1].State.Maneuver?.Phase is ManeuverPhase.Turning or ManeuverPhase.Holding,
            "Перед прожигом корпус не был в развороте или удержании.");
    }

    private const double OrbitRadiusM = 1e7;
    private const double HorizonSec = 10_000;
    // Срок короче оценки разворота: гиродин «Корвета» доворачивает ~90° за ~14 с,
    // поэтому узел на 10 с — заведомо опаздывающий план.
    private const double NodeTime = 10;

    private static (Simulation Simulation, SideId Player) EarthOrbit()
    {
        var scenario = SensorScenarios.TwoShips(
            "node-turn-parity",
            SensorScenarios.Orbit(
                "earth",
                semiMajorAxisM: OrbitRadiusM,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 0),
            SensorScenarios.Orbit(
                aroundBodyId: null,
                semiMajorAxisM: 1.496e11,
                eccentricity: 0,
                periapsisLongitudeRad: 0,
                meanAnomalyRad: 1));
        return (Simulation.Create(scenario, SandboxScenario.Seed), ShipOrders.Player);
    }

    /// <summary>Баллистическая точка узла и система отсчёта узла.</summary>
    private static (NodeFrameInfo Frame, Vec2 Position) NodeContext(Simulation simulation, SideId player)
    {
        var ballistic = simulation.PredictShipBallistic(player, HorizonSec, frameBodyId: "earth");
        var position = ballistic.Nodes
            .OrderBy(node => Math.Abs(node.GameTimeSec - NodeTime))
            .First().State.Motion.PositionM;
        var velocity = ballistic.Nodes
            .OrderBy(node => Math.Abs(node.GameTimeSec - NodeTime))
            .First().State.Motion.VelocityMS;
        return (simulation.ResolveNodeFrame(player, position, velocity, NodeTime), position);
    }
}
