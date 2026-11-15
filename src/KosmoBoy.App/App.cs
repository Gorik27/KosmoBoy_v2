using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;

namespace KosmoBoy.App;

/// <summary>
/// Точка входа интерфейса. Милестоун 3 показывает карту, камеру, три уровня вида, символы,
/// панель статуса и управление временем; панели и борткомпьютер приходят следующими тикетами.
/// </summary>
public sealed class App : Application
{
    /// <summary>Аргументы командной строки: первым может идти путь к сценарию.</summary>
    public static IReadOnlyList<string> StartupArgs { get; set; } = [];

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(StartupArgs);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
