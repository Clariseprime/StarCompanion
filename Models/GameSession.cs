namespace StarCitizenFleetManager.Models;

public sealed class GameSession
{
    public DateTime StartedAt { get; set; }
    public DateTime LastObservedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public bool ExitEstimated { get; set; }
}
