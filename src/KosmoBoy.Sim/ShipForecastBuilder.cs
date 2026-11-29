namespace KosmoBoy.Sim;

/// <summary>
/// Прогон прогноза корабля: то же правило шага, что у мира, и та же динамика
/// <see cref="ShipDynamics"/>. Перед каждым шагом маневр переводится на новую фазу так же, как это
/// делает мир на границе шага: ожидание → разворот → удержание → прожиг. Поэтому линия прогноза
/// совпадает с траекторией, которой корабль действительно полетит после принятого приказа.
///
/// Прогноз скользящий (тикет 40): <see cref="StartCache"/> создаёт кэш с якорным узлом,
/// <see cref="Extend"/> продлевает его от последнего узла до горизонта, тратя за один вызов не
/// больше бюджета вызова — шагов или секунд реального времени (тикет 50). Прошедшие узлы
/// выбрасывает <c>Simulation.PredictShip</c>, поэтому линия
/// на карте каждый кадр начинается с текущего показанного состояния, а хвост дозревает вызовами.
///
/// Если задано тело сближения, на каждом шаге ищется минимальное сближение с ним той же событийной
/// функцией, что и у пробного тела (тикет 17). Пробы внутри шага идут той же динамикой корабля
/// с уже запланированным маневром, а найденный корень дробит шаг: узел ставится в момент события.
/// </summary>
internal sealed class ShipForecastBuilder
{
    private readonly StepRule _stepRule;
    private readonly GravityField _field;
    private readonly StarSystemDefinition _system;
    private readonly IEphemeris _ephemeris;
    private readonly double _ephemerisOffsetSec;
    private readonly Func<EventBody, double, BodyState> _bodyStateAt;
    private readonly SimulationConfig _config;

    public ShipForecastBuilder(
        StepRule stepRule,
        GravityField field,
        StarSystemDefinition system,
        IEphemeris ephemeris,
        double ephemerisOffsetSec,
        Func<EventBody, double, BodyState> bodyStateAt,
        SimulationConfig config)
    {
        _stepRule = stepRule;
        _field = field;
        _system = system;
        _ephemeris = ephemeris;
        _ephemerisOffsetSec = ephemerisOffsetSec;
        _bodyStateAt = bodyStateAt;
        _config = config;
    }

    /// <summary>
    /// Создать кэш прогноза с якорным узлом в текущем показанном состоянии. Дальше хвост доращивает
    /// <see cref="Extend"/>; кэш считается действительным с поколения <paramref name="generation"/>.
    /// Тело рамки <paramref name="frameBodyId"/> (тикет 93) записывается в кэш: в нём строятся все
    /// узлы; null — якорное правило (доминирующее тело на момент якоря). Смена тела позже
    /// пересчитывает узлы по эфемеридам без переинтегрирования — <see cref="RebaseFrameBody"/>.
    /// </summary>
    public ShipForecastCache StartCache(
        ShipState startState,
        double anchorGameTimeSec,
        SideId side,
        string? approachBodyId,
        int generation,
        string? frameBodyId = null)
    {
        var frameBody = frameBodyId is null
            ? ChooseFrameBody(startState, anchorGameTimeSec)
            : ResolveFrameBody(frameBodyId);
        var cache = new ShipForecastCache
        {
            Side = side,
            ApproachBodyId = approachBodyId,
            FrameBody = frameBody,
            CoveredUntilGameTimeSec = anchorGameTimeSec,
            CompleteGeneration = generation,
        };
        cache.Nodes.Add(BuildNode(cache, startState, anchorGameTimeSec));
        return cache;
    }

    /// <summary>
    /// Продлить кэш от его последнего узла до конца горизонта тем же циклом, что и полный прогон.
    /// Бюджет вызова двоякий: <paramref name="stepBudget"/> — потолок шагов (консоль, тесты),
    /// <paramref name="wallClockBudgetSec"/> — потолок секунд реального времени (интерфейс, тикет 50).
    /// Исчерпан любой из них — хвост обрывается со стопом StepBudget и дорастает следующим вызовом:
    /// так замыкание линии не зависит от ускорения игрового времени, а только от свободных
    /// процессорных секунд. Ядро своих часов не имеет (архитектурный запрет): отсчёт реального
    /// времени даёт вызывающий через <paramref name="wallClockSec"/> — функцию монотонных секунд;
    /// бюджет без часов не считается. Сетка шагов до края горизонта от бюджета не зависит: шаг,
    /// достающий до горизонта, обрезается по горизонту в любом прогоне, поэтому продление кусками
    /// совпадает с полным расчётом узел за узлом. Оба бюджета null — считать без ограничения
    /// вызова (полный прогон, консоль и тесты), не заводя даже отсчёта времени.
    /// </summary>
    public void Extend(
        ShipForecastCache cache,
        ShipModel model,
        double horizonEndGameTimeSec,
        EventBody? approachBody,
        int? stepBudget,
        double? wallClockBudgetSec,
        Func<double>? wallClockSec)
    {
        if (cache.Nodes.Count == 0 || cache.CoveredUntilGameTimeSec >= horizonEndGameTimeSec - 1e-9)
        {
            return;
        }

        // Столкновение уже найдено (тикет 67): за телом корабля не существует, продлевать нечего.
        if (cache.ImpactBody is not null)
        {
            cache.LastStop = PredictionStop.BodyImpact;
            return;
        }

        var state = cache.Nodes[^1].State;
        var timeSec = cache.Nodes[^1].GameTimeSec;

        // Якорь уже внутри тела (тикет 67): прогноз не строится вовсе, только фиксируется событие.
        if (ImpactAt(state.Motion.PositionM, timeSec) is { } immediateImpact)
        {
            cache.ImpactBody = immediateImpact;
            cache.Events.Add(new PredictedEvent
            {
                Kind = PredictedEventKind.BodyImpact,
                GameTimeSec = timeSec,
                BodyId = immediateImpact.Id,
                BodyName = immediateImpact.Name,
                DistanceM = 0,
            });
            cache.LastStop = PredictionStop.BodyImpact;
            return;
        }

        var stepCount = 0;
        var stop = PredictionStop.ReachedHorizon;
        // Часы не заводятся вовсе, если бюджета секунд нет: считающего времени вызов не делает.
        var startWallSec = wallClockBudgetSec is { } && wallClockSec is { } startClock ? startClock() : 0;

        // Рамка едина для всей линии (тикет 93): все узлы строятся в теле рамки кэша.
        var frameBody = cache.FrameBody;

        void AddNode(ShipState nodeState, double nodeTimeSec)
        {
            cache.Nodes.Add(new ShipPredictionNode(
                nodeTimeSec,
                nodeState,
                RelativePosition(nodeState.Motion.PositionM, frameBody, nodeTimeSec),
                frameBody.Id));
        }

        while (horizonEndGameTimeSec - timeSec > 0)
        {
            if (stepCount >= _config.PredictionMaxStepCount)
            {
                stop = PredictionStop.StepLimit;
                break;
            }

            if (stepBudget is { } budget && stepCount >= budget)
            {
                stop = PredictionStop.StepBudget;
                break;
            }

            // Бюджет реального времени: часы передаёт вызывающий, и проверяются они только после
            // сделанного шага, поэтому каждый вызов продвигает хвост хотя бы на шаг.
            if (wallClockBudgetSec is { } clockBudget
                && wallClockSec is { } clock
                && stepCount > 0
                && clock() - startWallSec >= clockBudget)
            {
                stop = PredictionStop.StepBudget;
                break;
            }

            state = AdvanceManeuverBoundary(state, model, timeSec, LiveGuidance(state, timeSec));

            var stepSec = Math.Min(_stepRule.Choose(state.Motion.PositionM, timeSec), horizonEndGameTimeSec - timeSec);
            stepSec = Math.Min(stepSec, NextManeuverEventSec(state, model, timeSec) - timeSec);

            if (state.Maneuver is { Phase: ManeuverPhase.Turning }
                && model.RcsPropellantKg(state) > 0)
            {
                // Пока автопилот доворачивает корпус, мир не делает шагов длиннее кванта:
                // иначе за шаг в часы корпус прокрутился бы много раз. Прогноз повторяет это правило.
                stepSec = Math.Min(stepSec, _config.AttitudeQuantumSec);
            }

            // Ручное управление дробит шаг тем же квантом и в прогнозе: прогноз и фактический
            // прогон должны показывать одно и то же (тикет 48).
            stepSec = ShipDynamics.ApplyManualStepQuantum(state, model, stepSec, _config.AttitudeQuantumSec);

            if (!(stepSec > 0))
            {
                break;
            }

            var endState = ShipDynamics.Step(
                state,
                model,
                timeSec,
                stepSec,
                _field,
                _config.AttitudeQuantumSec,
                _config.MinimumStepSec,
                _config.ManualThrottleRatePerSec,
                LiveGuidance(state, timeSec)).State;

            stepCount++;

            var endTimeSec = timeSec + stepSec;

            // Столкновение с телом карты (тикет 67): проверяется на каждом шаге, независимо от
            // тела сближения — обрываются и расчётная, и баллистическая линии. Интервал, на
            // котором траектория вошла в тело, сжимается делением пополам под-шагами той же
            // динамики; узел ставится в точку на радиусе, дальше линия не считается.
            if (ImpactAt(endState.Motion.PositionM, endTimeSec) is { } impact)
            {
                var lo = timeSec;
                var hi = endTimeSec;
                var impactState = endState;
                while (hi - lo > _config.EventToleranceSec)
                {
                    var midSec = lo + ((hi - lo) / 2);
                    var midState = ShipDynamics.Step(
                        state,
                        model,
                        timeSec,
                        midSec - timeSec,
                        _field,
                        _config.AttitudeQuantumSec,
                        _config.MinimumStepSec,
                        _config.ManualThrottleRatePerSec,
                        LiveGuidance(state, timeSec)).State;
                    if (ImpactAt(midState.Motion.PositionM, midSec) is not null)
                    {
                        hi = midSec;
                        impactState = midState;
                    }
                    else
                    {
                        lo = midSec;
                    }
                }

                state = impactState;
                timeSec = hi;
                AddNode(state, timeSec);
                cache.ImpactBody = impact;
                cache.Events.Add(new PredictedEvent
                {
                    Kind = PredictedEventKind.BodyImpact,
                    GameTimeSec = timeSec,
                    BodyId = impact.Id,
                    BodyName = impact.Name,
                    DistanceM = 0,
                });
                cache.CoveredUntilGameTimeSec = timeSec;
                stop = PredictionStop.BodyImpact;
                break;
            }

            var found = approachBody is null
                ? null
                : ClosestApproachEvent.Find(
                    state.Motion,
                    timeSec,
                    endState.Motion,
                    endTimeSec,
                    approachBody,
                    _bodyStateAt,
                    (sampleState, sampleStartSec, deltaSec) => ShipDynamics.Step(
                        state with { Motion = sampleState },
                        model,
                        sampleStartSec,
                        deltaSec,
                        _field,
                        _config.AttitudeQuantumSec,
                        _config.MinimumStepSec,
                        _config.ManualThrottleRatePerSec,
                        LiveGuidance(state, timeSec)).State.Motion,
                    _config.EventToleranceSec);

            // Событие, уже найденное на прошлом шаге, не записывается второй раз: правая граница
            // корня может дать смену знака ещё раз на микроскопическом удалении от узла.
            if (found is { } repeated
                && cache.Events.Count > 0
                && repeated.GameTimeSec - cache.Events[^1].GameTimeSec <= _config.EventToleranceSec)
            {
                found = null;
            }

            if (found is { } closest)
            {
                // Событие дробит шаг: состояние доводится до момента сближения той же динамикой,
                // поэтому узел прогноза и запасы в нём остаются согласованными.
                state = ShipDynamics.Step(
                    state,
                    model,
                    timeSec,
                    closest.GameTimeSec - timeSec,
                    _field,
                    _config.AttitudeQuantumSec,
                    _config.MinimumStepSec,
                    _config.ManualThrottleRatePerSec,
                    LiveGuidance(state, timeSec)).State;
                timeSec = closest.GameTimeSec;
                AddNode(state, timeSec);

                cache.Events.Add(new PredictedEvent
                {
                    Kind = PredictedEventKind.ClosestApproach,
                    GameTimeSec = closest.GameTimeSec,
                    BodyId = approachBody!.Id,
                    BodyName = approachBody.Name,
                    DistanceM = closest.DistanceM,
                });
            }
            else
            {
                state = endState;
                timeSec = endTimeSec;
                AddNode(state, timeSec);
            }

            cache.CoveredUntilGameTimeSec = timeSec;
        }

        cache.LastStop = stop;
        cache.LastStepCount = stepCount;
    }

    /// <summary>
    /// Скольжение кэша к текущему моменту: прошедшие узлы и события выбрасываются, первым узлом
    /// становится показанное состояние — то, от которого карта рисует линию. Будущие узлы
    /// удерживаются, поэтому хвост не переинтегрируется заново каждый кадр. Выделено из
    /// <c>Simulation.SlideShipForecastCache</c>, чтобы то же скольжение делал фоновый расчёт
    /// на своём кэше (тикет 52).
    /// </summary>
    public void Slide(ShipForecastCache cache, ShipState displayedState, double anchorGameTimeSec)
    {
        // Разом, а не по одному: RemoveAt(0) на списке из 200 000 узлов перетаскивает хвост
        // массива на каждый выброшенный узел — кадр тонет в memmove (тикет 42).
        int CountDrops(Func<int, double> timeAt, int total)
        {
            var dropCount = 0;
            while (dropCount < total && timeAt(dropCount) < anchorGameTimeSec - Simulation.TimeEpsilonValue)
            {
                dropCount++;
            }

            return dropCount;
        }

        var nodeDropCount = CountDrops(index => cache.Nodes[index].GameTimeSec, cache.Nodes.Count);
        if (nodeDropCount > 0)
        {
            cache.Nodes.RemoveRange(0, nodeDropCount);
        }

        var eventDropCount = CountDrops(index => cache.Events[index].GameTimeSec, cache.Events.Count);
        if (eventDropCount > 0)
        {
            cache.Events.RemoveRange(0, eventDropCount);
        }

        // Показанное состояние строится частичным шагом от границы и может немного расходиться
        // с узлом кэша: на якоре линия обязана начинаться точно с того, что видит игрок.
        // Рамка якоря — тело рамки кэша (тикет 93).
        var anchorNode = BuildNode(cache, displayedState, anchorGameTimeSec);
        if (cache.Nodes.Count == 0)
        {
            cache.Nodes.Add(anchorNode);
            // Всё прошлое выброшено: покрытие отныне только от якоря, старая величина отсылала
            // к выброшенным узлам.
            cache.CoveredUntilGameTimeSec = anchorGameTimeSec;
        }
        else if (cache.Nodes[0].GameTimeSec > anchorGameTimeSec + Simulation.TimeEpsilonValue)
        {
            cache.Nodes.Insert(0, anchorNode);
        }
        else
        {
            cache.Nodes[0] = anchorNode;
        }
    }

    /// <summary>
    /// Смена тела рамки: пересчитать относительные положения всех узлов по эфемеридам на время
    /// каждого узла. Траектория не переинтегрируется — меняется только система отсчёта рисунка
    /// (тикет 93: единственный механизм смены рамки).
    /// </summary>
    public void RebaseFrameBody(ShipForecastCache cache, EventBody frameBody)
    {
        if (cache.FrameBody == frameBody)
        {
            return;
        }

        for (var index = 0; index < cache.Nodes.Count; index++)
        {
            var node = cache.Nodes[index];
            cache.Nodes[index] = node with
            {
                FrameBodyId = frameBody.Id,
                RelativePositionM = RelativePosition(node.State.Motion.PositionM, frameBody, node.GameTimeSec),
            };
        }

        cache.FrameBody = frameBody;
    }

    /// <summary>
    /// Узел прогноза в теле рамки кэша (тикет 93: вся линия живёт в одной рамке). Используется
    /// якорем скольжения и рестарт-узлами после срезки хвоста.
    /// </summary>
    internal ShipPredictionNode BuildNode(ShipForecastCache cache, ShipState state, double timeSec)
    {
        return new ShipPredictionNode(
            timeSec,
            state,
            RelativePosition(state.Motion.PositionM, cache.FrameBody, timeSec),
            cache.FrameBody.Id);
    }

    /// <summary>
    /// Есть ли у корабля отложенные приказы — то, что расчётная линия учитывает, а баллистическая
    /// нет (тикет 58): маневр, ещё не доведённый до завершения, или активные команды поворота
    /// и автогашения ручного управления. Идущий прожиг маневра (фаза Burning) тоже даёт приказ:
    /// с тикетом 62 баллистическая линия во время прожига — чистый coast из текущего состояния,
    /// поэтому линии различны и расчётная рисуется. Поведение метода тикетом 62 не менялось.
    /// Геометрию линий не сравниваем: совпадение решается этим логическим критерием.
    /// </summary>
    internal static bool HasPlannedOrders(ShipState state) =>
        state.Maneuver is { Phase: not ManeuverPhase.Completed }
        || state.Manual is { TorqueCommand: not 0 } or { Damping: true };

    /// <summary>
    /// Состояние корабля без отложенных приказов — стартовое состояние баллистической линии
    /// (тикет 58, семантика тикета 62): чистый coast из текущей позиции, скорости и массы.
    /// Маневр выбрасывается во всех фазах, включая идущий прожиг (Burning), как и ручной
    /// двигатель с любым дросселем: баллистическая линия учитывает только ускорение, уже
    /// накопленное к моменту якоря, — линия рисуется так, будто тяга прекратилась на якоре.
    /// Скорость и запасы якоря при этом реальные, поэтому во время прожига линия гнётся
    /// постепенно, вслед за фактическим разгоном корабля.
    /// </summary>
    internal static ShipState StripPlannedOrders(ShipState state) =>
        state with { Maneuver = null, Manual = null };

    /// <summary>
    /// Тело рамки прогноза по якорному правилу (тикет 93) — доминирующее тело в точке корабля
    /// на момент якоря; правило общее с <see cref="DominantBodySearch"/>. В худшем случае это
    /// звезда, поэтому null не возвращается. Энергетического правила ухода нет: выбор рамки
    /// от энергии корабля не зависит.
    /// </summary>
    internal EventBody ChooseFrameBody(ShipState shipState, double gameTimeSec)
    {
        var found = DominantBodySearch.Find(
            _system, _ephemeris, _ephemerisOffsetSec, shipState.Motion.PositionM, gameTimeSec);
        return new EventBody(found.Id, found.Name, found.EphemerisIndex);
    }

    /// <summary>
    /// Тело рамки по идентификатору: звезда или тело карты системы. Неизвестный идентификатор —
    /// ошибка аргумента (тикет 93: явное тело рамки обязано существовать).
    /// </summary>
    internal EventBody ResolveFrameBody(string frameBodyId)
    {
        var star = _system.Star;
        if (string.Equals(star.Id, frameBodyId, StringComparison.Ordinal))
        {
            return new EventBody(star.Id, star.Name, EphemerisIndex: null);
        }

        for (var index = 0; index < _system.Bodies.Count; index++)
        {
            var definition = _system.Bodies[index];
            if (string.Equals(definition.Id, frameBodyId, StringComparison.Ordinal))
            {
                return new EventBody(definition.Id, definition.Name, index);
            }
        }

        throw new ArgumentException($"Forecast frame body not found: {frameBodyId}.");
    }

    /// <summary>Положение узла в системе отсчёта тела рамки на время этого узла.</summary>
    private Vec2 RelativePosition(Vec2 absolutePositionM, EventBody frameBody, double gameTimeSec) =>
        absolutePositionM - _bodyStateAt(frameBody, gameTimeSec).PositionM;

    /// <summary>
    /// Тело карты, в котором находится точка на момент (тикет 67): та же проверка, что у
    /// <c>Simulation.CollisionBodiesAt</c> — звезда в начале координат, тела из эфемерид.
    /// null — столкновения нет.
    /// </summary>
    private EventBody? ImpactAt(Vec2 positionM, double gameTimeSec)
    {
        var star = _system.Star;
        if (positionM.Length < star.RadiusM)
        {
            return new EventBody(star.Id, star.Name, EphemerisIndex: null);
        }

        var ephemerisTime = gameTimeSec + _ephemerisOffsetSec;
        for (var index = 0; index < _system.Bodies.Count; index++)
        {
            var definition = _system.Bodies[index];
            var distanceM = (positionM - _ephemeris.StateAt(index, ephemerisTime).PositionM).Length;
            if (distanceM < definition.RadiusM)
            {
                return new EventBody(definition.Id, definition.Name, index);
            }
        }

        return null;
    }

    /// <summary>
    /// Перевести маневр на фазу, которая наступает на границе шага. Мир делает то же самое
    /// в <c>Simulation.HandleManeuverBoundaries</c>; события и предупреждения прогнозу не нужны.
    /// Выравнивание спрашивается только у общего предиката <see cref="BurnGuidance.IsAlignedToManeuver"/>
    /// — расхождение копий машин недопустимо (тикет 89, п. 5).
    /// </summary>
    private static ShipState AdvanceManeuverBoundary(ShipState state, ShipModel model, double timeSec, BurnGuidance liveGuidance)
    {
        if (state.Maneuver is not { } maneuver)
        {
            return state;
        }

        var phase = maneuver.Phase;
        var startTimeSec = maneuver.StartTimeSec;
        var changed = false;

        if (phase == ManeuverPhase.Waiting && maneuver.TurnStartTimeSec <= timeSec + 1e-9)
        {
            phase = ManeuverPhase.Turning;
            changed = true;
        }

        if (phase == ManeuverPhase.Turning
            && BurnGuidance.IsAlignedToManeuver(maneuver, state, liveGuidance))
        {
            phase = ManeuverPhase.Holding;
            startTimeSec = Math.Max(maneuver.OrderTimeSec, timeSec);
            changed = true;
        }

        if (maneuver.Kind == ManeuverKind.Burn
            && phase is ManeuverPhase.Turning or ManeuverPhase.Holding
            && startTimeSec <= timeSec + 1e-9
            && BurnGuidance.IsAlignedToManeuver(maneuver, state, liveGuidance))
        {
            phase = ManeuverPhase.Burning;
            changed = true;
        }

        if (!changed)
        {
            return state;
        }

        return state with
        {
            Maneuver = maneuver with { Phase = phase, StartTimeSec = startTimeSec },
        };
    }

    /// <summary>
    /// Живая цель наведения для шага прогноза (тикет 89): угол планетоцентрической скорости
    /// относительно доминирующего тела — по общему с миром правилу <see cref="DominantBodySearch"/>,
    /// без правила ухода на звезду (<c>ChooseFrameBody</c> — рамка рисования, а не наведения:
    /// смена тела рамки на отлётном прожиге иначе ломала бы согласованность с исполнением).
    /// Само решение «живая или застывшая» — общий шов <see cref="BurnGuidance.Resolve"/>.
    /// </summary>
    private BurnGuidance LiveGuidance(ShipState state, double timeSec)
    {
        var bodyState = DominantBodySearch.Find(
            _system, _ephemeris, _ephemerisOffsetSec, state.Motion.PositionM, timeSec).State;
        return BurnGuidance.Resolve(state.Maneuver, state.Motion, bodyState);
    }

    /// <summary>Ближайшая смена фазы маневра; дальше шаг дробить незачем. +∞ — событий нет.</summary>
    private static double NextManeuverEventSec(ShipState state, ShipModel model, double timeSec)
    {
        if (state.Maneuver is not { } maneuver)
        {
            return double.PositiveInfinity;
        }

        var next = double.PositiveInfinity;
        switch (maneuver.Phase)
        {
            case ManeuverPhase.Waiting:
                next = maneuver.TurnStartTimeSec;
                break;

            case ManeuverPhase.Turning:
                if (maneuver.Kind == ManeuverKind.Burn)
                {
                    next = maneuver.StartTimeSec;
                }

                break;

            case ManeuverPhase.Holding:
                if (maneuver.Kind == ManeuverKind.Burn)
                {
                    next = maneuver.StartTimeSec;
                }

                break;

            case ManeuverPhase.Burning:
                var timeToTargetSec = model.BurnTimeForDeltaVMS(state, maneuver.DeltaVRemainingMS, maneuver.Throttle);
                if (timeToTargetSec > 0)
                {
                    next = timeSec + timeToTargetSec;
                }

                var massFlowKgPerSec = model.MainMassFlowKgPerSecAt(maneuver.Throttle);
                if (massFlowKgPerSec > 0)
                {
                    var timeToFuelSec = model.MainPropellantKg(state) / massFlowKgPerSec;
                    if (timeToFuelSec > 0)
                    {
                        next = Math.Min(next, timeSec + timeToFuelSec);
                    }
                }

                break;
        }

        return next > timeSec + 1e-9 ? next : double.PositiveInfinity;
    }
}
