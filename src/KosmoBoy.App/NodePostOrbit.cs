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
    /// Элементы орбиты финального участка численного планового прогноза (Д2/Д3/Д5, тикет 90;
    /// Д1 тикета 91): позиция — относительная среднего узла тройки; скорость в системе тела —
    /// точная мировая скорость корабля в среднем узле минус хордальная скорость тела
    /// (позиция тела восстанавливается как мировая минус относительная и дифференцируется
    /// по крайним узлам тройки — путь тела за шаг почти прямолинеен, в отличие от дуги
    /// корабля, хорда которой на вытянутых орбитах завышает скорость и разносит апсиды).
    /// Элементы — тем же <see cref="ManeuverNodeMath.ElementsFromState"/>. null — узлов
    /// меньше трёх, нулевой шаг или финальный участок раньше узла (прогноз ещё не дотянул
    /// до манёвра).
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

        var b = nodes[^2];
        var bodyPositionA = a.State.Motion.PositionM - a.RelativePositionM;
        var bodyPositionC = c.State.Motion.PositionM - c.RelativePositionM;
        var bodyVelocityMS = (bodyPositionC - bodyPositionA) / spanSec;
        var relativeVelocityMS = b.State.Motion.VelocityMS - bodyVelocityMS;
        return ManeuverNodeMath.ElementsFromState(
            gravitationalParameterM3PerS2, b.RelativePositionM, relativeVelocityMS, b.GameTimeSec);
    }

    /// <summary>
    /// Расчётный горизонт не дотянул до конца маневра (тикет 91): последний узел прогноза
    /// ещё внутри маневра, и период орбиты по такому состоянию — период недожатой орбиты,
    /// доверять ему и останавливать продление горизонта нельзя.
    /// </summary>
    public static bool NeedsHorizonExtension(ShipPrediction prediction)
    {
        var nodes = prediction.Nodes;
        if (nodes.Count == 0)
        {
            return false;
        }

        return nodes[^1].State.Maneuver is { Phase: not ManeuverPhase.Completed };
    }
}
