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
/// </summary>
internal sealed class ShipForecastCache
{
    /// <summary>Сторона, чей корабль прогнозируется; часть ключа кэша.</summary>
    public required SideId Side { get; init; }

    /// <summary>Тело сближения, для которого искались события; null — события не ищутся; часть ключа кэша.</summary>
    public required string? ApproachBodyId { get; init; }

    /// <summary>Тело рамки, в системе отсчёта которого построены все узлы кэша (тикет 93).</summary>
    public required EventBody FrameBody { get; set; }

    /// <summary>Узлы по возрастанию времени; первый — состояние на якоре, последний — край покрытия.</summary>
    public List<ShipPredictionNode> Nodes { get; } = [];

    /// <summary>События по возрастанию времени; выбрасываются вместе с хвостом узлов.</summary>
    public List<PredictedEvent> Events { get; } = [];

    /// <summary>Покрытие: до какого игрового момента кэш действительно посчитан (край последнего узла).</summary>
    public double CoveredUntilGameTimeSec { get; set; }

    /// <summary>Конец горизонта последнего запрошенного расчёта; нужен, чтобы понять, что покрытие уже достигало горизонта.</summary>
    public double LastHorizonEndGameTimeSec { get; set; }

    /// <summary>
    /// Поколение траектории, при котором покрытие в последний раз достигало запрошенного горизонта.
    /// Пока оно отстаёт от текущего поколения, хвост после изменения траектории ещё недостроен.
    /// </summary>
    public int CompleteGeneration { get; set; }

    /// <summary>Чем закончилось последнее продление.</summary>
    public PredictionStop LastStop { get; set; } = PredictionStop.ReachedHorizon;

    /// <summary>
    /// Тело, с которым траектория столкнулась (тикет 67); null — столкновения нет и хвост
    /// продолжает доращиваться. Пока не null, продление за точку столкновения не возобновляется.
    /// </summary>
    public EventBody? ImpactBody { get; set; }

    /// <summary>Сколько шагов израсходовало последнее продление.</summary>
    public int LastStepCount { get; set; }

    /// <summary>
    /// Ключ пересборки (тикет 81): строка-подпись входов, меняющих траекторию без смены
    /// поколения мира — например, параметры виртуального маневра предпросмотра узла.
    /// Смена ключа между вызовами означает, что кэш обязан быть пересобран с якоря.
    /// null — обычная линия, живёт на поколениях.
    /// </summary>
    public string? RebuildKey { get; set; }

    // ------------------------------------------------------------------
    // Конвейер публикации линии (тикет 110): вся оркестрация — скольжение к якорю, назначение
    // тела рамки, продление в бюджете, учёт поколения, срез хвоста приказом, срез по горизонту
    // и сборка ShipPrediction — живёт здесь, в методах кэша. Примитивы интегрирования остаются
    // в ShipForecastBuilder (StartCache/Slide/RebaseFrameBody/Extend/BuildNode); строитель
    // передаётся вызовом — кэш не хранит ссылку. Синхронный путь Simulation.PredictShipCore —
    // тонкий адаптер: проверка аргументов, разрешение тел, поиск или завод кэша, вызовы конвейера.
    // Фоновый продюсер (ShipForecastJob.cs) до тикета 111 продолжает писать в поля напрямую.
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
        LastHorizonEndGameTimeSec = horizonEndGameTimeSec;
        var extended = false;
        if (CoveredUntilGameTimeSec < horizonEndGameTimeSec - Simulation.TimeEpsilonValue)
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

        var complete = CoveredUntilGameTimeSec >= horizonEndGameTimeSec - Simulation.TimeEpsilonValue;
        if (complete)
        {
            CompleteGeneration = currentGeneration;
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
            CoveredUntilGameTimeSec = changePointGameTimeSec;
        }
        else if (tailManeuver is { } maneuver && Nodes.Count > 0)
        {
            // Берег от последнего узла до начала разворота не изменился; маневр встанет
            // на последний сохранённый узел, и продление продолжит траекторию оттуда.
            var last = Nodes[^1];
            Nodes[^1] = last with { State = last.State with { Maneuver = maneuver } };
            CoveredUntilGameTimeSec = last.GameTimeSec;
        }
        else if (Nodes.Count > 0)
        {
            CoveredUntilGameTimeSec = Nodes[^1].GameTimeSec;
        }
        else
        {
            CoveredUntilGameTimeSec = double.NegativeInfinity;
        }

        if (CoveredUntilGameTimeSec >= LastHorizonEndGameTimeSec - Simulation.TimeEpsilonValue)
        {
            CompleteGeneration = generation;
        }
    }

    /// <summary>
    /// Сборка ShipPrediction из среза кэша: узлы публикуются видом без копирования
    /// (<see cref="ShipForecastNodeView"/>, тикет 42) — снимок живёт один кадр, кэш мутирует
    /// только в момент следующего вызова прогноза; сегменты с габаритами — для отсечения
    /// невидимых блоков в кадре (тикет 56). Поколение публикации: полное покрытие отвечает
    /// текущему поколению, недостроенный хвост — поколению полноты кэша («прогноз устарел»).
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
        return new ShipPrediction
        {
            AnchorGameTimeSec = anchorGameTimeSec,
            AnchorStateHash = anchorStateHash,
            HorizonEndGameTimeSec = horizonEndGameTimeSec,
            ComputedUntilGameTimeSec = Math.Min(CoveredUntilGameTimeSec, horizonEndGameTimeSec),
            Stop = complete ? PredictionStop.ReachedHorizon : LastStop,
            StepCount = extended ? LastStepCount : 0,
            Nodes = new ShipForecastNodeView(Nodes, nodeCount),
            Segments = PredictionSegment.Build(Nodes, nodeCount),
            Events = Events.Take(eventCount).ToArray(),
            ApproachBodyId = approachBodyId,
            FrameBodyId = FrameBody.Id,
            Side = side,
            Generation = complete ? currentGeneration : CompleteGeneration,
        };
    }
}
