using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

public static class FlightJournalRules
{
    public static readonly string[] Experiences = ["全部经历", "含炸船", "涉及索赔", "曾受损", "平安返航", "记录待补全"];
    public static bool MatchesExperience(FlightJournalEntry record, string experience)
    {
        var states = record.Events.Select(e => e.Status).ToArray();
        return experience switch
        {
            "含炸船" => states.Any(s => s.Hull == HullCondition.Destroyed || s.Availability == Availability.Destroyed),
            "涉及索赔" => states.Any(s => s.Availability == Availability.ClaimPending) || record.Events.Any(e => e.Kind == "索赔完成"),
            "曾受损" => states.Any(s => s.Hull == HullCondition.Damaged),
            "平安返航" => record.EndedAt is not null && record.EndConfirmed && !record.Interrupted && states.Length > 0 &&
                states.All(s => s.Hull == HullCondition.Intact && s.Availability == Availability.Available),
            "记录待补全" => record.Interrupted || (record.EndedAt is not null && !record.EndConfirmed) ||
                states.Any(s => s.Hull == HullCondition.Unknown || s.Availability == Availability.Unknown),
            _ => true
        };
    }
    public static IReadOnlyList<(string Location, string Role)> Visits(FlightJournalEntry record, Func<string, string, bool>? equivalent = null)
    {
        var locations = new List<string>();
        void Add(string location)
        {
            location = location.Trim();
            if (location.Length > 0 && (locations.Count == 0 || !(equivalent?.Invoke(locations[^1], location) ?? locations[^1].Equals(location, StringComparison.OrdinalIgnoreCase)))) locations.Add(location);
        }
        Add(record.StartLocation);
        foreach (var item in record.Events.Where(e => e.DuringFlight && e.Kind.Contains("地点", StringComparison.Ordinal))) Add(item.Location);
        if (record.EndedAt is not null && record.EndConfirmed) Add(record.EndLocation);
        var visits = new List<(string, string)>();
        for (var i = 0; i < locations.Count; i++)
        {
            if (i == 0 && !string.IsNullOrWhiteSpace(record.StartLocation)) visits.Add((locations[i], "始发"));
            if (record.EndedAt is not null && record.EndConfirmed && i == locations.Count - 1 && !string.IsNullOrWhiteSpace(record.EndLocation))
                visits.Add((locations[i], "终点"));
            else if (i > 0 || string.IsNullOrWhiteSpace(record.StartLocation)) visits.Add((locations[i], "途中"));
        }
        return visits;
    }
    public static bool MatchesLocation(FlightJournalEntry record, string location, string role, Func<string, string, bool>? matches = null) =>
        location == "全部地点" || Visits(record, matches).Any(visit => (role == "任意位置" || visit.Role == role) &&
            (matches?.Invoke(visit.Location, location) ?? visit.Location.Equals(location, StringComparison.OrdinalIgnoreCase)));
    public static bool MatchesSearch(FlightJournalEntry record, string search) => string.IsNullOrWhiteSpace(search) ||
        new[] { record.ShipNumber, record.ShipName, record.ModelName, record.Note }
            .Concat(record.Events.SelectMany(e => new[] { e.Location, e.Kind }))
            .Concat(Experiences.Skip(1).Where(value => MatchesExperience(record, value)))
            .Any(value => value.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase));
    public static bool Overlaps(FlightJournalEntry record, DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        var end = record.EndedAt ?? now;
        var pointRecord = end == record.StartedAt;
        return (from is null || (pointRecord ? end >= from : end > from)) && (to is null || record.StartedAt < to);
    }
    public static double SecondsInRange(FlightJournalEntry record, DateTimeOffset? from, DateTimeOffset? to, DateTimeOffset now)
    {
        var start = record.StartedAt; var end = record.EndedAt ?? now;
        if (from is { } first && start < first) start = first;
        if (to is { } last && end > last) end = last;
        return Math.Min(record.EndedAt is null ? Math.Max(record.DurationSeconds, (now - record.StartedAt).TotalSeconds) : record.DurationSeconds,
            Math.Max(0, (end - start).TotalSeconds));
    }
}
