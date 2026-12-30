using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    // Match names by meaningful tokens. Numbers are never typo-corrected.
    private static string CatalogNormalize(string value) => Regex.Replace(value.ToLowerInvariant(), @"[^\p{L}\p{N}]+", "");

    private static int CatalogNameScore(string query, ShipCatalogEntry entry, bool spellingSuggestion = false)
    {
        var parts = Regex.Matches(query.ToLowerInvariant(), @"[\p{L}\p{N}]+")
            .Select(match => match.Value).ToArray();
        if (parts.Length == 0) return 0;
        var names = new[] { entry.NameChinese, entry.NameEnglish }.Select(CatalogNormalize).ToArray();
        var compact = string.Concat(parts);
        if (compact.Length < 2) return -1;
        if (names.Contains(compact)) return 0;
        if (names.Any(name => name.StartsWith(compact, StringComparison.Ordinal))) return 1;
        if (names.Any(name => name.Contains(compact, StringComparison.Ordinal))) return 2;
        var words = Regex.Matches(entry.NameChinese.ToLowerInvariant() + " " + entry.NameEnglish.ToLowerInvariant(), @"[\p{L}\p{N}]+")
            .Select(match => match.Value).ToArray();
        var cost = 0;
        foreach (var part in parts)
        {
            if (names.Any(name => name.Contains(part, StringComparison.Ordinal))) continue;
            if (!spellingSuggestion || !Regex.IsMatch(part, @"^[a-z]{5,}$") ||
                !words.Any(word => Regex.IsMatch(word, @"^[a-z]+$") && LevenshteinDistance(part, word) == 1)) return -1;
            cost += 10;
        }
        return 3 + cost;
    }

    private void ShowShipCatalogPicker(string initialSearch = "", string initialManufacturer = "全部制造商", string initialRole = "全部类型", Action<ShipCatalogEntry>? onSelected = null, FrameworkElement? origin = null)
    {
        if (_fleetOverlay is not null || _isLoading) return;
        if (_shipCatalog.Count == 0)
        {
            MessageBox.Show(this, _shipCatalogError ?? "程序内置舰船目录暂不可用。", "无法添加舰船", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var availableNumbers = FleetManagement.AvailableNumbers(_vm.Ships);
        if (onSelected is null && availableNumbers.Count == 0)
        {
            MessageBox.Show(this, "001～050 的舰船编号已全部占用。", "编号已用完", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var manufacturer = initialManufacturer;
        var role = initialRole;
        var size = "全部尺寸";
        var inclusion = "全部收录情况";
        ShipCatalogEntry? selected = null;
        string? draftModelId = null;
        var source = "入库船";
        var imageSource = "";
        var rows = new Grid();
        rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rows.RowDefinitions.Add(new RowDefinition());
        rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var close = FleetAction("×", CloseFleetDialog); close.FontSize = 24; close.Width = 38; close.Height = 38;
        close.ToolTip = "关闭"; close.Margin = new Thickness(0); close.Padding = new Thickness(0);
        close.HorizontalContentAlignment = HorizontalAlignment.Center; close.VerticalContentAlignment = VerticalAlignment.Center;
        close.Content = FleetCloseGlyph();
        System.Windows.Automation.AutomationProperties.SetName(close, "关闭");
        DockPanel.SetDock(close, Dock.Right); header.Children.Add(close);
        var heading = new StackPanel(); heading.Children.Add(Text(onSelected is null ? "添加舰船" : "选择对比舰船", 28, Primary, true));
        heading.Children.Add(Text(onSelected is null ? "查找型号，核对后加入舰队。" : "使用相同的型号目录、搜索和筛选，选择后替换当前对比栏位。", 13, Secondary)); header.Children.Add(heading); rows.Children.Add(header);

        var columns = new Grid(); Grid.SetRow(columns, 1); rows.Children.Add(columns);
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new Grid { Margin = new Thickness(0, 0, 22, 0) };
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition());
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); columns.Children.Add(left);
        var tools = new StackPanel(); left.Children.Add(tools);
        tools.Children.Add(Text("搜索栏（可模糊搜索）", 13, Secondary, true));
        var search = FleetInput("搜索中文名、英文名或型号", initialSearch); search.Height = 42;
        // RoundedTextBoxStyle uses Padding as its content-host margin; TextBox also
        // applies that inset internally, so half values align input with the hint.
        search.Padding = new Thickness(18, 0, 15, 0); search.VerticalContentAlignment = VerticalAlignment.Center;
        search.Margin = new Thickness(0);
        var searchHost = new Grid { Height = 42, Margin = new Thickness(0, 7, 0, 12) }; searchHost.Children.Add(search);
        searchHost.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M6.5,1 A5.5,5.5 0 1 1 6.49,1 M10.5,10.5 L15,15"),
            Stroke = Secondary, StrokeThickness = 1.7, Width = 16, Height = 16,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false
        });
        var placeholder = Text("搜索中文名、英文名或型号", 12, Muted);
        placeholder.Margin = new Thickness(37, 0, 28, 0); placeholder.VerticalAlignment = VerticalAlignment.Center; placeholder.IsHitTestVisible = false;
        searchHost.Children.Add(placeholder); tools.Children.Add(searchHost);
        var filterHost = new Grid();
        filterHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); filterHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        filterHost.ColumnDefinitions.Add(new ColumnDefinition()); filterHost.ColumnDefinitions.Add(new ColumnDefinition()); tools.Children.Add(filterHost);
        var count = Text("", 12, Secondary, true);
        var countRow = new DockPanel { Margin = new Thickness(0, 7, 0, 9) };
        var clear = FleetAction("清除筛选", () => { });
        clear.Margin = new Thickness(0); clear.Padding = new Thickness(8, 2, 8, 2); clear.Height = 28; DockPanel.SetDock(clear, Dock.Right);
        countRow.Children.Add(clear); countRow.Children.Add(count); tools.Children.Add(countRow);

        var results = new ListBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, FocusVisualStyle = null,
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)))
        };
        ScrollViewer.SetVerticalScrollBarVisibility(results, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(results, ScrollBarVisibility.Disabled);
        ScrollViewer.SetCanContentScroll(results, true); VirtualizingPanel.SetIsVirtualizing(results, true);
        VirtualizingPanel.SetVirtualizationMode(results, VirtualizationMode.Recycling);
        // Pixel scrolling keeps recycling virtualization, unlike disabling
        // CanContentScroll. Pre-realize adjacent rows before they enter view.
        VirtualizingPanel.SetScrollUnit(results, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLength(results, new VirtualizationCacheLength(1));
        VirtualizingPanel.SetCacheLengthUnit(results, VirtualizationCacheLengthUnit.Page);
        var scrollMotion = new CatalogScrollMotion(results);
        var catalogRows = new FrameworkElementFactory(typeof(StackPanel));
        var template = new FrameworkElementFactory(typeof(DockPanel));
        void AddRowText(string property, double fontSize, Brush brush, string? format = null)
        {
            var text = new FrameworkElementFactory(typeof(CrispTextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding(property) { StringFormat = format });
            text.SetValue(TextBlock.FontSizeProperty, fontSize); text.SetValue(TextBlock.ForegroundProperty, brush);
            text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold); text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 3)); catalogRows.AppendChild(text);
        }
        AddRowText(nameof(ShipCatalogEntry.NameChinese), 19, Primary);
        AddRowText(nameof(ShipCatalogEntry.NameEnglish), 12, Secondary);
        AddRowText(nameof(ShipCatalogEntry.Role), 11, Muted);
        var catalogLogo = new FrameworkElementFactory(typeof(Image));
        catalogLogo.SetBinding(Image.SourceProperty, new Binding(nameof(ShipCatalogEntry.Manufacturer)) { Converter = new ManufacturerLogoConverter(ThemedMonoLogoVariant) });
        catalogLogo.SetValue(FrameworkElement.WidthProperty, 50d); catalogLogo.SetValue(FrameworkElement.HeightProperty, 50d);
        catalogLogo.SetValue(Image.StretchProperty, Stretch.Uniform); catalogLogo.SetValue(UIElement.OpacityProperty, .22d);
        catalogLogo.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        catalogLogo.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        catalogLogo.SetValue(UIElement.IsHitTestVisibleProperty, false);
        catalogLogo.SetValue(DockPanel.DockProperty, Dock.Right);
        catalogLogo.SetValue(FrameworkElement.MarginProperty, new Thickness(12, 0, 2, 0));
        template.AppendChild(catalogLogo); template.AppendChild(catalogRows);
        results.ItemTemplate = new DataTemplate(typeof(ShipCatalogEntry)) { VisualTree = template };
        var itemStyle = new Style(typeof(ListBoxItem));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(13, 9, 13, 7)));
        itemStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(1, 0, 5, 5)));
        itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(Control.BorderBrushProperty, Line));
        itemStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        itemStyle.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        // Explicit template prevents the OS theme's blue selection from overriding our palette.
        var itemBorder = new FrameworkElementFactory(typeof(Border)); itemBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        itemBorder.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        itemBorder.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        itemBorder.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        itemBorder.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        itemBorder.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        itemStyle.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = itemBorder }));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, NavigationHoverBrush())); itemStyle.Triggers.Add(hover);
        var active = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        active.Setters.Add(new Setter(Control.BackgroundProperty, NavigationHoverBrush())); active.Setters.Add(new Setter(Control.BorderBrushProperty, Accent)); itemStyle.Triggers.Add(active);
        active.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        results.ItemContainerStyle = itemStyle;
        var listHost = new Grid { ClipToBounds = true }; Grid.SetRow(listHost, 1); left.Children.Add(listHost); listHost.Children.Add(results);
        var empty = Text("没有匹配型号，请检查名称或调整筛选。", 13, Secondary); empty.TextWrapping = TextWrapping.Wrap;
        empty.Margin = new Thickness(14); listHost.Children.Add(empty);
        var hint = Text("点击型号，在右侧核对资料", 11, Muted); hint.Margin = new Thickness(0, 9, 0, 0); Grid.SetRow(hint, 2); left.Children.Add(hint);

        var right = new StackPanel();
        var detailsScroll = new ScrollViewer { Content = right, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var detailsBorder = new Border { BorderBrush = Line, BorderThickness = new Thickness(1, 0, 0, 0), Padding = new Thickness(22, 0, 0, 0), Child = detailsScroll };
        Grid.SetColumn(detailsBorder, 1); columns.Children.Add(detailsBorder);
        right.Children.Add(Text("已选型号", 12, Secondary, true));
        var selectedLogo = new Image { Width = 74, Height = 74, Stretch = Stretch.Uniform, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 2, 0, 0), SnapsToDevicePixels = true };
        var selectionHeading = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        selectionHeading.ColumnDefinitions.Add(new ColumnDefinition()); selectionHeading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var selectionTitles = new StackPanel(); Grid.SetColumn(selectionTitles, 0); selectionHeading.Children.Add(selectionTitles);
        var maker = Text("", 23, Accent, true); maker.FontStyle = FontStyles.Italic; maker.Margin = new Thickness(0, 12, 0, 0); selectionTitles.Children.Add(maker);
        var title = Text("请选择舰船", 36, Primary, true); title.TextWrapping = TextWrapping.Wrap; selectionTitles.Children.Add(title);
        var english = Text("", 13, Secondary); english.Opacity = .7; english.Margin = new Thickness(0, 3, 0, 14); selectionTitles.Children.Add(english);
        Grid.SetColumn(selectedLogo, 1); selectionHeading.Children.Add(selectedLogo); right.Children.Add(selectionHeading);
        var facts = new Grid(); facts.ColumnDefinitions.Add(new ColumnDefinition()); facts.ColumnDefinitions.Add(new ColumnDefinition());
        facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var factValues = new List<TextBlock>();
        foreach (var caption in new[] { "制造商", "定位", "尺寸级别", "长 × 宽 × 高" })
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 10) };
            cell.Children.Add(Text(caption, 11, Muted)); var value = Text("—", 13, Primary, true); value.TextWrapping = TextWrapping.Wrap;
            if (factValues.Count == 0) value.FontStyle = FontStyles.Italic;
            cell.Children.Add(value); Grid.SetRow(cell, factValues.Count / 2); Grid.SetColumn(cell, factValues.Count % 2);
            factValues.Add(value); facts.Children.Add(cell);
        }
        right.Children.Add(facts);
        right.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(0, 15, 0, 14) });
        if (onSelected is null) right.Children.Add(Text("舰船来源", 12, Secondary, true));
        var sourceButtons = new Dictionary<string, Button>();
        var sourceRow = new WrapPanel { Margin = new Thickness(0, 5, 0, 10) };
        foreach (var choice in new[] { "入库船", "游戏内获取" })
        {
            var choiceButton = FleetAction(choice, () => { }); choiceButton.MinWidth = 115;
            choiceButton.Click += (_, _) =>
            {
                source = choice;
                foreach (var pair in sourceButtons)
                {
                    pair.Value.Background = pair.Key == source ? NavigationHoverBrush() : Brushes.Transparent;
                    pair.Value.BorderBrush = pair.Key == source ? Accent : Line;
                    pair.Value.Foreground = pair.Key == source ? Accent : Primary;
                }
            };
            choiceButton.Background = choice == source ? NavigationHoverBrush() : Brushes.Transparent;
            choiceButton.BorderBrush = choice == source ? Accent : Line; choiceButton.Foreground = choice == source ? Accent : Primary;
            sourceButtons.Add(choice, choiceButton); sourceRow.Children.Add(choiceButton);
        }
        if (onSelected is null) right.Children.Add(sourceRow);
        var number = FleetNumberPicker(null, availableNumbers.FirstOrDefault() ?? "001"); number.Margin = new Thickness(0, 5, 0, 2);
        StyleCatalogNumberPicker(number);
        if (onSelected is null)
        {
            right.Children.Add(Text("舰船编号", 12, Secondary, true));
            right.Children.Add(number);
            right.Children.Add(Text("自动推荐可用编号", 11, Muted));
        }
        var optional = new StackPanel();
        optional.Children.Add(Text("个人舰船名称", 12, Secondary)); var name = FleetInput("个人舰船名称", ""); optional.Children.Add(name);
        optional.Children.Add(Text("备注", 12, Secondary)); var notes = FleetInput("备注", "", true); optional.Children.Add(notes);
        var imageLabel = Text("未选择图片", 11, Muted);
        optional.Children.Add(FleetAction("选择舰船图片", () =>
        {
            var picker = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.webp", CheckFileExists = true };
            if (picker.ShowDialog(this) == true) { imageSource = picker.FileName; imageLabel.Text = Path.GetFileName(imageSource); }
        })); optional.Children.Add(imageLabel);
        if (onSelected is null)
        {
            right.Children.Add(new Expander { Header = "个人名称、备注与图片（可选）", Content = optional, Margin = new Thickness(0, 16, 0, 10), Foreground = Primary, FontWeight = FontWeights.Bold });
            right.Children.Add(Text("初始状态为未知，可稍后更新", 11, Muted));
        }
        else right.Children.Add(Text("确认后立即更新对比表，不会修改或添加你的舰队档案。", 12, Secondary));

        var footer = new DockPanel { Margin = new Thickness(0, 16, 0, 0) }; Grid.SetRow(footer, 2); rows.Children.Add(footer);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Right); footer.Children.Add(buttons);
        buttons.Children.Add(FleetAction("取消", CloseFleetDialog));
        var add = FleetButton(onSelected is null ? "添加舰船" : "用于对比", async () =>
        {
            if (selected is null) return;
            if (onSelected is not null)
            {
                var chosen = selected;
                TransitionFleetDialog(() =>
                {
                    onSelected(chosen);
                    Render();
                });
                return;
            }
            if (number.SelectedItem is not string selectedNumber) return;
            var ship = new Ship
            {
                Number = selectedNumber, Name = string.IsNullOrWhiteSpace(name.Text) ? selected.NameChinese : name.Text.Trim(),
                Model = string.IsNullOrWhiteSpace(selected.NameChinese) ? selected.NameEnglish : selected.NameChinese,
                ModelId = selected.Id, ModelNameChinese = selected.NameChinese, ModelNameEnglish = selected.NameEnglish,
                Manufacturer = selected.Manufacturer, IsStored = source == "入库船", Notes = notes.Text.Trim(),
                ImagePath = _vm.CopyImage(imageSource) ?? "", CreatedAt = DateTime.Now, ModifiedAt = DateTime.Now,
                Status = new ShipStatus(), StatusNeedsUpdate = true, StatusNeedsUpdateSince = DateTimeOffset.UtcNow
            };
            if (string.IsNullOrWhiteSpace(ship.Name)) ship.Name = ship.Model;
            FleetManagement.ValidateNumber(_vm.Ships, ship); _vm.Ships.Add(ship);
            if (!await PersistFleetAsync()) { _vm.Ships.Remove(ship); _vm.NotifyChanged(); return; }
            _vm.Search = ""; _vm.ManufacturerFilter = "全部制造商"; _vm.LocationFilter = "全部地点";
            DismissSavedFleetDialog(); NavigateToLocationShip(ship); ShowNotificationBubble($"已添加 {ship.Name} · #{ship.Number}", NotificationTone.Success, ship.Id);
        }); add.IsEnabled = false; add.Background = Accent; add.Foreground = Brushes.White; add.BorderBrush = Accent;
        add.MinWidth = 120; add.Height = 40; buttons.Children.Add(add);
        var footerHint = Text("Esc 取消", 11, Muted); footerHint.VerticalAlignment = VerticalAlignment.Center; footer.Children.Add(footerHint);

        void UpdateSelection()
        {
            selected = results.SelectedItem as ShipCatalogEntry; add.IsEnabled = selected is not null;
            maker.Text = selected?.NameEnglish.Split(' ')[0].ToUpperInvariant() ?? "";
            title.Text = selected?.NameChinese ?? "请选择舰船";
            if (selected is not null && string.IsNullOrWhiteSpace(title.Text)) title.Text = selected.NameEnglish;
            english.Text = selected?.NameEnglish ?? "";
            selectedLogo.Source = BrandLogoSource(selected?.Manufacturer, "color");
            selectedLogo.Visibility = selectedLogo.Source is null ? Visibility.Collapsed : Visibility.Visible;
            var values = new[] { selected?.Manufacturer, selected?.Role, selected?.Size, selected?.Dimensions };
            for (var index = 0; index < factValues.Count; index++) factValues[index].Text = string.IsNullOrWhiteSpace(values[index]) ? "—" : values[index];
            if (selected is not null && selected.Id != draftModelId)
            {
                name.Text = string.IsNullOrWhiteSpace(selected.NameChinese) ? selected.NameEnglish : selected.NameChinese;
                draftModelId = selected.Id;
            }
        }
        bool IsInFleet(ShipCatalogEntry entry) => _vm.Ships.Any(ship => ship.ModelId == entry.Id ||
            (string.IsNullOrWhiteSpace(ship.ModelId) && (ship.ModelNameEnglish.Equals(entry.NameEnglish, StringComparison.OrdinalIgnoreCase) || ship.Model == entry.NameChinese || ship.Model == entry.NameEnglish)));
        bool MatchesFilters(ShipCatalogEntry entry, int except = -1) =>
            (except == 0 || manufacturer == "全部制造商" || entry.Manufacturer == manufacturer) &&
            (except == 1 || role == "全部类型" || entry.Role == role) &&
            (except == 2 || size == "全部尺寸" || entry.Size == size) &&
            (except == 3 || inclusion == "全部收录情况" || IsInFleet(entry) == (inclusion == "已经添加"));
        void RefreshResults()
        {
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var query = search.Text.Trim();
            var pool = _shipCatalog.Where(entry => MatchesFilters(entry)).ToArray();
            var matches = pool.Select(entry => (Entry: entry, Score: CatalogNameScore(query, entry))).Where(item => item.Score >= 0)
                .OrderBy(item => item.Score).ThenBy(item => item.Entry.NameEnglish, StringComparer.OrdinalIgnoreCase).Select(item => item.Entry).ToArray();
            var suggestions = false;
            if (matches.Length == 0 && query.Length >= 5)
            {
                matches = pool.Select(entry => (Entry: entry, Score: CatalogNameScore(query, entry, true))).Where(item => item.Score >= 0)
                    .OrderBy(item => item.Score).ThenBy(item => item.Entry.NameEnglish, StringComparer.OrdinalIgnoreCase).Take(3).Select(item => item.Entry).ToArray();
                suggestions = matches.Length > 0;
            }
            var previous = selected;
            results.ItemsSource = matches;
            scrollMotion.ResetToTop();
            // Suggestions are never selected automatically, so a typo cannot silently choose a different model.
            results.SelectedItem = previous is not null && matches.Contains(previous) ? previous : null;
            count.Text = suggestions ? $"可能想找 · {matches.Length} 个建议" : $"舰船型号 · {matches.Length} 个型号";
            empty.Text = CatalogNormalize(query).Length == 1 ? "请输入至少 2 个字符搜索型号。" : "没有匹配型号，请检查名称或调整筛选。";
            empty.Visibility = matches.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSelection();
        }
        void BuildFilters()
        {
            filterHost.Children.Clear();
            void Filter(int row, int column, string label, IEnumerable<string> choices, Action<string> change)
            {
                var host = new Border { Margin = new Thickness(0, 0, column == 0 ? 8 : 0, 7) };
                var picker = (FrameworkElement)ThemePicker(label, choices, value => { change(value); BuildFilters(); RefreshResults(); }, 220, fleetOptionFeedback: true, compactFleetFeedback: true);
                picker.HorizontalAlignment = HorizontalAlignment.Stretch;
                picker.Width = double.NaN; host.Child = picker; Grid.SetRow(host, row); Grid.SetColumn(host, column); filterHost.Children.Add(host);
            }
            Filter(0, 0, manufacturer, new[] { "全部制造商" }.Concat(_shipCatalog.Where(entry => MatchesFilters(entry, 0)).Select(entry => entry.Manufacturer).Where(value => value.Length > 0).Distinct().Order()), value => manufacturer = value);
            Filter(0, 1, role, new[] { "全部类型" }.Concat(_shipCatalog.Where(entry => MatchesFilters(entry, 1)).Select(entry => entry.Role).Where(value => value.Length > 0).Distinct().Order()), value => role = value);
            Filter(1, 0, size, new[] { "全部尺寸" }.Concat(_shipCatalog.Where(entry => MatchesFilters(entry, 2)).Select(entry => entry.Size).Where(value => value.Length > 0).Distinct().Order()), value => size = value);
            var inclusionPool = _shipCatalog.Where(entry => MatchesFilters(entry, 3)).ToArray();
            var inclusionChoices = new List<string> { "全部收录情况" };
            if (inclusionPool.Any(entry => !IsInFleet(entry))) inclusionChoices.Add("尚未添加");
            if (inclusionPool.Any(IsInFleet)) inclusionChoices.Add("已经添加");
            Filter(1, 1, inclusion, inclusionChoices, value => inclusion = value);
        }
        results.SelectionChanged += (_, _) => UpdateSelection();
        search.TextChanged += (_, _) => RefreshResults();
        clear.Click += (_, _) => { manufacturer = "全部制造商"; role = "全部类型"; size = "全部尺寸"; inclusion = "全部收录情况"; BuildFilters(); RefreshResults(); };
        BuildFilters(); RefreshResults();

        var body = new Border { Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(24), Child = rows, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(195, 3, 9, 16)), Children = { body } };
        void Resize()
        {
            body.Width = Math.Min(1120, Math.Max(320, ActualWidth - 40)); body.Height = Math.Min(720, Math.Max(320, ActualHeight - 32));
            left.Margin = new Thickness(0, 0, ActualWidth < 1000 ? 14 : 22, 0);
            detailsBorder.Padding = new Thickness(ActualWidth < 1000 ? 14 : 22, 0, 0, 0);
        }
        shade.SizeChanged += (_, _) => Resize(); Resize();
        var overlay = new Border { Child = shade };
        overlay.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseFleetDialog(); e.Handled = true; } };
        PresentFleetOverlay(overlay, body, origin);
        Dispatcher.BeginInvoke(new Action(() => { if (_fleetOverlay?.Child == shade) search.Focus(); }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private System.Windows.Shapes.Path FleetCloseGlyph() => new()
    {
        Data = Geometry.Parse("M1,1 L11,11 M11,1 L1,11"), Width = 12, Height = 12,
        Stretch = Stretch.Uniform, Stroke = Accent, StrokeThickness = 1.8,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false
    };

    /// <summary>Short, bounded wheel easing; never transforms or caches text as a bitmap.</summary>
    private sealed class CatalogScrollMotion
    {
        private readonly ListBox _list;
        private ScrollViewer? _viewer;
        private double _target;
        private long _lastFrame;
        private bool _running;

        public CatalogScrollMotion(ListBox list)
        {
            _list = list;
            list.PreviewMouseWheel += OnWheel;
            // Native keyboard, touch and scrollbar input take over immediately.
            list.PreviewMouseDown += (_, _) => Stop();
            list.PreviewKeyDown += (_, _) => Stop();
            list.PreviewTouchDown += (_, _) => Stop();
            list.Unloaded += (_, _) => { Stop(); _viewer = null; };
            list.IsVisibleChanged += (_, _) => { if (!list.IsVisible) Stop(); };
        }

        public void ResetToTop()
        {
            Stop();
            _viewer ??= FindVisualChild<ScrollViewer>(_list);
            _viewer?.ScrollToTop();
        }

        private void OnWheel(object sender, MouseWheelEventArgs e)
        {
            _viewer ??= FindVisualChild<ScrollViewer>(_list);
            if (_viewer is null) return;
            e.Handled = true;
            if (_viewer.ScrollableHeight <= 0) { Stop(); return; }
            var current = _viewer.VerticalOffset;
            var row = FindVisualChild<ListBoxItem>(_list);
            var distance = row is null ? 84 : Math.Clamp(row.ActualHeight + row.Margin.Top + row.Margin.Bottom, 48, 140);
            var delta = -Math.Clamp(e.Delta / 120d, -3, 3) * distance;
            if (delta == 0) return;
            // A reversal discards the previous direction's remaining travel.
            if (!_running || Math.Sign(delta) != Math.Sign(_target - current)) _target = current;
            var maxLead = Math.Max(distance, Math.Min(distance * 2, _viewer.ViewportHeight * .6));
            _target = Math.Clamp(Math.Clamp(_target + delta, current - maxLead, current + maxLead), 0, _viewer.ScrollableHeight);
            if (Math.Abs(_target - current) < .1) { Stop(); return; }
            if (_running) return;
            _running = true;
            _lastFrame = System.Diagnostics.Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += OnFrame;
        }

        private void OnFrame(object? sender, EventArgs e)
        {
            if (_viewer is null || !_list.IsVisible) { Stop(); return; }
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            var elapsed = Math.Min(.05, System.Diagnostics.Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds);
            if (elapsed <= 0) return;
            _lastFrame = now;
            var scale = VisualTreeHelper.GetDpi(_viewer).DpiScaleY;
            _target = Math.Clamp(_target, 0, _viewer.ScrollableHeight);
            var current = _viewer.VerticalOffset;
            var remaining = _target - current;
            // Time-based easing behaves consistently on 60/120/144Hz displays.
            var next = current + remaining * (1 - Math.Exp(-elapsed / .045));
            var finish = Math.Abs(remaining) <= 1 / scale;
            // Align glyphs to physical pixels throughout the movement.
            var aligned = Math.Round((finish ? _target : next) * scale) / scale;
            if (!finish && Math.Abs(aligned - current) < .5 / scale)
                aligned = current + Math.Sign(remaining) / scale;
            _viewer.ScrollToVerticalOffset(Math.Clamp(aligned, 0, _viewer.ScrollableHeight));
            if (finish) Stop();
        }

        private void Stop()
        {
            if (!_running) return;
            CompositionTarget.Rendering -= OnFrame;
            _running = false;
        }
    }

    private void StyleCatalogNumberPicker(ComboBox picker)
    {
        var template = new ControlTemplate(typeof(ComboBox));
        var grid = new FrameworkElementFactory(typeof(Grid));
        var toggle = new FrameworkElementFactory(typeof(ToggleButton));
        toggle.SetValue(Control.BackgroundProperty, Panel); toggle.SetValue(Control.BorderBrushProperty, Line);
        toggle.SetValue(Control.ForegroundProperty, Primary); toggle.SetValue(Control.FocusableProperty, false);
        toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(ComboBox.IsDropDownOpen)) { RelativeSource = RelativeSource.TemplatedParent, Mode = BindingMode.TwoWay });
        var toggleTemplate = new ControlTemplate(typeof(ToggleButton));
        var surface = new FrameworkElementFactory(typeof(Border)); surface.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        surface.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty)); surface.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        surface.SetValue(Border.CornerRadiusProperty, new CornerRadius(9)); surface.SetValue(Border.PaddingProperty, new Thickness(12, 0, 12, 0));
        var content = new FrameworkElementFactory(typeof(DockPanel)); content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path)); arrow.SetValue(DockPanel.DockProperty, Dock.Right);
        arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M1,1 L5,5 L9,1")); arrow.SetValue(System.Windows.Shapes.Path.StrokeProperty, Accent);
        arrow.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.5); arrow.SetValue(FrameworkElement.WidthProperty, 9d); arrow.SetValue(FrameworkElement.HeightProperty, 5d);
        arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center); content.AppendChild(arrow);
        var label = new FrameworkElementFactory(typeof(CrispTextBlock)); label.SetValue(TextBlock.ForegroundProperty, Primary); label.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        label.SetBinding(TextBlock.TextProperty, new Binding(nameof(ComboBox.SelectedItem)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ComboBox), 1), StringFormat = "#{0}" });
        content.AppendChild(label); surface.AppendChild(content); toggleTemplate.VisualTree = surface; toggle.SetValue(Control.TemplateProperty, toggleTemplate); grid.AppendChild(toggle);
        var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup"); popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
        popup.SetValue(Popup.AllowsTransparencyProperty, true);
        popup.SetBinding(Popup.IsOpenProperty, new Binding(nameof(ComboBox.IsDropDownOpen)) { RelativeSource = RelativeSource.TemplatedParent });
        var popupBorder = new FrameworkElementFactory(typeof(Border)); popupBorder.SetValue(Border.BackgroundProperty, Panel); popupBorder.SetValue(Border.BorderBrushProperty, Line);
        popupBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1)); popupBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        popupBorder.SetValue(Border.PaddingProperty, new Thickness(5));
        popupBorder.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(FrameworkElement.ActualWidth)) { RelativeSource = RelativeSource.TemplatedParent });
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer)); scroll.SetValue(FrameworkElement.MaxHeightProperty, 240d);
        scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto); scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter))); popupBorder.AppendChild(scroll); popup.AppendChild(popupBorder); grid.AppendChild(popup);
        template.VisualTree = grid; picker.Template = template;
        picker.ItemContainerStyle = new Style(typeof(ComboBoxItem)) { Setters = { new Setter(Control.ForegroundProperty, Primary), new Setter(Control.BackgroundProperty, Panel), new Setter(Control.PaddingProperty, new Thickness(9, 5, 9, 5)) } };
    }
}
