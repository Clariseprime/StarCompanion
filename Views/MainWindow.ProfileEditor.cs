using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private TextBlock FleetEnglishAndManufacturer(string english, string manufacturer, double size = 12)
    {
        var text = Text("", size, Secondary); text.FontStyle = FontStyles.Normal;
        if (!string.IsNullOrWhiteSpace(english)) text.Inlines.Add(new Run(english) { FontStyle = FontStyles.Normal });
        if (!string.IsNullOrWhiteSpace(manufacturer))
        {
            if (text.Inlines.Count > 0) text.Inlines.Add(new Run(" · ") { FontStyle = FontStyles.Normal });
            text.Inlines.Add(new Run(manufacturer) { FontStyle = FontStyles.Italic });
        }
        return text;
    }
    private void ShowShipProfileEditor(Ship existing, FrameworkElement? origin = null, Point? originInRoot = null)
    {
        var draft = existing.Copy();
        var selectedModel = _shipCatalog.FirstOrDefault(entry => entry.Id == draft.ModelId) ??
            _shipCatalog.FirstOrDefault(entry => entry.NameEnglish.Equals(draft.ModelNameEnglish, StringComparison.OrdinalIgnoreCase) ||
                entry.NameEnglish.Equals(draft.Model, StringComparison.OrdinalIgnoreCase) || entry.NameChinese == draft.Model);
        var originalModel = selectedModel;
        var imageSource = draft.ImagePath;
        var stored = draft.IsStored;
        var name = FleetInput("舰船名称", draft.Name, hoverScale: 1.002, pressedScale: .999); name.Height = 42; name.Padding = new Thickness(8, 3, 8, 3); name.Margin = new Thickness(3, 5, 3, 12); name.VerticalContentAlignment = VerticalAlignment.Center;
        var notes = FleetInput("备注", draft.Notes, true, hoverScale: 1.003, pressedScale: .999); notes.Height = 96; notes.Padding = new Thickness(6, 4, 6, 4);
        notes.Margin = new Thickness(3, 5, 3, 12);
        var number = FleetNumberPicker(draft.Id, draft.Number, hoverScale: 1.002); StyleCatalogNumberPicker(number); number.Margin = new Thickness(3, 5, 3, 4);
        bool IsDirty() => name.Text != draft.Name || notes.Text != draft.Notes || number.SelectedItem as string != draft.Number || stored != draft.IsStored || imageSource != draft.ImagePath || selectedModel?.Id != originalModel?.Id;
        void TryClose()
        {
            if (_fleetSaving) return;
            if (IsDirty() && MessageBox.Show(this, "放弃本次未保存的档案修改吗？", "未保存的修改", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            CloseFleetDialog();
        }

        var frame = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto }) frame.RowDefinitions.Add(new RowDefinition { Height = height });
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var close = FleetAction("", TryClose); close.Content = FleetCloseGlyph(); close.Width = close.Height = 36; close.Margin = new Thickness(0); close.Padding = new Thickness(0);
        close.HorizontalContentAlignment = HorizontalAlignment.Center; close.VerticalContentAlignment = VerticalAlignment.Center; close.ToolTip = "关闭";
        System.Windows.Automation.AutomationProperties.SetName(close, "关闭编辑舰船档案"); DockPanel.SetDock(close, Dock.Right); header.Children.Add(close);
        var heading = new StackPanel(); heading.Children.Add(Text("编辑舰船档案", 27, Primary, true));
        heading.Children.Add(Text("修改长期档案；位置、船体与补给请使用“更新状态”。", 12, Secondary)); header.Children.Add(heading); frame.Children.Add(header);

        var identity = new DockPanel();
        var change = FleetAction("更换型号", () => { }); change.Margin = new Thickness(12, 0, 0, 0); change.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(change, Dock.Right); identity.Children.Add(change);
        var numberLabel = Text("#" + draft.Number, 23, Primary, true); numberLabel.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(numberLabel, Dock.Right); identity.Children.Add(numberLabel);
        number.SelectionChanged += (_, _) => numberLabel.Text = "#" + (number.SelectedItem as string ?? draft.Number);
        var modelLogo = new Image { Width = 54, Height = 54, Stretch = Stretch.Uniform, Opacity = .96, IsHitTestVisible = false, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
        DockPanel.SetDock(modelLogo, Dock.Left); identity.Children.Add(modelLogo);
        var modelName = Text("", 25, Primary, true); modelName.TextWrapping = TextWrapping.NoWrap; modelName.TextTrimming = TextTrimming.CharacterEllipsis;
        var modelEnglish = Text("", 12, Secondary); modelEnglish.Opacity = .7;
        var identityText = new StackPanel(); identityText.Children.Add(modelName); identityText.Children.Add(modelEnglish); identity.Children.Add(identityText);
        var summary = new Border { Child = identity, Padding = new Thickness(16, 12, 16, 12), BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 18) };
        Grid.SetRow(summary, 1); frame.Children.Add(summary);

        var contentHost = new Grid(); Grid.SetRow(contentHost, 2); frame.Children.Add(contentHost);
        var columns = new Grid(); columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.25, GridUnitType.Star) }); columns.ColumnDefinitions.Add(new ColumnDefinition()); contentHost.Children.Add(columns);
        var personal = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
        var personalTitle = Text("个人档案", 19, Primary, true); personalTitle.Margin = new Thickness(0, 0, 0, 10); personal.Children.Add(personalTitle);
        personal.Children.Add(Text("舰船名称", 12, Secondary, true)); personal.Children.Add(name);
        var numberAndSource = new Grid(); numberAndSource.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) }); numberAndSource.ColumnDefinitions.Add(new ColumnDefinition());
        var numbers = new StackPanel { Margin = new Thickness(0, 0, 14, 0) }; numbers.Children.Add(Text("舰船编号", 12, Secondary, true)); numbers.Children.Add(number);
        numbers.Children.Add(Text(int.TryParse(draft.Number, out var oldNumber) && oldNumber > FleetManagement.MaximumNumber ? "旧编号可保留，新编号001～050" : "可选编号 001～050", 11, Muted)); numberAndSource.Children.Add(numbers);
        var sources = new StackPanel(); sources.Children.Add(Text("舰船来源", 12, Secondary, true));
        var sourceButtons = new Dictionary<bool, Button>(); var sourceRow = new UniformGrid { Columns = 2, Margin = new Thickness(0, 5, 0, 0) };
        foreach (var choice in new[] { true, false })
        {
            var button = FleetAction(choice ? "入库船" : "游戏内获取", () => { }); button.Padding = new Thickness(5, 7, 5, 7); button.Margin = new Thickness(0, 0, 5, 0); button.Height = 40;
            sourceButtons.Add(choice, button); sourceRow.Children.Add(button);
            button.Click += (_, _) => { stored = choice; RefreshSource(); };
        }
        void RefreshSource()
        {
            foreach (var pair in sourceButtons) { pair.Value.Background = pair.Key == stored ? NavigationHoverBrush() : Panel; pair.Value.BorderBrush = pair.Key == stored ? Accent : Line; pair.Value.Foreground = pair.Key == stored ? Accent : Primary; }
        }
        RefreshSource(); sources.Children.Add(sourceRow); Grid.SetColumn(sources, 1); numberAndSource.Children.Add(sources); personal.Children.Add(numberAndSource);
        var notesLabel = Text("备注（可选）", 12, Secondary, true); notesLabel.Margin = new Thickness(0, 14, 0, 0); personal.Children.Add(notesLabel); personal.Children.Add(notes);
        var personalScroll = new ScrollViewer { Content = personal, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }; columns.Children.Add(personalScroll);

        var reference = new StackPanel(); reference.Children.Add(Text("型号资料", 19, Primary, true));
        var fromCatalog = Text("来自内置舰船图鉴", 11, Muted); fromCatalog.Margin = new Thickness(0, 3, 0, 10); reference.Children.Add(fromCatalog);
        var facts = new Grid(); facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) }); facts.ColumnDefinitions.Add(new ColumnDefinition());
        var factValues = new List<TextBlock>();
        foreach (var caption in new[] { "制造商", "定位", "尺寸级别", "长 × 宽 × 高" })
        {
            var row = factValues.Count; facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = Text(caption, 12, Secondary, true); label.Margin = new Thickness(0, 0, 8, 12); Grid.SetRow(label, row); facts.Children.Add(label);
            var value = Text("", 13, Primary, true); if (row == 0) value.FontStyle = FontStyles.Italic;
            value.Margin = new Thickness(0, 0, 0, 12); Grid.SetRow(value, row); Grid.SetColumn(value, 1); facts.Children.Add(value); factValues.Add(value);
        }
        reference.Children.Add(facts); reference.Children.Add(new Border { Background = Line, Height = 1, Margin = new Thickness(0, 0, 0, 12) });
        reference.Children.Add(Text("舰船图片（可选）", 13, Primary, true));
        var imagePreview = new Border { Width = 64, Height = 64, CornerRadius = new CornerRadius(9), BorderBrush = Line, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 12, 0), ClipToBounds = true };
        var imageLabel = Text("", 12, Secondary); imageLabel.TextTrimming = TextTrimming.CharacterEllipsis; imageLabel.TextWrapping = TextWrapping.NoWrap;
        var imageButtons = new WrapPanel();
        var chooseImage = FleetAction("选择图片", () => { }); chooseImage.Padding = new Thickness(9, 5, 9, 5);
        var removeImage = FleetAction("移除", () => { }); removeImage.Padding = new Thickness(7, 5, 7, 5);
        imageButtons.Children.Add(chooseImage); imageButtons.Children.Add(removeImage);
        var imageControls = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; imageControls.Children.Add(imageLabel); imageControls.Children.Add(imageButtons);
        var imageRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(imagePreview, Dock.Left); imageRow.Children.Add(imagePreview); imageRow.Children.Add(imageControls); reference.Children.Add(imageRow);
        void RefreshImage()
        {
            var bitmap = LoadImage(imageSource, 128, 128);
            if (bitmap is null)
            {
                var placeholder = Text("◇", 26, Muted); placeholder.HorizontalAlignment = HorizontalAlignment.Center; placeholder.VerticalAlignment = VerticalAlignment.Center;
                imagePreview.Child = placeholder;
            }
            else imagePreview.Child = new Image { Source = bitmap, Stretch = Stretch.UniformToFill };
            imageLabel.Text = string.IsNullOrWhiteSpace(imageSource) ? "未添加图片" : Path.GetFileName(imageSource);
            imageLabel.ToolTip = imageLabel.Text; removeImage.Visibility = string.IsNullOrWhiteSpace(imageSource) ? Visibility.Collapsed : Visibility.Visible;
        }
        RefreshImage();
        chooseImage.Click += (_, _) =>
        {
            var picker = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.webp", CheckFileExists = true };
            if (picker.ShowDialog(this) == true) { imageSource = picker.FileName; RefreshImage(); }
        };
        removeImage.Click += (_, _) => { imageSource = ""; RefreshImage(); };
        var referenceBorder = new Border { Padding = new Thickness(24, 0, 0, 0), BorderBrush = Line, BorderThickness = new Thickness(1, 0, 0, 0), Child = new ScrollViewer { Content = reference, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        Grid.SetColumn(referenceBorder, 1); columns.Children.Add(referenceBorder);
        void RefreshModelSummary()
        {
            var maker = FleetManufacturerShortName(selectedModel?.Manufacturer ?? draft.Manufacturer);
            var title = selectedModel?.NameChinese ?? draft.ModelNameChinese;
            if (string.IsNullOrWhiteSpace(title) || title == "未提供中文名") title = selectedModel?.NameEnglish ?? draft.Model;
            modelName.Inlines.Clear();
            if (maker.Length > 0) modelName.Inlines.Add(new Run(maker + "  ") { FontStyle = FontStyles.Italic, Foreground = Accent, FontWeight = FontWeights.ExtraBold });
            modelName.Inlines.Add(new Run(title)); modelEnglish.Text = selectedModel?.NameEnglish ?? draft.ModelNameEnglish;
            modelLogo.Source = BrandLogoSource(selectedModel?.Manufacturer ?? draft.Manufacturer, "color");
            modelLogo.Visibility = modelLogo.Source is null ? Visibility.Collapsed : Visibility.Visible;
            var values = new[] { selectedModel?.Manufacturer ?? draft.Manufacturer, selectedModel?.Role, selectedModel?.Size, selectedModel?.Dimensions };
            for (var index = 0; index < factValues.Count; index++) factValues[index].Text = string.IsNullOrWhiteSpace(values[index]) ? "未知" : values[index];
            fromCatalog.Text = selectedModel is null ? "旧型号资料保留，可按需重新选择" : "来自内置舰船图鉴";
        }
        RefreshModelSummary();

        // The chooser replaces only the form area; no nested overlay or second editor.
        var chooser = new Grid { Visibility = Visibility.Collapsed }; chooser.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); chooser.RowDefinitions.Add(new RowDefinition()); chooser.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); contentHost.Children.Add(chooser);
        var modelSearch = FleetInput("搜索中文名、英文名或型号", ""); modelSearch.Height = 42; modelSearch.Padding = new Thickness(7, 3, 7, 3); modelSearch.VerticalContentAlignment = VerticalAlignment.Center;
        var searchArea = new StackPanel(); searchArea.Children.Add(Text("搜索中文名、英文名或型号", 12, Secondary, true)); searchArea.Children.Add(modelSearch);
        var searchInfo = Text("", 11, Muted); searchInfo.Margin = new Thickness(0, 0, 0, 8); searchArea.Children.Add(searchInfo); chooser.Children.Add(searchArea);
        var modelResults = new ListBox { ItemTemplate = ShipCatalogTemplate(), HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), Padding = new Thickness(5), FocusVisualStyle = null };
        var modelRowStyle = new Style(typeof(ListBoxItem));
        modelRowStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(12, 9, 12, 9)));
        modelRowStyle.Setters.Add(new Setter(Control.MarginProperty, new Thickness(2, 0, 2, 4)));
        modelRowStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        modelRowStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        modelRowStyle.Setters.Add(new Setter(Control.BorderBrushProperty, Line)); modelRowStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        modelRowStyle.Setters.Add(new Setter(Control.FocusVisualStyleProperty, null));
        var rowBorder = new FrameworkElementFactory(typeof(Border)); rowBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        rowBorder.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty)); rowBorder.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        rowBorder.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty)); rowBorder.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty)); rowBorder.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        modelRowStyle.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = rowBorder }));
        foreach (var property in new[] { UIElement.IsMouseOverProperty, ListBoxItem.IsSelectedProperty })
        {
            var trigger = new Trigger { Property = property, Value = true }; trigger.Setters.Add(new Setter(Control.BackgroundProperty, NavigationHoverBrush()));
            if (property == ListBoxItem.IsSelectedProperty) trigger.Setters.Add(new Setter(Control.BorderBrushProperty, Accent));
            modelRowStyle.Triggers.Add(trigger);
        }
        modelResults.ItemContainerStyle = modelRowStyle;
        VirtualizingPanel.SetIsVirtualizing(modelResults, true); VirtualizingPanel.SetVirtualizationMode(modelResults, VirtualizationMode.Recycling); VirtualizingPanel.SetScrollUnit(modelResults, ScrollUnit.Pixel); ScrollViewer.SetCanContentScroll(modelResults, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(modelResults, ScrollBarVisibility.Disabled);
        var chooserMotion = new CatalogScrollMotion(modelResults); Grid.SetRow(modelResults, 1); chooser.Children.Add(modelResults);
        var chooserButtons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) }; Grid.SetRow(chooserButtons, 2); chooser.Children.Add(chooserButtons);
        void CloseChooser() { chooserMotion.ResetToTop(); chooser.Visibility = Visibility.Collapsed; columns.Visibility = Visibility.Visible; change.IsEnabled = true; }
        chooserButtons.Children.Add(FleetAction("取消更换", CloseChooser));
        var useModel = FleetAction("使用此型号", () =>
        {
            if (modelResults.SelectedItem is not ShipCatalogEntry entry) { ShowFleetToast("请先选择一个型号", NotificationTone.Warning); return; }
            selectedModel = entry; RefreshModelSummary(); CloseChooser();
        }); useModel.IsEnabled = false; chooserButtons.Children.Add(useModel);
        modelResults.SelectionChanged += (_, _) => useModel.IsEnabled = modelResults.SelectedItem is ShipCatalogEntry;
        void RefreshModels()
        {
            var term = modelSearch.Text.Trim();
            var matches = _shipCatalog.Select(entry => (Entry: entry, Score: CatalogNameScore(term, entry))).Where(item => item.Score >= 0).OrderBy(item => item.Score).ThenBy(item => item.Entry.NameEnglish).Select(item => item.Entry).ToArray();
            var suggestions = matches.Length == 0 && term.Length >= 5;
            if (suggestions) matches = _shipCatalog.Select(entry => (Entry: entry, Score: CatalogNameScore(term, entry, true))).Where(item => item.Score >= 0).OrderBy(item => item.Score).Take(3).Select(item => item.Entry).ToArray();
            searchInfo.Text = matches.Length == 0 ? "没有匹配型号，请检查名称；至少输入两个字符。" : suggestions ? $"可能想找 · {matches.Length} 个建议" : $"{matches.Length} 个型号 · 选择后点击使用此型号";
            modelResults.ItemsSource = matches; chooserMotion.ResetToTop();
        }
        modelSearch.TextChanged += (_, _) => RefreshModels();
        change.Click += (_, _) => { columns.Visibility = Visibility.Collapsed; chooser.Visibility = Visibility.Visible; change.IsEnabled = false; modelSearch.Text = ""; RefreshModels(); modelSearch.Focus(); };

        var danger = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        var delete = FleetAction("删除舰船", () => { }); delete.Foreground = Brush("#B64C57"); delete.Padding = new Thickness(10, 5, 10, 5); delete.BorderBrush = Brushes.Transparent; delete.Background = Brushes.Transparent;
        delete.Click += async (_, _) => await RunFleetOperationAsync(async () => await DeleteShipFromEditorAsync(existing));
        DockPanel.SetDock(delete, Dock.Left); danger.Children.Add(delete);
        var warning = Text("删除前将核对编号与中英文名称", 11, Muted); warning.VerticalAlignment = VerticalAlignment.Center; danger.Children.Add(warning);
        var dangerBorder = new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = danger, Margin = new Thickness(0, 14, 0, 0) }; Grid.SetRow(dangerBorder, 3); frame.Children.Add(dangerBorder);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; Grid.SetRow(footer, 4); frame.Children.Add(footer);
        var footerButtons = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(footerButtons, Dock.Right); footer.Children.Add(footerButtons);
        footerButtons.Children.Add(FleetAction("取消", TryClose));
        var save = FleetButton("保存修改", async () =>
        {
            if (chooser.Visibility == Visibility.Visible) throw new ArgumentException("请先使用所选型号或取消更换。");
            if (string.IsNullOrWhiteSpace(name.Text)) throw new ArgumentException("请填写舰船名称。");
            if (!_vm.Ships.Contains(existing)) throw new InvalidOperationException("舰船已不存在。");
            draft.Number = number.SelectedItem as string ?? throw new ArgumentException("请选择未被占用的编号。"); FleetManagement.ValidateNumber(_vm.Ships, draft);
            draft.Name = name.Text.Trim(); draft.Notes = notes.Text.Trim(); draft.IsStored = stored;
            if (selectedModel is not null)
            {
                draft.ModelId = selectedModel.Id; draft.ModelNameChinese = selectedModel.NameChinese; draft.ModelNameEnglish = selectedModel.NameEnglish;
                draft.Model = string.IsNullOrWhiteSpace(selectedModel.NameChinese) || selectedModel.NameChinese == "未提供中文名" ? selectedModel.NameEnglish : selectedModel.NameChinese; draft.Manufacturer = selectedModel.Manufacturer;
            }
            if (imageSource != draft.ImagePath) draft.ImagePath = _vm.CopyImage(imageSource) ?? "";
            // Keep status and driving data on the live record; game events can update them while editing.
            existing.Number = draft.Number; existing.Name = draft.Name; existing.Model = draft.Model; existing.ModelId = draft.ModelId;
            existing.ModelNameChinese = draft.ModelNameChinese; existing.ModelNameEnglish = draft.ModelNameEnglish; existing.Manufacturer = draft.Manufacturer;
            existing.Notes = draft.Notes; existing.ImagePath = draft.ImagePath; existing.IsStored = stored; existing.ModifiedAt = DateTime.Now;
            if (await PersistFleetAsync())
            {
                DismissSavedFleetDialog(); Render();
                ShowFleetToast($"舰船档案已保存 · {existing.Name}", NotificationTone.Success);
            }
        }); save.Background = Brush("#2E8780"); save.Foreground = Brushes.White; save.BorderBrush = save.Background; save.MinWidth = 120; save.Height = 40; footerButtons.Children.Add(save);
        chooser.IsVisibleChanged += (_, _) => save.IsEnabled = chooser.Visibility != Visibility.Visible;
        var footerNote = Text("仅保存本次档案修改", 11, Muted); footerNote.VerticalAlignment = VerticalAlignment.Center; footer.Children.Add(footerNote);
        var body = new Border { Child = frame, Padding = new Thickness(24), Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(195, 3, 9, 16)), Children = { body } };
        void Resize() { body.Width = Math.Min(1040, Math.Max(320, ActualWidth - 40)); body.Height = Math.Min(720, Math.Max(320, ActualHeight - 32)); }
        Resize(); shade.SizeChanged += (_, _) => Resize();
        var overlay = new Border { Child = shade };
        overlay.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { if (chooser.Visibility == Visibility.Visible) CloseChooser(); else TryClose(); e.Handled = true; } };
        PresentFleetOverlay(overlay, body, origin, originInRoot);
    }
}
