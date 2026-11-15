using System.Reflection;
using KosmoBoy.Sim;

namespace KosmoBoy.Sim.Tests;

/// <summary>
/// Архитектурные запреты шва: у фасада одна точка создания, а расчёт не трогает
/// системные часы, файлы и сеть. Проверяется по IL, а не по исходникам.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string[] ForbiddenTypes =
    [
        // Часы: расчёт идёт по игровому времени, а не по реальному.
        "System.DateTime",
        "System.DateTimeOffset",
        "System.DateOnly",
        "System.TimeOnly",
        "System.TimeZoneInfo",
        "System.Diagnostics.Stopwatch",
        // Файлы: контент приходит потоком от клиента.
        "System.IO.File",
        "System.IO.Directory",
        "System.IO.FileInfo",
        "System.IO.DirectoryInfo",
        "System.IO.FileStream",
        // Сеть.
        "System.Net.Http.HttpClient",
        "System.Net.Sockets.Socket",
        "System.Net.Sockets.TcpClient",
        "System.Net.Sockets.UdpClient",
        "System.Net.Dns",
        "System.Net.WebClient",
        // Вывод в консоль — дело клиента, а не ядра.
        "System.Console",
    ];

    private static readonly (string Type, string Member)[] ForbiddenMembers =
    [
        ("System.Environment", "get_TickCount"),
        ("System.Environment", "get_TickCount64"),
    ];

    [Fact]
    public void Simulation_is_created_only_through_its_factory()
    {
        var constructors = typeof(Simulation).GetConstructors(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

        Assert.All(constructors, constructor => Assert.True(constructor.IsPrivate, "Конструктор Simulation должен быть закрытым."));
        Assert.Contains(
            typeof(Simulation).GetMethods(BindingFlags.Public | BindingFlags.Static),
            method => method.Name == "Create");
    }

    [Fact]
    public void Sim_does_not_touch_clock_files_or_network()
    {
        var violations = new List<string>();
        var assembly = typeof(Simulation).Assembly;

        foreach (var type in assembly.GetTypes())
        {
            foreach (var field in type.GetFields(
                         BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                         | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (IsForbidden(field.FieldType))
                {
                    violations.Add($"{type.FullName}.{field.Name} → поле типа {field.FieldType.FullName}");
                }
            }

            var methods = type
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                            | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Cast<MethodBase>()
                .Concat(type.GetConstructors(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static));

            foreach (var method in methods)
            {
                foreach (var member in IlReferences.Members(method))
                {
                    if (IsForbiddenMember(member))
                    {
                        violations.Add($"{type.FullName}.{method.Name} → {Describe(member)}");
                    }
                }
            }
        }

        Assert.Empty(violations);
    }

    private static bool IsForbiddenMember(MemberInfo member)
    {
        var declaringType = DeclaringTypeName(member);
        if (declaringType is not null && ForbiddenTypes.Contains(declaringType))
        {
            return true;
        }

        return ForbiddenMembers.Any(
            forbidden => forbidden.Type == declaringType && forbidden.Member == member.Name);
    }

    private static bool IsForbidden(Type type) =>
        type.FullName is { } name && ForbiddenTypes.Contains(name);

    private static string Describe(MemberInfo member) =>
        $"{DeclaringTypeName(member) ?? "<нет типа>"}.{member.Name}";

    private static string? DeclaringTypeName(MemberInfo member) =>
        member is Type type ? type.FullName : member.DeclaringType?.FullName;
}
