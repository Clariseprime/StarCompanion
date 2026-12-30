using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private UIElement Dashboard()
    {
        _gameUsageValues.Clear();
        var ships = _vm.Ships.ToArray();
        var content = new StackPanel
        {
            MaxWidth = 1100, HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 8)
        };
        var heading = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel();
        title.Children.Add(Text("星伴 / 本地舰队", 11, Secondary));
        var name = Text("舰队概览", 28, Primary, true);
        name.Margin = new Thickness(0, 3, 0, 2); title.Children.Add(name);
        title.Children.Add(Text(ships.Length == 0 ? "从第一艘舰船开始，建立你的个人舰队。" : "舰船状态、停放分布与游戏统计。", 12, Secondary));
        heading.Children.Add(title);
        var manage = DashboardLink("管理舰队  →", () => Navigate("舰队"));
        manage.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(manage, 1); heading.Children.Add(manage);
        content.Children.Add(heading);

        // One fluid 12-column composition: 8/4 above, 6/6 below.
        // At 1100 DIP the lower row closes exactly: 542 + 16 + 542.
        var top = DashboardColumns(2, 1);
        top.Margin = new Thickness(0, 0, 0, 12);
        top.Children.Add(DashboardFleetSummary(ships));
        var clock = DashboardClock(); Grid.SetColumn(clock, 2); top.Children.Add(clock);
        content.Children.Add(top);
        var usage = DashboardGameUsage(); usage.Margin = new Thickness(0, 0, 0, 12);
        content.Children.Add(usage);
        var lower = DashboardColumns(1, 1);
        lower.Children.Add(DashboardLocations(ships));
        var manufacturers = DashboardManufacturers(ships);
        Grid.SetColumn(manufacturers, 2); lower.Children.Add(manufacturers);
        content.Children.Add(lower);
        UpdateClock(); RefreshGameUsage(); StartLiveClock();
        return new ScrollViewer
        {
            Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Padding = new Thickness(1, 1, 5, 1)
        };
    }

    private static Grid DashboardColumns(double left, double right)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(left, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(right, GridUnitType.Star) });
        return grid;
    }

    private Border DashboardSurface(UIElement content, bool toned = false) => new()
    {
        Child = content, Padding = new Thickness(14), CornerRadius = new CornerRadius(16),
        Background = toned ? new SolidColorBrush(Mix(Panel.Color, Accent.Color, IsDarkTheme ? .055 : .035)) : Panel,
        BorderBrush = new SolidColorBrush(Mix(Panel.Color, Primary.Color, IsDarkTheme ? .12 : .085)),
        BorderThickness = new Thickness(1), UseLayoutRounding = true, SnapsToDevicePixels = true
    };

    private TextBlock DashboardNumber(string value, double size, Brush? foreground = null)
    {
        var text = Text(value, size, foreground ?? Primary);
        text.FontFamily = (FontFamily)FindResource("NumericFontFamily");
        text.FontWeight = FontWeights.Medium;
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        return text;
    }

    private Button DashboardLink(string label, System.Action clicked)
    {
        var button = FleetOperationButton(label, Brushes.Transparent, Primary, Line,
            new SolidColorBrush(Mix(Panel.Color, Primary.Color, .045)), Panel, 0, hoverScale: 1);
        button.MinHeight = 32; button.Padding = new Thickness(12, 5, 12, 5);
        button.Margin = new Thickness(0); button.FontSize = 12;
        button.Click += (_, _) => clicked();
        return button;
    }

    private Border DashboardFleetSummary(IReadOnlyList<Ship> ships)
    {
        var states = new[]
        {
            (Name: "可用", State: Availability.Available, Ink: IsDarkTheme ? "#72C6A3" : "#287A5B"),
            (Name: "待索赔", State: Availability.ClaimPending, Ink: IsDarkTheme ? "#D9B772" : "#956514"),
            (Name: "损毁", State: Availability.Destroyed, Ink: IsDarkTheme ? "#EC8D96" : "#B14452"),
            (Name: "未知", State: Availability.Unknown, Ink: IsDarkTheme ? "#AAB8C4" : "#68727C")
        };
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        var total = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        total.Children.Add(Text("舰船总数", 12, Secondary));
        var count = DashboardNumber(ships.Count.ToString("N0"), 40);
        count.Inlines.Add(new Run("  艘") { FontSize = 12, FontFamily = (FontFamily)FindResource("InterfaceFontFamily"), Foreground = Secondary });
        total.Children.Add(count);
        body.Children.Add(total);
        var rule = new Border { Width = 1, Background = Line, Opacity = .65, Margin = new Thickness(0, 4, 0, 4) };
        Grid.SetColumn(rule, 1); body.Children.Add(rule);
        var right = new StackPanel { Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var counters = new UniformGrid { Columns = 4 };
        var strip = new Grid { Height = 4, Margin = new Thickness(0, 9, 0, 8), Background = new SolidColorBrush(Mix(Panel.Color, Primary.Color, .07)) };
        foreach (var state in states)
        {
            var number = ships.Count(ship => ship.Status.Availability == state.State);
            var ink = number == 0 ? Secondary : Brush(state.Ink);
            var cell = new StackPanel();
            cell.Children.Add(Text(state.Name, 11, Secondary));
            cell.Children.Add(DashboardNumber(number.ToString("N0"), 24, ink));
            counters.Children.Add(cell);
            if (number > 0)
            {
                var segment = new Border { Background = Brush(state.Ink), CornerRadius = new CornerRadius(2) };
                Grid.SetColumn(segment, strip.ColumnDefinitions.Count);
                strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(number, GridUnitType.Star) });
                strip.Children.Add(segment);
            }
        }
        right.Children.Add(counters); right.Children.Add(strip);
        right.Children.Add(Text("按已保存状态统计", 11, Secondary));
        Grid.SetColumn(right, 2); body.Children.Add(right);
        var panel = DashboardSurface(body); panel.MinHeight = 120;
        return panel;
    }

    private Border DashboardClock()
    {
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(Text("北京时间", 11, Secondary));
        var time = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 5) };
        _clockTimeText = DashboardNumber(GetBeijingTime().ToString("HH:mm"), 32);
        _clockSecondsText = DashboardNumber(GetBeijingTime().ToString("ss"), 13, Secondary);
        _clockSecondsText.VerticalAlignment = VerticalAlignment.Bottom;
        _clockSecondsText.Margin = new Thickness(8, 0, 0, 5);
        time.Children.Add(_clockTimeText); time.Children.Add(_clockSecondsText); body.Children.Add(time);
        _clockDateText = Text("", 12, Secondary);
        _clockDateText.TextWrapping = TextWrapping.NoWrap;
        body.Children.Add(_clockDateText);
        return DashboardSurface(body, toned: true);
    }

    private Border DashboardGameUsage()
    {
        var body = new StackPanel();
        var heading = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        heading.Children.Add(Text("Star Citizen 游戏统计", 15, Primary, true));
        _gameUsageStatus = Text("", 11, Secondary);
        _gameUsageStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        _gameUsageStatus.TextWrapping = TextWrapping.NoWrap;
        _gameUsageStatus.VerticalAlignment = VerticalAlignment.Center;
        _gameUsageStatus.HorizontalAlignment = HorizontalAlignment.Right;
        _gameUsageStatus.Margin = new Thickness(20, 0, 0, 0);
        Grid.SetColumn(_gameUsageStatus, 1); heading.Children.Add(_gameUsageStatus);
        body.Children.Add(heading);
        var values = new UniformGrid { Columns = 5 };
        foreach (var item in new[] { ("累计时长", "total"), ("单次时长", "last"), ("启动次数", "launches"), ("平均时长", "average"), ("最长时长", "longest") })
        {
            var cell = new StackPanel();
            cell.Children.Add(Text(item.Item1, 11, Secondary));
            var value = DashboardNumber("0", 22);
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            value.TextWrapping = TextWrapping.NoWrap;
            value.Margin = new Thickness(0, 3, 0, 0);
            value.SetBinding(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { Source = value });
            _gameUsageValues[item.Item2] = value; cell.Children.Add(value);
            var holder = new Border { Child = cell, Padding = new Thickness(values.Children.Count == 0 ? 0 : 16, 0, 12, 0) };
            if (values.Children.Count > 0) { holder.BorderBrush = Line; holder.BorderThickness = new Thickness(1, 0, 0, 0); }
            values.Children.Add(holder);
        }
        body.Children.Add(values);
        var recent = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        recent.Children.Add(Text("最近启动 / 退出", 11, Secondary));
        var recentValue = Text("—", 11, Secondary); recentValue.Margin = new Thickness(14, 0, 0, 0);
        _gameUsageValues["recent"] = recentValue; recent.Children.Add(recentValue); body.Children.Add(recent);
        return DashboardSurface(body);
    }

    private Border DashboardLocations(IReadOnlyList<Ship> ships)
    {
        string Place(Ship ship) => string.IsNullOrWhiteSpace(ship.Location) ? "位置未知" :
            _locations.Entries.FirstOrDefault(entry => entry.Matches(ship.Location))?.DisplayName ?? ship.Location.Trim();
        var places = ships.GroupBy(Place, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key).ToArray();
        var body = new StackPanel();
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var link = DashboardLink("查看地点  →", () => Navigate("地点"));
        link.Padding = new Thickness(8, 0, 0, 0); link.MinHeight = 20;
        DockPanel.SetDock(link, Dock.Right); heading.Children.Add(link);
        heading.Children.Add(Text("停放分布", 15, Primary, true)); body.Children.Add(heading);
        if (places.Length == 0)
        {
            body.Children.Add(Text("还没有舰船停放记录", 16, Primary, true));
            var hint = Text("添加舰船后，可在更新状态中选择停放地点。", 12, Secondary);
            hint.Margin = new Thickness(0, 10, 0, 0); body.Children.Add(hint);
        }
        else if (places.Length == 1)
        {
            var place = places[0];
            var feature = new Grid { Margin = new Thickness(0, 4, 0, 12) };
            feature.ColumnDefinitions.Add(new ColumnDefinition());
            feature.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var names = new StackPanel();
            var placeName = Text(place.Key, 26, Primary, true);
            placeName.TextTrimming = TextTrimming.CharacterEllipsis; placeName.TextWrapping = TextWrapping.NoWrap;
            names.Children.Add(placeName);
            var english = _locations.Entries.FirstOrDefault(entry => entry.DisplayName == place.Key)?.EnglishName;
            names.Children.Add(Text(string.IsNullOrWhiteSpace(english) || english == place.Key ? "全部舰船的当前记录" : english, 12, Secondary));
            feature.Children.Add(names);
            var share = DashboardNumber("100%", 26, place.Key == "位置未知" ? Secondary : Accent);
            share.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(share, 1); feature.Children.Add(share);
            body.Children.Add(feature);
            body.Children.Add(DashboardShareBar(1, 1));
            var note = Text(place.Key == "位置未知" ? "前往舰队更新状态，记录舰船停放地点。" : "舰船集中停放于同一地点。", 11, Secondary);
            note.Margin = new Thickness(0, 12, 0, 0); body.Children.Add(note);
        }
        else
        {
            var shown = places.Take(3).Select(group => (Name: group.Key, Count: group.Count())).ToList();
            if (places.Length > 3) shown.Add(("其他地点", places.Skip(3).Sum(group => group.Count())));
            foreach (var place in shown)
            {
                var line = new Grid { Margin = new Thickness(0, 0, 0, 9) };
                line.ColumnDefinitions.Add(new ColumnDefinition()); line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var label = Text(place.Name, 12, Primary); label.TextTrimming = TextTrimming.CharacterEllipsis;
                var amount = DashboardNumber(place.Count + " 艘", 12, Secondary);
                Grid.SetColumn(amount, 1); line.Children.Add(label); line.Children.Add(amount);
                body.Children.Add(line); var bar = DashboardShareBar(place.Count, ships.Count);
                bar.Margin = new Thickness(0, -5, 0, 8); body.Children.Add(bar);
            }
        }
        return DashboardSurface(body);
    }

    private Border DashboardShareBar(int count, int total)
    {
        var ratio = total <= 0 ? 0 : Math.Clamp((double)count / total, 0, 1);
        var track = new Grid { Height = 4, Background = new SolidColorBrush(Mix(Panel.Color, Primary.Color, .07)) };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - ratio, GridUnitType.Star) });
        track.Children.Add(new Border { Background = Accent, CornerRadius = new CornerRadius(2) });
        return new Border { Child = track, CornerRadius = new CornerRadius(2), ClipToBounds = true };
    }

    private Border DashboardManufacturers(IReadOnlyList<Ship> ships)
    {
        var groups = ships.GroupBy(FleetManufacturerForShip, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key).ToArray();
        var body = new StackPanel();
        var title = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var total = Text(groups.Length + " 家", 12, Secondary); total.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(total, Dock.Right); title.Children.Add(total); title.Children.Add(Text("制造商构成", 15, Primary, true)); body.Children.Add(title);
        foreach (var group in groups.Take(5))
        {
            var row = new Grid { Height = 24 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (BrandLogo(group.Key, ThemedMonoLogoVariant, 34, 20, .8) is { } logo) row.Children.Add(logo);
            var name = FleetShipNames(group.First()).Maker;
            var label = Text(string.IsNullOrWhiteSpace(name) ? string.IsNullOrWhiteSpace(group.Key) ? "未记录制造商" : group.Key : name, 13, Primary, true);
            label.FontStyle = FontStyles.Italic; label.VerticalAlignment = VerticalAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis; label.TextWrapping = TextWrapping.NoWrap;
            Grid.SetColumn(label, 1); row.Children.Add(label);
            var count = DashboardNumber(group.Count() + " 艘", 12, Secondary);
            count.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(count, 2); row.Children.Add(count);
            body.Children.Add(row);
        }
        if (groups.Length == 0) body.Children.Add(Text("添加舰船后显示制造商构成。", 12, Secondary));
        if (groups.Length > 5)
        {
            var rest = Text($"另有 {groups.Length - 5} 家制造商 · {groups.Skip(5).Sum(group => group.Count())} 艘舰船", 11, Secondary);
            rest.Margin = new Thickness(0, 8, 0, 0); body.Children.Add(rest);
        }
        return DashboardSurface(body);
    }
}
