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
    private static readonly IBrush ApproachMarkerFillBrush = new SolidColorBrush(Color.FromArgb(0xB4, 0xE8, 0xA3, 0x3D));
    private static readonly IPen ApproachMarkerPen = new Pen(Solid("#c78a1e"), 1.5);
    private static readonly IBrush CrossingMarkerFillBrush = new SolidColorBrush(Color.FromArgb(0xB4, 0x5f, 0xd3, 0x5f));
    private static readonly IPen CrossingMarkerPen = new Pen(Solid("#5fd35f"), 1.5);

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

        var star = bodies.FirstOrDefault(body => body.IsStar);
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
        var lastIndex = ForecastHorizon.LastDrawableNodeIndex(
            prediction.Nodes,
            prediction.AnchorGameTimeSec,
            horizonSec);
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

        var hasPlannedOrders = _simulation.HasPlannedOrders(_playerSide);
        var plannedSet = hasPlannedOrders
            ? ComputeMarkerSet(_shipPrediction, target, soiM, MarkerLineKind.Planned)
            : null;
        var ballisticSet = ComputeMarkerSet(_shipBallisticPrediction, target, soiM, MarkerLineKind.Ballistic);
        // Пунктир предпросмотра после узла (до подачи «в план»): маркеры — основное назначение
        // линии (решение по тикету 103), горизонт тот же, что рисует пунктир (_nodeDisplayHorizonSec).
        var previewSet = _nodeInPlan || _nodePreviewPrediction is null
            ? null
            : ComputeMarkerSet(_nodePreviewPrediction, target, soiM, MarkerLineKind.Preview);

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
        var frameBody = FindFrameBody(set.Prediction.FrameBodyId);
        var nodes = set.Prediction.Nodes;
        var nowSec = _snapshot?.GameTimeSec ?? 0;

        foreach (var marker in set.Approach)
        {
            if (marker.NodeIndex >= nodes.Count)
            {
                continue;
            }

            var point = _camera.WorldToScreen(ForecastNodeWorld(nodes[marker.NodeIndex], frameBody));
            if (!IsInside(point, 40))
            {
                continue;
            }

            // Двухуровневый маркер «а» (решение по тикету 103): внутри SOI — «домик» с полной
            // подписью (динамически значимое сближение, возможен вход в сферу и торможение
            // у перицентра); в пределах дистанции интереса, но вне SOI — уменьшенный «домик»
            // с короткой подписью: якорь планирования встречи, не место торможения.
            // Парный маркер — на позиции цели в момент сближения; вершины обоих домиков
            // смотрят друг на друга (стрелка «корабль ⇄ цель»).
            var withinSoi = marker.DistanceM <= soiM;
            var scale = withinSoi ? 1.0 : 0.55;
            var targetPoint = _camera.WorldToScreen(marker.TargetPositionM);
            DrawHouseMarker(context, point, Math.Atan2(targetPoint.Y - point.Y, targetPoint.X - point.X), scale);
            DrawHouseMarker(context, targetPoint, Math.Atan2(point.Y - targetPoint.Y, point.X - targetPoint.X), scale);

            if (!withinSoi)
            {
                // Короткая подпись дальнего якоря: только дистанция и T−.
                var anchorX = point.X + 8;
                Text(context, Formatting.Distance(marker.DistanceM), anchorX, point.Y - 22, ApproachMarkerFillBrush, 9);
                Text(
                    context,
                    $"T−{Formatting.Duration(marker.TimeSec - nowSec)}",
                    anchorX,
                    point.Y - 9,
                    ApproachMarkerFillBrush,
                    9);
                continue;
            }

            // Подпись «а» (три строки): дистанция, относительная скорость, время до сближения.
            var labelX = point.X + ApproachMarkerRadiusPx + 6;
            var labelY = point.Y - 44;
            Text(context, Formatting.Distance(marker.DistanceM), labelX, labelY, ApproachMarkerFillBrush, 10);
            Text(context, Formatting.Speed(marker.RelativeSpeedMS), labelX, labelY + 13, ApproachMarkerFillBrush, 10);
            Text(
                context,
                $"T−{Formatting.Duration(marker.TimeSec - nowSec)}",
                labelX,
                labelY + 26,
                ApproachMarkerFillBrush,
                10);
        }

        foreach (var marker in set.Crossing)
        {
            if (marker.NodeIndex >= nodes.Count)
            {
                continue;
            }

            var point = _camera.WorldToScreen(ForecastNodeWorld(nodes[marker.NodeIndex], frameBody));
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

    /// <summary>«Домик» маркера «а»: квадрат с треугольной вершиной-стрелкой вдоль +X
    /// (в сторону парного маркера). Локальный размер 16×12, масштаб — для дальнего уровня.</summary>
    private static void DrawHouseMarker(DrawingContext context, Point center, double angle, double scale)
    {
        ReadOnlySpan<(double X, double Y)> shape = [(10, 0), (2, -6), (-6, -6), (-6, 6), (2, 6)];
        var cos = Math.Cos(angle) * scale;
        var sin = Math.Sin(angle) * scale;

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

        context.DrawGeometry(ApproachMarkerFillBrush, ApproachMarkerPen, geometry);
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

            var frameBody = FindFrameBody(set.Prediction.FrameBodyId);
            var nodes = set.Prediction.Nodes;
            foreach (var marker in set.Approach)
            {
                if (marker.NodeIndex >= nodes.Count)
                {
                    continue;
                }

                var markerPoint = _camera.WorldToScreen(ForecastNodeWorld(nodes[marker.NodeIndex], frameBody));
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

                var markerPoint = _camera.WorldToScreen(ForecastNodeWorld(nodes[marker.NodeIndex], frameBody));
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
