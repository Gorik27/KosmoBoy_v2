using System.Text.Json.Nodes;
using Python.Runtime;

namespace KosmoBoy.Sim;

/// <summary>Загруженная программа одного борткомпьютера.</summary>
internal sealed class ScriptProgram
{
    public required SideId Side { get; init; }

    public required string Name { get; init; }

    public required string FileName { get; init; }

    /// <summary>Глобалы программы — словарь, в котором жив модуль.</summary>
    public required PyDict Globals { get; init; }

    /// <summary>Контекст последнего вызова хука (картина, событие, приказы, state).</summary>
    public required PyObject Context { get; init; }

    public PyObject? OnStart { get; init; }

    public PyObject? OnEvent { get; init; }

    /// <summary>Авторитетное состояние программы: C# владеет им между вызовами хуков.</summary>
    public JsonObject State { get; set; } = [];

    /// <summary>Снимок глобальных привязок на момент загрузки (JSON).</summary>
    public string? BindingsSnapshot { get; set; }

    /// <summary>Имена глобалов, о которых предупреждение уже отдавалось.</summary>
    public HashSet<string> WarnedBindings { get; } = [];

    /// <summary>Ключи предупреждений о невмещаемых значениях state (без повторов).</summary>
    public HashSet<string> WarnedDrops { get; } = [];

    /// <summary>Позиция чтения журнала мира (события доставляются программам один раз).</summary>
    public int EventCursor { get; set; }

    /// <summary>Программа остановлена: бюджет исчерпан, ошибка в хуке или корабль погиб.</summary>
    public bool Stopped { get; set; }
}
