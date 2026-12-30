using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using StarCitizenFleetManager.Services;
using System.Windows.Threading;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private void ClockTimerTick(object? sender, EventArgs e)
    {
        if (!_navigationInProgress) UpdateClock();
    }
    private static System.Windows.Shapes.Path CreateClockHand(double length, double tail, double thickness, Brush stroke, RotateTransform rotation)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(145, 145 - length), false, false);
            context.LineTo(new Point(145, 145), true, false);
            if (tail > 0)
            {
                context.BeginFigure(new Point(145, 145), false, false);
                context.LineTo(new Point(145, 145 + tail), true, false);
            }
        }
        geometry.Freeze();
        return new System.Windows.Shapes.Path
        {
            Width = 290,
            Height = 290,
            Data = geometry,
            Stroke = stroke,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            RenderTransformOrigin = new Point(.5, .5),
            RenderTransform = rotation,
            IsHitTestVisible = false
        };
    }
    private void LoadClockHandPreferences()
    {
        try
        {
            if (!File.Exists(ClockHandsPath)) return;
            using var document = JsonDocument.Parse(UserDataProtection.ReadAllText(ClockHandsPath));
            var root = document.RootElement;
            if (root.TryGetProperty("hour", out var hour)) _showHourHand = hour.GetBoolean();
            if (root.TryGetProperty("minute", out var minute)) _showMinuteHand = minute.GetBoolean();
            if (root.TryGetProperty("second", out var second)) _showSecondHand = second.GetBoolean();
        }
        catch { _showHourHand = _showMinuteHand = _showSecondHand = true; }
    }
    private void SaveClockHandPreferences()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ClockHandsPath)!);
            UserDataProtection.WriteAllText(ClockHandsPath, JsonSerializer.Serialize(new { hour = _showHourHand, minute = _showMinuteHand, second = _showSecondHand }));
        }
        catch { }
    }
    private void SetClockHandVisibility()
    {
        if (_hourHand is not null) _hourHand.Visibility = _showHourHand ? Visibility.Visible : Visibility.Collapsed;
        if (_minuteHand is not null) _minuteHand.Visibility = _showMinuteHand ? Visibility.Visible : Visibility.Collapsed;
        if (_secondHand is not null) _secondHand.Visibility = _showSecondHand ? Visibility.Visible : Visibility.Collapsed;
    }
    private void SetClockHandVisible(string hand, bool visible)
    {
        switch (hand)
        {
            case "hour": _showHourHand = visible; break;
            case "minute": _showMinuteHand = visible; break;
            case "second": _showSecondHand = visible; break;
        }
        SetClockHandVisibility();
        SaveClockHandPreferences();
    }
    private void StartLiveClock()
    {
        _clockTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Stop();
        _clockTimer.Tick -= ClockTimerTick;
        _clockTimer.Tick += ClockTimerTick;
        _clockTimer.Start();
    }
    private void UpdateClock()
    {
        var now = GetBeijingTime();
        var localNow = DateTime.Now;
        if (_clockDigitalText is not null) _clockDigitalText.Text = now.ToString("HH:mm");
        if (_clockDigitalSecondsText is not null) _clockDigitalSecondsText.Text = now.ToString("ss");
        if (_clockTimeText is not null) _clockTimeText.Text = now.ToString("HH:mm");
        if (_clockSecondsText is not null) _clockSecondsText.Text = now.ToString("ss");
        if (_hourHandTransform is not null && _minuteHandTransform is not null && _secondHandTransform is not null)
        {
            var hourAngle = (now.Hour % 12) * 30d + now.Minute * .5d + now.Second / 120d;
            var minuteAngle = now.Minute * 6d + now.Second * .1d;
            var secondAngle = now.Second * 6d;
            var animate = _clockHandsInitialized && !_navigationInProgress;
            SetHandAngle(_hourHandTransform, hourAngle, animate);
            SetHandAngle(_minuteHandTransform, minuteAngle, animate);
            SetHandAngle(_secondHandTransform, secondAngle, animate);
            _clockHandsInitialized = true;
        }
        if (_headerClockText is not null) _headerClockText.Text = localNow.ToString("HH:mm:ss");
        if (_overlayClockText is not null) _overlayClockText.Text = localNow.ToString("HH:mm:ss");
        var date = now.ToString("yyyy年M月d日") + "  星期" + (now.DayOfWeek switch
        {
            DayOfWeek.Monday => "一",
            DayOfWeek.Tuesday => "二",
            DayOfWeek.Wednesday => "三",
            DayOfWeek.Thursday => "四",
            DayOfWeek.Friday => "五",
            DayOfWeek.Saturday => "六",
            _ => "日"
        });
        if (_clockDateText is not null) _clockDateText.Text = date;
        if (_overlayDateText is not null) _overlayDateText.Text = localNow.ToString("yyyy年M月d日");
        RefreshCompanionAnimation();
    }
    private static DateTime GetBeijingTime()
    {
        try { return TimeZoneInfo.ConvertTime(DateTimeOffset.Now, TimeZoneInfo.FindSystemTimeZoneById("China Standard Time")).DateTime; }
        catch { return DateTime.Now; }
    }
    private static void SetHandAngle(RotateTransform hand, double angle, bool animate)
    {
        var from = hand.Angle;
        hand.BeginAnimation(RotateTransform.AngleProperty, null);
        if (!animate)
        {
            hand.Angle = angle;
            return;
        }
        var to = angle;
        while (to < from) to += 360;
        var animation = new DoubleAnimation(from, to, TimeSpan.FromSeconds(1)) { EasingFunction = null };
        Timeline.SetDesiredFrameRate(animation, 120);
        hand.BeginAnimation(RotateTransform.AngleProperty, animation, HandoffBehavior.SnapshotAndReplace);
    }
    private void RefreshGameUsage()
    {
        if (_gameUsageValues.Count == 0) return;
        var now = DateTime.Now;
        SetUsageValue("launches", _gameUsage.LaunchCount.ToString());
        SetUsageValue("total", FormatDuration(_gameUsage.TotalPlayTime(now)));
        SetUsageValue("last", FormatDuration(_gameUsage.LastSessionTime(now)));
        SetUsageValue("average", FormatDuration(_gameUsage.AverageSessionTime()));
        SetUsageValue("longest", FormatDuration(_gameUsage.LongestSessionTime(now)));
        var launch = _gameUsage.LastLaunchAt?.ToString("MM-dd HH:mm") ?? "—";
        var exit = _gameUsage.LastExitAt?.ToString("MM-dd HH:mm") ?? "—";
        SetUsageValue("recent", $"启 {launch} / 退 {exit}");
        if (_gameUsageStatus is not null)
        {
            _gameUsageStatus.Text = _gameUsage.ActiveSession is null
                ? "监测中 · 仅统计管理器运行期间检测到的进程"
                : "游戏运行中 · 已持续 " + FormatDuration(now - _gameUsage.ActiveSession.StartedAt);
        }
    }
    private void SetUsageValue(string key, string value)
    {
        if (_gameUsageValues.TryGetValue(key, out var text)) text.Text = value;
    }
    private static string FormatDuration(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return "0 分钟";
        var totalHours = (int)duration.TotalHours;
        return totalHours > 0 ? $"{totalHours} 小时 {duration.Minutes:00} 分" : $"{duration.Minutes} 分钟";
    }
}
