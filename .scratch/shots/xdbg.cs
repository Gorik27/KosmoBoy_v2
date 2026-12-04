extern alias KA;
using AM = KA::KosmoBoy.App.ApproachMarkerMath;
using KosmoBoy.Sim;
var nodes = new List<ShipPredictionNode>();
for (int i = 0; i < 401; i++) {
    var t = i * 1.0;
    var p = new Vec2(-2e6 + 1e4 * t, 0);
    nodes.Add(new ShipPredictionNode(t, new ShipState {
        Side = new SideId("player"), Motion = new ProbeState(p, new Vec2(1e4,0)),
        AngleRad = 0, AngularVelocityRadPerSec = 0,
        Tanks = new TankState[]{ new TankState(0,false) }, TankOrder = new int[]{0},
        AmmoCount = 0, DecoyCount = 0 }, p));
}
var c = new OrbitElements { SemiMajorAxisM = 1e6, Eccentricity = 0, PeriapsisLongitudeRad = 0, MeanAnomalyRad = 0 };
var r = AM.FindOrbitCrossings(nodes, nodes.Count - 1, c);
Console.WriteLine($"crossings={r.Count}");
