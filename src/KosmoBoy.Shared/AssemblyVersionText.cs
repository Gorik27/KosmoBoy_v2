using System.Reflection;

namespace KosmoBoy.Diagnostics;

/// <summary>Сведения о запущенной сборке для строк запуска лога (тикет 72).</summary>
public static class AssemblyVersionText
{
    /// <summary>Информационная версия сборки; без неё — числовая, иначе «unknown».</summary>
    public static string Of(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
               ?? assembly.GetName().Version?.ToString()
               ?? "unknown";
    }
}
