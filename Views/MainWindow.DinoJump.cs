using System.Windows;
using System.Windows.Media;
using StarCitizenFleetManager.Games.DinoJump;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private bool _showStarHubDinoJump;
    private DinoJumpView? _dinoJumpView;

    private UIElement CreateDinoJumpPage(Action back)
    {
        // Keep keyboard focus on the game surface; the page host must not draw a
        // full-page focus adorner when the player uses the keyboard.
        _content.Focusable = false;
        _content.IsTabStop = false;
        _content.FocusVisualStyle = null;
        _dinoJumpView ??= new DinoJumpView(_userDataDirectory, back, Panel, Line, Primary, Secondary, Muted,
            (FontFamily)FindResource("InterfaceFontFamily"), Action);
        return _dinoJumpView;
    }
}
