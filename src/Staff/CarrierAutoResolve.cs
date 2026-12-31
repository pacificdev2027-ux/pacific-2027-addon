using System;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.Contact;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Auto-resolve and RESOLVE are two quick clicks, and a carrier with her whole air wing was lost to them. With a carrier of
/// ours in the battle the first click on Auto-resolve only says so; a second one, at least a second later, goes on.
/// Option: Commanders / WarnCarrierAutoResolve.
/// </summary>
[HarmonyPatch(typeof(DeploymentViewModel), "AutoResolveBattle")]
internal static class CarrierAutoResolve
{
    private static Engagement _warned;
    private static float _at;

    static bool Prefix(DeploymentViewModel __instance)
    {
        try
        {
            if (!Settings.WarnCarrierAutoResolve.Value) return true;
            var sim = __instance._sim;
            var engagement = __instance._engagement;
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (_warned == engagement) return now - _at >= 1f;
            var carrier = __instance.Groups.Where(g => g.Deploy).Select(g => g.Mover).OfType<TaskForce>()
                .Where(t => t.SideId == engagement.PlayerSideId).SelectMany(t => t.Ships)
                .FirstOrDefault(h => CarrierAir.IsCarrier(sim.Catalog, sim.Catalog.Ship(h.UnitIni), h));
            if (carrier == null) return true;
            _warned = engagement;
            _at = now;
            __instance.Message = $"{carrier.Name} is in this battle and can be lost with her air wing. PLAY BATTLE to fight it yourself, or click Auto-resolve again.";
            return false;
        }
        catch (Exception e) { Plugin.Log.LogWarning("Carrier auto-resolve: " + e.Message); return true; }
    }
}
