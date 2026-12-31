using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Pacific2027.Missiles;

namespace Pacific2027.Map;

/// <summary>
/// A launcher vehicle whose missiles are guided by a separate radar vehicle cannot fire without it: the game drops every
/// shot. DCM brings the radars of a Hawk battery only. Which vehicles ours need stands in the campaign's batteries/radars;
/// they stand 0.15 nm away and, like Hawk's, count as parts of the battery, not as units of their own.
/// </summary>
[HarmonyPatch(typeof(Battles), "DefenderUnits")]
internal static class LauncherRadars
{
    static void Postfix(Battles __instance, BaseDefinition b, BaseDefender defender, int index, GeoPoint spot, GeoPoint facing, bool objective, Func<string> tag, List<BattleUnit> __result)
    {
        try
        {
            var state = __instance._state;
            if (__result == null || defender?.UnitIni == null || !Settings.LauncherRadars.Value || !Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
            var radars = MissileData.For(state.Definition.FilePath)?.LauncherRadars;
            if (radars == null || !radars.TryGetValue(defender.UnitIni, out var needed)) return;
            for (int i = 0; i < needed.Count; i++)
            {
                if (__result.Any(u => u.UnitIni == needed[i])) continue;
                var unit = __instance.DefenceUnit(b, needed[i], index, null, GeoPoint.Offset(spot, 180 + i * 90, Invasions.CompanionNm), facing, objective, tag);
                unit.DefenderId = defender.Id;
                unit.Part = true;
                __result.Add(unit);
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Launcher radars: " + ex.Message); }
    }
}
