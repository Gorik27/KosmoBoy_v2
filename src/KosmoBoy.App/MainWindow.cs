using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;

namespace KosmoBoy.App;

/// <summary>
/// Главное окно: карта занимает всё окно, панели рисуются поверх неё. До милестоуна 4
/// это единственное окно; отрыв панелей и вкладки — предмет тикета 22.
/// </summary>
internal sealed class MainWindow : Window
{
    public MainWindow(IReadOnlyList<string> args)
    {
        Title = "KosmoBoy — карта";
        // Иконка окна и панели задач (тикет 131).
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://KosmoBoy/Assets/kosmoboy.ico")));
        Width = 1400;
        Height = 860;
        MinWidth = 960;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#05080e"));
        var gameView = new GameView([.. args]);
        // Оверлей настоящих элементов Avalonia поверх нарисованных панелей GameView
        // (тикет 141): Canvas без фона клики пропускает вниз, элементам — нет.
        Content = new Panel
        {
            Children =
            {
                gameView,
                gameView.NodeOverlayHost,
            },
        };
    }
}
