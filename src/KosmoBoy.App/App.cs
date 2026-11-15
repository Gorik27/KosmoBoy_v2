using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace KosmoBoy.App;

/// <summary>
/// Точка входа интерфейса. Милестоун 0 держит только окно-заглушку: карта, панели,
/// ввод и кадровый таймер — предмет милестоуна 3.
/// </summary>
public sealed class App : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new Window
            {
                Title = "KosmoBoy",
                Width = 1280,
                Height = 720,
                Content = new TextBlock
                {
                    Text = "KosmoBoy — каркас решения. Интерфейс появится на милестоуне 3.",
                    Margin = new Thickness(24),
                },
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
