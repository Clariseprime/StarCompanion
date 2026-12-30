using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

public static class FleetManagement
{
    public const int MaximumNumber = 50;
    public static string NormalizeNumber(string value)
    {
        if (!int.TryParse(value.Trim(), out var number) || number < 1 || number > MaximumNumber)
            throw new ArgumentException("舰船编号必须是 001～050 之间的数字。");
        return number.ToString("D3");
    }
    public static string NextNumber(IEnumerable<Ship> ships)
    {
        var used = ships.Select(s => s.Number).ToHashSet(StringComparer.Ordinal);
        for (var number = 1; number <= MaximumNumber; number++) if (!used.Contains(number.ToString("D3"))) return number.ToString("D3");
        throw new InvalidOperationException("001～050 的舰船编号已用完。");
    }
    public static IReadOnlyList<string> AvailableNumbers(IEnumerable<Ship> ships, Guid? exceptShipId = null)
    {
        var used = ships.Where(ship => ship.Id != exceptShipId).Select(ship => ship.Number).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(1, MaximumNumber).Select(number => number.ToString("D3")).Where(number => !used.Contains(number)).ToArray();
    }
    public static void ValidateNumber(IEnumerable<Ship> ships, Ship candidate)
    {
        var current = ships.FirstOrDefault(ship => ship.Id == candidate.Id);
        // Existing legacy numbers may be retained, but cannot be assigned to a new ship.
        if (current is null || current.Number != candidate.Number) candidate.Number = NormalizeNumber(candidate.Number);
        else if (!int.TryParse(candidate.Number, out var legacyNumber) || legacyNumber is < 1 or > 999)
            candidate.Number = NormalizeNumber(candidate.Number);
        if (ships.Any(s => s.Id != candidate.Id && s.Number == candidate.Number)) throw new ArgumentException("此编号已被另一艘舰船使用，请换一个编号。");
    }
    public static bool Migrate(IList<Ship> ships)
    {
        var changed = false;
        var used = new HashSet<string>();
        var missing = new List<Ship>();
        foreach (var ship in ships)
        {
            if (ship.Status is null) { ship.Status = new(); changed = true; }
            string number;
            if (!int.TryParse(ship.Number, out var legacyNumber) || legacyNumber is < 1 or > 999) { missing.Add(ship); continue; }
            number = legacyNumber.ToString("D3");
            if (!used.Add(number)) { missing.Add(ship); continue; }
            if (number != ship.Number) { ship.Number = number; changed = true; }
        }
        foreach (var ship in missing)
        {
            var next = Enumerable.Range(1, MaximumNumber).Select(n => n.ToString("D3")).FirstOrDefault(n => !used.Contains(n))
                ?? throw new InvalidOperationException("001～050 已无可分配编号；旧档案保留，原始数据未被覆盖。");
            ship.Number = next; used.Add(next); changed = true;
        }
        var driving = ships.Where(s => s.IsDriving).OrderByDescending(s => s.ModifiedAt).ToList();
        foreach (var ship in driving.Skip(1)) { ship.IsDriving = false; changed = true; }
        return changed;
    }
    public static void Drive(IEnumerable<Ship> ships, Ship? selected, DateTime? gameSession)
    {
        if (selected is not null && ShipStatusRules.IsUnavailable(selected.Status))
            throw new InvalidOperationException("此舰船已损毁或待索赔，请先在更新状态中确认恢复，再开始驾驶。");
        var stoppedAt = DateTimeOffset.UtcNow;
        foreach (var ship in ships)
        {
            if (ship.Id == selected?.Id) ship.StartDrivingAt(stoppedAt);
            else ship.StopDrivingAt(stoppedAt);
        }
        // Driving is a temporary view state; do not alter the fleet's "recently modified" order.
        if (selected is not null) selected.DrivingSessionStartedAt = gameSession;
    }
    public static void Confirm(Ship ship, ShipStatus status, string location, DateTimeOffset now)
    {
        if (status.DamagePercent is { } damage && (!double.IsFinite(damage) || damage is < 0 or > 100)) throw new ArgumentException("损伤百分比必须在 0～100 之间。");
        var normalized = status.Copy();
        ShipStatusRules.Normalize(normalized);
        ship.PreviousStatus = new PreviousShipStatus { Location = ship.Location, Status = ship.Status.Copy() };
        ship.Status = normalized; ship.Status.ConfirmedAt = now;
        ship.Location = location;
        ship.LocationConfirmedAt = string.IsNullOrWhiteSpace(location) ? null : now;
        if (ShipStatusRules.IsUnavailable(ship.Status)) ship.StopDrivingAt(now);
        ship.StatusNeedsUpdate = false;
        ship.StatusNeedsUpdateSince = null;
        ship.ModifiedAt = DateTime.Now;
    }
    public static void ConfirmQuickStatusEdit(Ship ship, DateTimeOffset now)
    {
        // A deliberate quick-capsule selection is an explicit status confirmation,
        // just like saving the full status dialog. Location-only edits do not call this.
        ship.Status.ConfirmedAt = now;
        ship.StatusNeedsUpdate = false;
        ship.StatusNeedsUpdateSince = null;
        ship.ModifiedAt = now.LocalDateTime;
    }
    public static bool IsOverdue(Ship ship, DateTimeOffset now) => ship.Status.ConfirmedAt is { } at && now - at > TimeSpan.FromHours(72);
    public static string Confidence(Ship ship, DateTimeOffset now) => ship.StatusNeedsUpdate || ship.Status.ConfirmedAt is null
        ? "未知 / 待更新" : IsOverdue(ship, now) ? "状态待确认 · 超过72小时" : "已确认";
    public static string AvailabilityText(Availability value) => value switch { Availability.Available => "可用", Availability.ClaimPending => "待索赔", Availability.Destroyed => "损毁", _ => "可用状态未知" };
    public static string SupplyText(SupplyLevel value) => value switch { SupplyLevel.Full => "满载", SupplyLevel.Partial => "部分消耗", SupplyLevel.Empty => "耗尽", _ => "未知" };
    public static string HullText(ShipStatus value) => value.Hull switch { HullCondition.Intact => "完好", HullCondition.Damaged => value.DamagePercent is { } p ? $"受损 {p:0.#}%" : "受损 · 程度未知", HullCondition.Destroyed => "损毁", _ => "未知" };
}
