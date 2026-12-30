using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private bool _showUnreadInboxOnly;
    private readonly HashSet<string> _remindersShownWhileHistoryDisabled = [];
    private void ToggleNotificationInbox()
    {
        if (_notificationInboxPopup is null) return;
        if (_notificationInboxPopup.IsOpen) { _notificationInboxPopup.IsOpen = false; return; }
        _notificationInbox.Prune();
        var content = (FrameworkElement)BuildNotificationInboxPanel();
        if (ActualWidth > 40) content.Width = Math.Max(260, Math.Min(370, ActualWidth - 40));
        _notificationInboxPopup.Child = content;
        if (_notificationBellButton is not null)
        {
            var left = _notificationBellButton.TranslatePoint(new Point(0, 0), this).X;
            _notificationInboxPopup.HorizontalOffset = ActualWidth - 20 - content.Width - left;
        }
        _notificationInboxPopup.IsOpen = true;
    }
    private UIElement BuildNotificationInboxPanel()
    {
        var panel = new StackPanel();
        var header = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        header.ColumnDefinitions.Add(new ColumnDefinition()); header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(Text("通知", 16, Primary, true));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var markAll = Action("全部已读", () => { _notificationInbox.MarkAllRead(); RefreshNotificationInbox(); });
        markAll.Padding = new Thickness(8, 4, 8, 4); markAll.Margin = new Thickness(0, 0, 5, 0); actions.Children.Add(markAll);
        var deleteAll = Action("清空", () =>
        {
            if (MessageBox.Show(this, "要删除通知中心里的全部通知吗？当前显示的气泡也会关闭。此操作无法撤销。", "清空通知", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
            _notificationInbox.DeleteAll();
            foreach (var bubble in _notificationBubbles.ToArray()) DismissNotification(bubble, false, slideOut: true);
            RefreshNotificationInbox();
        });
        deleteAll.Padding = new Thickness(8, 4, 8, 4); deleteAll.Margin = new Thickness(0); actions.Children.Add(deleteAll);
        Grid.SetColumn(actions, 1); header.Children.Add(actions); panel.Children.Add(header);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        Button Tab(string label, bool unread)
        {
            var button = Action(label, () => { _showUnreadInboxOnly = unread; RefreshNotificationInbox(); });
            button.Padding = new Thickness(10, 5, 10, 5); button.Margin = new Thickness(0, 0, 6, 0);
            if (_showUnreadInboxOnly == unread) { button.Background = Accent; button.Foreground = Brushes.White; }
            return button;
        }
        tabs.Children.Add(Tab("全部", false)); tabs.Children.Add(Tab($"未读 {Math.Min(_notificationInbox.UnreadCount, 99)}", true)); panel.Children.Add(tabs);
        var entries = _notificationInbox.Entries.OrderByDescending(x => x.CreatedAt).Where(x => !_showUnreadInboxOnly || !x.IsRead).ToArray();
        var rows = new StackPanel();
        if (entries.Length == 0) rows.Children.Add(new Border { Padding = new Thickness(16, 22, 16, 22), Child = Text(_showUnreadInboxOnly ? "没有未读通知" : "暂时没有通知", 13, Secondary) });
        foreach (var entry in entries)
        {
            var card = new Border { Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1), BorderBrush = entry.IsRead ? Line : Accent, Background = entry.IsRead ? Panel : Brush(ThemeSurface("#24242A", "#FFFFFF")) };
            var body = new StackPanel();
            var top = new Grid(); top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = Text(entry.Title + (entry.RepeatCount > 1 ? $" ×{entry.RepeatCount}" : ""), 12, entry.IsRead ? Secondary : Accent, true); title.TextTrimming = TextTrimming.CharacterEllipsis; top.Children.Add(title);
            var time = Text(FormatInboxAge(entry.CreatedAt), 10, Muted); Grid.SetColumn(time, 1); top.Children.Add(time);
            var closeIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M3,3 L11,11 M11,3 L3,11"), Width = 10, Height = 10, Stretch = Stretch.Uniform, Stroke = Secondary, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            var delete = new Button { Content = closeIcon, Style = (Style)FindResource("ChromeIconButtonStyle"), Width = 24, Height = 24, Padding = new Thickness(0), Margin = new Thickness(7, -3, -3, 0), Background = Brushes.Transparent, Foreground = Secondary, BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = "删除这条通知", VerticalAlignment = VerticalAlignment.Top };
            System.Windows.Automation.AutomationProperties.SetName(delete, "删除这条通知");
            delete.MouseEnter += (_, _) => closeIcon.Stroke = Accent;
            delete.MouseLeave += (_, _) => closeIcon.Stroke = Secondary;
            delete.Click += (_, e) =>
            {
                e.Handled = true;
                _notificationInbox.Delete(entry);
                foreach (var bubble in _notificationBubbles.Where(x => x.InboxEntryId == entry.Id).ToArray()) DismissNotification(bubble, false, slideOut: true);
                RefreshNotificationInbox();
            };
            Grid.SetColumn(delete, 2); top.Children.Add(delete); body.Children.Add(top);
            var message = Text(entry.Message, 12, Primary); message.Margin = new Thickness(0, 4, 0, 0); message.MaxHeight = 54; body.Children.Add(message);
            if (entry.ShipId is not null) { var hint = Text("点击查看相关舰船", 10, Secondary); hint.Margin = new Thickness(0, 3, 0, 0); body.Children.Add(hint); }
            card.Child = body;
            card.Cursor = System.Windows.Input.Cursors.Hand;
            card.MouseLeftButtonUp += (_, e) =>
            {
                if (IsInsideElement(e.OriginalSource as DependencyObject, delete)) { e.Handled = true; return; }
                e.Handled = true; _notificationInbox.MarkRead(entry); _notificationInboxPopup!.IsOpen = false;
                if (entry.ShipId is { } id && _vm.Ships.FirstOrDefault(x => x.Id == id) is { } ship) NavigateToLocationShip(ship);
                UpdateNotificationBadge();
            };
            rows.Children.Add(card);
        }
        var scroll = new ScrollViewer { Content = rows, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        panel.Children.Add(scroll);
        return new Border { Width = 370, MaxHeight = 470, Padding = new Thickness(14), CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(1), BorderBrush = Line, Background = Panel, Effect = SoftShadow(20, 5, .22), Child = panel };
    }
    private static string FormatInboxAge(DateTimeOffset at)
    {
        var age = DateTimeOffset.Now - at.ToLocalTime();
        if (age.TotalMinutes < 1) return "刚刚";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}分钟前";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours}小时前";
        if (age.TotalDays < 7) return $"{(int)age.TotalDays}天前";
        return at.ToLocalTime().ToString("M月d日");
    }
    private void RefreshNotificationInbox()
    {
        UpdateNotificationBadge();
        if (_notificationInboxPopup?.IsOpen == true) _notificationInboxPopup.Child = BuildNotificationInboxPanel();
    }
    private void UpdateNotificationBadge()
    {
        if (_notificationBadge is null || _notificationBellButton?.Tag is not Border badge) return;
        var count = _notificationInbox.UnreadCount;
        badge.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _notificationBadge.Text = count > 99 ? "99+" : count.ToString();
        badge.Width = count > 99 ? 22 : 15;
    }
    private InboxEntry? RecordInboxNotification(string message, NotificationTone tone, Guid? shipId = null)
    {
        var category = tone switch
        {
            NotificationTone.Success or NotificationTone.Information => InboxCategory.Operations,
            NotificationTone.StateChange => InboxCategory.Status,
            NotificationTone.Driving => InboxCategory.Flight,
            NotificationTone.Warning => InboxCategory.Reminder,
            _ => InboxCategory.Error
        };
        var entry = _notificationInbox.Add(category, NotificationTitle(tone), message, shipId, DateTimeOffset.UtcNow);
        UpdateNotificationBadge();
        return entry;
    }
    private static bool IsInsideElement(DependencyObject? element, DependencyObject ancestor)
    {
        while (element is not null)
        {
            if (ReferenceEquals(element, ancestor)) return true;
            element = element is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                ? System.Windows.Media.VisualTreeHelper.GetParent(element)
                : element is FrameworkContentElement content ? content.Parent : null;
        }
        return false;
    }
    private void CheckUnknownStatusReminders()
    {
        if (!_fleetWorkflowReady || _page != "舰队" || _realExitInProgress) return;
        var now = DateTimeOffset.UtcNow;
        var due = _vm.Ships.Where(ship => !ship.IsStored && (ship.StatusNeedsUpdate || ship.Status.ConfirmedAt is null))
            .Where(ship => now - PendingSince(ship) >= TimeSpan.FromDays(14))
            .Where(ship => !(ship.LocationConfirmedAt is { } locationAt && now - locationAt >= TimeSpan.FromDays(30)))
            .Where(ship => _notificationInbox.IsEnabled(InboxCategory.Reminder)
                ? !_notificationInbox.IsReminderCycleRecorded(ReminderCycleKey(ship))
                : !_remindersShownWhileHistoryDisabled.Contains(ReminderCycleKey(ship))).ToArray();
        if (due.Length == 0) return;
        if (_notificationInbox.IsEnabled(InboxCategory.Reminder))
            _notificationInbox.RecordReminderCycles(due.Select(ReminderCycleKey));
        else foreach (var ship in due) _remindersShownWhileHistoryDisabled.Add(ReminderCycleKey(ship));
        var first = due[0];
        var message = due.Length == 1 ? $"{first.Name} 已超过14天未确认状态。" : $"有 {due.Length} 艘舰船已超过14天未确认状态。";
        ShowNotificationBubble(message, NotificationTone.Warning, first.Id);
    }
    private static DateTimeOffset PendingSince(Ship ship) => ship.StatusNeedsUpdateSince ?? ship.Status.ConfirmedAt ?? new DateTimeOffset(ship.CreatedAt).ToUniversalTime();
    private static string ReminderCycleKey(Ship ship) => $"{ship.Id:N}:{PendingSince(ship).UtcTicks}:{ship.Location.Trim().ToUpperInvariant()}:{ship.LocationConfirmedAt?.UtcTicks}";
    private UIElement NotificationInboxSettings()
    {
        var section = new StackPanel();
        section.Children.Add(Text("通知收件箱", 15, Primary, true));
        section.Children.Add(Text("气泡仍会即时显示；关闭分类只停止收入铃铛历史。普通通知保留7天，状态、驾驶和提醒保留14天，失败保留30天。", 11, Secondary));
        var options = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        var names = new (InboxCategory Category, string Name)[] { (InboxCategory.Operations, "操作结果"), (InboxCategory.Status, "状态更新"), (InboxCategory.Flight, "驾驶记录"), (InboxCategory.Reminder, "主动提醒"), (InboxCategory.Error, "操作失败") };
        foreach (var (category, name) in names)
        {
            var check = new CheckBox { Content = name, IsChecked = _notificationInbox.IsEnabled(category), Foreground = Primary, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 16, 5), VerticalAlignment = VerticalAlignment.Center };
            check.Checked += (_, _) => { _notificationInbox.SetEnabled(category, true); if (category == InboxCategory.Reminder) CheckUnknownStatusReminders(); };
            check.Unchecked += (_, _) => _notificationInbox.SetEnabled(category, false);
            options.Children.Add(check);
        }
        section.Children.Add(options); return section;
    }
}
