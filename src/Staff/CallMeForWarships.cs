using System;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// The core calls you into a fight only when its commanders' "Call me for" allows it, and by default only for battles it
/// judges important - so a surface group can be lost in an auto-resolved fight you never saw. With this rule, any fight in
/// which one of our groups with warships (not convoys or lone submarines) takes part calls you, unless that group's
/// commander has "Call me for" set to None. Option: Commanders / CallMeForWarships.
/// </summary>
[HarmonyPatch(typeof(CommandBattles), nameof(CommandBattles.Asks), new[] { typeof(CampaignSim), typeof(Engagement) })]
internal static class CallMeForWarships
{
    static void Postfix(CampaignSim sim, Engagement engagement, ref bool __result)
    {
        try
        {
            if (__result || !Settings.CallMeForWarships.Value || sim == null || engagement == null) return;
            var state = sim.State;
            if (!CommandBattles.PlayersBattle(state, engagement)) return;
            var ours = CommandBattles.Ours(state, engagement);
            bool warships = ours.Any(t => t.Convoy == null && t.Ships.Any(h =>
            {
                try { return !sim.Catalog.IsSubmarine(h.UnitIni); } catch { return true; }
            }) && (state.Command?.NodeOf(t.Id)?.Steering?.CallMe ?? CallMe.Important) != CallMe.None);
            if (warships) __result = true;
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Call me for warships: " + ex.Message); }
    }
}
