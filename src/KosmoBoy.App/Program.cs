using Avalonia;

namespace KosmoBoy.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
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
