using System;
using System.Linq;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// An aircraft ordered to drop several torpedoes dropped one: after each release the game ends the bay's whole engagement
/// (WeaponSystemHardpoint.ExecuteLaunch) and hands out the next torpedo as a new one, with a new reaction delay and
/// alignment, by which time the aircraft is past the drop point and has to come round again. While the same order still
/// has torpedoes to drop, the bay now stays on it, so the rest follow on the same pass at the bay's own release rate.
/// If the aircraft does pass the point first, the order stays open and the rest are dropped on the next pass.
/// </summary>
[HarmonyPatch(typeof(WeaponSystemHardpoint), "ExecuteLaunch")]
internal static class AirTorpedoSalvo
{
    private static bool _failedLogged;

    static bool Prefix(WeaponSystemHardpoint __instance, Vector3 aimPosition, ObjectBase ____baseObject, Ammunition ____ammoForEngage,
        ObjectBase ____targetObject, EngageTask ____takenEngageTask, ref double ____lastLaunchTime)
    {
        if (!Settings.AirTorpedoSalvo.Value) return true;
        try
        {
            var ap = ____ammoForEngage?._ap;
            var order = ____takenEngageTask;
            if (ap == null || order == null || ap._type != Ammunition.Type.Torpedo || ____baseObject == null || !____baseObject.IsAirUnit) return true;
            // The order stays in the aircraft's list only while it has more torpedoes to drop than this one.
            if (!____baseObject._currentEngageTasks.Contains(order) || order._shotsToFire < 1 || order._ammoId != ap._ammunitionFileName) return true;
            int loaded = __instance.getLoadedAmmoCount(ap._ammunitionFileName);
            if (loaded < 2) return true;

            __instance.launch(____targetObject, aimPosition, Vector3.zero,
                ____baseObject.getVelocityInUnity() * ____baseObject.getRootGameObject().transform.forward);
            if (__instance.getLoadedAmmoCount(ap._ammunitionFileName) >= loaded) return true; // nothing left the bay: the game's own way
            ____lastLaunchTime = GameTime.missionElapsedTime;
            if (--order._shotsToFire < 1) ____baseObject.RemoveEngageTask(order);
            Plugin.Log.LogInfo($"Torpedo salvo: {____baseObject.getUIDAndName()} dropped one, {Math.Max(0, order._shotsToFire) + 1} to go.");
            return false;
        }
        catch (Exception e)
        {
            if (!_failedLogged) { _failedLogged = true; Plugin.Log.LogWarning("Torpedo salvo: " + e); }
            return true;
        }
    }
}
