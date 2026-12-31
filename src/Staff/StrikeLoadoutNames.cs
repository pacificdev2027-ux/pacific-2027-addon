using System;
using System.Collections.Generic;
using DynamicCampaignMod.Core.Sim;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Staff;

/// <summary>
/// The campaign counts a loadout as a strike loadout only by its key: it must start with "Strike" or "LandAttack". Some
/// aircraft mods key theirs by the weapon instead (the B-2's "JASSM"), though the game's own loadout names call them
/// "Land Attack (JASSM)"; such a flight could never be given Strike a base. A loadout whose shown name starts with
/// "Land Attack" or "Strike" now counts too. The campaign's own checks on the weapons (able to hit land, release
/// range, SAM cover) still decide whether the strike is allowed.
/// </summary>
[HarmonyPatch(typeof(BaseStrikes), nameof(BaseStrikes.StrikeLoadout), typeof(string))]
internal static class StrikeLoadoutNames
{
    private static readonly Dictionary<string, bool> Known = new Dictionary<string, bool>(StringComparer.Ordinal);
    private static readonly object Gate = new object();
    private static bool _failedLogged;

    static void Postfix(string loadout, ref bool __result)
    {
        if (__result || string.IsNullOrEmpty(loadout) || !Settings.StrikeLoadoutNames.Value) return;
        try
        {
            lock (Gate)
            {
                if (Known.TryGetValue(loadout, out bool known)) { __result = known; return; }
            }
            var lang = Singleton<LanguageResourceHandler>.Instance;
            if (lang == null) return; // not cached: ask again once the language is loaded
            string shown = ShownLoadoutNames.Original(loadout);
            bool strike = !string.IsNullOrEmpty(shown) && shown != loadout && shown != "UNINITIALISED" &&
                          (shown.StartsWith("Land Attack", StringComparison.OrdinalIgnoreCase) ||
                           shown.StartsWith("Strike", StringComparison.OrdinalIgnoreCase));
            lock (Gate) Known[loadout] = strike;
            if (strike) Plugin.Log.LogInfo($"Strike loadouts: '{loadout}' (shown as \"{shown}\") counts as a strike loadout.");
            __result = strike;
        }
        catch (Exception e)
        {
            if (!_failedLogged) { _failedLogged = true; Plugin.Log.LogWarning("Strike loadout names: " + e.Message); }
        }
    }
}
