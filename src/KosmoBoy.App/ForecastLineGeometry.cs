using Avalonia;
using KosmoBoy.Sim;

namespace KosmoBoy.App;

/// <summary>
/// Линия прогноза как данные для геометрии (тикет 127): узлы, сегменты и якорь времени,
/// собранные из <see cref="ShipPrediction"/>. Состояние вида — конвенция уровня, камера,
/// размер окна — в геометрию передаётся аргументами, здесь не живёт.
/// </summary>
internal readonly record struct ForecastLine(
    IReadOnlyList<ShipPredictionNode> Nodes,
    IReadOnlyList<PredictionSegment> Segments,
    double AnchorGameTimeSec)
{
    public static ForecastLine From(ShipPrediction prediction) => new(
        prediction.Nodes,
        prediction.Segments,
        prediction.AnchorGameTimeSec);
}

/// <summary>
/// Геометрия нарисованной линии прогноза (тикет 127): где на линии лежит момент t, каково
/// состояние корабля в этот момент, какой момент лежит под указателем и в какой мировой
/// точке рисовать узел. Арифметика — в точности прежние закрытые методы GameView
/// (<c>TryProjectTimeOnForecast</c>, <c>ForecastLineSpeedAt</c>,
/// <c>TryProjectPointerOnForecastLine</c>, <c>ForecastNodeWorld</c>,
/// <c>SegmentIntersectsViewport</c>); поведение не меняется.
/// </summary>
internal static class ForecastLineGeometry
{
    /// <summary>
    /// Поколение мира для стороны игрока (тикет 129): индекс первой записи стороны в снимке →
    /// её поколение из <see cref="WorldSnapshot.TrajectoryGenerations"/>. Снимка нет или стороны
    /// в снимке нет — поколение 0: любое прогнозное поколение неотрицательно, линия считается
    /// текущей.
    /// </summary>
    public static int PlayerGeneration(WorldSnapshot? snapshot, SideId playerSide)
    {
        if (snapshot is null)
        {
            return 0;
        }

        for (var sideIndex = 0; sideIndex < snapshot.Sides.Count; sideIndex++)
        {
            if (snapshot.Sides[sideIndex] == playerSide)
            {
                return snapshot.TrajectoryGenerations[sideIndex];
            }
        }

        return 0;
    }

    /// <summary>
    /// Прогноз текущий относительно поколения мира (тикет 129): его поколение не меньше
    /// поколения мира. Меньше — линия устарела и достраивается после приказа, меняющего
    /// траекторию.
    /// </summary>
    public static bool IsCurrent(ShipPrediction prediction, int playerGeneration)
        => prediction.Generation >= playerGeneration;

    /// <summary>Состояние корабля в момент линии: точка для отрисовки по конвенции уровня
    /// вида и мировые позиция и скорость для математики узла.</summary>
    internal readonly record struct MomentSample(
        Vec2 DrawPositionM,
        Vec2 WorldPositionM,
        Vec2 WorldVelocityMS);

    /// <summary>
    /// Пара соседних узлов вокруг момента и доля момента между ними (0 — на «до», 1 — на
    /// «после»). Один бинарный поиск на вызов: по сегментам, когда они есть (интерполяция
    /// внутри одного сегмента, рамка одна на всю линию — тикет 93), иначе по всему списку
    /// узлов (предпросмотр до публикации). Момент вне расчёта линии — false.
    /// </summary>
    public static bool TryNodesAroundMoment(
        ForecastLine line,
        double timeSec,
        out ShipPredictionNode before,
        out ShipPredictionNode after,
        out double fraction)
    {
        before = default;
        after = default;
        fraction = 0;
        var nodes = line.Nodes;
        if (nodes.Count < 2 || timeSec < nodes[0].GameTimeSec || timeSec > nodes[^1].GameTimeSec)
        {
            return false;
        }

        var low = 0;
        var high = nodes.Count - 1;
        var foundInSegment = false;
        foreach (var segment in line.Segments)
        {
            var segmentEnd = segment.StartIndex + segment.NodeCount - 1;
            if (timeSec < nodes[segment.StartIndex].GameTimeSec
                || timeSec > nodes[segmentEnd].GameTimeSec)
            {
                continue;
            }

            (low, high) = BinarySearchAround(nodes, segment.StartIndex, segmentEnd, timeSec);
            foundInSegment = true;
            break;
        }

        if (!foundInSegment)
        {
            (low, high) = BinarySearchAround(nodes, 0, nodes.Count - 1, timeSec);
        }

        before = nodes[low];
        after = nodes[high];
        var span = after.GameTimeSec - before.GameTimeSec;
        fraction = span > 1e-9 ? (timeSec - before.GameTimeSec) / span : 0;
        return true;
    }

    /// <summary>
    /// Точка линии для отрисовки и состояние корабля в момент (линейная интерполяция
    /// соседних узлов, как сегодня). Точка отрисовки — по конвенции уровня вида (тикет 82):
    /// гелиоцентрический — абсолютная позиция, корабельный и планетный — тело рамки «сейчас»
    /// + относительное положение узла; без тела рамки — абсолютная позиция. Момент вне
    /// линии — false.
    /// </summary>
    public static bool TrySample(
        ForecastLine line,
        double timeSec,
        BodySnapshot? frameBody,
        bool followsEphemeris,
        out MomentSample sample)
    {
        sample = default;
        if (!TryNodesAroundMoment(line, timeSec, out var before, out var after, out var fraction))
        {
            return false;
        }

        var drawPosition = ToWorld(
            followsEphemeris || frameBody is null
                ? before.State.Motion.PositionM
                    + ((after.State.Motion.PositionM - before.State.Motion.PositionM) * fraction)
                : before.RelativePositionM
                    + ((after.RelativePositionM - before.RelativePositionM) * fraction),
            frameBody,
            followsEphemeris);
        var worldPosition = before.State.Motion.PositionM
            + ((after.State.Motion.PositionM - before.State.Motion.PositionM) * fraction);
        var worldVelocity = before.State.Motion.VelocityMS
            + ((after.State.Motion.VelocityMS - before.State.Motion.VelocityMS) * fraction);
        sample = new MomentSample(drawPosition, worldPosition, worldVelocity);
        return true;
    }

    /// <summary>
    /// Скорость вдоль нарисованной линии в момент: длина хорды соседних узлов по конвенции
    /// уровня вида, делённая на интервал времени. Вне линии или на вырожденной хорде — 0.
    /// </summary>
    public static double SpeedAt(ForecastLine line, double timeSec, bool followsEphemeris)
    {
        var nodes = line.Nodes;
        if (nodes.Count < 2 || timeSec < nodes[0].GameTimeSec || timeSec > nodes[^1].GameTimeSec)
        {
            return 0;
        }

        var (low, high) = BinarySearchAround(nodes, 0, nodes.Count - 1, timeSec);
        var a = followsEphemeris ? nodes[low].State.Motion.PositionM : nodes[low].RelativePositionM;
        var b = followsEphemeris ? nodes[high].State.Motion.PositionM : nodes[high].RelativePositionM;
        var span = nodes[high].GameTimeSec - nodes[low].GameTimeSec;
        return span > 1e-9 ? (b - a).Length / span : 0;
    }

    /// <summary>Начало координат линии по конвенции уровня вида (тикет 82): гелиоцентрический
    /// уровень или нет тела рамки — ноль (точки линии абсолютные), иначе позиция тела рамки
    /// «сейчас».</summary>
    public static Vec2 FrameOrigin(BodySnapshot? frameBody, bool followsEphemeris) =>
        followsEphemeris || frameBody is null ? Vec2.Zero : frameBody.PositionM;

    /// <summary>Конвенция уровня вида (тикет 82) для точки без смещения тела рамки:
    /// гелиоцентрический уровень или нет тела рамки — точка как есть (абсолютная), иначе
    /// тело рамки «сейчас» + относительное положение. Hit-test возвращает точку без
    /// смещения тела рамки — мировая точка получается этим помощником.</summary>
    public static Vec2 ToWorld(Vec2 relativeOrAbsoluteM, BodySnapshot? frameBody, bool followsEphemeris) =>
        FrameOrigin(frameBody, followsEphemeris) + relativeOrAbsoluteM;

    /// <summary>
    /// Мировая точка узла прогноза по конвенции уровня вида: гелиоцентрический — абсолютная
    /// позиция узла, корабельный и планетный — тело рамки «сейчас» + относительное положение;
    /// без тела рамки — абсолютная позиция (как сегодня).
    /// </summary>
    public static Vec2 NodeWorld(ShipPredictionNode node, BodySnapshot? frameBody, bool followsEphemeris) =>
        followsEphemeris || frameBody is null
            ? node.State.Motion.PositionM
            : ToWorld(node.RelativePositionM, frameBody, followsEphemeris);

    /// <summary>Габарит сегмента прогноза пересекает видимую область (тикет 96): та же
    /// геометрия, что при отсечении рисования линии, — габарит в относительных координатах
    /// тела рамки сегмента, позиция тела прибавляется; на гелиовиде габарит абсолютный.</summary>
    public static bool SegmentIntersectsViewport(
        PredictionSegment segment,
        BodySnapshot? frameBody,
        bool followsEphemeris,
        double visibleMinX,
        double visibleMaxX,
        double visibleMinY,
        double visibleMaxY)
    {
        Vec2 min, max;
        if (followsEphemeris)
        {
            min = segment.MinAbsoluteM;
            max = segment.MaxAbsoluteM;
        }
        else
        {
            var frameOffset = frameBody?.PositionM ?? Vec2.Zero;
            min = segment.MinRelativeM + frameOffset;
            max = segment.MaxRelativeM + frameOffset;
        }

        return max.X >= visibleMinX && min.X <= visibleMaxX
            && max.Y >= visibleMinY && min.Y <= visibleMaxY;
    }

    /// <summary>
    /// Момент под указателем — проекция указателя на нарисованную линию; false — дальше
    /// допуска. Только внутри отображаемого диапазона (<paramref name="displayHorizonSec"/>,
    /// null — весь прогноз); видимая область — прежняя формула (осевой прямоугольник с
    /// запасом 10 % от размеров окна в метрах и не меньше допуска в метрах); отсечение
    /// сегментов, разрежение до ~40 000 хорд, окно времени и допуск — как сегодня (тикеты
    /// 81, 96). <paramref name="drawPositionM"/> — точка линии в найденном моменте БЕЗ
    /// смещения тела рамки (мировая точка — через <see cref="ToWorld"/>).
    /// </summary>
    public static bool TryProjectPointer(
        ForecastLine line,
        Point pointer,
        double tolerancePx,
        MapCamera camera,
        Size windowSize,
        double? displayHorizonSec,
        bool followsEphemeris,
        BodySnapshot? frameBody,
        out double timeSec,
        out Vec2 drawPositionM,
        double? minTimeSec = null,
        double? maxTimeSec = null)
    {
        timeSec = 0;
        drawPositionM = Vec2.Zero;

        var lastIndex = ForecastHorizon.LastDrawableNodeIndex(
            line.Nodes,
            line.AnchorGameTimeSec,
            displayHorizonSec ?? double.PositiveInfinity);
        if (lastIndex < 1)
        {
            return false;
        }

        var nodes = line.Nodes;
        var bestDistance = tolerancePx;
        var bestTime = 0.0;
        var bestDraw = Vec2.Zero;
        var found = false;

        var halfWidthM = windowSize.Width * 0.5 * camera.MetersPerPixel;
        var halfHeightM = windowSize.Height * 0.5 * camera.MetersPerPixel;
        var marginM = Math.Max(Math.Max(halfWidthM, halfHeightM) * 0.1, tolerancePx * camera.MetersPerPixel);
        var visibleMinX = camera.CenterM.X - halfWidthM - marginM;
        var visibleMaxX = camera.CenterM.X + halfWidthM + marginM;
        var visibleMinY = camera.CenterM.Y - halfHeightM - marginM;
        var visibleMaxY = camera.CenterM.Y + halfHeightM + marginM;

        // Предохранитель по стоимости: если в видимых сегментах слишком много узлов (далёкий
        // зум, вся линия на экране), перебор разрежается до ~40 000 пробных хорд — не дороже
        // прежних ~800 по всей линии на порядок.
        var visibleNodeCount = 0;
        foreach (var segment in line.Segments)
        {
            var start = segment.StartIndex == 0 ? 1 : segment.StartIndex;
            var end = Math.Min(segment.StartIndex + segment.NodeCount, lastIndex + 1);
            if (SegmentIntersectsViewport(
                    segment, frameBody, followsEphemeris, visibleMinX, visibleMaxX, visibleMinY, visibleMaxY))
            {
                visibleNodeCount += end - start;
            }
        }

        var stride = Math.Max(1, visibleNodeCount / 40_000);

        foreach (var segment in line.Segments)
        {
            if (!SegmentIntersectsViewport(
                    segment, frameBody, followsEphemeris, visibleMinX, visibleMaxX, visibleMinY, visibleMaxY))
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

                var aScreen = camera.WorldToScreen(NodeWorld(a, frameBody, followsEphemeris));
                var bScreen = camera.WorldToScreen(NodeWorld(b, frameBody, followsEphemeris));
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
                    // Точка отрисовки — по конвенции уровня вида (тикет 82).
                    bestDraw = followsEphemeris
                        ? a.State.Motion.PositionM
                            + ((b.State.Motion.PositionM - a.State.Motion.PositionM) * timeFraction)
                        : a.RelativePositionM
                            + ((b.RelativePositionM - a.RelativePositionM) * timeFraction);
                    found = true;
                }
            }
        }

        if (!found)
        {
            return false;
        }

        timeSec = bestTime;
        drawPositionM = bestDraw;
        return true;
    }

    /// <summary>Один бинарный поиск узлов вокруг момента на низке [low, high]: возвращает
    /// пару соседних индексов, в промежутке которых лежит момент.</summary>
    private static (int Low, int High) BinarySearchAround(
        IReadOnlyList<ShipPredictionNode> nodes,
        int low,
        int high,
        double timeSec)
    {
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

        return (low, high);
    }
}
