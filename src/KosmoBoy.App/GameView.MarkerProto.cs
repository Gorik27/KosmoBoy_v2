using Avalonia;
using Avalonia.Media;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Прототип тикета 103: отрисовка маркеров сближения («а») и пересечения орбит («б») на линиях
/// прогноза и клик по маркеру — постановка узла манёвра в момент маркера. Throwaway-код ветки
/// <c>prototype/approach-markers</c>, в основную ветку не мержится.
///
/// Маркеры считаются для цели — выделенного на карте тела (<see cref="GameView.TargetBody"/>);
/// смена выделения меняет состав маркеров через пересчёт кэша. Маркер «а» — пара оранжевых
/// «домиков» (стрелки вершинами друг на друга): один на точке сближения линии прогноза,
/// второй — на позиции цели в этот момент; подпись при сближении внутри SOI из трёх строк
/// (дистанция, относительная скорость, T−), у дальнего якоря — короткая (дистанция, T−).
/// Маркер «б» — зелёный залитый кружок (меньше маркера узла) с короткой подписью времени
/// прохода «T−…» (решение по прототипу — только время). Клик по маркеру ставит узел в момент
/// сближения («а») или момент прохода корабля через точку пересечения («б») — тем же
/// <c>CreateNodeAt</c>, что клик по линии.
/// </summary>
internal sealed partial class GameView
{
    private static readonly IBrush CrossingMarkerFillBrush = new SolidColorBrush(Color.FromArgb(0xB4, 0x5f, 0xd3, 0x5f));
    private static readonly IPen CrossingMarkerPen = new Pen(Solid("#5fd35f"), 1.5);

    /// <summary>
    /// Палитра пар маркеров «а» (решение заказчика от 12-01-2100: соседние сближения не должны
    /// повторять цвет — каждая пара домиков «корабль ⇄ цель» своего цвета, подпись тем же
    /// цветом). Размер = MaxApproaches; зелёный «б» (#5fd35f) в палитру не входит.
    /// </summary>
    private static readonly (IBrush Fill, IPen Pen)[] ApproachPalette =
    [
        (new SolidColorBrush(Color.FromArgb(0xB4, 0xE8, 0xA3, 0x3D)), new Pen(Solid("#c78a1e"), 1.5)),   // оранжевый
        (new SolidColorBrush(Color.FromArgb(0xB4, 0x4F, 0xC3, 0xF7)), new Pen(Solid("#2b8fc2"), 1.5)),   // голубой
        (new SolidColorBrush(Color.FromArgb(0xB4, 0xF0, 0x62, 0x92)), new Pen(Solid("#c24568"), 1.5)),   // розовый
        (new SolidColorBrush(Color.FromArgb(0xB4, 0xFF, 0xD5, 0x4F)), new Pen(Solid("#c7a41e"), 1.5)),   // жёлтый
        (new SolidColorBrush(Color.FromArgb(0xB4, 0xBA, 0x68, 0xC8)), new Pen(Solid("#8e46a0"), 1.5)),   // сиреневый
        (new SolidColorBrush(Color.FromArgb(0xB4, 0x26, 0xA6, 0x9A)), new Pen(Solid("#1a7a72"), 1.5)),   // бирюзовый
        (new SolidColorBrush(Color.FromArgb(0xB4, 0xFF, 0x8A, 0x65)), new Pen(Solid("#c25a3e"), 1.5)),   // коралловый
        (new SolidColorBrush(Color.FromArgb(0xB4, 0x9F, 0xA8, 0xDA)), new Pen(Solid("#6f79b0"), 1.5)),   // индigo
        (new SolidColorBrush(Color.FromArgb(0xB4, 0xF4, 0x43, 0x36)), new Pen(Solid("#b52a20"), 1.5)),   // красный
        (new SolidColorBrush(Color.FromArgb(0xB4, 0xA1, 0x88, 0x7F)), new Pen(Solid("#7a6055"), 1.5)),   // коричневый
    ];

    private const double ApproachMarkerRadiusPx = 10;
    private const double CrossingMarkerRadiusPx = 4;
    private const double MarkerHitPx = 12;

    /// <summary>Кэш маркеров линии: пересчёт при смене экземпляра прогноза или цели.</summary>
    private sealed record MarkerSet(
        ShipPrediction Prediction,
        string TargetBodyId,
        ApproachMarkerMath.Approach[] Approach,
        ApproachMarkerMath.Crossing[] Crossing);

    private MarkerSet? _protoBallisticMarkers;
    private MarkerSet? _protoPlannedMarkers;
    private MarkerSet? _protoPreviewMarkers;

    /// <summary>Прототип 103: цель маркеров для headless-кадра; null — сброс выделения.
    /// Ручной признак обязателен: иначе авто-выбор цели (ближайшее тело) перебивает кадр.</summary>
    public void HeadlessSetTargetBody(string? bodyId)
    {
        _targetTrackId = null;
        _targetBodyId = bodyId;
        _targetIsManual = bodyId is not null;
    }

    /// <summary>Прототип 103: масштаб кадра после прогона времени — поверх автоподбора тикета 44.</summary>
    public void HeadlessForceMetersPerPixel(double metersPerPixel) => _camera.SetMetersPerPixel(metersPerPixel);

    /// <summary>Радиус сферы доминирования цели a·(μ/μ★)^0,4; null — у тела нет орбиты вокруг звезды.</summary>
    private static double? SphereOfInfluenceRadiusM(BodySnapshot target, IReadOnlyList<BodySnapshot> bodies)
    {
        if (target.Orbit is not { } orbit)
        {
            return null;
        }

        var star = SnapshotBodySearch.Star(bodies);
        if (star is null || star.MassKg <= 0)
        {
            return null;
        }

        const double gravitationalConstant = 6.6743e-11;
        var ratio = (gravitationalConstant * target.MassKg) / (gravitationalConstant * star.MassKg);
        return orbit.SemiMajorAxisM * Math.Pow(ratio, 0.4);
    }

    /// <summary>Линия прогноза, для которой считается набор маркеров: определяет кэш и горизонт.</summary>
    private enum MarkerLineKind
    {
        Ballistic,
        Planned,
        Preview,
    }

    private MarkerSet? ComputeMarkerSet(ShipPrediction? prediction, BodySnapshot target, double soiM, MarkerLineKind kind)
    {
        // Корабль уже на замкнутой орбите вокруг цели (рамка прогноза — само целевое тело):
        // маркеры «а» и «б» не рисуются (решение заказчика от 12-01-2100) — сближение/пересечение
        // с орбитой, вокруг которой корабль уже витает, не событие планирования. До чтения кэша:
        // в этом состоянии кэш всегда пуст.
        if (prediction is not null && string.Equals(prediction.FrameBodyId, target.Id, StringComparison.Ordinal))
        {
            return null;
        }

        var cached = kind switch
        {
            MarkerLineKind.Planned => _protoPlannedMarkers,
            MarkerLineKind.Preview => _protoPreviewMarkers,
            _ => _protoBallisticMarkers,
        };
        if (cached is not null
            && ReferenceEquals(cached.Prediction, prediction)
            && string.Equals(cached.TargetBodyId, target.Id, StringComparison.Ordinal))
        {
            return cached;
        }

        if (prediction is null || prediction.Nodes.Count < 3 || _simulation is null)
        {
            return null;
        }

        var horizonSec = kind switch
        {
            MarkerLineKind.Planned => _plannedForecastDisplayHorizonSec,
            MarkerLineKind.Preview => _nodeDisplayHorizonSec,
            _ => _forecastDisplayHorizonSec,
        };
        // Маркеры ищутся по всему расчётному прогнозу, а не по отображаемому горизонту
        // (решение тикета 103, дефект с живого кадра: на корабельном уровне горизонт короче
        // гелиоцентрического — планетная рамка, «один виток» — и сближение, которое
        // «События» уже предсказали, оставалось за срезом линии; на гелио-виде маркер был).
        // Отображаемый горизонт остаётся правилом линии: маркер может висеть на продолжении
        // траектории за видимой линией — это информативнее пропуска события.
        var lastIndex = prediction.Nodes.Count - 1;
        BodyState? TargetStateAt(double timeSec) => _simulation.BodyStateAtTime(target.Id, timeSec);
        // Порог показа «а» — дистанция интереса (доля орбиты цели), не SOI: SOI остаётся
        // границей стиля маркера (жирный/точка), см. решение в тикете 103.
        var interestM = target.Orbit is { } interestOrbit
            ? ApproachMarkerMath.ApproachInterestOrbitFraction * interestOrbit.SemiMajorAxisM
            : soiM;
        var approach = ApproachMarkerMath.FindClosestApproaches(
            prediction.Nodes, lastIndex, TargetStateAt, interestM);
        var crossing = target.Orbit is { } orbit
            ? ApproachMarkerMath.FindOrbitCrossings(prediction.Nodes, lastIndex, orbit)
            : [];
        var set = new MarkerSet(
            prediction,
            target.Id,
            [.. approach],
            [.. crossing]);
        switch (kind)
        {
            case MarkerLineKind.Planned:
                _protoPlannedMarkers = set;
                break;
            case MarkerLineKind.Preview:
                _protoPreviewMarkers = set;
                break;
            default:
                _protoBallisticMarkers = set;
                break;
        }

        return set;
    }

    /// <summary>Маркеры обеих линий прогноза; вызывается из рендера после отрисовки линий.</summary>
    private void DrawApproachMarkersPrototype(DrawingContext context)
    {
        if (_simulation is null || _snapshot is null)
        {
            return;
        }

        var target = TargetBody();
        if (target is null || target.IsStar || SphereOfInfluenceRadiusM(target, Bodies) is not { } soiM)
        {
            _protoBallisticMarkers = null;
            _protoPlannedMarkers = null;
            _protoPreviewMarkers = null;
            return;
        }

        // Плановая линия строится «до тела сближения» (approachBodyId) — именно её узлы
        // содержат сближение, которое показывает панель «События» (дефект с живого кадра:
        // после завершения манёвра HasPlannedOrders=false, и маркеры по этой линии не
        // считались, а зум-горизонт баллистической линии был короче сближения). Поэтому
        // набор плановой линии считается всегда, независимо от наличия незавершённых приказов;
        // сама линия рисуется по прежним правилам.
        var plannedSet = ComputeMarkerSet(_shipPrediction, target, soiM, MarkerLineKind.Planned);
        var ballisticSet = ComputeMarkerSet(_shipBallisticPrediction, target, soiM, MarkerLineKind.Ballistic);
        // Пунктир предпросмотра после узла (до подачи «в план»): маркеры — основное назначение
        // линии (решение по тикету 103), горизонт тот же, что рисует пунктир (_nodeDisplayHorizonSec).
        var previewSet = _nodeInPlan || _nodePreviewPrediction is null
            ? null
            : ComputeMarkerSet(_nodePreviewPrediction, target, soiM, MarkerLineKind.Preview);

        // Иерархия маркеров при планировании (решение заказчика от 12-01-2100): пунктир
        // предпросмотра > плановая серая > баллистическая. Пока старшая линия показывает
        // события, младшие не рисуются: на совпадающих участках траектории (до манёвра
        // линии идентичны) маркеры наслаивались бы друг на друга.
        if (previewSet is { } previewActive && (previewActive.Approach.Length > 0 || previewActive.Crossing.Length > 0))
        {
            plannedSet = null;
            ballisticSet = null;
        }
        else if (_simulation.HasPlannedOrders(_playerSide)
                 && plannedSet is { } plannedActive
                 && (plannedActive.Approach.Length > 0 || plannedActive.Crossing.Length > 0))
        {
            ballisticSet = null;
        }

        if (ballisticSet is not null)
        {
            DrawMarkerSet(context, ballisticSet, soiM);
        }

        if (plannedSet is not null)
        {
            DrawMarkerSet(context, plannedSet, soiM);
        }

        if (previewSet is not null)
        {
            DrawMarkerSet(context, previewSet, soiM);
        }
    }

    private void DrawMarkerSet(DrawingContext context, MarkerSet set, double soiM)
    {
        var nodes = set.Prediction.Nodes;
        var nowSec = _snapshot?.GameTimeSec ?? 0;
        var pairIndex = 0;

        foreach (var marker in set.Approach)
        {
            if (marker.NodeIndex >= nodes.Count)
            {
                continue;
            }

            var point = MarkerNodeScreenPoint(set, nodes[marker.NodeIndex]);
            if (!IsInside(point, 40))
            {
                continue;
            }

            // Двухуровневый маркер «а» (решение по тикету 103): внутри SOI — «домик» с полной
            // подписью (динамически значимое сближение, возможен вход в сферу и торможение
            // у перицентра); в пределах дистанции интереса, но вне SOI — уменьшенный «домик»
            // с короткой подписью: якорь планирования встречи, не место торможения.
            // Парный маркер — на позиции цели в момент сближения. Ориентация домика —
            // перпендикулярно своей линии (решение заказчика от 12-01-2100), сторона
            // выбирается так, чтобы вершина смотрела на парный маркер пары. Цвет пары —
            // из палитры по номеру пары.
            var withinSoi = marker.DistanceM <= soiM;
            var scale = withinSoi ? 1.0 : 0.55;
            var palette = ApproachPalette[Math.Min(pairIndex, ApproachPalette.Length - 1)];
            pairIndex++;
            var node = nodes[marker.NodeIndex];
            var targetWorld = MarkerTargetWorld(set, node, marker.TimeSec, marker.TargetPositionM);
            if (targetWorld is not { } targetWorldM)
            {
                continue;
            }

            var targetPoint = _camera.WorldToScreen(targetWorldM);
            var tangent = LineTangentScreenAngle(set, marker.NodeIndex);
            // Вершина домика — вдоль +X локальных координат; ставим её поперёк линии,
            // в ту из двух сторон нормали, где лежит парный маркер.
            var toTargetAngle = Math.Atan2(targetPoint.Y - point.Y, targetPoint.X - point.X);
            var shipAngle = PerpendicularAngle(tangent, toTargetAngle);
            DrawHouseMarker(context, point, shipAngle, scale, palette.Fill, palette.Pen);
            if (_simulation?.BodyStateAtTime(set.TargetBodyId, marker.TimeSec) is { } targetState
                && targetState.VelocityMS.LengthSquared > 0
                && MarkerTargetWorld(set, node, marker.TimeSec, marker.TargetPositionM + targetState.VelocityMS)
                    is { } targetAheadWorld)
            {
                var targetAhead = _camera.WorldToScreen(targetAheadWorld);
                var targetTangent = Math.Atan2(targetAhead.Y - targetPoint.Y, targetAhead.X - targetPoint.X);
                var targetAngle = PerpendicularAngle(targetTangent, toTargetAngle + Math.PI);
                DrawHouseMarker(context, targetPoint, targetAngle, scale, palette.Fill, palette.Pen);
            }

            if (!withinSoi)
            {
                // Короткая подпись дальнего якоря: только дистанция и T−.
                var anchorX = point.X + 8;
                Text(context, Formatting.Distance(marker.DistanceM), anchorX, point.Y - 22, palette.Fill, 9);
                Text(
                    context,
                    $"T−{Formatting.Duration(marker.TimeSec - nowSec)}",
                    anchorX,
                    point.Y - 9,
                    palette.Fill,
                    9);
                continue;
            }

            // Подпись «а» (три строки): дистанция, относительная скорость, время до сближения.
            var labelX = point.X + ApproachMarkerRadiusPx + 6;
            var labelY = point.Y - 44;
            Text(context, Formatting.Distance(marker.DistanceM), labelX, labelY, palette.Fill, 10);
            Text(context, Formatting.Speed(marker.RelativeSpeedMS), labelX, labelY + 13, palette.Fill, 10);
            Text(
                context,
                $"T−{Formatting.Duration(marker.TimeSec - nowSec)}",
                labelX,
                labelY + 26,
                palette.Fill,
                10);
        }

        foreach (var marker in set.Crossing)
        {
            if (marker.NodeIndex >= nodes.Count)
            {
                continue;
            }

            var point = MarkerNodeScreenPoint(set, nodes[marker.NodeIndex]);
            if (!IsInside(point, 40))
            {
                continue;
            }

            // Маркер «б» (решение по прототипу): залитый зелёный кружок, меньше маркера узла.
            var r = CrossingMarkerRadiusPx;
            context.DrawEllipse(CrossingMarkerFillBrush, CrossingMarkerPen, point, r, r);

            // Кандидат подписи «б»: только время до прохода; решается по прототипу.
            Text(
                context,
                $"T−{Formatting.Duration(marker.TimeSec - nowSec)}",
                point.X + r + 6,
                point.Y - 8,
                CrossingMarkerPen.Brush ?? AccentBrush,
                10);
        }
    }

    /// <summary>«Домик» маркера «а»: квадрат с треугольной вершиной-стрелкой вдоль заданного
    /// направления. Локальный размер 16×12, масштаб — для дальнего уровня. Остриё касается
    /// точки маркера (решение заказчика от 12-01-2100): центр фигуры смещён назад по направлению
    /// на длину острия, чтобы линия проходила по вершине, а не через тело домика.</summary>
    private static void DrawHouseMarker(
        DrawingContext context,
        Point center,
        double angle,
        double scale,
        IBrush fill,
        IPen pen)
    {
        ReadOnlySpan<(double X, double Y)> shape = [(10, 0), (2, -6), (-6, -6), (-6, 6), (2, 6)];
        var cos = Math.Cos(angle) * scale;
        var sin = Math.Sin(angle) * scale;
        // Остриё (10,0) должно лечь на точку маркера — сдвигаем центр фигуры назад.
        center = new Point(center.X - 10 * cos, center.Y - 10 * sin);

        static Point Map(Point c, (double X, double Y) p, double cos, double sin) =>
            new(c.X + p.X * cos - p.Y * sin, c.Y + p.X * sin + p.Y * cos);

        var geometry = new StreamGeometry();
        using (var geo = geometry.Open())
        {
            geo.BeginFigure(Map(center, shape[0], cos, sin), isFilled: true);
            for (var i = 1; i < shape.Length; i++)
            {
                geo.LineTo(Map(center, shape[i], cos, sin));
            }

            geo.EndFigure(isClosed: true);
        }

        context.DrawGeometry(fill, pen, geometry);
    }

    /// <summary>Позиция узла прогноза в конвенции уровня вида, в рамке линии прогноза:
    /// рамка одна на всю линию (тикет 93; тикет 123: узел рамку не хранит), все маркеры
    /// линии следуют телу рамки прогноза.</summary>
    private Vec2 MarkerNodeWorld(MarkerSet set, ShipPredictionNode node)
    {
        var frame = SnapshotBodySearch.ById(Bodies, set.Prediction.FrameBodyId);
        return ForecastLineGeometry.NodeWorld(node, frame, ForecastFollowsEphemeris);
    }

    private Point MarkerNodeScreenPoint(MarkerSet set, ShipPredictionNode node) =>
        _camera.WorldToScreen(MarkerNodeWorld(set, node));

    /// <summary>Позиция цели в конвенции уровня вида (для парного маркера пары «а»):
    /// гелиоцентрический уровень — абсолютная позиция; корабельный/планетный — тело рамки
    /// «сейчас» плюс смещение цели от тела рамки на момент маркера. null — не удалось.</summary>
    private Vec2? MarkerTargetWorld(MarkerSet set, ShipPredictionNode node, double timeSec, Vec2 targetAbs)
    {
        if (ForecastFollowsEphemeris)
        {
            return targetAbs;
        }

        var frame = SnapshotBodySearch.ById(Bodies, set.Prediction.FrameBodyId);
        if (frame is null || _simulation?.BodyStateAtTime(frame.Id, timeSec) is not { } frameAt)
        {
            return null;
        }

        return frame.PositionM + (targetAbs - frameAt.PositionM);
    }

    /// <summary>Экранный угол касательной линии прогноза в узле: по соседним узлам,
    /// каждый — в рамке линии (тикет 93: одна рамка на линию); на краях — по доступной стороне.</summary>
    private double LineTangentScreenAngle(MarkerSet set, int index)
    {
        var nodes = set.Prediction.Nodes;
        var from = Math.Max(0, index - 1);
        var to = Math.Min(nodes.Count - 1, index + 1);
        var a = _camera.WorldToScreen(MarkerNodeWorld(set, nodes[from]));
        var b = _camera.WorldToScreen(MarkerNodeWorld(set, nodes[to]));
        return Math.Atan2(b.Y - a.Y, b.X - a.X);
    }

    /// <summary>Угол, перпендикулярный касательной (<paramref name="tangent"/> ± π/2),
    /// из двух сторон выбирается та, что ближе к направлению <paramref name="towards"/>.</summary>
    private static double PerpendicularAngle(double tangent, double towards)
    {
        var left = tangent + Math.PI / 2;
        var right = tangent - Math.PI / 2;
        var dLeft = Math.Abs(Math.Atan2(Math.Sin(towards - left), Math.Cos(towards - left)));
        var dRight = Math.Abs(Math.Atan2(Math.Sin(towards - right), Math.Cos(towards - right)));
        return dLeft <= dRight ? left : right;
    }

    /// <summary>
    /// Клик по маркеру — узел манёвра в момент маркера. Проверяется раньше постановки узла
    /// кликом по линии, чтобы время бралось точное (минимум сближения / момент прохода).
    /// </summary>
    private bool TryHandleMarkerClickPrototype(Point point)
    {
        var hit = FindMarkerAt(point);
        if (hit is not { } marker)
        {
            return false;
        }

        CreateNodeAt(marker.TimeSec);
        _banner = marker.Kind == MarkerKind.Approach
            ? $"Узел в момент сближения: T−{Formatting.Duration(marker.TimeSec - (_snapshot?.GameTimeSec ?? 0))}."
            : "Узел в момент прохода через орбиту цели.";
        _bannerUntil = RealTimeSec + 4;
        return true;
    }

    private enum MarkerKind
    {
        Approach,
        Crossing,
    }

    private readonly record struct MarkerHit(MarkerKind Kind, double TimeSec);

    private MarkerHit? FindMarkerAt(Point point)
    {
        MarkerHit? best = null;
        var bestDistance = MarkerHitPx;
        foreach (var set in new[] { _protoBallisticMarkers, _protoPlannedMarkers, _protoPreviewMarkers })
        {
            if (set is null)
            {
                continue;
            }

            var nodes = set.Prediction.Nodes;
            foreach (var marker in set.Approach)
            {
                if (marker.NodeIndex >= nodes.Count)
                {
                    continue;
                }

                var markerPoint = MarkerNodeScreenPoint(set, nodes[marker.NodeIndex]);
                var distance = Math.Sqrt(Math.Pow(point.X - markerPoint.X, 2) + Math.Pow(point.Y - markerPoint.Y, 2));
                if (distance <= bestDistance)
                {
                    bestDistance = distance;
                    best = new MarkerHit(MarkerKind.Approach, marker.TimeSec);
                }
            }

            foreach (var marker in set.Crossing)
            {
                if (marker.NodeIndex >= nodes.Count)
                {
                    continue;
                }

                var markerPoint = MarkerNodeScreenPoint(set, nodes[marker.NodeIndex]);
                var distance = Math.Sqrt(Math.Pow(point.X - markerPoint.X, 2) + Math.Pow(point.Y - markerPoint.Y, 2));
                if (distance <= bestDistance)
                {
                    bestDistance = distance;
                    best = new MarkerHit(MarkerKind.Crossing, marker.TimeSec);
                }
            }
        }

        return best;
    }
}
