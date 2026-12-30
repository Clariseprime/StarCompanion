using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Media;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Games.DinoJump;

internal sealed class DinoJumpView : UserControl, IDisposable
{
    private enum GamePhase { Ready, Running, Over }
    private sealed class Cloud
    {
        public required double X { get; init; }
        public required double Y { get; init; }
        public required double Speed { get; init; }
    }
    private sealed class Obstacle
    {
        public required BitmapSource Sprite { get; init; }
        public required double Width { get; init; }
        public required double Height { get; init; }
        public required double Top { get; init; }
        public bool IsBird { get; init; }
        public double X { get; set; }
    }
    private sealed class GameScene(DinoJumpView owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);
            owner.DrawWorld(drawingContext);
        }
    }

    private const double WorldWidth = 960, WorldHeight = 280, GroundY = 220;
    private const double PlayerX = 132, PlayerWidth = 44, PlayerHeight = 47, DuckWidth = 59, DuckHeight = 25;
    private const double Gravity = 1650, JumpVelocity = -590;
    private static readonly BitmapSource DinoRun1 = LoadSprite("dino-run-1.png");
    private static readonly BitmapSource DinoRun2 = LoadSprite("dino-run-2.png");
    private static readonly BitmapSource DinoCrashed = LoadSprite("dino-crashed.png");
    private static readonly BitmapSource DinoDuck1 = LoadDuckSprite("dino-duck-1.png");
    private static readonly BitmapSource DinoDuck2 = LoadDuckSprite("dino-duck-2.png");
    private static readonly BitmapSource CactusSmall = LoadSprite("cactus-small.png");
    private static readonly BitmapSource CactusLarge = LoadSprite("cactus-large.png");
    private static readonly BitmapSource Pterodactyl1 = LoadSprite("pterodactyl-1.png");
    private static readonly BitmapSource Pterodactyl2 = LoadSprite("pterodactyl-2.png");
    private static readonly BitmapSource CloudSprite = LoadSprite("cloud.png");
    private static readonly BitmapSource HorizonSprite = LoadSprite("horizon.png");
    private static readonly BitmapSource GameOverSprite = LoadSprite("game-over.png");
    private readonly SoundPlayer _jumpSound = CreateTone(510, 850, 110, .17);
    private readonly SoundPlayer _duckSound = CreateTone(300, 180, 75, .11);
    private readonly SoundPlayer _scoreSound = CreateTone(880, 1320, 125, .14);
    private readonly SoundPlayer _crashSound = CreateTone(240, 75, 220, .19);
    private readonly string _recordPath;
    private readonly Action _back;
    private readonly Func<string, Action, Button> _actionButtonFactory;
    private readonly Brush _surface, _line, _text, _secondary, _muted;
    private readonly FontFamily _font;
    private readonly Canvas _world = new() { Width = WorldWidth, Height = WorldHeight, ClipToBounds = true };
    private readonly GameScene _scene;
    private readonly TextBlock _scoreText, _bestText, _message, _overlayTitle, _overlayDetail;
    private readonly Image _gameOverImage;
    private readonly Button _overlayButton;
    private readonly Random _random = new();
    private readonly List<Obstacle> _obstacles = [];
    private readonly List<Cloud> _clouds = [];
    private readonly Border _overlay;
    private GamePhase _phase;
    private long _lastTick;
    private double _playerY, _playerVelocity, _distance, _groundOffset;
    private int _score, _best;
    private bool _disposed;
    private bool _renderingAttached;
    private bool _downHeld;
    private Window? _hostWindow;

    public DinoJumpView(string dataDirectory, Action back, Brush surface, Brush line,
        Brush text, Brush secondary, Brush muted, FontFamily font,
        Func<string, Action, Button> actionButtonFactory)
    {
        _recordPath = System.IO.Path.Combine(dataDirectory, "star-jump-record.json");
        _back = back;
        _actionButtonFactory = actionButtonFactory;
        _surface = surface; _line = line;
        _text = text; _secondary = secondary; _muted = muted; _font = font;
        _scene = new GameScene(this) { Width = WorldWidth, Height = WorldHeight, IsHitTestVisible = false };
        RenderOptions.SetBitmapScalingMode(_scene, BitmapScalingMode.NearestNeighbor);
        _best = LoadRecord();
        Focusable = true; IsTabStop = true; FocusVisualStyle = null; Background = Brushes.Transparent;
        PreviewGotKeyboardFocus += SuppressKeyboardFocusVisual;
        _scoreText = Label("00000", 19, _text, true);
        _bestText = Label($"最佳 {_best:00000}", 12, _secondary);
        _message = Label("按 空格 / W / ↑ 跳跃，按住 S / ↓ 下蹲。", 11, _muted);
        _overlayTitle = Label("准备出发", 21, _text, true);
        _overlayDetail = Label("空格 / W / ↑ 跳跃，按住 S / ↓ 下蹲。", 12, _secondary);
        _gameOverImage = new Image { Source = GameOverSprite, Width = GameOverSprite.PixelWidth,
            Height = GameOverSprite.PixelHeight, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(_gameOverImage, BitmapScalingMode.NearestNeighbor);
        _overlayButton = _actionButtonFactory("开始游戏", StartGame);
        _overlay = BuildOverlay();

        BuildPage();
        PreviewKeyDown += HandleKeyDown;
        PreviewKeyUp += HandleKeyUp;
        LostKeyboardFocus += OnLostKeyboardFocus;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnIsVisibleChanged;
        ResetWorld();
    }

    private void BuildPage()
    {
        var root = new Grid { Margin = new Thickness(12, 6, 12, 8) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var heading = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        var backButton = _actionButtonFactory("‹  返回星枢", _back);
        backButton.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(backButton, 0); heading.Children.Add(backButton);
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(Label("小恐龙跳一跳", 20, _text, true));
        title.Children.Add(Label("V0.1 · 单人离线 · 记录保存在本机", 11, _muted));
        Grid.SetColumn(title, 1); heading.Children.Add(title);
        root.Children.Add(heading);

        var toolbar = new Border
        {
            Background = _surface, BorderBrush = _line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13), Padding = new Thickness(12, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 9)
        };
        var toolbarRow = new Grid();
        toolbarRow.ColumnDefinitions.Add(new ColumnDefinition());
        toolbarRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var scoreRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        scoreRow.Children.Add(Label("距离", 10, _muted));
        _scoreText.Margin = new Thickness(9, 0, 18, 0); scoreRow.Children.Add(_scoreText);
        scoreRow.Children.Add(_bestText);
        Grid.SetColumn(scoreRow, 0); toolbarRow.Children.Add(scoreRow);
        var restart = _actionButtonFactory("重新开始", StartGame);
        Grid.SetColumn(restart, 1); toolbarRow.Children.Add(restart);
        toolbar.Child = toolbarRow; Grid.SetRow(toolbar, 1); root.Children.Add(toolbar);

        var playfield = new Border
        {
            Background = Brushes.White, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = _world }
        };
        _world.MouseLeftButtonDown += (_, e) =>
        {
            Focus();
            if (_phase == GamePhase.Running) Jump(); else StartGame();
            e.Handled = true;
        };
        Grid.SetRow(playfield, 2); root.Children.Add(playfield);

        _message.Margin = new Thickness(4, 7, 4, 0);
        Grid.SetRow(_message, 3); root.Children.Add(_message);
        Content = root;
    }

    private void BuildWorld()
    {
        _world.Children.Clear(); _obstacles.Clear(); _clouds.Clear();
        for (var i = 0; i < 7; i++)
        {
            _clouds.Add(new Cloud { X = _random.NextDouble() * WorldWidth, Y = 28 + _random.NextDouble() * 105,
                Speed = .08 + _random.NextDouble() * .08 });
        }
        Canvas.SetLeft(_scene, 0); Canvas.SetTop(_scene, 0); _world.Children.Add(_scene);
        Canvas.SetLeft(_overlay, (WorldWidth - _overlay.Width) / 2); Canvas.SetTop(_overlay, 48);
        _world.Children.Add(_overlay);
        _scene.InvalidateVisual();
    }

    private Border BuildOverlay()
    {
        var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _gameOverImage.HorizontalAlignment = HorizontalAlignment.Center;
        _gameOverImage.Margin = new Thickness(0, 0, 0, 8);
        _overlayTitle.HorizontalAlignment = HorizontalAlignment.Center;
        _overlayDetail.HorizontalAlignment = HorizontalAlignment.Center;
        _overlayDetail.Margin = new Thickness(0, 3, 0, 8);
        _overlayButton.HorizontalAlignment = HorizontalAlignment.Center;
        content.Children.Add(_gameOverImage); content.Children.Add(_overlayTitle);
        content.Children.Add(_overlayDetail); content.Children.Add(_overlayButton);
        var overlay = new Border
        {
            Width = 330, MinHeight = 90,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Child = content
        };
        Canvas.SetLeft(overlay, (WorldWidth - 330) / 2); Canvas.SetTop(overlay, 48);
        return overlay;
    }

    private void ResetWorld()
    {
        StopRendering(); _phase = GamePhase.Ready; _playerY = _playerVelocity = _distance = _groundOffset = 0; _score = 0;
        BuildWorld(); UpdateScore();
        _overlayTitle.Text = "准备出发"; _overlayDetail.Text = "跳过障碍，看看能跑多远。";
        _gameOverImage.Visibility = Visibility.Collapsed; _overlayTitle.Visibility = Visibility.Visible;
        SetRestartButtonLabel(false); _overlay.Visibility = Visibility.Visible;
        _message.Text = "空格 / W / ↑ 跳跃 · 按住 S / ↓ 下蹲 · 点击场地开始";
    }

    private void StartGame()
    {
        StopRendering(); _phase = GamePhase.Running; _playerY = _playerVelocity = _distance = _groundOffset = 0; _score = 0;
        _obstacles.Clear(); _overlay.Visibility = Visibility.Collapsed;
        _downHeld = false;
        _message.Text = "空格 / W / ↑ 跳跃 · 按住 S / ↓ 下蹲";
        UpdateScore(); _scene.InvalidateVisual();
        Focus(); UpdateRenderingSubscription();
    }

    private void Tick(object? sender, EventArgs e)
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var dt = Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(_lastTick, now).TotalSeconds, 0, .05);
        _lastTick = now;
        var speed = 300 + Math.Min(180, _score * .65);
        _distance += speed * dt;
        var newScore = (int)(_distance / 10);
        if (newScore != _score)
        {
            var oldScore = _score; _score = newScore; UpdateScore();
            if (_score / 100 > oldScore / 100) PlaySound(_scoreSound);
        }

        _playerY += _playerVelocity * dt; _playerVelocity += Gravity * dt;
        if (_downHeld && _playerY < 0) _playerVelocity = Math.Max(_playerVelocity, 420);
        if (_playerY > 0) { _playerY = 0; _playerVelocity = 0; }
        _groundOffset = (_groundOffset + speed * dt) % HorizonSprite.PixelWidth;

        if (_obstacles.Count == 0 || _obstacles[^1].X < WorldWidth - 450 - _random.Next(0, 240)) AddObstacle();
        for (var i = _obstacles.Count - 1; i >= 0; i--)
        {
            var obstacle = _obstacles[i]; obstacle.X -= speed * dt;
            if (obstacle.X + obstacle.Width < 0)
            {
                _obstacles.RemoveAt(i); continue;
            }
            if (Hits(obstacle)) { EndGame(); return; }
        }
        _scene.InvalidateVisual();
    }

    private void AddObstacle()
    {
        if (_score >= 300 && _random.NextDouble() < .24)
        {
            var frame = _random.Next(2) == 0 ? Pterodactyl1 : Pterodactyl2;
            var height = (double)frame.PixelHeight;
            _obstacles.Add(new Obstacle { Sprite = frame, Width = frame.PixelWidth, Height = height,
                Top = GroundY - 75 + _random.Next(0, 9), IsBird = true, X = WorldWidth });
            return;
        }

        var cactus = _random.Next(3) == 0 ? CactusLarge : CactusSmall;
        _obstacles.Add(new Obstacle { Sprite = cactus, Width = cactus.PixelWidth, Height = cactus.PixelHeight,
            Top = GroundY - cactus.PixelHeight, X = WorldWidth });
    }

    private void DrawWorld(DrawingContext context)
    {
        context.DrawRectangle(Brushes.White, null, new Rect(0, 0, WorldWidth, WorldHeight));
        foreach (var cloud in _clouds)
        {
            var x = cloud.X - _distance * cloud.Speed % WorldWidth;
            if (x < -CloudSprite.PixelWidth) x += WorldWidth;
            context.DrawImage(CloudSprite, new Rect(x, cloud.Y, CloudSprite.PixelWidth, CloudSprite.PixelHeight));
        }

        for (var x = -_groundOffset; x < WorldWidth; x += HorizonSprite.PixelWidth)
            context.DrawImage(HorizonSprite, new Rect(x, GroundY - 5, HorizonSprite.PixelWidth, HorizonSprite.PixelHeight));

        var ducking = _phase == GamePhase.Running && _downHeld && _playerY == 0;
        var playerWidth = ducking ? DuckWidth : PlayerWidth;
        var playerHeight = ducking ? DuckHeight : PlayerHeight;
        var playerTop = GroundY - playerHeight + _playerY;
        var frame = (int)(_distance / 38) & 1;
        var playerSprite = _phase == GamePhase.Over ? DinoCrashed
            : ducking ? (frame == 0 ? DinoDuck1 : DinoDuck2)
            : _playerY < 0 || frame == 0 ? DinoRun1 : DinoRun2;
        context.DrawImage(playerSprite, new Rect(PlayerX, playerTop, playerWidth, playerHeight));

        foreach (var obstacle in _obstacles)
        {
            var sprite = obstacle.IsBird && ((int)(_distance / 22) & 1) == 0
                ? Pterodactyl1 : obstacle.Sprite;
            context.DrawImage(sprite, new Rect(obstacle.X, obstacle.Top, obstacle.Width, obstacle.Height));
        }
    }

    private bool Hits(Obstacle obstacle)
    {
        var ducking = _downHeld && _playerY == 0;
        var playerTop = ducking ? GroundY - DuckHeight : GroundY - PlayerHeight + _playerY;
        var playerBox = ducking
            ? new Rect(PlayerX + 1, playerTop, DuckWidth - 4, DuckHeight)
            : new Rect(PlayerX + 6, playerTop + 5, PlayerWidth - 12, PlayerHeight - 8);
        return playerBox
            .IntersectsWith(new Rect(obstacle.X + 3, obstacle.Top + 3, obstacle.Width - 6, obstacle.Height - 4));
    }

    private void Jump()
    {
        if (_phase == GamePhase.Ready) { StartGame(); return; }
        if (_phase == GamePhase.Running && _playerY == 0)
        {
            _downHeld = false; _playerVelocity = JumpVelocity; PlaySound(_jumpSound);
        }
    }

    private void HandleKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.S)
        {
            if (_phase == GamePhase.Running && !_downHeld)
            {
                _downHeld = true; PlaySound(_duckSound);
                if (_playerY < 0) _playerVelocity = Math.Max(_playerVelocity, 420);
                _scene.InvalidateVisual();
            }
            e.Handled = true; return;
        }

        if (e.Key is Key.Space or Key.Up or Key.W)
        {
            if (_phase != GamePhase.Running) StartGame(); else Jump();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _phase == GamePhase.Over) { StartGame(); e.Handled = true; }
    }

    private void HandleKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.S)) return;
        _downHeld = false; _scene.InvalidateVisual(); e.Handled = true;
    }

    private void OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_downHeld) { _downHeld = false; _scene.InvalidateVisual(); }
    }

    private void EndGame()
    {
        StopRendering(); _phase = GamePhase.Over; _downHeld = false; PlaySound(_crashSound);
        _scene.InvalidateVisual();
        if (_score > _best) { _best = _score; _bestText.Text = $"最佳 {_best:00000}"; SaveRecord(); }
        _overlayTitle.Visibility = Visibility.Collapsed; _gameOverImage.Visibility = Visibility.Visible;
        _overlayDetail.Text = $"本次 {_score:00000}　·　最佳 {_best:00000}";
        SetRestartButtonLabel(true); _overlay.Visibility = Visibility.Visible;
        _message.Text = "双击上方「重新开始」可快速重开，也可按 Enter / 空格。";
    }

    private void UpdateScore() => _scoreText.Text = _score.ToString("00000");
    private int LoadRecord()
    {
        try
        {
            if (!File.Exists(_recordPath)) return 0;
            var record = JsonSerializer.Deserialize<Record>(UserDataProtection.ReadAllText(_recordPath));
            return record?.SchemaVersion == 1 ? Math.Max(0, record.Best) : 0;
        }
        catch { return 0; }
    }

    private void SaveRecord()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_recordPath)!);
            UserDataProtection.WriteAllText(_recordPath, JsonSerializer.Serialize(new Record { Best = _best }));
        }
        catch { _message.Text = "新纪录未能保存到本机数据目录。"; }
    }

    private static SoundPlayer CreateTone(double startFrequency, double endFrequency, int durationMs, double volume)
    {
        const int sampleRate = 22050;
        var sampleCount = sampleRate * durationMs / 1000;
        var dataLength = sampleCount * sizeof(short);
        var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + dataLength);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
            writer.Write((short)1); writer.Write((short)1); writer.Write(sampleRate);
            writer.Write(sampleRate * sizeof(short)); writer.Write((short)sizeof(short)); writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(dataLength);
            var phase = 0d;
            for (var i = 0; i < sampleCount; i++)
            {
                var progress = i / (double)sampleCount;
                var frequency = startFrequency + (endFrequency - startFrequency) * progress;
                phase += 2 * Math.PI * frequency / sampleRate;
                var attack = Math.Min(1, i / (sampleRate * .008));
                var release = Math.Min(1, (sampleCount - i) / (sampleRate * .035));
                writer.Write((short)(Math.Sin(phase) * volume * attack * release * short.MaxValue));
            }
        }
        stream.Position = 0;
        var player = new SoundPlayer(stream);
        player.Load();
        return player;
    }

    private static void PlaySound(SoundPlayer sound)
    {
        try { sound.Play(); }
        catch { /* Audio is optional; playback failure must not interrupt a game. */ }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hostWindow = Window.GetWindow(this);
        if (_hostWindow is not null) _hostWindow.StateChanged += OnHostWindowStateChanged;
        Focus();
        UpdateRenderingSubscription();
    }
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        StopRendering();
        if (_hostWindow is not null) _hostWindow.StateChanged -= OnHostWindowStateChanged;
        _hostWindow = null;
    }

    private void OnHostWindowStateChanged(object? sender, EventArgs e) => UpdateRenderingSubscription();
    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateRenderingSubscription();

    private void UpdateRenderingSubscription()
    {
        if (_phase == GamePhase.Running && IsLoaded && IsVisible && _hostWindow?.WindowState != WindowState.Minimized && !_disposed)
        {
            if (_renderingAttached) return;
            _lastTick = System.Diagnostics.Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += Tick;
            _renderingAttached = true;
        }
        else StopRendering();
    }

    private void StopRendering()
    {
        if (!_renderingAttached) return;
        CompositionTarget.Rendering -= Tick;
        _renderingAttached = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; StopRendering();
        _jumpSound.Dispose(); _duckSound.Dispose(); _scoreSound.Dispose(); _crashSound.Dispose();
        if (_hostWindow is not null) _hostWindow.StateChanged -= OnHostWindowStateChanged;
        PreviewKeyDown -= HandleKeyDown; PreviewKeyUp -= HandleKeyUp;
        LostKeyboardFocus -= OnLostKeyboardFocus; PreviewGotKeyboardFocus -= SuppressKeyboardFocusVisual;
        Loaded -= OnLoaded; Unloaded -= OnUnloaded; IsVisibleChanged -= OnIsVisibleChanged;
    }

    private static void SuppressKeyboardFocusVisual(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is Control control) control.FocusVisualStyle = null;
    }

    private TextBlock Label(string text, double size, Brush color, bool bold = false) => new()
    {
        Text = text, FontFamily = _font, FontSize = size, Foreground = color,
        FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
    };

    private void SetRestartButtonLabel(bool showRetry) => _overlayButton.Content = showRetry ? "再来一局" : "开始游戏";

    private static BitmapSource LoadDuckSprite(string fileName)
    {
        var source = new FormatConvertedBitmap(LoadSprite(fileName), PixelFormats.Bgra32, null, 0);
        source.Freeze();
        var stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var blue = pixels[i]; var green = pixels[i + 1]; var red = pixels[i + 2];
            if (pixels[i + 3] == 0 || (red + green + blue) / 3 < 220) continue;
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 0x53;
        }
        var tinted = BitmapSource.Create(source.PixelWidth, source.PixelHeight,
            source.DpiX, source.DpiY, PixelFormats.Bgra32, null, pixels, stride);
        tinted.Freeze();
        return tinted;
    }

    private static BitmapSource LoadSprite(string fileName)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri($"pack://application:,,,/Games/DinoJump/Assets/{fileName}", UriKind.Absolute);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private sealed class Record { public int SchemaVersion { get; set; } = 1; public int Best { get; set; } }
}
