namespace KosmoBoy.Sim;

/// <summary>
/// Задание на прогноз траектории корабля, снятое с мира в один момент (тикет 52): кадровый цикл
/// фиксирует входы прогноза на потоке интерфейса (<see cref="Simulation.CaptureShipForecastJob"/>),
/// а сам интеграл считается вне кадра фоновым потоком через <see cref="ShipForecastProducer"/>.
/// Задание неизменяемо и потокобезопасно: <see cref="ShipState"/> — record, а строитель, модель
/// корабля, правило шага и эфемериды после постройки не меняются.
/// </summary>
public sealed class ShipForecastJob
{
    internal ShipForecastJob(
        ShipForecastBuilder builder,
        ShipModel model,
        EventBody? approachBody,
        SideId side,
        ShipState shipState,
        double anchorGameTimeSec,
        double horizonEndGameTimeSec,
        int generation,
        string anchorStateHash,
        double? wallClockBudgetSec = null,
        Func<double>? wallClockSec = null,
        ShipForecastFrameMode frameMode = ShipForecastFrameMode.AnchorBody)
    {
        Builder = builder;
        Model = model;
        ApproachBody = approachBody;
        Side = side;
        ShipState = shipState;
        AnchorGameTimeSec = anchorGameTimeSec;
        HorizonEndGameTimeSec = horizonEndGameTimeSec;
        Generation = generation;
        AnchorStateHash = anchorStateHash;
        WallClockBudgetSec = wallClockBudgetSec;
        WallClockSec = wallClockSec;
        FrameMode = frameMode;
    }

    internal ShipForecastBuilder Builder { get; }

    internal ShipModel Model { get; }

    /// <summary>Тело сближения, с которым ищутся события; null — события не ищутся.</summary>
    internal EventBody? ApproachBody { get; }

    public SideId Side { get; }

    /// <summary>Показанное состояние корабля на момент якоря — от него считается линия.</summary>
    public ShipState ShipState { get; }

    public double AnchorGameTimeSec { get; }

    /// <summary>Конец горизонта — абсолютное игровое время, как у <see cref="ShipPrediction.HorizonEndGameTimeSec"/>.</summary>
    public double HorizonEndGameTimeSec { get; }

    /// <summary>Тело сближения идентификатором; null — события не ищутся.</summary>
    public string? ApproachBodyId => ApproachBody?.Id;

    /// <summary>Поколение траектории стороны на момент снимка.</summary>
    public int Generation { get; }

    /// <summary>Хеш состояния мира на момент снимка — публикуется в прогноз как якорный.</summary>
    public string AnchorStateHash { get; }

    /// <summary>
    /// Бюджет секунд реального времени на одно продление (тикет 56); null — продление без бюджета.
    /// Фоновый расчёт с бюджетом публикует линию частями: первый кадр получает префикс сразу,
    /// а не через секунды полного прогона.
    /// </summary>
    public double? WallClockBudgetSec { get; }

    /// <summary>Источник монотонных секунд реального времени для бюджета; null — без часов.</summary>
    public Func<double>? WallClockSec { get; }

    /// <summary>
    /// Правило выбора тела рамки расчётной линии (тикет 58); по умолчанию — по якорю, как у
    /// баллистической линии.
    /// </summary>
    public ShipForecastFrameMode FrameMode { get; }
}

/// <summary>
/// Фоновый расчёт прогноза корабля на собственном кэше (тикет 52). Кэши <see cref="Simulation"/>
/// трогать нельзя: принятые приказы срезают их хвосты на потоке интерфейса, поэтому у фонового
/// потока — свой. Смена поколения траектории (приказ) или тела сближения пересобирает кэш
/// с нуля: полный прогон стоит доли секунды разово, зато кадр больше не платит 8 мс бюджета
/// за достройку хвоста. Результат публикуется неизменяемой копией узлов — читатели (карта,
/// панели) видят либо старый, либо новый цельный прогноз, но не кэш в середине расчёта.
/// Один экземпляр — один поток: производитель не синхронизирован сам с собой.
/// </summary>
public sealed class ShipForecastProducer
{
    private ShipForecastCache? _cache;
    private SideId? _side;
    private string? _approachBodyId;
    private int _generation = -1;

    // Состояние последней публикации (тикет 56): чтобы повторный кадр с тем же срезом
    // вернул прежний экземпляр прогноза, не перекладывая массив узлов заново.
    private ShipPrediction? _published;
    private int _publishedNodeCount = -1;
    private int _publishedEventCount = -1;
    private double _publishedAnchorGameTimeSec = double.NaN;
    private double _publishedComputedUntilGameTimeSec = double.NaN;
    private string? _publishedFrameBodyId;

    /// <summary>
    /// Посчитать прогноз по заданию: скользит кэш к якорю задания, доращивает хвост до горизонта
    /// в бюджете секунд реального времени задания (тикет 56: линия публикуется частями, первый
    /// кадр не ждёт полного прогона) и возвращает снимок среза. Повторное задание с тем же
    /// поколением стоит только скольжение и достройку новой дуги; задание с тем же срезом
    /// (например, на паузе) возвращает прежний экземпляр без новых массивов.
    /// </summary>
    public ShipPrediction Produce(ShipForecastJob job)
    {
        ArgumentNullException.ThrowIfNull(job);

        if (_cache is null
            || _side != job.Side
            || !string.Equals(_approachBodyId, job.ApproachBodyId, StringComparison.Ordinal)
            || _generation != job.Generation)
        {
            // Приказ меняет будущую траекторию — прошлый кэш больше не ответ, пересборка с якоря.
            _cache = job.Builder.StartCache(
                job.ShipState,
                job.AnchorGameTimeSec,
                job.Side,
                job.ApproachBodyId,
                job.Generation);
            _side = job.Side;
            _approachBodyId = job.ApproachBodyId;
            _generation = job.Generation;
        }
        else
        {
            job.Builder.Slide(_cache, job.ShipState, job.AnchorGameTimeSec);
        }

        // Тело рамки выбирается заново на каждом снимке: при смене доминирующего тела относительные
        // положения узлов пересчитываются по эфемеридам, без переинтегрирования траектории.
        var frameBody = job.Builder.ChooseFrameBody(job.ShipState, job.AnchorGameTimeSec);
        job.Builder.RebaseFrameBody(_cache, frameBody);

        _cache.LastHorizonEndGameTimeSec = job.HorizonEndGameTimeSec;
        var extended = false;
        if (_cache.CoveredUntilGameTimeSec < job.HorizonEndGameTimeSec - Simulation.TimeEpsilonValue)
        {
            job.Builder.Extend(
                _cache,
                job.Model,
                job.HorizonEndGameTimeSec,
                job.ApproachBody,
                stepBudget: null,
                wallClockBudgetSec: job.WallClockBudgetSec,
                wallClockSec: job.WallClockSec);
            extended = true;
        }

        // Режим рамки «по финальному маневру» (тикет 58): после продления в кэше есть
        // пост-маневренный узел, и вся линия целиком перерисовывается в его рамке. Без этого
        // плановый выход на солнечную орбиту рисовался в рамке исходного тела спиралью, пока
        // баллистическая линия сама не уходила на гелиоцентрическую орбиту.
        if (job.FrameMode == ShipForecastFrameMode.FinalManeuver)
        {
            var finalFrameBody = job.Builder.ChooseFinalManeuverFrameBody(
                _cache.Nodes,
                job.ShipState,
                job.AnchorGameTimeSec);
            job.Builder.RebaseFrameBody(_cache, finalFrameBody);
        }

        // Полное покрытие отвечает текущему поколению: хвост после изменения достроен и линия
        // снова свежая. Неполное — отвечает поколению последнего полного покрытия.
        var complete = _cache.CoveredUntilGameTimeSec >= job.HorizonEndGameTimeSec - Simulation.TimeEpsilonValue;
        if (complete)
        {
            _cache.CompleteGeneration = job.Generation;
        }

        // Срез кэша по горизонту: укорачивание горизонта (зум) не переинтегрирует линию,
        // наружные узлы остаются в кэше для возврата к дальнему обзору.
        var nodeCount = _cache.Nodes.Count;
        while (nodeCount > 1 && _cache.Nodes[nodeCount - 1].GameTimeSec > job.HorizonEndGameTimeSec + Simulation.TimeEpsilonValue)
        {
            nodeCount--;
        }

        var eventCount = _cache.Events.Count;
        while (eventCount > 0 && _cache.Events[eventCount - 1].GameTimeSec > job.HorizonEndGameTimeSec + Simulation.TimeEpsilonValue)
        {
            eventCount--;
        }

        // Публикация без копирования (тикет 56): продления не было и срез совпал с прошлым
        // (пауза, полный кэш, тот же якорь и тело рамки) — значения прогноза идентичны прошлым,
        // возвращаем прежний экземпляр, не собирая заново массив десятков тысяч узлов.
        var computedUntilGameTimeSec = Math.Min(_cache.CoveredUntilGameTimeSec, job.HorizonEndGameTimeSec);
        if (!extended
            && _published is { } published
            && nodeCount == _publishedNodeCount
            && eventCount == _publishedEventCount
            && _publishedAnchorGameTimeSec.Equals(job.AnchorGameTimeSec)
            && _publishedComputedUntilGameTimeSec.Equals(computedUntilGameTimeSec)
            && string.Equals(_publishedFrameBodyId, _cache.FrameBody.Id, StringComparison.Ordinal))
        {
            return published;
        }

        // Копия вместо среза без копирования (ср. PredictShip): результат пересекает границу
        // потоков и обязан быть неизменяемым, а кэш продолжит мутировать уже следующим расчётом.
        var nodes = new ShipPredictionNode[nodeCount];
        for (var index = 0; index < nodeCount; index++)
        {
            nodes[index] = _cache.Nodes[index];
        }

        var prediction = new ShipPrediction
        {
            AnchorGameTimeSec = job.AnchorGameTimeSec,
            AnchorStateHash = job.AnchorStateHash,
            HorizonEndGameTimeSec = job.HorizonEndGameTimeSec,
            ComputedUntilGameTimeSec = computedUntilGameTimeSec,
            Stop = complete ? PredictionStop.ReachedHorizon : _cache.LastStop,
            StepCount = extended ? _cache.LastStepCount : 0,
            Nodes = nodes,
            // Сегменты с габаритами считаются один раз здесь, а не в кадре (тикет 56):
            // кадр отсекает невидимые блоки за O(1), не проецируя их узлы на экран.
            Segments = PredictionSegment.Build(nodes, nodeCount),
            Events = _cache.Events.Take(eventCount).ToArray(),
            ApproachBodyId = job.ApproachBodyId,
            FrameBodyId = _cache.FrameBody.Id,
            Side = job.Side,
            Generation = complete ? job.Generation : _cache.CompleteGeneration,
        };
        _published = prediction;
        _publishedNodeCount = nodeCount;
        _publishedEventCount = eventCount;
        _publishedAnchorGameTimeSec = job.AnchorGameTimeSec;
        _publishedComputedUntilGameTimeSec = computedUntilGameTimeSec;
        _publishedFrameBodyId = _cache.FrameBody.Id;
        return prediction;
    }
}
