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
                                     [--checkpoint <секунды>] [--predict <секунды>]
                                     [--event <тело>]

          <сценарий.json>  файл сценария (формат 2)
          --seed           зерно случайности, целое неотрицательное; по умолчанию 1
          --until          игровое время в секундах, до которого продвинуть мир;
                           по умолчанию — лимит времени сценария
          --checkpoint     напечатать состояние мира на указанном игровом времени;
                           можно повторять, моменты должны возрастать
          --predict        напечатать прогноз траектории от текущего момента
                           на указанное число секунд вперёд
          --event          тело сближения: к какому телу карты прогноз ищет
                           минимальное сближение; только вместе с --predict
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
        var checkpoints = new List<double>();
        double? predictHorizonSec = null;
        string? eventBodyId = null;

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
                    if (!TryReadSeconds(args, ref index, out var untilValue))
                    {
                        error.WriteLine("После --until ожидается неотрицательное число секунд.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    until = untilValue;
                    break;

                case "--checkpoint":
                    if (!TryReadSeconds(args, ref index, out var checkpoint))
                    {
                        error.WriteLine("После --checkpoint ожидается неотрицательное число секунд.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    checkpoints.Add(checkpoint);
                    break;

                case "--predict":
                    if (!TryReadSeconds(args, ref index, out var predictValue))
                    {
                        error.WriteLine("После --predict ожидается неотрицательное число секунд.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    predictHorizonSec = predictValue;
                    break;

                case "--event":
                    if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[++index]))
                    {
                        error.WriteLine("После --event ожидается идентификатор тела карты.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    eventBodyId = args[index];
                    break;

                default:
                    error.WriteLine($"Неизвестный аргумент: {args[index]}.");
                    WriteUsage(error);
                    return ExitUsage;
            }
        }

        if (eventBodyId is not null && predictHorizonSec is null)
        {
            error.WriteLine("Ключ --event задаётся только вместе с --predict: событие ищется на горизонте прогноза.");
            WriteUsage(error);
            return ExitUsage;
        }

        WorldDefinition world;
        try
        {
            // Файл открывает консоль, а не ядро: фасад получает уже разобранные данные.
            world = ContentFiles.LoadScenario(scenarioPath);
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

        var end = until ?? world.TimeLimitSeconds;
        var runEnd = Math.Min(end, world.TimeLimitSeconds);

        for (var index = 0; index < checkpoints.Count; index++)
        {
            if (checkpoints[index] > runEnd)
            {
                error.WriteLine(
                    $"Контрольная точка {Seconds(checkpoints[index])} с позже конца прогона ({Seconds(runEnd)} с).");
                WriteUsage(error);
                return ExitUsage;
            }

            if (index > 0 && checkpoints[index] <= checkpoints[index - 1])
            {
                error.WriteLine("Моменты контрольных точек должны возрастать.");
                WriteUsage(error);
                return ExitUsage;
            }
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

        foreach (var checkpoint in checkpoints)
        {
            simulation.AdvanceTo(checkpoint);
            output.Write(ReportText.FormatCheckpoint(simulation.Snapshot()));
        }

        simulation.AdvanceTo(end);

        Prediction? prediction = null;
        if (predictHorizonSec is { } horizonSec)
        {
            try
            {
                prediction = eventBodyId is null
                    ? simulation.Predict(horizonSec)
                    : simulation.Predict(horizonSec, eventBodyId);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
            {
                error.WriteLine(exception.Message);
                return ExitUsage;
            }
        }

        var finalSnapshot = simulation.Snapshot();
        if (finalSnapshot.Probe is not null && (checkpoints.Count == 0 || checkpoints[^1] < runEnd))
        {
            output.Write(ReportText.FormatFinalState(finalSnapshot));
        }

        if (prediction is not null)
        {
            output.Write(ReportText.FormatPrediction(prediction));
        }

        output.Write(ReportText.Format(simulation.Report()));
        return ExitOk;
    }

    private static bool TryReadSeconds(IReadOnlyList<string> args, ref int index, out double value)
    {
        value = 0;
        if (index + 1 >= args.Count
            || !double.TryParse(args[++index], NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            || !double.IsFinite(value)
            || value < 0)
        {
            return false;
        }

        return true;
    }

    private static string Seconds(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static void WriteUsage(TextWriter error)
    {
        error.WriteLine(Usage);
    }
}
