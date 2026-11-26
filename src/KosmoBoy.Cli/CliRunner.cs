using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using KosmoBoy.Content;
using KosmoBoy.Diagnostics;
using KosmoBoy.Sim;
using KosmoBoy.Scripts;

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
                                     [--event <тело>] [--burn <м/с>] [--burn-at <секунды>]
                                     [--burn-preset <prograde|retrograde>]
                                     [--burn-direction <рад>] [--jettison <индекс>]
                                     [--jettison-at <секунды>] [--tank-order <i,j,...>]
                                     [--radar <active|silent>]
                                     [--ecm <noise|deceive|off>] [--decoys]
                                     [--script <файл.py>] [--python <python3xx.dll>]
                                     [--scripts-lib <каталог>] [--script-warp <множитель>]
                                     [--nologs]

          <сценарий.json>  файл сценария (формат 2)
          --seed           зерно случайности, целое неотрицательное; по умолчанию 1
          --until          игровое время в секундах, до которого продвинуть мир;
                           обязательный ключ: боя по времени сценария нет
          --checkpoint     напечатать состояние мира на указанном игровом времени;
                           можно повторять, моменты должны возрастать
          --predict        напечатать прогноз траектории от текущего момента
                           на указанное число секунд вперёд
          --event          тело сближения: к какому телу карты прогноз ищет
                           минимальное сближение; только вместе с --predict
          --burn           прожиг первого корабля сценария на заданную Δv, м/с
          --burn-at        игровое время начала прожига; без него — на ближайшей
                           границе шага
          --burn-preset    направление прожига: prograde (по умолчанию) или retrograde
          --burn-direction направление прожига углом в инерциальной системе, рад
          --jettison       сбросить бак с указанным индексом; можно повторять
          --jettison-at    игровое время сброса; без него — на ближайшей границе шага
          --tank-order     порядок расхода баков, например 1,0,2
          --radar          режим радара первого корабля: active (включить, выдаёт себя
                           чужим приёмникам облучения) или silent (только пассивные каналы)
          --ecm            помеха первого корабля: noise (шумовая, глушит и свой приём),
                           deceive (поддельные отметки) или off (выключить)
          --decoys         отстрелить тепловую ловушку из отстрельщика первого корабля
          --script         программа борткомпьютера первого корабля (тикет 31): модуль
                           Python с хуками on_start и on_event; файл читает консоль,
                           журнал программ — отдельные файлы script-*.log в каталоге логов
          --python         путь к DLL интерпретатора (например python311.dll); без ключа
                           берётся из переменной KOSMOBOY_PYTHON_DLL, затем ищется среди
                           установленных интерпретаторов
          --scripts-lib    каталог библиотек программ (модули для import; тикет 88).
                           По умолчанию ищется scripts/lib рядом с пуском; явный путь
                           должен существовать
          --script-warp    множитель ускорения времени для прореживания тиков программ
                           (тикет 88): эффективный период тика не реже множителя/60,
                           конечное число не меньше 1; на будильники не влияет
          --nologs         отключить диагностический лог (по умолчанию пишется в
                           %LocalAppData%\KosmoBoy\logs)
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
        double? burnDeltaVMS = null;
        double? burnAtSec = null;
        string? burnPreset = null;
        double? burnDirectionRad = null;
        var jettisons = new List<int>();
        double? jettisonAtSec = null;
        int[]? tankOrder = null;
        string? radarMode = null;
        string? ecmMode = null;
        var launchDecoy = false;
        string? scriptPath = null;
        string? pythonDllPath = null;
        string? scriptsLibDir = null;
        double? scriptWarp = null;
        var logsEnabled = true;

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

                case "--burn":
                    if (!TryReadSeconds(args, ref index, out var burnValue, positive: true))
                    {
                        error.WriteLine("После --burn ожидается положительное число метров в секунду.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    burnDeltaVMS = burnValue;
                    break;

                case "--burn-at":
                    if (!TryReadSeconds(args, ref index, out var burnAtValue))
                    {
                        error.WriteLine("После --burn-at ожидается неотрицательное число секунд.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    burnAtSec = burnAtValue;
                    break;

                case "--burn-preset":
                    if (index + 1 >= args.Count || args[++index] is not ("prograde" or "retrograde"))
                    {
                        error.WriteLine("После --burn-preset ожидается prograde или retrograde.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    burnPreset = args[index];
                    break;

                case "--burn-direction":
                    if (index + 1 >= args.Count
                        || !double.TryParse(args[++index], NumberStyles.Float, CultureInfo.InvariantCulture, out var direction)
                        || !double.IsFinite(direction))
                    {
                        error.WriteLine("После --burn-direction ожидается конечное число радиан.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    burnDirectionRad = direction;
                    break;

                case "--jettison":
                    if (index + 1 >= args.Count
                        || !int.TryParse(args[++index], NumberStyles.None, CultureInfo.InvariantCulture, out var tankIndex)
                        || tankIndex < 0)
                    {
                        error.WriteLine("После --jettison ожидается неотрицательный индекс бака.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    jettisons.Add(tankIndex);
                    break;

                case "--jettison-at":
                    if (!TryReadSeconds(args, ref index, out var jettisonAtValue))
                    {
                        error.WriteLine("После --jettison-at ожидается неотрицательное число секунд.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    jettisonAtSec = jettisonAtValue;
                    break;

                case "--tank-order":
                    if (index + 1 >= args.Count || !TryParseTankOrder(args[++index], out var order))
                    {
                        error.WriteLine("После --tank-order ожидается список индексов баков через запятую, например 1,0,2.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    tankOrder = order;
                    break;

                case "--radar":
                    if (index + 1 >= args.Count || args[++index] is not ("active" or "silent"))
                    {
                        error.WriteLine("После --radar ожидается active или silent.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    radarMode = args[index];
                    break;

                case "--ecm":
                    if (index + 1 >= args.Count || args[++index] is not ("noise" or "deceive" or "off"))
                    {
                        error.WriteLine("После --ecm ожидается noise, deceive или off.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    ecmMode = args[index];
                    break;

                case "--decoys":
                    launchDecoy = true;
                    break;

                case "--script":
                    if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[++index]))
                    {
                        error.WriteLine("После --script ожидается путь к файлу программы (модуль Python).");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    if (scriptPath is not null)
                    {
                        error.WriteLine("Ключ --script задаётся один раз: одна программа на первый корабль сценария.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    scriptPath = args[index];
                    break;

                case "--python":
                    if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[++index]))
                    {
                        error.WriteLine("После --python ожидается путь к DLL интерпретатора (например python311.dll).");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    pythonDllPath = args[index];
                    break;

                case "--scripts-lib":
                    if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[++index]))
                    {
                        error.WriteLine("После --scripts-lib ожидается путь к каталогу библиотек программ.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    scriptsLibDir = args[index];
                    break;

                case "--script-warp":
                    if (index + 1 >= args.Count
                        || !double.TryParse(args[++index], NumberStyles.Float, CultureInfo.InvariantCulture, out var warpValue)
                        || !double.IsFinite(warpValue)
                        || warpValue < 1)
                    {
                        error.WriteLine("После --script-warp ожидается конечное число не меньше 1.");
                        WriteUsage(error);
                        return ExitUsage;
                    }

                    scriptWarp = warpValue;
                    break;

                case "--nologs":
                    logsEnabled = false;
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

        if (burnDeltaVMS is null && (burnAtSec is not null || burnPreset is not null || burnDirectionRad is not null))
        {
            error.WriteLine("Ключи --burn-at, --burn-preset и --burn-direction задаются только вместе с --burn.");
            WriteUsage(error);
            return ExitUsage;
        }

        if (burnPreset is not null && burnDirectionRad is not null)
        {
            error.WriteLine("Заданы и --burn-preset, и --burn-direction: нужно ровно одно.");
            WriteUsage(error);
            return ExitUsage;
        }

        if (jettisons.Count == 0 && jettisonAtSec is not null)
        {
            error.WriteLine("Ключ --jettison-at задаётся только вместе с --jettison.");
            WriteUsage(error);
            return ExitUsage;
        }

        // Диагностический лог (тикет 72): по умолчанию включён, --nologs отключает.
        DiagnosticsLog.Initialize(enabled: logsEnabled);
        DiagnosticsLog.WriteStartup(
            $"version={AssemblyVersionText.Of(typeof(CliRunner).Assembly)} scenario={scenarioPath} "
            + $"seed={seed} until={until?.ToString("0.###", CultureInfo.InvariantCulture) ?? "<нет>"} "
            + $"base={AppContext.BaseDirectory}");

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

        var commandedSide = world.Sides.FirstOrDefault(side => side.ShipId is not null);
        var hasShipCommands = burnDeltaVMS is not null
                              || jettisons.Count > 0
                              || tankOrder is not null
                              || radarMode is not null
                              || ecmMode is not null
                              || launchDecoy;
        if (hasShipCommands && commandedSide is null)
        {
            error.WriteLine(
                "В сценарии нет ни одного корабля: приказы --burn, --jettison, --tank-order, --radar, " +
                "--ecm и --decoys некуда отдать.");
            return ExitUsage;
        }

        if (scriptPath is not null && commandedSide is null)
        {
            error.WriteLine("В сценарии нет ни одного корабля: программе скриптов некуда загрузиться.");
            return ExitUsage;
        }

        if (scriptPath is null && (scriptsLibDir is not null || scriptWarp is not null))
        {
            error.WriteLine("Ключи --scripts-lib и --script-warp задаются только вместе с --script: они настраивают программу борткомпьютера.");
            return ExitUsage;
        }

        if (until is not { } runEnd)
        {
            error.WriteLine("Ключ --until обязателен: конца прогона по времени сценария больше нет.");
            WriteUsage(error);
            return ExitUsage;
        }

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

        if (burnAtSec is { } burnTime && burnTime > runEnd)
        {
            error.WriteLine($"Время прожига {Seconds(burnTime)} с позже конца прогона ({Seconds(runEnd)} с).");
            WriteUsage(error);
            return ExitUsage;
        }

        if (jettisonAtSec is { } jettisonTime && jettisonTime > runEnd)
        {
            error.WriteLine($"Время сброса {Seconds(jettisonTime)} с позже конца прогона ({Seconds(runEnd)} с).");
            WriteUsage(error);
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

        // Прореживание тиков программ (тикет 88): множитель ускорения времени задаёт клиент.
        if (scriptWarp is { } warp)
        {
            simulation.ScriptTickWarpMultiplier = warp;
        }

        if (commandedSide is { } side)
        {
            var sideId = new SideId(side.Id);
            if (radarMode is not null)
            {
                simulation.Submit(new Order
                {
                    Kind = OrderKind.Sensors,
                    Side = sideId,
                    Arguments = new JsonObject { ["radar"] = radarMode },
                });
            }

            if (ecmMode is not null)
            {
                simulation.Submit(new Order
                {
                    Kind = OrderKind.Ecm,
                    Side = sideId,
                    Arguments = new JsonObject { ["mode"] = ecmMode },
                });
            }

            if (launchDecoy)
            {
                simulation.Submit(new Order
                {
                    Kind = OrderKind.Decoys,
                    Side = sideId,
                });
            }

            foreach (var tankIndex in jettisons)
            {
                simulation.Submit(new Order
                {
                    Kind = OrderKind.Jettison,
                    Side = sideId,
                    AtGameTimeSec = jettisonAtSec,
                    Arguments = new JsonObject { ["tank"] = tankIndex },
                });
            }

            if (tankOrder is not null)
            {
                simulation.Submit(new Order
                {
                    Kind = OrderKind.TankOrder,
                    Side = sideId,
                    Arguments = new JsonObject { ["tanks"] = ToJsonArray(tankOrder) },
                });
            }

            if (burnDeltaVMS is { } deltaVMS)
            {
                var arguments = new JsonObject { ["delta_v_m_s"] = deltaVMS };
                if (burnDirectionRad is { } directionRad)
                {
                    arguments["direction_rad"] = directionRad;
                }
                else
                {
                    arguments["preset"] = burnPreset ?? "prograde";
                }

                simulation.Submit(new Order
                {
                    Kind = OrderKind.Burn,
                    Side = sideId,
                    AtGameTimeSec = burnAtSec,
                    Arguments = arguments,
                });
            }

            var rejection = simulation.DrainEvents()
                .FirstOrDefault(simEvent => simEvent.Kind == SimEventKind.OrderRejected);
            if (rejection is not null)
            {
                error.WriteLine($"Приказ отклонён: {rejection.Message}");
                return ExitUsage;
            }
        }

        // Программа борткомпьютера (тикет 31): файл читает консоль, ядро получает текст.
        // Загрузка после проверки явных приказов: отклонение приказа из on_start — не ошибка
        // запуска, а запись в журнале скриптов.
        if (scriptPath is not null)
        {
            // Каталог библиотек программ (тикет 88): явный путь обязан существовать, поиск
            // по умолчанию — scripts/lib от текущего каталога, затем рядом с консолью.
            var libraryDirectory = ResolveLibraryDirectory(scriptsLibDir);
            if (scriptsLibDir is not null && libraryDirectory is null)
            {
                error.WriteLine($"Каталог библиотек программ не найден: {scriptsLibDir}.");
                return ExitUsage;
            }

            var located = PythonLocator.Locate(pythonDllPath);
            if (!located.Ok)
            {
                error.WriteLine(located.Error);
                return ExitUsage;
            }
            if (located.DllPath is { } dllPath)
            {
                // pythonnet ищет зависимостей интерпретатора по PATH процесса: каталог DLL
                // ставится в начало PATH до инициализации движка (тикет 09, разведка).
                PythonLocator.EnsureInterpreterDirectoryOnPath(dllPath);
            }

            if (!ScriptRuntime.Initialize(located.DllPath))
            {
                error.WriteLine(ScriptRuntime.UnavailableReason);
                return ExitUsage;
            }
            string scriptCode;
            try
            {
                scriptCode = File.ReadAllText(scriptPath);
            }
            catch (Exception exception) when (
                exception is FileNotFoundException
                    or DirectoryNotFoundException
                    or IOException
                    or UnauthorizedAccessException
                    or NotSupportedException
                    or System.Security.SecurityException)
            {
                error.WriteLine($"Не удалось прочитать программу «{scriptPath}»: {exception.Message}");
                return ExitUsage;
            }

            var programName = Path.GetFileNameWithoutExtension(scriptPath);
            var attachment = simulation.AttachScript(
                new SideId(commandedSide!.Id),
                new ScriptSource
                {
                    Name = programName,
                    FileName = Path.GetFileName(scriptPath),
                    Code = scriptCode,
                },
                libraryDirectory);
            foreach (var warning in attachment.Warnings)
            {
                error.WriteLine($"Предупреждение скрипта: {warning}");
            }

            if (attachment.Error is { } scriptError)
            {
                error.WriteLine($"Программа скриптов не загружена: {scriptError}");
                return ExitUsage;
            }

            // Ошибка в on_start видна сразу: программа остановлена при запуске, прогон идёт без неё.
            foreach (var info in simulation.ScriptPrograms.Where(info => info.Stopped))
            {
                error.WriteLine($"Программа скриптов остановлена при запуске: {info.Name} (подробности в журнале скриптов).");
            }
        }

        foreach (var checkpoint in checkpoints)
        {
            AdvanceToEnd(simulation, checkpoint);
            output.Write(ReportText.FormatCheckpoint(simulation.Snapshot()));
        }

        AdvanceToEnd(simulation, runEnd);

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
        if ((finalSnapshot.Probe is not null || finalSnapshot.Ships.Count > 0)
            && (checkpoints.Count == 0 || checkpoints[^1] < runEnd))
        {
            output.Write(ReportText.FormatFinalState(finalSnapshot));
        }

        if (prediction is not null)
        {
            output.Write(ReportText.FormatPrediction(prediction));
        }

        // Отдельные логи скриптов (тикет 31): по файлу на программу в каталоге логов.
        foreach (var scriptLogPath in ScriptLogWriter.Write(simulation.DrainScriptLog(), DiagnosticsLog.DefaultDirectory()))
        {
            output.WriteLine($"Журнал скриптов: {scriptLogPath}");
        }

        output.Write(ReportText.Format(simulation.Report()));
        return ExitOk;
    }

    /// <summary>
    /// Продвинуть мир до конца прогона. Досрочные остановки — нормальная часть шага:
    /// приказ, ресурс. Клиент вызывает фасад снова, пока время не достигнет цели.
    /// </summary>
    private static void AdvanceToEnd(Simulation simulation, double endSec)
    {
        var lastStopSec = double.NegativeInfinity;
        var repeats = 0;

        for (var guard = 0; guard < 1_000_000; guard++)
        {
            var advanceStart = Stopwatch.GetTimestamp();
            var result = simulation.AdvanceTo(endSec);
            var elapsedMs = (Stopwatch.GetTimestamp() - advanceStart) * 1000.0 / Stopwatch.Frequency;
            // Датчик логирования (тикет 72): длительность, число шагов, причина остановки.
            DiagnosticsLog.WriteDuration(
                simulation.GameTimeSec,
                "advance",
                elapsedMs,
                $"steps={result.StepCount} stop={result.Reason}");
            if (result.Reason is AdvanceStop.ReachedTarget or AdvanceStop.BattleEnded
                || result.ReachedGameTimeSec >= endSec - 1e-9)
            {
                return;
            }

            if (Math.Abs(result.ReachedGameTimeSec - lastStopSec) <= 1e-9)
            {
                repeats++;
                if (repeats > 1000)
                {
                    return;
                }
            }
            else
            {
                lastStopSec = result.ReachedGameTimeSec;
                repeats = 0;
            }
        }
    }

    private static JsonArray ToJsonArray(IReadOnlyList<int> values)
    {
        var array = new JsonArray();
        foreach (var value in values)
        {
            array.Add(value);
        }

        return array;
    }

    private static bool TryParseTankOrder(string text, out int[] order)
    {
        order = [];
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var values = new int[parts.Length];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out values[index])
                || values[index] < 0)
            {
                return false;
            }
        }

        order = values;
        return true;
    }

    private static bool TryReadSeconds(
        IReadOnlyList<string> args,
        ref int index,
        out double value,
        bool positive = false)
    {
        value = 0;
        if (index + 1 >= args.Count
            || !double.TryParse(args[++index], NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            || !double.IsFinite(value)
            || (positive ? value <= 0 : value < 0))
        {
            return false;
        }

        return true;
    }

    private static string Seconds(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// Каталог библиотек программ (тикет 88): явный путь используется как есть (существование
    /// проверяет вызывающий), без явного — scripts/lib от текущего каталога или рядом с консолью.
    /// null — подходящего каталога нет: программы живут без библиотеки.
    /// </summary>
    private static string? ResolveLibraryDirectory(string? explicitDirectory)
    {
        if (explicitDirectory is not null)
        {
            return Directory.Exists(explicitDirectory)
                ? Path.GetFullPath(explicitDirectory)
                : null;
        }

        foreach (var candidate in new[]
                 {
                     Path.Combine(Directory.GetCurrentDirectory(), "scripts", "lib"),
                     Path.Combine(AppContext.BaseDirectory, "scripts", "lib"),
                 })
        {
            if (Directory.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    private static void WriteUsage(TextWriter error)
    {
        error.WriteLine(Usage);
    }
}
