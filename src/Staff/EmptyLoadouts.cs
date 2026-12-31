using System;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Some mods list combat loadouts on an aircraft without defining what they carry (the Pacific 2027 fork's F-16 and
/// Block III Super Hornet "Strike ERAM" and "Strike Barracuda": no ERAM or Barracuda missile exists in any installed
/// mod), so the aircraft took off with nothing. A strike, anti-ship, SEAD/DEAD or air-to-air loadout that carries no
/// weapons is left out of the campaign's loadout choices.
/// </summary>
[HarmonyPatch(typeof(DynamicCampaignMod.Game.Units.UnitCatalog), "LoadAircraft")]
internal static class EmptyLoadouts
{
    internal static readonly string[] Armed = { "Strike", "AntiShip", "SEAD", "DEAD", "AirToAir", "CAS", "Decoy" };

    static void Postfix(string unitIni, AircraftSpec __result)
    {
        if (!Settings.HideEmptyLoadouts.Value || __result == null) return;
        try
        {
            bool Empty(LoadoutSpec l) => l != null && l.Weapons.Count == 0 && Armed.Any(p => (l.Name ?? "").StartsWith(p, StringComparison.OrdinalIgnoreCase));
            var gone = __result.Loadouts.Where(Empty).Select(l => l.Name).ToList();
            if (gone.Count == 0 || gone.Count == __result.Loadouts.Count) return;
            __result.Loadouts.RemoveAll(Empty);
            __result.LaterLoadouts?.RemoveAll(Empty);
            Plugin.Log.LogInfo($"Empty loadouts: {unitIni} lists {string.Join(", ", gone)} with no weapons defined; left out of the choices.");
        }
        catch (Exception e) { Plugin.Log.LogWarning("Empty loadouts: " + e.Message); }
    }
}

/// <summary>
/// The same empty loadouts in battle: the game's own flight-deck launch list (carriers and airfields) offered them
/// with a count of 999, and the aircraft launched with nothing. They are taken off each deck's list as it loads.
/// </summary>
[HarmonyPatch(typeof(SeaPower.FlightDeck), nameof(SeaPower.FlightDeck.LoadAircraftData))]
internal static class EmptyDeckLoadouts
{
    static void Postfix(SeaPower.FlightDeck __instance)
    {
        if (!Settings.HideEmptyLoadouts.Value || __instance?._vehiclesOnBoard == null) return;
        try
        {
            foreach (var v in __instance._vehiclesOnBoard)
            {
                if (v?.Loadouts == null || v.Loadouts.Count < 2) continue;
                bool Empty(SeaPower.Loadout l) => l != null && (l.AmmunitionAmounts == null || l.AmmunitionAmounts.Values.All(n => n <= 0)) &&
                                                   EmptyLoadouts.Armed.Any(a => (l.Name ?? "").StartsWith(a, StringComparison.OrdinalIgnoreCase));
                var gone = v.Loadouts.Where(Empty).ToList();
                if (gone.Count == 0 || gone.Count == v.Loadouts.Count) continue;
                foreach (var l in gone) v.Loadouts.Remove(l);
                Plugin.Log.LogInfo($"Empty loadouts (battle): {v._fileName} launch list without {string.Join(", ", gone.Select(l => l.Name))}.");
            }
        }
        catch (Exception e) { Plugin.Log.LogWarning("Empty loadouts (battle): " + e.Message); }
    }
}
