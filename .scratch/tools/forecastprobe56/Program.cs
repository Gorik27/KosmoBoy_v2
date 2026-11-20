using System.Diagnostics;
using KosmoBoy.Content;
using KosmoBoy.Sim;

// Замер тикета 56: горизонт на планетной орбите, появление линии с бюджетом фона
// и стоимость кадра при многолетнем горизонте с отсечением по сегментам.
var world = ContentFiles.LoadScenario("content/scenarios/ship-korvet.json");
var simulation = Simulation.Create(world, 1);
var sideId = new SideId(world.Sides.First(s => s.ShipId is not null).Id);

// 1. Горизонт по правилу тикета 56: планетный период x 1,05.
var ship = simulation.Observe(sideId).OwnShip!;
var starId = simulation.Observe(sideId).Bodies.First(b => b.IsStar).Id;
var periodSec = ship.DominantBodyId != starId && ship.Orbit.PeriodSec is { } planet
    ? planet
    : ship.SolarOrbit.PeriodSec;
var horizonSec = periodSec!.Value * 1.05;
Console.WriteLine($"Период горизонта: {horizonSec:0} с ({horizonSec / 3600.0:0.##} ч)");

// 2. Время до появления линии: бюджет 8 мс, как в интерфейсе (живое окно).
var producer = new ShipForecastProducer();
double WallClockSec() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
var job = simulation.CaptureShipForecastJob(sideId, "earth", horizonSec, "probe-hash", WallClockSec);
var firstSw = Stopwatch.StartNew();
var first = producer.Produce(job);
firstSw.Stop();
Console.WriteLine(
    $"Первая публикация: {firstSw.Elapsed.TotalMilliseconds:0.##} мс, " +
    $"покрытие {first.ComputedUntilGameTimeSec:0} с из {first.HorizonEndGameTimeSec:0} с, " +
    $"узлов {first.Nodes.Count}, stop {first.Stop}");
var calls = 1;
ShipPrediction last = first;
var fullSw = Stopwatch.StartNew();
while (last.Stop != PredictionStop.ReachedHorizon && calls < 100)
{
    job = simulation.CaptureShipForecastJob(sideId, "earth", horizonSec, "probe-hash", WallClockSec);
    last = producer.Produce(job);
    calls++;
}
fullSw.Stop();
Console.WriteLine($"Замыкание: вызовов {calls}, суммарно {fullSw.Elapsed.TotalMilliseconds:0.#} мс (лимит ~500 мс)");
var lastCallSw = Stopwatch.StartNew();
job = simulation.CaptureShipForecastJob(sideId, "earth", horizonSec, "probe-hash", WallClockSec);
var republished = producer.Produce(job);
lastCallSw.Stop();
Console.WriteLine(
    $"Кадр без продления: {lastCallSw.Elapsed.TotalMilliseconds:0.###} мс, " +
    $"тот же экземпляр: {ReferenceEquals(last, republished)}, сегментов {republished.Segments.Count}");

// 3. Стоимость кадра при многолетнем горизонте: прожиг 5000 prograde (сценарий тикета 53,
//    солнечная орбита — движение почти прямолинейное), полный прогон, отсечение по видимой области.
const double decadeSec = 10.0 * 365.0 * 86_400;
var sim2 = Simulation.Create(world, 1);
sim2.Submit(new Order
{
    Kind = OrderKind.Burn,
    Side = sideId,
    Arguments = new System.Text.Json.Nodes.JsonObject
    {
        ["delta_v_m_s"] = 5_000.0,
        ["preset"] = "prograde",
    },
});
var longJob = sim2.CaptureShipForecastJob(sideId, null, decadeSec, "probe-hash");
var longSw = Stopwatch.StartNew();
var longPrediction = producer.Produce(longJob);
while (longPrediction.Stop != PredictionStop.ReachedHorizon)
{
    longJob = sim2.CaptureShipForecastJob(sideId, null, decadeSec, "probe-hash");
    longPrediction = producer.Produce(longJob);
}
longSw.Stop();
Console.WriteLine(
    $"Многолетний горизонт: {longPrediction.Nodes.Count} узлов, сегментов {longPrediction.Segments.Count}, " +
    $"полный прогон {longSw.Elapsed.TotalMilliseconds:0} мс");

// Кадр: пересчёт сегментов при публикации + O(1)-проверка каждого сегмента + проекция видимых.
var bodies = sim2.Observe(sideId).Bodies;
var earth = bodies.First(b => b.Id == "earth");
var publishSw = Stopwatch.StartNew();
job = sim2.CaptureShipForecastJob(sideId, null, decadeSec, "probe-hash");
var frame = producer.Produce(job);
publishSw.Stop();

// Отсечение: камера у корабля (после прожига он уходит с орбиты Земли), масштабы от карты системы до ближнего плана.
var shipPos = sim2.Observe(sideId).OwnShip!.State.Motion.PositionM;
(double mpp, string name)[] views = [(1.13e9, "вся система"), (1e5, "полёт (сотни км/пкс)"), (1000.0, "ближний план")];
var widthM = 1400.0;
var heightM = 860.0;
foreach (var (mpp, name) in views)
{
    var halfW = widthM * 0.5 * mpp;
    var halfH = heightM * 0.5 * mpp;
    var margin = Math.Max(halfW, halfH) * 0.1;
    var minX = shipPos.X - halfW - margin;
    var maxX = shipPos.X + halfW + margin;
    var minY = shipPos.Y - halfH - margin;
    var maxY = shipPos.Y + halfH + margin;
    var projected = 0;
    var segments = 0;
    var cullSw = Stopwatch.StartNew();
    foreach (var segment in frame.Segments)
    {
        var sMinX = segment.MinRelativeM.X + earth.PositionM.X;
        var sMaxX = segment.MaxRelativeM.X + earth.PositionM.X;
        var sMinY = segment.MinRelativeM.Y + earth.PositionM.Y;
        var sMaxY = segment.MaxRelativeM.Y + earth.PositionM.Y;
        if (sMaxX < minX || sMinX > maxX || sMaxY < minY || sMinY > maxY)
        {
            continue;
        }

        segments++;
        projected += segment.NodeCount;
    }
    cullSw.Stop();
    Console.WriteLine(
        $"Вид «{name}»: сегментов в кадре {segments}/{frame.Segments.Count}, " +
        $"узлов на проекцию {projected}/{frame.Nodes.Count} " +
        $"({100.0 * projected / frame.Nodes.Count:0.#}%), отсечение {cullSw.Elapsed.TotalMicroseconds:0} мкс");
}

Console.WriteLine($"Публикация кадра (срез + сегменты, без продления): {publishSw.Elapsed.TotalMilliseconds:0.###} мс");
