using System;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// DCM pays its enemy no income and cancels its yard orders: it brings the enemy whole groups instead. A home port is
/// restocked with the weakest surface group there is (for China always a 054A and two 056As), and everyday arrivals
/// answer our groups, mostly submarines, with escort groups; so once its first destroyers were sunk nearly every
/// surface fight was 054s and 056s. One home restock and one everyday arrival at a time are now drawn from the surface
/// action groups (Chinese destroyer groups, Russian cruiser and Udaloy groups) instead. DCM keeps an arrival on record
/// for 48 h after it is placed, sunk or not, and in the save: while one is on record no other comes by that way, so
/// sinking them still counts. DCM's own rules (home waters, open ocean, the cap on the enemy's fleet) still apply.
/// </summary>
[HarmonyPatch(typeof(Cast), nameof(Cast.Decide))]
internal static class EnemyDestroyerGroups
{
    private const string Kind = "surfaceAction";
    [ThreadStatic] private static bool _inner;

    static bool Prefix(Cast __instance, ref Arrival __result, string sideId, string region, ArrivalPurpose purpose, string kind,
        GeoPoint? goal, bool inPort, DateTime? due, double? fit, double fitLeast, string portId, bool his)
    {
        if (_inner || kind != null || !Settings.EnemyDestroyerGroups.Value) return true;
        if (purpose != ArrivalPurpose.Home && purpose != ArrivalPurpose.Everyday) return true;
        try
        {
            var state = __instance._state;
            if (state.IsPlayerSide(sideId) || !state.AiSides.TryGetValue(sideId, out var ai)) return true;
            if (ai.Arrivals.Any(a => a.Purpose == purpose && GroupTemplates.ById(state, a.TemplateId)?.kind == Kind)) return true;

            _inner = true;
            Arrival drawn;
            // At home any size may come (a group of 4 or more is free to sail, a smaller one guards the port); at sea the
            // one nearest the strength DCM wanted against that group of ours, and DCM charges its strength as usual.
            try
            {
                drawn = __instance.Decide(sideId, region, purpose, Kind, goal, inPort, due, null, double.MaxValue,
                    purpose == ArrivalPurpose.Home ? null : fit, purpose == ArrivalPurpose.Home ? 0.0 : fitLeast, portId, false, his);
            }
            finally { _inner = false; }
            if (drawn == null) return true;
            __result = drawn;
            Plugin.Log.LogInfo($"Enemy destroyer groups: {purpose} arrival {drawn.TemplateId} in {region ?? "?"}{(portId != null ? " at " + portId : "")}: {string.Join(", ", drawn.Classes)}.");
            return false;
        }
        catch (Exception e) { Plugin.Log.LogWarning("Enemy destroyer groups: " + e.Message); return true; }
    }
}
