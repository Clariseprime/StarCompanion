using System.IO;
using System.Media;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Games.Minesweeper;

internal sealed class MinesweeperView : UserControl, IDisposable
{
    private sealed record DifficultyOption(string Name, string Detail);
    private sealed record AchievementDefinition(string Id, string Name, string Detail, Func<GameStatistics, bool> IsUnlocked);
    private sealed class GameStatistics
    {
        public int GamesPlayed { get; set; }
        public int Wins { get; set; }
        public int Losses { get; set; }
        public long TotalSeconds { get; set; }
        public Dictionary<string, int> BestWinSeconds { get; set; } = new(StringComparer.Ordinal);
        public int NoAssistWins { get; set; }
        public int CurrentWinStreak { get; set; }
        public int LongestWinStreak { get; set; }
        public HashSet<string> UnlockedAchievements { get; set; } = new(StringComparer.Ordinal);
    }
    private sealed class SavedState
    {
        public int SchemaVersion { get; set; } = 1;
        public string Difficulty { get; set; } = "beginner";
        public int Rows { get; set; } = 9;
        public int Columns { get; set; } = 9;
        public int Mines { get; set; } = 10;
        public bool Sound { get; set; } = true;
        public int CheatPoints { get; set; }
        public bool PendingCheat { get; set; }
        public bool TaskRunCheated { get; set; }
        public bool TaskAttemptStarted { get; set; }
        public string? TaskDifficulty { get; set; }
        public int TaskReward { get; set; }
        public string? TaskStatus { get; set; }
        public GameStatistics Statistics { get; set; } = new();
    }

    private static readonly (string Id, string Name, int Rows, int Columns, int Mines, int Reward, int Weight)[] Presets =
    [
        ("beginner", "初级", 9, 9, 10, 1, 6),
        ("intermediate", "中级", 16, 16, 40, 2, 3),
        ("expert", "高级", 16, 30, 99, 4, 1),
        ("custom", "自定义", 9, 9, 10, 0, 0)
    ];
    private static readonly AchievementDefinition[] Achievements =
    [
        new("first-game", "初试身手", "完成第一局扫雷。", s => s.GamesPlayed >= 1),
        new("clear-beginner", "初级通关", "赢下一局初级难度。", s => s.BestWinSeconds.ContainsKey("beginner")),
        new("clear-intermediate", "中级通关", "赢下一局中级难度。", s => s.BestWinSeconds.ContainsKey("intermediate")),
        new("clear-expert", "高级通关", "赢下一局高级难度。", s => s.BestWinSeconds.ContainsKey("expert")),
        new("no-assist", "独立排雷", "不使用外挂或教学，赢下一局预设难度。", s => s.NoAssistWins >= 1),
        new("speed-beginner", "初级疾行", "60 秒内赢下初级难度。", s => HasBestWithin(s, "beginner", 60)),
        new("speed-intermediate", "中级疾行", "180 秒内赢下中级难度。", s => HasBestWithin(s, "intermediate", 180)),
        new("speed-expert", "高级疾行", "300 秒内赢下高级难度。", s => HasBestWithin(s, "expert", 300)),
        new("three-win-streak", "连胜新星", "连续赢下 3 局。", s => s.LongestWinStreak >= 3),
        new("hundred-games", "百局老兵", "完成 100 局扫雷。", s => s.GamesPlayed >= 100)
    ];
    private static readonly ControlTemplate BoardCellTemplate = CreateBoardCellTemplate();
    private readonly string _settingsPath;
    private Brush _background, _surface, _line, _accent, _text, _secondary, _muted;
    private readonly FontFamily _font;
    private readonly Action _back;
    private readonly MinesweeperEngine _engine = new();
    private SavedState _saved;
    private readonly Grid _root = new();
    private readonly Grid _gameArea = new();
    private readonly Grid _board = new();
    private readonly Grid _boardHost = new();
    private readonly Border _boardFrame = new();
    private readonly Border _readoutCard = new();
    private readonly Border _teachCard = new();
    private readonly ScrollViewer _teachScroll = new();
    private readonly StackPanel _teachPanel = new() { Orientation = Orientation.Vertical };
    private readonly TextBlock _teachText;
    private readonly TextBlock _message;
    private readonly TextBlock _mineCount;
    private readonly TextBlock _timerText;
    private readonly TextBlock _pointsText;
    private readonly Button _soundButton;
    private readonly Button _cheatButton;
    private readonly Button _teachButton;
    private readonly ComboBox _difficulty = new();
    private readonly StackPanel _customPanel = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _rowsBox = new() { Width = 46, Margin = new Thickness(4, 0, 8, 0), Text = "9" };
    private readonly TextBox _columnsBox = new() { Width = 46, Margin = new Thickness(4, 0, 8, 0), Text = "9" };
    private readonly TextBox _minesBox = new() { Width = 46, Margin = new Thickness(4, 0, 8, 0), Text = "10" };
    private readonly List<Button> _cells = [];
    private readonly Dictionary<int, Border> _cellBorders = [];
    private readonly Dictionary<int, (TextBlock Label, FrameworkElement Mine, FrameworkElement Flag, TextBlock Probability)> _cellVisuals = [];
    private readonly List<(TextBlock Title, TextBlock Detail)> _difficultyLabels = [];
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _touchHold = new() { Interval = TimeSpan.FromMilliseconds(520) };
    private readonly DispatcherTimer _teachHideTimer = new() { Interval = TimeSpan.FromMilliseconds(380) };
    private readonly List<MemoryStream> _soundStreams = [];
    private SoundPlayer? _soundPlayer;
    private CancellationTokenSource? _lossSequence;
    private HashSet<int> _lossVisibleMines = [];
    private TeachingEstimate? _teachingEstimate;
    private int _newGameVersion;
    private MineGameView _state;
    private DateTimeOffset? _started;
    private string _difficultyId = "beginner";
    private bool _soundEnabled;
    private bool _gameUsedAssistance;
    private List<string> _newlyUnlockedAchievements = [];
    private bool _cheatArmed, _cheatConfirmed, _teachingArmed, _teachingLocked, _taskRunCheated, _taskAttemptStarted, _disposed;
    private bool _teachingExplanationPinned;
    private int? _hoverIndex, _lastTeachHover, _hintIndex;
    private int? _teachingExplanationIndex;
    private int? _teachSourceIndex;
    private HashSet<int> _hoverCandidates = [], _lockedIndices = [];
    private Dictionary<int, double> _probabilities = [];
    private Button? _touchButton;
    private bool _suppressTouchClick;
    private Border? _modal;

    public MinesweeperView(string settingsDirectory, Action back, Brush background, Brush surface, Brush line,
        Brush accent, Brush text, Brush secondary, Brush muted, FontFamily font)
    {
        _settingsPath = Path.Combine(settingsDirectory, "minesweeper-settings.json");
        _back = back;
        _background = background; _surface = surface; _line = line; _accent = accent; _text = text; _secondary = secondary; _muted = muted; _font = font;
        _saved = LoadSettings();
        _difficultyId = Presets.Any(p => p.Id == _saved.Difficulty) ? _saved.Difficulty : "beginner";
        _rowsBox.Text = Math.Clamp(_saved.Rows, 5, 30).ToString(); _columnsBox.Text = Math.Clamp(_saved.Columns, 5, 40).ToString(); _minesBox.Text = Math.Max(1, _saved.Mines).ToString();
        _soundEnabled = _saved.Sound;
        _saved.CheatPoints = Math.Clamp(_saved.CheatPoints, 0, 1_000_000) + (_saved.PendingCheat ? 1 : 0);
        _saved.PendingCheat = false;
        _taskRunCheated = _saved.TaskRunCheated; _taskAttemptStarted = _saved.TaskAttemptStarted;
        if (!ValidTask()) { _saved.TaskDifficulty = null; _saved.TaskStatus = null; _taskRunCheated = _taskAttemptStarted = false; }
        _state = _engine.Reset(Config().Rows, Config().Columns, Config().Mines);
        _teachText = TextBlock("教学模式：移动到目标格后按中键锁定计算概率。", 11, _secondary);
        _message = TextBlock("点选任意方格开始。首次点选周围安全。", 12, _secondary);
        _mineCount = TextBlock("010", 22, _text, true); _timerText = TextBlock("000", 22, _text, true); _pointsText = TextBlock("外挂点数 0", 12, _secondary);
        _soundButton = Button("音效：开", ToggleSound); _cheatButton = Button("外挂", ToggleCheat); _teachButton = Button("开启教学", ToggleTeaching);
        _soundButton.Content = _soundEnabled ? "音效：开" : "音效：关";
        _timer.Tick += (_, _) => UpdateTimer();
        _touchHold.Tick += TouchHoldTick;
        _teachHideTimer.Tick += (_, _) => { _teachHideTimer.Stop(); if (_teachingLocked && !_teachingExplanationPinned) { _teachingExplanationIndex = null; _teachSourceIndex = null; ShowTeachingGuide(); UpdateCells(); } };
        BuildPage();
        _state = _engine.Reset(Config().Rows, Config().Columns, Config().Mines);
        RenderBoard(); UpdateHeader(); UpdatePoints();
        Loaded += (_, _) =>
        {
            FitBoard();
            if (_state.Phase == MinePhase.Playing) _timer.Start();
            else if (_state.Phase == MinePhase.Lost && _modal is null) { _lossVisibleMines = _engine.Cells.Where(c => c.Mine).Select(c => c.Index).ToHashSet(); UpdateCells(); ShowEndOverlay(false); }
            else if (_state.Phase == MinePhase.Won && _modal is null) ShowEndOverlay(true);
        };
        Unloaded += (_, _) => { _timer.Stop(); _touchHold.Stop(); _teachHideTimer.Stop(); _lossSequence?.Cancel(); };
        SizeChanged += (_, _) => FitBoard();
        Persist();
    }

    private SavedState LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return new();
            var saved = JsonSerializer.Deserialize<SavedState>(UserDataProtection.ReadAllText(_settingsPath));
            if (saved is null || saved.SchemaVersion != 1) return new();
            saved.Rows = Math.Clamp(saved.Rows, 5, 30); saved.Columns = Math.Clamp(saved.Columns, 5, 40);
            saved.Mines = Math.Clamp(saved.Mines, 1, Math.Max(1, saved.Rows * saved.Columns - 9));
            saved.CheatPoints = Math.Max(0, saved.CheatPoints);
            saved.Statistics ??= new();
            saved.Statistics.GamesPlayed = Math.Max(0, saved.Statistics.GamesPlayed);
            saved.Statistics.Wins = Math.Clamp(saved.Statistics.Wins, 0, saved.Statistics.GamesPlayed);
            saved.Statistics.Losses = Math.Clamp(saved.Statistics.Losses, 0, saved.Statistics.GamesPlayed - saved.Statistics.Wins);
            saved.Statistics.TotalSeconds = Math.Max(0, saved.Statistics.TotalSeconds);
            saved.Statistics.BestWinSeconds ??= new(StringComparer.Ordinal);
            foreach (var key in saved.Statistics.BestWinSeconds.Keys.ToArray())
                saved.Statistics.BestWinSeconds[key] = Math.Max(0, saved.Statistics.BestWinSeconds[key]);
            saved.Statistics.NoAssistWins = Math.Max(0, saved.Statistics.NoAssistWins);
            saved.Statistics.CurrentWinStreak = Math.Max(0, saved.Statistics.CurrentWinStreak);
            saved.Statistics.LongestWinStreak = Math.Max(saved.Statistics.CurrentWinStreak, saved.Statistics.LongestWinStreak);
            saved.Statistics.UnlockedAchievements ??= new(StringComparer.Ordinal);
            return saved;
        }
        catch { return new(); }
    }
    private void Persist()
    {
        try
        {
            _saved.Difficulty = _difficultyId;
            _saved.TaskRunCheated = _taskRunCheated;
            _saved.TaskAttemptStarted = _taskAttemptStarted;
            _saved.Sound = _soundEnabled;
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            UserDataProtection.WriteAllText(_settingsPath, JsonSerializer.Serialize(_saved));
        }
        catch { _message.Text = "游戏可继续使用，但偏好设置未能写入本机应用数据。"; }
    }
    private bool ValidTask() => Presets.Any(p => p.Id == _saved.TaskDifficulty && p.Id != "custom") &&
        (_saved.TaskStatus is "active" or "complete") && _saved.TaskReward is 1 or 2 or 4;
    private (string Id, string Name, int Rows, int Columns, int Mines, int Reward, int Weight) Config()
    {
        if (_difficultyId == "custom")
        {
            var rows = int.TryParse(_rowsBox.Text, out var r) ? Math.Clamp(r, 5, 30) : Math.Clamp(_saved.Rows, 5, 30);
            var columns = int.TryParse(_columnsBox.Text, out var c) ? Math.Clamp(c, 5, 40) : Math.Clamp(_saved.Columns, 5, 40);
            var mines = int.TryParse(_minesBox.Text, out var m) ? Math.Clamp(m, 1, Math.Max(1, rows * columns - 9)) : Math.Clamp(_saved.Mines, 1, Math.Max(1, rows * columns - 9));
            return ("custom", "自定义", rows, columns, mines, 0, 0);
        }
        return Presets.First(p => p.Id == _difficultyId);
    }

    private void BuildPage()
    {
        _root.Margin = new Thickness(12, 6, 12, 8); _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition()); _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Content = _root; Background = _background; FontFamily = _font;
        _teachText.TextWrapping = TextWrapping.Wrap;

        var heading = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); heading.ColumnDefinitions.Add(new ColumnDefinition()); heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var back = Button("‹  返回星枢", _back); back.Margin = new Thickness(0, 0, 12, 0); Grid.SetColumn(back, 0); heading.Children.Add(back);
        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(TextBlock("扫雷", 20, _text, true)); titleStack.Children.Add(TextBlock("V0.18 · 单机离线 · 首次点选保护周围 3×3", 11, _muted)); Grid.SetColumn(titleStack, 1); heading.Children.Add(titleStack);
        _difficulty.ItemsSource = Presets.Select(p => new DifficultyOption(p.Name, $"{p.Rows} × {p.Columns} · {p.Mines} 雷")).ToArray(); _difficulty.SelectedIndex = Array.FindIndex(Presets, p => p.Id == _difficultyId);
        _difficulty.MinWidth = 172; _difficulty.Height = 46; _difficulty.Margin = new Thickness(9, 0, 0, 0); ApplyDifficultyStyle();
        _difficulty.SelectionChanged += (_, _) =>
        {
            if (!_difficulty.IsLoaded) return;
            var idx = _difficulty.SelectedIndex; if (idx < 0) return;
            _difficultyId = Presets[idx].Id; _customPanel.Visibility = _difficultyId == "custom" ? Visibility.Visible : Visibility.Collapsed;
            if (_difficultyId != "custom") { var p = Config(); _rowsBox.Text = p.Rows.ToString(); _columnsBox.Text = p.Columns.ToString(); _minesBox.Text = p.Mines.ToString(); NewGame(false); }
        };
        var difficultyArea = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        difficultyArea.Children.Add(TextBlock("难度", 12, _muted)); difficultyArea.Children.Add(_difficulty);
        _customPanel.Children.Add(TextBlock("行", 10, _muted)); _customPanel.Children.Add(_rowsBox); _customPanel.Children.Add(TextBlock("列", 10, _muted)); _customPanel.Children.Add(_columnsBox); _customPanel.Children.Add(TextBlock("雷", 10, _muted)); _customPanel.Children.Add(_minesBox);
        var apply = Button("应用", () => { SaveConfig(); NewGame(false); }); _customPanel.Children.Add(apply); _customPanel.Visibility = _difficultyId == "custom" ? Visibility.Visible : Visibility.Collapsed; difficultyArea.Children.Add(_customPanel);
        Grid.SetColumn(difficultyArea, 2); heading.Children.Add(difficultyArea); _root.Children.Add(heading);

        var toolbar = new Border { Background = _surface, BorderBrush = _line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13), Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 7) };
        var toolRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        toolRow.Children.Add(Button("新开一局", () => NewGame(true)));
        toolRow.Children.Add(_soundButton); toolRow.Children.Add(Button("试听", () => PlaySound("toggle", true)));
        toolRow.Children.Add(Button("战绩 / 成就", ShowStatistics)); toolRow.Children.Add(Button("获取点数", OpenTask)); toolRow.Children.Add(_pointsText);
        toolRow.Children.Add(_cheatButton); toolRow.Children.Add(_teachButton);
        toolbar.Child = toolRow; Grid.SetRow(toolbar, 1); _root.Children.Add(toolbar);

        _message.Margin = new Thickness(2, 1, 2, 5); _message.TextWrapping = TextWrapping.NoWrap; _message.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetRow(_message, 2); _root.Children.Add(_message);

        _gameArea.ColumnDefinitions.Add(new ColumnDefinition());
        _gameArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(292) });
        _gameArea.RowDefinitions.Add(new RowDefinition());
        var readout = _readoutCard;
        readout.Background = Mix(_surface, _background, .36); readout.BorderBrush = _line; readout.BorderThickness = new Thickness(1); readout.CornerRadius = new CornerRadius(11); readout.Padding = new Thickness(12, 5, 12, 5); readout.Margin = new Thickness(12, 0, 0, 7); readout.HorizontalAlignment = HorizontalAlignment.Stretch; readout.VerticalAlignment = VerticalAlignment.Center;
        var readoutRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var mineReadout = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MinWidth = 78 };
        mineReadout.Children.Add(TextBlock("剩余雷数", 10, _muted)); mineReadout.Children.Add(_mineCount); readoutRow.Children.Add(mineReadout);
        readoutRow.Children.Add(new Border { Width = 1, Height = 30, Background = _line, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        var timeReadout = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MinWidth = 66 };
        timeReadout.Children.Add(TextBlock("已用时间", 10, _muted)); timeReadout.Children.Add(_timerText); readoutRow.Children.Add(timeReadout);
        readout.Child = readoutRow;

        // Put the readout above the help card in the right rail. This keeps it
        // beside the board without taking a row out of the board's available height.
        var sideRail = new Grid();
        sideRail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sideRail.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(readout, 0); sideRail.Children.Add(readout);

        _boardHost.ClipToBounds = true; _boardHost.Background = Brushes.Transparent; _boardHost.HorizontalAlignment = HorizontalAlignment.Stretch; _boardHost.VerticalAlignment = VerticalAlignment.Stretch;
        _board.HorizontalAlignment = HorizontalAlignment.Center; _board.VerticalAlignment = VerticalAlignment.Center;
        _boardFrame.Padding = new Thickness(7); _boardFrame.BorderThickness = new Thickness(1); _boardFrame.CornerRadius = new CornerRadius(10);
        _boardFrame.Background = Mix(_background, _surface, IsLight(_background) ? .55 : .42); _boardFrame.BorderBrush = Mix(_line, _accent, .16);
        _boardFrame.HorizontalAlignment = HorizontalAlignment.Center; _boardFrame.VerticalAlignment = VerticalAlignment.Center; _boardFrame.Child = _board;
        _boardHost.Children.Add(_boardFrame);
        _boardHost.MouseMove += (_, e) => TrackBoardPointer(e.GetPosition(_board));
        _boardHost.MouseLeave += (_, _) => SetBoardHover(null);
        Grid.SetRow(_boardHost, 0); _gameArea.Children.Add(_boardHost);
        var footer = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        _teachCard.Background = Mix(_surface, _background, IsLight(_surface) ? .35 : .2); _teachCard.BorderBrush = _line; _teachCard.BorderThickness = new Thickness(1); _teachCard.CornerRadius = new CornerRadius(12); _teachCard.Padding = new Thickness(12); _teachCard.Margin = new Thickness(12, 0, 0, 0); _teachCard.MinHeight = 196; _teachCard.MaxHeight = 380; _teachCard.VerticalAlignment = VerticalAlignment.Center;
        _teachScroll.Content = _teachPanel; _teachScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto; _teachScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        _teachCard.Child = _teachScroll; _teachCard.Visibility = Visibility.Visible;
        _teachCard.MouseEnter += (_, _) => _teachHideTimer.Stop();
        _teachCard.MouseLeave += (_, _) => { if (!_teachingExplanationPinned) _teachHideTimer.Start(); };
        Grid.SetRow(_teachCard, 1); sideRail.Children.Add(_teachCard);
        Grid.SetRow(sideRail, 0); Grid.SetColumn(sideRail, 1); _gameArea.Children.Add(sideRail);
        ShowTeachingGuide();
        Grid.SetRow(_gameArea, 3); _root.Children.Add(_gameArea);
        var hint = TextBlock("左键揭开 · 右键循环标记 · 双击数字快速展开 · 方向键移动 · Enter 揭开 · F 标记 · Shift+Enter 展开 · 教学/外挂用中键", 10, _muted);
        hint.TextWrapping = TextWrapping.Wrap; footer.Children.Add(hint); Grid.SetRow(footer, 4); _root.Children.Add(footer);
        _boardHost.SizeChanged += (_, _) => FitBoard();
        _boardHost.PreviewMouseDown += (_, e) =>
        {
            if (!_teachingLocked || IsCellDescendant(e.OriginalSource as DependencyObject)) return;
            _teachingExplanationPinned = false; _teachingExplanationIndex = null; _teachSourceIndex = null; ShowTeachingGuide(); UpdateCells();
        };
    }

    private bool IsCellDescendant(DependencyObject? node)
    {
        while (node is not null && !ReferenceEquals(node, _boardHost))
        {
            if (node is Button button && _cells.Contains(button)) return true;
            node = VisualTreeHelper.GetParent(node);
        }
        return false;
    }

    private TextBlock TextBlock(string text, double size, Brush color, bool bold = false) => new CrispTextBlock
    { Text = text, FontFamily = _font, FontSize = size, Foreground = color, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.NoWrap };
    private Button Button(string label, Action action)
    {
        var b = new Button { Content = label, FontFamily = _font, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = _text, Background = _surface,
            BorderBrush = _line, BorderThickness = new Thickness(1), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(4, 1, 4, 1), MinHeight = 38, Cursor = Cursors.Hand,
            FocusVisualStyle = new Style(typeof(Control)) };
        var template = new ControlTemplate(typeof(Button)); var border = new FrameworkElementFactory(typeof(Border)); border.Name = "Frame";
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty)); border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter)); content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center); content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center); border.AppendChild(content);
        template.VisualTree = border;
        var hover = new Trigger { Property = System.Windows.Controls.Button.IsMouseOverProperty, Value = true }; hover.Setters.Add(new Setter(Control.BorderBrushProperty, _accent, "Frame")); hover.Setters.Add(new Setter(UIElement.OpacityProperty, .9, "Frame")); template.Triggers.Add(hover);
        var pressed = new Trigger { Property = System.Windows.Controls.Button.IsPressedProperty, Value = true }; pressed.Setters.Add(new Setter(UIElement.OpacityProperty, .72, "Frame")); template.Triggers.Add(pressed); b.Template = template;
        b.Click += (_, _) => action(); return b;
    }

    private static ControlTemplate CreateBoardCellTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        content.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        content.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Stretch);
        template.VisualTree = content;
        return template;
    }

    private void ApplyDifficultyStyle()
    {
        var title = new FrameworkElementFactory(typeof(System.Windows.Controls.TextBlock));
        title.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
        title.SetValue(System.Windows.Controls.TextBlock.FontFamilyProperty, _font); title.SetValue(System.Windows.Controls.TextBlock.FontSizeProperty, 13d);
        title.SetValue(System.Windows.Controls.TextBlock.FontWeightProperty, FontWeights.SemiBold); title.SetValue(System.Windows.Controls.TextBlock.ForegroundProperty, _text);
        var detail = new FrameworkElementFactory(typeof(System.Windows.Controls.TextBlock));
        detail.SetBinding(System.Windows.Controls.TextBlock.TextProperty, new System.Windows.Data.Binding("Detail"));
        detail.SetValue(System.Windows.Controls.TextBlock.FontFamilyProperty, _font); detail.SetValue(System.Windows.Controls.TextBlock.FontSizeProperty, 10d);
        detail.SetValue(System.Windows.Controls.TextBlock.ForegroundProperty, _muted);
        var stack = new FrameworkElementFactory(typeof(StackPanel)); stack.SetValue(StackPanel.MarginProperty, new Thickness(10, 3, 30, 3));
        stack.AppendChild(title); stack.AppendChild(detail);
        _difficulty.ItemTemplate = new DataTemplate { VisualTree = stack };

        var itemStyle = new Style(typeof(ComboBoxItem));
        itemStyle.Setters.Add(new Setter(Control.ForegroundProperty, _text));
        itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        var itemFrame = new FrameworkElementFactory(typeof(Border)); itemFrame.Name = "ItemFrame";
        itemFrame.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        itemFrame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        var itemContent = new FrameworkElementFactory(typeof(ContentPresenter));
        itemContent.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        itemContent.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        itemFrame.AppendChild(itemContent);
        var itemTemplate = new ControlTemplate(typeof(ComboBoxItem)) { VisualTree = itemFrame };
        var selectedTrigger = new Trigger { Property = ComboBoxItem.IsSelectedProperty, Value = true };
        selectedTrigger.Setters.Add(new Setter(Control.BackgroundProperty, Mix(_surface, _accent, .22)));
        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Control.BackgroundProperty, Mix(_surface, _accent, .13)));
        itemTemplate.Triggers.Add(hoverTrigger); itemTemplate.Triggers.Add(selectedTrigger);
        itemStyle.Setters.Add(new Setter(Control.TemplateProperty, itemTemplate)); _difficulty.ItemContainerStyle = itemStyle;

        var comboTemplate = new ControlTemplate(typeof(ComboBox));
        var outer = new FrameworkElementFactory(typeof(Border)); outer.Name = "ComboFrame";
        outer.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        outer.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        outer.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        outer.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        var layout = new FrameworkElementFactory(typeof(Grid));
        var toggle = new FrameworkElementFactory(typeof(ToggleButton)); toggle.Name = "ToggleButton";
        toggle.SetValue(FocusableProperty, false); toggle.SetValue(BackgroundProperty, Brushes.Transparent);
        toggle.SetValue(BorderThicknessProperty, new Thickness(0)); toggle.SetBinding(ToggleButton.IsCheckedProperty,
            new System.Windows.Data.Binding("IsDropDownOpen") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent), Mode = System.Windows.Data.BindingMode.TwoWay });
        var toggleTemplate = new ControlTemplate(typeof(ToggleButton));
        var toggleBorder = new FrameworkElementFactory(typeof(Border)); toggleBorder.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
        arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 0 0 L 4 4 L 8 0"));
        arrow.SetValue(System.Windows.Shapes.Path.StrokeProperty, _accent); arrow.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.8d);
        arrow.SetValue(System.Windows.Shapes.Path.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        arrow.SetValue(System.Windows.Shapes.Path.VerticalAlignmentProperty, VerticalAlignment.Center);
        arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 13, 0)); toggleBorder.AppendChild(arrow);
        toggleTemplate.VisualTree = toggleBorder; toggle.SetValue(Control.TemplateProperty, toggleTemplate);
        var selected = new FrameworkElementFactory(typeof(ContentPresenter));
        selected.SetValue(ContentPresenter.IsHitTestVisibleProperty, false);
        selected.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
        selected.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
        selected.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        selected.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        var popup = new FrameworkElementFactory(typeof(Popup)); popup.Name = "PART_Popup";
        popup.SetBinding(Popup.PlacementTargetProperty, new System.Windows.Data.Binding { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
        popup.SetValue(Popup.AllowsTransparencyProperty, true);
        popup.SetBinding(Popup.IsOpenProperty, new System.Windows.Data.Binding("IsDropDownOpen") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        popup.SetValue(UIElement.FocusableProperty, false);
        var popupBorder = new FrameworkElementFactory(typeof(Border));
        popupBorder.SetValue(Border.BackgroundProperty, _surface); popupBorder.SetValue(Border.BorderBrushProperty, _line);
        popupBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1)); popupBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        popupBorder.SetValue(Border.PaddingProperty, new Thickness(4)); popupBorder.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 6, 0, 0));
        popupBorder.SetValue(FrameworkElement.EffectProperty, new System.Windows.Media.Effects.DropShadowEffect { Color = ColorOf(_accent), BlurRadius = 18, ShadowDepth = 3, Opacity = .18 });
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer)); scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
        var presenter = new FrameworkElementFactory(typeof(ItemsPresenter)); scroll.AppendChild(presenter); popupBorder.AppendChild(scroll); popup.AppendChild(popupBorder);
        layout.AppendChild(toggle); layout.AppendChild(selected); layout.AppendChild(popup); outer.AppendChild(layout);
        comboTemplate.VisualTree = outer; _difficulty.Template = comboTemplate;
        _difficulty.Background = _surface; _difficulty.Foreground = _text; _difficulty.BorderBrush = _line; _difficulty.BorderThickness = new Thickness(1);
        _difficulty.FocusVisualStyle = new Style(typeof(Control));
    }

    private void SaveConfig()
    {
        var config = Config(); _saved.Difficulty = config.Id; _saved.Rows = config.Rows; _saved.Columns = config.Columns; _saved.Mines = config.Mines;
        if (config.Id == "custom") { _rowsBox.Text = config.Rows.ToString(); _columnsBox.Text = config.Columns.ToString(); _minesBox.Text = config.Mines.ToString(); }
        Persist();
    }
    private void NewGame(bool sound)
    {
        CloseModal();
        _gameUsedAssistance = false; _newlyUnlockedAchievements.Clear();
        _lossSequence?.Cancel(); _lossSequence = null; _timer.Stop();
        if (_cheatArmed && !_cheatConfirmed) { _saved.CheatPoints++; _saved.PendingCheat = false; }
        _cheatArmed = _cheatConfirmed = _teachingLocked = false; _teachingArmed = false; _hintIndex = _hoverIndex = null;
        _lockedIndices.Clear(); _hoverCandidates.Clear(); _probabilities.Clear(); _teachingEstimate = null; _lossVisibleMines.Clear(); _teachHideTimer.Stop(); _teachingExplanationPinned = false; _teachingExplanationIndex = null; _teachSourceIndex = null; ShowTeachingGuide();
        SaveConfig();
        var config = Config(); _started = null;
        if (!_taskAttemptStarted) _taskRunCheated = false;
        _mineCount.Text = config.Mines.ToString("000"); _timerText.Text = "000";
        var version = ++_newGameVersion;
        void ApplyNewBoard()
        {
            if (version != _newGameVersion || _disposed) return;
            _state = _engine.Reset(config.Rows, config.Columns, config.Mines);
            RenderBoard(true); _boardHost.IsHitTestVisible = true; _boardHost.Opacity = 0;
            _boardHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 180 : 0)));
            UpdateHeader(); UpdatePoints(); Persist(); _message.Text = "新一局开始。点选方格开始，首次点选周围安全。";
        }
        if (_cells.Count > 0 && SystemParameters.ClientAreaAnimation)
        {
            _boardHost.IsHitTestVisible = false;
            _boardHost.BeginAnimation(OpacityProperty, new DoubleAnimation(_boardHost.Opacity, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
            var transition = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(145) };
            transition.Tick += (_, _) => { transition.Stop(); ApplyNewBoard(); };
            transition.Start();
        }
        else ApplyNewBoard();
        UpdateHeader(); UpdatePoints(); Persist();
        if (sound) PlaySound("restart");
    }
    private void RenderBoard(bool animate = false)
    {
        _cells.Clear(); _cellBorders.Clear(); _cellVisuals.Clear(); _board.Children.Clear(); _board.RowDefinitions.Clear(); _board.ColumnDefinitions.Clear();
        for (var r = 0; r < _state.Rows; r++) _board.RowDefinitions.Add(new RowDefinition());
        for (var c = 0; c < _state.Columns; c++) _board.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var cell in _state.Cells)
        {
            var button = new Button { Padding = new Thickness(0), Margin = new Thickness(1), BorderThickness = new Thickness(0), BorderBrush = Brushes.Transparent,
                Background = ClosedCellBrush(), Foreground = _text, FontFamily = _font, FontWeight = FontWeights.Bold, Focusable = true,
                Tag = cell.Row * _state.Columns + cell.Column, Cursor = Cursors.Hand, FocusVisualStyle = new Style(typeof(Control)), Template = BoardCellTemplate };
            var box = new Border { CornerRadius = new CornerRadius(2), Background = ClosedCellBrush(), BorderBrush = Mix(_line, _accent, .12), BorderThickness = new Thickness(1), SnapsToDevicePixels = true };
            var grid = new Grid(); var main = TextBlock("", 15, _text, true); main.Name = "CellText"; main.HorizontalAlignment = HorizontalAlignment.Center; main.TextAlignment = TextAlignment.Center;
            var mine = CreateMineGlyph(); var flag = CreateFlagGlyph();
            var badge = TextBlock("", 8, Brushes.White, true); badge.Name = "Probability"; badge.HorizontalAlignment = HorizontalAlignment.Center; badge.TextAlignment = TextAlignment.Center; badge.Background = Brushes.Transparent; badge.Visibility = Visibility.Collapsed;
            grid.Children.Add(main); grid.Children.Add(mine); grid.Children.Add(flag); grid.Children.Add(badge); Grid.SetZIndex(badge, 2); box.Child = grid; button.Content = box;
            var idx = (int)button.Tag;
            button.Click += (_, _) => CellClick(idx);
            button.MouseRightButtonDown += (_, e) => { e.Handled = true; if (_suppressTouchClick) return; CellMark(idx); };
            button.MouseDoubleClick += (_, e) => { e.Handled = true; if (!_teachingLocked && !_cheatArmed) Act(_engine.Chord(idx / _state.Columns, idx % _state.Columns)); };
            button.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; MiddleClick(idx); } };
            button.PreviewMouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Left && SystemParameters.ClientAreaAnimation) { button.RenderTransformOrigin = new Point(.5, .5); button.RenderTransform = new ScaleTransform(.94, .94); } };
            button.PreviewMouseUp += (_, _) => { if (button.RenderTransform is ScaleTransform scale) { var release = new DoubleAnimation(scale.ScaleX, 1, TimeSpan.FromMilliseconds(90)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }; scale.BeginAnimation(ScaleTransform.ScaleXProperty, release); scale.BeginAnimation(ScaleTransform.ScaleYProperty, release); } };
            button.PreviewKeyDown += (_, e) => CellKeyDown(idx, e);
            button.GotKeyboardFocus += (_, _) => UpdateCells(); button.LostKeyboardFocus += (_, _) => UpdateCells();
            button.PreviewTouchDown += (_, e) => { _touchButton = button; _touchHold.Stop(); _touchHold.Start(); };
            button.PreviewTouchUp += (_, _) => { _touchHold.Stop(); _touchButton = null; };
            button.PreviewTouchMove += (_, _) => { _touchHold.Stop(); _touchButton = null; };
            Grid.SetRow(button, cell.Row); Grid.SetColumn(button, cell.Column); _board.Children.Add(button); _cells.Add(button); _cellBorders[idx] = box; _cellVisuals[idx] = (main, mine, flag, badge);
            if (animate) { button.Opacity = 0; button.RenderTransform = new TranslateTransform(0, 5); button.Loaded += (_, _) => AnimateArrival(button, idx); }
        }
        FitBoard(); UpdateCells();
    }
    private void AnimateArrival(FrameworkElement element, int index)
    {
        if (!SystemParameters.ClientAreaAnimation) { element.Opacity = 1; if (element.RenderTransform is TranslateTransform t) t.Y = 0; return; }
        var delay = TimeSpan.FromMilliseconds(Math.Min(220, (index % Math.Max(1, _state.Columns)) * 3 + (index / Math.Max(1, _state.Columns)) * 4));
        var opacity = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(155)) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var move = new DoubleAnimation(5, 0, TimeSpan.FromMilliseconds(155)) { BeginTime = delay, EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        element.BeginAnimation(OpacityProperty, opacity); ((TranslateTransform)element.RenderTransform).BeginAnimation(TranslateTransform.YProperty, move);
    }
    private Brush ClosedCellBrush() => Mix(Mix(_surface, _line, IsLight(_surface) ? .48 : .34), _accent, IsLight(_surface) ? .035 : .09);
    private Brush RevealedCellBrush() => Mix(_background, _surface, IsLight(_background) ? .48 : .4);
    private void FitBoard()
    {
        if (_state.Rows <= 0 || _state.Columns <= 0 || _boardHost.ActualWidth <= 0 || _boardHost.ActualHeight <= 0) return;
        var insetWidth = _boardFrame.Padding.Left + _boardFrame.Padding.Right + _boardFrame.BorderThickness.Left + _boardFrame.BorderThickness.Right + 2;
        var insetHeight = _boardFrame.Padding.Top + _boardFrame.Padding.Bottom + _boardFrame.BorderThickness.Top + _boardFrame.BorderThickness.Bottom + 2;
        var cell = Math.Floor(Math.Min((_boardHost.ActualWidth - insetWidth) / _state.Columns, (_boardHost.ActualHeight - insetHeight) / _state.Rows));
        cell = Math.Clamp(cell, 12, 44);
        _board.Width = cell * _state.Columns; _board.Height = cell * _state.Rows;
        foreach (var row in _board.RowDefinitions) row.Height = new GridLength(cell);
        foreach (var column in _board.ColumnDefinitions) column.Width = new GridLength(cell);
        foreach (var b in _cells)
        {
            b.Width = Math.Max(8, cell - 2); b.Height = Math.Max(8, cell - 2); b.FontSize = Math.Clamp(cell * .55, 8, 17);
            if (_cellVisuals.TryGetValue((int)b.Tag, out var visuals))
            {
                visuals.Label.FontSize = Math.Clamp(cell * .57, 9, 28);
                visuals.Probability.FontSize = Math.Clamp(cell * .27, 6, 12);
            }
        }
    }

    private FrameworkElement CreateMineGlyph()
    {
        var canvas = new Canvas { Width = 20, Height = 20, IsHitTestVisible = false };
        var stroke = SemanticDanger();
        foreach (var (x1, y1, x2, y2) in new[] { (10d, 1d, 10d, 4d), (10d, 16d, 10d, 19d), (1d, 10d, 4d, 10d), (16d, 10d, 19d, 10d), (3.5d, 3.5d, 5.5d, 5.5d), (14.5d, 14.5d, 16.5d, 16.5d), (14.5d, 5.5d, 16.5d, 3.5d), (3.5d, 16.5d, 5.5d, 14.5d) })
            canvas.Children.Add(new System.Windows.Shapes.Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        var core = new System.Windows.Shapes.Ellipse { Width = 11, Height = 11, Fill = stroke, Stroke = Mix(_text, stroke, .15), StrokeThickness = 1 };
        Canvas.SetLeft(core, 4.5); Canvas.SetTop(core, 4.5); canvas.Children.Add(core);
        var highlight = new System.Windows.Shapes.Ellipse { Width = 3, Height = 3, Fill = Mix(_background, Brushes.White, .5) };
        Canvas.SetLeft(highlight, 6.5); Canvas.SetTop(highlight, 6); canvas.Children.Add(highlight);
        return new Viewbox { Width = 19, Height = 19, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = canvas, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    }

    private FrameworkElement CreateFlagGlyph()
    {
        var canvas = new Canvas { Width = 20, Height = 20, IsHitTestVisible = false };
        var stroke = Mix(_accent, _text, IsLight(_surface) ? .08 : .12);
        canvas.Children.Add(new System.Windows.Shapes.Line { X1 = 6, Y1 = 3, X2 = 6, Y2 = 17, Stroke = stroke, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        canvas.Children.Add(new System.Windows.Shapes.Line { X1 = 3, Y1 = 17, X2 = 10, Y2 = 17, Stroke = stroke, StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
        var pennant = new System.Windows.Shapes.Polygon { Points = new PointCollection([new Point(7, 3), new Point(17, 5.5), new Point(7, 9.5)]), Fill = _accent, Stroke = stroke, StrokeThickness = .65 };
        canvas.Children.Add(pennant);
        return new Viewbox { Width = 19, Height = 19, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = canvas, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    }

    private void CellClick(int index)
    {
        if (_suppressTouchClick) { _suppressTouchClick = false; return; }
        if (_teachingLocked)
        {
            if (_lockedIndices.Contains(index)) Explain(index); else { _teachingExplanationPinned = false; ShowTeachingGuide(); } return;
        }
        if (_cheatArmed && !_cheatConfirmed) { _message.Text = "按中键确认当前候选中的安全格；此时取消仍会退还点数。"; return; }
        if (_hintIndex == index) { _hintIndex = null; UpdateCells(); }
        Act(_engine.Reveal(index / _state.Columns, index % _state.Columns));
    }
    private void CellMark(int index)
    {
        if (_teachingLocked || (_cheatArmed && !_cheatConfirmed)) return;
        Act(_engine.Mark(index / _state.Columns, index % _state.Columns));
    }
    private void CellKeyDown(int index, KeyEventArgs e)
    {
        if (_teachingLocked) { e.Handled = true; return; }
        var row = index / _state.Columns; var column = index % _state.Columns;
        var next = e.Key switch { Key.Left => column > 0 ? index - 1 : -1, Key.Right => column + 1 < _state.Columns ? index + 1 : -1,
            Key.Up => row > 0 ? index - _state.Columns : -1, Key.Down => row + 1 < _state.Rows ? index + _state.Columns : -1, _ => -1 };
        if (next >= 0) { _cells[next].Focus(); e.Handled = true; return; }
        if (e.Key == Key.F) { CellMark(index); e.Handled = true; }
        else if (e.Key == Key.Enter) { if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Act(_engine.Chord(row, column)); else CellClick(index); e.Handled = true; }
    }
    private void CellHover(int index)
    {
        _hoverIndex = index;
        if (_cheatArmed && !_cheatConfirmed) { var candidates = _engine.ClickableNear(index / _state.Columns, index % _state.Columns); _hoverCandidates = candidates?.Select(c => c.Index).ToHashSet() ?? []; UpdateCells(); }
        if (_teachingArmed && !_teachingLocked && _lastTeachHover != index) { _lastTeachHover = index; _hoverCandidates = _engine.ClickableNear(index / _state.Columns, index % _state.Columns)?.Select(c => c.Index).ToHashSet() ?? []; UpdateCells(); }
        if (_teachingLocked && _probabilities.ContainsKey(index) && !_teachingExplanationPinned) { _teachHideTimer.Stop(); Explain(index, false); }
    }
    private void TrackBoardPointer(Point point)
    {
        if (_board.ActualWidth <= 0 || _board.ActualHeight <= 0 || point.X < 0 || point.Y < 0 || point.X >= _board.ActualWidth || point.Y >= _board.ActualHeight)
        { SetBoardHover(null); return; }
        var column = Math.Clamp((int)(point.X / (_board.ActualWidth / _state.Columns)), 0, _state.Columns - 1);
        var row = Math.Clamp((int)(point.Y / (_board.ActualHeight / _state.Rows)), 0, _state.Rows - 1);
        SetBoardHover(row * _state.Columns + column);
    }
    private void SetBoardHover(int? index)
    {
        if (_hoverIndex == index) return;
        var previous = _hoverIndex;
        _hoverIndex = index;
        if (previous is int old && _teachingLocked && !_teachingExplanationPinned && _probabilities.ContainsKey(old)) _teachHideTimer.Start();
        if (index is int current)
        {
            _teachHideTimer.Stop();
            CellHover(current);
        }
        else
        {
            if (_cheatArmed && !_cheatConfirmed || _teachingArmed && !_teachingLocked) _hoverCandidates.Clear();
            if (_teachingLocked && !_teachingExplanationPinned) _teachHideTimer.Start();
            UpdateCells();
        }
    }
    private void MiddleClick(int index)
    {
        if (_cheatArmed && !_cheatConfirmed)
        {
            var candidates = _engine.ClickableNear(index / _state.Columns, index % _state.Columns)?.Select(c => c.Index).ToArray() ?? [];
            var best = _engine.BestSafe(candidates, index / _state.Columns, index % _state.Columns);
            if (best is null) { _message.Text = "这个 3×3 范围内没有可用的安全解。"; return; }
            _hintIndex = best.Index; _cheatConfirmed = true; _cheatArmed = false; _taskRunCheated = true; _saved.PendingCheat = false;
            _message.Text = $"安全解已锁定：第 {best.Row + 1} 行，第 {best.Column + 1} 列；不会自动揭开。"; UpdateHeader(); UpdatePoints(); Persist(); PlaySound("hint"); UpdateCells(); return;
        }
        if (!_teachingArmed) return;
        if (_teachingLocked) { UnlockTeaching(); return; }
        if (_state.Phase != MinePhase.Playing || !_engine.Generated) { _message.Text = "先揭开一格，再开启教学模式并锁定推算范围。"; return; }
        var targets = _engine.ClickableNear(index / _state.Columns, index % _state.Columns)?.Select(c => c.Index).ToArray() ?? [];
        if (targets.Length == 0) { _message.Text = "周围没有可推算的隐藏格。"; return; }
        var view = _engine.PlayerView(); var estimate = MinesweeperTeachingSolver.Estimate(view, targets);
        if (estimate.Contradiction) { _message.Text = estimate.Note; return; }
        _lockedIndices = targets.ToHashSet(); _probabilities = estimate.Probabilities.ToDictionary(x => x.Key, x => x.Value); _teachingEstimate = estimate; _teachingLocked = true;
        _teachPanel.Children.Clear(); _teachPanel.Children.Add(TextBlock("教学范围已固定", 14, _accent, true)); _teachPanel.Children.Add(_teachText);
        _teachText.Text = estimate.Note + "  悬停/点击概率查看推算；再次按中键解除锁定。";
        _message.Text = estimate.Approximate ? "教学已锁定，≈为整体参考值。" : "教学已锁定；盘面其余区域暂不可操作。"; UpdateCells();
    }
    private void UnlockTeaching()
    {
        _teachingLocked = false; _lockedIndices.Clear(); _probabilities.Clear(); _teachingEstimate = null; _teachSourceIndex = null; _teachingExplanationIndex = null; _teachingExplanationPinned = false; _teachHideTimer.Stop(); ShowTeachingGuide(); UpdateCells();
        _message.Text = "已解除锁定：移动到目标格后按中键重新计算周围概率。";
    }
    private void Explain(int index, bool pin = true)
    {
        if (!_probabilities.TryGetValue(index, out var probability)) return;
        if (pin && _teachingExplanationPinned && _teachingExplanationIndex == index) { _teachingExplanationPinned = false; _teachingExplanationIndex = null; _teachSourceIndex = null; ShowTeachingGuide(); UpdateCells(); return; }
        if (pin) _teachingExplanationPinned = true;
        _teachingExplanationIndex = index; _teachHideTimer.Stop();
        var cell = _state.Cells[index]; var exact = _teachingEstimate ?? MinesweeperTeachingSolver.Estimate(_engine.PlayerView(), [index]);
        var percent = probability == 0 ? "0%" : probability == 1 ? "100%" : probability < .01 ? "<1%" : $"{Math.Round(probability * 100)}%";
        var ratio = exact.LayoutCounts.TryGetValue(index, out var layouts) ? $"有效布局：含雷 {Short(layouts.Mine)} / 总计 {Short(layouts.Total)}" : exact.Note;
        var clues = new List<string>();
        foreach (var n in _engine.Neighbors(cell.Row, cell.Column).Where(n => n.Revealed))
        {
            var flags = _engine.Neighbors(n.Row, n.Column).Count(x => x.Marker == MineMarker.Flag);
            var unknown = _engine.Neighbors(n.Row, n.Column).Count(x => !x.Revealed && x.Marker != MineMarker.Flag);
            clues.Add($"第{n.Row + 1}行第{n.Column + 1}列：扣除旗帜后 {Math.Max(0, n.Value - flags)} 雷 / {unknown} 格");
        }
        var linked = pin ? BuildLinkedSummary(index) : string.Empty;
        var proof = pin ? BuildExtremeProof(index, probability) : string.Empty;
        _teachPanel.Children.Clear(); _teachPanel.Children.Add(TextBlock("概率推算", 14, _accent, true));
        _teachText.Text = $"第 {cell.Row + 1} 行 · 第 {cell.Column + 1} 列    雷概率 {percent}    {ratio}\n" +
            (exact.Approximate ? "≈复杂局面采用整体估算，未完整纳入相邻线索。" : "数字约束描述一组未知格的雷数总和，不单独代表某一格。") + linked + proof;
        _teachPanel.Children.Add(_teachText);
        if (clues.Count > 0)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            foreach (var clue in _engine.Neighbors(cell.Row, cell.Column).Where(n => n.Revealed))
            {
                var flags = _engine.Neighbors(clue.Row, clue.Column).Count(x => x.Marker == MineMarker.Flag);
                var unknown = _engine.Neighbors(clue.Row, clue.Column).Count(x => !x.Revealed && x.Marker != MineMarker.Flag);
                var chip = new Border { BorderBrush = _line, BorderThickness = new Thickness(1), Background = _surface, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(0, 0, 4, 3),
                    Child = TextBlock($"第{clue.Row + 1}行第{clue.Column + 1}列：{Math.Max(0, clue.Value - flags)} 雷 / {unknown} 格", 9, _secondary) };
                chip.MouseEnter += (_, _) => { _teachHideTimer.Stop(); _teachSourceIndex = clue.Index; UpdateCells(); };
                chip.MouseLeave += (_, _) => { if (_teachSourceIndex == clue.Index) { _teachSourceIndex = null; UpdateCells(); } };
                row.Children.Add(chip);
            }
            _teachPanel.Children.Add(row);
        }
        UpdateCells();
    }

    private void ShowTeachingGuide()
    {
        if (_teachPanel is null || _teachText is null) return;
        _teachPanel.Children.Clear();
        _teachPanel.Children.Add(TextBlock(_teachingLocked ? "教学范围已固定" : "操作说明", 14, _accent, true));
        _teachText.Text = _teachingLocked
            ? "范围外格子已暂时锁定。将指针移到概率格可查看推算；再次按中键解除锁定。"
            : "左键揭开，右键循环切换旗标/问号；双击数字可快速展开。\n\n开启教学后，把指针移到 3×3 候选区并按中键固定范围。固定后可悬停概率格查看推算，再按中键解除。首次落点受周围安全保护。";
        _teachPanel.Children.Add(_teachText);
        if (!_teachingLocked)
        {
            _teachPanel.Children.Add(TextBlock("双击数字可快速展开；外挂与教学互斥。", 11, _secondary));
        }
    }

    private string BuildLinkedSummary(int index)
    {
        var candidates = _probabilities.Keys.Where(i => i != index).ToArray();
        if (candidates.Length == 0) return string.Empty;
        var playerView = _engine.PlayerView();
        var mine = MinesweeperTeachingSolver.Estimate(playerView, candidates, new Dictionary<int, bool> { [index] = true });
        var safe = MinesweeperTeachingSolver.Estimate(playerView, candidates, new Dictionary<int, bool> { [index] = false });
        if (mine.Approximate || safe.Approximate) return "\n联动条件过于复杂，暂不显示，避免误导。";
        var best = candidates.Select(i => (Index: i, Delta: Math.Abs(mine.Probabilities.GetValueOrDefault(i, 0) - safe.Probabilities.GetValueOrDefault(i, 0))))
            .OrderByDescending(x => x.Delta).First();
        if (best.Delta < .01) return "\n其他候选格的条件概率变化不明显。";
        return $"\n条件联动最明显：第 {best.Index / _state.Columns + 1} 行第 {best.Index % _state.Columns + 1} 列；假设本格有雷 {Percent(mine.Probabilities.GetValueOrDefault(best.Index, 0))}，假设安全 {Percent(safe.Probabilities.GetValueOrDefault(best.Index, 0))}。两种假设下其他候选概率不能相加。";
    }

    private string BuildExtremeProof(int index, double probability)
    {
        if (probability is not (0 or 1)) return string.Empty;
        var forceMine = probability == 0;
        var playerView = _engine.PlayerView();
        var forced = new Dictionary<int, bool> { [index] = forceMine };
        var counterfactual = MinesweeperTeachingSolver.Estimate(playerView, [index], forced);
        if (!counterfactual.Contradiction) return string.Empty;
        var excluded = new HashSet<int>();
        foreach (var clue in playerView.Cells.Where(c => c.Revealed))
        {
            var clueIndex = clue.Row * playerView.Columns + clue.Column;
            var trial = new HashSet<int>(excluded) { clueIndex };
            var reduced = MinesweeperTeachingSolver.Estimate(playerView, [index], forced, trial);
            if (reduced.Contradiction && !reduced.Approximate) excluded.Add(clueIndex);
        }
        var valid = MinesweeperTeachingSolver.Estimate(playerView, [index], new Dictionary<int, bool> { [index] = !forceMine });
        var count = valid.LayoutCounts.TryGetValue(index, out var layouts) ? Short(layouts.Total) : "可行";
        var decisive = playerView.Cells.Where(c => c.Revealed).Select(c => c.Row * playerView.Columns + c.Column).Except(excluded).ToArray();
        var line = decisive.Length == 0 ? "当前可见雷数总量约束即可排除该假设。" : "决定性数字线索：" + string.Join("；", decisive.Select(i =>
        {
            var clue = playerView.Cells[i]; var flags = 0; var unknown = 0;
            for (var r = Math.Max(0, clue.Row - 1); r <= Math.Min(playerView.Rows - 1, clue.Row + 1); r++)
            for (var c = Math.Max(0, clue.Column - 1); c <= Math.Min(playerView.Columns - 1, clue.Column + 1); c++)
            {
                if (r == clue.Row && c == clue.Column) continue;
                var neighbor = playerView.Cells[r * playerView.Columns + c];
                if (neighbor.Marker == MineMarker.Flag) flags++; else if (!neighbor.Revealed) unknown++;
            }
            return $"第{i / playerView.Columns + 1}行第{i % playerView.Columns + 1}列扣旗后需 {Math.Max(0, clue.Value - flags)} 雷 / {unknown} 格";
        })) + "。";
        return $"\n反设检验：假设本格{(forceMine ? "有雷" : "安全")}得到 0 种有效棋盘；相反取值有 {count} 种有效布局。{line}";
    }
    private static string Percent(double value) => value == 0 ? "0%" : value == 1 ? "100%" : $"{Math.Round(value * 100)}%";

    private void UpdateCells()
    {
        if (_cells.Count != _state.Cells.Count) { RenderBoard(); return; }
        foreach (var cell in _state.Cells)
        {
            var index = cell.Row * _state.Columns + cell.Column; var button = _cells[index]; var box = _cellBorders[index];
            var visuals = _cellVisuals[index]; var text = visuals.Label; var mineGlyph = visuals.Mine; var flagGlyph = visuals.Flag; var badge = visuals.Probability;
            button.IsEnabled = !_teachingLocked || _lockedIndices.Contains(index);
            var mineShown = cell.Mine && (_state.Phase != MinePhase.Lost || _lossVisibleMines.Contains(index));
            var revealed = cell.Revealed || mineShown; box.Background = revealed ? RevealedCellBrush() : ClosedCellBrush(); box.BorderBrush = _line;
            var showFlag = !mineShown && cell.Marker == MineMarker.Flag;
            mineGlyph.Visibility = mineShown ? Visibility.Visible : Visibility.Collapsed; flagGlyph.Visibility = showFlag ? Visibility.Visible : Visibility.Collapsed;
            text.Text = !mineShown && !showFlag ? cell.Marker == MineMarker.Question ? "?" : cell.Revealed && cell.Value > 0 ? cell.Value.ToString() : "" : "";
            text.Foreground = cell.WrongFlag ? SemanticDanger() : NumberBrush(cell.Value);
            badge.Visibility = _probabilities.ContainsKey(index) ? Visibility.Visible : Visibility.Collapsed;
            badge.Text = _probabilities.TryGetValue(index, out var p) ? (_teachingEstimate?.Approximate == true ? "≈" : "") + (p == 0 ? "0%" : p == 1 ? "100%" : p < .01 ? "<1%" : $"{Math.Round(p * 100)}%") : "";
            badge.Background = ProbabilityBrush(p);
            if (cell.Exploded) box.Background = Mix(_surface, SemanticDanger(), IsLight(_surface) ? .42 : .55);
            else if (_hintIndex == index) { box.Background = Mix(_surface, SemanticSafe(), .42); box.BorderBrush = SemanticSafe(); }
            else if (_teachSourceIndex == index) { box.BorderBrush = SemanticInfo(); box.BorderThickness = new Thickness(3); }
            else if (_lockedIndices.Contains(index)) { box.Background = Mix(_surface, ProbabilityColor(p), IsLight(_surface) ? .28 : .42); box.BorderBrush = _accent; }
            else if (_hoverCandidates.Contains(index)) { box.Background = Mix(_surface, _accent, IsLight(_surface) ? .2 : .3); box.BorderBrush = Mix(_line, _accent, .55); box.BorderThickness = new Thickness(2); }
            else if (_hoverIndex == index && !revealed) { box.Background = Mix(ClosedCellBrush(), _accent, .22); }
            else if (_teachingLocked) box.Opacity = .36;
            else box.Opacity = 1;
            if (button.IsKeyboardFocused) { box.BorderBrush = SemanticInfo(); box.BorderThickness = new Thickness(2); }
            else box.BorderThickness = new Thickness(1);
        if (cell.Exploded && SystemParameters.ClientAreaAnimation) { var anim = new DoubleAnimation(1, .55, TimeSpan.FromMilliseconds(90)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(2) }; box.BeginAnimation(OpacityProperty, anim); }
        }
    }
    private Brush NumberBrush(int value)
    {
        var light = IsLight(_background);
        var color = (value, light) switch
        {
            (1, true) => "#1766B1", (2, true) => "#147B48", (3, true) => "#C32F36", (4, true) => "#6745A5",
            (5, true) => "#9C4526", (6, true) => "#087E8B", (7, true) => "#363B43", (8, true) => "#69727C",
            (1, false) => "#74B7FF", (2, false) => "#6BD69A", (3, false) => "#FF7778", (4, false) => "#B99AFF",
            (5, false) => "#FFAE78", (6, false) => "#6FE2EC", (7, false) => "#F2F3F5", (8, false) => "#A9B3C1", _ => "#30564A"
        };
        return Mix(BrushHex(color), _accent, .08);
    }
    private Brush ProbabilityBrush(double p) => ProbabilityColor(p);
    private Brush ProbabilityColor(double p) => p == 0 ? SemanticSafe() : p >= .75 ? SemanticDanger() : p >= .4 ? Mix(_accent, SemanticDanger(), .25) : Mix(_accent, SemanticSafe(), .25);
    private Brush SemanticDanger() => Mix(BrushHex(IsLight(_background) ? "#D83E45" : "#FF7474"), _accent, .12);
    private Brush SemanticSafe() => Mix(BrushHex(IsLight(_background) ? "#17845A" : "#61D6A0"), _accent, .12);
    private Brush SemanticInfo() => Mix(BrushHex(IsLight(_background) ? "#326BB5" : "#80B9FF"), _accent, .16);
    private static bool IsLight(Brush brush) { var c = ColorOf(brush); return (.2126 * c.R + .7152 * c.G + .0722 * c.B) > 155; }
    private static Color ColorOf(Brush brush) => brush is SolidColorBrush solid ? solid.Color : Colors.Gray;
    private static SolidColorBrush Mix(Brush first, Brush second, double amount)
    {
        var a = ColorOf(first); var b = ColorOf(second); amount = Math.Clamp(amount, 0, 1);
        return new SolidColorBrush(Color.FromArgb(255, (byte)Math.Round(a.R * (1 - amount) + b.R * amount),
            (byte)Math.Round(a.G * (1 - amount) + b.G * amount), (byte)Math.Round(a.B * (1 - amount) + b.B * amount)));
    }
    private static SolidColorBrush BrushHex(string hex) => new((Color)ColorConverter.ConvertFromString(hex)!);
    private static string Short(System.Numerics.BigInteger value) => value.ToString().Length < 13 ? value.ToString() : value.ToString()[..6] + "…";

    private void Act(MineMoveResult result)
    {
        if (!result.Changed) return;
        var previous = _state; _state = result.State;
        if (_state.Phase == MinePhase.Playing && _started is null) { _started = _engine.StartedAt; _timer.Start(); }
        if (_state.Phase is MinePhase.Won or MinePhase.Lost) { _timer.Stop(); _started = _engine.StartedAt; }
        _mineCount.Text = _state.Remaining.ToString("000;-00;000"); UpdateHeader();
        if (result.Action == MineAction.Mark) PlaySound("mark"); else if (result.Action == MineAction.Chord) PlaySound("chord"); else if (result.Outcome is null) PlaySound("reveal");
        if (result.Outcome == "lost") _lossVisibleMines = result.State.Cells.Select((c, i) => (c, i)).Where(x => x.c.Exploded).Select(x => x.i).ToHashSet();
        RenderBoardChanges(result, previous);
        if (result.Outcome == "won") { _newlyUnlockedAchievements = RecordGameStatistics(true); PlaySound("won"); CompleteTask(); _message.Text = "雷区已清除。"; ShowEndOverlay(true); }
        else if (result.Outcome == "lost") { _newlyUnlockedAchievements = RecordGameStatistics(false); PlaySound("lost"); _message.Text = "触发雷体，正在显示雷区。"; _ = RevealMineSequenceAsync(); }
        else if (result.Action == MineAction.Mark) _message.Text = "标记已更新。剩余雷数为估算，允许小于零。";
        else if (previous.Phase == MinePhase.Ready) _message.Text = "雷区已生成；左键揭开，右键标记。";
        if (result.Outcome is not null) _teachingArmed = false;
        Persist();
    }
    private void RenderBoardChanges(MineMoveResult result, MineGameView previous)
    {
        _state = result.State;
        if (_cells.Count != _state.Cells.Count) { RenderBoard(); return; }
        UpdateCells();
        var order = result.ChangedCells.Select((cell, position) => (cell, position)).ToDictionary(x => x.cell, x => x.position);
        foreach (var index in result.ChangedCells)
        {
            if (index >= _cells.Count) continue;
            var button = _cells[index]; if (result.Action == MineAction.Mark && SystemParameters.ClientAreaAnimation) { var scale = new ScaleTransform(.72, .72); button.RenderTransformOrigin = new Point(.5, .5); button.RenderTransform = scale; var pop = new DoubleAnimation(.72, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut } }; scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop); scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop); }
            else if (result.Action is MineAction.Reveal or MineAction.Chord && SystemParameters.ClientAreaAnimation)
            {
                var arrival = order.GetValueOrDefault(index);
                var fade = new DoubleAnimation(.45, 1, TimeSpan.FromMilliseconds(135))
                { BeginTime = TimeSpan.FromMilliseconds(Math.Min(180, Math.Max(0, arrival) * (result.Action == MineAction.Chord ? 24 : 12))), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                button.BeginAnimation(OpacityProperty, fade);
            }
        }
    }
    private async Task RevealMineSequenceAsync()
    {
        _lossSequence?.Cancel(); var tokenSource = _lossSequence = new CancellationTokenSource(); var token = tokenSource.Token;
        try
        {
            var origin = _engine.Cells.First(c => c.Exploded);
            foreach (var cell in _engine.Cells.Where(c => c.Mine && !c.Exploded).OrderBy(c => Math.Abs(c.Row - origin.Row) + Math.Abs(c.Column - origin.Column)))
            {
                token.ThrowIfCancellationRequested(); await Task.Delay(42, token); await Dispatcher.InvokeAsync(() => { _lossVisibleMines.Add(cell.Index); if (cell.Index < _cells.Count) { UpdateCells(); PlaySound("mine-explosion"); } });
            }
            await Task.Delay(120, token); await Dispatcher.InvokeAsync(() => ShowEndOverlay(false));
        }
        catch (OperationCanceledException) { }
    }
    private void ShowEndOverlay(bool won)
    {
        if (_modal?.Parent is Panel parent) parent.Children.Remove(_modal); _modal = null;
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
        panel.Children.Add(TextBlock(won ? "雷区清除" : "本局结束", 19, _text, true));
        panel.Children.Add(TextBlock(won ? $"用时 {ElapsedSeconds()} 秒 · 揭开 { _state.RevealedSafe } 个安全格" : "已显示全部雷区，可立即开始新局。", 11, _secondary));
        if (_newlyUnlockedAchievements.Count > 0)
            panel.Children.Add(TextBlock($"新成就：{string.Join("、", _newlyUnlockedAchievements)}", 12, _accent, true));
        panel.Children.Add(Button("再来一局", () => NewGame(true)));
        _modal = new Border { Background = new SolidColorBrush(Color.FromArgb(235, _surface is SolidColorBrush s ? s.Color.R : (byte)245, _surface is SolidColorBrush s2 ? s2.Color.G : (byte)248, _surface is SolidColorBrush s3 ? s3.Color.B : (byte)246)),
            BorderBrush = won ? BrushHex("#4DA884") : BrushHex("#CF645D"), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(15), Padding = new Thickness(20),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = panel };
        _modal.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 2, Opacity = .20 };
        Grid.SetRow(_modal, 3); _root.Children.Add(_modal); _modal.Opacity = SystemParameters.ClientAreaAnimation ? 0 : 1;
        if (SystemParameters.ClientAreaAnimation) _modal.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
    }

    private List<string> RecordGameStatistics(bool won)
    {
        var stats = _saved.Statistics ??= new();
        var seconds = ElapsedSeconds();
        stats.GamesPlayed++;
        if (won)
        {
            stats.Wins++;
            if (!stats.BestWinSeconds.TryGetValue(_difficultyId, out var best) || seconds < best)
                stats.BestWinSeconds[_difficultyId] = seconds;
            if (_difficultyId is ("beginner" or "intermediate" or "expert") && !_gameUsedAssistance)
                stats.NoAssistWins++;
            stats.CurrentWinStreak++;
            stats.LongestWinStreak = Math.Max(stats.LongestWinStreak, stats.CurrentWinStreak);
        }
        else
        {
            stats.Losses++;
            stats.CurrentWinStreak = 0;
        }
        stats.TotalSeconds = Math.Min(long.MaxValue - seconds, stats.TotalSeconds) + seconds;
        return UnlockAchievements(stats);
    }

    private static bool HasBestWithin(GameStatistics stats, string difficulty, int limitSeconds) =>
        stats.BestWinSeconds.TryGetValue(difficulty, out var best) && best <= limitSeconds;

    private static List<string> UnlockAchievements(GameStatistics stats)
    {
        stats.UnlockedAchievements ??= new(StringComparer.Ordinal);
        var newlyUnlocked = new List<string>();
        foreach (var achievement in Achievements)
            if (achievement.IsUnlocked(stats) && stats.UnlockedAchievements.Add(achievement.Id))
                newlyUnlocked.Add(achievement.Name);
        return newlyUnlocked;
    }

    private void ShowStatistics()
    {
        var stats = _saved.Statistics ??= new();
        if (UnlockAchievements(stats).Count > 0) Persist();
        var panel = new StackPanel { MinWidth = 330, Margin = new Thickness(4) };
        panel.Children.Add(TextBlock("扫雷战绩与成就", 18, _text, true));
        panel.Children.Add(TextBlock("仅统计已结束的对局；数据保存在本机。", 11, _muted));
        panel.Children.Add(TextBlock($"完成对局  {stats.GamesPlayed}　　胜利  {stats.Wins}　　失败  {stats.Losses}", 13, _text));
        var rate = stats.GamesPlayed == 0 ? 0 : Math.Round(stats.Wins * 100d / stats.GamesPlayed);
        var average = stats.GamesPlayed == 0 ? 0 : (int)Math.Round((double)stats.TotalSeconds / stats.GamesPlayed);
        panel.Children.Add(TextBlock($"胜率  {rate:0}%　　平均用时  {average} 秒", 12, _secondary));
        panel.Children.Add(TextBlock($"最长连胜  {stats.LongestWinStreak}　　各难度最快胜利", 13, _text, true));
        foreach (var preset in Presets.Where(p => p.Id != "custom"))
        {
            var best = stats.BestWinSeconds.TryGetValue(preset.Id, out var seconds) ? $"{seconds} 秒" : "暂无记录";
            panel.Children.Add(TextBlock($"{preset.Name}　{best}", 12, _secondary));
        }
        panel.Children.Add(TextBlock($"成就  {stats.UnlockedAchievements.Count} / {Achievements.Length}", 13, _text, true));
        var achievementList = new StackPanel();
        foreach (var achievement in Achievements)
        {
            var unlocked = stats.UnlockedAchievements.Contains(achievement.Id);
            var row = new StackPanel { Margin = new Thickness(0, 3, 0, 3) };
            row.Children.Add(TextBlock($"{(unlocked ? "✓" : "○")}  {achievement.Name}　{(unlocked ? "已获得" : "未解锁")}", 12,
                unlocked ? _accent : _secondary, unlocked));
            row.Children.Add(TextBlock(achievement.Detail, 10, unlocked ? _secondary : _muted));
            achievementList.Children.Add(row);
        }
        var scroll = new ScrollViewer { Content = achievementList, MaxHeight = 245, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        panel.Children.Add(scroll);
        if (stats.GamesPlayed == 0) panel.Children.Add(TextBlock("完成第一局后，这里会显示你的本机战绩。", 11, _muted));
        var buttonRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        buttonRow.Children.Add(Button("关闭", CloseModal)); panel.Children.Add(buttonRow);
        ShowModal(panel);
    }

    private void ToggleSound()
    {
        _soundEnabled = !_soundEnabled; _saved.Sound = _soundEnabled; _soundButton.Content = _soundEnabled ? "音效：开" : "音效：关"; Persist(); if (_soundEnabled) PlaySound("toggle");
    }
    private void ToggleCheat()
    {
        if (_cheatArmed && !_cheatConfirmed) { _cheatArmed = false; _saved.PendingCheat = false; _saved.CheatPoints++; _hoverCandidates.Clear(); _message.Text = "外挂已取消，点数已退还。"; }
        else
        {
            if (!_engine.Generated || _state.Phase != MinePhase.Playing) { _message.Text = "先揭开一格后才能启用外挂提示。"; return; }
            if (_saved.CheatPoints <= 0) { _message.Text = "外挂点数不足，请先完成点数任务。"; return; }
            if (_teachingArmed) { _teachingArmed = false; UnlockTeaching(); }
            _gameUsedAssistance = true; _saved.CheatPoints--; _saved.PendingCheat = true; _cheatArmed = true; _cheatConfirmed = false;
            _message.Text = "已暂扣 1 点：悬停显示 3×3 候选，按中键确认安全解；确认前可取消退款。";
        }
        UpdateHeader(); UpdatePoints(); Persist();
    }
    private void ToggleTeaching()
    {
        if (_teachingArmed)
        {
            _teachingArmed = false;
            UnlockTeaching();
            _hoverCandidates.Clear();
            _lastTeachHover = null;
            _message.Text = "教学模式已关闭。";
        }
        else
        {
            if (_state.Phase != MinePhase.Playing || !_engine.Generated) { _message.Text = "先揭开一格，再开启教学模式。"; return; }
            if (_cheatArmed && !_cheatConfirmed) { _saved.CheatPoints++; _saved.PendingCheat = false; _cheatArmed = false; }
            _gameUsedAssistance = true; _teachingArmed = true; _teachingLocked = false; _hoverCandidates.Clear(); _message.Text = "教学已开启：移动到目标格，再按中键锁定概率；再次按中键解除。";
        }
        _teachButton.Content = _teachingArmed ? "关闭教学" : "开启教学"; UpdateCells(); UpdatePoints(); Persist();
    }
    private void UpdateHeader()
    {
        _cheatButton.Content = _cheatArmed ? "取消外挂" : "外挂"; _teachButton.Content = _teachingArmed ? "关闭教学" : "开启教学";
        _soundButton.Content = _soundEnabled ? "音效：开" : "音效：关";
    }
    private void UpdatePoints() => _pointsText.Text = $"外挂点数 {_saved.CheatPoints}";
    private int ElapsedSeconds() => _engine.StartedAt is null ? 0 : (int)Math.Max(0, ((_engine.FinishedAt ?? DateTimeOffset.Now) - _engine.StartedAt.Value).TotalSeconds);
    private void UpdateTimer() { _timerText.Text = Math.Min(999, ElapsedSeconds()).ToString("000"); }

    private void OpenTask()
    {
        if (_saved.TaskStatus is not ("active" or "complete")) AssignTask();
        var preset = Presets.First(p => p.Id == _saved.TaskDifficulty);
        var complete = _saved.TaskStatus == "complete";
        var panel = new StackPanel { MinWidth = 310 };
        panel.Children.Add(TextBlock("外挂点数任务", 17, _text, true));
        panel.Children.Add(TextBlock(complete ? $"已完成{preset.Name}无外挂通关。" : $"目标：无外挂通过{preset.Name}难度", 13, _text, true));
        panel.Children.Add(TextBlock(complete ? $"奖励 {preset.Reward} 点已入账。" : $"奖励 {preset.Reward} 点 · 难度抽取权重 6:3:1", 11, _secondary));
        panel.Children.Add(TextBlock(_taskRunCheated ? "本次任务已使用外挂；重试可重新挑战。" : _taskAttemptStarted ? "挑战进行中：必须指定难度且不能使用外挂。" : "开始挑战后，在指定难度获胜即可领取奖励。", 10, _muted));
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(Button("关闭", () => CloseModal())); row.Children.Add(Button(complete ? "获取下一项任务" : _taskRunCheated || _taskAttemptStarted ? "重新开始挑战" : "开始挑战", () => StartTask())); panel.Children.Add(row);
        ShowModal(panel);
    }
    private void AssignTask()
    {
        var roll = Random.Shared.Next(10); var p = roll < 6 ? Presets[0] : roll < 9 ? Presets[1] : Presets[2];
        _saved.TaskDifficulty = p.Id; _saved.TaskReward = p.Reward; _saved.TaskStatus = "active"; _taskRunCheated = _taskAttemptStarted = false; Persist();
    }
    private void StartTask()
    {
        if (_saved.TaskStatus == "complete") AssignTask();
        _taskAttemptStarted = true; _taskRunCheated = false; _difficultyId = _saved.TaskDifficulty!;
        _difficulty.SelectedIndex = Array.FindIndex(Presets, p => p.Id == _difficultyId); _customPanel.Visibility = Visibility.Collapsed; CloseModal();
        NewGame(false); _message.Text = $"任务开始：无外挂通过{Presets.First(p => p.Id == _difficultyId).Name}难度。";
    }
    private void CompleteTask()
    {
        if (!_taskAttemptStarted || _saved.TaskStatus != "active") return;
        if (_difficultyId != _saved.TaskDifficulty) { _message.Text = "本局获胜，但难度与任务要求不符。"; return; }
        if (_taskRunCheated) { _message.Text = "本局获胜，但使用过外挂；可重新挑战任务。"; return; }
        _saved.CheatPoints += _saved.TaskReward; _saved.TaskStatus = "complete"; _taskAttemptStarted = false; Persist(); UpdatePoints();
        _message.Text = $"任务完成，获得 {_saved.TaskReward} 点外挂点数。";
    }
    private void ShowModal(UIElement content)
    {
        CloseModal(); var shade = new Grid { Background = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)) };
        var card = new Border { Background = _surface, BorderBrush = _line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(16),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = content };
        shade.Children.Add(card); _modal = new Border { Child = shade }; Grid.SetRowSpan(_modal, 5); Panel.SetZIndex(_modal, 20); _root.Children.Add(_modal);
    }
    private void CloseModal() { if (_modal is not null) _root.Children.Remove(_modal); _modal = null; }

    private void PlaySound(string kind, bool force = false)
    {
        if (!_soundEnabled && !force || _disposed) return;
        try
        {
            var samples = new List<(double Hz, double End, double Delay, double Duration, double Amplitude)>(); var duration = .18;
            switch (kind)
            {
                case "won": samples.AddRange(new[] { 523d, 659d, 784d, 1047d }.Select((hz, i) => (hz, hz * 1.015, i * .09, .14, .15))); duration = .52; break;
                case "lost": samples.Add((280, 115, 0, .32, .23)); samples.Add((185, 82, .09, .38, .18)); duration = .5; break;
                case "mine-explosion": samples.Add((245, 96, 0, .22, .14)); samples.Add((138, 62, .045, .28, .1)); duration = .42; break;
                case "mark": samples.Add((680, 850, 0, .09, .17)); break;
                case "chord": samples.Add((480, 720, 0, .11, .15)); samples.Add((720, 950, .05, .12, .12)); duration = .22; break;
                case "restart": samples.Add((360, 540, 0, .11, .17)); break;
                case "toggle": samples.Add((540, 720, 0, .11, .17)); break;
                default: samples.Add((460, 620, 0, .09, .14)); break;
            }
            var bytes = Synthesize(samples, duration, kind is "lost" or "mine-explosion"); var stream = new MemoryStream(bytes); _soundStreams.Add(stream);
            _soundPlayer?.Stop(); _soundPlayer?.Dispose(); _soundPlayer = new SoundPlayer(stream); _soundPlayer.Load(); _soundPlayer.Play();
        }
        catch { }
    }
    private static byte[] Synthesize(IReadOnlyList<(double Hz, double End, double Delay, double Duration, double Amplitude)> tones, double seconds, bool noise)
    {
        const int rate = 22050; var count = (int)(rate * seconds); using var output = new MemoryStream(); using var writer = new BinaryWriter(output);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + count * 2); writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(rate); writer.Write(rate * 2); writer.Write((short)2); writer.Write((short)16); writer.Write(System.Text.Encoding.ASCII.GetBytes("data")); writer.Write(count * 2);
        var random = new Random(); double lowNoise = 0;
        for (var i = 0; i < count; i++)
        {
            var t = (double)i / rate; double value = 0;
            foreach (var tone in tones) if (t >= tone.Delay && t <= tone.Delay + tone.Duration)
            {
                var local = t - tone.Delay; var progress = local / tone.Duration; var envelope = Math.Min(1, local / .012) * Math.Max(0, 1 - progress);
                var hz = tone.Hz * Math.Pow(tone.End / tone.Hz, progress); value += Math.Sin(2 * Math.PI * hz * local) * tone.Amplitude * envelope;
            }
            if (noise)
            {
                var envelope = Math.Max(0, 1 - t / seconds); var sample = random.NextDouble() * 2 - 1;
                lowNoise = lowNoise * .94 + sample * .06;
                value += (sample * .07 + lowNoise * .35) * envelope * envelope;
                value += Math.Sin(2 * Math.PI * (72 - 34 * t / seconds) * t) * .16 * envelope;
            }
            writer.Write((short)(Math.Clamp(value, -1, 1) * short.MaxValue));
        }
        return output.ToArray();
    }
    private void TouchHoldTick(object? sender, EventArgs e)
    {
        _touchHold.Stop(); if (_touchButton?.Tag is int index) { _suppressTouchClick = true; CellMark(index); }
    }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true; _timer.Stop(); _touchHold.Stop(); _teachHideTimer.Stop(); _lossSequence?.Cancel(); _lossSequence?.Dispose(); _soundPlayer?.Stop(); _soundPlayer?.Dispose();
        foreach (var stream in _soundStreams) stream.Dispose(); _soundStreams.Clear();
    }

    public void ApplyPalette(Brush background, Brush surface, Brush line, Brush accent, Brush text, Brush secondary, Brush muted)
    {
        var oldText = _text; var oldSecondary = _secondary; var oldMuted = _muted;
        _background = background; _surface = surface; _line = line; _accent = accent; _text = text; _secondary = secondary; _muted = muted;
        Background = _background; _root.Background = _background;
        foreach (var element in Descendants(_root))
        {
            if (element is Button button) { button.Background = _surface; button.Foreground = _text; button.BorderBrush = _line; }
            if (element is TextBlock label)
            {
                if (ReferenceEquals(label.Foreground, oldText)) label.Foreground = _text;
                else if (ReferenceEquals(label.Foreground, oldSecondary)) label.Foreground = _secondary;
                else if (ReferenceEquals(label.Foreground, oldMuted)) label.Foreground = _muted;
            }
        }
        _teachCard.BorderBrush = _line;
        _teachCard.Background = Mix(_surface, _background, IsLight(_surface) ? .35 : .2);
        _readoutCard.Background = Mix(_surface, _background, .36); _readoutCard.BorderBrush = _line;
        _boardFrame.Background = Mix(_background, _surface, IsLight(_background) ? .55 : .42);
        _boardFrame.BorderBrush = Mix(_line, _accent, .16);
        ApplyDifficultyStyle(); RenderBoard(); UpdateHeader();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++) { var child = VisualTreeHelper.GetChild(root, i); yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
}
