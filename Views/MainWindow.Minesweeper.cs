using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StarCitizenFleetManager.Games.Minesweeper;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private MinesweeperView? _minesweeperView;

    private UIElement CreateMinesweeperPage(Action back)
    {
        _minesweeperView ??= new MinesweeperView(_userDataDirectory, back, Bg, Panel, Line, Accent, Primary, Secondary, Muted,
            (FontFamily)FindResource("InterfaceFontFamily"));
        return _minesweeperView;
    }
}
