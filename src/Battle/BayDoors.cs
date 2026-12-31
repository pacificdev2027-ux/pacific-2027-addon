using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Weapon bays of aircraft close again. The game opens them when a target comes near range and leaves them open for as long as an attack order
/// is pending, even with the aircraft flying away from the target or waiting for a free guidance channel, and for 30 seconds after the last shot.
/// Here they shut after a few seconds without a shot, and open again for a pending attack only once the target is ahead and a channel is free.
/// A torpedo or bomb leaves only at the drop point, a moment of a second or two that a door in motion misses: on the run in to it the bay stays open.
/// </summary>
internal static class BayDoors
{
    private const float Rest = 6f, AheadDegrees = 25f, RunIn = 3f * 27.5595f; // 3 nm in the game's units

    private sealed class Bay { internal double Since = -1; internal bool Held; }
    private static readonly ConditionalWeakTable<WeaponSystemHardpoint, Bay> Bays = new ConditionalWeakTable<WeaponSystemHardpoint, Bay>();
    private static bool _failed;

    private static bool IsBay(WeaponSystemHardpoint w) =>
        !_failed && Settings.BaysClose.Value && w._closeSystemAnimation != null && w._openSystemAnimation != null && w._baseObject is Aircraft && w._vwp != null;

    private static void Fail(Exception e) { _failed = true; Plugin.Log.LogWarning("Bay doors: " + e); }

    /// <summary>Could the pending attack be fired soon: the target is ahead and, for a guided weapon, a channel is free.</summary>
    private static bool Ready(WeaponSystemHardpoint w, ObjectBase target, Vector3 place, Ammunition ammo)
    {
        var u = w._baseObject;
        bool Ahead(Vector3 at)
        {
            Vector3 way = at - u.transform.position, nose = u.transform.forward;
            way.y = nose.y = 0f;
            return Vector3.Angle(nose, way) <= AheadDegrees;
        }
        // a missile at a crossing target is fired towards the point ahead of it, which the aircraft turns to
        if (!Ahead(target != null ? target.transform.position : place) && !(u.Aligning && Ahead(u._alignmentPosition))) return false;
        return ammo?._ap == null || !ammo._ap._requiresGuidance || w.hasFreeWeaponChannel();
    }

    private static bool Dropped(Ammunition ammo) => ammo?._ap != null && (ammo._ap._type == Ammunition.Type.Torpedo || ammo._ap._type == Ammunition.Type.Bomb);

    /// <summary>A torpedo's drop point is right at the target, a bomb's up to its glide range before it.</summary>
    private static bool FarFromDrop(WeaponSystemHardpoint w, ObjectBase target, Vector3 place, Ammunition ammo)
    {
        if (ammo?._ap == null || ammo._ap._type != Ammunition.Type.Torpedo) return false;
        Vector3 way = (target != null ? target.transform.position : place) - w._baseObject.transform.position;
        way.y = 0f;
        return way.magnitude > RunIn;
    }

    [HarmonyPatch(typeof(WeaponSystemHardpoint), nameof(WeaponSystemHardpoint.OnUpdate))]
    internal static class UpdatePatch
    {
        static void Postfix(WeaponSystemHardpoint __instance, bool ____isLaunchingSalvo, Vector3 ____targetPosition)
        {
            var w = __instance;
            if (_failed || w._closeSystemAnimation == null || !IsBay(w)) return;
            try
            {
                if (w._vwp._moveToRestPositionTime > Rest) w._vwp._moveToRestPositionTime = Rest;   // no attack pending: the game shuts them itself after this time
                var bay = Bays.GetOrCreateValue(w);
                if (!w._executingEngageTask) { bay.Held = false; bay.Since = -1; return; }
                if (w._systemState != WeaponSystem.SystemState.SystemOpen) { bay.Since = -1; return; }
                double now = GameTime.missionElapsedTime;
                if (bay.Since < 0 || ____isLaunchingSalvo) bay.Since = now;
                if (Dropped(w._ammoForEngage) && !FarFromDrop(w, w._targetObject, ____targetPosition, w._ammoForEngage) && Ready(w, w._targetObject, ____targetPosition, w._ammoForEngage)) { bay.Since = now; return; }
                if (now - Math.Max(bay.Since, w._lastLaunchTime) < Rest) return;
                bay.Held = true;
                bay.Since = -1;
                w.closeSystem(0f);
            }
            catch (Exception e) { Fail(e); }
        }
    }

    [HarmonyPatch(typeof(WeaponSystemHardpoint), nameof(WeaponSystemHardpoint.openSystem))]
    internal static class OpenPatch
    {
        static bool Prefix(WeaponSystemHardpoint __instance, ref bool __result, Vector3 ____targetPosition)
        {
            if (_failed || __instance._closeSystemAnimation == null || !IsBay(__instance)) return true;
            try
            {
                if (!Bays.TryGetValue(__instance, out var bay) || !bay.Held) return true;
                if (!FarFromDrop(__instance, __instance._targetObject, ____targetPosition, __instance._ammoForEngage) && Ready(__instance, __instance._targetObject, ____targetPosition, __instance._ammoForEngage)) { bay.Held = false; return true; }
                return __result = false;
            }
            catch (Exception e) { Fail(e); return true; }
        }
    }
}
