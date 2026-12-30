using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private Action? _flightJournalRefresh;
    private Action? _flightJournalTick;
    private bool _flightJournalCheckpointBusy;
    private string? _flightJournalSaveError;
    private async Task CheckpointFlightJournalAsync(DateTimeOffset now)
    {
        if (_flightJournalCheckpointBusy || !_fleetWorkflowReady) return;
        _flightJournalCheckpointBusy = true;
        try { await _vm.FlightJournal.CheckpointAsync(_vm.Ships.Select(ship => ship.Copy()).ToList(), now); _flightJournalSaveError = null; }
        catch (Exception ex) { _flightJournalSaveError = "飞行日志检查点保存失败：" + ex.Message; }
        finally { _flightJournalCheckpointBusy = false; }
    }

    private Button FlightJournalButton(Ship ship, bool compact = false)
    {
        var button = FleetOperationButton("飞行日志", Brush("#E1ECFA"), Brush("#24374E"), Brush("#C2D4EF"),
            Brush("#BFD2EC"), Brush("#AFC4E3"), compact ? 104 : 112, hoverScale: 1);
        button.MinHeight = compact ? 38 : 44; button.Padding = new Thickness(10, 6, 11, 6);
        button.FontSize = compact ? 12 : 13; button.Margin = new Thickness(8, 1, 0, 1);
        button.VerticalAlignment = VerticalAlignment.Center;
        SetFleetButtonIconLabel(button, "M8,4 C6,2 3,2 1,3 L1,14 C4,13 6,13 8,15 C10,13 12,13 15,14 L15,3 C12,2 10,2 8,4 Z M8,4 L8,15", iconForeground: Brush("#4C76AD"));
        button.ToolTip = $"查看 #{ship.Number} 的飞行日志";
        button.Click += (_, _) => ShowFlightJournal(ship, button);
        return button;
    }

    private string JournalLocationName(string location) => string.IsNullOrWhiteSpace(location) ? "未记录"
        : _locations.Entries.FirstOrDefault(entry => entry.Matches(location))?.DisplayName
            ?? _locationCatalog.FirstOrDefault(entry => entry.NameEnglish.Equals(location.Trim(), StringComparison.OrdinalIgnoreCase) || entry.NameChinese.Equals(location.Trim(), StringComparison.OrdinalIgnoreCase))?.NameChinese
            ?? location;
    private bool JournalLocationMatches(string recorded, string selected) =>
        recorded.Equals(selected, StringComparison.OrdinalIgnoreCase) ||
        _locations.Entries.Any(entry => entry.Matches(recorded) && entry.Matches(selected)) ||
        _locationCatalog.Any(entry =>
            (entry.NameEnglish.Equals(recorded.Trim(), StringComparison.OrdinalIgnoreCase) || entry.NameChinese.Equals(recorded.Trim(), StringComparison.OrdinalIgnoreCase)) &&
            (entry.NameEnglish.Equals(selected.Trim(), StringComparison.OrdinalIgnoreCase) || entry.NameChinese.Equals(selected.Trim(), StringComparison.OrdinalIgnoreCase)));
    private static string JournalDuration(double seconds)
    {
        var minutes = Math.Max(0, (long)(seconds / 60));
        if (minutes == 0) return $"{Math.Max(0, (long)seconds)}秒";
        return minutes >= 60 ? $"{minutes / 60}小时 {minutes % 60:00}分" : $"{minutes}分钟";
    }
    private Border JournalTag(string caption, string color)
    {
        var colors = FleetSemanticColors(color);
        var label = Text(caption, 10.5, colors.Foreground, true);
        label.TextWrapping = TextWrapping.NoWrap;
        label.VerticalAlignment = VerticalAlignment.Center;
        return new Border
        {
            Child = label, Background = colors.Background,
            BorderBrush = colors.Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(7, 3, 7, 3), Margin = new Thickness(0, 2, 5, 2)
        };
    }
    private static string JournalExperienceColor(string value) => value switch
    {
        "含炸船" => "#C94755", "涉及索赔" => "#B78128", "曾受损" => "#BC8A34",
        "平安返航" => "#269C74", _ => "#8190A3"
    };

    private void ShowFlightJournal(Ship ship, FrameworkElement? origin = null)
    {
        if (_fleetOverlay is not null || _realExitInProgress) return;
        if (_vm.FlightJournal.LoadError is { } error)
        {
            MessageBox.Show(this, error, "飞行日志未能读取", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var time = "全部"; var location = "全部地点"; var role = "任意位置"; var experience = "全部经历";
        var startDate = DateTime.Today.AddDays(-2); var endDate = DateTime.Today;
        var mergedRoute = false;
        var shownLimit = 50;
        var shell = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto })
            shell.RowDefinitions.Add(new RowDefinition { Height = height });

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var close = FleetOperationButton("关闭", Panel, Primary, Line, NavigationHoverBrush(), Panel, 54, hoverScale: 1);
        close.Height = 34; close.MinHeight = 34; close.VerticalAlignment = VerticalAlignment.Top;
        close.Margin = new Thickness(10, 0, 0, 0); close.Click += (_, _) => CloseFleetDialog();
        DockPanel.SetDock(close, Dock.Right); header.Children.Add(close);
        var heading = new StackPanel();
        heading.Children.Add(Text("飞行日志", 23, Primary, true));
        heading.Children.Add(Text($"#{ship.Number}  {ship.Name}  ·  {FleetShipNames(ship).English}", 12, Secondary, true));
        var summary = Text("", 11.5, Accent, true); summary.Margin = new Thickness(0, 5, 0, 0); heading.Children.Add(summary);
        header.Children.Add(heading); shell.Children.Add(header);

        var timeArea = new StackPanel { Margin = new Thickness(0, 0, 0, 9) };
        var timeButtons = new WrapPanel(); timeArea.Children.Add(timeButtons);
        var routeModes = new WrapPanel { Margin = new Thickness(0, 2, 0, 3) };
        timeArea.Children.Add(routeModes);
        void DrawRouteModes()
        {
            routeModes.Children.Clear();
            foreach (var mode in new[] { false, true })
            {
                var button = FleetOperationButton(mode ? "单一地点图" : "逐站经历线", mergedRoute == mode ? NavigationHoverBrush() : Panel,
                    mergedRoute == mode ? Accent : Secondary, mergedRoute == mode ? Accent : Line, NavigationHoverBrush(), Panel, 112, hoverScale: 1);
                button.Height = 31; button.MinHeight = 31; button.Margin = new Thickness(0, 0, 6, 0);
                button.Click += (_, _) => { mergedRoute = mode; DrawRouteModes(); DrawRecords(); };
                routeModes.Children.Add(button);
            }
            var tip = Text("悬停节点看状态 · 悬停航段看用时", 10.5, Muted);
            tip.VerticalAlignment = VerticalAlignment.Center; tip.Margin = new Thickness(6, 0, 0, 0); routeModes.Children.Add(tip);
        }
        var customDates = new WrapPanel { Margin = new Thickness(0, 6, 0, 2), Visibility = Visibility.Collapsed };
        var firstDate = new DatePicker { SelectedDate = startDate, Width = 146, Height = 34, Background = Panel, Foreground = Primary, BorderBrush = Line };
        var lastDate = new DatePicker { SelectedDate = endDate, Width = 146, Height = 34, Background = Panel, Foreground = Primary, BorderBrush = Line };
        void StyleDateInput(DatePicker picker)
        {
            picker.ApplyTemplate();
            if (picker.Template.FindName("PART_TextBox", picker) is DatePickerTextBox input)
            {
                input.Style = (Style)FindResource("RoundedTextBoxStyle");
                input.Background = Panel; input.Foreground = Primary; input.BorderBrush = Line;
                input.BorderThickness = new Thickness(1); input.Padding = new Thickness(5, 2, 5, 2);
                input.Height = 32; input.VerticalContentAlignment = VerticalAlignment.Center;
                input.FontWeight = FontWeights.ExtraBold; input.FocusVisualStyle = null;
            }
        }
        // The native calendar is a separate light popup; give it an explicit ink
        // colour rather than inheriting white text from a dark application theme.
        var calendarStyle = new Style(typeof(Calendar));
        calendarStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brush("#26343B")));
        calendarStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.White));
        calendarStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.ExtraBold));
        firstDate.CalendarStyle = calendarStyle; lastDate.CalendarStyle = calendarStyle;
        firstDate.Loaded += (_, _) => StyleDateInput(firstDate); lastDate.Loaded += (_, _) => StyleDateInput(lastDate);
        customDates.IsVisibleChanged += (_, _) => { if (customDates.IsVisible) { StyleDateInput(firstDate); StyleDateInput(lastDate); } };
        customDates.Children.Add(firstDate);
        var toText = Text("至", 12, Secondary); toText.Margin = new Thickness(9, 7, 9, 0); customDates.Children.Add(toText);
        customDates.Children.Add(lastDate); timeArea.Children.Add(customDates);
        Grid.SetRow(timeArea, 1); shell.Children.Add(timeArea);

        var filters = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        var searchRow = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
        var clear = FleetOperationButton("清空筛选", Panel, Secondary, Line, NavigationHoverBrush(), Panel, 86, hoverScale: 1);
        clear.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(clear, Dock.Right); searchRow.Children.Add(clear);
        var searchHost = new Grid();
        var search = FleetInput("搜索飞行日志", "", hoverScale: 1, pressedScale: 1);
        search.Height = 38; search.Margin = new Thickness(0); search.Padding = new Thickness(17, 2, 5, 2);
        search.VerticalContentAlignment = VerticalAlignment.Center; searchHost.Children.Add(search);
        searchHost.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M6.5,2.5 A4,4 0 1 0 6.5,10.5 A4,4 0 1 0 6.5,2.5 M9.5,9.5 L14,14"),
            Width = 15, Height = 15, Stretch = Stretch.Uniform, Stroke = Secondary, StrokeThickness = 1.6,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(11, 0, 0, 0), IsHitTestVisible = false
        });
        var hint = Text("搜索地点、经历或备注", 11, Muted); hint.Margin = new Thickness(35, 0, 5, 0);
        hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false; searchHost.Children.Add(hint);
        searchRow.Children.Add(searchHost); filters.Children.Add(searchRow);
        var facetHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        filters.Children.Add(facetHost); Grid.SetRow(filters, 2); shell.Children.Add(filters);

        var recordsPanel = new StackPanel { Background = Brushes.Transparent };
        var scroll = new ScrollViewer
        {
            Content = recordsPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, FocusVisualStyle = null,
            Background = Brushes.Transparent
        };
        // Handle vertical wheel input before a nested horizontal route viewer can
        // consume it, including transparent space between nodes and records.
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0) return;
            var distance = SystemParameters.WheelScrollLines < 0 ? scroll.ViewportHeight : Math.Max(1, SystemParameters.WheelScrollLines) * 20;
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta / 120d * distance);
            e.Handled = true;
        };
        Grid.SetRow(scroll, 3); shell.Children.Add(scroll);
        var footer = Text("逐次日志从启用后开始记录 · 地点来自手动更新 · 时长胶囊仅展示", 10.5, Muted);
        footer.TextWrapping = TextWrapping.Wrap; footer.Margin = new Thickness(0, 10, 0, 0);
        Grid.SetRow(footer, 4); shell.Children.Add(footer);

        List<FlightJournalEntry> filtered = [];
        var liveLabels = new List<(FlightJournalEntry Record, TextBlock Label)>();
        (DateTimeOffset? From, DateTimeOffset? To) Bounds()
        {
            DateTimeOffset At(DateTime date) => new(DateTime.SpecifyKind(date, DateTimeKind.Unspecified), TimeZoneInfo.Local.GetUtcOffset(date));
            var today = DateTime.Today;
            return time switch
            {
                "今日" => (At(today), At(today.AddDays(1))),
                "昨日" => (At(today.AddDays(-1)), At(today)),
                "最近3天" => (At(today.AddDays(-2)), At(today.AddDays(1))),
                "最近7天" => (At(today.AddDays(-6)), At(today.AddDays(1))),
                "自定义日期" => (At(startDate), At(endDate.AddDays(1))),
                _ => (null, null)
            };
        }
        bool SearchMatches(FlightJournalEntry record) => FlightJournalRules.MatchesSearch(record, search.Text) ||
            record.Events.Any(e => JournalLocationName(e.Location).Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) || e.Kind.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase));
        bool LocationMatches(FlightJournalEntry record, string value, string position) => FlightJournalRules.MatchesLocation(record, value, position, JournalLocationMatches);
        void UpdateLive()
        {
            var now = DateTimeOffset.UtcNow; var bounds = Bounds();
            summary.Text = $"{filtered.Count} 条记录  ·  范围内 {JournalDuration(filtered.Sum(record => FlightJournalRules.SecondsInRange(record, bounds.From, bounds.To, now)))}";
            foreach (var (record, label) in liveLabels)
                label.Text = JournalDuration(record.EndedAt is null ? (now - record.StartedAt).TotalSeconds : record.DurationSeconds);
            if (_flightJournalSaveError is not null) { footer.Text = _flightJournalSaveError; footer.Foreground = Brush("#CA7955"); }
        }
        void DrawTimeButtons()
        {
            timeButtons.Children.Clear();
            foreach (var option in new[] { "今日", "昨日", "最近3天", "最近7天", "全部", "自定义日期" })
            {
                var selected = time == option;
                var button = FleetOperationButton(option, selected ? NavigationHoverBrush() : Panel, selected ? Accent : Primary,
                    selected ? Accent : Line, NavigationHoverBrush(), Panel, 65, hoverScale: 1);
                button.Height = 34; button.MinHeight = 34; button.Padding = new Thickness(10, 4, 10, 4); button.Margin = new Thickness(0, 0, 6, 5);
                button.Click += (_, _) =>
                {
                    time = option == "自定义日期" && time == option ? "全部" : option;
                    if (time != "自定义日期") { firstDate.IsDropDownOpen = false; lastDate.IsDropDownOpen = false; }
                    customDates.Visibility = time == "自定义日期" ? Visibility.Visible : Visibility.Collapsed;
                    DrawTimeButtons(); Refresh();
                };
                timeButtons.Children.Add(button);
            }
        }
        void Refresh()
        {
            var bounds = Bounds(); var now = DateTimeOffset.UtcNow;
            var scope = _vm.FlightJournal.Records.Where(record => record.ShipId == ship.Id && SearchMatches(record) &&
                (time != "自定义日期" || startDate <= endDate) && FlightJournalRules.Overlaps(record, bounds.From, bounds.To, now)).ToList();
            var facets = new WrapPanel();
            void Picker(string value, IEnumerable<string> options, Action<string> changed, double width)
            {
                var choices = options.Prepend(value).Distinct(StringComparer.OrdinalIgnoreCase);
                var host = new Border { Child = ThemePicker(value, choices, changed, width, fleetOptionFeedback: true), Margin = new Thickness(0, 0, 7, 5) };
                facets.Children.Add(host);
            }
            var places = scope.Where(record => FlightJournalRules.MatchesExperience(record, experience))
                .SelectMany(record => FlightJournalRules.Visits(record, JournalLocationMatches)).Select(visit => JournalLocationName(visit.Location)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(value => value);
            Picker(location, new[] { "全部地点" }.Concat(places), value => { location = value; role = "任意位置"; Refresh(); }, 165);
            if (location != "全部地点")
            {
                var roles = new[] { "任意位置", "始发", "途中", "终点" }.Where(position => position == "任意位置" ||
                    scope.Any(record => FlightJournalRules.MatchesExperience(record, experience) && LocationMatches(record, location, position)));
                Picker(role, roles, value => { role = value; Refresh(); }, 124);
            }
            var experiences = FlightJournalRules.Experiences.Where(option => option == "全部经历" ||
                scope.Any(record => LocationMatches(record, location, role) && FlightJournalRules.MatchesExperience(record, option)));
            Picker(experience, experiences, value => { experience = value; Refresh(); }, 150);
            var explanation = Text("经历可重叠 · 平安返航依据已记录状态判断", 10.5, Muted);
            explanation.VerticalAlignment = VerticalAlignment.Center; explanation.Margin = new Thickness(2, 0, 0, 4);
            explanation.ToolTip = "同一次航行可同时含炸船、受损与索赔。未知状态不会被判为平安返航。";
            facets.Children.Add(explanation); facetHost.Content = facets;
            filtered = scope.Where(record => LocationMatches(record, location, role) && FlightJournalRules.MatchesExperience(record, experience))
                .OrderBy(record => record.EndedAt is null ? 0 : 1).ThenByDescending(record => record.StartedAt).ToList();
            shownLimit = 50; DrawRecords();
        }
        void DrawRecords()
        {
            var offset = scroll.VerticalOffset;
            recordsPanel.Children.Clear(); liveLabels.Clear();
            if (filtered.Count == 0)
            {
                var empty = Text(time == "自定义日期" && startDate > endDate ? "开始日期不能晚于结束日期。"
                    : _vm.FlightJournal.Records.Any(record => record.ShipId == ship.Id) ? "当前条件没有匹配记录，可调整或清空筛选。"
                    : "这艘船还没有逐次飞行日志。开始驾驶后会自动记录，旧累计时长不会被拆成虚构日志。", 13, Secondary, true);
                empty.TextWrapping = TextWrapping.Wrap; empty.Margin = new Thickness(8, 26, 8, 26); recordsPanel.Children.Add(empty);
            }
            string? day = null;
            foreach (var record in filtered.Take(shownLimit))
            {
                var group = record.EndedAt is null ? "正在记录" : record.StartedAt.LocalDateTime.ToString("yyyy年M月d日  dddd");
                if (group != day)
                {
                    var heading = Text(group, 12, Secondary, true); heading.Margin = new Thickness(4, 7, 0, 4); recordsPanel.Children.Add(heading); day = group;
                }
                var row = new StackPanel();
                var title = new DockPanel { LastChildFill = true };
                var menu = FleetOperationButton("•••", Panel, Primary, Line, NavigationHoverBrush(), Panel, 32, hoverScale: 1);
                menu.Width = 34; menu.MinHeight = 28; menu.Height = 28; menu.Padding = new Thickness(0);
                menu.Margin = new Thickness(8, 0, 0, 0); menu.ToolTip = "备注、勘误与删除";
                DockPanel.SetDock(menu, Dock.Right); title.Children.Add(menu);
                menu.Click += (_, _) =>
                {
                    var popup = JournalMenu(menu);
                    void Item(string caption, Action action, bool enabled = true)
                    {
                        var item = new MenuItem { Header = caption, IsEnabled = enabled, FontWeight = FontWeights.Bold };
                        item.Click += (_, _) => action(); popup.Items.Add(item);
                    }
                    Item(string.IsNullOrEmpty(record.Note) ? "添加备注" : "修改备注", () => JournalEditWindow(record, false, Refresh));
                    var canEdit = record.EndedAt is not null && !record.RecoveryOpen;
                    Item("勘误地点", () => JournalEditWindow(record, true, Refresh), canEdit && record.Events.Count > 0);
                    Item("删除本次记录", async () =>
                    {
                        if (MessageBox.Show(this, "删除这条飞行日志？累计驾驶时长保持不变。", "删除记录", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                        await RunFleetOperationAsync(async () =>
                        {
                            await _vm.FlightJournal.DeleteAsync(record.Id); Refresh();
                            ShowFleetToast("飞行记录已删除 · 累计驾驶时长保持不变", NotificationTone.Success);
                        });
                    }, canEdit);
                    menu.ContextMenu = popup; popup.IsOpen = true;
                };
                var resultText = record.EndedAt is null ? "进行中" : record.Interrupted ? "已中断" : "已结束";
                var resultColor = Brush(record.EndedAt is null ? "#21A7CF" : record.Interrupted ? "#8792A1" : "#37B85E");
                var resultContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                resultContent.Children.Add(new System.Windows.Shapes.Ellipse { Width = 7, Height = 7, Fill = resultColor,
                    Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                resultContent.Children.Add(Text(resultText, 11, Primary, true));
                var result = new Border { Child = resultContent, Padding = new Thickness(4, 4, 2, 4) };
                result.VerticalAlignment = VerticalAlignment.Center; result.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(result, Dock.Right); title.Children.Add(result);
                var duration = Text("", 11, Brush("#21549B"), true); liveLabels.Add((record, duration));
                var durationContent = new StackPanel { Orientation = Orientation.Horizontal };
                durationContent.Children.Add(new System.Windows.Shapes.Path { Data = Geometry.Parse("M8,1.5 A6.5,6.5 0 1 1 7.99,1.5 M8,4 L8,8 L10.8,9.5"),
                    Width = 13, Height = 13, Stretch = Stretch.Uniform, Stroke = Brush("#426DA5"), StrokeThickness = 1.3,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
                durationContent.Children.Add(Text("此次总驾驶时间：", 10.5, Brush("#426DA5"), true)); durationContent.Children.Add(duration);
                var durationPill = new Border { Child = durationContent, Background = new LinearGradientBrush(ColorOf("#FAFCFF"), ColorOf("#E5EEFC"), 90),
                    BorderBrush = Brush("#A5C1E8"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13),
                    Padding = new Thickness(8, 5, 8, 5), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(durationPill, Dock.Right); title.Children.Add(durationPill);
                var times = Text(record.StartedAt.LocalDateTime.ToString("HH:mm") + " — " +
                    (record.EndedAt?.LocalDateTime.ToString(record.EndedAt.Value.LocalDateTime.Date == record.StartedAt.LocalDateTime.Date ? "HH:mm" : "M/d HH:mm") ?? "驾驶中"), 12, Primary, true);
                times.VerticalAlignment = VerticalAlignment.Center; times.Margin = new Thickness(0, 0, 8, 0); title.Children.Add(times);
                row.Children.Add(title);
                row.Children.Add(JournalJourney(record, mergedRoute));
                if (!string.IsNullOrWhiteSpace(record.Note))
                {
                    var note = Text(record.Note, 11.5, Secondary); note.TextWrapping = TextWrapping.Wrap;
                    row.Children.Add(new Border { Child = note, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0),
                        Padding = new Thickness(2, 5, 2, 1), Margin = new Thickness(0, 4, 0, 0) });
                }
                recordsPanel.Children.Add(new Border { Child = row, Background = Panel, BorderBrush = Line,
                    BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(11, 7, 11, 6), Margin = new Thickness(2, 0, 5, 5) });
            }
            if (filtered.Count > shownLimit)
            {
                var more = FleetOperationButton($"再显示50条 · 剩余 {filtered.Count - shownLimit} 条", Panel, Primary, Line, NavigationHoverBrush(), Panel, 180, hoverScale: 1);
                more.Click += (_, _) => { shownLimit += 50; DrawRecords(); }; recordsPanel.Children.Add(more);
            }
            UpdateLive(); ApplyFleetTypography(recordsPanel);
            scroll.ScrollToVerticalOffset(offset);
        }
        var searchDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        searchDelay.Tick += (_, _) => { searchDelay.Stop(); Refresh(); };
        search.TextChanged += (_, _) => { hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; searchDelay.Stop(); searchDelay.Start(); };
        firstDate.SelectedDateChanged += (_, _) => { if (firstDate.SelectedDate is { } date) { startDate = date.Date; Refresh(); } };
        lastDate.SelectedDateChanged += (_, _) => { if (lastDate.SelectedDate is { } date) { endDate = date.Date; Refresh(); } };
        clear.Click += (_, _) =>
        {
            location = "全部地点"; role = "任意位置"; experience = "全部经历"; time = "全部";
            firstDate.IsDropDownOpen = false; lastDate.IsDropDownOpen = false;
            search.Text = ""; searchDelay.Stop(); customDates.Visibility = Visibility.Collapsed; DrawTimeButtons(); Refresh();
        };
        DrawRouteModes(); DrawTimeButtons(); Refresh();
        var surface = new Border
        {
            Child = shell, Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20), Padding = new Thickness(22),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(185, 3, 9, 16)), Children = { surface } };
        var overlay = new Border { Child = shade };
        void Fit() { surface.Width = Math.Min(1000, Math.Max(300, ActualWidth - 40)); surface.Height = Math.Max(300, ActualHeight - 48); }
        SizeChangedEventHandler fit = (_, _) => Fit(); SizeChanged += fit; Fit();
        _flightJournalRefresh = Refresh; _flightJournalTick = UpdateLive;
        overlay.Unloaded += (_, _) => { searchDelay.Stop(); SizeChanged -= fit; _flightJournalRefresh = null; _flightJournalTick = null; CloseThemePicker(); };
        PresentFleetOverlay(overlay, surface, origin);
    }
}
