using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private Guid? _locationShipTarget;
    private void NavigateToLocationShip(Ship ship)
    {
        if (!_vm.Ships.Any(item => item.Id == ship.Id)) return;
        _locationShipTarget = ship.Id;
        _vm.Search = "";
        _vm.ManufacturerFilter = "全部制造商";
        _vm.LocationFilter = "全部地点";
        if (_page == "舰队") Render();
        else Navigate("舰队");
    }

    private async Task RevealLocationShipAsync(FrameworkElement page)
    {
        if (_locationShipTarget is not { } id) return;
        // Wait for the existing navigation reveal, without replacing its animation.
        await Task.Delay(450);
        if (_page != "舰队" || !page.IsLoaded || _locationShipTarget != id) return;
        var target = FindTaggedFleetElement(page, id);
        _locationShipTarget = null;
        if (target is null) return;
        _fleetRowSnapTimer?.Stop();
        target.BringIntoView();
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
        if (!target.IsLoaded) return;
        var layer = AdornerLayer.GetAdornerLayer(target);
        if (layer is null) return;
        var highlight = new LocationShipHighlight(target, Accent.Color);
        layer.Add(highlight);
        try
        {
            highlight.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(1700))
            { BeginTime = TimeSpan.FromMilliseconds(300), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } });
            await Task.Delay(2050);
        }
        finally { layer.Remove(highlight); }
    }

    private sealed class LocationShipHighlight(UIElement target, Color color) : Adorner(target)
    {
        protected override void OnRender(DrawingContext dc)
        {
            IsHitTestVisible = false;
            var rect = new Rect(AdornedElement.RenderSize);
            rect.Inflate(-2, -2);
            if (rect.Width <= 0 || rect.Height <= 0) return;
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(30, color.R, color.G, color.B)),
                new Pen(new SolidColorBrush(color), 2), rect, 11, 11);
        }
    }
}