namespace KosmoBoy.Sim;

/// <summary>
/// Узел прогноза корабля: игровой момент, полное состояние в нём и положение относительно тела
/// рамки на время этого узла. Полное состояние нужно карте (положение), а тестам и будущим
/// панелям — ещё и запасы с маневром: прогноз обязан учитывать уже запланированный прожиг,
/// а не только баллистику. Относительное положение нужно интерфейсу, чтобы рисовать линию
/// прогноза вокруг маркера тела рамки, а не в гелиоцентрической системе.
/// </summary>
public readonly record struct ShipPredictionNode(double GameTimeSec, ShipState State, Vec2 RelativePositionM);

/// <summary>
/// Непрерывный блок узлов прогноза с габаритом в относительных координатах тела рамки (тикет 56).
/// Габарит считается один раз при публикации прогноза; кадр сравнивает его с видимой областью
/// карты за O(1) и пропускает блоки целиком, не проецируя их узлы на экран.
/// </summary>
public readonly record struct PredictionSegment(
    int StartIndex,
    int NodeCount,
    double StartTimeSec,
    double EndTimeSec,
    Vec2 MinRelativeM,
    Vec2 MaxRelativeM)
{
    /// <summary>Число узлов в одном сегменте разбиения линии прогноза.</summary>
    public const int NodeCountPerSegment = 256;

    /// <summary>
    /// Разбить опубликованные узлы на блоки с габаритами по относительным положениям.
    /// Габарит не зависит от камеры и от сдвига тела рамки: кадр добавляет его позицию
    /// к min/max, и смена тела рамки не делает сегменты недействительными.
    /// </summary>
    public static PredictionSegment[] Build(IReadOnlyList<ShipPredictionNode> nodes, int nodeCount)
    {
        if (nodeCount <= 0)
        {
            return [];
        }

        var segmentCount = (nodeCount + NodeCountPerSegment - 1) / NodeCountPerSegment;
        var segments = new PredictionSegment[segmentCount];
        for (var segmentIndex = 0; segmentIndex < segmentCount; segmentIndex++)
        {
            var start = segmentIndex * NodeCountPerSegment;
            var end = Math.Min(start + NodeCountPerSegment, nodeCount);
            var min = new Vec2(double.PositiveInfinity, double.PositiveInfinity);
            var max = new Vec2(double.NegativeInfinity, double.NegativeInfinity);
            for (var index = start; index < end; index++)
            {
                var position = nodes[index].RelativePositionM;
                min = new Vec2(Math.Min(min.X, position.X), Math.Min(min.Y, position.Y));
                max = new Vec2(Math.Max(max.X, position.X), Math.Max(max.Y, position.Y));
            }

            segments[segmentIndex] = new PredictionSegment(
                start,
                end - start,
                nodes[start].GameTimeSec,
                nodes[end - 1].GameTimeSec,
                min,
                max);
        }

        return segments;
    }
}

/// <summary>
/// Правило выбора тела рамки расчётной линии прогноза (тикет 58). По баллистической линии рамка
/// всегда выбирается прежним правилом — доминирующее тело в точке корабля на момент якоря.
/// </summary>
public enum ShipForecastFrameMode
{
    /// <summary>Рамка по якорю: доминирующее тело в точке корабля на момент якоря (тикеты 39/52/53).</summary>
    AnchorBody,

    /// <summary>
    /// Рамка по финальному маневру: доминирующее тело в точке расчётной траектории сразу после
    /// завершения последнего ещё не выполненного маневра. Иначе плановый выход на солнечную
    /// орбиту рисовался в рамке Земли спиралью до тех пор, пока баллистическая линия сама
    /// не уходила на гелиоцентрическую орбиту.
    /// </summary>
    FinalManeuver,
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
    /// Тело рамки — тело, в системе отсчёта которого рисуется линия прогноза. Это доминирующее
    /// тело в точке корабля на момент якоря; в худшем случае — звезда системы.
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
