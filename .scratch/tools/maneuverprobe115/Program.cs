using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using KosmoBoy.Content;
using KosmoBoy.Sim;

// Отпечаток манёвра (тикет 115): тот же поток приказов и контрольных точек, что у консоли
// (CliRunner: --burn, --burn-at, --until, --checkpoint), но с заданным делителем инерции
// ориентации AttitudeInertiaDivisor (1 = ironman): у консоли такого ключа нет, а добавить его
// вне тикета нельзя. Отчёт печатается тем же ReportText консоли (класс внутренний, поэтому
// через отражение): при делителе 100 (режим по умолчанию) вывод побитово совпадает с выводом
// kosmoboy-cli на тех же аргументах — это сверка самого отпечатка. Зерно всегда 1, preset
// скоростной (prograde или retrograde), приказ прожига один, как у консоли.
//
// maneuverprobe115 <divisor> <scenario.json> <burn м/с> <prograde|retrograde> <burn-at с|immediate> <until с> [checkpoint с ...]

var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
using var output = new StreamWriter(Console.OpenStandardOutput(), encoding) { AutoFlush = true };

if (args.Length < 6
    || !TryRead(args[0], out var divisor)
    || !TryRead(args[2], out var deltaVMS)
    || args[3] is not ("prograde" or "retrograde")
    || !TryRead(args[5], out var runEnd))
{
    Console.Error.WriteLine(
        "usage: maneuverprobe115 <divisor> <scenario.json> <burn m/s> <prograde|retrograde> "
        + "<burn-at sec|immediate> <until sec> [checkpoint sec ...]");
    return 2;
}

double? burnAtSec = null;
if (args[4] != "immediate")
{
    if (!TryRead(args[4], out var burnAtValue))
    {
        Console.Error.WriteLine("Burn time must be a number of seconds or 'immediate'.");
        return 2;
    }

    burnAtSec = burnAtValue;
}

var checkpoints = new List<double>();
for (var index = 6; index < args.Length; index++)
{
    if (!TryRead(args[index], out var checkpoint) || checkpoint > runEnd)
    {
        Console.Error.WriteLine($"Checkpoint {args[index]} is not a number of seconds up to {runEnd}.");
        return 2;
    }

    checkpoints.Add(checkpoint);
}

var world = ContentFiles.LoadScenario(args[1]);
var config = SimulationConfig.Default with { AttitudeInertiaDivisor = divisor };
var simulation = Simulation.Create(world, 1, config);
var sideId = new SideId(world.Sides.First(side => side.ShipId is not null).Id);

// Тот же приказ, что собирает CliRunner для --burn/--burn-at/--burn-preset.
simulation.Submit(new Order
{
    Kind = OrderKind.Burn,
    Side = sideId,
    AtGameTimeSec = burnAtSec,
    Arguments = new JsonObject { ["delta_v_m_s"] = deltaVMS, ["preset"] = args[3] },
});

var rejection = simulation.DrainEvents()
    .FirstOrDefault(simEvent => simEvent.Kind == SimEventKind.OrderRejected);
if (rejection is not null)
{
    Console.Error.WriteLine($"Order rejected: {rejection.Message}");
    return 2;
}

// ReportText — внутренний класс консоли; ContentFiles компилируется в ту же сборку.
var reportText = typeof(ContentFiles).Assembly.GetType("KosmoBoy.Cli.ReportText")!;

foreach (var checkpoint in checkpoints)
{
    AdvanceToEnd(simulation, checkpoint);
    output.Write(Invoke(reportText, "FormatCheckpoint", simulation.Snapshot()));
}

AdvanceToEnd(simulation, runEnd);

var finalSnapshot = simulation.Snapshot();
if ((finalSnapshot.Probe is not null || finalSnapshot.Ships.Count > 0)
    && (checkpoints.Count == 0 || checkpoints[^1] < runEnd))
{
    output.Write(Invoke(reportText, "FormatFinalState", finalSnapshot));
}

output.Write(Invoke(reportText, "Format", simulation.Report()));
return 0;

static bool TryRead(string text, out double value) =>
    double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

// Цикл досрочных остановок дословно как AdvanceToEnd консоли (CliRunner), без датчика логирования.
static void AdvanceToEnd(Simulation simulation, double endSec)
{
    var lastStopSec = double.NegativeInfinity;
    var repeats = 0;

    for (var guard = 0; guard < 1_000_000; guard++)
    {
        var result = simulation.AdvanceTo(endSec);
        if (result.Reason is AdvanceStop.ReachedTarget or AdvanceStop.BattleEnded
            || result.ReachedGameTimeSec >= endSec - 1e-9)
        {
            return;
        }

        if (Math.Abs(result.ReachedGameTimeSec - lastStopSec) <= 1e-9)
        {
            repeats++;
            if (repeats > 1000)
            {
                return;
            }
        }
        else
        {
            lastStopSec = result.ReachedGameTimeSec;
            repeats = 0;
        }
    }
}

static string Invoke(Type reportText, string methodName, object argument) =>
    (string)reportText.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [argument])!;
