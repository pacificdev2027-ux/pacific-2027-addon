using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.Strategy;
using HarmonyLib;
using Pacific2027.Missiles;

namespace Pacific2027.Staff;

/// <summary>
/// The core's catalogue can limit ship classes only. "strikes.aircraftLimits" says how many of an aircraft type a country may have ashore, those on order counted, as with ships: what is lost can be bought again, but no country grows past it.
/// The Shipyards list shows it in the column the ships use. Aircraft aboard carriers have their own refill rules and do not count.
/// </summary>
internal static class AircraftLimit
{
    private static int? Most(CampaignState state, CatalogueEntry entry) =>
        entry is { aircraft: true } && entry.nation != null && MissileData.For(state.Definition.FilePath)?.AircraftLimits.TryGetValue(entry.nation + "|" + entry.unit, out int most) == true ? most : null;

    private static int Have(CampaignState state, CatalogueEntry entry)
    {
        int n = 0;
        foreach (var q in state.Squadrons)
            if (q.SideId == entry.side && (q.Nation ?? state.Definition.bases.FirstOrDefault(b => b.id == q.BaseId)?.nation) == entry.nation) n += q.Airframes.Count(a => a.UnitIni == entry.unit);
        foreach (var o in state.BuildOrders) if (o.SideId == entry.side && o.Aircraft && o.UnitIni == entry.unit && o.Nation == entry.nation && o.HullId == 0) n += o.Count;
        return n;
    }

    private static string Refused(CampaignState state, CatalogueEntry entry, string name, int asked)
    {
        if (Most(state, entry) is not int most) return null;
        int have = Have(state, entry); if (have + asked <= most) return null;
        return have >= most ? $"No more {name}: you have or have ordered {have}, and {most} is the most there can be." : $"Only {most - have} more {name} can be had: {most} is the most, and you have or have ordered {have}.";
    }

    [HarmonyPatch(typeof(Shipyards), nameof(Shipyards.Order))]
    internal static class OrderPatch
    {
        private static bool Prefix(Shipyards __instance, CampaignState ____state, CatalogueEntry entry, int aircraft, ref string __result)
        {
            string no = Refused(____state, entry, entry == null ? "" : __instance.NameOf(entry), aircraft > 0 ? aircraft : 4);
            if (no == null) return true;
            __result = no; return false;
        }
    }

    /// <summary>Aircraft asked for from the staff, in a career.</summary>
    [HarmonyPatch(typeof(Admiralty), "Answer")]
    internal static class RequestPatch
    {
        private static bool Prefix(CampaignState ____state, RequestClass asked, ref RequestResult __result)
        {
            if (asked?.Entry == null || !asked.Aircraft || asked.HullId != 0) return true;
            string no = Refused(____state, asked.Entry, asked.Name, Math.Max(1, asked.Count));
            if (no == null) return true;
            __result = new RequestResult { Answer = RequestAnswer.Refused, Refused = no }; return false;
        }
    }

    [HarmonyPatch(typeof(ProcurementViewModel), "FillRow")]
    internal static class RowPatch
    {
        private static void Postfix(ShipyardRow row, CampaignSim ____sim)
        {
            if (Most(____sim.State, row.Entry) is not int most) return;
            int have = Have(____sim.State, row.Entry); row.Service = $"{have} / {most}"; row.ServiceFull = have >= most;
            row.Tip ??= "Yours ashore and on order, of the most this country may have. What is lost can be bought again.";
        }
    }
}
