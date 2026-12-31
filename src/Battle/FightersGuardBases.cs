using System;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// The game lets fighters take on missiles by themselves only when those are on their way to a ship. For aircraft (whose: <see cref="SameRules"/>)
/// a missile on its way to a friendly base, battery or other unit ashore now counts the same, with the game's own limits: only missiles that can be
/// intercepted, one fighter for each, and none that something is already flying at. The rest stays the game's: Weapons Free, whether the
/// fighter gets there in time, and the standing order "Fighters do not engage anti-ship missiles" for the missiles it is about.
/// </summary>
[HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.GetFighterEngagePriority))]
internal static class FightersGuardBases
{
    private static readonly Func<ObjectBase, ObjectBase, float, int> Shots =
        AccessTools.MethodDelegate<Func<ObjectBase, ObjectBase, float, int>>(AccessTools.Method(typeof(ObjectBase), "CountLiveIncomingShots"));
    private static readonly Func<ObjectBase, ObjectBase, float, int> Fighters =
        AccessTools.MethodDelegate<Func<ObjectBase, ObjectBase, float, int>>(AccessTools.Method(typeof(ObjectBase), "CountAlliedAamFightersEngaging"));
    private static bool _failedLogged;

    static void Postfix(ObjectBase __instance, ObjectBase target, float distanceInUnity, ref int __result)
    {
        if (__result < 100 || !(target is Missile missile) || !Settings.FightersGuardBases.Value) return;
        try
        {
            if (!(__instance is Aircraft me) || me.IsDestroyed || me._taskforce == null || !SameRules.For(me) || !me._currentLoadoutCapabilities.HasAAM) return;
            if (!missile._isInterceptable || missile.IsDestroyed || missile._ap == null || missile._ap._ballisticLoft) return;
            var at = missile.CurrentTarget != null ? missile.CurrentTarget : missile.CurrentIntendedTargetObject;
            if (!(at is LandUnit) || at.IsDestroyed || me._taskforce.RelationshipTo(at._taskforce) != RelationsState.Friendly) return;
            if (Shots(me, missile, distanceInUnity) > 0 || Fighters(me, missile, distanceInUnity) > 0) return;
            __result = Mathf.Clamp(Mathf.RoundToInt(distanceInUnity / 27.559496f - 80f), 1, 99); // as the game rates a missile on its way to a ship
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Fighters guard bases: {e.GetBaseException().Message}; the game's own rule applies.");
            _failedLogged = true;
        }
    }
}
