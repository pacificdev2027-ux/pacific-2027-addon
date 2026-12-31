using DynamicCampaignMod.Core.State;

namespace Pacific2027.Staff;

/// <summary>Spends a side's campaign points the way the core's own purchases do (check, then deduct).</summary>
internal static class Economy2027
{
    internal static int Points(CampaignState state, string side) => state.PointsOf(side);

    internal static bool TryPay(CampaignState state, string side, double cost, string what = null)
    {
        int c = (int)System.Math.Ceiling(cost);
        if (c <= 0) return true;
        if (state.PointsOf(side) < c) return false;
        state.Points[side] = state.PointsOf(side) - c;
        if (what != null && state.IsPlayerSide(side))
            state.Tell(side, $"{what}: {c} points.", MessageKind.Economy, MessageLevel.Routine);
        return true;
    }
}
