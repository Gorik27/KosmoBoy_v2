using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using KosmoBoy.Content;
using KosmoBoy.Sim;

// Отпечаток манёвров, которых нет у консоли KosmoBoy.Cli (тикет 117, пункт 1): отмена манёвра
// во время прожига и два корабля с манёврами. Тот же поток приказов и контрольных точек, что
// у CliRunner, тот же ReportText консоли (класс внутренний, поэтому через отражение); зерно 1,
// делитель инерции ориентации AttitudeInertiaDivisor задаётся аргументом (1 = ironman,
// 100 = режим по умолчанию, вывод совпадает с kosmoboy-cli на одних входах).
//
// maneuverprobe117 <cancel|twoships> <divisor> <scenario.json> [checkpoint с ...]
//   cancel   — отложенный prograde-прожиг 1000 м/с на 600 с, отмена на 700 с, конец 1800 с;
//   twoships — каждому кораблю сценария свой манёвр: первому — немедленный prograde 1000 м/с,
//              второму — отложенный retrograde 500 м/с на 400 с; конец 1200 с.

var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
using var output = new StreamWriter(Console.OpenStandardOutput(), encoding) { AutoFlush = true };

if (args.Length < 3
    || args[0] is not ("cancel" or "twoships")
    || !TryRead(args[1], out var divisor))
{
    Console.Error.WriteLine(
        "usage: maneuverprobe117 <cancel|twoships> <divisor> <scenario.json> [checkpoint sec ...]");
    return 2;
}

var checkpoints = new List<double>();
for (var index = 3; index < args.Length; index++)
{
    if (!TryRead(args[index], out var checkpoint))
    {
        Console.Error.WriteLine($"Checkpoint {args[index]} is not a number of seconds.");
        return 2;
    }

    checkpoints.Add(checkpoint);
}

var world = ContentFiles.LoadScenario(args[2]);
var config = SimulationConfig.Default with { AttitudeInertiaDivisor = divisor };
var simulation = Simulation.Create(world, 1, config);

var shipSides = world.Sides.Where(side => side.ShipId is not null).ToList();
if (args[0] == "cancel")
{
    simulation.Submit(new Order
    {
        Kind = OrderKind.Burn,
        Side = new SideId(shipSides[0].Id),
        AtGameTimeSec = 600,
        Arguments = new JsonObject { ["delta_v_m_s"] = 1000d, ["preset"] = "prograde" },
    });
    simulation.Submit(new Order
    {
        Kind = OrderKind.CancelManeuver,
        Side = new SideId(shipSides[0].Id),
        AtGameTimeSec = 700,
    });
}
else
{
    if (shipSides.Count < 2)
    {
        Console.Error.WriteLine("Scenario does not contain two player ships.");
        return 3;
    }

    simulation.Submit(new Order
    {
        Kind = OrderKind.Burn,
        Side = new SideId(shipSides[0].Id),
        Arguments = new JsonObject { ["delta_v_m_s"] = 1000d, ["preset"] = "prograde" },
    });
    simulation.Submit(new Order
    {
        Kind = OrderKind.Burn,
        Side = new SideId(shipSides[1].Id),
        AtGameTimeSec = 400,
        Arguments = new JsonObject { ["delta_v_m_s"] = 500d, ["preset"] = "retrograde" },
    });
}

var rejection = simulation.DrainEvents()
    .FirstOrDefault(simEvent => simEvent.Kind == SimEventKind.OrderRejected);
if (rejection is not null)
{
    Console.Error.WriteLine($"Order rejected: {rejection.Message}");
    return 2;
}

// ReportText — внутренний класс консоли; ContentFiles компилируется в ту же сборку.
var reportText = typeof(ContentFiles).Assembly.GetType("KosmoBoy.Cli.ReportText")!;
var runEnd = args[0] == "cancel" ? 1800 : 1200;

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
