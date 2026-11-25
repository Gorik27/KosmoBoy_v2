namespace KosmoBoy.Sim;

/// <summary>
/// Результат прикрепления программы к борткомпьютеру: загрузка могла пройти, не пройти
/// (синтаксис, запрещённый импорт, нет хука) или быть отклонённой вовсе (нет интерпретатора).
/// Предупреждения — «состояние вне <c>ctx.state</c> не сохраняется» и тому подобное — не мешают запуску.
/// </summary>
public sealed record ScriptAttachment
{
    /// <summary>Программа загружена и запущена: <c>on_start</c> отработал без ошибки.</summary>
    public bool Loaded { get; init; }

    /// <summary>Ошибка загрузки; null — программы нет и ошибки нет (подсистема отключена).</summary>
    public string? Error { get; init; }

    /// <summary>Предупреждения при запуске: несохраняемые имена верхнего уровня и другое.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];
}
