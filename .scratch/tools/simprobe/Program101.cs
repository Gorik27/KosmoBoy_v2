using System.Globalization;
using KosmoBoy.Content;
using KosmoBoy.Sim;

// Щуп тикета 101: революция по узлам плановой линии в рамке звезды.
var scenarioPath = @"C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json";
var world = ContentFiles.LoadScenario(scenarioPath);
var simulation = Simulation.Create(world, 1);
var side = world.Sides.First(s => s.ShipId is not null);
var sideId = new SideId(side.Id);

var order = new Order
{
    Side = sideId,
    Kind = OrderKind.Burn,
    Arguments = System.Text.Json.Nodes.JsonNode.Parse(@"{""preset"":""prograde"",""delta_v_m_s"":5700}")!.AsObject(),
};
simulation.Submit(order);
simulation.AdvanceTo(600);

var star = simulation.Snapshot().Bodies.First(b => b.IsStar);
Console.WriteLine($"star={star.Id}");
// грубый горизонт: 2.5 года, узлы в рамке звезды
var forecast = simulation.PredictShip(sideId, 2.5 * 3.1556952e7, frameBodyId: star.Id);
var nodes = forecast.Nodes;
Console.WriteLine($"узлов {nodes.Count}; span {(nodes.Last().GameTimeSec - nodes.First().GameTimeSec) / 86400:F1} сут; frame={forecast.FrameBodyId}; stop={forecast.Stop}");

// реплика RevolutionPeriodSecFromEnd
static double Angle(KosmoBoy.Sim.Vec2 p) => Math.Atan2(p.Y, p.X);
static double Wrap(double a)
{
    while (a > Math.PI) a -= 2 * Math.PI;
    while (a <= -Math.PI) a += 2 * Math.PI;
    return a;
}
var lastIndex = nodes.Count - 1;
var endAngle = Angle(nodes[lastIndex].RelativePositionM);
Console.WriteLine($"end t={(nodes[lastIndex].GameTimeSec - nodes[0].GameTimeSec) / 86400:F1} сут; endAngle={endAngle}");
var endOffset = Wrap(Angle(nodes[lastIndex - 1].RelativePositionM) - endAngle);
var direction = Math.Sign(endOffset);
Console.WriteLine($"endOffset={endOffset} direction={direction}");
for (var index = lastIndex - 1; index > 0; index--)
{
    var current = nodes[index];
    var earlier = nodes[index - 1];
    if (nodes[lastIndex].GameTimeSec - earlier.GameTimeSec <= 3600) break;
    var currentOffset = Wrap(Angle(current.RelativePositionM) - endAngle);
    var earlierOffset = Wrap(Angle(earlier.RelativePositionM) - endAngle);
    var step = Wrap(Angle(earlier.RelativePositionM) - Angle(current.RelativePositionM));
    if (currentOffset * earlierOffset <= 0
        && Math.Abs(currentOffset) <= Math.PI / 2
        && Math.Abs(earlierOffset) <= Math.PI / 2
        && Math.Abs(step) < Math.PI
        && Math.Sign(step) == direction)
    {
        var fraction = currentOffset / (currentOffset - earlierOffset);
        var crossing = current.GameTimeSec + fraction * (earlier.GameTimeSec - current.GameTimeSec);
        var period = nodes[lastIndex].GameTimeSec - crossing;
        Console.WriteLine($"CROSSING at idx {index}, t-end = {period / 86400:F1} сут");
        break;
    }
}
// справочно: угловое покрытие по суткам
for (var day = 0; day <= (nodes.Last().GameTimeSec - nodes[0].GameTimeSec) / 86400; day += 100)
{
    var t = nodes[0].GameTimeSec + day * 86400.0;
    var node = nodes.FirstOrDefault(n => n.GameTimeSec >= t);
    if (node.GameTimeSec == 0 && day > 0) break;
    var off = Wrap(Angle(node.RelativePositionM) - endAngle);
    Console.WriteLine($"сутки {day}: offset={off:F3}");
}

Console.WriteLine("--- abs vs rel ---");
foreach (var day in new[] { 0, 100, 365, 730, 913 })
{
    var t = nodes[0].GameTimeSec + day * 86400.0;
    var node = nodes.OrderBy(n => Math.Abs(n.GameTimeSec - t)).First();
    var abs = Math.Atan2(node.State.Motion.PositionM.Y, node.State.Motion.PositionM.X);
    var rel = Math.Atan2(node.RelativePositionM.Y, node.RelativePositionM.X);
    var r = node.RelativePositionM.Length / 1.496e11;
    Console.WriteLine($"сутки {day}: abs={abs:F3} rel={rel:F3} r={r:F3} а.е.");
}
