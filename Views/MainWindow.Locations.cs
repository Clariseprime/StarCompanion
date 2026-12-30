using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;
using StarCitizenFleetManager.ViewModels;
namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private bool _locationMutationBusy;
    private Border? _locationEditorOverlay;
    private Canvas? _locationDragLayer;
    private Border? _locationDragGhost;
    private LocationEntry? _locationDragging;
    private Border? _locationDragSource;
    private Border? _locationDropTarget;
    private Border? _locationDropMarker;
    private bool _locationDropAfter;
    private Point _locationDragOffset;
    private readonly List<(LocationEntry Entry, Border Card, Border Marker)> _locationDragCards = [];
    private Action? _reorderLocationsView;
    private bool _locationLibraryMode;
    private string _locationViewMode = "卡片";
    private string? _locationViewTransitionFrom;
    private string _locationLibrarySearch = "";
    private string _locationSystemFilter = "全部星系";
    private string _locationTypeFilter = "全部类型";
    private string _locationPlanetFilter = "全部地点";

    private UIElement Locations()
    {
        _locations.SynchronizeShips();
        var page = new Grid(); page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); page.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); page.RowDefinitions.Add(new RowDefinition());
        Panel rows = CreateLocationRowsPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var cards = new Dictionary<Guid, UIElement>();
        TextBlock? librarySummary = null;
        ContentControl? libraryFiltersHost = null;
        var toolbarHost = new ContentControl();
        var heading = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        heading.ColumnDefinitions.Add(new ColumnDefinition()); heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var description = _locationLibraryMode ? "浏览内置地点目录，按星系、类型或名称查找。" : "你的常用停放地点；固定、置顶和排序设置会继续保留。";
        var title = PageHeader("地点管理", description);
        var modeSubtitle = title.Children.OfType<TextBlock>().Last();
        title.Margin = new Thickness(0, 0, 20, 0); heading.Children.Add(title);
        var modes = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        Button ModeButton(string label, bool active)
        {
            var button = Action(label, () => { });
            ApplyModeStyle(button, active);
            return button;
        }
        void ApplyModeStyle(Button button, bool active)
        {
            button.Height = 36; button.MinWidth = 112; button.Padding = new Thickness(14, 6, 14, 6); button.Margin = new Thickness(0, 0, 6, 0);
            button.Background = active ? Brush(ThemeColor("#213648", "#F3E5ED", "#E5EEF1", "#E2E3E5", "#2A2B2E")) : Panel;
            button.Foreground = active ? Accent : Secondary;
            button.BorderBrush = active ? Accent : Line;
            button.BorderThickness = new Thickness(active ? 1.2 : 1);
            button.FontWeight = active ? FontWeights.Bold : FontWeights.SemiBold;
        }
        var personalModeButton = ModeButton("我的常用", !_locationLibraryMode);
        var libraryModeButton = ModeButton("浏览全地点", _locationLibraryMode);
        modes.Children.Add(personalModeButton);
        modes.Children.Add(libraryModeButton);
        void UpdateLocationModeButtons()
        {
            ApplyModeStyle(personalModeButton, !_locationLibraryMode);
            ApplyModeStyle(libraryModeButton, _locationLibraryMode);
            modeSubtitle.Text = _locationLibraryMode
                ? "浏览内置地点目录，可按星系、类型、行星或名称查找。"
                : "你的常用停放地点；固定、置顶和排序设置会继续保留。";
        }
        personalModeButton.Click += (_, _) => { _locationLibraryMode = false; UpdateLocationModeButtons(); Rebuild(); };
        libraryModeButton.Click += (_, _) => { _locationLibraryMode = true; ResetLibraryFilters(); UpdateLocationModeButtons(); Rebuild(); };
        void ResetLibraryFilters()
        {
            _locationLibrarySearch = ""; _locationSystemFilter = "全部星系"; _locationTypeFilter = "全部类型"; _locationPlanetFilter = "全部地点";
        }
        void ChangeLocationViewMode(string mode)
        {
            if (mode is not ("卡片" or "列表") || _locationViewMode == mode) return;
            _locationViewTransitionFrom = _locationViewMode;
            _locationViewMode = mode;
            try { SaveFleetPreferences(); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "地点展示方式未能保存"); }
            Rebuild();
            _locationViewTransitionFrom = null;
        }
        Grid.SetColumn(modes, 1); heading.Children.Add(modes);
        Grid.SetRow(heading, 0); page.Children.Add(heading);
        toolbarHost.Margin = new Thickness(0, 0, 0, 14); Grid.SetRow(toolbarHost, 1); page.Children.Add(toolbarHost);
        scroll.Content = rows;
        void FitLocationCards()
        {
            if (rows is not WrapPanel wrap || scroll.ViewportWidth <= 0) return;
            var width = scroll.ViewportWidth;
            var columns = width >= 960 ? 3 : width >= 620 ? 2 : 1;
            var cardWidth = Math.Max(260, Math.Floor((width - columns * 12) / columns));
            wrap.Width = width;
            foreach (var child in wrap.Children.OfType<FrameworkElement>()) child.Width = cardWidth;
            wrap.InvalidateMeasure();
        }
        scroll.SizeChanged += (_, _) => FitLocationCards();
        scroll.ScrollChanged += (_, e) => { if (Math.Abs(e.ViewportWidthChange) > .5) FitLocationCards(); };
        scroll.Loaded += (_, _) => FitLocationCards();
        Grid.SetRow(scroll, 2); page.Children.Add(scroll);
        _locationDragLayer = new Canvas { IsHitTestVisible = false, ClipToBounds = true }; Grid.SetRowSpan(_locationDragLayer, 3); page.Children.Add(_locationDragLayer);
        page.PreviewMouseMove += LocationDragMouseMove;
        page.PreviewMouseLeftButtonUp += LocationDragMouseUp;
        _reorderLocationsView = Reorder;
        Rebuild(); return page;
        void SetToolbar(Func<UIElement> create)
        {
            toolbarHost.Content = null;
            toolbarHost.Content = create();
        }
        UIElement SortPicker() => ThemePicker(_locations.SortMode, LocationsViewModel.SortModes,
            async mode => { await ChangeLocationSortAsync(mode, Reorder); }, 210);
        UIElement LibraryToolbar()
        {
            var currentSummary = Text("", 12, Secondary);
            librarySummary = currentSummary;
            var toolbar = new Grid(); toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); toolbar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var search = FleetInput("搜索地点名称、区域或英文名", _locationLibrarySearch, hoverScale: 1.003, pressedScale: .999);
            search.Height = 40; search.Margin = new Thickness(2, 3, 2, 3); search.Padding = new Thickness(17, 0, 10, 0); search.VerticalContentAlignment = VerticalAlignment.Center;
            var searchHost = new Grid { Height = 46, ClipToBounds = false }; searchHost.Children.Add(search);
            searchHost.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M6.5,1 A5.5,5.5 0 1 1 6.49,1 M10.5,10.5 L15,15"), Stroke = Secondary, StrokeThickness = 1.7,
                Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0), IsHitTestVisible = false
            });
            var hint = Text("搜索中文名、英文名或所属区域", 11, Muted); hint.Margin = new Thickness(37, 0, 10, 0); hint.VerticalAlignment = VerticalAlignment.Center; hint.IsHitTestVisible = false;
            searchHost.Children.Add(hint); Grid.SetRow(searchHost, 0); toolbar.Children.Add(searchHost);
            var filtersHost = new ContentControl { Margin = new Thickness(0, 0, 0, 3), Content = BuildLibraryFilters() };
            libraryFiltersHost = filtersHost;
            Grid.SetRow(filtersHost, 1); toolbar.Children.Add(filtersHost);
            currentSummary.Margin = new Thickness(0, 3, 0, 0); Grid.SetRow(currentSummary, 2); toolbar.Children.Add(currentSummary);
            search.TextChanged += (_, _) =>
            {
                _locationLibrarySearch = search.Text;
                hint.Visibility = string.IsNullOrEmpty(search.Text) ? Visibility.Visible : Visibility.Collapsed;
                filtersHost.Content = BuildLibraryFilters();
                RefreshLibraryRows();
            };
            hint.Visibility = string.IsNullOrEmpty(search.Text) ? Visibility.Visible : Visibility.Collapsed;
            return toolbar;
        }
        UIElement BuildLibraryFilters()
        {
            var queryTerms = _locationLibrarySearch.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var planets = _locationCatalog.Where(entry => entry.System == "斯坦顿星系" && entry.Type == "行星").ToArray();
            bool SearchMatches(LocationCatalogEntry entry) => queryTerms.All(term =>
                string.Join(" ", entry.NameChinese, entry.NameEnglish, entry.System, entry.Type, entry.Region)
                    .Contains(term, StringComparison.CurrentCultureIgnoreCase));
            bool IsWithinPlanet(LocationCatalogEntry entry, string planetName)
            {
                var planet = planets.FirstOrDefault(item => item.NameChinese == planetName);
                if (planet is null) return false;
                return entry.NameChinese == planet.NameChinese || entry.NameEnglish == planet.NameEnglish ||
                       entry.Region == planet.NameChinese || entry.Region == planet.NameEnglish ||
                       entry.Region == planet.NameChinese + "轨道";
            }
            bool Matches(LocationCatalogEntry entry, bool includeSystem = true, bool includeType = true, bool includePlanet = true) =>
                SearchMatches(entry) &&
                (!includeSystem || _locationSystemFilter == "全部星系" || entry.System == _locationSystemFilter) &&
                (!includeType || _locationTypeFilter == "全部类型" || entry.Type == _locationTypeFilter) &&
                (!includePlanet || _locationPlanetFilter == "全部地点" || IsWithinPlanet(entry, _locationPlanetFilter));

            for (var pass = 0; pass < 3; pass++)
            {
                if (_locationPlanetFilter != "全部地点" && _locationSystemFilter != "斯坦顿星系") _locationPlanetFilter = "全部地点";
                if (_locationSystemFilter != "全部星系" && !_locationCatalog.Any(entry => Matches(entry, includeSystem: false))) _locationSystemFilter = "全部星系";
                if (_locationTypeFilter != "全部类型" && !_locationCatalog.Any(entry => Matches(entry, includeType: false))) _locationTypeFilter = "全部类型";
                if (_locationPlanetFilter != "全部地点" && !_locationCatalog.Any(entry => Matches(entry, includePlanet: false) && IsWithinPlanet(entry, _locationPlanetFilter))) _locationPlanetFilter = "全部地点";
            }

            var systemOptions = new[] { "全部星系" }.Concat(_locationCatalog.Where(entry => Matches(entry, includeSystem: false)).Select(entry => entry.System).Distinct(StringComparer.Ordinal)
                .OrderBy(value => value == "斯坦顿星系" ? 0 : 1).ThenBy(value => value, StringComparer.CurrentCulture)).ToArray();
            var typeOptions = new[] { "全部类型" }.Concat(_locationCatalog.Where(entry => Matches(entry, includeType: false)).Select(entry => entry.Type).Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.CurrentCulture)).ToArray();
            var planetOptions = new[] { "全部地点" }.Concat(planets.Where(planet => _locationCatalog.Any(entry => Matches(entry, includePlanet: false) && IsWithinPlanet(entry, planet.NameChinese)))
                .Select(planet => planet.NameChinese)).ToArray();
            var filters = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            void AddPicker(string selected, IEnumerable<string> options, Action<string> change, double width)
            {
                var picker = (FrameworkElement)ThemePicker(selected, options, value =>
                {
                    change(value);
                    if (libraryFiltersHost is not null) libraryFiltersHost.Content = BuildLibraryFilters();
                    RefreshLibraryRows();
                }, width);
                picker.Margin = new Thickness(0, 0, 8, 5);
                filters.Children.Add(picker);
            }
            AddPicker(_locationSystemFilter, systemOptions, value =>
            {
                _locationSystemFilter = value;
                if (value != "斯坦顿星系") _locationPlanetFilter = "全部地点";
            }, 174);
            AddPicker(_locationTypeFilter, typeOptions, value => _locationTypeFilter = value, 142);
            AddPicker(_locationPlanetFilter, planetOptions, value =>
            {
                _locationPlanetFilter = value;
                if (value != "全部地点") _locationSystemFilter = "斯坦顿星系";
            }, 144);
            filters.Children.Add(BuildLocationViewSwitcher(ChangeLocationViewMode));
            return filters;
        }
        void RefreshLibraryRows()
        {
            rows.Children.Clear();
            var query = _locationLibrarySearch.Trim();
            var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var filtered = _locationCatalog.Where(entry =>
                (_locationSystemFilter == "全部星系" || entry.System == _locationSystemFilter) &&
                (_locationTypeFilter == "全部类型" || entry.Type == _locationTypeFilter) &&
                (_locationPlanetFilter == "全部地点" || IsInSelectedStantonPlanet(entry)) &&
                terms.All(term => string.Join(" ", entry.NameChinese, entry.NameEnglish, entry.System, entry.Type, entry.Region).Contains(term, StringComparison.CurrentCultureIgnoreCase)))
                .ToArray();
            if (librarySummary is not null) librarySummary.Text = $"显示 {filtered.Length:00} / {_locationCatalog.Count:00} 个地点";
            if (filtered.Length == 0)
            {
                rows.Children.Add(Card(Text("没有匹配地点，请调整搜索或筛选条件。", 13, Secondary), new Thickness(0, 0, 0, 8)));
                return;
            }
            foreach (var entry in filtered) rows.Children.Add(LocationCatalogCard(entry, RefreshLibraryRows));
            FitLocationCards();
        }
        bool IsInSelectedStantonPlanet(LocationCatalogEntry entry)
        {
            var planet = _locationCatalog.FirstOrDefault(item => item.System == "斯坦顿星系" && item.Type == "行星" && item.NameChinese == _locationPlanetFilter);
            return planet is not null && (entry.NameChinese == planet.NameChinese || entry.NameEnglish == planet.NameEnglish ||
                entry.Region == planet.NameChinese || entry.Region == planet.NameEnglish || entry.Region == planet.NameChinese + "轨道");
        }
        void Reorder()
        {
            var ordered = _locations.Ordered();
            for (var index = 0; index < ordered.Count; index++)
            {
                var desired = cards[ordered[index].Id];
                var current = rows.Children.IndexOf(desired);
                if (current != index)
                {
                    rows.Children.RemoveAt(current);
                    rows.Children.Insert(index, desired);
                }
            }
            SetToolbar(BuildPersonalToolbar);
        }
        UIElement BuildPersonalToolbar()
        {
            var toolbar = new Grid { Margin = new Thickness(0, 0, 0, 0) };
            toolbar.ColumnDefinitions.Add(new ColumnDefinition()); toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var personalSummary = Text($"地点 {_locations.Entries.Count:00}  ·  已停放舰船 {_locations.Entries.Sum(_locations.ShipCount):00} 艘", 12, Secondary);
            personalSummary.VerticalAlignment = VerticalAlignment.Center; toolbar.Children.Add(personalSummary);
            var sortHost = new ContentControl { Content = SortPicker(), HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(sortHost, 1); toolbar.Children.Add(sortHost);
            var viewSwitcher = BuildLocationViewSwitcher(ChangeLocationViewMode);
            Grid.SetColumn(viewSwitcher, 2); toolbar.Children.Add(viewSwitcher);
            return toolbar;
        }
        void Rebuild()
        {
            UpdateLocationModeButtons();
            if (rows is WrapPanel != (_locationViewMode == "卡片"))
            {
                rows = CreateLocationRowsPanel();
                scroll.Content = rows;
                rows.SizeChanged += (_, _) => FitLocationCards();
            }
            if (_locationLibraryMode) SetToolbar(LibraryToolbar); else SetToolbar(BuildPersonalToolbar);
            rows.Children.Clear();
            cards.Clear();
            _locationDragCards.Clear();
            if (_locationLibraryMode) { RefreshLibraryRows(); return; }
            if (_locations.Entries.Count == 0) { rows.Children.Add(Card(Text("还没有常用地点。可在“浏览全地点”中加入，或在舰船状态中设置停放地点。", 13, Secondary), new Thickness(0, 0, 0, 8))); return; }
            foreach (var entry in _locations.Ordered())
            {
                var card = LocationCard(entry, Rebuild, page);
                cards.Add(entry.Id, card);
                rows.Children.Add(card);
            }
            FitLocationCards();
        }
    }
    private Panel CreateLocationRowsPanel() => _locationViewMode == "列表"
        ? new StackPanel()
        : new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Stretch };
    private FrameworkElement BuildLocationViewSwitcher(Action<string> changed)
    {
        const double segmentWidth = 34;
        var selectedIndex = _locationViewMode == "列表" ? 1 : 0;
        var fromIndex = (_locationViewTransitionFrom ?? _locationViewMode) == "列表" ? 1 : 0;
        var indicatorTransform = new TranslateTransform(fromIndex * segmentWidth, 0);
        var indicator = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(2, 0, 0, 0),
            Background = NavigationHoverBrush(), BorderBrush = Line, BorderThickness = new Thickness(.7),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = indicatorTransform, IsHitTestVisible = false
        };
        var segments = new Grid { Width = segmentWidth * 2, Height = 34, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(segmentWidth) });
        segments.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(segmentWidth) });
        segments.Children.Add(indicator);
        foreach (var (mode, glyph, tip, index) in new[]
        {
            ("卡片", "M1,1 L7,1 L7,7 L1,7 Z M10,1 L16,1 L16,7 L10,7 Z M1,10 L7,10 L7,16 L1,16 Z M10,10 L16,10 L16,16 L10,16 Z", "卡片展示", 0),
            ("列表", "M1,3 L3,3 M6,3 L16,3 M1,8.5 L3,8.5 M6,8.5 L16,8.5 M1,14 L3,14 M6,14 L16,14", "列表展示", 1)
        })
        {
            var isSelected = selectedIndex == index;
            var button = new Button
            {
                ToolTip = tip, Style = (Style)FindResource("FleetViewModeButtonStyle"), Width = segmentWidth, Height = 34,
                Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Foreground = isSelected ? Accent : Secondary, Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0), Cursor = Cursors.Hand, Focusable = false, IsTabStop = false
            };
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(glyph), Width = 15, Height = 15, Stretch = Stretch.Uniform,
                StrokeThickness = 1.45, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new Binding(nameof(Control.Foreground)) { Source = button });
            button.Content = icon;
            System.Windows.Automation.AutomationProperties.SetName(button, tip);
            AddFleetHoverScale(button, 1.02, .99);
            button.MouseEnter += (_, _) => button.Foreground = Accent;
            button.MouseLeave += (_, _) => button.Foreground = isSelected ? Accent : Secondary;
            button.Click += (_, _) => changed(mode);
            Grid.SetColumn(button, index); segments.Children.Add(button);
        }
        var switcher = new Border
        {
            Width = 76, Height = 40, Padding = new Thickness(3), Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center, CornerRadius = new CornerRadius(20), Background = Panel,
            BorderBrush = Line, BorderThickness = new Thickness(1), ClipToBounds = true,
            Child = segments, ToolTip = "切换地点展示方式"
        };
        if (fromIndex != selectedIndex)
        {
            switcher.Loaded += (_, _) =>
            {
                var slide = new DoubleAnimation(fromIndex * segmentWidth, selectedIndex * segmentWidth, TimeSpan.FromMilliseconds(210))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                indicatorTransform.BeginAnimation(TranslateTransform.XProperty, slide, HandoffBehavior.SnapshotAndReplace);
            };
        }
        return switcher;
    }
    private UIElement LocationCard(LocationEntry entry, Action refresh, Grid dragPage)
    {
        var body = new StackPanel(); var line = new Grid();
        var cardMode = _locationViewMode == "卡片";
        if (!cardMode) for (var rowIndex = 0; rowIndex < 4; rowIndex++) line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var canDrag = !entry.IsFixed && !entry.IsTop;
        var drag = Text("⠿", 21, canDrag ? Secondary : Muted);
        drag.VerticalAlignment = VerticalAlignment.Center; drag.HorizontalAlignment = HorizontalAlignment.Center; drag.Cursor = canDrag ? Cursors.SizeAll : Cursors.Arrow;
        drag.ToolTip = entry.IsFixed ? "已固定位置，不能拖动" : entry.IsTop ? "已置顶，不能拖动" : "拖动即可手动排序；拖动后自动切换为手动排序";
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(cardMode ? 1 : 1.35, GridUnitType.Star), MinWidth = 150 });
        if (cardMode) line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        else
        {
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star), MinWidth = 145 });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star), MinWidth = 150 });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        Grid.SetColumn(drag, 0); line.Children.Add(drag);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(Text(entry.DisplayName, 18, Primary, true));
        if (!string.IsNullOrWhiteSpace(entry.EnglishName) && entry.EnglishName != entry.DisplayName) names.Children.Add(Text(entry.EnglishName, 12, Secondary));
        var catalogEntry = _locationCatalog.FirstOrDefault(location => entry.Matches(location.NameChinese) || entry.Matches(location.NameEnglish));
        if (catalogEntry is null) names.Children.Add(Text("未收录于内置地点目录", 10, Muted));
        Grid.SetColumn(names, 1); line.Children.Add(names);
        var last = _locations.LastUsed(entry); var recent = _locations.RecentCount(entry);
        var occupancy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        occupancy.Children.Add(Text($"停放 {_locations.ShipCount(entry)} 艘", 14, Primary, true));
        occupancy.Children.Add(Text($"累计使用 {entry.UsageHistory.Count} 次  ·  近30天 {recent} 次", 11, Secondary));
        occupancy.Children.Add(Text("最近 " + (last?.ToString("yyyy-MM-dd HH:mm") ?? "尚未使用"), 11, Muted));
        occupancy.ToolTip = "使用次数在舰船首次设置地点或移动到该地点时增加；修改备注和地点名称不会增加次数。";
        TextBlock? noteText = null;
        if (cardMode)
        {
            var count = Text($"{_locations.ShipCount(entry)} 艘", 15, Primary, true); count.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(count, 2); line.Children.Add(count);
            body.Children.Add(line);
            var facts = new WrapPanel { Margin = new Thickness(30, 7, 0, 0) };
            if (catalogEntry is not null) facts.Children.Add(LocationCatalogTags(catalogEntry));
            facts.Children.Add(Text($"累计 {entry.UsageHistory.Count} 次", 10, Secondary));
            facts.Children.Add(Text($"30天 {recent} 次", 10, Secondary));
            facts.Children.Add(Text("最近 " + (last?.ToString("MM-dd") ?? "尚未使用"), 10, Muted));
            body.Children.Add(facts);
            if (!string.IsNullOrWhiteSpace(entry.Notes))
            {
                var note = Text(entry.Notes, 11, Muted); note.MaxHeight = 34; note.TextTrimming = TextTrimming.CharacterEllipsis; note.Margin = new Thickness(30, 2, 0, 0);
                body.Children.Add(note);
            }
        }
        else
        {
            Grid.SetColumn(occupancy, 2); line.Children.Add(occupancy);
            if (!string.IsNullOrWhiteSpace(entry.Notes))
            {
                noteText = Text(entry.Notes, 11, Muted); noteText.MaxWidth = 240; noteText.Margin = new Thickness(10, 0, 12, 0);
                noteText.HorizontalAlignment = HorizontalAlignment.Right; noteText.VerticalAlignment = VerticalAlignment.Center; noteText.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(noteText, 3); line.Children.Add(noteText);
            }
            body.Children.Add(line);
        }
        Panel actions = cardMode
            ? new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }
            : new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        actions.Children.Add(LocationIconButton("M5,2 L11,2 L10,7 L13,10 L3,10 L6,7 Z M8,10 L8,15", entry.IsFixed ? "解除固定" : "钉住当前位置", entry.IsFixed,
            async () => { if (await ChangeLocationsAsync(() => _locations.ToggleFixed(entry))) refresh(); }));
        var top = LocationIconButton("M8,14 L8,4 M3,9 L8,4 L13,9 M3,1 L13,1", entry.IsTop ? "取消置顶" : "置顶", entry.IsTop,
            async () => { if (await ChangeLocationsAsync(() => _locations.ToggleTop(entry))) refresh(); });
        top.IsEnabled = !entry.IsFixed; if (entry.IsFixed) top.ToolTip = "先解除固定，再修改置顶状态";
        actions.Children.Add(top);
        actions.Children.Add(LocationIconButton("M2,3 L14,3 M4,3 L4,12 M12,3 L12,12 M4,7 L12,7 M5,12 L11,12 M6,12 L6,14 M10,12 L10,14", "编辑备注", false,
            () => EditLocationNotes(entry, refresh)));
        var englishLocationName = !string.IsNullOrWhiteSpace(entry.EnglishName) ? entry.EnglishName : catalogEntry?.NameEnglish ?? "";
        var copyColor = Brush(ThemeColor("#79C7D0", "#286F7B", "#286F7B", "#555A60", "#F36A70"));
        var copySurface = Brush(ThemeColor("#214A55", "#E1F0F2", "#E1F0F2", "#E4E5E7", "#292A2D"));
        var copyHoverSurface = Brush(ThemeColor("#2A606B", "#D2E9EC", "#D2E9EC", "#DCDDDF", "#35363A"));
        var copyPressedSurface = Brush(ThemeColor("#193E49", "#C4E1E5", "#C4E1E5", "#CDCFD1", "#1D1E21"));
        var copy = Action("", () => Clipboard.SetText(englishLocationName));
        copy.Width = 112; copy.MinWidth = 104; copy.Height = 30; copy.Padding = new Thickness(9, 3, 9, 3);
        copy.Margin = new Thickness(0, 2, 8, 2); copy.Background = copySurface; copy.Foreground = copyColor;
        copy.BorderBrush = Brush(ThemeColor("#427F89", "#A9CDD2", "#A9CDD2", "#B9BCBF", "#4C4E53")); copy.BorderThickness = new Thickness(1);
        copy.VerticalAlignment = VerticalAlignment.Center; copy.IsEnabled = !string.IsNullOrWhiteSpace(englishLocationName);
        copy.ToolTip = copy.IsEnabled ? "复制英文地点名，可直接粘贴到游戏的地点搜索框" : "此地点没有英文名称，无法复制";
        var copyContent = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        copyContent.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M6,2 H13 V11 H6 Z M3,5 H2 V14 H10 V12"), Stroke = copyColor, StrokeThickness = 1.35,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Width = 13, Height = 13, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 5, 0), IsHitTestVisible = false
        });
        copyContent.Children.Add(new CrispTextBlock { Text = "复制英文名", Foreground = copyColor, FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        copy.Content = copyContent;
        System.Windows.Automation.AutomationProperties.SetName(copy, "复制英文地点名 " + englishLocationName);
        copy.Click += (_, _) => copy.ToolTip = "已复制，可粘贴到游戏的地点搜索框";
        copy.MouseEnter += (_, _) => { if (copy.IsEnabled) copy.Background = copyHoverSurface; };
        copy.MouseLeave += (_, _) =>
        {
            copy.Background = copySurface;
            copy.ToolTip = copy.IsEnabled ? "复制英文地点名，可直接粘贴到游戏的地点搜索框" : "此地点没有英文名称，无法复制";
        };
        copy.PreviewMouseLeftButtonDown += (_, _) => { if (copy.IsEnabled) copy.Background = copyPressedSurface; };
        copy.PreviewMouseLeftButtonUp += (_, _) => { if (copy.IsEnabled) copy.Background = copy.IsMouseOver ? copyHoverSurface : copySurface; };
        actions.Children.Add(copy);
        actions.Children.Add(Action("移出常用", async () =>
        {
            var count = _locations.ShipCount(entry);
            var message = $"将“{entry.DisplayName} / {entry.EnglishName}”移出常用地点？" + (count > 0 ? $"\n当前有 {count} 艘舰船停放在这里，移出后会清空这些舰船的停放地点；舰船记录会保留。" : "");
            if (MessageBox.Show(this, message, "移出常用地点", MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes &&
                await ChangeLocationsAsync(() => _locations.Delete(entry))) refresh();
        }));
        if (cardMode)
        {
            actions.HorizontalAlignment = HorizontalAlignment.Right; actions.Margin = new Thickness(30, 7, 0, 0);
            body.Children.Add(actions);
        }
        else
        {
            Grid.SetColumn(actions, 4); line.Children.Add(actions);
            line.SizeChanged += (_, e) =>
            {
                var narrow = e.NewSize.Width < 780;
                Grid.SetRow(names, 0); Grid.SetRow(occupancy, narrow ? 1 : 0); Grid.SetRow(actions, narrow ? 3 : 0);
                Grid.SetColumn(names, 1); Grid.SetColumnSpan(names, narrow ? 4 : 1);
                Grid.SetColumn(occupancy, narrow ? 1 : 2); Grid.SetColumnSpan(occupancy, narrow ? 4 : 1);
                Grid.SetColumn(actions, narrow ? 1 : 4); Grid.SetColumnSpan(actions, narrow ? 4 : 1);
                actions.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                actions.Margin = narrow ? new Thickness(0, 5, 0, 0) : new Thickness(8, 0, 0, 0);
                if (noteText is not null)
                {
                    Grid.SetRow(noteText, narrow ? 2 : 0); Grid.SetColumn(noteText, narrow ? 1 : 3); Grid.SetColumnSpan(noteText, narrow ? 4 : 1);
                    noteText.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                    noteText.TextAlignment = narrow ? TextAlignment.Left : TextAlignment.Right;
                }
            };
        }
        var parked = _vm.Ships.Where(s => entry.Matches(s.Location)).ToArray();
        if (parked.Length > 0)
        {
            var shipList = new StackPanel();
            foreach (var ship in parked)
            {
                var button = Action("", () => NavigateToLocationShip(ship));
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                button.Padding = new Thickness(9, 5, 9, 5);
                button.Margin = new Thickness(0, 0, 0, 5);
                var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var name = Text(ship.Name + " · " + (string.IsNullOrWhiteSpace(ship.ModelNameChinese) ? ship.Model : ship.ModelNameChinese), 12, Primary, true);
                name.TextWrapping = TextWrapping.NoWrap; identity.Children.Add(name);
                if (!string.IsNullOrWhiteSpace(ship.ModelNameEnglish))
                {
                    var english = Text(ship.ModelNameEnglish, 11, Secondary);
                    english.TextWrapping = TextWrapping.NoWrap; english.Margin = new Thickness(0, 2, 0, 0);
                    identity.Children.Add(english);
                }

                button.ToolTip = $"跳转到舰队并定位 #{ship.Number}";
                var details = new Grid();
                details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
                details.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                identity.Margin = new Thickness(0, 0, 12, 0);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                details.Children.Add(identity);
                var metrics = new ContentControl { IsHitTestVisible = false, Focusable = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                var stored = new ContentControl { IsHitTestVisible = false, Focusable = false, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
                void RefreshReadOnlyPills()
                {
                    var pills = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
                    foreach (var metric in new[] { ("实弹", FleetManagement.SupplyText(ship.Status.Ammunition)), ("导弹", FleetManagement.SupplyText(ship.Status.Missiles)), ("船体", FleetManagement.HullText(ship.Status)) })
                    {
                        var pill = FleetMetricPill(metric.Item1, metric.Item2, FleetMetricValueColor(metric.Item1, metric.Item2), true, animateValue: false);
                        pill.IsHitTestVisible = false; pill.ToolTip = null; pills.Children.Add(pill);
                    }
                    var availability = FleetStatusBadge(FleetAvailabilityText(ship.Status.Availability), FleetAvailabilityColor(ship.Status.Availability), out var statusLabel);
                    availability.Effect = null; availability.ToolTip = null; availability.Margin = new Thickness(0, 0, 4, 3);
                    availability.Height = 27; availability.Padding = new Thickness(9, 0, 10, 0);
                    statusLabel.FontSize = 12;
                    if (statusLabel.Parent is StackPanel statusRow)
                        foreach (var dot in statusRow.Children.OfType<System.Windows.Shapes.Ellipse>()) { dot.BeginAnimation(OpacityProperty, null); dot.Opacity = 1; }
                    pills.Children.Insert(0, availability);
                    pills.Children.Add(FleetDrivingDurationPill(ship, true, readOnly: true));
                    metrics.Content = pills;
                    var elapsed = ship.LocationConfirmedAt is { } since ? DateTimeOffset.UtcNow - since : (TimeSpan?)null;
                    var duration = elapsed is null ? "待记录" : elapsed.Value.TotalDays >= 1
                        ? $"{Math.Max(0, (int)elapsed.Value.TotalDays)}天 {Math.Max(0, elapsed.Value.Hours)}小时"
                        : FormatDrivingDuration(elapsed.Value < TimeSpan.Zero ? TimeSpan.Zero : elapsed.Value, true);
                    stored.Content = FleetDrivingDurationPill(ship, true, readOnly: true, titleOverride: "此地停放", valueOverride: duration);
                }
                RefreshReadOnlyPills();
                Grid.SetColumn(metrics, 1); details.Children.Add(metrics);
                Grid.SetColumn(stored, 2); details.Children.Add(stored);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Content = details;
                var entryRow = button;

                var durationTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                durationTimer.Tick += (_, _) => { if (entryRow.IsVisible) RefreshReadOnlyPills(); };
                entryRow.Loaded += (_, _) => { RefreshReadOnlyPills(); durationTimer.Start(); };
                entryRow.Unloaded += (_, _) => durationTimer.Stop();
                shipList.Children.Add(entryRow);
            }
            body.Children.Add(new Expander { Header = $"查看停放的 {parked.Length} 艘舰船", Foreground = Secondary, Content = shipList, Margin = new Thickness(28, 10, 0, 0) });
        }
        var card = Card(body, new Thickness(0, 0, cardMode ? 10 : 0, cardMode ? 10 : 8), elevated: false);
        if (card.Child is Grid layers && layers.Children.OfType<Border>().LastOrDefault() is { } face)
            face.Padding = cardMode ? new Thickness(14, 12, 12, 10) : new Thickness(12, 7, 10, 7);
        var marker = new Border { Height = 3, Margin = new Thickness(30, 0, 18, 0), Background = Accent, CornerRadius = new CornerRadius(2), Opacity = 0, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
        var shell = new Grid(); shell.Children.Add(card); shell.Children.Add(marker);
        _locationDragCards.Add((entry, card, marker));
        Point? start = null;
        drag.PreviewMouseLeftButtonDown += (_, e) => { if (canDrag) { start = e.GetPosition(dragPage); drag.CaptureMouse(); e.Handled = true; } };
        drag.PreviewMouseLeftButtonUp += (_, e) => { if (_locationDragging is null) { start = null; drag.ReleaseMouseCapture(); } e.Handled = true; };
        drag.PreviewMouseMove += (_, e) =>
        {
            if (!canDrag || start is null || e.LeftButton != MouseButtonState.Pressed) return;
            var point = e.GetPosition(dragPage);
            if (Math.Abs(point.X - start.Value.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - start.Value.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            StartLocationDrag(entry, card, point, e.GetPosition(card)); start = null; e.Handled = true;
        };
        return shell;
    }
    private UIElement LocationCatalogCard(LocationCatalogEntry entry, Action refresh)
    {
        var favorite = _locations.Entries.Any(saved => saved.Matches(entry.NameChinese) || saved.Matches(entry.NameEnglish));
        var add = FleetButton(favorite ? "已在常用" : "加入常用", async () =>
        {
            if (favorite) return;
            if (await ChangeLocationsAsync(() => _locations.AddFromCatalog(entry))) refresh();
        });
        add.MinWidth = 96; add.Height = 31; add.VerticalAlignment = VerticalAlignment.Center; add.Margin = new Thickness(0, 0, 6, 0);
        add.IsEnabled = !favorite;
        if (favorite) add.ToolTip = "此地点已加入你的常用清单";
        var copyGeometry = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M6,2 H13 V11 H6 Z M3,5 H2 V14 H10 V12"),
            Stroke = Muted, StrokeThickness = 1.35, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Width = 15, Height = 15, Stretch = Stretch.Uniform, IsHitTestVisible = false
        };
        var copy = Action("", () => Clipboard.SetText(entry.NameEnglish));
        copy.Click += (_, _) => copy.ToolTip = "已复制英文地点名";
        copy.Content = copyGeometry; copy.Width = 30; copy.Height = 30; copy.MinWidth = 30;
        copy.Padding = new Thickness(0); copy.Margin = new Thickness(0); copy.Background = Brushes.Transparent;
        copy.BorderBrush = Brushes.Transparent; copy.Foreground = Muted; copy.Opacity = .72;
        copy.ToolTip = "复制英文地点名"; copy.VerticalAlignment = VerticalAlignment.Center;
        copy.MouseEnter += (_, _) => copy.Opacity = 1;
        copy.MouseLeave += (_, _) => { copy.Opacity = .72; copy.ToolTip = "复制英文地点名"; };

        UIElement content;
        if (_locationViewMode == "列表")
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star), MinWidth = 210 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MinWidth = 240 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
            details.Children.Add(Text(entry.NameChinese, 16, Primary, true));
            var english = Text(entry.NameEnglish, 11, Secondary); english.Opacity = .78; details.Children.Add(english);
            row.Children.Add(details);
            var tags = LocationCatalogTags(entry); tags.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(tags, 1); row.Children.Add(tags);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            actions.Children.Add(add); actions.Children.Add(copy); Grid.SetColumn(actions, 2); row.Children.Add(actions);
            content = row;
        }
        else
        {
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var name = Text(entry.NameChinese, 18, Primary, true); name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetRow(name, 0); body.Children.Add(name);
            var english = Text(entry.NameEnglish, 11, Secondary); english.Opacity = .78; english.TextWrapping = TextWrapping.NoWrap; english.TextTrimming = TextTrimming.CharacterEllipsis; english.Margin = new Thickness(0, 2, 0, 8);
            Grid.SetRow(english, 1); body.Children.Add(english);
            var tags = LocationCatalogTags(entry); Grid.SetRow(tags, 2); body.Children.Add(tags);
            var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
            var footerActions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            footerActions.Children.Add(add); footerActions.Children.Add(copy);
            DockPanel.SetDock(footerActions, Dock.Right); footer.Children.Add(footerActions);
            Grid.SetRow(footer, 3); body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); body.Children.Add(footer);
            content = body;
        }
        var card = Card(content, new Thickness(0, 0, _locationViewMode == "卡片" ? 10 : 0, _locationViewMode == "卡片" ? 10 : 6), elevated: false);
        if (card.Child is Grid layers && layers.Children.OfType<Border>().LastOrDefault() is { } face)
            face.Padding = _locationViewMode == "卡片" ? new Thickness(14, 12, 12, 10) : new Thickness(14, 6, 8, 6);
        return card;
    }
    private WrapPanel LocationCatalogTags(LocationCatalogEntry entry)
    {
        var tags = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var value in new[] { entry.System, entry.Type, entry.Region })
        {
            var label = Text(value, 10, Secondary); label.FontSize = 11; label.TextWrapping = TextWrapping.NoWrap;
            var tag = new Border
            {
                Child = label, Background = NavigationHoverBrush(), BorderBrush = Line, BorderThickness = new Thickness(.7),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 5, 5),
                VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true
            };
            tags.Children.Add(tag);
        }
        return tags;
    }
    private void StartLocationDrag(LocationEntry entry, Border card, Point pointer, Point pointerInCard)
    {
        if (_locationDragLayer is null || entry.IsFixed || entry.IsTop) return;
        _locationDragging = entry; _locationDragSource = card; _locationDragOffset = pointerInCard;
        var dpi = VisualTreeHelper.GetDpi(card);
        var snapshot = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(card.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(card.ActualHeight * dpi.DpiScaleY)),
            96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        snapshot.Render(card); snapshot.Freeze();
        card.Opacity = .62;
        _locationDragGhost = new Border
        {
            Width = card.ActualWidth, Height = card.ActualHeight, CornerRadius = new CornerRadius(15),
            Background = new ImageBrush(snapshot) { Stretch = Stretch.Fill },
            BorderBrush = Accent, BorderThickness = new Thickness(1.5), Opacity = .97,
            IsHitTestVisible = false, UseLayoutRounding = true, SnapsToDevicePixels = true
        };
        _locationDragLayer.Children.Add(_locationDragGhost);
        SetLocationDragGhostPosition(pointer);
        Mouse.Capture(_locationDragLayer, CaptureMode.SubTree);
        UpdateLocationDrop(pointer);
    }
    private void LocationDragMouseMove(object sender, MouseEventArgs e)
    {
        if (_locationDragging is null || _locationDragLayer is null || _locationDragGhost is null || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition((IInputElement)sender);
        SetLocationDragGhostPosition(point);
        UpdateLocationDrop(point);
    }
    private void SetLocationDragGhostPosition(Point pointer)
    {
        if (_locationDragGhost is null || _locationDragLayer is null) return;
        var dpi = VisualTreeHelper.GetDpi(_locationDragLayer);
        var left = pointer.X - _locationDragOffset.X; var top = pointer.Y - _locationDragOffset.Y;
        Canvas.SetLeft(_locationDragGhost, Math.Round(left * dpi.DpiScaleX) / dpi.DpiScaleX);
        Canvas.SetTop(_locationDragGhost, Math.Round(top * dpi.DpiScaleY) / dpi.DpiScaleY);
    }
    private void UpdateLocationDrop(Point point)
    {
        if (_locationDragLayer?.Parent is not Grid page || _locationDragging is null) return;
        (LocationEntry Entry, Border Card, Border Marker)? nearest = null;
        var bestDistance = double.PositiveInfinity;
        var after = false;
        foreach (var candidate in _locationDragCards)
        {
            if (candidate.Entry.Id == _locationDragging.Id || candidate.Entry.IsFixed || candidate.Entry.IsTop ||
                !page.IsAncestorOf(candidate.Card)) continue;
            Rect bounds;
            try { bounds = candidate.Card.TransformToAncestor(page).TransformBounds(new Rect(candidate.Card.RenderSize)); }
            catch (InvalidOperationException) { continue; } // A page can detach when mouse capture changes.
            var centerX = bounds.Left + bounds.Width / 2;
            var centerY = bounds.Top + bounds.Height / 2;
            var dx = (point.X - centerX) / Math.Max(1, bounds.Width);
            var dy = (point.Y - centerY) / Math.Max(1, bounds.Height);
            var distance = dx * dx + dy * dy;
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            nearest = candidate;
            after = Math.Abs(dx) > Math.Abs(dy) ? point.X >= centerX : point.Y >= centerY;
        }
        SetLocationDropMarker(nearest, after);
    }
    private void SetLocationDropMarker((LocationEntry Entry, Border Card, Border Marker)? target, bool after)
    {
        if (_locationDropTarget is not null && target is not null && ReferenceEquals(_locationDropTarget, target.Value.Card) && _locationDropAfter == after) return;
        if (_locationDropTarget is not null && _locationDropMarker is not null)
        {
            _locationDropTarget.BorderBrush = Line;
            _locationDropMarker.BeginAnimation(OpacityProperty, null); _locationDropMarker.Opacity = 0;
            _locationDropMarker.VerticalAlignment = VerticalAlignment.Top;
        }
        _locationDropTarget = target?.Card; _locationDropMarker = target?.Marker; _locationDropAfter = after;
        if (target is null) return;
        target.Value.Card.BorderBrush = Accent;
        target.Value.Marker.VerticalAlignment = after ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        target.Value.Marker.BeginAnimation(OpacityProperty, null); target.Value.Marker.Opacity = 1;
    }
    private async void LocationDragMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_locationDragging is null) return;
        var source = _locationDragging; var target = _locationDragCards.FirstOrDefault(c => ReferenceEquals(c.Card, _locationDropTarget));
        LocationEntry? targetEntry = target.Entry; var after = _locationDropAfter;
        FinishLocationDrag();
        if (targetEntry is not null && await ChangeLocationsAsync(() => _locations.Move(source.Id, targetEntry.Id, after))) _reorderLocationsView?.Invoke();
        e.Handled = true;
    }
    private void FinishLocationDrag()
    {
        var source = _locationDragSource;
        var layer = _locationDragLayer;
        _locationDragging = null; _locationDragSource = null; _locationDragGhost = null;
        SetLocationDropMarker(null, false);
        if (source is not null) source.Opacity = 1;
        layer?.Children.Clear();
        // Clear state first: releasing capture can synchronously reenter drag cleanup.
        if (layer is not null && Mouse.Captured == layer) Mouse.Capture(null);
    }
    private Button LocationIconButton(string geometry, string tooltip, bool selected, Action clicked)
    {
        var button = Action("", clicked); button.Width = 34; button.Height = 34; button.Padding = new Thickness(8);
        button.ToolTip = tooltip; System.Windows.Automation.AutomationProperties.SetName(button, tooltip);
        button.Background = selected ? Accent : Panel;
        button.Content = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Stroke = selected ? SelectedStyleText() : Secondary, StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform, Width = 16, Height = 16 };
        return button;
    }
    private async Task<bool> ChangeLocationsAsync(Action mutation)
    {
        if (_locationMutationBusy) return false;
        _locationMutationBusy = true;
        try
        {
            mutation(); _locations.SynchronizeShips(); _vm.NotifyChanged();
            await _vm.SaveAsync(); await _locations.SaveAsync(); return true;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "地点未能保存", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        finally { _locationMutationBusy = false; }
    }

    private async Task<bool> ChangeLocationSortAsync(string mode, Action reordered)
    {
        if (_locationMutationBusy) return false;
        _locationMutationBusy = true;
        try
        {
            _locations.SetSort(mode);
            reordered();
            // Sorting only changes the saved location view preference. Avoid synchronizing
            // every ship and rewriting fleet.json for an operation that does not edit ships.
            await _locations.SaveAsync();
            return true;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "地点排序未能保存", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        finally { _locationMutationBusy = false; }
    }
    private void EditLocationNotes(LocationEntry entry, Action refresh)
    {
        if (_locationEditorOverlay is not null) return;
        var catalog = _locationCatalog.FirstOrDefault(location => entry.Matches(location.NameChinese) || entry.Matches(location.NameEnglish));
        var form = new StackPanel(); form.Children.Add(Text("地点备注", 24, Primary, true));
        form.Children.Add(Text($"{entry.DisplayName}  ·  {entry.EnglishName}", 13, Secondary));
        if (catalog is not null) form.Children.Add(Text($"{catalog.System}  ·  {catalog.Type}  ·  {catalog.Region}", 11, Muted));
        form.Children.Add(Text("个人备注", 12, Secondary));
        var notes = new TextBox
        {
            Text = entry.Notes, Height = 86, Margin = new Thickness(0, 6, 0, 15), Style = (Style)FindResource("RoundedTextBoxStyle"),
            Foreground = Primary, Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1),
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        System.Windows.Automation.AutomationProperties.SetName(notes, "个人备注"); form.Children.Add(notes);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        void CloseEditor() { if (_locationEditorOverlay is not null) Root.Children.Remove(_locationEditorOverlay); _locationEditorOverlay = null; }
        buttons.Children.Add(Action("取消", CloseEditor));
        var save = Action("保存备注", async () =>
        {
            if (await ChangeLocationsAsync(() => _locations.UpdateNotes(entry, notes.Text))) { CloseEditor(); refresh(); }
        });
        save.IsDefault = true; buttons.Children.Add(save); form.Children.Add(buttons);
        var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(190, 3, 9, 16)) };
        shade.Children.Add(new Border { Width = 520, MaxHeight = Math.Max(420, ActualHeight - 70), Padding = new Thickness(28), CornerRadius = new CornerRadius(22), Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
        _locationEditorOverlay = new Border { Child = shade }; System.Windows.Controls.Panel.SetZIndex(_locationEditorOverlay, 1001); Root.Children.Add(_locationEditorOverlay);
        _locationEditorOverlay.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseEditor(); e.Handled = true; } };
        notes.Focus();
    }
}



