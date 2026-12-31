using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Map;

/// <summary>
/// A fight you play brings in every field within reach (about 250 nm) and the SAM sites and batteries of the places beside
/// them - with the 2027 defences that can be dozens of sites, all stacked on the map. Keep the fields whose aircraft are in
/// the fight, plus the nearest few within a set distance (options: Battles / MaxDefenceFields, MaxDefenceNm), and always each
/// side's nearest field. The core names only the home fields of flights already up (sources); aircraft called in from a field
/// before the battle are read from its plan, else their own field is missing and they have nowhere to land.
/// </summary>
[HarmonyPatch(typeof(Battles), "FieldsInReach")]
internal static class BattleSize
{
    private static BattlePlan _plan;

    /// <summary>The plan whose fields are being put on the map.</summary>
    [HarmonyPatch(typeof(Battles), nameof(Battles.PlaceFields))]
    internal static class PlanPatch
    {
        static void Prefix(BattlePlan plan) => _plan = plan;
        static void Finalizer() => _plan = null;
    }

    private static HashSet<string> Homes(Battles battles, Engagement engagement)
    {
        var homes = new HashSet<string>();
        if (_plan?.Engagement != engagement) return homes;
        foreach (var u in _plan.Units.Where(u => u.Kind == BattleUnitKind.Aircraft && u.Airframe != null))
        {
            var home = BattleFields.FieldOf(battles._state.Definition, u.Flight == null ? u.Squadron?.BaseId : battles._air.DestinationOf(u.Flight)?.BaseId);
            if (home != null) homes.Add(home.id);
        }
        return homes;
    }

    static void Postfix(Battles __instance, Engagement engagement, ICollection<string> sources, ref List<BaseDefinition> __result)
    {
        try
        {
            if (__result == null || __result.Count == 0 || engagement == null) return;
            var state = __instance._state;
            int most = Math.Max(0, Settings.MaxDefenceFields.Value);
            double nm = Math.Max(10, Settings.MaxDefenceNm.Value);
            var at = engagement.Point;
            var homes = Homes(__instance, engagement);
            var keep = __result.Where(b => sources != null && sources.Contains(b.id) || homes.Contains(b.id)).ToList();
            keep.AddRange(__result.Where(b => !keep.Contains(b))
                .Select(b => (B: b, Nm: GeoPoint.DistanceNm(at, state.Position(b))))
                .Where(x => x.Nm <= nm).OrderBy(x => x.Nm).Take(most).Select(x => x.B));
            foreach (var side in __result.GroupBy(b => state.OwnerOf(b.id)).Where(g => !g.Any(keep.Contains)).ToList())
                keep.Add(side.OrderBy(b => GeoPoint.DistanceNm(at, state.Position(b))).First());
            if (keep.Count < __result.Count)
                __result = __result.Where(keep.Contains).ToList();
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Battle size: " + ex.Message); }
    }
}
