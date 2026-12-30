using System.Text.Json.Serialization;

namespace StarCitizenFleetManager.Models;

[JsonConverter(typeof(JsonStringEnumConverter<Availability>))]
public enum Availability { Unknown, Available, ClaimPending, Destroyed }
[JsonConverter(typeof(JsonStringEnumConverter<SupplyLevel>))]
public enum SupplyLevel { Unknown, Full, Partial, Empty }
[JsonConverter(typeof(JsonStringEnumConverter<HullCondition>))]
public enum HullCondition { Unknown, Intact, Damaged, Destroyed }

public sealed class ShipStatus
{
    public Availability Availability { get; set; }
    public SupplyLevel Missiles { get; set; }
    public SupplyLevel Ammunition { get; set; }
    public HullCondition Hull { get; set; }
    public double? DamagePercent { get; set; }
    public bool NeedsResupply { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public DateTimeOffset? DestroyedAt { get; set; }
    public ShipStatus Copy() => (ShipStatus)MemberwiseClone();
}

// A single previous record is retained for context, not an expanding voyage log.
public sealed class PreviousShipStatus
{
    public string Location { get; set; } = "";
    public ShipStatus Status { get; set; } = new();
}
