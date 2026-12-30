using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using StarCitizenFleetManager.Models;
using StarCitizenFleetManager.Services;

namespace StarCitizenFleetManager.Views;

public partial class MainWindow
{
    private string _fleetViewMode = "卡片";
    private bool _fleetWorkflowReady;
    private bool _advancingDestroyedShips;
    private string FleetPreferencesPath => Path.Combine(_userDataDirectory, "fleet-preferences.json");

    private void LoadFleetPreferences()
    {
        try
        {
            if (!File.Exists(FleetPreferencesPath)) return;
            using var json = JsonDocument.Parse(UserDataProtection.ReadAllText(FleetPreferencesPath));
            if (json.RootElement.TryGetProperty("fleetViewMode", out var mode) && mode.GetString() is "卡片" or "列表") _fleetViewMode = mode.GetString()!;
            if (json.RootElement.TryGetProperty("locationViewMode", out var locationMode) && locationMode.GetString() is "卡片" or "列表") _locationViewMode = locationMode.GetString()!;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { }
    }
    private void SaveFleetPreferences()
    {
        Directory.CreateDirectory(_userDataDirectory);
        UserDataProtection.WriteAllText(FleetPreferencesPath, JsonSerializer.Serialize(new { fleetViewMode = _fleetViewMode, locationViewMode = _locationViewMode }));
    }
    private void SetFleetViewMode(string mode)
    {
        if (mode is not ("卡片" or "列表") || _fleetViewMode == mode) return;
        _fleetViewTransitionFrom = _fleetViewMode;
        _fleetViewMode = mode;
        try { SaveFleetPreferences(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "展示模式未能保存"); }
        if (_page == "舰队" && _fleetRowsPanel is not null && _fleetViewSwitcherHost is not null)
        {
            var offset = _fleetRowsScrollViewer?.VerticalOffset ?? 0;
            var rows = CreateFleetRowsPanel();
            _fleetRowsPanel = rows;
            if (_fleetRowsScrollViewer is not null) _fleetRowsScrollViewer.Content = rows;
            RenderShipRows(rows);
            _fleetRowsScrollViewer?.ScrollToVerticalOffset(offset);
            _fleetViewSwitcherHost.Content = BuildFleetViewSwitcher();
        }
        else Render();
        _fleetViewTransitionFrom = null;
    }
    private async Task InitializeFleetWorkflowAsync()
    {
        LoadFleetPreferences();
        _gameUsage.SessionEnded += GameSessionEnded;
        _gameUsage.SessionStarted += GameSessionStarted;
        var changed = false;
        if (_vm.DrivingShip is { } ship)
        {
            if (_gameUsage.ActiveSession is null)
            {
                var interruptedSession = ship.DrivingSessionStartedAt is { } startedAt
                    ? _gameUsage.Sessions.FirstOrDefault(session => session.StartedAt == startedAt)
                    : null;
                var stoppedAt = interruptedSession is null
                    ? ship.DrivingStartedAtUtc ?? DateTimeOffset.UtcNow
                    : new DateTimeOffset(interruptedSession.EndedAt ?? interruptedSession.LastObservedAt).ToUniversalTime();
                ship.DrivingSessionInterrupted = true;
                ship.StopDrivingAt(stoppedAt);
                ship.DrivingSessionStartedAt = null;
                ship.StatusNeedsUpdate = true;
                ship.StatusNeedsUpdateSince ??= stoppedAt;
            }
            else ship.DrivingSessionStartedAt = _gameUsage.ActiveSession.StartedAt;
            changed = true;
        }
        if (changed) await PersistFleetAsync();
        _fleetWorkflowReady = true;
    }
    private void GameSessionStarted(GameSession session)
    {
        if (_vm.DrivingShip is not { } driving) return;
        driving.DrivingSessionStartedAt = session.StartedAt;
        _ = PersistFleetAsync();
    }
    private async void GameSessionEnded(GameSession session)
    {
        if (!_fleetWorkflowReady || _realExitInProgress) return;
        var ship = _vm.DrivingShip;
        if (ship is null || ship.DrivingSessionStartedAt != session.StartedAt) return;
        try
        {
            var drivingStartedAt = ship.DrivingBeganAtUtc ?? ship.DrivingStartedAtUtc;
            var endedAt = session.EndedAt is { } ended
                ? new DateTimeOffset(ended).ToUniversalTime()
                : DateTimeOffset.UtcNow;
            ship.StopDrivingAt(endedAt);
            ship.DrivingSessionStartedAt = null;
            ship.StatusNeedsUpdate = true;
            ship.StatusNeedsUpdateSince = endedAt;
            while (_fleetSaving && !_realExitInProgress) await Task.Delay(50);
            if (_realExitInProgress || !_vm.Ships.Contains(ship)) return;
            if (await PersistFleetAsync())
            {
                if (_page == "舰队") RefreshFleetDrivingState();
                NotifyDrivingEnded(ship, drivingStartedAt);
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "驾驶状态保存失败"); }
    }
    private void FleetWorkflowTick()
    {
        if (_fleetDriveTransitionInProgress || _navigationInProgress) return;
        var now = DateTimeOffset.UtcNow;
        _flightJournalTick?.Invoke();
        if (!_fleetSaving && !_isLoading && !_realExitInProgress) _ = CheckpointFlightJournalAsync(now);
        foreach (var (durationShip, label, compact, current) in _fleetDrivingDurationLabels)
        {
            if (label.IsLoaded) label.Text = FormatDrivingDuration(current ? CurrentDrivingDuration(durationShip, now) : durationShip.GetDrivingDuration(now), compact);
        }
        foreach (var (recordShip, label) in _fleetConfidenceLabels)
        {
            if (!label.IsLoaded) continue;
            RefreshFleetConfidenceLabel(recordShip, label);
        }
    }
    private async Task AdvanceDestroyedShipClaimsAsync()
    {
        if (_advancingDestroyedShips || _fleetSaving || _fleetDriveTransitionInProgress || _navigationInProgress || _isLoading || _realExitInProgress || !_fleetWorkflowReady) return;
        _advancingDestroyedShips = true;
        var changed = false;
        var autoClaimed = false;
        var now = DateTimeOffset.UtcNow;
        try
        {
            foreach (var ship in _vm.Ships)
            {
                var status = ship.Status;
                if (status.Availability == Availability.ClaimPending ||
                    (status.Availability != Availability.Destroyed && status.Hull != HullCondition.Destroyed))
                    continue;

                if (status.DestroyedAt is null)
                {
                    status = status.Copy();
                    ShipStatusRules.Normalize(status);
                    status.DestroyedAt ??= now;
                    ship.Status = status;
                    ship.ModifiedAt = DateTime.Now;
                    changed = true;
                    continue;
                }

                if (now - status.DestroyedAt.Value < TimeSpan.FromMinutes(1)) continue;
                status = status.Copy();
                ShipStatusRules.SetAvailability(status, Availability.ClaimPending);
                ship.Status = status;
                ship.IsDriving = false;
                ship.ModifiedAt = DateTime.Now;
                changed = true;
                autoClaimed = true;
            }

            if (changed && await PersistFleetAsync() && autoClaimed && _page == "舰队")
                RefreshFleetDrivingState();
        }
        finally { _advancingDestroyedShips = false; }
    }
}
