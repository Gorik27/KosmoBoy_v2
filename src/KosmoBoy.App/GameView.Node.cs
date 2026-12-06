using System.Globalization;
using System.Text.Json.Nodes;
using System.Threading;
using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Узел манёвра на карте (тикет 81). Постановка кликом по баллистической линии, ручки Δv
/// (ход только наружу), панель узла, предпросмотр траектории после узла и подача приказов
/// «в план». Математика — <see cref="ManeuverNodeMath"/> (перенос прототипа 49); линия после
/// узла — тот же численный предрасчёт, что у плановой линии
/// (<see cref="Simulation.PredictShipNodePreview"/>), поэтому пунктир предпросмотра и сплошная
/// плановая линия совпадают до пикселя.
/// </summary>
internal sealed partial class GameView
{
    // ==== Константы прототипа 49 ====

    private const double NodeHandleDistancePx = 30;
    private const double NodeHandleActiveDistancePx = 36;
    private const double NodeHandleHitPx = 12;
    private const double NodeHitPx = 14;
    private const double NodeLineHitPx = 14;
    private const double NodeMissRemovePx = 60;
    private const double NodeButtonsOffsetXPx = 52;
    private const double NodeButtonsOffsetYPx = -44;
    private const double NodeMinLeadSec = 60;
    private const double NodeDvLimitMS = 10_000;
    private const double NodeDvTotalLimitMS = 20_000;
    private const double NodeDvStepMS = 5;

    private static readonly IBrush NodeBrush = Solid("#78dce8");
    private static readonly IBrush NodeApsisBallisticBrush = Solid("#4f9bd9");
    private static readonly IBrush NodeApsisPostBrush = Solid("#8a94a6");
    private static readonly IPen NodeOutlinePen = new Pen(Solid("#05080e"), 1.5);
    private static readonly IPen NodePreviewPen =
        new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0x8a, 0x94, 0xa6)), 1.5, DashStyle.Dash);

    // Маркер узла и ручки — цвета прототипа 49 (handleDefs, drawNode).
    private static readonly IPen NodeMarkerPen = new Pen(Solid("#4f9bd9"), 1.8);
    private static readonly IPen NodeMarkerCommittedPen = new Pen(Solid("#c9d1de"), 1.8);
    private static readonly IPen NodeMarkerCommittedRingPen =
        new Pen(new SolidColorBrush(Color.FromArgb(153, 0x8a, 0x94, 0xa6)), 1.4);
    private static readonly IPen NodeHandleRimPen = new Pen(Solid("#10161f"), 1.5);
    private static readonly IPen NodeHandleRimActivePen = new Pen(Solid("#f2f6fc"), 2);
    private static readonly IBrush NodeHandleDarkBrush = Solid("#10161f");
    private static readonly IBrush NodeProgradeBrush = Solid("#4f9bd9");
    private static readonly IBrush NodeRetrogradeBrush = Solid("#d96a4f");
    private static readonly IBrush NodeRadOutBrush = Solid("#b06bd9");
    private static readonly IBrush NodeRadInBrush = Solid("#6bd9c4");
    private static readonly IBrush NodeGhostBrush =
        new SolidColorBrush(Color.FromArgb(115, 0x4f, 0x9b, 0xd9));
    private static readonly IPen NodeGhostPen =
        new Pen(new SolidColorBrush(Color.FromArgb(153, 0x4f, 0x9b, 0xd9)), 1);

    /// <summary>Цвет ручки по её направлению (прототип 49: handleDefs).</summary>
    private static IBrush NodeHandleBrush(NodeHandleKind kind) => kind switch
    {
        NodeHandleKind.Prograde => NodeProgradeBrush,
        NodeHandleKind.Retrograde => NodeRetrogradeBrush,
        NodeHandleKind.RadOut => NodeRadOutBrush,
        NodeHandleKind.RadIn => NodeRadInBrush,
        _ => NodeBrush,
    };

    // ==== Состояние узла ====

    /// <summary>План узла: момент, компоненты Δv (м/с) и счётчик витков (тикет 81).</summary>
    private NodePlan? _node;

    /// <summary>«В план» подано: приказы attitude+burn стоят в очереди симуляции.</summary>
    private bool _nodeInPlan;

    /// <summary>Редактирование открыто (панель, ручки, кнопки); после ✓/✕ сворачивается — остаётся маркер.</summary>
    private bool _nodeEditingOpen = true;

    /// <summary>Ревизия правок узла — основа ключа пересборки предпросмотра (RebuildKey).</summary>
    private int _nodeRevision;

    private string NodeRebuildKey => $"node-{_nodeRevision}";

    /// <summary>Линия предпросмотра после узла (пунктир) — до подачи «в план».</summary>
    private ShipPrediction? _nodePreviewPrediction;

    /// <summary>Фоновый расчёт предпросмотра — только живое окно.</summary>
    private ForecastWorker? _nodePreviewForecastWorker;

    /// <summary>Горизонт предпросмотра/плановой линии при узле: до узла + период орбиты после.</summary>
    private double _nodeDisplayHorizonSec;

    private string? _nodeDragKind;
    private string? _nodeDraggingSlider;
    private readonly Dictionary<string, Rect> _nodeSliderRects = [];
    private Point _nodePointer;
    private bool _nodePointerOverMap;
    private double _nodeHandleAnim;

    /// <summary>Одноразовое подавление OrderReplaced при подаче приказов узла (тикет 81: журнал — только физика).</summary>
    private bool _nodeSuppressOrderReplaced;

    /// <summary>
    /// Моменты приказов самого узла (доворот, прожиг, отмена): их OrderApplied в журнал не
    /// пишутся (тикет 81). Чужие приказы в том же окне времени журнал не трогают.
    /// </summary>
    private readonly List<(OrderKind Kind, double TimeSec)> _nodeOwnOrderApplied = new();

    private sealed record NodePlan(double TimeSec, double DvAlongMS, double DvPerpMS, int Revolutions);

    private enum NodeHandleKind
    {
        Prograde,
        Retrograde,
        RadOut,
        RadIn,
    }

    /// <summary>
    /// Производные величины узла на кадр: точка на линии, система отсчёта, орбита после узла.
    /// PostPeriodSec — период, которым живут горизонт и расстановка апсид: на фазах
    /// исполнения поданного плана он от финала численного планового прогноза (тикет 90),
    /// иначе — импульсный период PostElements.
    /// </summary>
    private sealed record NodeContext(
        NodePlan Node,
        double NowSec,
        bool InPlan,
        bool Editable,
        Vec2 FramePositionM,
        Vec2 NodeDrawPositionM,
        Point NodeScreen,
        NodeFrameInfo Frame,
        NodeOrbitElements PostElements,
        double? PostPeriodSec,
        NodeBurnPlan? Plan,
        double TurnDurationSec,
        double AnchorPeriodSec);

    // ==== Контекст узла ====

    /// <summary>Контекст узла для кадра; null — узла нет, линия не рассчитана или узел вне расчёта.</summary>
    private NodeContext? BuildNodeContext()
    {
        if (_node is not { } node
            || _simulation is null
            || _shipBallisticPrediction is not { } ballistic
            || ballistic.Nodes.Count < 2
            || _snapshot is null)
        {
            return null;
        }

        var anchorFrameBody = FindFrameBody(ballistic.FrameBodyId);
        if (anchorFrameBody is null)
        {
            return null;
        }

        // Момент узла позади якоря линии (прожиг уже начался): маркер остаётся на карте,
        // привязанный к текущей точке узла, до самой отсечки (тикет 81).
        var projectedTimeSec = Math.Max(node.TimeSec, ballistic.Nodes[0].GameTimeSec);
        if (!TryProjectTimeOnForecast(
                ballistic, projectedTimeSec, out var relPos, out var worldPos, out var worldVel, out var drawFrameId))
        {
            return null;
        }

        // Точка рисуется в рамке своего сегмента (тикет 82); вне сегментов — в якорной рамке.
        var frameBody = FindFrameBody(drawFrameId) ?? anchorFrameBody;

        NodeFrameInfo frame;
        try
        {
            frame = _simulation.ResolveNodeFrame(_playerSide, worldPos, worldVel, node.TimeSec);
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        // Направление Δv в точке узла — от скорости относительно доминирующего тела;
        // время разворота корпуса — та же оценка ядра, что в плане автопилота (тикет 119):
        // _simulation.EstimateTurnTimeSec по цели контура ориентации, собранной правилом
        // наведения ядра; приложение моменты и инерцию не собирает.
        var dvWorld = ManeuverNodeMath.DvVector(frame.RelativeVelocityMS, node.DvAlongMS, node.DvPerpMS);
        // Орбита ПОСЛЕ узла: до подачи плана — импульс от скорости с прибавленной Δv
        // (пунктир предпросмотра). После «в план» на фазах исполнения (тикет 90, Д2/Д3/Д5)
        // импульс врёт дважды: гравитационные и управленческие потери уводят реальный
        // апоцентр от импульсного, а полная Δv, прибавленная к уже частично пожатому
        // состоянию, раздувает период двойным учётом. Поэтому орбиту и период берём от
        // финального участка численного планового прогноза — той же линии, что на карте;
        // период — тем же вызовом, что у плановой линии (ClosedOrbitPeriodSecForState,
        // тикет 64), без независимых оценок.
        if (ManeuverNodeMath.ElementsFromState(
                frame.GravitationalParameterM3PerS2,
                frame.RelativePositionM,
                frame.RelativeVelocityMS + dvWorld,
                node.TimeSec) is not { } impulseElements)
        {
            return null;
        }

        var postElements = impulseElements;
        double? postPeriodSec = impulseElements.PeriodSec;
        var maneuver = OwnShip?.State.Maneuver;
        // Источник орбиты «после узла» — численный плановый прогноз (тикет 90), на всех фазах
        // поданного плана, включая Waiting (тикет 91: до подачи плана линия пунктирная и
        // импульсная математика верна; после «в план» нарисованная линия — всегда численный
        // прогноз, и маркеры обязаны браться из него же, иначе апоцентр от импульсной оценки
        // отрывается от линии ещё до старта разворота — «170 819 км» живого кадра).
        var executing = _nodeInPlan
            && maneuver is { Phase: not ManeuverPhase.Completed };
        // Пока плановый прогноз не посчитан (первый кадр после подачи), у него другое тело
        // рамки, его финал — не эллипс или горизонт ещё не дотянул до узла, орбита остаётся
        // импульсной: это окно одного кадра пересчёта, а не противоречие нарисованной линии
        // (тикет 90, приёмка; покрытие горизонтом гарантирует цикл продления в GameView.cs).
        if (executing
            && _shipPrediction is { } planned
            && string.Equals(planned.FrameBodyId, ballistic.FrameBodyId, StringComparison.Ordinal)
            && NodePostOrbit.FromPlannedFinalSegment(
                planned, frame.GravitationalParameterM3PerS2, node.TimeSec) is { Kind: NodeOrbitKind.Ellipse } plannedElements)
        {
            var finalNode = planned.Nodes[^1];
            postElements = plannedElements;
            postPeriodSec = _simulation.ClosedOrbitPeriodSecForState(finalNode.State, finalNode.GameTimeSec)
                ?? plannedElements.PeriodSec;
        }
        else if (!_nodeInPlan
            && _nodePreviewPrediction is { } preview
            && string.Equals(preview.FrameBodyId, ballistic.FrameBodyId, StringComparison.Ordinal)
            && NodePostOrbit.FromPlannedFinalSegment(
                preview, frame.GravitationalParameterM3PerS2, node.TimeSec) is { Kind: NodeOrbitKind.Ellipse } previewElements)
        {
            // До «в план» пунктир — тоже численный предпросчёт с виртуальным маневром
            // (тикет 81), поэтому маркеры обязаны браться из его финала: импульсная оценка
            // на длинном прожиге уходит с линии («апоцентр 27 091 км» живого кадра тикета 91).
            var previewFinal = preview.Nodes[^1];
            postElements = previewElements;
            postPeriodSec = _simulation.ClosedOrbitPeriodSecForState(previewFinal.State, previewFinal.GameTimeSec)
                ?? previewElements.PeriodSec;
        }

        var editable = !_snapshot.Ended && (!_nodeInPlan || maneuver is { Phase: ManeuverPhase.Waiting });

        var turnDurationSec = 0.0;
        if (dvWorld.LengthSquared > 0 && OwnShip is { } ship && _simulation is not null)
        {
            // Цель контура ориентации для узла — правилом наведения ядра: пресет
            // (prograde/retrograde) — угол относительной скорости в точке узла и угловая
            // скорость поворота этого направления, как в BurnGuidance.Live; фиксированный
            // угол — угол вектора Δv без вращения.
            if (ManeuverNodeMath.NodeIsPreset(node.DvPerpMS))
            {
                var velocityMS = frame.RelativeVelocityMS;
                var angleRad = Math.Atan2(velocityMS.Y, velocityMS.X);
                if (node.DvAlongMS < 0)
                {
                    angleRad += Math.PI;
                }

                var radiusSquared = frame.RelativePositionM.LengthSquared;
                var omegaRadPerSec = radiusSquared > 0
                    ? frame.RelativePositionM.Cross(velocityMS) / radiusSquared
                    : 0;
                turnDurationSec = _simulation.EstimateTurnTimeSec(_playerSide, angleRad, omegaRadPerSec);
            }
            else
            {
                turnDurationSec = _simulation.EstimateTurnTimeSec(_playerSide, Math.Atan2(dvWorld.Y, dvWorld.X), 0);
            }
        }

        NodeBurnPlan? plan = null;
        if (dvWorld.LengthSquared > 0)
        {
            plan = ManeuverNodeMath.BuildOrders(
                node.TimeSec,
                node.DvAlongMS,
                node.DvPerpMS,
                frame.RelativeVelocityMS,
                Math.Max(_snapshot.GameTimeSec + 1, node.TimeSec - turnDurationSec));
        }

        var anchorPeriodSec = OwnShip?.Orbit is { IsClosed: true, PeriodSec: { } period } ? period : 0;

        return new NodeContext(
            node,
            _snapshot.GameTimeSec,
            _nodeInPlan,
            editable,
            ForecastFollowsEphemeris ? Vec2.Zero : frameBody.PositionM,
            ForecastFollowsEphemeris ? relPos : frameBody.PositionM + relPos,
            _camera.WorldToScreen(ForecastFollowsEphemeris ? relPos : frameBody.PositionM + relPos),
            frame,
            postElements,
            postPeriodSec,
            plan,
            turnDurationSec,
            anchorPeriodSec);
    }

    private BodySnapshot? FindFrameBody(string? frameBodyId)
    {
        if (frameBodyId is null)
        {
            return null;
        }

        foreach (var body in Bodies)
        {
            if (string.Equals(body.Id, frameBodyId, StringComparison.Ordinal))
            {
                return body;
            }
        }

        return null;
    }

    /// <summary>Снимок тела по идентификатору (в том числе доминирующего — для маркеров апсид).</summary>

    /// <summary>
    /// Точка прогноза в момент <paramref name="timeSec"/>: относительная позиция для отрисовки
    /// (рамка берётся из сегмента, содержащего момент, — тикет 82), мировые позиция и скорость
    /// для математики узла. Интерполяция внутри одного сегмента не пересекает смену рамки.
    /// </summary>
    private bool TryProjectTimeOnForecast(
        ShipPrediction prediction,
        double timeSec,
        out Vec2 relativePosition,
        out Vec2 worldPosition,
        out Vec2 worldVelocity,
        out string? frameBodyId)
    {
        relativePosition = Vec2.Zero;
        worldPosition = Vec2.Zero;
        worldVelocity = Vec2.Zero;
        frameBodyId = null;
        var nodes = prediction.Nodes;
        var first = nodes[0];
        var last = nodes[^1];
        if (timeSec < first.GameTimeSec || timeSec > last.GameTimeSec)
        {
            return false;
        }

        // Сегмент с моментом: граница смены рамки — общая точка соседних сегментов, поэтому
        // момент на стыке попадает в любой из них; интерполяция внутри одного сегмента.
        foreach (var segment in prediction.Segments)
        {
            var segmentEnd = segment.StartIndex + segment.NodeCount - 1;
            if (timeSec < nodes[segment.StartIndex].GameTimeSec
                || timeSec > nodes[segmentEnd].GameTimeSec)
            {
                continue;
            }

            var low = segment.StartIndex;
            var high = segmentEnd;
            while (high - low > 1)
            {
                var middle = (low + high) / 2;
                if (nodes[middle].GameTimeSec <= timeSec)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }

            var a = nodes[low];
            var b = nodes[high];
            var span = b.GameTimeSec - a.GameTimeSec;
            var t = span > 1e-9 ? (timeSec - a.GameTimeSec) / span : 0;
            // Позиция для отрисовки по конвенции уровня вида (тикет 82): гелиовид — абсолютная,
            // планетный/корабельный — относительно тела рамки «сейчас».
            relativePosition = ForecastFollowsEphemeris
                ? a.State.Motion.PositionM + ((b.State.Motion.PositionM - a.State.Motion.PositionM) * t)
                : a.RelativePositionM + ((b.RelativePositionM - a.RelativePositionM) * t);
            var aState = a.State.Motion;
            var bState = b.State.Motion;
            worldPosition = aState.PositionM + ((bState.PositionM - aState.PositionM) * t);
            worldVelocity = aState.VelocityMS + ((bState.VelocityMS - aState.VelocityMS) * t);
            frameBodyId = a.FrameBodyId ?? prediction.FrameBodyId;
            return true;
        }

        // Сегментов нет (предпросмотр до публикации): прежний бинарный поиск по узлам.
        var fallbackLow = 0;
        var fallbackHigh = nodes.Count - 1;
        while (fallbackHigh - fallbackLow > 1)
        {
            var middle = (fallbackLow + fallbackHigh) / 2;
            if (nodes[middle].GameTimeSec <= timeSec)
            {
                fallbackLow = middle;
            }
            else
            {
                fallbackHigh = middle;
            }
        }

        var aNode = nodes[fallbackLow];
        var bNode = nodes[fallbackHigh];
        var fallbackSpan = bNode.GameTimeSec - aNode.GameTimeSec;
        var fraction = fallbackSpan > 1e-9 ? (timeSec - aNode.GameTimeSec) / fallbackSpan : 0;
        // Та же конвенция отрисовки, что и в ветке по сегментам (тикет 82).
        relativePosition = ForecastFollowsEphemeris
            ? aNode.State.Motion.PositionM
                + ((bNode.State.Motion.PositionM - aNode.State.Motion.PositionM) * fraction)
            : aNode.RelativePositionM + ((bNode.RelativePositionM - aNode.RelativePositionM) * fraction);
        var aMotion = aNode.State.Motion;
        var bMotion = bNode.State.Motion;
        worldPosition = aMotion.PositionM + ((bMotion.PositionM - aMotion.PositionM) * fraction);
        worldVelocity = aMotion.VelocityMS + ((bMotion.VelocityMS - aMotion.VelocityMS) * fraction);
        frameBodyId = aNode.FrameBodyId ?? prediction.FrameBodyId;
        return true;
    }

    // ==== Постановка и перетаскивание ====

    /// <summary>Масштаб Δv ручки: пиксель драга в м/с, от круговой скорости узла; Shift умножает на 5.</summary>
    private double NodeDeltaVPerPx(NodeContext ctx) =>
        Math.Max(0.5, Math.Sqrt(ctx.Frame.GravitationalParameterM3PerS2 / Math.Max(1, ctx.Frame.RelativePositionM.Length)) / 600);

    /// <summary>
    /// Проекция указателя на нарисованную баллистическую линию; false — дальше допуска.
    /// Рамка едина для всей линии (тикет 93): сегмент проецируется в системе отсчёта тела рамки.
    /// </summary>
    private bool TryProjectPointerOnForecastLine(
        ShipPrediction prediction,
        Point pointer,
        double tolerancePx,
        out double timeSec,
        out Vec2 relativePosition,
        out string? frameBodyId,
        double? minTimeSec = null,
        double? maxTimeSec = null)
    {
        timeSec = 0;
        relativePosition = Vec2.Zero;
        frameBodyId = null;

        var lastIndex = ForecastHorizon.LastDrawableNodeIndex(
            prediction.Nodes,
            prediction.AnchorGameTimeSec,
            _forecastDisplayHorizonSec ?? double.PositiveInfinity);
        if (lastIndex < 1)
        {
            return false;
        }

        var nodes = prediction.Nodes;
        if (lastIndex < 1)
        {
            return false;
        }

        // Отсечение по видимой области (тикет 96): прежде по всей линии брались ~800 пробных
        // хорд независимо от зума — при сильном приближении видимый участок попадал внутрь
        // одной длинной хорды-секущей, и указатель на линии не находил ни одной хорды ближе
        // допуска (наведение зависело от зума). Теперь сегменты отсекаются габаритами, как
        // при рисовании, а внутри видимых узлы перебираются плотно; за экраном хорды не нужны.
        var bestDistance = tolerancePx;
        var bestTime = 0.0;
        var bestRelative = Vec2.Zero;
        var bestFrameBodyId = prediction.FrameBodyId;
        var found = false;
        var segmentFrameBody = FindFrameBody(prediction.FrameBodyId);

        var halfWidthM = Bounds.Width * 0.5 * _camera.MetersPerPixel;
        var halfHeightM = Bounds.Height * 0.5 * _camera.MetersPerPixel;
        var marginM = Math.Max(Math.Max(halfWidthM, halfHeightM) * 0.1, tolerancePx * _camera.MetersPerPixel);
        var visibleMinX = _camera.CenterM.X - halfWidthM - marginM;
        var visibleMaxX = _camera.CenterM.X + halfWidthM + marginM;
        var visibleMinY = _camera.CenterM.Y - halfHeightM - marginM;
        var visibleMaxY = _camera.CenterM.Y + halfHeightM + marginM;

        // Предохранитель по стоимости: если в видимых сегментах слишком много узлов (далёкий
        // зум, вся линия на экране), перебор разрежается до ~40 000 пробных хорд — не дороже
        // прежних ~800 по всей линии на порядок.
        var visibleNodeCount = 0;
        foreach (var segment in prediction.Segments)
        {
            var start = segment.StartIndex == 0 ? 1 : segment.StartIndex;
            var end = Math.Min(segment.StartIndex + segment.NodeCount, lastIndex + 1);
            if (SegmentIntersectsViewport(segment, segmentFrameBody, visibleMinX, visibleMaxX, visibleMinY, visibleMaxY))
            {
                visibleNodeCount += end - start;
            }
        }

        var stride = Math.Max(1, visibleNodeCount / 40_000);

        foreach (var segment in prediction.Segments)
        {
            var frameBody = segmentFrameBody;
            if (!SegmentIntersectsViewport(segment, segmentFrameBody, visibleMinX, visibleMaxX, visibleMinY, visibleMaxY))
            {
                continue;
            }

            var start = segment.StartIndex == 0 ? 1 : segment.StartIndex;
            var end = Math.Min(segment.StartIndex + segment.NodeCount, lastIndex + 1);
            for (var index = start; index < end; index += stride)
            {
                var a = nodes[index - 1];
                var b = nodes[Math.Min(index, end - 1)];
                // Окно времени (тикет 81): при перетаскивании узла смотрим только сегменты
                // около текущего момента — иначе проекция прыгает на чужой виток линии.
                if (b.GameTimeSec < minTimeSec || a.GameTimeSec > maxTimeSec)
                {
                    continue;
                }

                var aScreen = _camera.WorldToScreen(ForecastNodeWorld(a, frameBody));
                var bScreen = _camera.WorldToScreen(ForecastNodeWorld(b, frameBody));
                var segmentVector = bScreen - aScreen;
                var lengthSquared = (segmentVector.X * segmentVector.X) + (segmentVector.Y * segmentVector.Y);
                var t = lengthSquared > 1e-9
                    ? Math.Clamp((((pointer.X - aScreen.X) * segmentVector.X) + ((pointer.Y - aScreen.Y) * segmentVector.Y)) / lengthSquared, 0, 1)
                    : 0;
                var q = aScreen + (segmentVector * t);
                var distance = Math.Sqrt(Math.Pow(pointer.X - q.X, 2) + Math.Pow(pointer.Y - q.Y, 2));
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    var span = b.GameTimeSec - a.GameTimeSec;
                    var timeFraction = span > 1e-9 ? t : 0;
                    bestTime = a.GameTimeSec + (span * timeFraction);
                    // Позиция для отрисовки — по конвенции уровня вида (тикет 82).
                    bestRelative = ForecastFollowsEphemeris
                        ? a.State.Motion.PositionM
                            + ((b.State.Motion.PositionM - a.State.Motion.PositionM) * timeFraction)
                        : a.RelativePositionM
                            + ((b.RelativePositionM - a.RelativePositionM) * timeFraction);
                    bestFrameBodyId = a.FrameBodyId ?? prediction.FrameBodyId;
                    found = true;
                }
            }
        }

        if (!found)
        {
            return false;
        }

        timeSec = bestTime;
        relativePosition = bestRelative;
        frameBodyId = bestFrameBodyId;
        return true;
    }

    /// <summary>Габарит сегмента прогноза пересекает видимую область камеры (тикет 96):
    /// та же геометрия, что при отсечении рисования линии, — габарит в относительных
    /// координатах тела рамки сегмента, позиция тела прибавляется.</summary>
    private bool SegmentIntersectsViewport(
        PredictionSegment segment,
        BodySnapshot? segmentFrameBody,
        double visibleMinX,
        double visibleMaxX,
        double visibleMinY,
        double visibleMaxY)
    {
        Vec2 min, max;
        if (ForecastFollowsEphemeris)
        {
            min = segment.MinAbsoluteM;
            max = segment.MaxAbsoluteM;
        }
        else
        {
            var frameOffset = segmentFrameBody?.PositionM ?? Vec2.Zero;
            min = segment.MinRelativeM + frameOffset;
            max = segment.MaxRelativeM + frameOffset;
        }

        return max.X >= visibleMinX && min.X <= visibleMaxX
            && max.Y >= visibleMinY && min.Y <= visibleMaxY;
    }

    private static readonly (NodeHandleKind Kind, string Name)[] NodeHandles =
    [
        (NodeHandleKind.Prograde, "prograde"),
        (NodeHandleKind.Retrograde, "retrograde"),
        (NodeHandleKind.RadOut, "radout"),
        (NodeHandleKind.RadIn, "radin"),
    ];

    /// <summary>
    /// Клик по карте при узле: узел и ручки начинаются первым; клик мимо узла и линии при
    /// нулевой Δv убирает узел (прототип 49). false — клик не про узел.
    /// </summary>
    private bool HandleNodeMapPressed(Point point, KeyModifiers modifiers)
    {
        if (_node is null)
        {
            // Постановка: клик рядом с баллистической линией ставит узел (тикет 81).
            if (_shipBallisticPrediction is { } ballistic
                && TryProjectPointerOnForecastLine(ballistic, point, NodeLineHitPx, out var timeSec, out _, out _))
            {
                CreateNodeAt(timeSec);
                return true;
            }

            return false;
        }

        var ctx = BuildNodeContext();
        if (ctx is null)
        {
            return false;
        }

        var distanceToNode = Math.Sqrt(Math.Pow(point.X - ctx.NodeScreen.X, 2) + Math.Pow(point.Y - ctx.NodeScreen.Y, 2));

        if (distanceToNode <= NodeHitPx)
        {
            if (!ctx.Editable)
            {
                ShowNodeBanner("Манёвр исполняется: узел больше не редактируется.");
                return true;
            }

            // Клик по узлу снова открывает редактирование (замечание приёмки тикета 81).
            _nodeEditingOpen = true;
            _nodeDragKind = "node";
            _nodePointer = point;
            return true;
        }

        if (ctx.Editable && _nodeEditingOpen && HitNodeHandle(ctx, point) is { } handle)
        {
            _nodeDragKind = handle;
            _nodePointer = point;
            return true;
        }

        // Узел один на корабль: попытка поставить второй отклоняется баннером (тикет 81).
        if (_shipBallisticPrediction is { } existingPrediction
            && TryProjectPointerOnForecastLine(existingPrediction, point, NodeLineHitPx, out _, out _, out _))
        {
            ShowNodeBanner("У корабля уже есть узел: правьте текущий — второй не ставится.");
            return true;
        }

        if (!_nodeInPlan
            && ctx.Node.DvAlongMS == 0
            && ctx.Node.DvPerpMS == 0
            && distanceToNode > NodeMissRemovePx)
        {
            // Клик мимо узла и линии: узел с нулевой Δv больше не нужен (прототип 49).
            RemoveNode(submitCancel: false);
            return true;
        }

        return false;
    }

    /// <summary>Ручка под указателем, не дальше допуска; null — мимо всех ручек.</summary>
    private string? HitNodeHandle(NodeContext ctx, Point point)
    {
        foreach (var (kind, name) in NodeHandles)
        {
            var offset = NodeHandleOffset(ctx, kind);
            var dx = point.X - ctx.NodeScreen.X - offset.X;
            var dy = point.Y - ctx.NodeScreen.Y - offset.Y;
            if ((dx * dx) + (dy * dy) <= (NodeHandleHitPx * NodeHandleHitPx))
            {
                return name;
            }
        }

        return null;
    }

    private static bool IsHandleKind(string dragKind, NodeHandleKind kind) => dragKind switch
    {
        "prograde" => kind == NodeHandleKind.Prograde,
        "retrograde" => kind == NodeHandleKind.Retrograde,
        "radout" => kind == NodeHandleKind.RadOut,
        "radin" => kind == NodeHandleKind.RadIn,
        _ => false,
    };

    /// <summary>Мировое направление «наружу» ручки: базис Δv узла (прототип 49).</summary>
    private static Vec2 NodeHandleWorldDirection(NodeContext ctx, NodeHandleKind kind)
    {
        var (u, radial) = ManeuverNodeMath.DvBasis(ctx.Frame.RelativeVelocityMS);
        return kind switch
        {
            NodeHandleKind.Prograde => u,
            NodeHandleKind.Retrograde => u * -1,
            NodeHandleKind.RadOut => radial,
            NodeHandleKind.RadIn => radial * -1,
            _ => Vec2.Zero,
        };
    }

    /// <summary>Экранное направление «наружу» ручки: мировое направление, повёрнутое камерой.</summary>
    private (double X, double Y) NodeHandleScreenDirection(NodeContext ctx, NodeHandleKind kind)
    {
        var world = NodeHandleWorldDirection(ctx, kind);
        var probeMeters = Math.Max(_camera.MetersPerPixel * 20, 1);
        var far = _camera.WorldToScreen(ctx.NodeDrawPositionM + (world * probeMeters));
        var near = _camera.WorldToScreen(ctx.NodeDrawPositionM);
        var dx = far.X - near.X;
        var dy = far.Y - near.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        return length > 1e-9 ? (dx / length, dy / length) : (0, -1);
    }

    /// <summary>Анимация активной ручки: подсветка и вытягивание на 20 % (прототип 49).</summary>
    private void AnimateNodeHandles()
    {
        var target = _nodeDragKind is not null and not "node" ? 1.0 : 0.0;
        _nodeHandleAnim += (target - _nodeHandleAnim) * 0.3;
        if (Math.Abs(_nodeHandleAnim - target) < 0.005)
        {
            _nodeHandleAnim = target;
        }
    }

    /// <summary>Экранный вектор от узла к центру ручки (с учётом анимации активной ручки).</summary>
    private Vec2 NodeHandleOffset(NodeContext ctx, NodeHandleKind kind)
    {
        var (ux, uy) = NodeHandleScreenDirection(ctx, kind);
        var extension = _nodeDragKind is not null and not "node" && IsHandleKind(_nodeDragKind, kind)
            ? (NodeHandleActiveDistancePx - NodeHandleDistancePx) * _nodeHandleAnim
            : 0;
        var distance = NodeHandleDistancePx + extension;
        return new Vec2(ux * distance, uy * distance);
    }

    /// <summary>Перемещение указателя: драг ручки/узла на карте или ползунка панели.</summary>
    private void ContinueNodePointer(Point point, KeyModifiers modifiers)
    {
        _nodePointer = point;
        if (_nodeDraggingSlider is not null)
        {
            ContinueNodeSliderDrag(point);
            return;
        }

        if (_nodeDragKind is null)
        {
            return;
        }

        var ctx = BuildNodeContext();
        if (ctx is null || !ctx.Editable)
        {
            return;
        }

        if (_nodeDragKind == "node")
        {
            if (_node is { } draggedNode
                && ctx.AnchorPeriodSec > 0
                && _shipBallisticPrediction is { } ballistic)
            {
                // Окно ±половина витка вокруг текущего момента узла: проекция не
                // перескакивает на чужой виток линии (приёмка тикета 81).
                var halfWindow = ctx.AnchorPeriodSec / 2;
                if (TryProjectPointerOnForecastLine(
                        ballistic,
                        point,
                        3 * NodeLineHitPx,
                        out var windowTimeSec,
                        out _,
                        out _,
                        minTimeSec: draggedNode.TimeSec - halfWindow,
                        maxTimeSec: draggedNode.TimeSec + halfWindow))
                {
                    SetNodeTimeFromDrag(ctx, windowTimeSec);
                }
            }
            else if (_shipBallisticPrediction is { } fallbackPrediction
                && TryProjectPointerOnForecastLine(fallbackPrediction, point, 3 * NodeLineHitPx, out var timeSec, out _, out _))
            {
                SetNodeTimeFromDrag(ctx, timeSec);
            }

            return;
        }

        // Драг ручки: проекция смещения на направление ручки, ход только наружу (прототип 49).
        var kind = _nodeDragKind switch
        {
            "prograde" => NodeHandleKind.Prograde,
            "retrograde" => NodeHandleKind.Retrograde,
            "radout" => NodeHandleKind.RadOut,
            _ => NodeHandleKind.RadIn,
        };
        var (ux, uy) = NodeHandleScreenDirection(ctx, kind);
        var proj = ((point.X - ctx.NodeScreen.X) * ux) + ((point.Y - ctx.NodeScreen.Y) * uy);
        var scale = NodeDeltaVPerPx(ctx) * (modifiers.HasFlag(KeyModifiers.Shift) ? 5 : 1);
        var outward = Math.Max(0, proj * scale);
        var value = kind is NodeHandleKind.Retrograde or NodeHandleKind.RadIn ? -outward : outward;
        value = Math.Clamp(Math.Round(value / NodeDvStepMS) * NodeDvStepMS, -NodeDvLimitMS, NodeDvLimitMS);
        if (_node is { } node)
        {
            _node = kind is NodeHandleKind.Prograde or NodeHandleKind.Retrograde
                ? node with { DvAlongMS = value }
                : node with { DvPerpMS = value };
            BumpNodeRevision();
        }
    }

    private void EndNodePointer()
    {
        _nodeDragKind = null;
        _nodeDraggingSlider = null;
    }

    /// <summary>Скорость вдоль нарисованной линии прогноза в момент времени (тикет 96):
    /// модуль скорости между соседними узлами в конвенции отрисовки уровня вида
    /// (гелиовид — абсолютная позиция, иначе — относительно тела рамки).</summary>
    private double ForecastLineSpeedAt(ShipPrediction prediction, double timeSec)
    {
        var nodes = prediction.Nodes;
        if (nodes.Count < 2 || timeSec < nodes[0].GameTimeSec || timeSec > nodes[^1].GameTimeSec)
        {
            return 0;
        }

        var low = 0;
        var high = nodes.Count - 1;
        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            if (nodes[middle].GameTimeSec <= timeSec)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }

        var a = ForecastFollowsEphemeris ? nodes[low].State.Motion.PositionM : nodes[low].RelativePositionM;
        var b = ForecastFollowsEphemeris ? nodes[high].State.Motion.PositionM : nodes[high].RelativePositionM;
        var span = nodes[high].GameTimeSec - nodes[low].GameTimeSec;
        return span > 1e-9 ? (b - a).Length / span : 0;
    }

    /// <summary>Шаг сетки времени узла в момент времени: 10 px экрана вдоль линии (тикет 96);
    /// 0 — сетки нет, время не квантуется.</summary>
    private double NodeTimeStepSecAt(ShipPrediction prediction, double timeSec) =>
        NodeTimeGrid.StepSec(_camera.MetersPerPixel, ForecastLineSpeedAt(prediction, timeSec));

    /// <summary>Квантование времени узла к сетке экранного масштаба (тикет 96): якорь —
    /// начало витка при замкнутой орбите (или 0 у незамкнутой), иначе якорь не важен,
    /// потому что виток один.</summary>
    private double SnapNodeTimeToScreenGrid(double timeSec, double revolutionStartSec)
    {
        if (_shipBallisticPrediction is not { } prediction)
        {
            return timeSec;
        }

        var step = NodeTimeStepSecAt(prediction, timeSec);
        return NodeTimeGrid.SnapSec(timeSec, revolutionStartSec, step);
    }

    /// <summary>Момент узла при перетаскивании по линии: доля внутри витка, счётчик витков сохраняется.</summary>
    private void SetNodeTimeFromDrag(NodeContext ctx, double timeSec)
    {
        if (_node is not { } node)
        {
            return;
        }

        if (ctx.AnchorPeriodSec <= 0)
        {
            timeSec = SnapNodeTimeToScreenGrid(timeSec, 0);
            SetNodeTimeAbsolute(Math.Max(ctx.NowSec + NodeMinLeadSec, timeSec));
            return;
        }

        var revolutionStart = ctx.NowSec + (node.Revolutions * ctx.AnchorPeriodSec);
        timeSec = SnapNodeTimeToScreenGrid(timeSec, revolutionStart);
        var fraction = Math.Clamp(timeSec - revolutionStart, NodeMinLeadSec, ctx.AnchorPeriodSec - NodeMinLeadSec);
        _node = node with { TimeSec = revolutionStart + fraction };
        BumpNodeRevision();
    }

    private void SetNodeTimeAbsolute(double timeSec)
    {
        if (_node is not { } node)
        {
            return;
        }

        if (_shipBallisticPrediction is { } ballistic)
        {
            var lastIndex = ForecastHorizon.LastDrawableNodeIndex(
                ballistic.Nodes,
                ballistic.AnchorGameTimeSec,
                _forecastDisplayHorizonSec ?? double.PositiveInfinity);
            if (lastIndex >= 0)
            {
                timeSec = Math.Min(timeSec, ballistic.Nodes[lastIndex].GameTimeSec - NodeMinLeadSec);
            }
        }

        _node = node with { TimeSec = Math.Max(timeSec, 0) };
        BumpNodeRevision();
    }

    /// <summary>Полная квантизация момента постановки узла (тикет 96): сетка экранного
    /// масштаба плюс разложение на витки с зажимом минимального упреждения. Единый источник
    /// формул для призрака постановки и CreateNodeAt — призрак всегда совпадает с местом
    /// клика, в том числе возле корабля и у границ витка, где зажим сдвигает время.
    /// Счётчик витков возвращается параллельно: он нужен плану узла.</summary>
    private (double TimeSec, int Revolutions) QuantizeNodePlacementTimeSec(double timeSec)
    {
        var now = _snapshot?.GameTimeSec ?? 0;
        timeSec = SnapNodeTimeToScreenGrid(timeSec, _shipBallisticPrediction?.AnchorGameTimeSec ?? 0);
        var period = OwnShip?.Orbit is { IsClosed: true, PeriodSec: { } p } ? p : 0;
        if (period > 0)
        {
            var revolutions = Math.Max(0, (int)Math.Floor((timeSec - now) / period));
            var fraction = Math.Clamp(timeSec - (now + (revolutions * period)), NodeMinLeadSec, period - NodeMinLeadSec);
            return (now + (revolutions * period) + fraction, revolutions);
        }

        return (now + Math.Max(NodeMinLeadSec, timeSec - now), 0);
    }

    private void CreateNodeAt(double timeSec)
    {
        // Сетка экранного масштаба (тикет 96): соседние положения узла ~1 px вдоль линии;
        // преобразование едино с призраком постановки (QuantizeNodePlacementTimeSec),
        // поэтому клик встаёт точно в точку призрака, включая зоны зажима упреждения.
        var placement = QuantizeNodePlacementTimeSec(timeSec);

        _node = new NodePlan(placement.TimeSec, 0, 0, placement.Revolutions);
        _nodeInPlan = false;
        _nodeEditingOpen = true;
        _nodePreviewPrediction = null;
        _nodeOwnOrderApplied.Clear();
        BumpNodeRevision();
        ShowNodeBanner("Узел манёвра поставлен: настройте Δv и подайте «в план».");
    }

    private void BumpNodeRevision() => _nodeRevision++;

    private void ShowNodeBanner(string text)
    {
        _banner = text;
        _bannerUntil = RealTimeSec + 4;
    }

    // ==== Сдвиги момента и компонент ====

    private void ShiftNodeRevolutions(int delta)
    {
        if (_node is not { } node)
        {
            return;
        }

        var ctx = BuildNodeContext();
        if (ctx is null)
        {
            return;
        }

        if (!ctx.Editable)
        {
            ShowNodeBanner("Манёвр исполняется: узел больше не редактируется.");
            return;
        }

        if (ctx.AnchorPeriodSec <= 0)
        {
            ShowNodeBanner("Орбита незамкнута: витков нет, двигайте узел по линии.");
            return;
        }

        var revolutions = Math.Max(0, node.Revolutions + delta);
        var fraction = Math.Clamp(
            node.TimeSec - (ctx.NowSec + (node.Revolutions * ctx.AnchorPeriodSec)),
            NodeMinLeadSec,
            ctx.AnchorPeriodSec - NodeMinLeadSec);
        _node = node with
        {
            Revolutions = revolutions,
            TimeSec = ctx.NowSec + (revolutions * ctx.AnchorPeriodSec) + fraction,
        };
        BumpNodeRevision();
    }

    private void AdjustNodeComponent(bool along, double direction)
    {
        if (!BeginNodeEdit() || _node is not { } node)
        {
            return;
        }

        var value = along ? node.DvAlongMS : node.DvPerpMS;
        var step = Math.Abs(value) switch
        {
            < 100 => 10,
            < 1_000 => 50,
            < 10_000 => 100,
            _ => 1_000,
        };
        var updated = Math.Round((value + (direction * step)) / NodeDvStepMS) * NodeDvStepMS;
        var alongUpdated = along ? updated : node.DvAlongMS;
        var perpUpdated = along ? node.DvPerpMS : updated;

        // Кламп итога (тикет 81): модуль Δv узла держится в 1..20 000 м/с; ноль остаётся
        // нулём — узел с нулевой Δv легитимная точка постановки, он удаляется кликом мимо.
        var magnitude = Math.Sqrt((alongUpdated * alongUpdated) + (perpUpdated * perpUpdated));
        if (magnitude > NodeDvTotalLimitMS)
        {
            alongUpdated = Math.Round(alongUpdated * NodeDvTotalLimitMS / magnitude / NodeDvStepMS) * NodeDvStepMS;
            perpUpdated = Math.Round(perpUpdated * NodeDvTotalLimitMS / magnitude / NodeDvStepMS) * NodeDvStepMS;
        }
        else if (magnitude > 0 && magnitude < 1)
        {
            alongUpdated = Math.Round(alongUpdated / magnitude / NodeDvStepMS) * NodeDvStepMS;
            perpUpdated = Math.Round(perpUpdated / magnitude / NodeDvStepMS) * NodeDvStepMS;
        }

        _node = node with { DvAlongMS = alongUpdated, DvPerpMS = perpUpdated };
        BumpNodeRevision();
    }

    private void SetNodeComponents(double along, double perp)
    {
        if (!BeginNodeEdit() || _node is not { } node)
        {
            return;
        }

        _node = node with
        {
            DvAlongMS = Math.Round(along / NodeDvStepMS) * NodeDvStepMS,
            DvPerpMS = Math.Round(perp / NodeDvStepMS) * NodeDvStepMS,
        };
        BumpNodeRevision();
    }

    /// <summary>Проверка редактируемости перед правкой; при исполнении манёвра — баннер.</summary>
    private bool BeginNodeEdit()
    {
        if (_node is null)
        {
            return false;
        }

        if (BuildNodeContext() is not { } ctx)
        {
            return false;
        }

        if (!ctx.Editable)
        {
            ShowNodeBanner("Манёвр исполняется: правки узла недоступны, отмените и поставьте новый.");
            return false;
        }

        return true;
    }

    private void ApplyNodePreset(bool circular)
    {
        if (!BeginNodeEdit() || BuildNodeContext() is not { } ctx)
        {
            return;
        }

        if (circular)
        {
            var (along, perp) = ManeuverNodeMath.PresetCircular(
                ctx.Frame.RelativePositionM,
                ctx.Frame.RelativeVelocityMS,
                ctx.Frame.GravitationalParameterM3PerS2);
            SetNodeComponents(along, perp);
            ShowNodeBanner("Пресет «круговая»: Δv до круговой орбиты в точке узла.");
        }
        else
        {
            // «Сброс» прототипа 49 — обнуление компонент узла.
            SetNodeComponents(0, 0);
            ShowNodeBanner("Пресет «сброс»: компоненты Δv обнулены.");
        }
    }

    // ==== В план и отмена ====

    /// <summary>Подача «в план» (тикет 81): attitude к направлению Δv и burn в момент узла.</summary>
    private void CommitNodeToPlan()
    {
        if (_node is null || _snapshot is null || _simulation is null)
        {
            return;
        }

        if (BuildNodeContext() is not { } ctx)
        {
            ShowNodeBanner("Узел вне расчётного горизонта: подождите пересчёт прогноза.");
            return;
        }

        if (!ctx.Editable)
        {
            ShowNodeBanner("Манёвр исполняется: план уже в работе.");
            return;
        }

        if (ctx.Plan is not { } plan)
        {
            ShowNodeBanner("Δv узла нулевая: планировать нечего — задайте компоненты Δv.");
            return;
        }

        // Приказы подаются парой (тикет 81): attitude к направлению Δv на момент начала
        // разворота, burn в момент узла. Прожиг побеждает доворот (последний поданный)
        // и ведёт разворот сам: автопилот начинает его с упреждением, как в прототипе 49.
        _nodeSuppressOrderReplaced = true;
        var attitudeAtSec = Math.Max(plan.AttitudeAtGameTimeSec, _snapshot.GameTimeSec + 0.1);
        _nodeOwnOrderApplied.Add((OrderKind.Attitude, attitudeAtSec));
        _nodeOwnOrderApplied.Add((OrderKind.Burn, plan.BurnAtGameTimeSec));
        _simulation.Submit(new Order
        {
            Kind = OrderKind.Attitude,
            Side = _playerSide,
            AtGameTimeSec = attitudeAtSec,
            Arguments = new JsonObject
            {
                ["direction_rad"] = plan.IsPreset ? PlanDirectionRad(ctx, plan) : plan.DirectionRad,
            },
        });

        var burnArguments = new JsonObject
        {
            ["delta_v_m_s"] = plan.DeltaVMS,
        };
        if (plan.IsPreset)
        {
            burnArguments["preset"] = plan.PresetPrograde ? "prograde" : "retrograde";
        }
        else
        {
            burnArguments["direction_rad"] = plan.DirectionRad;
        }

        _simulation.Submit(new Order
        {
            Kind = OrderKind.Burn,
            Side = _playerSide,
            AtGameTimeSec = plan.BurnAtGameTimeSec,
            Arguments = burnArguments,
        });
        DrainEvents();
        RefreshState();
        // Если замены приказов не случилось (первый план), одноразовое подавление гасим:
        // чужая замена приказов должна попасть в журнал как обычно.
        _nodeSuppressOrderReplaced = false;
        _nodeInPlan = true;
        // После подачи плана редактирование сворачивается: узел остаётся на карте (приёмка 81).
        _nodeEditingOpen = false;

        if (ctx.TurnDurationSec > ctx.Node.TimeSec - ctx.NowSec)
        {
            ShowNodeBanner("Манёвр в плане, но разворот может не успеть к узлу: прожиг начнётся после доворота.");
        }
        else
        {
            ShowNodeBanner($"Манёвр в плане: прожиг Δv {Formatting.Speed(plan.DeltaVMS)} через {Formatting.Duration(ctx.Node.TimeSec - ctx.NowSec)}.");
        }
    }

    /// <summary>Направление пресетного прожига узла: по скорости относительно тела в точке узла.</summary>
    private static double PlanDirectionRad(NodeContext ctx, NodeBurnPlan plan)
    {
        var angle = Math.Atan2(ctx.Frame.RelativeVelocityMS.Y, ctx.Frame.RelativeVelocityMS.X);
        return plan.PresetPrograde ? ManeuverNodeMath.Norm2Pi(angle) : ManeuverNodeMath.Norm2Pi(angle + Math.PI);
    }

    /// <summary>Убрать узел; при поданном плане — приказ cancel_maneuver отзывает доворот и прожиг.</summary>
    private void RemoveNode(bool submitCancel)
    {
        if (_node is null)
        {
            return;
        }

        if (submitCancel
            && _nodeInPlan
            && _snapshot is { } cancelSnapshot
            && !cancelSnapshot.Ended
            && _simulation is not null)
        {
            // Отмена не пишется в журнал (тикет 81): гасим и замену приказов, которую
            // подаст cancel_maneuver, и применение самой отмены.
            _nodeSuppressOrderReplaced = true;
            _nodeOwnOrderApplied.Add((OrderKind.CancelManeuver, cancelSnapshot.GameTimeSec));
            _simulation.Submit(new Order { Kind = OrderKind.CancelManeuver, Side = _playerSide, Arguments = new JsonObject() });
            DrainEvents();
            _nodeSuppressOrderReplaced = false;
            RefreshState();
        }

        _node = null;
        _nodeInPlan = false;
        _nodeEditingOpen = false;
        _nodePreviewPrediction = null;
        _nodeOwnOrderApplied.Clear();
        _nodeSliderRects.Clear();
        EndNodePointer();
        ShowNodeBanner("Узел манёвра убран.");
    }

    /// <summary>
    /// Закрытие окна узла (✕ панели): с нулевой Δv узел не нужен и удаляется,
    /// с ненулевой — узел остаётся, редактирование сворачивается (приёмка тикета 81).
    /// </summary>
    private void CloseNodeEditorOrRemove()
    {
        if (_node is not { } node)
        {
            return;
        }

        if (node.DvAlongMS == 0 && node.DvPerpMS == 0 && !_nodeInPlan)
        {
            RemoveNode(submitCancel: false);
            return;
        }

        _nodeEditingOpen = false;
        _nodeSliderRects.Clear();
        EndNodePointer();
    }

    private void CancelNodeByKey()
    {
        if (_node is not null)
        {
            RemoveNode(submitCancel: _nodeInPlan);
        }
    }

    // ==== Исполнение ====

    /// <summary>
    /// Headless-узел скриншота (--node, тикет 90): тот же <see cref="NodePlan"/>, что ставит
    /// игрок, с опциональной подачей «в план». Поля: time_sec (абсолютное игровое время),
    /// dv_along_m_s, dv_perp_m_s, in_plan (bool). Нужен приёмочным кадрам сценариев с узлом:
    /// маркеры апсид и горизонт узла живут только в состоянии вида.
    /// </summary>
    internal bool TrySetupHeadlessNode(JsonObject nodeObject, out string error)
    {
        error = string.Empty;
        if (_simulation is null || _snapshot is null)
        {
            error = "Simulation is not loaded.";
            return false;
        }

        if (nodeObject["time_sec"] is not JsonValue timeValue
            || !timeValue.TryGetValue<double>(out var timeSec)
            || !double.IsFinite(timeSec)
            || timeSec < 0)
        {
            error = "Node field 'time_sec' must be a non-negative finite number.";
            return false;
        }

        // Компоненты Δv необязательны: отсутствующее или нечисловое поле — ноль.
        double ReadComponent(string name)
        {
            if (nodeObject[name] is not JsonValue value || !value.TryGetValue<double>(out var component))
            {
                return 0;
            }

            return double.IsFinite(component) ? component : 0;
        }

        var inPlan = nodeObject["in_plan"] is JsonValue planValue && planValue.TryGetValue<bool>(out var flag) && flag;
        // Прогрев прогноза: подача «в план» строит контекст узла от баллистической линии,
        // которой до первого кадра ещё нет (headless-приёмка тикета 90).
        UpdateShipPrediction();
        _node = new NodePlan(
            timeSec,
            ReadComponent("dv_along_m_s"),
            ReadComponent("dv_perp_m_s"),
            0);
        _nodeInPlan = false;
        _nodeEditingOpen = false;
        _nodeOwnOrderApplied.Clear();

        if (inPlan)
        {
            CommitNodeToPlan();
        }

        return true;
    }

    /// <summary>Сопровождение исполнения узла: чистка завершённого (тикет 81). Автосбросы
    /// темпа на сменах фаз убраны (тикет 94): множитель ведёт сам игрок.</summary>
    private void HandleNodeExecution()
    {
        if (_node is null)
        {
            return;
        }

        if (!_nodeInPlan)
        {
            // Незапланированный узел в прошлом больше не нужен.
            if (_snapshot is { } snapshot && _node.TimeSec < snapshot.GameTimeSec - 1)
            {
                _node = null;
            }

            return;
        }

        var maneuver = OwnShip?.State.Maneuver;
        if (maneuver is null || maneuver.Phase == ManeuverPhase.Completed)
        {
            // Прожиг отсечён по Δv: узел исполнен и исчезает с карты (тикет 81).
            _node = null;
            _nodeInPlan = false;
            _nodePreviewPrediction = null;
            _nodeOwnOrderApplied.Clear();
            return;
        }
    }

    /// <summary>
    /// Остановка расчёта на приказе прожига узла (тикет 81): без паузы и без смены
    /// множителя (тикет 94) — расчёт просто останавливается у времени узла.
    /// </summary>
    private bool ReachedNodeOrderTime(double reachedGameTimeSec) =>
        _nodeInPlan
        && _node is { } node
        && Math.Abs(reachedGameTimeSec - node.TimeSec) <= 2;

    // ==== Прогноз и предпросмотр ====

    /// <summary>Горизонт при узле: время до узла плюс один период орбиты после узла (тикет 81).</summary>
    private double? NodeForecastHorizonSec()
    {
        if (_node is not { } node || _shipBallisticPrediction is not { } ballistic)
        {
            return null;
        }

        var postPeriodSec = BuildNodeContext()?.PostPeriodSec;
        postPeriodSec ??= OwnShip?.Orbit is { IsClosed: true, PeriodSec: { } period } ? period : null;
        // Узел позади якоря (прожиг начался): время до узла отсечено снизу — иначе
        // отрицательное слагаемое схлопывало горизонт плановой линии (тикет 90, Д4).
        var leadSec = Math.Max(0, node.TimeSec - ballistic.AnchorGameTimeSec);
        return NodeGoalSec(postPeriodSec, leadSec);
    }

    /// <summary>Маневр предпросмотра для пунктирной линии; null — предпросмотр не нужен.</summary>
    private ShipManeuver? BuildNodePreviewManeuver(NodeContext ctx)
    {
        if (ctx.Plan is not { } plan || _snapshot is null)
        {
            return null;
        }

        return Simulation.BuildNodePreviewManeuver(
            _snapshot.GameTimeSec,
            Math.Max(_snapshot.GameTimeSec + 1, ctx.Node.TimeSec - ctx.TurnDurationSec),
            ctx.Node.TimeSec,
            plan);
    }

    private void ClearNodePreview()
    {
        _nodePreviewPrediction = null;
    }

    /// <summary>Горизонт узла (тикет 104): единая формула <see cref="ForecastHorizon.GoalSec"/>
    /// с временем до узла в <c>extraLeadSec</c>; экранная ветка и потолок гиперболы — те же,
    /// что у баллистической линии. Фиксированного запаса для уходящей орбиты больше нет.</summary>
    private double ComputeNodeDisplayHorizonSec(NodeContext ctx)
    {
        var leadSec = Math.Max(0, ctx.Node.TimeSec - ctx.NowSec);
        return Math.Max(60, NodeGoalSec(ctx.PostPeriodSec, leadSec));
    }

    /// <summary>Расчётный горизонт узла через единую точку входа политики горизонта
    /// <see cref="ForecastHorizon.HorizonGoalSec"/> (тикеты 104, 107): экранная ветка и
    /// правило рамки звезды (тикеты 105, 106) считаются внутри.</summary>
    private double NodeGoalSec(double? postPeriodSec, double leadSec)
    {
        var starId = Bodies.FirstOrDefault(body => body.IsStar)?.Id;
        var ceilingSec = HyperbolicCeilingSecForNode();
        var frameBodyId = _forecastFrame.CoreFrameBodyId(Bodies, OwnShip);
        if (OwnShip is not { } nodeShip)
        {
            // Своего корабля нет: экранной ветки нет, горизонт — время до узла плюс виток.
            return ForecastHorizon.GoalSec(
                screenBranchSec: 0,
                currentPeriodSec: postPeriodSec,
                plannedPeriodSec: null,
                plannedHasEstimate: false,
                hyperbolicCeilingSec: ceilingSec,
                extraLeadSec: leadSec);
        }

        var speedMS = RelativeVelocity(nodeShip).Length;
        return ForecastHorizon.HorizonGoalSec(
            nodeShip,
            starId,
            frameBodyId,
            ScreenSpanM(),
            speedMS,
            postPeriodSec,
            plannedPeriodSec: null,
            plannedHasEstimate: false,
            hyperbolicCeilingSec: ceilingSec,
            extraLeadSec: leadSec);
    }

    /// <summary>Потолок гиперболы для узла: тот же предохранитель, что у прогноза корабля.</summary>
    private double HyperbolicCeilingSecForNode() =>
        _simulation is { } simulation
            ? Math.Clamp(
                simulation.HyperbolicForecastCeilingSec(_playerSide),
                HyperbolicHorizonFloorSec,
                SimulationConfig.Default.ShipPredictionHyperbolicHorizonMaxSec)
            : HyperbolicHorizonFloorSec;

    /// <summary>Голова расчёта (headless): предпросмотр узла синхронно, горизонт уже продлён.</summary>
    private void UpdateNodePreviewHeadless(double goalSec)
    {
        if (BuildNodeContext() is not { } ctx)
        {
            ClearNodePreview();
            _nodeDisplayHorizonSec = 0;
            return;
        }

        // Горизонт пунктира и маркеров после узла: до узла плюс период орбиты после (тикет 81);
        // сам предпросчёт считаем не короче — иначе финала пунктира нет, и маркеры откатываются
        // к импульсной оценке (тикет 91).
        _nodeDisplayHorizonSec = ComputeNodeDisplayHorizonSec(ctx);
        var previewGoalSec = Math.Max(goalSec, _nodeDisplayHorizonSec * 1.05);

        if (_nodeInPlan || BuildNodePreviewManeuver(ctx) is not { } previewManeuver || _simulation is null)
        {
            _nodePreviewPrediction = null;
            return;
        }

        _nodePreviewPrediction = _simulation.PredictShipNodePreview(
            _playerSide,
            previewGoalSec,
            previewManeuver,
            NodeRebuildKey,
            frameBodyId: _forecastFrame.CoreFrameBodyId(Bodies, OwnShip));
    }

    /// <summary>Живая ветка: предпросмотр узла считается в отдельном фоновом работнике.</summary>
    private void UpdateNodePreviewLive(double goalSec, string anchorStateHash)
    {
        if (BuildNodeContext() is not { } ctx)
        {
            ClearNodePreview();
            _nodeDisplayHorizonSec = 0;
            return;
        }

        // Горизонт пунктира и маркеров после узла: до узла плюс период орбиты после (тикет 81);
        // сам предпросчёт считаем не короче — иначе финала пунктира нет, и маркеры откатываются
        // к импульсной оценке (тикет 91).
        _nodeDisplayHorizonSec = ComputeNodeDisplayHorizonSec(ctx);
        var previewGoalSec = Math.Max(goalSec, _nodeDisplayHorizonSec * 1.05);

        if (_nodeInPlan || BuildNodePreviewManeuver(ctx) is not { } previewManeuver || _simulation is null)
        {
            _nodePreviewPrediction = null;
            return;
        }

        if (_nodePreviewForecastWorker is null)
        {
            // Публикуется только предпросмотр текущей ревизии узла: поколение задания несёт
            // ревизию, а правка или удаление узла делают поздний результат устаревшим.
            _nodePreviewForecastWorker = new ForecastWorker(prediction =>
            {
                if (_node is not null && !_nodeInPlan && prediction.Generation == _nodeRevision)
                {
                    Volatile.Write(ref _nodePreviewPrediction, prediction);
                }
            });
        }

        _nodePreviewForecastWorker.Submit(_simulation.CaptureNodePreviewShipForecastJob(
            _playerSide,
            previewGoalSec,
            previewManeuver,
            NodeRebuildKey,
            anchorStateHash,
            frameBodyId: _forecastFrame.CoreFrameBodyId(Bodies, OwnShip),
            generation: _nodeRevision));
    }

    // ==== Отрисовка на карте ====

    private void DrawNodeLayer(DrawingContext context)
    {
        AnimateNodeHandles();

        if (_node is null)
        {
            // Без узла слой рисует только призрак постановки (BuildNodeContext без узла
            // не построить — раньше ранний выход не давал призраку появиться).
            DrawNodeGhost(context);
            return;
        }

        if (BuildNodeContext() is not { } ctx)
        {
            return;
        }

        DrawNodeApsisMarkers(context, ctx);

        if (!_nodeInPlan && _nodePreviewPrediction is { } preview && preview.Nodes.Count >= 2)
        {
            DrawNodePreviewLine(context, preview);
        }

        DrawNodeMarker(context, ctx);
    }

    /// <summary>Призрак постановки: точка на линии и подпись «узел · через …» (тикет 81).</summary>
    private void DrawNodeGhost(DrawingContext context)
    {
        if (!_nodePointerOverMap
            || _showHelp
            || _shipBallisticPrediction is not { } ballistic
            || !TryProjectPointerOnForecastLine(ballistic, _nodePointer, NodeLineHitPx, out var timeSec, out var relPos, out var ghostFrameId))
        {
            return;
        }

        // Призрак сидит на той же сетке экранного масштаба, что встанет узел по клику
        // (тикет 96): преобразование единое — снап плюс зажим упреждения из CreateNodeAt.
        var (snappedTimeSec, _) = QuantizeNodePlacementTimeSec(timeSec);
        if (TryProjectTimeOnForecast(ballistic, snappedTimeSec, out var snappedRelPos, out _, out _, out var snappedFrameId))
        {
            timeSec = snappedTimeSec;
            relPos = snappedRelPos;
            ghostFrameId = snappedFrameId ?? ghostFrameId;
        }

        // Призрак рисуется в конвенции уровня вида (тикет 82): на гелиовиде relPos уже
        // абсолютная позиция, на планетном/корабельном — относительно тела рамки «сейчас».
        var ghostFrameBody = FindFrameBody(ghostFrameId) ?? FindFrameBody(ballistic.FrameBodyId);
        if (ghostFrameBody is null)
        {
            return;
        }

        var ghostPoint = _camera.WorldToScreen(
            ForecastFollowsEphemeris ? relPos : ghostFrameBody.PositionM + relPos);
        context.DrawEllipse(NodeGhostBrush, NodeGhostPen, ghostPoint, 5, 5);
        var now = _snapshot?.GameTimeSec ?? 0;
        Text(
            context,
            $"узел · через {Formatting.Duration(timeSec - now)}",
            ghostPoint.X + 12,
            ghostPoint.Y - 22,
            new SolidColorBrush(Color.FromArgb(191, 0x4f, 0x9b, 0xd9)),
            11);
    }

    /// <summary>Маркер узла, четыре ручки и кнопки подтверждения/отмены (прототип 49).</summary>
    private void DrawNodeMarker(DrawingContext context, NodeContext ctx)
    {
        var center = ctx.NodeScreen;
        if (IsFarOutside(center))
        {
            return;
        }

        // Маркер: голубой до плана, серый с кольцом после «в план» (drawNode прототипа).
        var committed = _nodeInPlan;
        context.DrawEllipse(
            Solid("#0b111a"),
            committed ? NodeMarkerCommittedPen : NodeMarkerPen,
            center,
            6,
            6);
        if (committed)
        {
            context.DrawEllipse(null, NodeMarkerCommittedRingPen, center, 10, 10);
        }

        if (!_nodeEditingOpen)
        {
            // Свёрнуто: интерактивные стрелки и кнопки скрыты, клик по маркеру снова открывает.
            return;
        }

        foreach (var (kind, _) in NodeHandles)
        {
            var offset = NodeHandleOffset(ctx, kind);
            var handle = new Point(center.X + offset.X, center.Y + offset.Y);
            var active = _nodeDragKind is not null and not "node" && IsHandleKind(_nodeDragKind, kind);
            var radius = 7 + (active ? _nodeHandleAnim * 2 : 0);
            context.DrawEllipse(NodeHandleBrush(kind), active ? NodeHandleRimActivePen : NodeHandleRimPen, handle, radius, radius);
            var (ux, uy) = NodeHandleScreenDirection(ctx, kind);
            // Поворот значка: локальная −Y («наружу») должна смотреть вдоль ручки (прототип 49).
            var angle = Math.Atan2(ux, uy);
            DrawNodeHandleIcon(context, kind, handle, angle, NodeHandleDarkBrush);

            // Подпись положительной составляющей цветом ручки (drawHandles прототипа).
            var own = kind switch
            {
                NodeHandleKind.Prograde => ctx.Node.DvAlongMS,
                NodeHandleKind.Retrograde => -ctx.Node.DvAlongMS,
                NodeHandleKind.RadOut => ctx.Node.DvPerpMS,
                NodeHandleKind.RadIn => -ctx.Node.DvPerpMS,
                _ => 0,
            };
            if (own > 0.5)
            {
                Text(
                    context,
                    $"{own:0} м/с",
                    handle.X + (ux * 14),
                    handle.Y + (-uy * 14) - 8,
                    NodeHandleBrush(kind),
                    10,
                    bold: true);
            }
        }

        var commitAction = (Action)(() => CommitNodeToPlan());
        var removeAction = (Action)(() => RemoveNode(submitCancel: _nodeInPlan));
        DrawNodeMapButton(
            context,
            center.X + NodeButtonsOffsetXPx,
            center.Y + NodeButtonsOffsetYPx,
            "✓",
            commitAction,
            enabled: ctx.Editable && ctx.Plan is not null,
            accent: VelocityBrush);
        DrawNodeMapButton(
            context,
            center.X + NodeButtonsOffsetXPx + 30,
            center.Y + NodeButtonsOffsetYPx,
            "✕",
            removeAction,
            enabled: true,
            accent: DangerBrush);
    }

    /// <summary>Круглая кнопка у узла: ✓ подать в план (зелёная), ✕ убрать (красная) — прототип 49, тикет 81.</summary>
    private void DrawNodeMapButton(DrawingContext context, double x, double y, string glyph, Action action, bool enabled, IBrush? accent = null)
    {
        var center = new Point(x, y);
        // Заполненный цветной круг (drawNodeButtons прототипа): ✓ зелёная, ✕ красная.
        var fill = enabled ? (accent ?? ButtonBrush) : DisabledBrush;
        context.DrawEllipse(fill, NodeHandleRimPen, center, 9, 9);
        var formatted = FormatText(glyph, 12, enabled ? NodeHandleDarkBrush : MutedBrush, bold: true);
        context.DrawText(formatted, new Point(center.X - (formatted.Width / 2), center.Y - (formatted.Height / 2)));
        if (enabled)
        {
            _hitAreas.Add(new UiHitArea(new Rect(x - 12, y - 12, 24, 24), action));
        }
    }

    /// <summary>
    /// ЕДИНЫЙ источник значков направлений (тикет 81): и ручки на карте, и значки по краям
    /// шкал панели рисуются этим методом — геометрия повторяет HANDLE_ICONS прототипа 49.
    /// Локальные координаты: −Y — «наружу» от узла; цвет — параметр места применения.
    /// </summary>
    private static void DrawNodeHandleIcon(DrawingContext context, NodeHandleKind kind, Point center, double angleRad, IBrush color)
    {
        var pen = new Pen(color, 1.3, lineCap: PenLineCap.Round);
        using (context.PushTransform(Matrix.CreateTranslation(center.X, center.Y)))
        using (context.PushTransform(Matrix.CreateRotation(angleRad)))
        {
            switch (kind)
            {
                case NodeHandleKind.Prograde:
                    // Круг с точкой и три луча через 120°: «по движению».
                    context.DrawEllipse(color, null, new Point(0, 0), 2.3, 2.3);
                    context.DrawLine(pen, new Point(0, -3.4), new Point(0, -5.8));
                    context.DrawLine(pen, new Point(2.94, 1.7), new Point(5.02, 2.9));
                    context.DrawLine(pen, new Point(-2.94, 1.7), new Point(-5.02, 2.9));
                    break;
                case NodeHandleKind.Retrograde:
                    // Три луча, контур круга и крест: «против движения».
                    context.DrawLine(pen, new Point(0, -3.4), new Point(0, -5.8));
                    context.DrawLine(pen, new Point(2.94, 1.7), new Point(5.02, 2.9));
                    context.DrawLine(pen, new Point(-2.94, 1.7), new Point(-5.02, 2.9));
                    context.DrawEllipse(null, pen, new Point(0, 0), 2.3, 2.3);
                    context.DrawLine(pen, new Point(-1.5, -1.5), new Point(1.5, 1.5));
                    context.DrawLine(pen, new Point(1.5, -1.5), new Point(-1.5, 1.5));
                    break;
                case NodeHandleKind.RadOut:
                    // Двусторонняя стрелка: оба острия наружу от узла.
                    context.DrawLine(pen, new Point(0, -2.6), new Point(0, -5.6));
                    context.DrawLine(pen, new Point(-1.7, -3.9), new Point(0, -5.6));
                    context.DrawLine(pen, new Point(1.7, -3.9), new Point(0, -5.6));
                    context.DrawLine(pen, new Point(0, 2.6), new Point(0, 5.6));
                    context.DrawLine(pen, new Point(-1.7, 3.9), new Point(0, 5.6));
                    context.DrawLine(pen, new Point(1.7, 3.9), new Point(0, 5.6));
                    break;
                case NodeHandleKind.RadIn:
                    // Двусторонняя стрелка: оба острия внутрь, к узлу.
                    context.DrawLine(pen, new Point(0, -5.6), new Point(0, -2.6));
                    context.DrawLine(pen, new Point(-1.7, -0.9), new Point(0, -2.6));
                    context.DrawLine(pen, new Point(1.7, -0.9), new Point(0, -2.6));
                    context.DrawLine(pen, new Point(0, 5.6), new Point(0, 2.6));
                    context.DrawLine(pen, new Point(-1.7, 0.9), new Point(0, 2.6));
                    context.DrawLine(pen, new Point(1.7, 0.9), new Point(0, 2.6));
                    break;
            }
        }
    }

    /// <summary>Пунктирная линия предпросмотра после узла — тот же численный предрасчёт.</summary>
    private void DrawNodePreviewLine(DrawingContext context, ShipPrediction preview)
    {
        if (preview.Nodes.Count < 2)
        {
            return;
        }

        var lastIndex = ForecastHorizon.LastDrawableNodeIndex(
            preview.Nodes,
            preview.AnchorGameTimeSec,
            _nodeDisplayHorizonSec);
        if (lastIndex < 1)
        {
            return;
        }

        // Рамка едина для всей линии (тикет 93): позиция узла — по конвенции уровня вида
        // (ForecastNodeWorld).
        var frameBody = FindFrameBody(preview.FrameBodyId);
        foreach (var segment in preview.Segments)
        {
            var start = segment.StartIndex == 0 ? 0 : segment.StartIndex;
            var end = Math.Min(segment.StartIndex + segment.NodeCount, lastIndex + 1);
            if (end - start < 1)
            {
                continue;
            }

            var previous = _camera.WorldToScreen(ForecastNodeWorld(preview.Nodes[start], frameBody));
            for (var index = start + 1; index < end; index++)
            {
                var point = _camera.WorldToScreen(ForecastNodeWorld(preview.Nodes[index], frameBody));
                var dx = point.X - previous.X;
                var dy = point.Y - previous.Y;
                if ((dx * dx) + (dy * dy) >= 2.25)
                {
                    context.DrawLine(NodePreviewPen, previous, point);
                    previous = point;
                }
            }
        }
    }

    /// <summary>
    /// Маркеры апо/перицентров с высотой над телом (тикет 81): на баллистической линии —
    /// от якорной орбиты, после узла — от орбиты с Δv. Уходящая орбита маркеров не имеет.
    /// </summary>
    private void DrawNodeApsisMarkers(DrawingContext context, NodeContext ctx)
    {
        if (OwnShip is not { } ship || _shipBallisticPrediction is not { } ballistic)
        {
            return;
        }

        var drawnEndSec = ballistic.AnchorGameTimeSec + (_forecastDisplayHorizonSec ?? double.PositiveInfinity);

        // Баллистическая линия: маркеры орбиты вокруг доминирующего тела; тело может не
        // совпадать с телом рамки прогноза (гелиоцентрический вид) — берём его снимок напрямую.
        if (ship.Orbit is { IsClosed: true } orbit
            && EccentricityVisible(orbit.Eccentricity)
            && FindFrameBody(ship.DominantBodyId) is { } dominant)
        {
            var periapsisAngle = orbit.PeriapsisLongitudeRad;
            var apoapsisAngle = periapsisAngle + Math.PI;
            var period = orbit.PeriodSec!.Value;
            var meanMotion = 2 * Math.PI / Math.Max(1, period);
            var meanAnomaly = ((orbit.MeanAnomalyRad % (2 * Math.PI)) + (2 * Math.PI)) % (2 * Math.PI);
            var anchor = ballistic.AnchorGameTimeSec;
            var timeToPeriapsis = ((2 * Math.PI) - meanAnomaly) / meanMotion;
            timeToPeriapsis %= period;
            if (timeToPeriapsis < 1)
            {
                timeToPeriapsis += period;
            }

            var timeToApoapsis = (Math.PI - meanAnomaly) / meanMotion;
            timeToApoapsis %= period;
            if (timeToApoapsis < 1)
            {
                timeToApoapsis += period;
            }

            DrawApsisMarker(
                context,
                dominant.PositionM
                    + (orbit.PeriapsisRadiusM * new Vec2(Math.Cos(periapsisAngle), Math.Sin(periapsisAngle))),
                dominant.PositionM,
                anchor + timeToPeriapsis,
                drawnEndSec,
                "перицентр",
                dominant.RadiusM,
                NodeApsisBallisticBrush);
            DrawApsisMarker(
                context,
                dominant.PositionM
                    + (orbit.ApoapsisRadiusM!.Value * new Vec2(Math.Cos(apoapsisAngle), Math.Sin(apoapsisAngle))),
                dominant.PositionM,
                anchor + timeToApoapsis,
                drawnEndSec,
                "апоцентр",
                dominant.RadiusM,
                NodeApsisBallisticBrush);
        }

        // После узла: маркеры орбиты с Δv; на фазах исполнения плана — орбита финального
        // участка численного планового прогноза (тикет 90), поэтому маркеры лежат на
        // плановой линии. Элементы орбиты заданы относительно тела узловой рамки
        // (ctx.Frame.BodyId), поэтому и центр маркеров — это тело (тикет 107, дефект B:
        // в гелио-виде тело рамки линии — Солнце, планетные радиусы от него ложились
        // внутрь солнечного диска).
        var post = ctx.PostElements;
        if (post.Kind != NodeOrbitKind.Ellipse || !EccentricityVisible(post.Eccentricity))
        {
            return;
        }

        var postBody = FindFrameBody(ctx.Frame.BodyId);
        var postCenterM = postBody?.PositionM ?? ctx.FramePositionM;
        var postBodyRadiusM = postBody?.RadiusM ?? ctx.Frame.BodyRadiusM;
        var postPeriod = ctx.PostPeriodSec ?? post.PeriodSec!.Value;
        var markerStart = Math.Max(ctx.Node.TimeSec, ctx.NowSec) + 1;
        var postEndSec = ballistic.AnchorGameTimeSec
            + Math.Max(_nodeDisplayHorizonSec, _plannedForecastDisplayHorizonSec ?? 0);
        var periapsisDirection = new Vec2(Math.Cos(post.PeriapsisArgumentRad), Math.Sin(post.PeriapsisArgumentRad));
        DrawApsisMarker(
            context,
            postCenterM + (post.PeriapsisRadiusM * periapsisDirection),
            postCenterM,
            PassTime(post.PeriapsisTimeSec, postPeriod, markerStart),
            postEndSec,
            "перицентр",
            postBodyRadiusM,
            NodeApsisPostBrush);
        DrawApsisMarker(
            context,
            postCenterM + (post.ApoapsisRadiusM!.Value * (periapsisDirection * -1)),
            postCenterM,
            PassTime(post.PeriapsisTimeSec + (postPeriod / 2), postPeriod, markerStart),
            postEndSec,
            "апоцентр",
            postBodyRadiusM,
            NodeApsisPostBrush);
    }

    private static bool EccentricityVisible(double eccentricity) => eccentricity >= 0.01;

    /// <summary>Ближайший момент >= start, когда проход periapsis повторяется с данным периодом.</summary>
    private static double PassTime(double absoluteTimeSec, double periodSec, double startSec)
    {
        if (periodSec <= 0)
        {
            return absoluteTimeSec;
        }

        var passes = Math.Ceiling((startSec - absoluteTimeSec) / periodSec);
        return absoluteTimeSec + (passes * periodSec);
    }

    private void DrawApsisMarker(
        DrawingContext context,
        Vec2 drawPositionM,
        Vec2 bodyCenterM,
        double passTimeSec,
        double horizonEndSec,
        string label,
        double bodyRadiusM,
        IBrush color)
    {
        if (passTimeSec > horizonEndSec)
        {
            return;
        }

        var point = _camera.WorldToScreen(drawPositionM);
        if (IsFarOutside(point))
        {
            return;
        }

        context.DrawEllipse(color, NodeOutlinePen, point, 3.5, 3.5);
        // Высота в подписи — от центра тела, не от длины мировой позиции: последняя на
        // гелиоцентрическом виде даёт расстояние от Солнца (тикет 90, Д1).
        var altitudeKm = NodePostOrbit.ApsisAltitudeAboveBodyM(drawPositionM, bodyCenterM, bodyRadiusM) / 1000;
        Text(
            context,
            $"{label} {altitudeKm.ToString("0", CultureInfo.CurrentCulture)} км",
            point.X + 6,
            point.Y + 4,
            MutedBrush,
            10);
    }

    // ==== Панель узла ====

    private bool NodePanelVisible => _node is not null && _nodeEditingOpen;

    /// <summary>Панель узла (тикет 81): момент, витки, компоненты Δv, пресеты, план.</summary>
    private void DrawNodePanel(DrawingContext context)
    {
        if (_node is null || !_nodeEditingOpen || BuildNodeContext() is not { } ctx)
        {
            return;
        }

        var rect = PanelRect("node");
        FillPanel(context, rect);
        using (context.PushClip(rect))
        {
            var cursor = new PanelCursor(rect, lineHeight: 16);
            _nodeSliderRects.Clear();

            // Заголовок-полоска вместо шапки (тикет 98); Skip(19) — прежний отступ тела
            // (16 + 3). Кнопка ✕ остаётся: закрывает редактор узла, хиты _hitAreas
            // проверяются раньше драга заголовка.
            DrawExpandedStripHeader(context, rect, "Узел манёвра");
            cursor.Skip(19);
            var closeButtonRect = new Rect(rect.Right - 40, rect.Y + 3, 18, 18);
            DrawButton(context, closeButtonRect, "✕", CloseNodeEditorOrRemove);

            var editable = ctx.Editable;

            // Момент узла: календарь и обратный отсчёт.
            Text(context, "Момент узла:", cursor.X, cursor.Y, MutedBrush, PanelTextSize);
            cursor.Skip(14);
            Text(context, CalendarAt(ctx.Node.TimeSec), cursor.X, cursor.Y, TextBrush, PanelTextSize, bold: true);
            cursor.Skip(14);
            Text(
                context,
                $"через {Formatting.Duration(ctx.Node.TimeSec - ctx.NowSec)}",
                cursor.X,
                cursor.Y,
                AccentBrush,
                PanelTextSize);
            cursor.Skip(17);

            // Счётчик витков: −/+ и «+1 виток» (тикет 81).
            if (ctx.AnchorPeriodSec > 0)
            {
                var revolutions = ctx.Node.Revolutions;
                var revolutionsText = revolutions switch
                {
                    0 => "в текущем витке",
                    1 => "через 1 виток",
                    < 5 => $"через {revolutions} витка",
                    _ => $"через {revolutions} витков",
                };
                var minusRect = new Rect(cursor.X, cursor.Y, 26, 20);
                DrawButton(context, minusRect, "−", () => ShiftNodeRevolutions(-1), enabled: editable && revolutions > 0);
                Text(context, revolutionsText, minusRect.Right + 8, cursor.Y + 4, TextBrush, PanelTextSize, bold: true);
                var plusRect = new Rect(minusRect.Right + 122, cursor.Y, 26, 20);
                DrawButton(context, plusRect, "+", () => ShiftNodeRevolutions(1), enabled: editable);
                cursor.Skip(25);
                var revolutionButtonRect = new Rect(cursor.X, cursor.Y, 92, 20);
                DrawButton(context, revolutionButtonRect, "+1 виток", () => ShiftNodeRevolutions(1), enabled: editable);
                cursor.Skip(25);

                // Ползунок момента: та же семантика, что перетаскивание узла по линии.
                var period = ctx.AnchorPeriodSec;
                var fraction = Math.Clamp(
                    ((ctx.Node.TimeSec - (ctx.NowSec + (ctx.Node.Revolutions * period)) - NodeMinLeadSec)
                        / (period - (2 * NodeMinLeadSec))),
                    0,
                    1);
                Text(context, "момент в витке", cursor.X, cursor.Y + 3, MutedBrush, 10);
                var sliderRect = DrawNodeSlider(context, cursor, fraction, left: cursor.X + 88, right: rect.Right - 12);
                _nodeSliderRects["time"] = sliderRect;
                cursor.Skip(21);
            }
            else
            {
                Text(context, "Орбита незамкнута: витков нет.", cursor.X, cursor.Y, MutedBrush, PanelTextSize);
                cursor.Skip(19);
            }

            // Компоненты Δv: значки по краям шкалы из единого источника (тикет 81).
            DrawNodeComponentSlider(
                context,
                cursor,
                rect,
                "Δv вдоль",
                ctx.Node.DvAlongMS,
                NodeHandleKind.Retrograde,
                NodeHandleKind.Prograde,
                "along",
                editable);
            DrawNodeComponentSlider(
                context,
                cursor,
                rect,
                "Δv радиальная",
                ctx.Node.DvPerpMS,
                NodeHandleKind.RadIn,
                NodeHandleKind.RadOut,
                "perp",
                editable);

            // Пресеты.
            var circularRect = new Rect(cursor.X, cursor.Y, 96, 22);
            DrawButton(context, circularRect, "круговая", () => ApplyNodePreset(circular: true), enabled: editable);
            var escapeRect = new Rect(circularRect.Right + 6, cursor.Y, 76, 22);
            DrawButton(context, escapeRect, "сброс", () => ApplyNodePreset(circular: false), enabled: editable);
            cursor.Skip(29);

            // Итог и предупреждения.
            if (ctx.Plan is { } plan)
            {
                var direction = plan.IsPreset
                    ? (plan.PresetPrograde ? "по движению" : "против движения")
                    : $"направление {Formatting.Angle(plan.DirectionRad)}";
                Text(
                    context,
                    $"Итог: Δv {Formatting.Speed(plan.DeltaVMS)} · {direction}",
                    cursor.X,
                    cursor.Y,
                    TextBrush,
                    PanelTextSize,
                    bold: true);
            }
            else
            {
                Text(context, "Итог: Δv 0 м/с", cursor.X, cursor.Y, MutedBrush, PanelTextSize);
            }

            cursor.Skip(17);
            if (ctx.PostElements.Kind == NodeOrbitKind.Ellipse
                && ctx.PostElements.PeriapsisRadiusM < ctx.Frame.BodyRadiusM)
            {
                Text(context, "Перицентр после узла под поверхностью тела.", cursor.X, cursor.Y, WarningBrush, 10);
                cursor.Skip(14);
            }

            if (ctx.Plan is not null && ctx.TurnDurationSec > ctx.Node.TimeSec - ctx.NowSec)
            {
                Text(context, "Разворот может не успеть к узлу.", cursor.X, cursor.Y, WarningBrush, 10);
                cursor.Skip(14);
            }

            // Действия.
            var commitRect = new Rect(cursor.X, cursor.Y, 96, 24);
            DrawButton(
                context,
                commitRect,
                _nodeInPlan ? "обновить" : "в план",
                () => CommitNodeToPlan(),
                enabled: editable && ctx.Plan is not null);
            var removeRect = new Rect(commitRect.Right + 6, cursor.Y, 82, 24);
            DrawButton(context, removeRect, "убрать", () => RemoveNode(submitCancel: _nodeInPlan));
            cursor.Skip(30);

            Text(context, "клик по линии ставит узел, ручки — Δv", cursor.X, cursor.Y, MutedBrush, 10);
            cursor.Skip(13);
            Text(context, "Backspace/Delete — отменить манёвр", cursor.X, cursor.Y, MutedBrush, 10);
        }
    }

    /// <summary>Ползунок компоненты Δv со значками направлений по краям шкалы и кнопками ± (строки прототипа 49).</summary>
    private void DrawNodeComponentSlider(
        DrawingContext context,
        PanelCursor cursor,
        Rect panelRect,
        string title,
        double valueMS,
        NodeHandleKind leftKind,
        NodeHandleKind rightKind,
        string key,
        bool editable)
    {
        // Строка «название + значение» (row прототипа); значение не выходит за край панели.
        Text(context, title, cursor.X, cursor.Y, MutedBrush, PanelTextSize);
        var valueText = $"{valueMS.ToString("+0;-0;0", CultureInfo.CurrentCulture)} м/с";
        Text(context, valueText, panelRect.Right - 88, cursor.Y, TextBrush, PanelTextSize, bold: true);
        cursor.Skip(17);

        // Строка шкалы: [значок −] [дорожка] [значок +] [−] [+]; значки цвета своего направления.
        var trackLeft = cursor.X + 24;
        var trackRight = panelRect.Right - 132;
        DrawNodeHandleIcon(context, leftKind, new Point(cursor.X + 10, cursor.Y + 8), 0, NodeHandleBrush(leftKind));
        DrawNodeHandleIcon(context, rightKind, new Point(trackRight + 12, cursor.Y + 8), 0, NodeHandleBrush(rightKind));

        var fraction = Math.Clamp((valueMS + NodeDvLimitMS) / (2 * NodeDvLimitMS), 0, 1);
        var sliderRect = DrawNodeSlider(context, cursor, fraction, left: trackLeft, right: trackRight);
        _nodeSliderRects[key] = sliderRect;

        var plusRect = new Rect(panelRect.Right - 66, cursor.Y - 3, 26, 20);
        DrawButton(context, plusRect, "+", () => AdjustNodeComponent(key == "along", 1), enabled: editable);
        var minusRect = new Rect(panelRect.Right - 96, cursor.Y - 3, 26, 20);
        DrawButton(context, minusRect, "−", () => AdjustNodeComponent(key == "along", -1), enabled: editable);
        cursor.Skip(22);
    }

    private Rect DrawNodeSlider(DrawingContext context, PanelCursor cursor, double fraction, double? left = null, double? right = null)
    {
        var x = left ?? cursor.X + 34;
        var width = Math.Max(60, (right ?? cursor.Box.Right - 12) - x);
        var rect = new Rect(x, cursor.Y, width, 14);
        var track = new Rect(x + 4, cursor.Y + 5.5, width - 8, 3);
        context.FillRectangle(DisabledBrush, track, 1.5f);
        var fillWidth = Math.Max(0, track.Width * fraction);
        context.FillRectangle(NodeBrush, new Rect(track.X, track.Y, fillWidth, track.Height), 1.5f);
        var handleX = track.X + (track.Width * fraction);
        context.DrawEllipse(TextBrush, ButtonBorderPen, new Point(handleX, track.Y + 1.5), 6, 6);
        return rect;
    }

    /// <summary>Нажатие внутри панели узла: возможен захват ползунка; false — обычная логика панели.</summary>
    private bool BeginNodeSliderDrag(Point point)
    {
        if (_node is null)
        {
            return false;
        }

        foreach (var (key, rect) in _nodeSliderRects)
        {
            var expanded = new Rect(rect.X - 4, rect.Y - 4, rect.Width + 8, rect.Height + 8);
            if (expanded.Contains(point))
            {
                _nodeDraggingSlider = key;
                ContinueNodeSliderDrag(point);
                return true;
            }
        }

        return false;
    }

    private void ContinueNodeSliderDrag(Point point)
    {
        if (_nodeDraggingSlider is not { } key
            || !_nodeSliderRects.TryGetValue(key, out var rect)
            || !BeginNodeEdit()
            || BuildNodeContext() is not { } ctx)
        {
            return;
        }

        var fraction = Math.Clamp((point.X - rect.X - 4) / Math.Max(1, rect.Width - 8), 0, 1);

        if (key == "time")
        {
            if (ctx.AnchorPeriodSec > 0 && _node is { } timeNode)
            {
                var period = ctx.AnchorPeriodSec;
                var revolutionStart = ctx.NowSec + (timeNode.Revolutions * period);
                var fractionSec = NodeMinLeadSec + (fraction * (period - (2 * NodeMinLeadSec)));
                _node = timeNode with { TimeSec = revolutionStart + fractionSec };
                BumpNodeRevision();
            }

            return;
        }

        var component = (fraction * 2 * NodeDvLimitMS) - NodeDvLimitMS;
        if (_node is { } current)
        {
            _node = key == "along"
                ? current with { DvAlongMS = Math.Round(component / NodeDvStepMS) * NodeDvStepMS }
                : current with { DvPerpMS = Math.Round(component / NodeDvStepMS) * NodeDvStepMS };
            BumpNodeRevision();
        }
    }
}
