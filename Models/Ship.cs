using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace StarCitizenFleetManager.Models;

public sealed class Ship : INotifyPropertyChanged
{
    private string _name = ""; private string _model = ""; private string _manufacturer = ""; private string _location = ""; private string _notes = ""; private string _imagePath = ""; private bool _isFavorite; private bool _isDriving; private long _drivingDurationSeconds; private DateTimeOffset? _drivingStartedAtUtc; private ShipStatus _status = new();
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Number { get; set; } = "";
    // Stable GPT Home catalog UUID. Model remains the display text for older data.
    public string ModelId { get; set; } = "";
    public string ModelNameChinese { get; set; } = "";
    public string ModelNameEnglish { get; set; } = "";
    public bool IsStored { get; set; }
    public bool IsPinned { get; set; }
    public bool IsDriving
    {
        get => _isDriving;
        set
        {
            if (value) StartDrivingAt(DateTimeOffset.UtcNow);
            else StopDrivingAt(DateTimeOffset.UtcNow);
        }
    }
    public DateTime? DrivingSessionStartedAt { get; set; }
    // Additive JSON fields: existing fleet files deserialize with zero accumulated time.
    public long DrivingDurationSeconds
    {
        get => _drivingDurationSeconds;
        set => _drivingDurationSeconds = Math.Max(0, value);
    }
    public DateTimeOffset? DrivingStartedAtUtc
    {
        get => _drivingStartedAtUtc;
        set => _drivingStartedAtUtc = value;
    }
    // Keep the true session origin separate from DrivingStartedAtUtc, which is
    // advanced when a running session is checkpointed during application exit.
    public DateTimeOffset? DrivingBeganAtUtc { get; set; }
    public long DrivingStartDurationSeconds { get; set; }
    public string DrivingStartLocation { get; set; } = "";
    public ShipStatus? DrivingStartStatus { get; set; }
    public bool DrivingSessionHadStateChanges { get; set; }
    [JsonIgnore] public bool LastDrivingSessionSuppressed { get; private set; }
    [JsonIgnore] public bool DrivingSessionInterrupted { get; set; }

    public void StartDrivingAt(DateTimeOffset startedAt)
    {
        if (_isDriving && _drivingStartedAtUtc is not null) return;
        LastDrivingSessionSuppressed = false;
        DrivingSessionInterrupted = false;
        if (!_isDriving)
        {
            _isDriving = true;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDriving)));
        }
        _drivingStartedAtUtc ??= startedAt;
        DrivingBeganAtUtc ??= startedAt;
        DrivingStartDurationSeconds = _drivingDurationSeconds;
        DrivingStartLocation = Location;
        DrivingStartStatus = Status.Copy();
        DrivingSessionHadStateChanges = false;
    }
    public TimeSpan GetDrivingDuration(DateTimeOffset now)
    {
        var activeSeconds = _isDriving && _drivingStartedAtUtc is { } started
            ? Math.Max(0, (now - started).TotalSeconds) : 0;
        return TimeSpan.FromSeconds(Math.Max(0, _drivingDurationSeconds + activeSeconds));
    }
    public void StopDrivingAt(DateTimeOffset stoppedAt)
    {
        if (!_isDriving) return;
        LastDrivingSessionSuppressed = ShouldSuppressShortUnchangedSession(stoppedAt);
        if (LastDrivingSessionSuppressed) _drivingDurationSeconds = Math.Max(0, DrivingStartDurationSeconds);
        else AccumulateDrivingTime(stoppedAt);
        _drivingStartedAtUtc = null;
        _isDriving = false;
        DrivingBeganAtUtc = null;
        DrivingStartDurationSeconds = 0;
        DrivingStartLocation = "";
        DrivingStartStatus = null;
        DrivingSessionHadStateChanges = false;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDriving)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DrivingDurationSeconds)));
    }

    private bool ShouldSuppressShortUnchangedSession(DateTimeOffset endedAt)
    {
        if (DrivingBeganAtUtc is not { } startedAt || DrivingStartStatus is not { } startStatus || DrivingSessionHadStateChanges || endedAt < startedAt)
            return false;
        return endedAt - startedAt <= TimeSpan.FromMinutes(1) &&
            string.Equals(DrivingStartLocation.Trim(), Location.Trim(), StringComparison.OrdinalIgnoreCase) &&
            SameStatus(startStatus, Status);
    }

    private static bool SameStatus(ShipStatus first, ShipStatus second) =>
        first.Availability == second.Availability && first.Missiles == second.Missiles &&
        first.Ammunition == second.Ammunition && first.Hull == second.Hull &&
        first.DamagePercent == second.DamagePercent && first.NeedsResupply == second.NeedsResupply;
    public void CheckpointDrivingDuration(DateTimeOffset checkpointAt)
    {
        if (!_isDriving || _drivingStartedAtUtc is null) return;
        AccumulateDrivingTime(checkpointAt);
        _drivingStartedAtUtc = checkpointAt;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DrivingDurationSeconds)));
    }
    private void AccumulateDrivingTime(DateTimeOffset through)
    {
        if (_drivingStartedAtUtc is not { } started) return;
        var elapsed = Math.Max(0, (through - started).TotalSeconds);
        _drivingDurationSeconds = Math.Max(0, _drivingDurationSeconds + (long)elapsed);
    }
    public ShipStatus Status
    {
        get => _status;
        set
        {
            var next = value ?? new ShipStatus();
            if (_isDriving && DrivingStartStatus is { } startStatus && !SameStatus(startStatus, next))
                DrivingSessionHadStateChanges = true;
            Set(ref _status, next);
        }
    }
    public bool StatusNeedsUpdate { get; set; } = true;
    public DateTimeOffset? StatusNeedsUpdateSince { get; set; }
    public PreviousShipStatus? PreviousStatus { get; set; }
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Model { get => _model; set => Set(ref _model, value); }
    public string Manufacturer { get => _manufacturer; set => Set(ref _manufacturer, value); }
    public string Location
    {
        get => _location;
        set
        {
            if (_isDriving && DrivingBeganAtUtc is not null &&
                !string.Equals(DrivingStartLocation.Trim(), value.Trim(), StringComparison.OrdinalIgnoreCase))
                DrivingSessionHadStateChanges = true;
            Set(ref _location, value);
        }
    }
    public DateTimeOffset? LocationConfirmedAt { get; set; }
    public string Notes { get => _notes; set => Set(ref _notes, value); }
    public string ImagePath { get => _imagePath; set => Set(ref _imagePath, value); }
    public bool IsFavorite { get => _isFavorite; set => Set(ref _isFavorite, value); }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime ModifiedAt { get; set; } = DateTime.Now;
    public event PropertyChangedEventHandler? PropertyChanged;
    public Ship Copy()
    {
        var copy = (Ship)MemberwiseClone();
        copy.PropertyChanged = null;
        copy.Status = Status.Copy();
        copy.DrivingStartStatus = DrivingStartStatus?.Copy();
        copy.PreviousStatus = PreviousStatus is null ? null : new PreviousShipStatus { Location = PreviousStatus.Location, Status = PreviousStatus.Status.Copy() };
        return copy;
    }
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null) { if (EqualityComparer<T>.Default.Equals(field, value)) return; field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
}
