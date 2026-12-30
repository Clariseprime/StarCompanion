using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private void ScheduleThemeTip()
    {
        if (_themeTipTimer is not null) return;
        _themeTipTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(Random.Shared.Next(8, 19))
        };
        _themeTipTimer.Tick += (_, _) =>
        {
            if (_realExitInProgress || Dispatcher.HasShutdownStarted)
            {
                _themeTipTimer.Stop();
                _themeTipTimer = null;
                return;
            }
            if (!IsVisible || WindowState == WindowState.Minimized || _settingsOverlayOpen)
            {
                _themeTipTimer.Interval = TimeSpan.FromMinutes(Random.Shared.Next(2, 5));
                return;
            }
            _themeTipTimer.Stop();
            _themeTipTimer = null;
            ShowNotificationBubble("主题颜色可以在设置里切换哦～ (｡•̀ᴗ-)✧");
        };
        _themeTipTimer.Start();
    }

    private enum NotificationTone { Information, Success, StateChange, Driving, Warning, Error }
    private readonly List<NotificationBubble> _notificationBubbles = [];
    private StackPanel? _notificationHost;
    private readonly HashSet<Canvas> _notificationBursts = [];
    private sealed class NotificationBubble
    {
        internal required Border Surface;
        internal required TextBlock Title;
        internal required TextBlock Message;
        internal required Border IconSurface;
        internal required System.Windows.Shapes.Path Icon;
        internal required NotificationTone Tone;
        internal required Button Close;
        internal required DispatcherTimer Timer;
        internal required string MessageKey;
        internal Guid? InboxEntryId;
        internal Guid? ShipId;
        internal DateTimeOffset LastShownAt;
        internal int RepeatCount = 1;
        internal DateTimeOffset ExpiresAt;
        internal bool Closing;
    }
    private void ShowNotificationBubble(string message, NotificationTone tone = NotificationTone.Information, Guid? shipId = null)
    {
        if (_realExitInProgress || Dispatcher.HasShutdownStarted) return;
        var inboxEntry = RecordInboxNotification(message, tone, shipId);
        if (_notificationHost is null)
        {
            _notificationHost = new StackPanel { Width = 336, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, _page == "首页" ? 88 : 170, 24, 0) };
            System.Windows.Controls.Panel.SetZIndex(_notificationHost, 4000);
            Root.Children.Add(_notificationHost);
        }
        var compact = _page != "首页";
        UpdateNotificationPosition();
        var now = DateTimeOffset.UtcNow;
        var repeated = _notificationBubbles.LastOrDefault(item => !item.Closing && item.Tone == tone &&
            item.MessageKey == message && item.ShipId == shipId && now >= item.LastShownAt && now - item.LastShownAt <= TimeSpan.FromSeconds(5));
        if (repeated is not null)
        {
            repeated.InboxEntryId = inboxEntry?.Id;
            repeated.RepeatCount++;
            repeated.LastShownAt = now;
            repeated.ExpiresAt = now.AddSeconds(NotificationDurationSeconds(tone));
            repeated.Message.Text = $"{message} ×{repeated.RepeatCount}";
            return;
        }
        if (_notificationBubbles.Count >= 3)
        {
            var oldestRoutine = _notificationBubbles.FirstOrDefault(item => item.Tone != NotificationTone.Warning && item.Tone != NotificationTone.Error);
            DismissNotification(oldestRoutine ?? _notificationBubbles[0], false);
        }
        var title = Text(NotificationTitle(tone), compact ? 11 : 12, Secondary, true);
        title.TextWrapping = TextWrapping.NoWrap;
        var label = Text(message, compact ? 12 : 13, Primary, true);
        label.Margin = new Thickness(0, compact ? 3 : 4, 0, 0);
        label.TextWrapping = TextWrapping.Wrap;
        label.MaxHeight = compact ? 96 : 112;
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(NotificationIconGeometry(tone)), Width = compact ? 9 : 11, Height = compact ? 9 : 11, Stretch = Stretch.Uniform,
            StrokeThickness = 1.55, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Fill = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center
        };
        var iconSize = compact ? 17 : 20;
        var iconSurface = new Border { Width = iconSize, Height = iconSize, CornerRadius = new CornerRadius(iconSize / 2),
            Child = icon, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, compact ? 6 : 8, 0) };
        var heading = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        heading.Children.Add(iconSurface); heading.Children.Add(title);
        var text = new StackPanel { Margin = new Thickness(0, 0, compact ? 22 : 26, 0) };
        text.Children.Add(heading);
        text.Children.Add(label);
        var grid = new Grid();
        grid.Children.Add(text);
        var closeSize = compact ? 20d : 24d;
        var close = new Button { Width = closeSize, Height = closeSize, Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Style = (Style)FindResource("FlatButtonStyle"), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), Opacity = 0, Focusable = false, Cursor = Cursors.Hand,
            ToolTip = "关闭通知" };
        close.Content = new System.Windows.Shapes.Path { Data = Geometry.Parse("M2,2 L10,10 M10,2 L2,10"),
            Width = 10, Height = 10, Stretch = Stretch.Uniform, StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        grid.Children.Add(close);
        var surface = new Border { Child = grid, CornerRadius = new CornerRadius(compact ? 15 : 18),
            Padding = compact ? new Thickness(11, 8, 10, 9) : new Thickness(16, 13, 12, 14),
            Margin = new Thickness(0, 0, 0, 10), BorderThickness = new Thickness(1),
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = new TranslateTransform(), Opacity = 0, SnapsToDevicePixels = true };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(surface, true);
        var bubble = new NotificationBubble { Surface = surface, Title = title, Message = label, IconSurface = iconSurface, Icon = icon, Tone = tone, Close = close,
            Timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) }, MessageKey = message, LastShownAt = now,
            ExpiresAt = now.AddSeconds(NotificationDurationSeconds(tone)), InboxEntryId = inboxEntry?.Id, ShipId = shipId };
        close.Click += (_, e) => { e.Handled = true; DismissNotification(bubble, false, slideOut: true); };
        surface.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { e.Handled = true; DismissNotification(bubble, false, slideOut: true); }
        };
        surface.MouseEnter += (_, _) =>
        {
            if (bubble.Closing) return;
            close.Opacity = 1;
            surface.BeginAnimation(OpacityProperty, new DoubleAnimation(.85, TimeSpan.FromMilliseconds(120)));
        };
        surface.MouseLeave += (_, _) =>
        {
            if (bubble.Closing) return;
            close.Opacity = 0;
            surface.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        };
        bubble.Timer.Tick += (_, _) => { if (DateTimeOffset.UtcNow >= bubble.ExpiresAt) DismissNotification(bubble, true); };
        _notificationBubbles.Add(bubble);
        _notificationHost.Children.Add(surface);
        RefreshNotificationTheme();
        surface.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
        bubble.Timer.Start();
    }
    private void UpdateNotificationPosition()
    {
        if (_notificationHost is null) return;
        var compact = _page != "首页";
        _notificationHost.Width = compact ? 224 : 336;
        _notificationHost.Margin = compact ? new Thickness(0, 84, 20, 0) : new Thickness(0, 88, 24, 0);
    }
    private void RefreshNotificationTheme()
    {
        foreach (var item in _notificationBubbles)
        {
            item.Surface.Background = Panel;
            item.Surface.BorderBrush = new SolidColorBrush(Mix(Line.Color, Accent.Color, .3));
            item.Message.Foreground = Primary; item.Close.Foreground = Secondary;
            if (item.Close.Content is System.Windows.Shapes.Path cross) cross.Stroke = Secondary;
            ApplyNotificationTone(item, item.Tone);
        }
    }
    private void ApplyNotificationTone(NotificationBubble bubble, NotificationTone tone)
    {
        var color = NotificationColor(tone);
        bubble.Title.Text = NotificationTitle(tone);
        bubble.Title.Foreground = color;
        bubble.Icon.Stroke = color;
        var tint = (color as SolidColorBrush ?? Brush("#FFFFFF")).Color;
        bubble.IconSurface.Background = new SolidColorBrush(Color.FromArgb(30, tint.R, tint.G, tint.B));
    }
    private Brush NotificationColor(NotificationTone tone) => tone switch
    {
        NotificationTone.Success => Brush("#22A77C"),
        NotificationTone.StateChange or NotificationTone.Driving or NotificationTone.Information => Accent,
        NotificationTone.Warning => Brush("#C28B32"),
        NotificationTone.Error => Brush("#D95660"),
        _ => Accent
    };
    private static int NotificationDurationSeconds(NotificationTone tone) => tone is NotificationTone.Warning or NotificationTone.Error ? 8 : 6;
    private static string NotificationTitle(NotificationTone tone) => tone switch
    {
        NotificationTone.Success => "操作成功",
        NotificationTone.StateChange => "状态已更新",
        NotificationTone.Driving => "驾驶记录",
        NotificationTone.Warning => "请注意",
        NotificationTone.Error => "操作失败",
        _ => "星伴通知"
    };
    private static string NotificationIconGeometry(NotificationTone tone) => tone switch
    {
        NotificationTone.Success => "M2,7 L5.2,10.2 L12,2.2",
        NotificationTone.StateChange => "M1.5,9.5 L4.3,6.8 L6.5,8.6 L11.8,2.5",
        NotificationTone.Driving => "M1.5,9.8 L12,2 L8.3,12 L6.4,7.6 L1.5,9.8 M6.4,7.6 L12,2",
        NotificationTone.Warning => "M7,1 L13,12 L1,12 Z M7,4.2 L7,7.5 M7,10 L7,10.2",
        NotificationTone.Error => "M2,2 L12,12 M12,2 L2,12",
        _ => "M7,1 A6,6 0 1 0 7,13 A6,6 0 1 0 7,1 M7,6 L7,10 M7,3.5 L7,3.8"
    };
    private static bool SameNotificationStatus(ShipStatus left, ShipStatus right) =>
        left.Availability == right.Availability && left.Hull == right.Hull && left.Missiles == right.Missiles &&
        left.Ammunition == right.Ammunition && left.NeedsResupply == right.NeedsResupply && left.DamagePercent == right.DamagePercent;
    private string? FleetPreflightWarning(Ship ship)
    {
        var savedConcerns = new List<string>();
        if (ship.Status.Hull == HullCondition.Damaged) savedConcerns.Add("船体受损");
        if (ship.Status.Ammunition is SupplyLevel.Partial or SupplyLevel.Empty)
            savedConcerns.Add(ship.Status.Ammunition == SupplyLevel.Empty ? "实弹耗尽" : "实弹部分消耗");
        if (ship.Status.Missiles is SupplyLevel.Partial or SupplyLevel.Empty)
            savedConcerns.Add(ship.Status.Missiles == SupplyLevel.Empty ? "导弹耗尽" : "导弹部分消耗");
        var unconfirmed = ship.StatusNeedsUpdate || ship.Status.ConfirmedAt is null || FleetManagement.IsOverdue(ship, DateTimeOffset.UtcNow);
        if (savedConcerns.Count == 0 && !unconfirmed) return null;
        var lastState = savedConcerns.Count == 0 ? "状态待确认" : string.Join("、", savedConcerns);
        if (unconfirmed && savedConcerns.Count > 0) lastState += " · 整体状态待确认";
        return $"{ship.Name} · 按上次记录：{lastState}。这只是提醒，不会阻止开始驾驶。";
    }
    private void NotifyDrivingEnded(Ship ship, DateTimeOffset? sessionStartedAt = null)
    {
        if (ship.LastDrivingSessionSuppressed) return;
        var record = _vm.FlightJournal.Records.Where(item => item.ShipId == ship.Id && item.EndedAt is not null &&
                (sessionStartedAt is null || Math.Abs((item.StartedAt - sessionStartedAt.Value).TotalSeconds) < 2))
            .OrderByDescending(item => item.StartedAt).FirstOrDefault();
        var detail = record is { Interrupted: false } ? $"本次已记录 {JournalDuration(record.DurationSeconds)}" : "驾驶已结束";
        ShowNotificationBubble($"{ship.Name} · {detail}", NotificationTone.Driving);
    }
    private void DismissNotification(NotificationBubble bubble, bool burst, bool slideOut = false)
    {
        if (bubble.Closing) return;
        bubble.Closing = true; bubble.Timer.Stop();
        _notificationBubbles.Remove(bubble);
        if (burst && bubble.Surface.IsLoaded && IsVisible) BurstNotification(bubble.Surface);
        if (slideOut && !burst && bubble.Surface.IsLoaded)
        {
            var transform = (TranslateTransform)bubble.Surface.RenderTransform;
            var travel = Math.Max(72, bubble.Surface.ActualWidth + 56);
            var motion = new DoubleAnimation(0, travel, TimeSpan.FromMilliseconds(230))
            { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            motion.Completed += (_, _) => _notificationHost?.Children.Remove(bubble.Surface);
            transform.BeginAnimation(TranslateTransform.XProperty, motion);
            bubble.Surface.BeginAnimation(OpacityProperty, new DoubleAnimation(bubble.Surface.Opacity, 0, TimeSpan.FromMilliseconds(190))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
            return;
        }
        _notificationHost?.Children.Remove(bubble.Surface);
    }
    private void BurstNotification(Border surface)
    {
        // A bounded, window-local particle burst; no desktop overlay or snapshot of text.
        var position = surface.TranslatePoint(new Point(surface.ActualWidth / 2, surface.ActualHeight / 2), Root);
        var burst = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        System.Windows.Controls.Panel.SetZIndex(burst, 4001); Root.Children.Add(burst); _notificationBursts.Add(burst);
        var ring = new Ellipse { Width = 30, Height = 30, Stroke = Accent, StrokeThickness = 1.2,
            RenderTransformOrigin = new Point(.5, .5), Opacity = .65 };
        Canvas.SetLeft(ring, position.X - 15); Canvas.SetTop(ring, position.Y - 15);
        var expansion = new ScaleTransform(1, 1); ring.RenderTransform = expansion; burst.Children.Add(ring);
        expansion.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, 5.5, TimeSpan.FromMilliseconds(360)));
        expansion.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, 2.8, TimeSpan.FromMilliseconds(360)));
        ring.BeginAnimation(OpacityProperty, new DoubleAnimation(.65, 0, TimeSpan.FromMilliseconds(360)));
        for (int i = 0; i < 18; i++)
        {
            var angle = i * Math.PI * 2 / 18;
            var radius = 34 + (i % 4) * 13;
            var particle = new Ellipse { Width = i % 3 == 0 ? 5 : 3, Height = i % 3 == 0 ? 5 : 3,
                Fill = new SolidColorBrush(Mix(Accent.Color, Primary.Color, (i % 3) * .15)), Opacity = .85 };
            Canvas.SetLeft(particle, position.X - particle.Width / 2); Canvas.SetTop(particle, position.Y - particle.Height / 2);
            var move = new TranslateTransform(); particle.RenderTransform = move; burst.Children.Add(particle);
            var duration = TimeSpan.FromMilliseconds(420);
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(Math.Cos(angle) * radius * 1.7, duration)
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Math.Sin(angle) * radius, duration)
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            particle.BeginAnimation(OpacityProperty, new DoubleAnimation(.85, 0, duration));
        }
        var cleanup = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(460));
        cleanup.Completed += (_, _) => { Root.Children.Remove(burst); _notificationBursts.Remove(burst); };
        burst.BeginAnimation(OpacityProperty, cleanup);
    }
    private void ClearNotifications()
    {
        foreach (var bubble in _notificationBubbles.ToArray()) DismissNotification(bubble, false);
        foreach (var burst in _notificationBursts) Root.Children.Remove(burst);
        _notificationBursts.Clear();
        if (_notificationHost is not null) Root.Children.Remove(_notificationHost);
        _notificationHost = null;
    }
}
