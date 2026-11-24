using Avalonia;
using KosmoBoy.Diagnostics;

namespace KosmoBoy.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Диагностический лог (тикет 72): постоянно включён в игре, включая headless-скриншот.
        // Ошибки записи лог глушит сам, на запуск не влияют.
        DiagnosticsLog.Initialize(enabled: true);
        DiagnosticsLog.WriteStartup($"version={AssemblyVersionText.Of(typeof(Program).Assembly)} args={string.Join(" ", args)}");

        // Headless-скриншот (тикет 51): окно не создаём, классический запуск не трогаем.
        if (ScreenshotArgs.IsRequested(args))
        {
            return ScreenshotMode.Run(args);
        }

        App.StartupArgs = args;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();
}
