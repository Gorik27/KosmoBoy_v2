using System.Diagnostics;
using System.Text.Json.Nodes;
using KosmoBoy.Content;
using KosmoBoy.Sim;

// shapeprobe: количественная проверка гипотезы «зигзаг линии прогноза — алиасинг прореживания
// при рисовании, а не сбой интегратора». Три режима: escape / turn / cadence.
// Аргументы: <scenario.json> <mode>

var scenarioPath = args.Length > 0 ? args[0] : "content/scenarios/ship-korvet.json";
var mode = args.Length > 1 ? args[1] : "escape";

Console.WriteLine($"shapeprobe: scenario={scenarioPath} mode={mode}");
var config = SimulationConfig.Default;
Console.WriteLine(
    $"config: Kappa={config.Kappa} MaxStepSec={config.MaxStepSec} MinimumStepSec={config.MinimumStepSec} " +
    $"AttitudeQuantumSec={config.AttitudeQuantumSec} StepLimit={config.PredictionMaxStepCount} " +
    $"WallClockBudgetSec={config.ShipPredictionWallClockBudgetSec}");

switch (mode.ToLowerInvariant())
{
    case "escape":
        RunEscape(scenarioPath);
        break;
    case "turn":
        RunTurn(scenarioPath);
        break;
    case "cadence":
        RunCadence(scenarioPath);
        break;
    default:
        Console.WriteLine($"unknown mode '{mode}'; expected escape|turn|cadence");
        return 1;
}

return 0;

// ---------- режим escape ----------
// После прожига 5000 м/с проград: полный PredictShip (без бюджета) на три горизонта, свежая
// симуляция на каждый горизонт (иначе кэш достраивал бы только хвост и «полная стоимость» была бы
// занижена). Сглаженность сырой полилинии + репликация декадации рисования GameView.
static void RunEscape(string scenarioPath)
{
    foreach (var horizonSec in new[] { 3.15e7, 1.58e8, 6.9e8 })
    {
        Console.WriteLine();
        Console.WriteLine($"=== escape H={horizonSec:E3} s ({horizonSec / 3.1556952e7:F2} yr) ===");
        var (sim, sideId, earthId) = LoadAndBurn(scenarioPath, 5000.0);
        AdvanceUntilBurnDone(sim, sideId, timeoutGameSec: 5.0e6);
        AdvanceChunk(sim, sim.GameTimeSec + 60.0);
        Console.WriteLine($"state: t={sim.GameTimeSec:F1} s (burn done + 60 s)");

        var sw = Stopwatch.StartNew();
        var prediction = sim.PredictShip(sideId, horizonSec, earthId, stepBudget: null);
        sw.Stop();

        var nodes = prediction.Nodes;
        var n = nodes.Count;
        Console.WriteLine(
            $"call: wall_ms={sw.Elapsed.TotalMilliseconds:F1} N={n} StepCount={prediction.StepCount} " +
            $"events={prediction.Events.Count} Stop={prediction.Stop} truncated={prediction.IsTruncated} " +
            $"frameBody={prediction.FrameBodyId} generation={prediction.Generation} " +
            $"coverageAhead_s={prediction.ComputedUntilGameTimeSec - prediction.AnchorGameTimeSec:E4}");

        // dt-статистика по разностям времени узлов (один шаг = один узел; событийный шаг даёт два).
        var dts = new List<double>(Math.Max(0, n - 1));
        for (var i = 1; i < n; i++)
        {
            dts.Add(nodes[i].GameTimeSec - nodes[i - 1].GameTimeSec);
        }

        if (dts.Count > 0)
        {
            var sorted = dts.OrderBy(v => v).ToList();
            var atCap = dts.Count(dt => dt >= config_MaxStepSec() * 0.999);
            Console.WriteLine(
                $"dt_s: min={sorted[0]:G6} median={sorted[sorted.Count / 2]:G6} max={sorted[^1]:G6} " +
                $"mean={dts.Average():G6} atCap(>=0.999*MaxStepSec)={atCap} ({100.0 * atCap / dts.Count:F1}%)");
        }

        // Сглаженность сырой линии (RelativePositionM — координаты тела рамки, в которых рисует карта).
        var rel = new Vec2[n];
        for (var i = 0; i < n; i++)
        {
            rel[i] = nodes[i].RelativePositionM;
        }

        foreach (var every in new[] { 1, 100, 2240 })
        {
            var stats = TurnAngleStats(rel, every);
            Console.WriteLine(
                $"raw smoothness every {every,4}: samples={stats.Samples} maxAngle_deg={stats.Max:F1} " +
                $"meanAngle_deg={stats.Mean:F2} frac>60deg={stats.Frac60:F4} count>60deg={stats.Count60}");
        }

        // Репликация декадации GameView.DrawShipPrediction (GameView.cs:1310-1337).
        foreach (var metersPerPixel in new[] { 7.14e8, 1.13e9 })
        {
            ReportDecimation(nodes, rel, prediction.Events.Count, metersPerPixel, "escape");
        }
    }
}

static double config_MaxStepSec() => SimulationConfig.Default.MaxStepSec;

// ---------- режим turn ----------
// Корабль в ManeuverPhase.Turning с RCS-топливом: шаг прогноза зажат AttitudeQuantumSec=0.1,
// узлы густые, spacingPx крошечный, stride огромный — механизм «зигзага при развороте».
static void RunTurn(string scenarioPath)
{
    Console.WriteLine();
    Console.WriteLine("=== turn (mid-Turning, horizon 3600 s, MetersPerPixel=2e6) ===");
    var (sim, sideId, earthId) = LoadAndBurn(scenarioPath, 100.0);

    // Продвинуть ~5 с и искать фазу Turning мелкими шагами (прожигу предшествует разворот).
    AdvanceChunk(sim, sim.GameTimeSec + 5.0);
    var phase = Phase(sim, sideId);
    for (var i = 0; i < 600 && phase is not ManeuverPhase.Turning && phase is not null; i++)
    {
        AdvanceChunk(sim, sim.GameTimeSec + 0.5);
        phase = Phase(sim, sideId);
    }

    var ship0 = sim.Observe(sideId).OwnShip;
    Console.WriteLine(
        $"state: t={sim.GameTimeSec:F2} s maneuverPhase={phase?.ToString() ?? "none"} " +
        $"rcsPropellantKg={ship0?.Performance.RcsPropellantKg.ToString("F3") ?? "n/a"}");

    var sw = Stopwatch.StartNew();
    var prediction = sim.PredictShip(sideId, 3600.0, earthId, stepBudget: null);
    sw.Stop();

    var nodes = prediction.Nodes;
    var n = nodes.Count;
    Console.WriteLine(
        $"call: wall_ms={sw.Elapsed.TotalMilliseconds:F1} N={n} StepCount={prediction.StepCount} " +
        $"events={prediction.Events.Count} Stop={prediction.Stop} frameBody={prediction.FrameBodyId}");

    var dts = new List<double>(Math.Max(0, n - 1));
    for (var i = 1; i < n; i++)
    {
        dts.Add(nodes[i].GameTimeSec - nodes[i - 1].GameTimeSec);
    }

    if (dts.Count > 0)
    {
        var sorted = dts.OrderBy(v => v).ToList();
        var atQuantum = dts.Count(dt => Math.Abs(dt - SimulationConfig.Default.AttitudeQuantumSec) < 1e-6);
        Console.WriteLine(
            $"dt_s: min={sorted[0]:G6} median={sorted[sorted.Count / 2]:G6} max={sorted[^1]:G6} " +
            $"atAttitudeQuantum(0.1)={atQuantum} ({100.0 * atQuantum / dts.Count:F1}%)");
    }

    var rel = new Vec2[n];
    for (var i = 0; i < n; i++)
    {
        rel[i] = nodes[i].RelativePositionM;
    }

    var raw = TurnAngleStats(rel, 1);
    Console.WriteLine(
        $"raw smoothness every 1: samples={raw.Samples} maxAngle_deg={raw.Max:F1} meanAngle_deg={raw.Mean:F3} " +
        $"frac>60deg={raw.Frac60:F4}");
    ReportDecimation(nodes, rel, prediction.Events.Count, 2.0e6, "turn");
}

// ---------- режим cadence ----------
// 600 кадров рендера при ×100 (60 fps): AdvanceTo + PredictShip с реальным бюджетом 0.008 с,
// горизонт H=6.9e8 с (22 года). Метрики: покрытие, stride, число рисуемых точек, фаза индекса,
// смена stride между кадрами — «линия постоянно меняется».
static void RunCadence(string scenarioPath)
{
    Console.WriteLine();
    Console.WriteLine("=== cadence (600 frames, warp x100 @60fps, H=6.9e8 s, budget=0.008 s) ===");
    var (sim, sideId, earthId) = LoadAndBurn(scenarioPath, 5000.0);
    AdvanceUntilBurnDone(sim, sideId, timeoutGameSec: 5.0e6);
    AdvanceChunk(sim, sim.GameTimeSec + 60.0);
    var startGameTime = sim.GameTimeSec;
    Console.WriteLine($"state: t={startGameTime:F1} s (burn done + 60 s)");

    const double hSec = 6.9e8;
    const double metersPerPixel = 1.13e9;
    const double viewportMaxPx = 1903;
    const double budgetSec = 0.008;
    const int frameCount = 600;
    var frameGameSec = 100.0 / 60.0;

    var predictMs = new List<double>(frameCount);
    var advanceMs = new List<double>(frameCount);
    var strides = new List<int>(frameCount);
    var drawnCounts = new List<int>(frameCount);
    var coverages = new List<double>(frameCount);
    var firstIdx = new List<int>(frameCount);
    var horizonFormula = new List<double>(frameCount);
    var ns = new List<int>(frameCount);
    var strideChanges = 0;
    var reachedHorizonFrame = -1;
    var stepLimitFrame = -1;
    var lastStop = PredictionStop.ReachedHorizon;
    var totalSw = Stopwatch.StartNew();
    var gameNow = startGameTime;

    for (var frame = 1; frame <= frameCount; frame++)
    {
        gameNow += frameGameSec;
        var advSw = Stopwatch.StartNew();
        AdvanceChunk(sim, gameNow);
        advSw.Stop();
        advanceMs.Add(advSw.Elapsed.TotalMilliseconds);

        // Горизонт-формула GameView.UpdateShipPrediction после тикета 52: на замкнутой орбите
        // экранная ветка — нижняя граница (max с 1,05 периода), на гиперболе — сверху подстрахована
        // потолком выхода из сферы доминирования. Для сравнения с фактическим hSec.
        var obs = sim.Observe(sideId);
        var ship = obs.OwnShip;
        if (ship is not null)
        {
            var dominant = obs.Bodies.FirstOrDefault(b => b.Id == ship.DominantBodyId);
            var velocity = dominant is null
                ? ship.State.Motion.VelocityMS
                : ship.State.Motion.VelocityMS - dominant.VelocityMS;
            var speed = velocity.Length;
            double formula;
            if (speed > 1e-6)
            {
                var screenSpanM = viewportMaxPx * metersPerPixel;
                var screenBranch = screenSpanM * 2 / speed;
                formula = ship.Orbit.PeriodSec is { } periodSec
                    ? Math.Max(screenBranch, periodSec * 1.05)
                    : Math.Clamp(
                        sim.HyperbolicForecastCeilingSec(sideId),
                        3_600,
                        SimulationConfig.Default.ShipPredictionHyperbolicHorizonMaxSec);
            }
            else
            {
                formula = ship.Orbit.PeriodSec is { } periodSec ? periodSec * 1.05 : 30 * 86_400.0;
            }

            horizonFormula.Add(Math.Max(60, formula));
        }

        var sw = Stopwatch.StartNew();
        var prediction = sim.PredictShip(
            sideId,
            hSec,
            earthId,
            stepBudget: null,
            budgetSec,
            () => sw.Elapsed.TotalSeconds);
        sw.Stop();
        predictMs.Add(sw.Elapsed.TotalMilliseconds);
        lastStop = prediction.Stop;

        var nodes = prediction.Nodes;
        var n = nodes.Count;
        ns.Add(n);
        var coverage = prediction.ComputedUntilGameTimeSec - prediction.AnchorGameTimeSec;
        coverages.Add(coverage);
        if (reachedHorizonFrame < 0 && coverage >= hSec - 1e-6)
        {
            reachedHorizonFrame = frame;
        }

        if (stepLimitFrame < 0 && prediction.Stop == PredictionStop.StepLimit)
        {
            stepLimitFrame = frame;
        }

        // Метрика прореживания после тикета 52: сколько точек даёт накопленное экранное
        // расстояние ≥1,5 px (как в GameView.DrawPrediction) и насколько оно устойчиво
        // от кадра к кадру — раньше stride прыгал и линия «танцевала».
        var drawnCount = 0;
        if (n > 0)
        {
            drawnCount = 1;
            var thresholdM = 1.5 * metersPerPixel;
            var lastEmitted = nodes[0].RelativePositionM;
            for (var i = 1; i < n - 1; i++)
            {
                if ((nodes[i].RelativePositionM - lastEmitted).Length >= thresholdM)
                {
                    drawnCount++;
                    lastEmitted = nodes[i].RelativePositionM;
                }
            }

            drawnCount++; // последний узел рисуется всегда
        }

        if (drawnCounts.Count > 0 && drawnCounts[^1] != drawnCount)
        {
            strideChanges++;
        }

        strides.Add(drawnCount);
        drawnCounts.Add(drawnCount);
        firstIdx.Add(n > 1 ? 1 : 0); // первый после якоря узел больше не прыгает stride'ом
    }

    totalSw.Stop();
    var sortedPredict = predictMs.OrderBy(v => v).ToList();
    var p99 = sortedPredict[Math.Min(sortedPredict.Count - 1, (int)(0.99 * sortedPredict.Count))];
    Console.WriteLine(
        $"frames={frameCount} totalWall_s={totalSw.Elapsed.TotalSeconds:F2} (game span {frameCount * frameGameSec:F0} s at x100)");
    Console.WriteLine(
        $"horizonReached: frame={(reachedHorizonFrame > 0 ? reachedHorizonFrame.ToString() : "NEVER")} " +
        $"stepLimitReached: frame={(stepLimitFrame > 0 ? stepLimitFrame.ToString() : "never")} lastStop={lastStop}");
    Console.WriteLine(
        $"coverageAhead_s: first={coverages[0]:E4} min={coverages.Min():E4} max={coverages.Max():E4} " +
        $"last={coverages[^1]:E4} (horizon={hSec:E3})");
    Console.WriteLine(
        $"horizonFormula_s (GameView, for comparison): min={Min(horizonFormula):E3} max={Max(horizonFormula):E3} " +
        $"mean={Mean(horizonFormula):E3}");
    Console.WriteLine(
        $"N nodes: min={ns.Min()} max={ns.Max()} last={ns[^1]}");
    Console.WriteLine(
        $"thinnedDrawnPoints: min={strides.Min()} max={strides.Max()} mean={strides.Average():F1} " +
        $"changesBetweenFrames={strideChanges}/{frameCount - 1}");
    Console.WriteLine(
        $"drawnCount: min={drawnCounts.Min()} max={drawnCounts.Max()} mean={drawnCounts.Average():F1}");
    Console.WriteLine(
        $"firstDrawnIndexAfter0: min={firstIdx.Min()} max={firstIdx.Max()} distinct={firstIdx.Distinct().Count()}");
    Console.WriteLine(
        $"PredictShip wall_ms: mean={predictMs.Average():F3} p50={sortedPredict[sortedPredict.Count / 2]:F3} " +
        $"p99={p99:F3} max={sortedPredict[^1]:F3}");
    Console.WriteLine(
        $"AdvanceTo wall_ms: mean={advanceMs.Average():F3} max={advanceMs.Max():F3}");
}

// ---------- общие помощники ----------

static (Simulation Sim, SideId Side, string EarthId) LoadAndBurn(string scenarioPath, double deltaVMs)
{
    var world = ContentFiles.LoadScenario(scenarioPath);
    var sim = Simulation.Create(world, 1);
    var side = world.Sides.First(s => s.ShipId is not null);
    var sideId = new SideId(side.Id);
    var observation = sim.Observe(sideId);
    var earthId = observation.Bodies.Any(b => b.Id == "earth")
        ? "earth"
        : observation.Bodies.First(b => !b.IsStar).Id;
    sim.DrainEvents();
    var arguments = new JsonObject
    {
        ["preset"] = "prograde",
        ["delta_v_m_s"] = deltaVMs,
    };
    sim.Submit(new Order
    {
        Kind = OrderKind.Burn,
        Side = sideId,
        Arguments = arguments,
    });
    return (sim, sideId, earthId);
}

// AdvanceTo может останавливаться раньше цели (Order/Detection/Resource/...): крутим до цели.
static void AdvanceChunk(Simulation sim, double targetSec)
{
    for (var i = 0; i < 100_000 && sim.GameTimeSec < targetSec - 1e-9; i++)
    {
        var before = sim.GameTimeSec;
        var result = sim.AdvanceTo(targetSec);
        if (result.Reason == AdvanceStop.ReachedTarget || result.ReachedGameTimeSec >= targetSec - 1e-9)
        {
            break;
        }

        if (result.ReachedGameTimeSec <= before + 1e-12)
        {
            // Время не двигается (BattleEnded и т. п.) — дальше не продвинуться.
            break;
        }
    }
}

static ManeuverPhase? Phase(Simulation sim, SideId sideId) =>
    sim.Observe(sideId).OwnShip?.State.Maneuver?.Phase;

static void AdvanceUntilBurnDone(Simulation sim, SideId sideId, double timeoutGameSec)
{
    var done = false;
    double? burnCompletedAt = null;
    var notes = new List<string>();
    while (!done && sim.GameTimeSec < timeoutGameSec)
    {
        AdvanceChunk(sim, sim.GameTimeSec + 60.0);
        foreach (var simEvent in sim.DrainEvents())
        {
            if (simEvent.Kind == SimEventKind.BurnCompleted)
            {
                done = true;
                burnCompletedAt = simEvent.GameTimeSec;
                notes.Add($"BurnCompleted at t={simEvent.GameTimeSec:F1}");
            }
            else if (simEvent.Kind == SimEventKind.ResourceExhausted)
            {
                done = true;
                notes.Add($"ResourceExhausted at t={simEvent.GameTimeSec:F1}: {simEvent.Message}");
            }
            else if (simEvent.Kind == SimEventKind.OrderRejected)
            {
                done = true;
                notes.Add($"OrderRejected at t={simEvent.GameTimeSec:F1}: {simEvent.Message}");
            }
        }

        var phase = Phase(sim, sideId);
        if (!done && (phase is null or ManeuverPhase.Completed))
        {
            done = true;
            notes.Add($"maneuver gone/completed at t={sim.GameTimeSec:F1}");
        }
    }

    if (!done)
    {
        notes.Add($"TIMEOUT at t={sim.GameTimeSec:F1} — burn never reported completion");
    }

    Console.WriteLine($"burn: {string.Join("; ", notes)} (t_now={sim.GameTimeSec:F1})");
    _ = burnCompletedAt;
}

// Углы поворота между соседними сегментами полилинии (градусы) при выборке каждого every-го узла.
static AngleStats TurnAngleStats(Vec2[] points, int every)
{
    var idx = new List<int>();
    for (var i = 0; i < points.Length; i += every)
    {
        idx.Add(i);
    }

    if (idx.Count == 0 || idx[^1] != points.Length - 1)
    {
        idx.Add(points.Length - 1);
    }

    var angles = new List<double>(idx.Count);
    for (var k = 1; k + 1 < idx.Count; k++)
    {
        var a = points[idx[k - 1]];
        var b = points[idx[k]];
        var c = points[idx[k + 1]];
        var v1 = b - a;
        var v2 = c - b;
        if (v1.Length < 1e-9 || v2.Length < 1e-9)
        {
            continue;
        }

        var cos = v1.Dot(v2) / (v1.Length * v2.Length);
        angles.Add(Math.Acos(Math.Clamp(cos, -1, 1)) * 180 / Math.PI);
    }

    if (angles.Count == 0)
    {
        return new AngleStats(0, double.NaN, double.NaN, 0, double.NaN);
    }

    var count60 = angles.Count(v => v > 60);
    return new AngleStats(angles.Count, angles.Max(), angles.Average(), count60, (double)count60 / angles.Count);
}

// Репликация прореживания GameView.DrawPrediction после тикета 52: узел рисуется, когда
// отошёл от последнего нарисованного не меньше 1,5 px экрана; первый и последний — всегда,
// событийные узлы не вставляются. Зигзаг-метрика: углы поворота уже на прореженной полилинии.
static void ReportDecimation(
    IReadOnlyList<ShipPredictionNode> nodes,
    Vec2[] rel,
    int eventCount,
    double metersPerPixel,
    string tag)
{
    var n = nodes.Count;
    if (n < 3)
    {
        Console.WriteLine($"thinned mpp={metersPerPixel:E3}: N={n} too small");
        return;
    }

    const double thinningPx = 1.5;
    var thresholdM = thinningPx * metersPerPixel;
    var drawnIdx = new List<int> { 0 };
    for (var i = 1; i < n - 1; i++)
    {
        if ((rel[i] - rel[drawnIdx[^1]]).Length >= thresholdM)
        {
            drawnIdx.Add(i);
        }
    }

    drawnIdx.Add(n - 1);
    _ = eventCount; // события в линию больше не вставляются (тикет 52, часть 3)

    var decimated = drawnIdx.Select(i => rel[i]).ToArray();
    var stats = TurnAngleStats(decimated, 1);

    var chords = new List<double>(drawnIdx.Count);
    for (var k = 1; k < drawnIdx.Count; k++)
    {
        chords.Add(nodes[drawnIdx[k]].GameTimeSec - nodes[drawnIdx[k - 1]].GameTimeSec);
    }

    Console.WriteLine(
        $"thinned mpp={metersPerPixel:E3}: thresholdPx={thinningPx} drawnPoints={drawnIdx.Count} of N={n}");
    Console.WriteLine(
        $"  thinned zigzag: maxAngle_deg={stats.Max:F1} meanAngle_deg={stats.Mean:F2} " +
        $"count>60deg={stats.Count60} frac>60deg={stats.Frac60:F4}");
    Console.WriteLine(
        $"  chord time span_s: thinned mean={(chords.Count > 0 ? chords.Average() : double.NaN):G6} " +
        $"max={(chords.Count > 0 ? chords.Max() : double.NaN):G6}");
}

static double Min(List<double> values) => values.Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Min();
static double Max(List<double> values) => values.Where(v => !double.IsNaN(v)).DefaultIfEmpty(double.NaN).Max();
static double Mean(List<double> values)
{
    var valid = values.Where(v => !double.IsNaN(v)).ToList();
    return valid.Count > 0 ? valid.Average() : double.NaN;
}

readonly record struct AngleStats(int Samples, double Max, double Mean, int Count60, double Frac60);
