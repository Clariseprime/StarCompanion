namespace StarCitizenFleetManager.Models;

public sealed class FlightJournalDocument
{
    public int SchemaVersion { get; set; } = 1;
    public List<FlightJournalEntry> Records { get; set; } = [];
}

public sealed class FlightJournalEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ShipId { get; set; }
    public string ShipNumber { get; set; } = "";
    public string ShipName { get; set; } = "";
    public string ModelName { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset LastObservedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public double BaseDrivingSeconds { get; set; }
    public double DurationSeconds { get; set; }
    public string StartLocation { get; set; } = "";
    public string EndLocation { get; set; } = "";
    public string EndReason { get; set; } = "";
    public bool EndConfirmed { get; set; }
    public bool Interrupted { get; set; }
    public bool RecoveryOpen { get; set; }
    public string Note { get; set; } = "";
    public List<FlightJournalEvent> Events { get; set; } = [];
    public List<FlightJournalCorrection> Corrections { get; set; } = [];
}

public sealed class FlightJournalCorrection
{
    public DateTimeOffset CorrectedAt { get; set; }
    public int EventIndex { get; set; }
    public string OriginalLocation { get; set; } = "";
    public string CorrectedLocation { get; set; } = "";
    public string Reason { get; set; } = "";
}

public sealed class FlightJournalEvent
{
    public DateTimeOffset At { get; set; }
    public string Kind { get; set; } = "";
    public string Location { get; set; } = "";
    public ShipStatus Status { get; set; } = new();
    // Recovery/confirmation can be attached after flight time has stopped.
    public bool DuringFlight { get; set; } = true;
}
