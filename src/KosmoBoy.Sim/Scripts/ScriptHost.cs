using System.Text.Json;
using System.Text.Json.Nodes;
using Python.Runtime;

namespace KosmoBoy.Sim;

/// <summary>
/// Хост программ борткомпьютера (тикет 31). Программа — модуль Python с хуками on_start/on_event;
/// хост вызывает их на границах шага, передаёт картину мира через ctx (проекция Observe — чужих
/// истинных положений в ней нет по построению) и отдаёт приказы в мир через публичный Submit.
/// Состояние программ — только ctx.state: C# владеет им между вызовами и прогоняет через
/// JSON-границу, всё остальное не сохраняется (с предупреждением). Исчерпание бюджета инструкций
/// и ошибка хука останавливают программу с записью в журнал, прогон продолжается.
/// Будильники и тики (тикет 88) — подсистема хоста: заявки приходят через ctx тем же путём,
/// что и приказы; будильник — точное событие (шаг дробится под его момент, ускорение времени
/// останавливается), тик — периодический вызов на границах шага без дробления.
/// </summary>
public sealed class ScriptHost
{
    /// <summary>Карта видов событий мира в события программ (тикет 09 § 4, тикет 31).</summary>
    private static readonly Dictionary<SimEventKind, string> EventKindMap = new()
    {
        [SimEventKind.TrackDetected] = "contact_acquired",
        [SimEventKind.TrackLost] = "contact_lost",
        [SimEventKind.BurnStarted] = "burn_started",
        [SimEventKind.BurnCompleted] = "burn_ended",
        [SimEventKind.TankJettisoned] = "tank_jettisoned",
        [SimEventKind.ResourceExhausted] = "rcs_empty",
    };

    /// <summary>Виды приказов, доступные программам в этой версии (остальные — тикет 32).</summary>
    private static readonly Dictionary<string, OrderKind> OrderKindMap = new()
    {
        ["burn"] = OrderKind.Burn,
        ["attitude"] = OrderKind.Attitude,
        ["sensors"] = OrderKind.Sensors,
        ["ecm"] = OrderKind.Ecm,
        ["decoys"] = OrderKind.Decoys,
        ["jettison"] = OrderKind.Jettison,
        ["tank_order"] = OrderKind.TankOrder,
    };

    /// <summary>Причина остановки программы погибшего корабля (тикет 09 § 7).</summary>
    private const string DestroyedMessage = "Отказ борткомпьютера: корабль уничтожен, программа остановлена.";

    private readonly Simulation _simulation;
    private readonly SimulationConfig _config;
    private readonly List<ScriptProgram> _programs = [];
    private readonly List<ScriptLogEntry> _log = [];
    private int _drainedLogCount;

    public ScriptHost(Simulation simulation, SimulationConfig config)
    {
        _simulation = simulation;
        _config = config;
    }

    /// <summary>Программы, загруженные в этом мире.</summary>
    public IReadOnlyList<ScriptProgramInfo> Programs =>
        [.. _programs.Select(program => new ScriptProgramInfo(program.Side, program.Name, program.Stopped))];

    /// <summary>
    /// Загрузить программу на сторону. Вызывать на границе шага; после загрузки вызывается on_start.
    /// libraryDirectory — путь к каталогу библиотек программ (scripts/lib, тикет 88): клиент находит
    /// его сам, ядро файловую систему не читает. Ошибка компиляции, запрещённый импорт или ошибка
    /// хука — программа не работает, прогон живёт.
    /// </summary>
    public ScriptAttachment Attach(SideId side, ScriptSource source, string? libraryDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(source);

        using var gil = Py.GIL();
        var warnings = new List<string>();
        try
        {
            if (libraryDirectory is not null)
            {
                ScriptEngine.AddLibraryPath(libraryDirectory);
            }

            var globals = ScriptEngine.LoadProgram(source.Code, source.FileName);
            var globalWrites = ScriptEngine.ScanGlobalWrites(source.Code, source.FileName);
            if (globalWrites.Count > 0)
            {
                warnings.Add(OutsideStateWarning(globalWrites));
            }

            var context = ScriptEngine.BuildContext(
                ScriptPictureJson.From(_simulation.Observe(side)));

            var program = new ScriptProgram
            {
                Side = side,
                Name = source.Name,
                FileName = source.FileName,
                Globals = globals,
                Context = context,
                OnStart = TakeDefinition(globals, "on_start"),
                OnEvent = TakeDefinition(globals, "on_event"),
                OnAlarm = TakeDefinition(globals, "on_alarm"),
                OnTick = TakeDefinition(globals, "on_tick"),
                BindingsSnapshot = ScriptEngine.BindingsSnapshot(globals),
            };
            program.WarnedBindings.UnionWith(globalWrites);
            _programs.Add(program);

            if (program.OnStart is { } onStart)
            {
                InvokeHook(program, onStart, _simulation.GameTimeSec);
            }

            return new ScriptAttachment { Loaded = true, Warnings = warnings };
        }
        catch (PythonException exception)
        {
            var error = FormatPythonError(exception);
            Record(_simulation.GameTimeSec, source.Name, ScriptLogLevel.Error, "Ошибка загрузки:\n" + error);
            return new ScriptAttachment { Error = error, Warnings = warnings };
        }
    }

    /// <summary>
    /// Граница шага: доставить программам события мира (накопленные с прошлого вызова),
    /// сработавшие будильники и подоспевшие тики (тикет 88). Возвращает истину, если сработал
    /// хотя бы один будильник, — для ядра это причина остановить продвижение времени
    /// (AdvanceStop.Alarm). Программа погибшего корабля останавливается
    /// («отказ борткомпьютера», тикет 09 § 7).
    /// </summary>
    public bool RunBoundaryHooks(IReadOnlyList<SimEvent> timeline)
    {
        using var gil = Py.GIL();
        var alarmFired = false;
        foreach (var program in _programs)
        {
            if (program.Stopped || StopIfDestroyed(program, _simulation.GameTimeSec))
            {
                continue;
            }

            DeliverProgramEvents(program, timeline);
            if (program.Stopped)
            {
                continue;
            }

            alarmFired |= FireDueAlarms(program);
            if (program.Stopped)
            {
                continue;
            }

            FireDueTick(program);
        }

        return alarmFired;
    }

    /// <summary>
    /// Момент ближайшего будильника позже границы (тикет 88): ядро дробит шаг под точное
    /// событие. null — ждущих будильников нет. Читает только C#-состояние, интерпретатор
    /// не трогает — вызывается из ядра вне хуков.
    /// </summary>
    public double? NextAlarmSec(double boundarySec)
    {
        double? next = null;
        foreach (var program in _programs)
        {
            if (program.Stopped)
            {
                continue;
            }

            foreach (var alarm in program.Alarms)
            {
                if (alarm.TimeSec > boundarySec + Simulation.TimeEpsilonValue
                    && (next is null || alarm.TimeSec < next))
                {
                    next = alarm.TimeSec;
                }
            }
        }

        return next;
    }

    /// <summary>Объявленное состояние расписаний программ для снимка мира (§ 13 спеки, тикет 88).</summary>
    public IReadOnlyList<ScriptProgramScheduleSnapshot> ScheduleSnapshot() =>
        [.. _programs.Select(program => new ScriptProgramScheduleSnapshot
        {
            Name = program.Name,
            Side = program.Side,
            Stopped = program.Stopped,
            Alarms = [.. program.Alarms
                .OrderBy(alarm => alarm.TimeSec)
                .ThenBy(alarm => alarm.Name, StringComparer.Ordinal)],
            TickPeriodSec = program.TickPeriodSec,
            LastTickSec = program.LastTickSec,
        })];

    /// <summary>События мира одной программе: на каждое — свежая картина и вызов on_event.</summary>
    private void DeliverProgramEvents(ScriptProgram program, IReadOnlyList<SimEvent> timeline)
    {
        var cursor = program.EventCursor;
        program.EventCursor = timeline.Count;
        if (program.OnEvent is null)
        {
            return;
        }

        var pending = new List<SimEvent>();
        for (var index = cursor; index < timeline.Count; index++)
        {
            var worldEvent = timeline[index];
            if (worldEvent.Side != program.Side
                || !EventKindMap.TryGetValue(worldEvent.Kind, out var scriptKind))
            {
                continue;
            }

            // ResourceExhausted приходит и от маршевого топлива; в закрытом списке событий
            // программ (тикет 09 § 4) есть только исчерпание RCS — чужое сюда не отдаём.
            if (worldEvent.Kind == SimEventKind.ResourceExhausted
                && !(worldEvent.Message?.StartsWith("RCS", StringComparison.Ordinal) ?? false))
            {
                continue;
            }

            pending.Add(worldEvent);
        }

        foreach (var worldEvent in pending)
        {
            if (StopIfDestroyed(program, worldEvent.GameTimeSec))
            {
                break;
            }

            InvokeHookGuarded(
                program,
                program.OnEvent,
                worldEvent.GameTimeSec,
                new JsonObject
                {
                    ["kind"] = EventKindMap[worldEvent.Kind],
                    ["time"] = worldEvent.GameTimeSec,
                    ["message"] = worldEvent.Message,
                }.ToJsonString());

            if (program.Stopped)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Сработавшие будильники программы (тикет 88): снять со расписания, записать в журнал боя
    /// и вызвать on_alarm(ctx, имя) на точной границе. Возвращает истину, если будильник сработал.
    /// </summary>
    private bool FireDueAlarms(ScriptProgram program)
    {
        if (program.Alarms.Count == 0)
        {
            return false;
        }

        var due = program.Alarms
            .Where(alarm => alarm.TimeSec <= _simulation.GameTimeSec + Simulation.TimeEpsilonValue)
            .OrderBy(alarm => alarm.TimeSec)
            .ThenBy(alarm => alarm.Name, StringComparer.Ordinal)
            .ToList();
        var fired = false;
        foreach (var alarm in due)
        {
            program.Alarms.Remove(alarm);
            fired = true;
            _simulation.EmitScriptEvent(
                SimEventKind.Alarm,
                program.Side,
                OrderKind.Alarm,
                $"Будильник «{alarm.Name}» программы «{program.Name}» сработал.");
            if (program.OnAlarm is null || StopIfDestroyed(program, _simulation.GameTimeSec))
            {
                continue;
            }

            InvokeHookGuarded(
                program,
                program.OnAlarm,
                _simulation.GameTimeSec,
                new JsonObject
                {
                    ["kind"] = "alarm",
                    ["time"] = alarm.TimeSec,
                    ["name"] = alarm.Name,
                }.ToJsonString(),
                new JsonArray(alarm.Name).ToJsonString());

            if (program.Stopped)
            {
                break;
            }
        }

        return fired;
    }

    /// <summary>
    /// Подоспевший тик программы (тикет 88): on_tick(ctx, dt) на границе шага без дробления.
    /// Эффективный период — ScriptTicks.EffectivePeriodSec; dt — игровое время с прошлого тика.
    /// </summary>
    private void FireDueTick(ScriptProgram program)
    {
        if (program.OnTick is null || program.TickPeriodSec is not { } period)
        {
            return;
        }

        var boundary = _simulation.GameTimeSec;
        if (program.LastTickSec is not { } last)
        {
            // Инвариант заявки сломан (восстановление мимо RegisterTick и т.п.): отказ
            // с записью — молчаливых пропусков нет; отсчёт периода начнётся с этой границы.
            Record(
                boundary,
                program.Name,
                ScriptLogLevel.Warning,
                "Тики заявлены, но момент прошлого тика не установлен — отсчёт периода начнётся с текущей границы.");
            program.LastTickSec = boundary;
            return;
        }

        var effective = ScriptTicks.EffectivePeriodSec(period, _simulation.ScriptTickWarpMultiplier);
        if (boundary + Simulation.TimeEpsilonValue < last + effective)
        {
            return;
        }

        program.LastTickSec = boundary;
        if (StopIfDestroyed(program, boundary))
        {
            return;
        }

        InvokeHookGuarded(
            program,
            program.OnTick,
            boundary,
            extraArgsJson: new JsonArray(boundary - last).ToJsonString());
    }

    /// <summary>Журнал программ, накопившийся после прошлого вызова.</summary>
    public IReadOnlyList<ScriptLogEntry> DrainLog()
    {
        if (_drainedLogCount >= _log.Count)
        {
            return [];
        }

        var batch = _log.GetRange(_drainedLogCount, _log.Count - _drainedLogCount).ToArray();
        _drainedLogCount = _log.Count;
        return batch;
    }

    /// <summary>Программа по имени — шов для тестов (состояние — внутренние данные хоста).</summary>
    internal ScriptProgram? ProgramForTests(string name) =>
        _programs.FirstOrDefault(program => program.Name == name);

    private static PyObject? TakeDefinition(PyDict globals, string name)
    {
        try
        {
            return globals.GetItem(name);
        }
        catch (PythonException)
        {
            // KeyError: хук с таким именем в программе не определён.
            return null;
        }
    }

    private bool IsShipDestroyed(SideId side) =>
        _simulation.Observe(side).OwnShip is { } ship && ship.State.Destroyed;

    /// <summary>Погибший корабль останавливает программу (тикет 09 § 7). Истина — если остановлена сейчас.</summary>
    private bool StopIfDestroyed(ScriptProgram program, double gameTimeSec)
    {
        if (!IsShipDestroyed(program.Side))
        {
            return false;
        }

        StopProgram(program, gameTimeSec, DestroyedMessage);
        return true;
    }

    /// <summary>
    /// Свежая картина, событие (если задано) и вызов хука под охраной: сбой интерфейса хоста
    /// (не хука — тот ловит движковый код) останавливает программу, мир и прогон не страдают.
    /// </summary>
    private void InvokeHookGuarded(
        ScriptProgram program,
        PyObject hook,
        double gameTimeSec,
        string? eventJson = null,
        string extraArgsJson = "")
    {
        try
        {
            ScriptEngine.SetPicture(
                program.Context,
                ScriptPictureJson.From(_simulation.Observe(program.Side)));
            if (eventJson is not null)
            {
                ScriptEngine.SetEvent(program.Context, eventJson);
            }

            InvokeHook(program, hook, gameTimeSec, extraArgsJson);
        }
        catch (PythonException exception)
        {
            StopProgram(
                program,
                gameTimeSec,
                "Программа остановлена: сбой хоста скриптов.\n" + FormatPythonError(exception));
        }
    }

    private void InvokeHook(ScriptProgram program, PyObject hook, double gameTimeSec, string extraArgsJson = "")
    {
        var resultJson = ScriptEngine.CallHook(hook, program.Context, _config.ScriptHookBudgetInstructions, extraArgsJson);
        var result = JsonNode.Parse(resultJson)!.AsObject();
        var status = result["status"]!.GetValue<string>();

        // Накопленное даже от частично исполненного хука — законный вклад в мир.
        // Сначала журнал и приказы хука, потом запись об остановке: порядок строк в журнале.
        ProcessContext(program, gameTimeSec);

        if (status == "budget")
        {
            var used = result["used"]!.GetValue<long>();
            StopProgram(
                program,
                gameTimeSec,
                $"Программа остановлена: превышен бюджет инструкций ({used}).");
        }
        else if (status == "error")
        {
            StopProgram(
                program,
                gameTimeSec,
                "Программа остановлена: ошибка в хуке.\n" + result["traceback"]!.GetValue<string>());
        }
    }

    private void StopProgram(ScriptProgram program, double gameTimeSec, string message)
    {
        if (program.Stopped)
        {
            return;
        }

        program.Stopped = true;
        Record(gameTimeSec, program.Name, ScriptLogLevel.Error, message);
    }

    /// <summary>Забрать приказы и журнал из контекста, прогнать state через JSON-границу.</summary>
    private void ProcessContext(ScriptProgram program, double gameTimeSec)
    {
        var payload = JsonNode.Parse(ScriptEngine.DrainContext(program.Context))!.AsObject();

        if (payload["log"] is JsonArray logEntries)
        {
            foreach (var entry in logEntries)
            {
                Record(
                    gameTimeSec,
                    program.Name,
                    ScriptLogLevel.Log,
                    entry!.GetValue<string>());
            }
        }

        if (payload["orders"] is JsonArray orders)
        {
            foreach (var entry in orders)
            {
                SubmitOrder(program, entry!.AsObject(), gameTimeSec);
            }
        }

        using var stateDict = program.Context.GetAttr("state");
        var statePayload = JsonNode.Parse(ScriptEngine.StateToJson(stateDict))!.AsObject();
        if (statePayload["dropped"] is JsonArray dropped && dropped.Count > 0)
        {
            var names = dropped
                .Select(node => node!.GetValue<string>())
                .Distinct()
                .ToArray();
            var message = "Часть состояния не сохранится (значения вне JSON): " + string.Join(", ", names) + ".";
            if (program.WarnedDrops.Add(message))
            {
                Record(gameTimeSec, program.Name, ScriptLogLevel.Warning, message);
            }
        }

        // C# — владелец состояния: после каждого вызова хука чистим питоновский dict
        // и кладём только то, что прошло JSON-границу (тикет 09 § 5).
        var state = statePayload["state"]!.AsObject();
        ScriptEngine.StateFromJson(stateDict, state.ToJsonString());
        program.State = state;

        CollectBindingWarnings(program, gameTimeSec);
    }

    private void SubmitOrder(ScriptProgram program, JsonObject entry, double gameTimeSec)
    {
        var kindName = entry["kind"]!.GetValue<string>();

        // Заявки расписания (тикет 88) идут через ctx тем же путём, что приказы, но живут
        // в хосте, а не в общей очереди приказов: будильник — точное событие ядра, тик —
        // периодический вызов без дробления шага.
        switch (kindName)
        {
            case "alarm":
                RegisterAlarm(program, entry, gameTimeSec);
                return;
            case "cancel_alarm":
                CancelAlarm(program, entry, gameTimeSec);
                return;
            case "tick":
                RegisterTick(program, entry, gameTimeSec);
                return;
        }

        if (!OrderKindMap.TryGetValue(kindName, out var kind))
        {
            Record(
                gameTimeSec,
                program.Name,
                ScriptLogLevel.Warning,
                $"Неизвестный вид приказа «{kindName}»: приказ пропущен.");
            return;
        }

        var atGameTime = entry["at"] is { } atNode && atNode.GetValueKind() != JsonValueKind.Null
            ? (double?)atNode.GetValue<double>()
            : null;
        var arguments = entry["args"] is { } argsNode && argsNode.GetValueKind() != JsonValueKind.Null
            ? JsonNode.Parse(argsNode.ToJsonString())!.AsObject()
            : null;

        // Своя копия аргументов: парсер и очередь приказов могут свободно владеть узлом.
        var order = new Order
        {
            Kind = kind,
            Side = program.Side,
            AtGameTimeSec = atGameTime,
            Arguments = arguments,
        };
        _simulation.Submit(order);
    }

    /// <summary>Заявка будильника (тикет 88): поставить, заменить по имени или отказать с записью.</summary>
    private void RegisterAlarm(ScriptProgram program, JsonObject entry, double gameTimeSec)
    {
        var name = entry["args"]?["name"]?.GetValue<string>();
        var at = entry["at"] is { } atNode && atNode.GetValueKind() == JsonValueKind.Number
            ? atNode.GetValue<double>()
            : double.NaN;

        // До отказа «неверное имя или время» не должно доходить: типы проверяет ctx.alarm.
        // Защита на границе JSON: отказ с записью, а не падение прогона.
        if (string.IsNullOrEmpty(name) || !double.IsFinite(at))
        {
            RefuseSchedule(
                program,
                gameTimeSec,
                OrderKind.Alarm,
                "Будильник не поставлен: неверное имя или время заявки.");
            return;
        }

        if (at <= gameTimeSec + Simulation.TimeEpsilonValue)
        {
            RefuseSchedule(
                program,
                gameTimeSec,
                OrderKind.Alarm,
                $"Будильник «{name}» не поставлен: время в прошлом или на текущей границе.");
            return;
        }

        program.Alarms.RemoveAll(pending => pending.Name == name);
        program.Alarms.Add(new ScriptAlarmSnapshot { Name = name, TimeSec = at });
        Record(gameTimeSec, program.Name, ScriptLogLevel.Log, $"Будильник «{name}» поставлен на {FormatSeconds(at)} с.");
    }

    /// <summary>Снятие будильника (тикет 88): снять с расписания; неизвестное имя — отказ с записью.</summary>
    private void CancelAlarm(ScriptProgram program, JsonObject entry, double gameTimeSec)
    {
        var name = entry["args"]?["name"]?.GetValue<string>();
        if (string.IsNullOrEmpty(name))
        {
            RefuseSchedule(program, gameTimeSec, OrderKind.CancelAlarm, "Будильник не снят: неверное имя заявки.");
            return;
        }

        if (program.Alarms.RemoveAll(pending => pending.Name == name) == 0)
        {
            RefuseSchedule(
                program,
                gameTimeSec,
                OrderKind.CancelAlarm,
                $"Будильник «{name}» не снят: уже сработал или не ставился.");
            return;
        }

        Record(gameTimeSec, program.Name, ScriptLogLevel.Log, $"Будильник «{name}» снят.");
    }

    /// <summary>Заявка тика (тикет 88): период клампится снизу 0,25 с; заявка без периода отменяет тики.</summary>
    private void RegisterTick(ScriptProgram program, JsonObject entry, double gameTimeSec)
    {
        var periodNode = entry["args"]?["period"];
        if (periodNode is null || periodNode.GetValueKind() != JsonValueKind.Number)
        {
            Record(gameTimeSec, program.Name, ScriptLogLevel.Log, "Тики отменены.");
            program.TickPeriodSec = null;
            return;
        }

        var period = periodNode.GetValue<double>();
        if (!double.IsFinite(period) || period <= 0)
        {
            // До этого не должно доходить: период проверяет ctx.tick.
            Record(
                gameTimeSec,
                program.Name,
                ScriptLogLevel.Warning,
                $"Тики не заявлены: период {FormatSeconds(period)} с вне допустимых (нужен конечный положительный).");
            return;
        }

        var clamped = ScriptTicks.ClampPeriodSec(period);
        if (program.TickPeriodSec is null || program.TickPeriodSec != clamped)
        {
            // Смена периода — новый цикл тиков от текущей границы. Повторная заявка того же
            // периода фазу не сбрасывает: иначе программа, перезаказывающая тик в каждом
            // тике, никогда бы их не дождалась.
            program.LastTickSec = gameTimeSec;
        }

        program.TickPeriodSec = clamped;
        Record(
            gameTimeSec,
            program.Name,
            ScriptLogLevel.Log,
            clamped == period
                ? $"Тики заявлены: период {FormatSeconds(clamped)} с."
                : $"Тики заявлены: период {FormatSeconds(period)} с поднят до нижней границы {FormatSeconds(clamped)} с.");
    }

    /// <summary>Отказ заявки расписания: предупреждение в журнале программы и запись в журнале боя.</summary>
    private void RefuseSchedule(ScriptProgram program, double gameTimeSec, OrderKind kind, string message)
    {
        Record(gameTimeSec, program.Name, ScriptLogLevel.Warning, message);
        _simulation.EmitScriptEvent(SimEventKind.OrderRejected, program.Side, kind, message);
    }

    private static string FormatSeconds(double value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Предупредить о глобалах, изменённых программой в обход ctx.state.</summary>
    private void CollectBindingWarnings(ScriptProgram program, double gameTimeSec)
    {
        if (program.BindingsSnapshot is null)
        {
            return;
        }

        var changed = ScriptEngine.ChangedBindings(program.Globals, program.BindingsSnapshot)
            .Where(name => !name.StartsWith("__", StringComparison.Ordinal))
            .ToArray();
        var fresh = changed
            .Where(name => !program.WarnedBindings.Contains(name))
            .ToArray();
        if (fresh.Length == 0)
        {
            return;
        }

        program.WarnedBindings.UnionWith(fresh);
        Record(gameTimeSec, program.Name, ScriptLogLevel.Warning, OutsideStateWarning(fresh));
    }

    private static string OutsideStateWarning(System.Collections.Generic.IReadOnlyCollection<string> names) =>
        "Состояние вне ctx.state не сохраняется между вызовами: имена " + string.Join(", ", names) + ".";

    private void Record(double gameTimeSec, string program, ScriptLogLevel level, string message) =>
        _log.Add(new ScriptLogEntry
        {
            GameTimeSec = gameTimeSec,
            Program = program,
            Level = level,
            Message = message,
        });

    private static string FormatPythonError(PythonException exception)
    {
        var message = exception.Message.TrimEnd();
        var trace = exception.StackTrace?.Trim();
        return string.IsNullOrEmpty(trace) ? message : message + "\n" + trace;
    }
}

/// <summary>Сводка о программе для клиентов без доступа к интерпретатору.</summary>
public readonly record struct ScriptProgramInfo(SideId Side, string Name, bool Stopped);
