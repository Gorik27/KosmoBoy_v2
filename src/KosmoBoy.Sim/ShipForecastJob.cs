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
        string? rebuildKey = null)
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
    /// Тело рамки прогноза (тикет 93): обе линии рисуются в его системе отсчёта; null —
    /// якорное правило (доминирующее тело на момент якоря) для headless-вызовов без вида.
    /// </summary>
    internal EventBody? FrameBody { get; }

    /// <summary>
    /// Ключ пересборки (тикет 81): подпись входов задания, меняющих траекторию без смены
    /// поколения мира (параметры виртуального маневра предпросмотра). null — обычная линия.
    /// </summary>
    internal string? RebuildKey { get; }
}

/// <summary>
/// Фоновый расчёт прогноза корабля на собственном кэше (тикет 52). Кэши <see cref="Simulation"/>
/// трогать нельзя: принятые приказы срезают их хвосты на потоке интерфейса, поэтому у фонового
/// потока — свой. Решение «пересобрать с якоря или скользить» — общее с синхронным путём, его
/// делает сам кэш (тикет 111): смена поколения траектории (приказ), тела сближения, режима тяги
/// или дрейф баллистической дуги пересобирают кэш с нуля — полный прогон стоит доли секунды
/// разово, зато кадр больше не платит 8 мс бюджета за достройку хвоста. Результат публикуется
/// неизменяемой копией узлов — читатели (карта, панели) видят либо старый, либо новый цельный
/// прогноз, но не кэш в середине расчёта. Один экземпляр — один поток: производитель не
/// синхронизирован сам с собой.
/// </summary>
public sealed class ShipForecastProducer
{
    private ShipForecastCache? _cache;

    // Состояние последней публикации (тикет 56): повторный кадр с тем же срезом вернёт
    // прежний экземпляр прогноза — сравнение и возврат делает кэш (PublishCopy).
    private ShipPrediction? _published;

    // Датчик диагностического логирования (тикет 72): пересобрал ли последний Produce кэш
    // с нуля (шторм пересборок — кандидат в зависания). На расчёт не влияет.
    public bool LastProduceRebuiltCache { get; private set; }

    /// <summary>
    /// Посчитать прогноз по заданию: решить вместе с кэшем «пересобрать с якоря или скользить»
    /// (один метод кэша для обоих путей, тикет 111), доращивать хвост до горизонта в бюджете
    /// секунд реального времени задания (тикет 56: линия публикуется частями, первый кадр не
    /// ждёт полного прогона) и вернуть снимок среза. Повторное задание с тем же поколением стоит
    /// только скольжение и достройку новой дуги; задание с тем же срезом (например, на паузе)
    /// возвращает прежний экземпляр без новых массивов.
    /// </summary>
    public ShipPrediction Produce(ShipForecastJob job)
    {
        ArgumentNullException.ThrowIfNull(job);

        // Решение «пересобрать с якоря или скользить» — общее с синхронным путём (тикет 111):
        // снимок входов хранит сам кэш (сторона, тело сближения, поколение, режим тяги,
        // скорость и запас топлива на якоре, ключ пересборки), включая триггер дрейфа
        // баллистической дуги тикета 62.
        var producerCache = _cache;
        var rebuildNeeded = producerCache is null
            || producerCache.NeedsRebuildFromAnchor(
                job.ShipState, job.Side, job.ApproachBodyId, job.Generation, job.RebuildKey);
        if (rebuildNeeded)
        {
            // Приказ меняет будущую траекторию — прошлый кэш больше не ответ, пересборка с якоря.
            producerCache = ShipForecastCache.StartNew(
                job.Builder,
                job.ShipState,
                job.AnchorGameTimeSec,
                job.Side,
                job.ApproachBodyId,
                job.Generation,
                job.RebuildKey,
                job.FrameBody?.Id);
            _cache = producerCache;
            LastProduceRebuiltCache = true;
        }
        else
        {
            LastProduceRebuiltCache = false;
            producerCache!.SlideToAnchor(job.Builder, job.ShipState, job.AnchorGameTimeSec);
        }

        // Тело рамки (тикет 93): явное тело задания выравнивает относительные положения узлов
        // по эфемеридам — RebaseFrameBody, без переинтегрирования; null — якорное правило
        // (доминирующее тело в точке корабля, без правила энергии).
        // null — якорное правило вслед за скольжением якоря, как в PredictShipCore.
        producerCache.RebaseFrameTo(
            job.Builder,
            job.FrameBody,
            job.ShipState,
            job.AnchorGameTimeSec);

        var (extended, complete) = producerCache.ExtendToHorizon(
            job.Builder,
            job.Model,
            job.HorizonEndGameTimeSec,
            job.ApproachBody,
            stepBudget: null,
            job.WallClockBudgetSec,
            job.WallClockSec,
            job.Generation);

        // Срез кэша по горизонту: укорачивание горизонта (зум) не переинтегрирует линию,
        // наружные узлы остаются в кэше для возврата к дальнему обзору.
        var (nodeCount, eventCount) = producerCache.TrimToHorizon(job.HorizonEndGameTimeSec);

        // Публикация копией узлов (тикет 56) с возвратом прежнего экземпляра для повторного
        // кадра с тем же срезом — метод кэша; продюсер хранит только ссылку на последнюю
        // публикацию, чтобы кэш мог её вернуть.
        var prediction = producerCache.PublishCopy(
            _published,
            job.AnchorGameTimeSec,
            job.AnchorStateHash,
            job.HorizonEndGameTimeSec,
            job.Side,
            job.ApproachBodyId,
            job.Generation,
            complete,
            extended,
            nodeCount,
            eventCount);
        _published = prediction;
        return prediction;
    }
}
