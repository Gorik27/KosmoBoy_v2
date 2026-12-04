using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace KosmoBoy.App;

/// <summary>
/// Консольный headless-режим скриншота (тикет 51): детерминированный PNG интерфейса из pwsh
/// без окна, фокуса и реального времени. Avalonia инициализируется на headless-платформе,
/// окно не создаётся, существующий <see cref="GameView"/> рендерится в <c>RenderTargetBitmap</c>
/// и сохраняется в PNG. Идентичные аргументы дают побайтово тот же файл: время драйвера подаётся
/// вручную (цикл AdvanceTo), DispatcherTimer не запускается — GameView не подключается к
/// визуальному дереву окна.
/// </summary>
internal static class ScreenshotMode
{
    public static int Run(string[] args)
    {
        AttachParentConsole();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        if (!ScreenshotArgs.TryParse(args, out var options, out var parseError) || options is null)
        {
            Console.Error.WriteLine($"screenshot: {parseError}");
            return 2;
        }

        try
        {
            // UseHeadlessDrawing=false + UseSkia: настоящий Skia-рендер в памяти, а не
            // заглушка без пикселей (документация Avalonia, «Visual regression testing»).
            AppBuilder.Configure<App>()
                .UseSkia()
                .UseHarfBuzz()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .SetupWithoutStarting();

            // Этот поток после SetupWithoutStarting — UI-поток Avalonia; всё делаем на нём.
            var result = Dispatcher.UIThread.Invoke(() => Render(options));
            if (result != 0)
            {
                return result;
            }

            stopwatch.Stop();
            Console.Out.WriteLine(
                $"screenshot: {options.OutputPath} ({options.Width}x{options.Height}, " +
                $"t={options.TimeSec.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} s) " +
                $"in {stopwatch.Elapsed.TotalSeconds:0.0} s");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"screenshot: failed: {exception}");
            return 1;
        }
    }

    private static int Render(ScreenshotOptions options)
    {
        var view = new GameView(
            [options.ScenarioPath],
            new HeadlessOptions(options.SettlePrediction, options.LiveFrames));
        if (view.HeadlessStartupError is { } startupError)
        {
            Console.Error.WriteLine($"screenshot: {startupError}");
            return 3;
        }

        if (options.Order is { } order && !view.TrySubmitHeadlessOrder(order, out var orderError))
        {
            Console.Error.WriteLine($"screenshot: {orderError}");
            return 2;
        }

        // Узел манёвра на кадре (тикет 90): до HeadlessAdvanceTo — как игрок до прогона времени.
        // Живая ветка прогноза (тикет 107): коммит «в план» требует опубликованной баллистической
        // линии (иначе узел «вне расчётного горизонта»), а живой прогноз появляется через кадры
        // фоновой задачи — поэтому живой прогон делится на прогрев до узла и добор после.
        const int LiveWarmupFrames = 15;
        if (options.LiveFrames > 0)
        {
            view.HeadlessSetView(options.View, options.MetersPerPixel);
            view.HeadlessSetTargetBody(options.TargetBodyId);
            view.HeadlessAdvanceTo(options.TimeSec);
            if (options.MetersPerPixel is { } warmupMpp)
            {
                view.HeadlessForceMetersPerPixel(warmupMpp);
            }

            view.RunLivePredictionFrames(Math.Min(LiveWarmupFrames, options.LiveFrames));
        }

        if (options.Node is { } node && !view.TrySetupHeadlessNode(node, out var nodeError))
        {
            Console.Error.WriteLine($"screenshot: {nodeError}");
            return 2;
        }

        if (options.LiveFrames == 0)
        {
            view.HeadlessSetView(options.View, options.MetersPerPixel);
            // Прототип тикета 103: цель маркеров на кадре задаётся id тела карты.
            view.HeadlessSetTargetBody(options.TargetBodyId);
            view.HeadlessAdvanceTo(options.TimeSec);
            // Прототип тикета 103: масштаб — после прогона, поверх автоподбора уровня.
            if (options.MetersPerPixel is { } forcedMpp)
            {
                view.HeadlessForceMetersPerPixel(forcedMpp);
            }
        }
        else
        {
            view.RunLivePredictionFrames(options.LiveFrames - Math.Min(LiveWarmupFrames, options.LiveFrames));
        }

        var size = new Size(options.Width, options.Height);
        view.Measure(size);
        view.Arrange(new Rect(0, 0, options.Width, options.Height));
        // Layout и отложенные задания визуального дерева (анимации, привязки) должны
        // завершиться до рендера: кадр снимается один раз, без цикла кадров.
        Dispatcher.UIThread.RunJobs();
        view.InvalidateVisual();
        using var bitmap = new RenderTargetBitmap(
            new PixelSize(options.Width, options.Height),
            new Vector(96, 96));
        bitmap.Render(view);
        using var stream = new MemoryStream();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        var bytes = stream.ToArray();
        if (bytes.Length == 0)
        {
            Console.Error.WriteLine("screenshot: rendered frame is empty.");
            return 4;
        }

        File.WriteAllBytes(options.OutputPath, bytes);
        return 0;
    }

    // WinExe не получает консоль родителя: подключаем её, чтобы команды pwsh видели логи
    // и коды выхода. Без консоли (например, запуск из Explorer) сообщения просто теряются.
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);

    private const uint AttachParentProcess = 0xFFFFFFFF;

    private static void AttachParentConsole()
    {
        try
        {
            if (!AttachConsole(AttachParentProcess))
            {
                return;
            }

            Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
            Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
        }
        catch
        {
            // Консоль — удобство, а не условие работы режима: без неё PNG всё равно пишется.
        }
    }
}
