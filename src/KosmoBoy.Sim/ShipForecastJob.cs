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
        EventBody? frameBody = null,
        string? rebuildKey = null,
        ShipForecastFrameMode frameMode = ShipForecastFrameMode.Anchor)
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
        FrameBody = frameBody;
        RebuildKey = rebuildKey;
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
    /// Тело рамки прогноза (тикет 59): обе линии рисуются в его системе отсчёта; null — прежнее
    /// якорное правило (<c>ChooseFrameBody</c>) для headless-вызовов без вида. Действует только
    /// в режиме рамки <see cref="ShipForecastFrameMode.Anchor"/>.
    /// </summary>
    internal EventBody? FrameBody { get; }

    /// <summary>
    /// Правило тела рамки линий прогноза (тикет 82): Anchor — якорная рамка (и
    /// <see cref="FrameBody"/>, если задана), PerNode/Helio — поузловые рамки со стыковыми
    /// узлами на границе доминирования.
    /// </summary>
    internal ShipForecastFrameMode FrameMode { get; }

    /// <summary>
    /// Ключ пересборки (тикет 81): подпись входов задания, меняющих траекторию без смены
    /// поколения мира (параметры виртуального маневра предпросмотра). null — обычная линия.
    /// </summary>
    internal string? RebuildKey { get; }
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

    // Активна ли тяга в состоянии якоря на момент постройки кэша (см. Produce): смена режима
    // тяги меняет будущую траекторию без смены поколения — кэш подлежит пересборке.
    private bool? _thrustAtBuild;

    // Скорость и запас топлива корабля в состоянии якоря на момент постройки кэша (см. Produce):
    // баллистическая дуга — чистый coast из скорости якоря, и каждый накопленный прожигом Δv
    // уводит факт от этой дуги. Триггер по ним действует только для баллистического задания:
    // его состояние стрипнуто (Maneuver и Manual равны null), и скольжение дуги к новому якорю
    // держало бы скорость начала прожига. Расчётное задание скользит правомерно — его кэш
    // интегрирует маневр целиком. Топливо — признак «с последней постройки менялась масса»:
    // масса меняется только тягой (и заправкой), поэтому в чистой гравитации триггер молчит и
    // кэш не перестраивается каждый кадр на любом ускорении времени.
    private Vec2? _velocityAtBuild;
    private double _fillAtBuildKg = double.NaN;

    // Ключ пересборки последнего построенного кэша (тикет 81): смена ключа между заданиями
    // (правка узла манёвра) означает, что скользить по кэшу нельзя — траектория другая.
    private string? _rebuildKeyAtBuild;

    // Допуск накопленного Δv (м/с) с последней постройки кэша (тикет 62): после прожига топлива
    // и ухода скорости якоря от построенной дуги сверх допуска кэш пересобирается с якоря —
    // иначе линия отставала бы от разгона.
    private const double RebuildDeltaVMs = 0.5;

    // Состояние последней публикации (тикет 56): чтобы повторный кадр с тем же срезом
    // вернул прежний экземпляр прогноза, не перекладывая массив узлов заново.
    private ShipPrediction? _published;
    private int _publishedNodeCount = -1;
    private int _publishedEventCount = -1;
    private double _publishedAnchorGameTimeSec = double.NaN;
    private double _publishedComputedUntilGameTimeSec = double.NaN;
    private string? _publishedFrameBodyId;

    // Датчик диагностического логирования (тикет 72): пересобрал ли последний Produce кэш
    // с нуля (шторм пересборок — кандидат в зависания). На расчёт не влияет.
    public bool LastProduceRebuiltCache { get; private set; }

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

        // Смена режима тяги без смены поколения (тикет 61) и накопленный прожигом Δv у
        // баллистического задания (тикет 62). Баллистический якорь стрипнут (Maneuver и Manual
        // равны null): его дуга — coast из скорости якоря, и пока прожиг накапливает Δv сверх
        // допуска, кэш обязан пересобираться с якоря, иначе скользящая дуга навсегда держала бы
        // скорость начала прожига. Расчётное задание скользит правомерно — его кэш интегрирует
        // маневр целиком, и пересобирать его на каждый шаг разгона не нужно. Условие «масса
        // изменилась» (тягой или заправкой) отсекает чистую гравитацию: без него дрейф скорости
        // в орбитальном полёте перестраивал бы кэш каждый кадр.
        var thrustAtAnchor = IsThrustActive(job.ShipState);
        var fillKg = TotalFillKg(job.ShipState);
        var isBallisticAnchor = job.ShipState.Maneuver is null && job.ShipState.Manual is null;
        var driftMS = _velocityAtBuild is { } builtVelocity
            ? (job.ShipState.Motion.VelocityMS - builtVelocity).Length
            : 0;
        var rebuildNeeded = _cache is null
            || _side != job.Side
            || !string.Equals(_approachBodyId, job.ApproachBodyId, StringComparison.Ordinal)
            || _generation != job.Generation
            || _thrustAtBuild != thrustAtAnchor
            || !string.Equals(_rebuildKeyAtBuild, job.RebuildKey, StringComparison.Ordinal)
            || (isBallisticAnchor && fillKg != _fillAtBuildKg && driftMS > RebuildDeltaVMs);
        if (rebuildNeeded)
        {
            // Приказ меняет будущую траекторию — прошлый кэш больше не ответ, пересборка с якоря.
            _cache = job.Builder.StartCache(
                job.ShipState,
                job.AnchorGameTimeSec,
                job.Side,
                job.ApproachBodyId,
                job.Generation,
                job.FrameMode);
            _side = job.Side;
            _approachBodyId = job.ApproachBodyId;
            _generation = job.Generation;
            _thrustAtBuild = thrustAtAnchor;
            _velocityAtBuild = job.ShipState.Motion.VelocityMS;
            _fillAtBuildKg = fillKg;
            _rebuildKeyAtBuild = job.RebuildKey;
            LastProduceRebuiltCache = true;
        }
        else if (_cache is { } cache)
        {
            LastProduceRebuiltCache = false;
            job.Builder.Slide(cache, job.ShipState, job.AnchorGameTimeSec);
        }
        else
        {
            LastProduceRebuiltCache = false;
        }

        // Тело рамки (тикеты 59, 82): в режиме Anchor — явное тело из задания или прежнее
        // якорное правило; смена тела пересчитывает относительные положения по эфемеридам
        // (RebaseFrameBody). В режимах PerNode/Helio смена правила (уровня вида) пересчитывает
        // рамки всех узлов поузлово (ReassignFrames), тоже без переинтегрирования.
        var producerCache = _cache!;
        if (job.FrameMode != producerCache.FrameMode)
        {
            job.Builder.ReassignFrames(producerCache, job.FrameMode);
        }

        if (job.FrameMode == ShipForecastFrameMode.Anchor)
        {
            var frameBody = job.FrameBody ?? job.Builder.ChooseFrameBody(job.ShipState, job.AnchorGameTimeSec);
            job.Builder.RebaseFrameBody(producerCache, frameBody);
        }

        producerCache.LastHorizonEndGameTimeSec = job.HorizonEndGameTimeSec;
        var extended = false;
        if (producerCache.CoveredUntilGameTimeSec < job.HorizonEndGameTimeSec - Simulation.TimeEpsilonValue)
        {
            job.Builder.Extend(
                producerCache,
                job.Model,
                job.HorizonEndGameTimeSec,
                job.ApproachBody,
                stepBudget: null,
                wallClockBudgetSec: job.WallClockBudgetSec,
                wallClockSec: job.WallClockSec);
            extended = true;
        }

        // Полное покрытие отвечает текущему поколению: хвост после изменения достроен и линия
        // снова свежая. Неполное — отвечает поколению последнего полного покрытия.
        var complete = producerCache.CoveredUntilGameTimeSec >= job.HorizonEndGameTimeSec - Simulation.TimeEpsilonValue;
        if (complete)
        {
            producerCache.CompleteGeneration = job.Generation;
        }

        // Срез кэша по горизонту: укорачивание горизонта (зум) не переинтегрирует линию,
        // наружные узлы остаются в кэше для возврата к дальнему обзору.
        var nodeCount = producerCache.Nodes.Count;
        while (nodeCount > 1 && producerCache.Nodes[nodeCount - 1].GameTimeSec > job.HorizonEndGameTimeSec + Simulation.TimeEpsilonValue)
        {
            nodeCount--;
        }

        var eventCount = producerCache.Events.Count;
        while (eventCount > 0 && producerCache.Events[eventCount - 1].GameTimeSec > job.HorizonEndGameTimeSec + Simulation.TimeEpsilonValue)
        {
            eventCount--;
        }

        // Публикация без копирования (тикет 56): продления не было и срез совпал с прошлым
        // (пауза, полный кэш, тот же якорь и тело рамки) — значения прогноза идентичны прошлым,
        // возвращаем прежний экземпляр, не собирая заново массив десятков тысяч узлов.
        var computedUntilGameTimeSec = Math.Min(producerCache.CoveredUntilGameTimeSec, job.HorizonEndGameTimeSec);
        if (!extended
            && _published is { } published
            && nodeCount == _publishedNodeCount
            && eventCount == _publishedEventCount
            && _publishedAnchorGameTimeSec.Equals(job.AnchorGameTimeSec)
            && _publishedComputedUntilGameTimeSec.Equals(computedUntilGameTimeSec)
            && string.Equals(_publishedFrameBodyId, producerCache.FrameBody.Id, StringComparison.Ordinal))
        {
            return published;
        }

        // Копия вместо среза без копирования (ср. PredictShip): результат пересекает границу
        // потоков и обязан быть неизменяемым, а кэш продолжит мутировать уже следующим расчётом.
        var nodes = new ShipPredictionNode[nodeCount];
        for (var index = 0; index < nodeCount; index++)
        {
            nodes[index] = producerCache.Nodes[index];
        }

        var prediction = new ShipPrediction
        {
            AnchorGameTimeSec = job.AnchorGameTimeSec,
            AnchorStateHash = job.AnchorStateHash,
            HorizonEndGameTimeSec = job.HorizonEndGameTimeSec,
            ComputedUntilGameTimeSec = computedUntilGameTimeSec,
            Stop = complete ? PredictionStop.ReachedHorizon : producerCache.LastStop,
            StepCount = extended ? producerCache.LastStepCount : 0,
            Nodes = nodes,
            // Сегменты с габаритами считаются один раз здесь, а не в кадре (тикеты 56, 82):
            // кадр отсекает невидимые блоки за O(1); блок рвётся и на смене рамки узлов.
            Segments = PredictionSegment.Build(nodes, nodeCount, producerCache.FrameBody.Id),
            Events = producerCache.Events.Take(eventCount).ToArray(),
            ApproachBodyId = job.ApproachBodyId,
            FrameBodyId = producerCache.FrameBody.Id,
            Side = job.Side,
            Generation = complete ? job.Generation : producerCache.CompleteGeneration,
        };
        _published = prediction;
        _publishedNodeCount = nodeCount;
        _publishedEventCount = eventCount;
        _publishedAnchorGameTimeSec = job.AnchorGameTimeSec;
        _publishedComputedUntilGameTimeSec = computedUntilGameTimeSec;
        _publishedFrameBodyId = producerCache.FrameBody.Id;
        return prediction;
    }

    /// <summary>
    /// Тяга активна в состоянии якоря: идущий прожиг или включённый ручной двигатель с дросселем.
    /// Смена значения между кадрами означает, что прежняя дуга будущего построена в другом
    /// динамическом режиме и обязана быть переинтегрирована (см. Produce). Для баллистической
    /// линии, чьё состояние якоря стрипнуто, всегда false — её дуга coast в любом режиме тяги,
    /// свежесть держит триггер Δv тикета 62.
    /// </summary>
    private static bool IsThrustActive(ShipState state) =>
        state.Maneuver is { Phase: ManeuverPhase.Burning }
        || (state.Manual is { } manual && manual.EngineOn && manual.Throttle > 0);

    /// <summary>Суммарная заправка баков состояния — признак прожига для триггера тикета 62.</summary>
    private static double TotalFillKg(ShipState state) =>
        state.Tanks.Sum(tank => tank.FillKg);
}
