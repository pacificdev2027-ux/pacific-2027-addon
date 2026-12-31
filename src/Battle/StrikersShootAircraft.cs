using System;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// The game gives an air target the "never" priority (100) for a fighter that carries any air-to-ground weapon when
/// the target itself carries no air-to-air missiles: AEW, bombers, patrol aircraft and strike-loaded fighters are left
/// alone by anything on a strike loadout. For aircraft (whose: <see cref="SameRules"/>) that have air-to-air missiles, such a target in range gets
/// the game's ordinary air-to-air priority instead, so they shoot it on their own.
/// </summary>
[HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.GetFighterEngagePriority))]
internal static class StrikersShootAircraft
{
    private static readonly Func<ObjectBase, ObjectBase, float, int> AirPriority =
        AccessTools.MethodDelegate<Func<ObjectBase, ObjectBase, float, int>>(AccessTools.Method(typeof(ObjectBase), "GetAamAirTargetPriority"));
    private static bool _failedLogged;

    static void Postfix(ObjectBase __instance, ObjectBase target, float distanceInUnity, ref int __result)
    {
        if (__result < 100 || !Settings.StrikersShootAircraft.Value) return;
        try
        {
            if (!(__instance is Aircraft) || __instance.IsDestroyed || !SameRules.For(__instance) || __instance._ai == null) return;
            if (!(target is Aircraft || target is Helicopter) || target.IsDestroyed) return;
            var caps = __instance._currentLoadoutCapabilities;
            if (!caps.HasAAM || !caps.CanStrike) return; // only the strike-loadout case is changed
            if (__instance._taskforce?.RelationshipTo(target._taskforce) != RelationsState.Hostile) return;
            if (!__instance._ai.IsWithinEngagementRange(target, distanceInUnity)) return;
            __result = AirPriority(__instance, target, distanceInUnity);
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Strikers shoot aircraft: {e.GetBaseException().Message}; the game's own rule applies.");
            _failedLogged = true;
        }
    }
}
