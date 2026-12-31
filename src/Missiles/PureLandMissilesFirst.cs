using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;

namespace Pacific2027.Missiles;

/// <summary>
/// A group's strike on land takes missiles that can only hit land first, and those that can also hit ships (Maritime Strike Tomahawk) only when the
/// others are used up. The core goes by warhead weight alone. The menu says how many anti-ship missiles a strike would take. Both sides alike.
/// </summary>
internal static class PureLandMissilesFirst
{
    private static bool HitsShips(IUnitCatalog catalog, string ammo) => catalog.Weapon(ammo)?.Asuw == true;

    [HarmonyPatch(typeof(BaseStrikes), "Launch")]
    internal static class LaunchPatch
    {
        static void Prefix(BaseStrikes __instance, TaskForce group, GeoPoint at, int count, ref IReadOnlyDictionary<string, int> limit)
        {
            if (!Settings.LandMissilesFirst.Value) return;
            try
            {
                var can = __instance.Firable(group, at, limit);
                var both = can.Keys.Where(k => HitsShips(__instance._catalog, k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
                if (both.Count == 0 || both.Count == can.Count) return;
                int rest = Math.Max(0, count - can.Where(e => !both.Contains(e.Key)).Sum(e => e.Value));
                foreach (var k in both) { can[k] = Math.Min(rest, can[k]); rest -= can[k]; }
                limit = can;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Land missiles first: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(OrdersMenu), "SeaStrikeEntries")]
    internal static class MenuPatch
    {
        [HarmonyPriority(Priority.Low)] // after "Strike launchers" has been added
        static void Postfix(CampaignSim sim, TaskForce group, List<OrderEntry> entries)
        {
            if (!Settings.LandMissilesFirst.Value) return;
            try
            {
                foreach (var e in entries.Where(e => e.By == group && e.Key != null && e.Key.StartsWith("seastrike")).SelectMany(e => e.Children))
                {
                    if (e.Salvo <= 0 || !e.Target.HasValue) continue;
                    int landOnly = sim.Strikes.LoadInReach(group, e.Target.Value).Where(l => !HitsShips(sim.Catalog, l.Key)).Sum(l => l.Value), taken = e.Salvo - landOnly;
                    if (taken > 0) e.Header += taken == e.Salvo ? " · all anti-ship missiles" : $" · {taken} of them anti-ship missiles";
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("Land missiles first, menu: " + e.Message); }
        }
    }
}
