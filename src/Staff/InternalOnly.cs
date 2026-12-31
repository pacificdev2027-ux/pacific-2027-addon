using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Game.Units;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Stealth aircraft of both sides carry weapons in their bays only. The game gives an aircraft one fixed radar
/// cross-section whatever hangs under its wings, so external loads cost nothing. They are moved to DCM's list of
/// loadouts not in service: no new flight can take one, on the map or from a deck in battle, and a flight that
/// already carries one keeps it. With ExternalLoadsCostStealth on they stay on offer, behind the internal ones (the
/// campaign's commanders take the first that fits), and cost the aircraft its stealth instead: <see cref="ExternalLoads"/>.
/// </summary>
[HarmonyPatch(typeof(UnitCatalog), "LoadAircraft")]
internal static class InternalOnly
{
    private static readonly string[] F35B = { "AirToAir", "AirToAir_External_Developmental", "AirToAir_Extreme_Range_Developmental", "StrikePrecision_SDB_II", "StrikeStandoff", "CAS", "CASHeavy", "AntiShip_JSM_Developmental", "AntiShip_LRASM_ER_Developmental", "SEAD" };
    private static readonly string[] F35C = { "AirToAir", "AirToAir_Developmental_Wing_Mounted", "AirToAir_Extreme_Range_Developmental", "StrikeLongRange", "StrikeExtremeLongRange", "AntiShipHeavy", "AntiShipHeavy2", "CAS", "SEAD", "StrikeBlackbeardExt" };

    /// <summary>Loadouts with anything on the wings or under the body, by aircraft: known ones, on top of what <see cref="Read"/> finds.</summary>
    internal static readonly Dictionary<string, string[]> External = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["usn_f-35c"] = F35C,
        ["usn_f-35c_blk4"] = F35C,
        ["usmc_f-35b"] = F35B,
        ["usmc_f-35b_blk4"] = F35B,
        ["jasdf_f-35b"] = F35B,
        ["raaf_f-35a"] = new[] { "AirToAir", "StrikeHeavy", "CAS" },
        ["rok_f35a"] = new[] { "AirToAir", "AirToAirInterceptLongRange", "StrikeLongRange", "AntiShipHeavy", "CAS" },
        ["ran_f-35b"] = new[] { "AirToAir", "AirToAirIntercept", "StrikeStandoff", "CAS", "AntiShip", "AntiShipLongRange" },
        ["plaaf_j-20a"] = new[] { "AirToAirLongRange", "AirToAirIntercept" },
    };

    /// <summary>What the aircraft's own files say, so that stealth aircraft of any mod are covered. Read once.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>> Found = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"AirToAir_120" is "AirToAir" with other missiles.</summary>
    internal static bool IsExternal(string aircraft, string loadout)
    {
        if (aircraft == null || loadout == null) return false;
        if (Found.GetOrAdd(aircraft, Read).Contains(loadout)) return true;
        if (!External.TryGetValue(aircraft, out var names)) return false;
        if (loadout.EndsWith("_120", StringComparison.Ordinal)) loadout = loadout.Substring(0, loadout.Length - 4);
        return names.Contains(loadout, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A stealth aircraft here is one the game sees smaller than an ordinary fighter, with bays that open and a loadout that keeps everything in
    /// them. Its external loadouts are those with something on a station outside the bays. Aircraft without bays (KF-21) have nothing to choose.
    /// </summary>
    private static HashSet<string> Read(string aircraft)
    {
        var none = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var ini = SeaPower.Utils.openIniFile("/aircraft", "/" + aircraft + ".ini", logErrors: false); if (ini == null) return none;
            string Value(string section, string key) => (ini.readValue(section, key, "", performLogging: false) ?? "").Trim();
            if (Value("General", "UnitType").Equals("Helicopter", StringComparison.OrdinalIgnoreCase)) return none;
            var open = new List<int>(); var wings = new List<int>();
            for (int i = 1, n = ini.readValue("WeaponSystems", "NumberOfWeaponSystems", 0, performLogging: false); i <= n; i++)
                if (Value("WeaponSystem" + i, "Type").Equals("Hardpoint", StringComparison.OrdinalIgnoreCase)) (Value("WeaponSystem" + i, "OpenSystemAnimation") != "" ? open : wings).Add(i);
            if (open.Count == 0 || wings.Count == 0 || !ExternalLoads.Stealthy(aircraft)) return none;
            bool Carries(List<int> systems, string loadout) => systems.Any(i =>
            {
                for (int k = 1, n = ini.readValue("WeaponSystem" + i, "NumberOfStations", 0, performLogging: false); k <= n; k++) if (Value("WeaponSystem" + i + loadout, "Station" + k) != "") return true;
                return false;
            });
            var all = Value("WeaponSystems", "AvailableLoadouts").Split(',').Select(l => l.Trim()).Where(l => l != "").ToList();
            var outside = all.Where(l => Carries(wings, l)).ToList(); if (!all.Except(outside).Any(l => Carries(open, l))) return none;
            return new HashSet<string>(outside, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Stealth loadouts of {aircraft}: {e.Message}"); return none; }
    }

    static void Postfix(string unitIni, AircraftSpec __result)
    {
        if ((!Settings.StealthInternalOnly.Value && !Settings.ExternalLoadsCostStealth.Value) || __result?.Loadouts == null) return;
        try
        {
            var gone = __result.Loadouts.Where(l => IsExternal(unitIni, l?.Name)).ToList();
            if (gone.Count == 0) return;
            if (Settings.ExternalLoadsCostStealth.Value) { __result.Loadouts.RemoveAll(gone.Contains); __result.Loadouts.AddRange(gone); return; }
            bool Fights(LoadoutSpec l) => (l.Name ?? "").StartsWith("AirToAir", StringComparison.OrdinalIgnoreCase);
            // Never leave a fighter without an air-to-air loadout (a mod update may rename the internal one).
            if (!__result.Loadouts.Except(gone).Any(Fights) && gone.FirstOrDefault(Fights) is LoadoutSpec last) gone.Remove(last);
            __result.Loadouts.RemoveAll(gone.Contains);
            (__result.LaterLoadouts ??= new List<LoadoutSpec>()).AddRange(gone);
            Plugin.Log.LogInfo($"Internal weapons only: {unitIni} no longer offers {string.Join(", ", gone.Select(l => l.Name))}.");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Internal weapons only ({unitIni}): {e.Message}"); }
    }
}
