using System.Windows;
using System.Windows.Threading;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private bool _realExitInProgress;
    private bool _isWindowClosed;
    private async Task RequestRealExitAsync()
    {
        if (_isWindowClosed || _realExitInProgress || _allowClose || Dispatcher.HasShutdownStarted) return;
        _realExitInProgress = true;
        try
        {
            // Also protect callers other than the title-bar Closing handler.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (Dispatcher.HasShutdownStarted) return;
            var checkpointAt = DateTimeOffset.UtcNow;
            foreach (var ship in _vm.Ships) ship.CheckpointDrivingDuration(checkpointAt);
            if (!await PersistFleetAsync()) return;
            _allowClose = true;
            ApplicationRuntime.LogStartup("window-exit-save-completed");
            Close();
            // Resource cleanup belongs to Closed. If closure was cancelled,
            // retain a usable window and permit a later retry.
            if (!_isWindowClosed) _allowClose = false;
        }
        catch (Exception ex)
        {
            _allowClose = _isWindowClosed;
            App.LogException("RealExit", ex);
            if (!_isWindowClosed && !Dispatcher.HasShutdownStarted && IsLoaded)
                MessageBox.Show(this, "退出未能完成，窗口和数据已保留，请稍后重试。", "星伴", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { if (!_allowClose) { _realExitInProgress = false; IsEnabled = true; } }
    }
    internal void PrepareSystemExit()
    {
        _allowClose = true;
        _gameUsage.Stop(); StopCompanionAnimation();
        if (!_fleetWorkflowReady) return;
        try
        {
            var checkpointAt = DateTimeOffset.UtcNow;
            foreach (var ship in _vm.Ships) ship.CheckpointDrivingDuration(checkpointAt);
            _vm.SaveAsync().GetAwaiter().GetResult(); _locations.SaveAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }
}
