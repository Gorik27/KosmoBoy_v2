using System.Globalization;
using KosmoBoy.Sim;

namespace KosmoBoy.Cli;

/// <summary>
/// Разбор аргументов, прогон сценария через фасад и печать отчёта.
/// Вынесено из <c>Program</c>, чтобы тест повторяемости (T21) гонял ту же консоль,
/// а не её копию.
/// </summary>
public static class CliRunner
{
    public const int ExitOk = 0;
    public const int ExitUsage = 2;

    public const ulong DefaultSeed = 1;

    private const string Usage =
        """
        Использование: kosmoboy-cli <сценарий.json> [--seed <зерно>] [--until <секунды>]

          <сценарий.json>  файл сценария (формат 1)
          --seed           зерно случайности, целое неотрицательное; по умолчанию 1
          --until          игровое время в секундах, до которого продвинуть мир;
                           по умолчанию — лимит времени сценария
          --help           показать эту справку
        """;

    public static int Execute(IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);

        if (args.Count == 0)
        {
            WriteUsage(error);
            return ExitUsage;
        }

        if (args.Count == 1 && args[0] is "--help" or "-h")
        {
            output.WriteLine(Usage);
            return ExitOk;
        }

        var scenarioPath = args[0];
        var seed = DefaultSeed;
        double? until = null;

        for (var index = 1; index < args.Count; index++)
        {
            switch (args[index])
            {
                case "--seed":
                    if (index + 1 >= args.Count
                        || !ulong.TryParse(args[++index], NumberStyles.None, CultureInfo.InvariantCulture, out seed))
                    {
                        error.WriteLine("После --seed ожидается целое неотрицательное число.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    break;

                case "--until":
                    if (index + 1 >= args.Count
                        || !double.TryParse(args[++index], NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                        || !double.IsFinite(value)
                        || value < 0)
                    {
                        error.WriteLine("После --until ожидается неотрицательное число секунд.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    until = value;
                    break;

                default:
                    error.WriteLine($"Неизвестный аргумент: {args[index]}.");
                    WriteUsage(error);
                    return ExitUsage;
            }
        }

        WorldDefinition world;
        try
        {
            // Файл открывает консоль, а не ядро: фасад разбирает поток и не знает про диск.
            using var scenarioStream = File.OpenRead(scenarioPath);
            world = WorldDefinition.Parse(scenarioStream);
        }
        catch (FileNotFoundException)
        {
            error.WriteLine($"Файл сценария не найден: {scenarioPath}.");
            return ExitUsage;
        }
        catch (DirectoryNotFoundException)
        {
            error.WriteLine($"Каталог сценария не найден: {scenarioPath}.");
            return ExitUsage;
        }
        catch (IOException exception)
        {
            error.WriteLine($"Не удалось прочитать файл сценария «{scenarioPath}»: {exception.Message}");
            return ExitUsage;
        }
        catch (UnauthorizedAccessException exception)
        {
            error.WriteLine($"Нет доступа к файлу сценария «{scenarioPath}»: {exception.Message}");
            return ExitUsage;
        }
        catch (ContentFormatException exception)
        {
            error.WriteLine($"Ошибка сценария «{scenarioPath}»: {exception.Message}");
            return ExitUsage;
        }

        Simulation simulation;
        try
        {
            simulation = Simulation.Create(world, seed);
        }
        catch (ContentFormatException exception)
        {
            error.WriteLine($"Ошибка сценария «{scenarioPath}»: {exception.Message}");
            return ExitUsage;
        }

        var target = until ?? world.TimeLimitSeconds;
        simulation.AdvanceTo(target);

        output.Write(ReportText.Format(simulation.Report()));
        return ExitOk;
    }

    private static void WriteUsage(TextWriter error)
    {
        error.WriteLine(Usage);
    }
}
