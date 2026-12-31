using System;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// A missile passes the ship that fired it and its own side's missiles, but any other ship of its own side in the way was hit:
/// a frigate's anti-ship missiles blew up on the destroyer beside it. Nothing in the game checks the line of fire, and a
/// formation does not open one. A missile now passes ships of its own side as well, unless it is heading for that ship
/// (its seeker took the wrong one, or it was ordered to). Both sides alike; torpedoes and guns are unchanged.
/// </summary>
[HarmonyPatch(typeof(WeaponBase), "ResolveCollisionCandidate")]
internal static class MissilesPassOwnShips
{
    private static bool _failedLogged;
    private static int _lastTold;

    static bool Prefix(WeaponBase __instance, Collider collider, ref RaycastHit hitInfo, bool fromSweep, ref bool __result)
    {
        try
        {
            if (!(__instance is Missile) || collider == null || !Settings.MissilesPassOwnShips.Value) return true;
            var hit = fromSweep ? hitInfo.transform : collider.transform;
            var ship = hit == null ? null : hit.root.GetComponentInChildren<ObjectBase>();
            if (!(ship is Vessel) || ship._taskforce == null || ship._taskforce != __instance._taskforce) return true;
            if (__instance.CurrentTarget == ship || __instance.CurrentIntendedTargetObject == ship) return true;
            if (_lastTold != __instance.UniqueID)
            {
                _lastTold = __instance.UniqueID;
                Plugin.Log.LogInfo($"Missiles pass own ships: {__instance._ap?._ammunitionFileName} went past {ship.name} instead of hitting it.");
            }
            __result = false; // as the game does for its own launcher: look at the next thing in the way
            return false;
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Missiles pass own ships: {e.GetBaseException().Message}; the game's own rule applies.");
            _failedLogged = true;
            return true;
        }
    }
}
