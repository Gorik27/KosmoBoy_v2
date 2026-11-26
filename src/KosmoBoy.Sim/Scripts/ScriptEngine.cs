using Python.Runtime;

namespace KosmoBoy.Sim;

/// <summary>
/// Типизированный мост над питоновским движковым кодом (<see cref="ScriptBootstrap"/>): каждое
/// обращение к интерпретатору идёт через его функции, между границами данные ходят JSON-строками.
/// Все методы вызываются строго под GIL.
/// </summary>
internal static class ScriptEngine
{
    /// <summary>Скомпилировать программу со сканом импортов; ошибка загрузки — PythonException.</summary>
    public static PyDict LoadProgram(string code, string fileName)
    {
        using var result = ScriptRuntime.Engine.Get("load_program").Invoke(Py(code), Py(fileName));
        return new PyDict(result);
    }

    /// <summary>Имена, записываемые в глобалы через <c>global</c> (предупреждение о не-сохраняемости).</summary>
    public static IReadOnlyList<string> ScanGlobalWrites(string code, string fileName)
    {
        using var result = ScriptRuntime.Engine.Get("scan_global_writes").Invoke(Py(code), Py(fileName));
        return ToStringList(result);
    }

    /// <summary>Снимок глобальных привязок программы (имя → id объекта) для контроля мутаций.</summary>
    public static string BindingsSnapshot(PyDict globals) =>
        ScriptRuntime.Engine.Get("bindings_snapshot").Invoke(globals).ToString()!;

    /// <summary>Имена глобалов, изменившиеся или исчезнувшие относительно снимка.</summary>
    public static IReadOnlyList<string> ChangedBindings(PyDict globals, string snapshotJson)
    {
        using var result = ScriptRuntime.Engine.Get("changed_bindings").Invoke(globals, Py(snapshotJson));
        using var changed = result.GetItem("changed");
        using var removed = result.GetItem("removed");
        return [.. ToStringList(changed), .. ToStringList(removed)];
    }

    /// <summary>Создать контекст программы с картиной мира и пустым состоянием.</summary>
    public static PyObject BuildContext(string pictureJson) =>
        ScriptRuntime.Engine.Get("build_ctx").Invoke(Py(pictureJson))!;

    /// <summary>Положить свежую картину мира в контекст (сбрасывает накопленные приказы и лог).</summary>
    public static void SetPicture(PyObject context, string pictureJson) =>
        ScriptRuntime.Engine.Get("set_picture").Invoke(context, Py(pictureJson)).Dispose();

    /// <summary>Положить текущее событие в контекст программы.</summary>
    public static void SetEvent(PyObject context, string eventJson) =>
        ScriptRuntime.Engine.Get("set_event").Invoke(context, Py(eventJson)).Dispose();

    /// <summary>Забрать приказы и записи журнала: JSON {"orders": [...], "log": [...]}.</summary>
    public static string DrainContext(PyObject context) =>
        ScriptRuntime.Engine.Get("drain_to_json").Invoke(context).ToString()!;

    /// <summary>Состояние ctx.state → JSON; значения вне JSON уходят в список dropped.</summary>
    public static string StateToJson(PyObject stateDict) =>
        ScriptRuntime.Engine.Get("state_to_json").Invoke(stateDict).ToString()!;

    /// <summary>Загрузить сохранённое состояние обратно в ctx.state.</summary>
    public static void StateFromJson(PyObject stateDict, string json) =>
        ScriptRuntime.Engine.Get("state_from_json").Invoke(stateDict, Py(json)).Dispose();

    /// <summary>Вызвать хук под бюджетом инструкций; итог — JSON-строка статуса (движковый код).
    /// extraArgsJson — JSON-список позиционных аргументов после ctx, пустая строка — без них (тикет 88).</summary>
    public static string CallHook(PyObject hook, PyObject context, long budget, string extraArgsJson = "")
    {
        using var extra = new PyString(extraArgsJson);
        return ScriptRuntime.Engine.Get("call_hook").Invoke(hook, context, new PyInt(budget), extra).ToString()!;
    }

    /// <summary>Добавить каталог библиотек программ в sys.path (путь даёт клиент, тикет 88).</summary>
    public static void AddLibraryPath(string directory) =>
        ScriptRuntime.Engine.Get("add_library_path").Invoke(Py(directory)).Dispose();

    private static PyObject Py(string value) => new PyString(value);

    private static IReadOnlyList<string> ToStringList(PyObject list) =>
        list.As<string[]>() ?? [];
}
