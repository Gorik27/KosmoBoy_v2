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
    /// Ошибка компиляции, запрещённый импорт или ошибка хука — программа не работает, прогон живёт.
    /// </summary>
    public ScriptAttachment Attach(SideId side, ScriptSource source)
    {
        ArgumentNullException.ThrowIfNull(source);

        using var gil = Py.GIL();
        var warnings = new List<string>();
        try
        {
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
    /// Доставить программам события мира, накопившиеся с прошлого вызова: на каждое событие —
    /// свежая картина и вызов on_event. Программа погибшего корабля останавливается
    /// («отказ борткомпьютера», тикет 09 § 7).
    /// </summary>
    public void DeliverEvents(IReadOnlyList<SimEvent> timeline)
    {
        using var gil = Py.GIL();
        foreach (var program in _programs)
        {
            var cursor = program.EventCursor;
            program.EventCursor = timeline.Count;
            if (program.Stopped || program.OnEvent is null)
            {
                continue;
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
                if (IsShipDestroyed(program.Side))
                {
                    StopProgram(program, worldEvent.GameTimeSec, "Отказ борткомпьютера: корабль уничтожен, программа остановлена.");
                    break;
                }

                try
                {
                    ScriptEngine.SetPicture(
                        program.Context,
                        ScriptPictureJson.From(_simulation.Observe(program.Side)));
                    ScriptEngine.SetEvent(
                        program.Context,
                        new JsonObject
                        {
                            ["kind"] = EventKindMap[worldEvent.Kind],
                            ["time"] = worldEvent.GameTimeSec,
                            ["message"] = worldEvent.Message,
                        }.ToJsonString());
                    InvokeHook(program, program.OnEvent, worldEvent.GameTimeSec);
                }
                catch (PythonException exception)
                {
                    // Сбой интерфейса хоста (не хука — тот ловит движковый код): программа
                    // останавливается, мир и прогон не страдают.
                    StopProgram(
                        program,
                        worldEvent.GameTimeSec,
                        "Программа остановлена: сбой хоста скриптов.\n" + FormatPythonError(exception));
                    break;
                }

                if (program.Stopped)
                {
                    break;
                }
            }
        }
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

    private void InvokeHook(ScriptProgram program, PyObject hook, double gameTimeSec)
    {
        var resultJson = ScriptEngine.CallHook(hook, program.Context, _config.ScriptHookBudgetInstructions);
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
