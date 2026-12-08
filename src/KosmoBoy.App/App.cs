using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;

namespace KosmoBoy.App;

/// <summary>
/// Точка входа интерфейса. Милестоун 3 показывает карту, камеру, три уровня вида, символы,
/// панель статуса и управление временем; панели и борткомпьютер приходят следующими тикетами.
/// </summary>
public sealed class App : Application
{
    /// <summary>Аргументы командной строки: первым может идти путь к сценарию.</summary>
    public static IReadOnlyList<string> StartupArgs { get; set; } = [];

    public App()
    {
        // Тема для настоящих элементов поверх нарисованных панелей (тикет 141): без неё
        // ComboBox панели узла не имеет шаблона и не отображается.
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(StartupArgs);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
