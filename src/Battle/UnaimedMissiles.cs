using System;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// An anti-ship missile fired at the place where a ship was last known names no target until its own radar finds one. The game means to
/// judge such a missile by its course, but the check before that compares the missile's side with itself, so it is always left out until
/// its radar is on, a few miles off. Ships on Weapons Tight fire only at threats: they let it come. The same went for a missile aimed at a
/// ship close by that is not in the same formation. Both now count as threats to every ship they come close to. For both sides.
/// </summary>
[HarmonyPatch(typeof(ObjectBase), nameof(ObjectBase.isDangerous))]
internal static class UnaimedMissiles
{
    private const float NmPerUnit = 0.036285132f, NeighbourNm = 10f;
    private static bool _failedLogged;

    static void Postfix(ObjectBase __instance, ObjectBase target, ref bool __result)
    {
        if (__result || !(__instance is Missile missile) || !(target is Vessel) || !Settings.UnaimedMissiles.Value) return;
        try
        {
            if (target.IsDestroyed || missile.IsDestroyed || missile._isTargetAirborne || missile._ap == null || missile._ap._targetType != Ammunition.Target.ASuW) return;
            if (missile._taskforce == null || target._taskforce == null || target._taskforce.RelationshipTo(missile._taskforce) != RelationsState.Hostile) return;
            var aim = missile.CurrentTarget;
            if (aim != null)
            {
                __result = aim is Vessel && aim._taskforce == target._taskforce && (aim.transform.position - target.transform.position).magnitude * NmPerUnit <= NeighbourNm;
                return;
            }
            var way = (target.transform.position - missile.transform.position) * NmPerUnit;
            var nose = missile.transform.forward;
            __result = ThreatCourse.ComesClose(way.x, way.z, nose.x, nose.z);
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Unaimed missiles: {e.GetBaseException().Message}; the game's own rule applies.");
            _failedLogged = true;
        }
    }
}
