using System;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.Base;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Base screen, Supply tab: "Airlift here" and "Airlift to fill" are the same transports, so both are greyed out while one is on its way here or
/// no transport is free. They stay busy until they are home and serviced; the line under the buttons says how many airlifts are left.
/// </summary>
[HarmonyPatch(typeof(BaseScreenViewModel), "BuildComing")]
internal static class AirliftButtons
{
    /// <summary>Airlifts that can still be sent: up to four transports of one kind from one field each.</summary>
    internal static int Left(CampaignState state, string side) =>
        state.Squadrons.Where(s => s.AirliftOf != null && s.SideId == side && state.OwnerOf(s.BaseId) == side)
            .Sum(s => s.Airframes.Where(a => a.Status == AirframeStatus.Ready).GroupBy(a => a.UnitIni).Sum(g => (g.Count() + Airlift.MaxAirframes - 1) / Airlift.MaxAirframes));

    /// <summary>Why no airlift can be ordered to this base now, or null.</summary>
    internal static string Refused(CampaignSim sim, BaseDefinition b)
    {
        if (sim.Airlift.Inbound(b)) return "An airlift is already on its way to " + b.name + ". The next can be ordered once it has unloaded.";
        if (Left(sim.State, sim.State.PlayerSideId) == 0) return "No airlift left: every transport is in the air, loading or being serviced.";
        return null;
    }

    static void Postfix(BaseScreenViewModel __instance)
    {
        try
        {
            if (Settings.StocksOrders.Value && __instance.AirliftEnabled && Refused(__instance._sim, __instance.LiftTo) is string why)
            {
                __instance.AirliftEnabled = false;
                __instance.AirliftTip = why;
            }
            StocksOrdersViewModel.RefreshShown();
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Airlift buttons: " + ex.Message); }
    }
}
