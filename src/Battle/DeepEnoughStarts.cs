using System;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.Contact;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// As a battle starts, the campaign moves a ship that has too little water around her (a submarine 30 m, a ship 20 m, checked over about
/// 3 nm each way) to the nearest place that has it, and says so only in the log: a submarine dragged to a place of the player's choice began
/// miles from it. The deployment map now shows her where she will really start, while she is dragged, and says why.
/// Same rule as the campaign's (Battles.Afloat), for a ship on her own or dispersed; formations are fitted by the campaign itself.
/// </summary>
internal static class DeepEnoughStarts
{
    private static string _said;
    private static bool _failed;

    /// <summary>Where a ship placed here would start; the place itself if it is deep enough or no better one is in her zone.</summary>
    internal static GeoPoint StartOf(NavGrid nav, GeoPoint at, bool submarine, GeoPoint centre, double zoneNm) =>
        nav.OpenWaterNear(at, 20.0, Depth(submarine), p => GeoPoint.DistanceNm(centre, p) <= zoneNm) ?? at;

    internal static int Depth(bool submarine) => submarine ? 30 : 20; // metres, as in Battles.Afloat

    private static GeoPoint Fit(CampaignSim sim, TaskForce force, Hull ship, GeoPoint at, out string why)
    {
        why = null;
        bool sub = sim.Catalog.IsSubmarine(ship.UnitIni);
        var to = StartOf(sim.Battles._nav, at, sub, force.Position, Battles.DeployZoneNm(force));
        if (GeoPoint.DistanceNm(at, to) > 0.2) why = $"Too shallow there for {ship.Name}: {(sub ? "a submarine" : "a ship")} starts with at least {(sub ? 100 : 65)} ft of water all around. She starts at the nearest place that has it.";
        return to;
    }

    private static void Tell(DeploymentViewModel model, string why)
    {
        if (why != null) model.Message = why;
        else if (_said != null && model.Message == _said) model.Message = "";
        _said = why;
    }

    private static void Failed(Exception ex)
    {
        if (_failed) return;
        _failed = true;
        Plugin.Log.LogWarning("Deep enough starts: " + ex);
    }

    [HarmonyPatch(typeof(DeploymentViewModel), "OurRow")]
    internal static class FirstPatch
    {
        static void Postfix(DeployGroup __result, CampaignSim ____sim, Engagement ____engagement)
        {
            try
            {
                if (__result?.Mover is TaskForce t && t.Ships.Count == 1 && !Battles.DeployLocked(____engagement)) __result.Position = Fit(____sim, t, t.Ships[0], __result.Position, out _);
            }
            catch (Exception ex) { Failed(ex); }
        }
    }

    [HarmonyPatch(typeof(DeploymentViewModel), "MoveGroup")]
    internal static class GroupPatch
    {
        static void Postfix(DeploymentViewModel __instance, DeployGroup group, CampaignSim ____sim, Engagement ____engagement)
        {
            try
            {
                if (!(group.Mover is TaskForce t) || t.Ships.Count == 0 || t.Ships.Count > 1 && !group.Dispersed || Battles.DeployLocked(____engagement)) return;
                group.Position = Fit(____sim, t, t.Ships[0], group.Position, out var why);
                Tell(__instance, why);
            }
            catch (Exception ex) { Failed(ex); }
        }
    }

    [HarmonyPatch(typeof(DeploymentViewModel), "MoveShip")]
    internal static class ShipPatch
    {
        static void Postfix(DeploymentViewModel __instance, DeployGroup group, DeployShip ship, CampaignSim ____sim, Engagement ____engagement)
        {
            try
            {
                if (!(group.Mover is TaskForce t) || !group.Dispersed || DeploymentViewModel.IsLeader(group, ship) || Battles.DeployLocked(____engagement)) return;
                ship.Position = Fit(____sim, t, ship.Hull, ship.Position, out var why);
                Tell(__instance, why);
            }
            catch (Exception ex) { Failed(ex); }
        }
    }
}
