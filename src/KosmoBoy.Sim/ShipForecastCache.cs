namespace KosmoBoy.Sim;

/// <summary>
/// Кэш скользящего прогноза корабля (тикет 40): посчитанные узлы и события от якоря до покрытия,
/// которое карта доращивает шаг за шагом. Каждый вызов <c>Simulation.PredictShip</c> скользит
/// кэшем к текущему моменту (прошедшие узлы выбрасываются) и продлевает его от последнего узла;
/// пересчитывать линию с нуля не нужно.
///
/// Узлы хранятся с относительными положениями, выровненными на текущее тело рамки: при смене
/// тела рамки <c>ShipForecastBuilder.RebaseFrameBody</c> пересчитывает их по эфемеридам, не
/// переинтегрируя траекторию.
///
/// Контракт «один кэш — один поток» (тикет 111): кэш <c>Simulation</c> мутирует только поток
/// интерфейса (принятые приказы срезают хвосты, прогнозы скользят и продлеваются в кадре), кэш
/// фонового продюсера — только его фоновый поток. Синхронизации внутри кэша нет; результат на
/// другой поток отдаётся только копией (фоновый путь) или видом без копирования в пределах
/// одного кадра (синхронный).
///
/// Все поля закрыты (тикет 111): мутации — только методами кэша и переданными ему вызовом
/// примитивами строителя.
/// </summary>
internal sealed class ShipForecastCache
{
    /// <summary>Сторона, чей корабль прогнозируется; часть ключа кэша.</summary>
    public SideId Side { get; }

    /// <summary>Тело сближения, для которого искались события; null — события не ищутся; часть ключа кэша.</summary>
    public string? ApproachBodyId { get; }

    /// <summary>Тело рамки, в системе отсчёта которого построены все узлы кэша (тикет 93).</summary>
    private EventBody _frameBody;
    public EventBody FrameBody => _frameBody;

    /// <summary>Узлы по возрастанию времени; первый — состояние на якоре, последний — край покрытия.</summary>
    public List<ShipPredictionNode> Nodes { get; } = [];

    /// <summary>События по возрастанию времени; выбрасываются вместе с хвостом узлов.</summary>
    public List<PredictedEvent> Events { get; } = [];

    /// <summary>Покрытие: до какого игрового момента кэш действительно посчитан (край последнего узла).</summary>
    private double _coveredUntilGameTimeSec;
    public double CoveredUntilGameTimeSec => _coveredUntilGameTimeSec;

    /// <summary>Конец горизонта последнего запрошенного расчёта; нужен, чтобы понять, что покрытие уже достигало горизонта.</summary>
    private double _lastHorizonEndGameTimeSec = double.NegativeInfinity;
    public double LastHorizonEndGameTimeSec => _lastHorizonEndGameTimeSec;

    /// <summary>
    /// Поколение траектории, при котором покрытие в последний раз достигало запрошенного горизонта.
    /// Пока оно отстаёт от текущего поколения, хвост после изменения траектории ещё недостроен.
    /// </summary>
    private int _completeGeneration;
    public int CompleteGeneration => _completeGeneration;

    /// <summary>Чем закончилось последнее продление.</summary>
    private PredictionStop _lastStop = PredictionStop.ReachedHorizon;
    public PredictionStop LastStop => _lastStop;

    /// <summary>
    /// Тело, с которым траектория столкнулась (тикет 67); null — столкновения нет и хвост
    /// продолжает доращиваться. Пока не null, продление за точку столкновения не возобновляется.
    /// </summary>
    private EventBody? _impactBody;
    public EventBody? ImpactBody => _impactBody;

    /// <summary>Сколько шагов израсходовало последнее продление.</summary>
    private int _lastStepCount;
    public int LastStepCount => _lastStepCount;

    /// <summary>
    /// Ключ пересборки (тикет 81): строка-подпись входов, меняющих траекторию без смены
    /// поколения мира — например, параметры виртуального маневра предпросмотра узла.
    /// Смена ключа между вызовами означает, что кэш обязан быть пересобран с якоря.
    /// null — обычная линия, живёт на поколениях.
    /// </summary>
    private string? _rebuildKey;
    public string? RebuildKey => _rebuildKey;

    /// <summary>
    /// Снимок входов, из которых кэш построен (тикет 111): сторона, тело сближения, поколение,
    /// активность тяги, скорость и запас топлива на якоре, ключ пересборки. Решение «пересобрать
    /// с якоря или скользить» — одно для обоих путей (см. <see cref="NeedsRebuildFromAnchor"/>):
    /// кэш сравнивает снимок с входами нового запроса. null — кэш заведён мимо
    /// <see cref="StartNew"/> (например, тестом), его происхождение неизвестно — такой кэш
    /// пересобирается всегда.
    /// </summary>
    private RebuildSnapshot? _builtFrom;

    /// <summary>Поколение траектории и входы якоря на момент постройки кэша.</summary>
    private sealed record RebuildSnapshot(
        SideId Side,
        string? ApproachBodyId,
        int Generation,
        bool ThrustActive,
        Vec2 VelocityMS,
        double FillKg,
        string? RebuildKey,
        bool TailSliced);

    // Допуск накопленного Δv (м/с) с последней постройки кэша (тикет 62): после прожига топлива
    // и ухода скорости якоря от построенной дуги сверх допуска кэш пересобирается с якоря —
    // иначе линия отставала бы от разгона.
    //
    // Судьба правила (тикет 111): триггеры якорного дрейфа — режим тяги (тикет 61) и Δv с
    // изменившейся массой (тикет 62) — действуют только на фоновом пути. Обоснование: ответ
    // синхронного пути на любую смену тяги (прожиг, дроссель, заправка) — принятый приказ,
    // который поднимает поколение и сам срезает хвост кэша (SliceTail); срезанный хвост
    // переинтегрируется из состояния после приказа, поэтому «залипшей дуги» на синхронном пути
    // не возникает (характеризационный тест тикета 109
    // Ballistic_line_after_manual_burn_matches_a_fresh_line_on_both_paths). После среза триггеры
    // дрейфа замолкают (снимок помечается TailSliced), иначе непрерывный переход маневра в фазу
    // Burning без всякого нового приказа перестраивал бы кэш каждый кадр и ломал бы учёт
    // «прогноза устарел». Кэш фонового продюсера приказы не срезает — у него триггеры работают
    // всегда. Условие «масса изменилась» (тягой или заправкой) отсекает чистую гравитацию: без
    // него дрейф скорости в орбитальном полёте перестраивал бы кэш каждый кадр на любом
    // ускорении времени. Расчётное задание скользит правомерно — его кэш интегрирует маневр
    // целиком.
    private const double RebuildDeltaVMs = 0.5;

    public ShipForecastCache(SideId side, string? approachBodyId, EventBody frameBody, int generation)
    {
        Side = side;
        ApproachBodyId = approachBodyId;
        _frameBody = frameBody;
        _completeGeneration = generation;
    }

    // ------------------------------------------------------------------
    // Решение «пересобрать с якоря или скользить» (тикет 111).
    // ------------------------------------------------------------------

    /// <summary>
    /// Завести кэш с якоря: единственный путь создания кэша для обоих путей публикации
    /// (синхронный адаптер и фоновый продюсер). Строит кэш примитивом строителя
    /// <see cref="ShipForecastBuilder.StartCache"/> и записывает снимок входов для
    /// <see cref="NeedsRebuildFromAnchor"/>.
    /// </summary>
    internal static ShipForecastCache StartNew(
        ShipForecastBuilder builder,
        ShipState anchorState,
        double anchorGameTimeSec,
        SideId side,
        string? approachBodyId,
        int generation,
        string? rebuildKey,
        string? frameBodyId)
    {
        var cache = builder.StartCache(anchorState, anchorGameTimeSec, side, approachBodyId, generation, frameBodyId);
        // Пересборка с якоря (тикет 112): до первого полного продления кэш не отвечает
        // текущей траектории целиком, поэтому неполная публикация обязана отвечать прежнему
        // поколению («прогноз устарел»), а не текущему. Любое поколение меньше текущего
        // помечает линию устаревшей.
        cache._completeGeneration = generation - 1;
        cache._rebuildKey = rebuildKey;
        cache._builtFrom = SnapshotOf(anchorState, side, approachBodyId, generation, rebuildKey);
        return cache;
    }

    /// <summary>
    /// Решение «пересобрать кэш с якоря или скользить по нему» — одно для обоих путей публикации
    /// (тикет 111): кэш сравнивает снимок входов, из которых построен, с входами нового запроса.
    /// Пересборка нужна при смене стороны, тела сближения, поколения траектории (у синхронного
    /// кэша принятый приказ сам срезает хвост и обновляет поколение в снимке — см.
    /// <see cref="SliceTail"/>) или ключа пересборки. Триггеры якорного дрейфа — режим тяги в
    /// состоянии якоря (тикет 61) и Δv с изменившейся массой (тикет 62) — действуют, пока кэш
    /// не срезан приказом (судьба правила — в комментарии <see cref="RebuildDeltaVMs"/>).
    /// </summary>
    internal bool NeedsRebuildFromAnchor(
        ShipState anchorState,
        SideId side,
        string? approachBodyId,
        int generation,
        string? rebuildKey)
    {
        if (_builtFrom is not { } built)
        {
            return true;
        }

        var thrustActive = IsThrustActive(anchorState);
        var fillKg = TotalFillKg(anchorState);
        var isBallisticAnchor = anchorState.Maneuver is null && anchorState.Manual is null;
        var driftMS = (anchorState.Motion.VelocityMS - built.VelocityMS).Length;
        return built.Side != side
            || !string.Equals(built.ApproachBodyId, approachBodyId, StringComparison.Ordinal)
            || built.Generation != generation
            || !string.Equals(built.RebuildKey, rebuildKey, StringComparison.Ordinal)
            || (!built.TailSliced
                && (built.ThrustActive != thrustActive
                    || (isBallisticAnchor && fillKg != built.FillKg && driftMS > RebuildDeltaVMs)));
    }

    private static RebuildSnapshot SnapshotOf(
        ShipState anchorState,
        SideId side,
        string? approachBodyId,
        int generation,
        string? rebuildKey) =>
        new(
            side,
            approachBodyId,
            generation,
            IsThrustActive(anchorState),
            anchorState.Motion.VelocityMS,
            TotalFillKg(anchorState),
            rebuildKey,
            TailSliced: false);

    /// <summary>
    /// Тяга активна в состоянии якоря: идущий прожиг или включённый ручной двигатель с дросселем.
    /// Смена значения между запросами означает, что прежняя дуга будущего построена в другом
    /// динамическом режиме и обязана быть переинтегрирована. Для баллистической линии, чьё
    /// состояние якоря стрипнуто, всегда false — её дуга coast в любом режиме тяги, свежесть
    /// держит триггер Δv тикета 62.
    /// </summary>
    private static bool IsThrustActive(ShipState state) =>
        state.Maneuver is { Phase: ManeuverPhase.Burning }
        || (state.Manual is { } manual && manual.EngineOn && manual.Throttle > 0);

    /// <summary>Суммарная заправка баков состояния — признак прожига для триггера тикета 62.</summary>
    private static double TotalFillKg(ShipState state) =>
        state.Tanks.Sum(tank => tank.FillKg);

    // ------------------------------------------------------------------
    // Конвейер публикации линии (тикет 110): вся оркестрация — скольжение к якорю, назначение
    // тела рамки, продление в бюджете, учёт поколения, срез хвоста приказом, срез по горизонту
    // и сборка ShipPrediction — живёт здесь, в методах кэша. Примитивы интегрирования остаются
    // в ShipForecastBuilder (StartCache/Slide/RebaseFrameBody/Extend/BuildNode); строитель
    // передаётся вызовом — кэш не хранит ссылку. Синхронный путь Simulation.PredictShipCore и
    // фоновый продюсер ShipForecastProducer.Produce — тонкие адаптеры над конвейером.
    // ------------------------------------------------------------------

    /// <summary>Скольжение кэша к якорю вызова: прошедшие узлы выбрасываются, линия каждый
    /// раз начинается с текущего показанного состояния (тикет 40).</summary>
    internal void SlideToAnchor(ShipForecastBuilder builder, ShipState shipState, double anchorGameTimeSec) =>
        builder.Slide(this, shipState, anchorGameTimeSec);

    /// <summary>Назначение тела рамки (тикет 93): явное тело уже разрешено вызывающим,
    /// null — якорное правило (доминирующее тело в точке корабля на момент якоря).
    /// Пересчёт узлов по эфемеридам — RebaseFrameBody, без переинтегрирования.</summary>
    internal void RebaseFrameTo(ShipForecastBuilder builder, EventBody? frameBody, ShipState shipState, double anchorGameTimeSec) =>
        builder.RebaseFrameBody(this, frameBody ?? builder.ChooseFrameBody(shipState, anchorGameTimeSec));

    /// <summary>
    /// Продлить кэш до конца горизонта и учесть поколение полноты. Покрытие достаёт до горизонта
    /// — продления нет; иначе — <see cref="ShipForecastBuilder.Extend"/> в заданном бюджете
    /// (шаги или секунды реального времени, часы подаёт вызывающий). Полное покрытие отвечает
    /// текущему поколению: хвост после изменения достроен и линия снова свежая. Неполное —
    /// отвечает поколению, при котором покрытие в последний раз было полным: пока оно отстаёт,
    /// хвост после изменения траектории ещё недостроен и помечается «прогноз устарел».
    /// </summary>
    /// <returns>Было ли продление и достигло ли покрытие горизонта.</returns>
    internal (bool Extended, bool Complete) ExtendToHorizon(
        ShipForecastBuilder builder,
        ShipModel model,
        double horizonEndGameTimeSec,
        EventBody? approachBody,
        int? stepBudget,
        double? wallClockBudgetSec,
        Func<double>? wallClockSec,
        int currentGeneration)
    {
        _lastHorizonEndGameTimeSec = horizonEndGameTimeSec;
        var extended = false;
        if (_coveredUntilGameTimeSec < horizonEndGameTimeSec - Simulation.TimeEpsilonValue)
        {
            builder.Extend(
                this,
                model,
                horizonEndGameTimeSec,
                approachBody,
                stepBudget,
                wallClockBudgetSec,
                wallClockSec);
            extended = true;
        }

        var complete = _coveredUntilGameTimeSec >= horizonEndGameTimeSec - Simulation.TimeEpsilonValue;
        if (complete)
        {
            _completeGeneration = currentGeneration;
        }

        return (extended, complete);
    }

    /// <summary>
    /// Срез кэша по запрошенному горизонту: наружные узлы и события выбрасываются, якорь
    /// остаётся всегда. Укорачивание горизонта (зум) не переинтегрирует линию — наружные узлы
    /// уже выброшены, при возврате к дальнему обзору хвост доращивается продлением.
    /// </summary>
    /// <returns>Число узлов и событий, остающихся внутри горизонта.</returns>
    internal (int NodeCount, int EventCount) TrimToHorizon(double horizonEndGameTimeSec)
    {
        var nodeCount = Nodes.Count;
        while (nodeCount > 1 && Nodes[nodeCount - 1].GameTimeSec > horizonEndGameTimeSec + Simulation.TimeEpsilonValue)
        {
            nodeCount--;
        }

        var eventCount = Events.Count;
        while (eventCount > 0 && Events[eventCount - 1].GameTimeSec > horizonEndGameTimeSec + Simulation.TimeEpsilonValue)
        {
            eventCount--;
        }

        return (nodeCount, eventCount);
    }

    /// <summary>
    /// Срез хвоста приказом (InvalidateShipForecast): узлы и события с момента изменения
    /// выбрасываются, дальше один из трёх исходов — перезапуск от заданного состояния (узел
    /// в точке изменения), хвостовой маневр на последнем сохранённом узле (берег до начала
    /// разворота инертен и не переинтегрируется) или простое усечение. Пустой кэш встанет
    /// в покрытие «минус бесконечность»: следующий прогноз пересоберёт его от показанного
    /// состояния. Покрытие, всё ещё достающее до запрошенного горизонта, поднимает поколение
    /// полноты до нового: линия целиком отвечает свежей траектории и «устаревшей» не считается.
    /// Срез — ответ кэша на смену поколения: поколение в снимке входов обновляется, поэтому
    /// следующий запрос скользит по срезанному кэшу, а не пересобирает его.
    /// </summary>
    internal void SliceTail(
        ShipForecastBuilder builder,
        double changePointGameTimeSec,
        ShipState? restartState,
        ShipManeuver? tailManeuver,
        int generation)
    {
        while (Nodes.Count > 0 && Nodes[^1].GameTimeSec >= changePointGameTimeSec - Simulation.TimeEpsilonValue)
        {
            Nodes.RemoveAt(Nodes.Count - 1);
        }

        while (Events.Count > 0 && Events[^1].GameTimeSec >= changePointGameTimeSec - Simulation.TimeEpsilonValue)
        {
            Events.RemoveAt(Events.Count - 1);
        }

        if (restartState is { } restart)
        {
            // Хвост начинается заново с узла в точке изменения; рамка узла — по правилу кэша (тикет 82).
            Nodes.Add(builder.BuildNode(this, restart, changePointGameTimeSec));
            SetCoverage(changePointGameTimeSec);
        }
        else if (tailManeuver is { } maneuver && Nodes.Count > 0)
        {
            // Берег от последнего узла до начала разворота не изменился; маневр встанет
            // на последний сохранённый узел, и продление продолжит траекторию оттуда.
            var last = Nodes[^1];
            Nodes[^1] = last with { State = last.State with { Maneuver = maneuver } };
            SetCoverage(last.GameTimeSec);
        }
        else if (Nodes.Count > 0)
        {
            SetCoverage(Nodes[^1].GameTimeSec);
        }
        else
        {
            SetCoverage(double.NegativeInfinity);
        }

        if (_coveredUntilGameTimeSec >= _lastHorizonEndGameTimeSec - Simulation.TimeEpsilonValue)
        {
            _completeGeneration = generation;
        }

        if (_builtFrom is { } built)
        {
            // Срез — ответ кэша на смену тяги приказом: триггеры якорного дрейфа замолкают
            // (судьба правила — в комментарии RebuildDeltaVMs), поколение в снимке обновляется.
            _builtFrom = built with { Generation = generation, TailSliced = true };
        }
    }

    /// <summary>
    /// Сборка ShipPrediction из среза кэша: узлы публикуются видом без копирования
    /// (<see cref="ShipForecastNodeView"/>, тикет 42) — снимок живёт один кадр, а сегменты
    /// с габаритами (тикет 56) следуют за видом ленивым пересчётом (тикет 112): принятый
    /// приказ срезает хвост кэша под выданным снимком, и чтение снимка обязано остаться
    /// согласованным. Поколение публикации: полное покрытие отвечает текущему поколению,
    /// недостроенный хвост — поколению полноты кэша («прогноз устарел»).
    /// </summary>
    internal ShipPrediction AssemblePrediction(
        double anchorGameTimeSec,
        string anchorStateHash,
        double horizonEndGameTimeSec,
        SideId side,
        string? approachBodyId,
        int currentGeneration,
        bool complete,
        bool extended,
        int nodeCount,
        int eventCount)
    {
        var nodeView = new ShipForecastNodeView(Nodes, nodeCount);
        return new ShipPrediction
        {
            AnchorGameTimeSec = anchorGameTimeSec,
            AnchorStateHash = anchorStateHash,
            HorizonEndGameTimeSec = horizonEndGameTimeSec,
            ComputedUntilGameTimeSec = Math.Min(_coveredUntilGameTimeSec, horizonEndGameTimeSec),
            Stop = complete ? PredictionStop.ReachedHorizon : _lastStop,
            StepCount = extended ? _lastStepCount : 0,
            Nodes = nodeView,
            // Сегменты — видом поверх вида узлов (тикет 112): срез хвоста приказом
            // укорачивает список узлов под уже выданным снимком, и сегменты пересчитываются
            // лениво вслед за видом, не ссылаясь за пределы Nodes.Count.
            Segments = new ShipForecastSegmentView(nodeView),
            Events = Events.Take(eventCount).ToArray(),
            ApproachBodyId = approachBodyId,
            FrameBodyId = _frameBody.Id,
            Side = side,
            Generation = complete ? currentGeneration : _completeGeneration,
        };
    }

    /// <summary>
    /// Публикация фонового пути: узлы копией (читатели на другом потоке — снимок неизменяем,
    /// кэш продолжит мутировать следующим расчётом), сегменты с габаритами по копии (тикет 56)
    /// и возврат прежнего экземпляра для повторного кадра с тем же срезом: продления не было и
    /// срез совпал с прошлой публикацией (числа узлов и событий, якорь, покрытие, тело рамки) —
    /// прежний экземпляр возвращается, массив десятков тысяч узлов не перекладывается.
    /// Поколение публикации: полное покрытие отвечает текущему поколению, недостроенный хвост —
    /// поколению полноты кэша.
    /// </summary>
    internal ShipPrediction PublishCopy(
        ShipPrediction? previous,
        double anchorGameTimeSec,
        string anchorStateHash,
        double horizonEndGameTimeSec,
        SideId side,
        string? approachBodyId,
        int currentGeneration,
        bool complete,
        bool extended,
        int nodeCount,
        int eventCount)
    {
        var computedUntilGameTimeSec = Math.Min(_coveredUntilGameTimeSec, horizonEndGameTimeSec);
        if (!extended
            && previous is { } published
            && nodeCount == published.Nodes.Count
            && eventCount == published.Events.Count
            && published.AnchorGameTimeSec.Equals(anchorGameTimeSec)
            && published.ComputedUntilGameTimeSec.Equals(computedUntilGameTimeSec)
            && string.Equals(published.FrameBodyId, _frameBody.Id, StringComparison.Ordinal))
        {
            return published;
        }

        var nodes = new ShipPredictionNode[nodeCount];
        for (var index = 0; index < nodeCount; index++)
        {
            nodes[index] = Nodes[index];
        }

        return new ShipPrediction
        {
            AnchorGameTimeSec = anchorGameTimeSec,
            AnchorStateHash = anchorStateHash,
            HorizonEndGameTimeSec = horizonEndGameTimeSec,
            ComputedUntilGameTimeSec = computedUntilGameTimeSec,
            Stop = complete ? PredictionStop.ReachedHorizon : _lastStop,
            StepCount = extended ? _lastStepCount : 0,
            Nodes = nodes,
            // Сегменты с габаритами считаются один раз здесь, а не в кадре (тикет 56):
            // кадр отсекает невидимые блоки за O(1).
            Segments = PredictionSegment.Build(nodes, nodeCount),
            Events = Events.Take(eventCount).ToArray(),
            ApproachBodyId = approachBodyId,
            FrameBodyId = _frameBody.Id,
            Side = side,
            Generation = complete ? currentGeneration : _completeGeneration,
        };
    }

    // ------------------------------------------------------------------
    // Мутации примитивами строителя: строитель передаётся вызовом, поля меняют
    // только эти методы кэша (тикет 111 — закрытые поля).
    // ------------------------------------------------------------------

    /// <summary>Перебаза тела рамки: узлы уже пересчитаны <see cref="ShipForecastBuilder.RebaseFrameBody"/>.</summary>
    internal void RebaseFrame(EventBody frameBody) => _frameBody = frameBody;

    /// <summary>Записать край покрытия после примитива строителя (якорь, скольжение, продление).</summary>
    internal void SetCoverage(double coveredUntilGameTimeSec) => _coveredUntilGameTimeSec = coveredUntilGameTimeSec;

    /// <summary>Записать исход последнего продления после <see cref="ShipForecastBuilder.Extend"/>.</summary>
    internal void SetLastStop(PredictionStop stop) => _lastStop = stop;

    /// <summary>Записать число шагов последнего продления после <see cref="ShipForecastBuilder.Extend"/>.</summary>
    internal void SetLastStepCount(int stepCount) => _lastStepCount = stepCount;

    /// <summary>Записать тело столкновения после <see cref="ShipForecastBuilder.Extend"/> (тикет 67).</summary>
    internal void SetImpactBody(EventBody? impactBody) => _impactBody = impactBody;
}
