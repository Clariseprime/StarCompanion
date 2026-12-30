using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace StarCitizenFleetManager.Views;

// One real visual and one scalar clock. No Storyboard target can be cloned away
// from the transform/brush actually displayed by the window.
internal sealed class ClockTransitionSurface : FrameworkElement
{
    internal static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(ClockTransitionSurface),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => ((ClockTransitionSurface)d)._progressChanged((double)e.NewValue)));
    private readonly bool _returning;
    private readonly Point _start, _destination;
    private readonly Brush _orb, _accent;
    private readonly ImageBrush[] _burstFrames;
    private readonly Action<double> _progressChanged;
    private readonly Action<string> _report;
    private TimeSpan? _lastFrame;
    private double _largestGap;
    private double _largestGapAt;
    private int _rendered, _orbFrames, _burstRendered;
    private bool _stopped;
    private long _startedAt, _lastWallFrame;
    private double _largestWallGap;
    private Action? _completed;
    private readonly System.Windows.Threading.DispatcherTimer _frameRequest = new(System.Windows.Threading.DispatcherPriority.Render)
    { Interval = TimeSpan.FromMilliseconds(1000d / 120) };
    internal const double LeaveDurationMs = 400;
    internal const double ReturnDurationMs = 255 + 52 * 1000d / 120 - 120 + 220;
    internal double Progress { get => (double)GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }

    internal ClockTransitionSurface(bool returning, Point start, Point destination, Color accent,
        ImageBrush[] burstFrames, Action<double> progressChanged, Action<string> report)
    {
        _returning = returning; _start = start; _destination = destination;
        _burstFrames = burstFrames; _progressChanged = progressChanged; _report = report;
        _accent = new SolidColorBrush(accent); _accent.Freeze();
        _orb = returning
            ? new RadialGradientBrush(Color.FromArgb(238, 232, 242, 255), Color.FromArgb(220, accent.R, accent.G, accent.B))
            : new RadialGradientBrush(Color.FromArgb(245, accent.R, accent.G, accent.B), Color.FromArgb(70, accent.R, accent.G, accent.B));
        _orb.Freeze();
        IsHitTestVisible = false; UseLayoutRounding = false; SnapsToDevicePixels = false;
        _frameRequest.Tick += (_, _) => InvalidateVisual();
    }

    internal void Start(Action completed)
    {
        _completed = completed;
        CompositionTarget.Rendering += ObserveFrame;
        _frameRequest.Start();
        InvalidateVisual();
    }

    internal void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _frameRequest.Stop();
        CompositionTarget.Rendering -= ObserveFrame;
        _report($"clock-surface {(_returning ? "return" : "leave")} draws={_rendered} orb={_orbFrames} burst={_burstRendered} max-ui-frame-gap-ms={_largestWallGap:F1} max-render-timestamp-gap-ms={_largestGap:F1} gap-at-ms={_largestGapAt:F1}");
    }

    private void ObserveFrame(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs frame || frame.RenderingTime == _lastFrame) return;
        var now = Stopwatch.GetTimestamp();
        if (_startedAt == 0) _startedAt = now;
        if (_lastWallFrame != 0) _largestWallGap = Math.Max(_largestWallGap, Stopwatch.GetElapsedTime(_lastWallFrame, now).TotalMilliseconds);
        _lastWallFrame = now;
        if (_lastFrame is { } previous)
        {
            var gap = (frame.RenderingTime - previous).TotalMilliseconds;
            if (gap > _largestGap) { _largestGap = gap; _largestGapAt = Progress * (_returning ? ReturnDurationMs : LeaveDurationMs); }
        }
        _lastFrame = frame.RenderingTime;
        // WPF presentation timestamps can jump after a costly preparation frame.
        // Anchor motion to the first actual render callback's monotonic wall clock.
        Progress = Math.Clamp(Stopwatch.GetElapsedTime(_startedAt, now).TotalMilliseconds / (_returning ? ReturnDurationMs : LeaveDurationMs), 0, 1);
        // The first callback has progress zero (the existing local value). It
        // must still request the next frame rather than wait for another page
        // animation's delayed first tick.
        InvalidateVisual();
        if (Progress >= 1)
        {
            Stop();
            if (_completed is { } completed)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, completed);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        var ms = Progress * (_returning ? ReturnDurationMs : LeaveDurationMs);
        var travel = Math.Clamp(_returning ? ms / 255 : (ms - 60) / 260, 0, 1);
        var position = new Point(_start.X + (_destination.X - _start.X) * travel,
            _start.Y + (_destination.Y - _start.Y) * travel);
        var opacity = _returning
            ? Math.Min(Math.Clamp(ms / 45, 0, 1), Math.Clamp((255 - ms) / 35, 0, 1)) * .95
            : Math.Min(Math.Clamp(ms / 60, 0, 1), Math.Clamp((345 - ms) / 40, 0, 1));
        var radius = _returning ? 9 * (.55 + .5 * travel) : 12 * (.18 + .82 * Math.Clamp(ms / 60, 0, 1));
        if (opacity > 0)
        {
            dc.PushOpacity(opacity); dc.DrawEllipse(_orb, null, position, radius, radius); dc.Pop(); _orbFrames++;
        }
        if (_returning && ms >= 255 && ms < 255 + 52 * 1000d / 120)
        {
            var index = Math.Clamp((int)((ms - 255) * 120 / 1000), 0, _burstFrames.Length - 1);
            const double burstScale = 1.4;
            var burstWidth = 272 * burstScale;
            var burstHeight = 96 * burstScale;
            var rect = new Rect(_destination.X - burstWidth / 2, _destination.Y - burstHeight / 2, burstWidth, burstHeight);
            // PushOpacityMask uses the same frozen atlas frame as the original art.
            dc.PushOpacityMask(_burstFrames[index]); dc.DrawRectangle(_accent, null, rect); dc.Pop(); _burstRendered++;
        }
        _rendered++;
    }
}
