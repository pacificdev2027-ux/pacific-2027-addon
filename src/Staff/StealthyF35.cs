using System;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Game.Units;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// F-35s fly CAP and other air-to-air missions with their weapons in the bays only. The campaign picks the first
/// air-to-air loadout an aircraft lists, which for most F-35 mods is "AirToAir" (two AIM-9X on the wing pylons).
/// Here an F-35's internal-only air-to-air loadouts ("AirToAirLongRange", "...clean") are moved ahead of the rest.
/// Note: the game gives an aircraft one fixed radar cross-section, so external stores are only visual.
/// </summary>
[HarmonyPatch(typeof(UnitCatalog), "LoadAircraft")]
internal static class StealthyF35
{
    static void Postfix(string unitIni, AircraftSpec __result)
    {
        if (!Settings.StealthyF35.Value || __result?.Loadouts == null || unitIni == null) return;
        try
        {
            if (unitIni.IndexOf("f-35", StringComparison.OrdinalIgnoreCase) < 0) return;
            var clean = __result.Loadouts.Where(l => InternalOnly(l.Name)).ToList();
            if (clean.Count == 0) return;
            __result.Loadouts.RemoveAll(l => clean.Contains(l));
            __result.Loadouts.InsertRange(0, clean);
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Stealthy F-35 loadouts for {unitIni}: {e.Message}"); }
    }

    /// <summary>The F-35 mods' air-to-air loadouts that carry nothing outside (checked against each mod's ini).</summary>
    internal static bool InternalOnly(string name)
    {
        if (string.IsNullOrEmpty(name) || !name.StartsWith("AirToAir", StringComparison.OrdinalIgnoreCase)) return false;
        return name.Equals("AirToAirLongRange", StringComparison.OrdinalIgnoreCase)
            || name.Equals("AirToAirInterceptLongRange", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("clean", StringComparison.OrdinalIgnoreCase);
    }
}
