using StarCitizenFleetManager.Models;

namespace StarCitizenFleetManager.Services;

/// <summary>Explicit user actions applied to a dialog draft, never to stored records on load.</summary>
public static class ShipStatusRules
{
    public static bool IsUnavailable(ShipStatus state) => state.Hull == HullCondition.Destroyed ||
        state.Availability is Availability.Destroyed or Availability.ClaimPending;

    public static void Normalize(ShipStatus state)
    {
        if (IsUnavailable(state))
        {
            state.Hull = HullCondition.Destroyed;
            if (state.Availability != Availability.ClaimPending)
            {
                state.Availability = Availability.Destroyed;
                state.DestroyedAt ??= DateTimeOffset.UtcNow;
            }
            else state.DestroyedAt = null;
            state.Missiles = state.Ammunition = SupplyLevel.Empty;
            state.NeedsResupply = false;
        }
        else
        {
            state.DestroyedAt = null;
            if (state.Missiles is SupplyLevel.Partial or SupplyLevel.Empty || state.Ammunition is SupplyLevel.Partial or SupplyLevel.Empty)
                state.NeedsResupply = true;
            else if (state.Missiles == SupplyLevel.Full && state.Ammunition == SupplyLevel.Full)
                state.NeedsResupply = false;
        }
        if (state.Hull != HullCondition.Damaged) state.DamagePercent = null;
    }

    private static void ResetSupplies(ShipStatus state)
    {
        state.Missiles = state.Ammunition = SupplyLevel.Unknown;
        state.NeedsResupply = false;
        state.DamagePercent = null;
        state.DestroyedAt = null;
    }

    public static string SetAvailability(ShipStatus state, Availability value)
    {
        if (value == Availability.Available && state.Availability == Availability.ClaimPending)
            return CompleteClaim(state);
        if (IsUnavailable(state) && value == Availability.Unknown)
            return "舰船仍为损毁状态。请先明确选择普通修复或索赔完成。";
        if (IsUnavailable(state) && value == Availability.Available)
        {
            ResetSupplies(state); state.Hull = HullCondition.Unknown; state.Availability = value;
            return "按普通恢复处理：可用；船体、导弹、实弹设为未知，请分别确认。";
        }
        state.Availability = value; Normalize(state);
        return value switch
        {
            Availability.Destroyed => "已联动：船体损毁、导弹与实弹耗尽；保存后结束该船驾驶。",
            Availability.ClaimPending => "已联动：待索赔、船体损毁、导弹与实弹耗尽；保存后结束该船驾驶。",
            _ => "已更新可用状态，未推断船体或弹量。"
        };
    }

    public static string SetHull(ShipStatus state, HullCondition value)
    {
        if (IsUnavailable(state) && value != HullCondition.Destroyed)
            return "损毁或待索赔期间不能单独修改船体。请先选择普通修复或索赔完成。";
        state.Hull = value; Normalize(state);
        return value == HullCondition.Destroyed
            ? "已联动：可用状态为损毁（已待索赔则保留）、导弹与实弹耗尽；保存后结束驾驶。"
            : "已更新船体，保留可用状态和弹量；受损无需填写百分比。";
    }

    public static string SetSupply(ShipStatus state, SupplyLevel value, bool missiles)
    {
        if (IsUnavailable(state)) return "损毁或待索赔期间弹量保持耗尽。请先明确舰船已恢复。";
        if (missiles) state.Missiles = value; else state.Ammunition = value;
        Normalize(state);
        return state.NeedsResupply ? "已更新弹量，并标记需要补给。" : "已更新弹量；两项均满载时自动取消补给标记。";
    }

    public static string SetNeedsResupply(ShipStatus state, bool value)
    {
        state.NeedsResupply = value; Normalize(state);
        return IsUnavailable(state) ? "损毁或待索赔优先，恢复后再判断补给需求。"
            : state.NeedsResupply == value ? "已更新补给标记，未推断具体弹量。"
            : state.NeedsResupply ? "已有弹量不足，仍需要补给。" : "导弹与实弹均满载，无需补给。";
    }

    public static string CompleteRepair(ShipStatus state)
    {
        if (!IsUnavailable(state)) return "舰船已恢复，普通维修只需更新船体，不会补满弹量。";
        ResetSupplies(state); state.Hull = HullCondition.Intact; state.Availability = Availability.Unknown;
        return "按普通修复处理：船体完好；可用状态、导弹与实弹设为未知，请重新确认。";
    }

    public static string CompleteClaim(ShipStatus state)
    {
        if (state.Availability != Availability.ClaimPending) return "请先将舰船标记为待索赔，再确认索赔完成。";
        ResetSupplies(state); state.Availability = Availability.Available; state.Hull = HullCondition.Intact;
        state.Ammunition = SupplyLevel.Full;
        return "按索赔完成处理：可用、船体完好、实弹满载；导弹为未知，请确认。不会自动开始驾驶或修改位置。";
    }
}
