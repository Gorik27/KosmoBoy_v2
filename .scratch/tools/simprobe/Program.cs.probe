using System.Globalization;
using KosmoBoy.Content;
using KosmoBoy.Sim;

// Зонд: размах узлов баллистического прогноза вокруг текущего момента.
// Аргументы: <scenario.json> [t1;t2;...]
var scenarioPath = args.Length > 0 ? args[0]
    : @"C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json";
var times = new List<double> { 0, 100, 600 };
if (args.Length > 1)
{
    times = args[1].Split(';', StringSplitOptions.RemoveEmptyEntries)
        .Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToList();
}

var world = ContentFiles.LoadScenario(scenarioPath);
var simulation = Simulation.Create(world, 1);
var side = world.Sides.First(s => s.ShipId is not null);
var sideId = new SideId(side.Id);

double prev = 0;
foreach (var t in times)
{
    var target = t;
    if (target < prev)
    {
        continue;
    }

    simulation.AdvanceTo(target);
    prev = target;

    var observation = simulation.Observe(sideId);
    var ship = observation.OwnShip;
    var snapshot = simulation.Snapshot();
    var shipOrbit = ship?.Orbit;
    var period = shipOrbit is { IsClosed: true, PeriodSec: { } p } ? p : 3600;
    Console.WriteLine($"=== t = {snapshot.GameTimeSec.ToString("F1", CultureInfo.InvariantCulture)} с, период {period.ToString("F0", CultureInfo.InvariantCulture)} с ===");
    var forecast = simulation.PredictShipBallistic(sideId, period, stepBudget: 200000);
    var nodes = forecast.Nodes;
    Console.WriteLine(
        $"узлов {nodes.Count}; якорь {forecast.AnchorGameTimeSec.ToString("F1", CultureInfo.InvariantCulture)}; " +
        $"span [{nodes.First().GameTimeSec.ToString("F1", CultureInfo.InvariantCulture)} .. {nodes.Last().GameTimeSec.ToString("F1", CultureInfo.InvariantCulture)}] " +
        $"= {(nodes.Last().GameTimeSec - nodes.First().GameTimeSec).ToString("F0", CultureInfo.InvariantCulture)} с ({((nodes.Last().GameTimeSec - nodes.First().GameTimeSec) / period * 100).ToString("F0", CultureInfo.InvariantCulture)}% периода)");
    var frameBody = snapshot.Bodies.FirstOrDefault(b => b.Id == forecast.FrameBodyId);
    if (frameBody is { } fb && nodes.Count > 2)
    {
        // Угловое покрытие относительно тела рамки (планетный вид).
        var bins = new int[36];
        foreach (var node in nodes)
        {
            var rel = node.RelativePositionM;
            var ang = Math.Atan2(rel.Y, rel.X);
            bins[(int)(((ang / Math.PI + 1) / 2 * 36) % 36)]++;
        }
        Console.WriteLine("углы (10°): " + string.Join(' ', bins.Select(b => b > 0 ? "X" : ".")));
    }
}
