using System.Globalization;
using KosmoBoy.Sim;

namespace KosmoBoy.Scripts;

/// <summary>
/// Отдельные логи скриптов (тикет 31): записи программ борткомпьютеров пишутся не в общую
/// картину, а в файлы рядом с диагностическим логом — один файл на программу. Файлы открывает
/// клиент; отказ записи журнал не уронит.
/// </summary>
public static class ScriptLogWriter
{
    public static IReadOnlyList<string> Write(IReadOnlyList<ScriptLogEntry> entries, string directory)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(directory);

        var written = new List<string>();
        foreach (var group in entries.GroupBy(entry => entry.Program))
        {
            try
            {
                Directory.CreateDirectory(directory);
                var filePath = Path.Combine(directory, "script-" + FileNameOf(group.Key) + ".log");
                using var writer = new StreamWriter(filePath, append: false);
                foreach (var entry in group)
                {
                    writer.WriteLine(
                        $"{entry.GameTimeSec.ToString("0.###", CultureInfo.InvariantCulture)} s "
                        + $"[{LevelName(entry.Level)}] {entry.Message}");
                }

                written.Add(filePath);
            }
            catch
            {
                // Нет доступа к диску: журнал скриптов не должен ломать прогон.
            }
        }

        return written;
    }

    private static string LevelName(ScriptLogLevel level) => level switch
    {
        ScriptLogLevel.Warning => "warning",
        ScriptLogLevel.Error => "error",
        _ => "log",
    };

    private static string FileNameOf(string program)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new System.Text.StringBuilder();
        foreach (var character in program)
        {
            builder.Append(Array.IndexOf(invalid, character) >= 0 ? '_' : character);
        }

        return builder.ToString();
    }
}
