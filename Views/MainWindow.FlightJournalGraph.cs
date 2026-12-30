using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private FrameworkElement JournalRouteArrow(bool right, int? order = null)
    {
        var arrow = new Grid { Width = 30, Height = 24, IsHitTestVisible = false,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform(right ? 1 : -1, 1) };
        var geometry = Geometry.Parse("M0,5 L10,5 L10,1 L17,7 L10,13 L10,9 L0,9 Z");
        var glow = new Path { Data = geometry, Fill = Accent, Stroke = Accent, StrokeThickness = 2,
            Width = 18, Height = 14, Margin = new Thickness(6, 5, 6, 5), Opacity = .12,
            Effect = new BlurEffect { Radius = 4 } };
        var core = new Path { Data = geometry, Fill = Accent, Width = 18, Height = 14,
            Margin = new Thickness(6, 5, 6, 5), Opacity = .78 };
        arrow.Children.Add(glow); arrow.Children.Add(core);
        void Breathe(UIElement layer, double from, double to) => layer.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(from, to, TimeSpan.FromSeconds(1.4)) { AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        arrow.Loaded += (_, _) => { Breathe(glow, .12, .36); Breathe(core, .78, 1); };
        arrow.Unloaded += (_, _) => { glow.BeginAnimation(UIElement.OpacityProperty, null); core.BeginAnimation(UIElement.OpacityProperty, null); };
        if (order is null) return arrow;
        // Keep the sequence beside its arrow, never below it on the next arc.
        var marker = new Grid { Width = 48, Height = 24, IsHitTestVisible = false };
        marker.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
        marker.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        var number = Text(order.Value.ToString(), 10, Secondary, true);
        number.TextAlignment = TextAlignment.Center; number.VerticalAlignment = VerticalAlignment.Center;
        marker.Children.Add(new Border { Child = number, Width = 18, Height = 16, Background = Panel,
            CornerRadius = new CornerRadius(5), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(arrow, 1); marker.Children.Add(arrow);
        return marker;
    }
    private ContextMenu JournalMenu(FrameworkElement target)
    {
        var menu = new ContextMenu { Background = Brushes.Transparent, Foreground = Primary, BorderBrush = Brushes.Transparent,
            PlacementTarget = target, Placement = PlacementMode.Bottom, VerticalOffset = 5, MaxHeight = 370,
            MinWidth = 164, Padding = new Thickness(0), BorderThickness = new Thickness(0), HasDropShadow = false,
            FocusVisualStyle = null, SnapsToDevicePixels = true, UseLayoutRounding = true };
        var menuTemplate = new ControlTemplate(typeof(ContextMenu));
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, Panel); frame.SetValue(Border.BorderBrushProperty, Line);
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1)); frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
        frame.SetValue(Border.PaddingProperty, new Thickness(5));
        var menuScroll = new FrameworkElementFactory(typeof(ScrollViewer));
        menuScroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        menuScroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        menuScroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter))); frame.AppendChild(menuScroll);
        menuTemplate.VisualTree = frame; menu.Template = menuTemplate;
        var template = new ControlTemplate(typeof(MenuItem));
        var border = new FrameworkElementFactory(typeof(Border)); border.Name = "Surface";
        border.SetValue(Border.PaddingProperty, new Thickness(11, 7, 11, 7));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        border.SetValue(Border.BackgroundProperty, Panel);
        var caption = new FrameworkElementFactory(typeof(ContentPresenter));
        caption.SetValue(ContentPresenter.ContentSourceProperty, "Header"); border.AppendChild(caption); template.VisualTree = border;
        var hover = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, NavigationHoverBrush(), "Surface")); template.Triggers.Add(hover);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .45)); template.Triggers.Add(disabled);
        var style = new Style(typeof(MenuItem)); style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Primary));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
        style.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold)); menu.ItemContainerStyle = style;
        return menu;
    }
    private ToolTip JournalTooltip(UIElement content)
    {
        // Replace the native chrome, not just its brush: the default WPF tooltip
        // template otherwise leaves a rectangular system-coloured backing panel.
        var template = new ControlTemplate(typeof(ToolTip));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content"); template.VisualTree = presenter;
        return new ToolTip { Content = content, Template = template, Background = Brushes.Transparent,
            Foreground = Primary, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            HasDropShadow = false, MaxWidth = 490, Placement = PlacementMode.MousePoint,
            HorizontalOffset = 12, VerticalOffset = 12, Cursor = System.Windows.Input.Cursors.Arrow };
    }

    private void JournalHover(FrameworkElement target, UIElement content)
    {
        target.ToolTip = JournalTooltip(content);
        target.Cursor = System.Windows.Input.Cursors.Arrow;
        ToolTipService.SetInitialShowDelay(target, App.HoverTipDelayMilliseconds);
        ToolTipService.SetBetweenShowDelay(target, 0);
        ToolTipService.SetShowDuration(target, 60000);
    }

    private FrameworkElement JournalSnapshot(FlightJournalEntry record, IReadOnlyList<int> indices)
    {
        var stack = new StackPanel();
        foreach (var index in indices)
        {
            var e = record.Events[index];
            var caption = $"{e.At.LocalDateTime:HH:mm} · {e.Kind}" + (e.DuringFlight ? "" : " · 后续");
            if (e.DuringFlight)
            {
                var next = record.Events.Skip(index + 1).FirstOrDefault(item => item.DuringFlight);
                var end = next?.At ?? record.EndedAt ?? record.LastObservedAt;
                if (end > e.At) caption += " · 此程 " + JournalDuration((end - e.At).TotalSeconds);
            }
            var header = JournalTag(caption, "#8190A3"); header.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(header);
            var pills = new WrapPanel { Margin = new Thickness(0, 0, 0, 4), MaxWidth = 470 };
            pills.Children.Add(FleetMetricPill("位置", JournalLocationName(e.Location), "#214D9A", compact: true, animateValue: false));
            foreach (var label in new[] { "导弹", "实弹", "船体" })
            {
                var value = label == "船体" ? FleetManagement.HullText(e.Status)
                    : FleetManagement.SupplyText(label == "导弹" ? e.Status.Missiles : e.Status.Ammunition);
                pills.Children.Add(FleetMetricPill(label, value, FleetMetricValueColor(label, value), compact: true, animateValue: false));
            }
            pills.Children.Add(JournalTag(FleetManagement.AvailabilityText(e.Status.Availability), FleetAvailabilityColor(e.Status.Availability)));
            stack.Children.Add(pills);
        }
        var corrections = (record.Corrections ?? []).Where(c => indices.Contains(c.EventIndex));
        foreach (var c in corrections)
        {
            var audit = JournalTag($"勘误：{c.OriginalLocation} → {c.CorrectedLocation} · {c.Reason}", "#8190A3");
            if (audit.Child is TextBlock text) { text.TextWrapping = TextWrapping.Wrap; text.MaxWidth = 440; }
            stack.Children.Add(audit);
        }
        return new ScrollViewer { Content = stack, MaxHeight = 180, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Background = Brushes.Transparent };
    }

    private FrameworkElement JournalJourney(FlightJournalEntry record, bool merged)
    {
        if (record.Events.Count == 0) return Text("此记录没有节点快照", 11, Muted);
        var groups = new List<List<int>>(); var positions = new int[record.Events.Count];
        for (var i = 0; i < record.Events.Count; i++)
        {
            var location = record.Events[i].Location;
            var existing = merged ? groups.FindIndex(g => JournalLocationMatches(record.Events[g[0]].Location, location)) : -1;
            if (existing < 0) { existing = groups.Count; groups.Add([]); }
            groups[existing].Add(i); positions[i] = existing;
        }
        // Allocate non-overlapping arc lanes. Identical/reverse routes have separate
        // numbered arcs, while nearby disjoint routes can safely reuse a lane.
        var lanes = new List<List<(int Left, int Right)>>();
        var edges = new List<(int From, int To, int Event, int Lane)>();
        for (var i = 0; i < record.Events.Count - 1; i++)
        {
            int a = positions[i], b = positions[i + 1];
            if (a == b) continue; // On-site changes remain inside that node's snapshot list.
            int l = Math.Min(a, b), r = Math.Max(a, b), lane = 0;
            if (merged)
            {
                while (lane < lanes.Count && lanes[lane].Any(x => l <= x.Right && r >= x.Left)) lane++;
                if (lane == lanes.Count) lanes.Add([]);
                lanes[lane].Add((l, r));
            }
            edges.Add((a, b, i, lane));
        }
        // Cubic arc midpoint rises by 3/4 of its control-point height. Reserve
        // only the actual arc bounds plus the 12px arrow/halo clearance.
        double y = merged && lanes.Count > 0 ? 30 + (lanes.Count - 1) * 18 : 18;
        var canvas = new Canvas { Height = y + 42, Background = Brushes.Transparent, SnapsToDevicePixels = true };
        void Draw(double viewport)
        {
            canvas.Children.Clear();
            var pitch = Math.Max(108, (viewport - 110) / Math.Max(1, groups.Count - 1));
            canvas.Width = Math.Max(viewport, 110 + (groups.Count - 1) * pitch);
            double X(int n) => 55 + n * pitch;
            foreach (var edge in edges)
            {
                var a = new Point(X(edge.From), y); var b = new Point(X(edge.To), y);
                var height = 24 + edge.Lane * 24;
                var geometry = new PathGeometry(); var figure = new PathFigure { StartPoint = a };
                if (merged) figure.Segments.Add(new BezierSegment(new Point(a.X, y - height), new Point(b.X, y - height), b, true));
                else figure.Segments.Add(new LineSegment(b, true));
                geometry.Figures.Add(figure);
                var stroke = new Path { Data = geometry, Stroke = Accent, StrokeThickness = 1.8, Opacity = .72, IsHitTestVisible = false };
                if (!record.Events[edge.Event + 1].DuringFlight) stroke.StrokeDashArray = new DoubleCollection { 3, 3 };
                canvas.Children.Add(stroke);
                var hit = new Path { Data = geometry, Stroke = Brushes.Transparent, StrokeThickness = 14 };
                var from = record.Events[edge.Event]; var to = record.Events[edge.Event + 1];
                var elapsed = JournalDuration(Math.Max(0, (to.At - from.At).TotalSeconds));
                var legTip = new WrapPanel { MaxWidth = 460 };
                legTip.Children.Add(JournalTag($"{JournalLocationName(from.Location)} → {JournalLocationName(to.Location)}", "#8190A3"));
                legTip.Children.Add(JournalTag(to.DuringFlight ? "此程时间：" + elapsed : "后续等待：" + elapsed + " · 不计驾驶", "#426DA5"));
                JournalHover(hit, legTip);
                hit.MouseEnter += (_, _) => { stroke.Opacity = 1; stroke.StrokeThickness = 3; };
                hit.MouseLeave += (_, _) => { stroke.Opacity = .72; stroke.StrokeThickness = 1.8; };
                canvas.Children.Add(hit);
                var midpointY = merged ? y - height * .75 : y;
                var arrow = JournalRouteArrow(b.X >= a.X, merged ? edge.Event + 1 : null);
                Canvas.SetLeft(arrow, (a.X + b.X) / 2 - (merged ? 33 : 15)); Canvas.SetTop(arrow, midpointY - 12);
                canvas.Children.Add(arrow);
            }
            for (int n = 0; n < groups.Count; n++)
            {
                var indices = groups[n]; var e = record.Events[indices[0]];
                var color = e.Status.Availability == Availability.Destroyed ? Brush("#D65465") : Accent;
                var quietRing = color.CloneCurrentValue(); quietRing.Opacity = .35;
                var haloBrush = color.CloneCurrentValue(); haloBrush.Opacity = .12;
                var node = new Grid { Width = 24, Height = 24, Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Arrow };
                var halo = new Ellipse { Width = 24, Height = 24, Fill = haloBrush, Opacity = 0, IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var ring = new Ellipse { Width = 16, Height = 16, Fill = Panel, Stroke = quietRing, StrokeThickness = 1, IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var coreScale = new ScaleTransform(1, 1);
                var core = new Ellipse { Width = 8, Height = 8, Fill = color, IsHitTestVisible = false,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    RenderTransformOrigin = new Point(.5, .5), RenderTransform = coreScale };
                node.Children.Add(halo); node.Children.Add(ring); node.Children.Add(core);
                Canvas.SetLeft(node, X(n) - 12); Canvas.SetTop(node, y - 12);
                node.MouseEnter += (_, _) => { halo.Opacity = 1; ring.Stroke = color; coreScale.ScaleX = coreScale.ScaleY = 1.125; };
                node.MouseLeave += (_, _) => { halo.Opacity = 0; ring.Stroke = quietRing; coreScale.ScaleX = coreScale.ScaleY = 1; };
                JournalHover(node, JournalSnapshot(record, indices)); canvas.Children.Add(node);
                var name = Text(JournalLocationName(e.Location), 10.5, Primary, true);
                name.Width = 102; name.TextAlignment = TextAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
                Canvas.SetLeft(name, X(n) - 51); Canvas.SetTop(name, y + 11); canvas.Children.Add(name);
                var sub = Text(merged ? $"{indices.Count} 次记录" : e.At.LocalDateTime.ToString("HH:mm") + (e.DuringFlight ? "" : " 后续"), 9.5, Muted);
                sub.Width = 102; sub.TextAlignment = TextAlignment.Center;
                Canvas.SetLeft(sub, X(n) - 51); Canvas.SetTop(sub, y + 26); canvas.Children.Add(sub);
            }
        }
        var scroll = new ScrollViewer { Content = canvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Background = Brushes.Transparent,
            Margin = new Thickness(0, 1, 0, 0) };
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0) return;
            if (scroll.ScrollableWidth <= 0) return;
            scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta / 120d * 60);
            e.Handled = true;
        };
        scroll.SizeChanged += (_, _) => Draw(Math.Max(260, scroll.ActualWidth - 4));
        Draw(520); return scroll;
    }

    private void JournalEditWindow(FlightJournalEntry record, bool correction, Action refresh)
    {
        string? deferredSaveFailure = null;
        var body = new StackPanel();
        var dialog = new Window { Owner = this, Title = correction ? "勘误记录地点" : "本次飞行备注", Width = 470,
            SizeToContent = SizeToContent.Height, MaxHeight = 620, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.Transparent, Foreground = Primary, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, ShowInTaskbar = false,
            UseLayoutRounding = true, SnapsToDevicePixels = true };
        // Match the existing fleet dialog surface instead of inheriting the OS
        // title bar, square resize frame and accent-coloured native outline.
        var editSurface = new Border { Child = body, Background = Panel, BorderBrush = Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(20), Padding = new Thickness(22),
            Opacity = 0, RenderTransformOrigin = new Point(.5, .5), RenderTransform = new ScaleTransform(.96, .96) };
        dialog.Content = editSurface;
        dialog.ContentRendered += (_, _) =>
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            editSurface.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(145)) { EasingFunction = ease });
            var scale = (ScaleTransform)editSurface.RenderTransform;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(.96, 1, TimeSpan.FromMilliseconds(185)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.96, 1, TimeSpan.FromMilliseconds(185)) { EasingFunction = ease });
        };
        var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = true };
        var close = FleetOperationButton("关闭", Panel, Primary, Line, NavigationHoverBrush(), Panel, 54, hoverScale: 1);
        close.Height = close.MinHeight = 32; close.Margin = new Thickness(10, 0, 0, 0);
        close.Click += (_, _) => dialog.Close(); DockPanel.SetDock(close, Dock.Right); heading.Children.Add(close);
        var title = Text(dialog.Title, 20, Primary, true); title.VerticalAlignment = VerticalAlignment.Center;
        title.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 1) dialog.DragMove(); };
        heading.Children.Add(title); body.Children.Add(heading);
        dialog.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { dialog.Close(); e.Handled = true; } };
        var input = FleetInput(correction ? "正确地点" : "备注", correction ? "" : record.Note, multiline: !correction, hoverScale: 1, pressedScale: 1);
        input.MaxLength = correction ? 100 : 500; input.Height = correction ? 38 : 110;
        var eventIndex = 0; TextBox? reason = null;
        if (correction)
        {
            body.Children.Add(Text("仅勘误地点；保留原值与原因，不改写计时或状态。", 11, Secondary));
            string EventCaption(int i) => $"{i + 1}. {record.Events[i].At.LocalDateTime:HH:mm} · {JournalLocationName(record.Events[i].Location)}  ▾";
            var eventPicker = FleetOperationButton(EventCaption(0), Panel, Primary, Line, NavigationHoverBrush(), Panel, 0, hoverScale: 1);
            eventPicker.Margin = new Thickness(0, 12, 0, 8); body.Children.Add(eventPicker);
            eventPicker.Click += (_, _) =>
            {
                var menu = JournalMenu(eventPicker);
                for (var i = 0; i < record.Events.Count; i++)
                {
                    var selectedIndex = i; var item = new MenuItem { Header = EventCaption(i) };
                    item.Click += (_, _) => { eventIndex = selectedIndex; eventPicker.Content = EventCaption(eventIndex); input.Text = record.Events[eventIndex].Location; };
                    menu.Items.Add(item);
                }
                eventPicker.ContextMenu = menu; menu.IsOpen = true;
            };
            input.Text = record.Events[0].Location;
        }
        body.Children.Add(input);
        if (correction)
        {
            body.Children.Add(Text("勘误原因（必填）", 11, Secondary, true));
            reason = FleetInput("勘误原因", "", multiline: true, hoverScale: 1, pressedScale: 1); reason.Height = 65; reason.MaxLength = 300; body.Children.Add(reason);
        }
        var error = Text("", 11, Brush("#C94755")); error.TextWrapping = TextWrapping.Wrap; body.Children.Add(error);
        var save = FleetOperationButton("保存", Panel, Primary, Line, NavigationHoverBrush(), Panel, 80, hoverScale: 1);
        save.HorizontalAlignment = HorizontalAlignment.Right; body.Children.Add(save);
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            try
            {
                if (correction) await _vm.FlightJournal.CorrectLocationAsync(record.Id, eventIndex, input.Text, reason!.Text);
                else await _vm.FlightJournal.UpdateNoteAsync(record.Id, input.Text);
                deferredSaveFailure = null;
                dialog.Close(); refresh();
                ShowFleetToast(correction ? "飞行日志地点勘误已保存" : "飞行日志备注已保存", NotificationTone.Success);
            }
            catch (Exception ex) { error.Text = ex.Message; deferredSaveFailure = ex.Message; save.IsEnabled = true; }
        };
        ApplyFleetTypography(body); dialog.ShowDialog();
        if (!string.IsNullOrWhiteSpace(deferredSaveFailure))
            ShowFleetToast($"飞行日志保存失败 · {deferredSaveFailure}", NotificationTone.Error);
    }
}
