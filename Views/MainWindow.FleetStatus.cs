using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private void ShowDetails(Ship ship, FrameworkElement? origin = null)
    {
        var panel = new StackPanel();
        var image = LoadImage(ship.ImagePath, 900, 450);
        if (image is not null) panel.Children.Add(new Image { Source = image, Height = 200, Stretch = Stretch.Uniform });
        var modelHeading = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        modelHeading.ColumnDefinitions.Add(new ColumnDefinition()); modelHeading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var modelText = new StackPanel();
        modelText.Children.Add(Text(string.IsNullOrWhiteSpace(ship.ModelNameChinese) ? ship.Model : ship.ModelNameChinese, 18, Secondary, true));
        if (!string.IsNullOrWhiteSpace(ship.ModelNameEnglish) || !string.IsNullOrWhiteSpace(ship.Manufacturer)) { var englishModel = FleetEnglishAndManufacturer(ship.ModelNameEnglish, ship.Manufacturer, 11); englishModel.Opacity = .7; modelText.Children.Add(englishModel); }
        modelHeading.Children.Add(modelText);
        var manufacturerLogo = BrandLogo(FleetManufacturerForShip(ship), "color", 138, 92, .98);
        if (manufacturerLogo is not null) { Grid.SetColumn(manufacturerLogo, 1); modelHeading.Children.Add(manufacturerLogo); }
        panel.Children.Add(modelHeading);
        panel.Children.Add(Text("编号：" + ship.Number + (ship.IsStored ? "  ·  入库船" : "") + (ship.IsPinned ? "  ·  手动置顶" : ""), 13, Accent));
        panel.Children.Add(Text(FleetManagement.Confidence(ship, DateTimeOffset.UtcNow), 14, Accent, true));
        panel.Children.Add(Text(LocationDescription(ship), 13, Primary));
        panel.Children.Add(Text(FleetManagement.AvailabilityText(ship.Status.Availability) + " · 船体 " + FleetManagement.HullText(ship.Status), 13, Primary));
        panel.Children.Add(Text($"导弹 {FleetManagement.SupplyText(ship.Status.Missiles)} · 实弹 {FleetManagement.SupplyText(ship.Status.Ammunition)}" + (ship.Status.NeedsResupply ? " · 需要补给" : ""), 13, Secondary));
        panel.Children.Add(Text("最后确认：" + (ship.Status.ConfirmedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "从未确认"), 12, Muted));
        if (ship.PreviousStatus is { } previous)
        {
            var history = new StackPanel();
            history.Children.Add(Text("历史位置：" + (string.IsNullOrWhiteSpace(previous.Location) ? "未知" : previous.Location), 12, Muted));
            history.Children.Add(Text($"船体 {FleetManagement.HullText(previous.Status)} · 导弹 {FleetManagement.SupplyText(previous.Status.Missiles)} · 实弹 {FleetManagement.SupplyText(previous.Status.Ammunition)}", 12, Muted));
            history.Children.Add(Text("历史确认：" + (previous.Status.ConfirmedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "从未确认"), 11, Muted));
            panel.Children.Add(new Expander { Header = "上一次历史记录（非当前确认状态）", Foreground = Secondary, Content = history, Margin = new Thickness(0, 12, 0, 8) });
        }
        panel.Children.Add(Text("备注：" + (string.IsNullOrWhiteSpace(ship.Notes) ? "无" : ship.Notes), 13, Secondary));
        panel.Children.Add(Text($"添加于 {ship.CreatedAt:g} · 修改于 {ship.ModifiedAt:g}", 11, Muted));
        var buttons = new WrapPanel();
        Button? updateButton = null;
        Button? editButton = null;
        updateButton = Action("更新状态", () => { var point = CaptureFleetOverlayOrigin(updateButton); CloseFleetDialog(); UpdateShipStatus(ship, originInRoot: point); });
        editButton = Action("编辑档案", () => { var point = CaptureFleetOverlayOrigin(editButton); CloseFleetDialog(); EditShip(ship, originInRoot: point); });
        buttons.Children.Add(updateButton!);
        buttons.Children.Add(editButton!);
        OpenFleetDialog($"#{ship.Number}  {ship.Name}", "舰船档案与最近记录", panel, buttons, origin: origin);
    }
    private sealed class FleetLocationChoice
    {
        public required UIElement View { get; init; }
        public string Value { get; set; } = "";
        public bool Selected { get; set; }
    }
    private FleetLocationChoice ChooseFleetLocation(string current, bool requireSelection)
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("停放地点", 13, Primary, true));
        var selected = Text("", 12, Accent); panel.Children.Add(selected);
        var search = FleetInput("搜索常用地点", ""); search.ToolTip = "搜索地点中文名或英文名"; panel.Children.Add(search);
        var list = new WrapPanel(); panel.Children.Add(list);
        var choice = new FleetLocationChoice { View = panel, Value = current, Selected = !requireSelection };
        void Refresh()
        {
            selected.Text = choice.Selected ? "已选：" + (string.IsNullOrWhiteSpace(choice.Value) ? "未停靠 / 位置未知" : choice.Value) : "请选择地点，或选择“未停靠 / 位置未知”";
            list.Children.Clear();
            var term = search.Text.Trim();
            var entries = _locations.Entries.Where(l => term.Length == 0 || l.ChineseName.Contains(term, StringComparison.OrdinalIgnoreCase) || l.EnglishName.Contains(term, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(l => l.UsageHistory.Count).ThenBy(l => l.DisplayName).Take(12).ToList();
            void Add(string label, string value)
            {
                var button = Action(label, () => { choice.Value = value; choice.Selected = true; Refresh(); });
                button.Margin = new Thickness(0, 3, 6, 3); button.MaxWidth = 270;
                button.Background = choice.Selected && choice.Value == value ? Accent : Panel;
                button.Foreground = choice.Selected && choice.Value == value ? SelectedStyleText() : Primary;
                list.Children.Add(button);
            }
            Add("未停靠 / 位置未知", "");
            foreach (var entry in entries) Add(entry.DisplayName + (entry.EnglishName != entry.DisplayName ? " · " + entry.EnglishName : ""), entry.StorageName);
            if (entries.Count == 0) list.Children.Add(Text("没有匹配地点。可在“常用地点”页面添加。", 11, Muted));
        }
        search.TextChanged += (_, _) => Refresh(); Refresh();
        return choice;
    }
    private void UpdateShipStatus(Ship ship, FrameworkElement? origin = null, Point? originInRoot = null)
    {
        if (_fleetOverlay is not null || !_vm.Ships.Contains(ship)) return;
        var state = ship.Status.Copy();
        ShipStatusRules.Normalize(state);
        var form = new StackPanel();
        var name = string.IsNullOrWhiteSpace(ship.ModelNameChinese) ? ship.Name : ship.ModelNameChinese;
        var english = string.IsNullOrWhiteSpace(ship.ModelNameEnglish) ? ship.Model : ship.ModelNameEnglish;
        var heading = new Grid { Margin = new Thickness(0, 5, 0, 10) };
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        identity.Children.Add(Text($"#{ship.Number}  {name}", 21, Primary, true));
        var englishLine = Text(english, 13, Secondary, true); englishLine.Opacity = .72; identity.Children.Add(englishLine);
        var lastConfirmed = Text("上次确认：" + (state.ConfirmedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "从未确认"), 11, Muted);
        lastConfirmed.Margin = new Thickness(0, 5, 0, 0); identity.Children.Add(lastConfirmed);
        heading.Children.Add(identity);
        var freshnessColor = ship.StatusNeedsUpdate ? "#C17B16" : "#258B65";
        var freshnessBg = ship.StatusNeedsUpdate ? "#FFF0D5" : "#E2F4EA";
        var freshness = new Border { Background = Brush(freshnessBg), CornerRadius = new CornerRadius(16), Padding = new Thickness(13, 7, 13, 7), VerticalAlignment = VerticalAlignment.Center,
            Child = Text(ship.StatusNeedsUpdate ? "●  待更新" : "●  已确认", 13, Brush(freshnessColor), true) };
        if (freshness.Child is TextBlock freshnessLabel) { freshnessLabel.TextWrapping = TextWrapping.NoWrap; freshnessLabel.VerticalAlignment = VerticalAlignment.Center; }
        Grid.SetColumn(freshness, 1); heading.Children.Add(freshness);
        form.Children.Add(heading);
        var ruleMessage = Text("未检查的项目请选择未知。状态联动先预览，确认保存后才生效。", 12, Secondary);
        if (ShipStatusRules.IsUnavailable(state)) ruleMessage.Text = "损毁或待索赔按船体损毁、弹量耗尽预览；恢复请选择普通修复或索赔完成。旧记录仅在保存后调整。";
        var hint = new Border { Background = Brush(ThemeSurface("#162938", "#F6F4F2")), CornerRadius = new CornerRadius(12), Padding = new Thickness(13, 10, 13, 10), Margin = new Thickness(0, 0, 0, 10), Child = ruleMessage };
        form.Children.Add(hint);
        var location = BuildStatusLocationSelector(ship.Location);
        form.Children.Add(location.View);

        var cards = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(-5, 5, -5, 0) };
        static string AvailabilityAccent(Availability value) => value switch { Availability.Available => "#43896E", Availability.ClaimPending => "#B17A25", Availability.Destroyed => "#B5535B", _ => "#778494" };
        static string SupplyAccent(SupplyLevel value, string unknown) => value switch { SupplyLevel.Full => "#32845D", SupplyLevel.Partial => "#B07B20", SupplyLevel.Empty => "#B34E59", _ => unknown };
        static string HullAccent(HullCondition value) => value switch { HullCondition.Intact => "#32845D", HullCondition.Damaged => "#B07B20", HullCondition.Destroyed => "#B34E59", _ => "#B07B20" };
        const string availabilityIcon = "M2,8 L6,12 L14,3";
        const string missileIcon = "M13.8,1.3 C10.4,1.6 6.4,4.5 4.4,7.8 L3.3,10.7 L5.3,12.7 L8.2,11.6 C11.5,9.6 14.4,5.6 14.7,2.2 Z M9.4,4.7 A1.15,1.15 0 1 0 9.4,7 A1.15,1.15 0 1 0 9.4,4.7 M4.3,9.7 L1.6,9.3 L1.3,12.2 L4.7,12.2 M5.8,11.3 L5.2,14.1 L8,13.8 L8.6,11.5 M2,14.3 L3.6,13.5";
        const string ammoIcon = "M3.4,1.2 L2.2,3.9 Q2,4.3 2,4.8 L2,10.8 Q2,11.6 2.8,11.6 L4,11.6 Q4.8,11.6 4.8,10.8 L4.8,4.8 Q4.8,4.3 4.6,3.9 Z M1.8,12.3 L5,12.3 L5,13.1 L1.8,13.1 Z M1.8,13.5 L5,13.5 L5,14.5 L1.8,14.5 Z M8,1.2 L6.8,3.9 Q6.6,4.3 6.6,4.8 L6.6,10.8 Q6.6,11.6 7.4,11.6 L8.6,11.6 Q9.4,11.6 9.4,10.8 L9.4,4.8 Q9.4,4.3 9.2,3.9 Z M6.4,12.3 L9.6,12.3 L9.6,13.1 L6.4,13.1 Z M6.4,13.5 L9.6,13.5 L9.6,14.5 L6.4,14.5 Z M12.6,1.2 L11.4,3.9 Q11.2,4.3 11.2,4.8 L11.2,10.8 Q11.2,11.6 12,11.6 L13.2,11.6 Q14,11.6 14,10.8 L14,4.8 Q14,4.3 13.8,3.9 Z M11,12.3 L14.2,12.3 L14.2,13.1 L11,13.1 Z M11,13.5 L14.2,13.5 L14.2,14.5 L11,14.5 Z";
        const string wrenchIcon = "M12.8,1.8 C10.9,.7 8.5,1.2 7.1,2.8 C6.1,4 5.9,5.6 6.3,7 L2.1,11.2 C1.4,11.9 1.4,13 2.1,13.7 C2.8,14.4 3.9,14.4 4.6,13.7 L8.8,9.5 C10.2,9.9 11.8,9.7 13,8.5 C14.4,7.1 14.7,4.9 13.8,3.1 L11.4,5.5 L9.5,3.6 Z";
        var supply = new CheckBox { Content = "需要补给（尚不确定具体消耗量）", IsChecked = state.NeedsResupply, Foreground = Primary, FontSize = 13, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 14, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
        var repair = FleetOperationButton("确认普通修复", Panel, Secondary, Line, Panel, Panel, 108, hoverScale: 1.015);
        var claim = FleetOperationButton("确认索赔完成", Panel, Secondary, Line, Panel, Panel, 108, hoverScale: 1.015);
        var refreshChoices = new List<Action>();
        var refreshing = false;
        void RefreshDraft(string? message = null)
        {
            refreshing = true;
            try
            {
                foreach (var refresh in refreshChoices) refresh();
                supply.IsChecked = state.NeedsResupply;
                supply.IsEnabled = !ShipStatusRules.IsUnavailable(state) &&
                    state.Missiles != SupplyLevel.Partial && state.Missiles != SupplyLevel.Empty &&
                    state.Ammunition != SupplyLevel.Partial && state.Ammunition != SupplyLevel.Empty &&
                    !(state.Missiles == SupplyLevel.Full && state.Ammunition == SupplyLevel.Full);
                supply.ToolTip = supply.IsEnabled ? "弹量未知时可手动标记需要补给" : "此标记已按舰船与弹量状态自动联动";
                repair.Visibility = claim.Visibility = ShipStatusRules.IsUnavailable(state) ? Visibility.Visible : Visibility.Collapsed;
                claim.IsEnabled = state.Availability == Availability.ClaimPending;
                claim.ToolTip = "先标记待索赔；完成后可用、船体完好、实弹满载，导弹需确认";
                ToolTipService.SetShowOnDisabled(claim, true);
                if (message is not null) ruleMessage.Text = message + " 保存后生效。";
            }
            finally { refreshing = false; }
        }
        cards.Children.Add(FleetStatusChoiceCard("可用状态", availabilityIcon, state.Availability, Enum.GetValues<Availability>(), FleetManagement.AvailabilityText, value => RefreshDraft(ShipStatusRules.SetAvailability(state, value)), "#778494", "#E8F2FC", semanticColor: AvailabilityAccent, readCurrent: () => state.Availability, refreshers: refreshChoices));
        cards.Children.Add(FleetStatusChoiceCard("导弹补给", missileIcon, state.Missiles, Enum.GetValues<SupplyLevel>(), FleetManagement.SupplyText, value => RefreshDraft(ShipStatusRules.SetSupply(state, value, true)), "#7257B8", "#F0EDFC", semanticColor: value => SupplyAccent(value, "#7257B8"), readCurrent: () => state.Missiles, refreshers: refreshChoices));
        cards.Children.Add(FleetStatusChoiceCard("实弹弹药", ammoIcon, state.Ammunition, Enum.GetValues<SupplyLevel>(), FleetManagement.SupplyText, value => RefreshDraft(ShipStatusRules.SetSupply(state, value, false)), "#397F98", "#E5F2F5", semanticColor: value => SupplyAccent(value, "#397F98"), readCurrent: () => state.Ammunition, refreshers: refreshChoices));
        cards.Children.Add(FleetStatusChoiceCard("船体状况", wrenchIcon, state.Hull, Enum.GetValues<HullCondition>(), value => value switch { HullCondition.Intact => "完好", HullCondition.Damaged => "受损", HullCondition.Destroyed => "损毁", _ => "未知" }, value => RefreshDraft(ShipStatusRules.SetHull(state, value)), "#B07B20", "#FFF1DE", semanticColor: HullAccent, readCurrent: () => state.Hull, refreshers: refreshChoices));
        form.Children.Add(cards);
        supply.Checked += (_, _) => { if (!refreshing) RefreshDraft(ShipStatusRules.SetNeedsResupply(state, true)); };
        supply.Unchecked += (_, _) => { if (!refreshing) RefreshDraft(ShipStatusRules.SetNeedsResupply(state, false)); };
        form.Children.Add(supply);
        var buttons = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        repair.Click += (_, _) => RefreshDraft(ShipStatusRules.CompleteRepair(state));
        claim.Click += (_, _) => RefreshDraft(ShipStatusRules.CompleteClaim(state));
        buttons.Children.Add(repair); buttons.Children.Add(claim);
        RefreshDraft();
        var cancel = FleetOperationButton("取消", Panel, Secondary, Line, Brush(ThemeSurface("#203543", "#F6F3F1")), Panel, 86, hoverScale: 1.02);
        cancel.Click += (_, _) => CloseFleetDialog(); buttons.Children.Add(cancel);
        var saveColor = Brush(ThemeColor("#278F79", "#D86F9B", "#C49A3A", "#555A60", "#E5484D"));
        var save = FleetOperationButton("✓  确认并保存状态", saveColor, Brushes.White, saveColor, Brush(ThemeColor("#32A18A", "#E17EA7", "#D3AA50", "#696F75", "#F35A60")), Brush(ThemeColor("#1F7867", "#BD5E85", "#A47E2F", "#41464C", "#C52F36")), 190, prominent: true, hoverScale: 1.025);
        save.Click += async (_, _) => await RunFleetOperationAsync(async () =>
        {
            var previousStatus = ship.Status.Copy();
            var previousLocation = ship.Location;
            var wasDriving = ship.IsDriving;
            var drivingStartedAt = ship.DrivingBeganAtUtc ?? ship.DrivingStartedAtUtc;
            if (state.Hull != HullCondition.Damaged) state.DamagePercent = null;
            FleetManagement.Confirm(ship, state, location.Value, DateTimeOffset.UtcNow);
            if (await PersistFleetAsync())
            {
                DismissSavedFleetDialog(); RefreshFleetDrivingState();
                var stateChanged = !SameNotificationStatus(previousStatus, ship.Status);
                var locationChanged = !string.Equals(previousLocation?.Trim(), ship.Location?.Trim(), StringComparison.OrdinalIgnoreCase);
                if (stateChanged)
                    ShowNotificationBubble(locationChanged ? $"{ship.Name} · 状态与地点已更新" : $"{ship.Name} · 舰船状态已更新", NotificationTone.StateChange, ship.Id);
                else if (locationChanged)
                    ShowNotificationBubble($"{ship.Name} · 地点已确认，停放计时已重置", NotificationTone.Success, ship.Id);
                else
                    ShowNotificationBubble($"{ship.Name} · 状态已确认", NotificationTone.Success, ship.Id);
                if (wasDriving && !ship.IsDriving) NotifyDrivingEnded(ship, drivingStartedAt);
            }
        });
        buttons.Children.Add(save);
        OpenFleetDialog("更新舰船状态", "确认舰船位置、补给与船体状况", form, buttons, preferredWidth: 980, footerNote: "状态仅在确认保存后更新", closeLabel: "×", titleOverline: "舰队状态", origin: origin, originInRoot: originInRoot);
    }

    private FleetLocationChoice BuildStatusLocationSelector(string current)
    {
        var card = new Border { Background = Brush(ThemeSurface("#132B3B", "#F5F8FB")), BorderBrush = Brush(ThemeSurface("#28465A", "#DCE7EF")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15), Padding = new Thickness(10), Margin = new Thickness(0, 0, 0, 2) };
        var panel = new StackPanel();
        var label = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        label.Children.Add(Text("停放地点", 14, Primary, true));
        var selected = Text("", 12, Brush(ThemeColor("#72B6E7", "#287BC1", "#287BC1", "#4C5258", "#F35A60")), true); DockPanel.SetDock(selected, Dock.Right); label.Children.Add(selected);
        panel.Children.Add(label);
        var searchRow = new DockPanel();
        searchRow.LastChildFill = true;
        var searchGlyph = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M6.5,2.5 A4,4 0 1 0 6.5,10.5 A4,4 0 1 0 6.5,2.5 M9.5,9.5 L14,14"),
            Stroke = Brush(ThemeColor("#72B6E7", "#287BC1", "#287BC1", "#4C5258", "#F35A60")), StrokeThickness = 1.7,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 15, Height = 15, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true
        };
        var searchMark = new Border { Width = 36, Height = 38, Background = Brush(ThemeSurface("#1C3B50", "#E8F2FC")), CornerRadius = new CornerRadius(10), Child = searchGlyph, Margin = new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Left };
        DockPanel.SetDock(searchMark, Dock.Left); searchRow.Children.Add(searchMark);
        var search = FleetInput("搜索或选择地点", ""); search.ToolTip = "输入地点中文名或英文名以筛选地点"; search.Margin = new Thickness(0); search.Height = 40;
        search.Background = Brushes.Transparent; search.BorderBrush = Brushes.Transparent; search.BorderThickness = new Thickness(0);
        var searchHost = new Grid { Height = 40 };
        searchHost.Children.Add(new Border { Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9) });
        searchHost.Children.Add(search);
        var placeholder = Text("搜索地点中文名或英文名", 12, Muted); placeholder.Margin = new Thickness(11, 0, 0, 0); placeholder.VerticalAlignment = VerticalAlignment.Center; placeholder.IsHitTestVisible = false;
        searchHost.Children.Add(placeholder); searchRow.Children.Add(searchHost);
        panel.Children.Add(searchRow);
        var list = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) }; panel.Children.Add(list);
        var choice = new FleetLocationChoice { View = card, Value = current, Selected = true };
        card.Child = panel;
        void Refresh()
        {
            var valueText = string.IsNullOrWhiteSpace(choice.Value) ? "未停靠 / 位置未知" : choice.Value;
            selected.Text = valueText;
            list.Children.Clear();
            var term = search.Text.Trim();
            var entries = _locations.Entries.Where(l => term.Length == 0 || l.ChineseName.Contains(term, StringComparison.OrdinalIgnoreCase) || l.EnglishName.Contains(term, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(l => l.UsageHistory.Count).ThenBy(l => l.DisplayName).Take(term.Length == 0 ? 4 : 8).ToList();
            void Add(string labelText, string value)
            {
                var active = choice.Value == value;
                var button = FleetOperationButton(labelText, active ? Brush(ThemeColor("#24516B", "#287BC1", "#287BC1", "#555A60", "#E5484D")) : Panel,
                    active ? Brushes.White : Secondary, active ? Brush(ThemeColor("#3C7896", "#287BC1", "#287BC1", "#73787E", "#F35A60")) : Line,
                    Brush(ThemeSurface("#29485D", "#E8F2FC")), Brush(ThemeSurface("#1C3B50", "#DCEAF7")), 64, hoverScale: 1.018);
                button.Content = labelText; button.Padding = new Thickness(11, 6, 11, 6); button.MinHeight = 32; button.Margin = new Thickness(0, 4, 7, 0);
                button.Click += (_, _) => { choice.Value = value; choice.Selected = true; Refresh(); };
                list.Children.Add(button);
            }
            Add("未停靠 / 位置未知", "");
            foreach (var entry in entries) Add(entry.DisplayName, entry.StorageName);
            if (entries.Count == 0 && term.Length > 0) list.Children.Add(Text("没有匹配地点。可在“常用地点”页面添加。", 11, Muted));
        }
        search.TextChanged += (_, _) => { placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Refresh(); }; Refresh();
        return choice;
    }

    private Border FleetStatusChoiceCard<T>(string title, string icon, T current, IEnumerable<T> values, Func<T, string> label, Action<T> changed, string accent, string tint, UIElement? accessory = null, Func<T, string>? semanticColor = null, Func<T>? readCurrent = null, ICollection<Action>? refreshers = null) where T : struct, Enum
    {
        var accentBrush = Brush(accent);
        var card = new Border { Background = Brush(ThemeSurface("#122736", "#FBFAF9")), BorderBrush = Brush(ThemeSurface("#263F4E", "#E8E5E4")), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(15), Padding = new Thickness(10), Margin = new Thickness(3), MinHeight = 96 };
        var root = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var iconPath = new System.Windows.Shapes.Path { Data = Geometry.Parse(icon), Stroke = accentBrush, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Fill = Brushes.Transparent, Stretch = Stretch.Uniform, Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), SnapsToDevicePixels = true };
        DockPanel.SetDock(iconPath, Dock.Left); header.Children.Add(iconPath);
        header.Children.Add(Text(title, 14, Primary, true)); root.Children.Add(header);
        var options = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Rows = 1 };
        var buttons = new Dictionary<T, Button>();
        void Set(T selected)
        {
            var selectedBrush = Brush(semanticColor?.Invoke(selected) ?? accent);
            iconPath.Stroke = selectedBrush;
            foreach (var pair in buttons)
            {
                var active = EqualityComparer<T>.Default.Equals(pair.Key, selected);
                pair.Value.Background = active ? selectedBrush : Panel;
                pair.Value.Foreground = active ? Brushes.White : Secondary;
                pair.Value.BorderBrush = active ? selectedBrush : Brush(ThemeSurface("#334A57", "#E2DEDC"));
                pair.Value.FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
                pair.Value.Opacity = active ? 1 : .9;
            }
        }
        foreach (var value in values)
        {
            var button = FleetOperationButton(label(value), Panel, Secondary, Line, Brush(tint), Brush(ThemeSurface("#293F4E", "#EEE9E7")), 0, hoverScale: 1.015);
            button.MinWidth = 0; button.Margin = new Thickness(0, 0, 5, 0); button.Padding = new Thickness(2, 6, 2, 6); button.MinHeight = 36;
            button.FontSize = 12; button.Content = label(value); button.Click += (_, _) => { changed(value); Set(readCurrent is null ? value : readCurrent()); };
            buttons[value] = button; options.Children.Add(button);
        }
        root.Children.Add(options); card.Child = root;
        if (accessory is not null)
        {
            if (accessory is FrameworkElement element) element.Margin = new Thickness(0);
            root.Children.Add(accessory);
        }
        Set(current);
        if (readCurrent is not null) refreshers?.Add(() => Set(readCurrent()));
        return card;
    }
}
