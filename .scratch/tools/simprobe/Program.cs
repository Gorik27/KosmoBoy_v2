using System.Diagnostics;
using KosmoBoy.Content;
using KosmoBoy.Sim;

// Зонд тикета 70: замер производительности кадра на НОО при ×10⁷.
// Кадр = AdvanceTo на 16 мс реального времени при множителе 1e7 → 160 000 с игрового времени.
var world = ContentFiles.LoadScenario(
    @"C:\Users\Georgiy\dsh_workspace\KosmoBoy\content\scenarios\ship-korvet.json");
var simulation = Simulation.Create(world, 1);

var chunkSec = 1e7 * 0.016; // 160 000 с игрового времени на кадр
var frames = 20;
var sw = Stopwatch.StartNew();
for (var frame = 0; frame < frames; frame++)
{
    var stop = simulation.AdvanceTo(simulation.GameTimeSec + chunkSec);
    if (stop.Reason != AdvanceStop.ReachedTarget)
    {
        Console.WriteLine($"кадр {frame}: остановка {stop.Reason} на t={simulation.GameTimeSec:F0} с");
        break;
    }
}

sw.Stop();
var ship = simulation.Snapshot().Ships[0];
var earth = simulation.Snapshot().Bodies.First(b => b.Id == "earth");
var r = (ship.State.Motion.PositionM - earth.PositionM).Length;
Console.WriteLine($"кадров: {frames}, игровое время на кадр: {chunkSec:F0} с");
Console.WriteLine($"полное время: {sw.ElapsedMilliseconds} мс, на кадр: {sw.ElapsedMilliseconds / (double)frames:F1} мс");
Console.WriteLine($"итоговое t = {simulation.GameTimeSec:F0} с, |r| от Земли = {r / 1000:F0} км");
