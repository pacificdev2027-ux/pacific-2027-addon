using System;
using System.Collections.Generic;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// The base mod sends no aircraft at all to a fight with one of its hidden submarines, however close the enemy's airfields are.
/// When aircraft of ours are in such a fight, the enemy's fields in reach now send up to a flight of four fighters, by the base mod's
/// own rules: within its join distance, within the fighters' range, runway open, not flown in the last two hours, a third kept home.
/// No strike aircraft: the enemy still does not know where our ships are. Whether the flight pays off against our ships' strength is not
/// asked (the base mod's test for a contact with rings): it comes for our aircraft.
/// </summary>
[HarmonyPatch(typeof(Battles), nameof(Battles.EnemySorties))]
internal static class SubmarineFightFighters
{
    private const int Flight = 4;
    [ThreadStatic] private static bool _asked;   // the next HiddenSub question is the one that sends nobody

    internal sealed class Kept { public double RingNm; }

    static void Prefix(Battles __instance, Engagement engagement, ref int antiShip, ref int fighters, out Kept __state)
    {
        __state = null; _asked = false;
        if (!Settings.SubmarineFightFighters.Value || engagement == null || fighters <= 0 || !Battles.HiddenSub(engagement)
            || !Staff.CommanderEffects.IsOurs(__instance._state.Definition?.id)) return;
        __state = new Kept { RingNm = engagement.RingNm };
        antiShip = 0; fighters = Flight;
        engagement.RingNm = 0;                   // counted out as in a contact without rings: so many fighters, no odds
        _asked = true;
    }

    static Exception Finalizer(Exception __exception, Engagement engagement, List<AirfieldSortie> __result, Kept __state)
    {
        _asked = false;
        if (__state == null) return __exception;
        engagement.RingNm = __state.RingNm;
        if (__exception == null && __result != null)
            foreach (var s in __result) Plugin.Log.LogInfo($"Submarine fight {engagement.Id}: {s.Count} {s.UnitIni} come from {s.Squadron?.BaseId}.");
        return __exception;
    }

    [HarmonyPatch(typeof(Battles), nameof(Battles.HiddenSub))]
    internal static class HiddenSubPatch
    {
        static void Postfix(ref bool __result) { if (_asked) { _asked = false; __result = false; } }
    }
}
