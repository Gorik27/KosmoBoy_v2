using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Чистые расчёты апсид и горизонта узла манёвра (тикет 90). Вынесены из
/// <c>GameView.Node.cs</c> в тестируемые функции: высота апсиды считается от центра тела,
/// а не от длины абсолютной позиции; горизонт при ушедшем за якорь узле не уходит в минус;
/// орбита «после узла» на фазах исполнения плана берётся от финального участка численного
/// планового прогноза — той же линии, что рисуется на карте.
/// </summary>
internal static class NodePostOrbit
{
    /// <summary>
    /// Высота апсиды в подписи маркера: расстояние от центра тела минус радиус тела (Д1,
    /// тикет 90). Отрицательные значения (маркер внутри тела) — 0, прежнее поведение.
    /// </summary>
    public static double ApsisAltitudeAboveBodyM(Vec2 markerPositionM, Vec2 bodyCenterM, double bodyRadiusM) =>
        Math.Max(0, (markerPositionM - bodyCenterM).Length - bodyRadiusM);

    /// <summary>
    /// Горизонт при узле: время до узла плюс период орбиты после узла (Д4, тикет 90).
    /// Узел позади якоря линии (прожиг начался) — время до узла отсечено снизу нулём,
    /// симметрично <c>ComputeNodeDisplayHorizonSec</c>: горизонт равен периоду пост-орбиты.
    /// </summary>
    public static double HorizonSec(double nodeTimeSec, double anchorGameTimeSec, double? postPeriodSec) =>
        Math.Max(0, nodeTimeSec - anchorGameTimeSec) + (postPeriodSec ?? 0);

    /// <summary>
    /// Элементы орбиты финального участка численного планового прогноза (Д2/Д3/Д5, тикет 90):
    /// скорость в системе тела рамки — центральная разность по последним трём узлам линии
    /// (позиции узлов уже относительные, поэтому скорость свободна от движения тела), элементы
    /// — тем же <see cref="ManeuverNodeMath.ElementsFromState"/>. null — узлов меньше трёх,
    /// нулевой шаг или финальный участок раньше узла (прогноз ещё не дотянул до манёвра).
    /// </summary>
    public static NodeOrbitElements? FromPlannedFinalSegment(
        ShipPrediction prediction, double gravitationalParameterM3PerS2, double nodeTimeSec)
    {
        var nodes = prediction.Nodes;
        if (nodes.Count < 3)
        {
            return null;
        }

        var a = nodes[^3];
        var c = nodes[^1];
        var spanSec = c.GameTimeSec - a.GameTimeSec;
        if (!(spanSec > 0) || c.GameTimeSec <= nodeTimeSec)
        {
            return null;
        }

        // Центральная разность даёт скорость в среднем узле b: состояние (b.Position, v) —
        // точка самой нарисованной линии, поэтому апсиды от неё лежат на плановой линии.
        var b = nodes[^2];
        var velocityMS = new Vec2(
            (c.RelativePositionM.X - a.RelativePositionM.X) / spanSec,
            (c.RelativePositionM.Y - a.RelativePositionM.Y) / spanSec);
        return ManeuverNodeMath.ElementsFromState(
            gravitationalParameterM3PerS2, b.RelativePositionM, velocityMS, b.GameTimeSec);
    }
}
