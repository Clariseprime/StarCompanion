using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private readonly List<Button> _homeModuleEntranceTiles = [];
    private int _homeModuleEntranceVersion;
    private FrameworkElement? _homeGameStatsEntrancePanel;
    private int _homeGameStatsEntranceVersion;

    private static ScaleTransform? GetHomeTileScale(Button tile) => tile.RenderTransform switch
    {
        ScaleTransform scale => scale,
        TransformGroup group => group.Children.OfType<ScaleTransform>().FirstOrDefault(),
        _ => null
    };

    private static TranslateTransform? GetHomeTileTranslation(Button tile) => tile.RenderTransform switch
    {
        TranslateTransform translation => translation,
        TransformGroup group => group.Children.OfType<TranslateTransform>().FirstOrDefault(),
        _ => null
    };

    private void BeginHomeModuleEntrance(IReadOnlyList<Button> tiles)
    {
        if (!_returningHomeClock || tiles.Count == 0) return;
        var version = ++_homeModuleEntranceVersion;
        _homeModuleEntranceTiles.Clear();
        _homeModuleEntranceTiles.AddRange(tiles);
        if (_deferPageAppearance) return;

        // Start after the new Home visual tree has joined the window. This sequence
        // runs alongside the page fade and never delays the existing clock return.
        void Play()
        {
            if (version != _homeModuleEntranceVersion || !_returningHomeClock || _page != "首页") return;

            for (var index = 0; index < tiles.Count; index++)
            {
                var tile = tiles[index];
                var delay = (tiles[index].Tag as string) switch
                {
                    "概览" or "舰队" => 75, // Upper row in the current home grid
                    _ => 150                 // Lower row
                };
                var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
                var fade = new DoubleAnimation(.001, 1, TimeSpan.FromMilliseconds(245))
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    EasingFunction = easing
                };
                Timeline.SetDesiredFrameRate(fade, 60);
                fade.Completed += (_, _) =>
                {
                    if (version != _homeModuleEntranceVersion) return;
                    tile.BeginAnimation(OpacityProperty, null);
                    tile.Opacity = 1;
                };
                tile.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);

                var scale = GetHomeTileScale(tile);
                var translation = GetHomeTileTranslation(tile);
                if (scale is null || translation is null) continue;
                var scaleX = new DoubleAnimation(.96, 1, TimeSpan.FromMilliseconds(275))
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    EasingFunction = easing
                };
                var scaleY = new DoubleAnimation(.96, 1, TimeSpan.FromMilliseconds(275))
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    EasingFunction = easing
                };
                var settle = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(300))
                {
                    BeginTime = TimeSpan.FromMilliseconds(delay),
                    EasingFunction = easing
                };
                Timeline.SetDesiredFrameRate(scaleX, 60);
                Timeline.SetDesiredFrameRate(scaleY, 60);
                Timeline.SetDesiredFrameRate(settle, 60);
                settle.Completed += (_, _) =>
                {
                    if (version != _homeModuleEntranceVersion) return;
                    scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    scale.ScaleX = scale.ScaleY = 1;
                    translation.BeginAnimation(TranslateTransform.YProperty, null);
                    translation.Y = 0;
                };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleX, HandoffBehavior.SnapshotAndReplace);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleY, HandoffBehavior.SnapshotAndReplace);
                translation.BeginAnimation(TranslateTransform.YProperty, settle, HandoffBehavior.SnapshotAndReplace);
            }
        }
        if (tiles.All(tile => tile.IsLoaded)) Play();
        else Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Play));
    }

    private void BeginHomeGameStatsEntrance(FrameworkElement panel)
    {
        CancelHomeGameStatsEntrance();
        var version = ++_homeGameStatsEntranceVersion;
        var translation = new TranslateTransform(30, 0);
        panel.RenderTransform = translation;
        panel.Opacity = .001;
        _homeGameStatsEntrancePanel = panel;
        if (_deferPageAppearance) return;

        void Play()
        {
            if (version != _homeGameStatsEntranceVersion || !ReferenceEquals(_homeGameStatsEntrancePanel, panel) || _page != "首页") return;

            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
            var fade = new DoubleAnimation(.001, 1, TimeSpan.FromMilliseconds(340))
            {
                BeginTime = TimeSpan.FromMilliseconds(70),
                EasingFunction = easing
            };
            var slide = new DoubleAnimation(30, 0, TimeSpan.FromMilliseconds(390))
            {
                EasingFunction = easing
            };
            Timeline.SetDesiredFrameRate(fade, 60);
            Timeline.SetDesiredFrameRate(slide, 60);
            fade.Completed += (_, _) =>
            {
                if (version != _homeGameStatsEntranceVersion) return;
                panel.BeginAnimation(OpacityProperty, null);
                panel.Opacity = 1;
            };
            slide.Completed += (_, _) =>
            {
                if (version != _homeGameStatsEntranceVersion) return;
                translation.BeginAnimation(TranslateTransform.XProperty, null);
                translation.X = 0;
                _homeGameStatsEntrancePanel = null;
            };
            panel.BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
            translation.BeginAnimation(TranslateTransform.XProperty, slide, HandoffBehavior.SnapshotAndReplace);
        }
        if (panel.IsLoaded) Play();
        else Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Play));
    }

    private void CancelHomeGameStatsEntrance()
    {
        ++_homeGameStatsEntranceVersion;
        if (_homeGameStatsEntrancePanel is not { } panel) return;
        _homeGameStatsEntrancePanel = null;
        panel.BeginAnimation(OpacityProperty, null);
        panel.Opacity = 1;
        if (panel.RenderTransform is TranslateTransform translation)
        {
            translation.BeginAnimation(TranslateTransform.XProperty, null);
            translation.X = 0;
        }
    }

    private void CancelHomeModuleEntrance()
    {
        ++_homeModuleEntranceVersion;
        CancelHomeGameStatsEntrance();
        foreach (var tile in _homeModuleEntranceTiles)
        {
            tile.BeginAnimation(OpacityProperty, null);
            tile.Opacity = 1;
            if (GetHomeTileScale(tile) is { } scale)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = scale.ScaleY = 1;
            }
            if (GetHomeTileTranslation(tile) is { } translation)
            {
                translation.BeginAnimation(TranslateTransform.YProperty, null);
                translation.Y = 0;
            }
        }
        _homeModuleEntranceTiles.Clear();
    }
}
