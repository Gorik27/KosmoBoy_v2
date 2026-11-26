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

    /// <summary>Хук будильника (тикет 88); null — программа будильники не обрабатывает.</summary>
    public PyObject? OnAlarm { get; init; }

    /// <summary>Хук тика (тикет 88); null — тики программе не доставляются.</summary>
    public PyObject? OnTick { get; init; }

    /// <summary>Будильники, ожидающие срабатывания (тикет 88); замена по имени — последний побеждает.</summary>
    public List<ScriptAlarmSnapshot> Alarms { get; } = [];

    /// <summary>Заявленный период тика, с — после клампа снизу; null — тики не заявлены или отменены.</summary>
    public double? TickPeriodSec { get; set; }

    /// <summary>Момент последнего тика в игровом времени; валиден при ненулевом TickPeriodSec.</summary>
    public double? LastTickSec { get; set; }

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
