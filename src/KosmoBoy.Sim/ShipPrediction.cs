namespace KosmoBoy.Sim;

/// <summary>
/// Узел прогноза корабля: игровой момент, полное состояние в нём и положение относительно
/// тела рамки на время этого узла. Полное состояние нужно карте (положение), а тестам и будущим
/// панелям — ещё и запасы с маневром: прогноз обязан учитывать уже запланированный прожиг,
/// а не только баллистику. Относительное положение нужно интерфейсу, чтобы рисовать линию
/// прогноза вокруг маркера тела рамки, а не в гелиоцентрической системе.
///
/// Тело рамки — поузловое (тикет 82): <see cref="FrameBodyId"/> называет тело, относительно
/// которого посчитано <see cref="RelativePositionM"/> этого узла; вдоль линии рамка меняется
/// на границе доминирования. null — рамка ещё не назначена (якорь до выравнивания), читатели
/// считают такой узел рамкой линии.
/// <see cref="IsFrameJunction"/> отмечает вставленный стыковой узел на границе доминирования
/// (уточнён делением пополам до 0,1 с) — интерфейс рисует на нём маленький маркер без подписи.
/// </summary>
public readonly record struct ShipPredictionNode(
    double GameTimeSec,
    ShipState State,
    Vec2 RelativePositionM,
    string? FrameBodyId = null,
    bool IsFrameJunction = false);

/// <summary>
/// Непрерывный блок узлов прогноза с габаритом в относительных координатах тела рамки (тикет 56)
/// и в абсолютных координатах (тикет 82: гелиоцентрический уровень рисует узлы в абсолютных
/// координатах — дуги следуют за планетами по эфемеридам).
/// Габарит считается один раз при публикации прогноза; кадр сравнивает его с видимой областью
/// карты за O(1) и пропускает блоки целиком, не проецируя их узлы на экран.
/// Блок не пересекает смену тела рамки (тикет 82): все его узлы рисуются в одной системе
/// отсчёта — <see cref="FrameBodyId"/>, и габарит в относительных координатах остаётся честным.
/// </summary>
public readonly record struct PredictionSegment(
    int StartIndex,
    int NodeCount,
    double StartTimeSec,
    double EndTimeSec,
    Vec2 MinRelativeM,
    Vec2 MaxRelativeM,
    string FrameBodyId,
    Vec2 MinAbsoluteM = default,
    Vec2 MaxAbsoluteM = default)
{
    /// <summary>Число узлов в одном сегменте разбиения линии прогноза.</summary>
    public const int NodeCountPerSegment = 256;

    /// <summary>
    /// Разбить опубликованные узлы на блоки с габаритами по относительным положениям.
    /// Блок рвётся и на потолке <see cref="NodeCountPerSegment"/>, и на смене тела рамки узла
    /// (тикет 82); узлы без назначенной рамки считаются принадлежащими
    /// <paramref name="fallbackFrameBodyId"/>. Габарит не зависит от камеры и от сдвига тела
    /// рамки: кадр добавляет позицию своего тела рамки к min/max блока.
    /// </summary>
    public static PredictionSegment[] Build(IReadOnlyList<ShipPredictionNode> nodes, int nodeCount, string fallbackFrameBodyId)
    {
        if (nodeCount <= 0)
        {
            return [];
        }

        var segments = new List<PredictionSegment>();
        var start = 0;
        while (start < nodeCount)
        {
            var frameBodyId = nodes[start].FrameBodyId ?? fallbackFrameBodyId;
            var min = new Vec2(double.PositiveInfinity, double.PositiveInfinity);
            var max = new Vec2(double.NegativeInfinity, double.NegativeInfinity);
            var minAbsolute = min;
            var maxAbsolute = max;
            var end = start;
            while (end < nodeCount
                && (end - start) < NodeCountPerSegment
                && string.Equals(nodes[end].FrameBodyId ?? fallbackFrameBodyId, frameBodyId, StringComparison.Ordinal))
            {
                var position = nodes[end].RelativePositionM;
                min = new Vec2(Math.Min(min.X, position.X), Math.Min(min.Y, position.Y));
                max = new Vec2(Math.Max(max.X, position.X), Math.Max(max.Y, position.Y));
                var absolute = nodes[end].State.Motion.PositionM;
                minAbsolute = new Vec2(Math.Min(minAbsolute.X, absolute.X), Math.Min(minAbsolute.Y, absolute.Y));
                maxAbsolute = new Vec2(Math.Max(maxAbsolute.X, absolute.X), Math.Max(maxAbsolute.Y, absolute.Y));
                end++;
            }

            segments.Add(new PredictionSegment(
                start,
                end - start,
                nodes[start].GameTimeSec,
                nodes[end - 1].GameTimeSec,
                min,
                max,
                frameBodyId,
                minAbsolute,
                maxAbsolute));
            start = end;
        }

        return [.. segments];
    }
}

/// <summary>
/// Прогноз траектории своего корабля тем же интегратором и тем же правилом шага, что и мир.
/// В отличие от <see cref="Prediction"/> он учитывает маневр корабля: разворот, тягу и расход
/// топлива. Прогноз — чтение, а не изменение мира: в состояние и хеш он не входит.
/// </summary>
public sealed record ShipPrediction
{
    /// <summary>Игровое время, от которого посчитан прогноз.</summary>
    public required double AnchorGameTimeSec { get; init; }

    /// <summary>Хеш состояния мира, от которого посчитан прогноз.</summary>
    public required string AnchorStateHash { get; init; }

    /// <summary>Запрошенный конец горизонта — абсолютное игровое время.</summary>
    public required double HorizonEndGameTimeSec { get; init; }

    /// <summary>До какого момента прогноз действительно посчитан.</summary>
    public required double ComputedUntilGameTimeSec { get; init; }

    /// <summary>Почему расчёт закончился.</summary>
    public required PredictionStop Stop { get; init; }

    /// <summary>Сколько шагов интегратора израсходовано.</summary>
    public required int StepCount { get; init; }

    /// <summary>Узлы по возрастанию времени; первый узел — состояние в начале прогноза.</summary>
    public required IReadOnlyList<ShipPredictionNode> Nodes { get; init; }

    /// <summary>
    /// Разбиение узлов на блоки с габаритами для быстрой отрисовки (тикет 56). Считается при
    /// публикации; кадр пропускает целиком блоки вне видимой области карты.
    /// </summary>
    public required IReadOnlyList<PredictionSegment> Segments { get; init; }

    /// <summary>
    /// События, найденные на посчитанном участке, по возрастанию времени. Пусто, если тело сближения
    /// не задано: панель «События» показывает то, что предрасчёт действительно искал, а не догадку.
    /// </summary>
    public required IReadOnlyList<PredictedEvent> Events { get; init; }

    /// <summary>Тело сближения, для которого искались события; null — события на этом прогнозе не искались.</summary>
    public string? ApproachBodyId { get; init; }

    /// <summary>
    /// Тело рамки — тело, в системе отсчёта которого рисуется линия прогноза. По умолчанию
    /// (без явного тела рамки) это доминирующее тело в точке корабля на момент якоря; в худшем
    /// случае — звезда системы. Интерфейс задаёт тело рамки по уровню вида (тикет 59).
    /// </summary>
    public required string FrameBodyId { get; init; }

    /// <summary>Сторона, чей корабль прогнозируется.</summary>
    public required SideId Side { get; init; }

    /// <summary>
    /// Поколение траектории стороны, на которое прогноз отвечает. Меньше текущего поколения в
    /// <c>WorldSnapshot.TrajectoryGenerations</c> — хвост после изменения траектории ещё
    /// достраивается, линия на карте помечается «прогноз устарел».
    /// </summary>
    public required int Generation { get; init; }

    /// <summary>Правда ли, что прогноз короче запрошенного горизонта из-за предела шагов.</summary>
    public bool IsTruncated => Stop == PredictionStop.StepLimit;
}
