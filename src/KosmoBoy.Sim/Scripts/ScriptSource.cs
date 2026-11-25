namespace KosmoBoy.Sim;

/// <summary>
/// Исходный текст программы скриптов: имя (для журналов и трассировок) и код модуля.
/// Файлы открывает клиент (консоль, интерфейс), ядро получает уже прочитанный текст —
/// расчёт не трогает файловую систему (архитектурный тест шва).
/// </summary>
public sealed record ScriptSource
{
    /// <summary>Имя программы для журналов, например <c>korvet-cruise</c>.</summary>
    public required string Name { get; init; }

    /// <summary>Имя файла для трассировок ошибок, например <c>scripts/korvet-cruise.py</c>.</summary>
    public required string FileName { get; init; }

    /// <summary>Полный текст модуля Python.</summary>
    public required string Code { get; init; }
}
