using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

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
        Width = 1400;
        Height = 860;
        MinWidth = 960;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.Parse("#05080e"));
        Content = new GameView([.. args]);
    }
}
