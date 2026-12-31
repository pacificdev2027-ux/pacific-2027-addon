using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// An aircraft on its torpedo run gave up at the very moment of the drop: only inside the drop range, about a second long,
/// does the game check that the submarine is still a live contact (WeaponSystemHardpoint.UpdateEngageInterruptors), and a
/// contact held by buoys fades often on the run-in. The torpedo looks for the target itself, so the crew now drops when the
/// contact was held within the last minute. For both sides. A target never detected still can't be attacked.
/// </summary>
internal static class AirTorpedoContact
{
    private const double Memory = 60;

    private sealed class Held { internal ObjectBase Target; internal double At = double.MinValue; }
    private static readonly ConditionalWeakTable<WeaponSystem, Held> Contacts = new ConditionalWeakTable<WeaponSystem, Held>();
    private static bool _failedLogged;

    private static bool TorpedoRun(WeaponSystem w) =>
        w._targetObject != null && w._ammoForEngage?._ap != null && w._ammoForEngage._ap._type == Ammunition.Type.Torpedo && w._baseObject != null && w._baseObject.IsAirUnit;

    /// <summary>The target is a contact now.</summary>
    internal static void Seen(WeaponSystem w, ObjectBase target)
    {
        var held = Contacts.GetOrCreateValue(w);
        held.Target = target;
        held.At = GameTime.missionElapsedTime;
    }

    private static void Fail(Exception e)
    {
        if (!_failedLogged) { _failedLogged = true; Plugin.Log.LogWarning("Torpedo contact: " + e); }
    }

    [HarmonyPatch(typeof(WeaponSystemHardpoint), "CheckMaxRange")]
    internal static class WatchPatch
    {
        static void Prefix(WeaponSystemHardpoint __instance)
        {
            try
            {
                if (TorpedoRun(__instance) && __instance._targetObject.GetMapVehicle(__instance._baseObject._taskforce) != null) Seen(__instance, __instance._targetObject);
            }
            catch (Exception e) { Fail(e); }
        }
    }

    [HarmonyPatch(typeof(WeaponSystemHardpoint), "UpdateEngageInterruptors")]
    internal static class DropPatch
    {
        static void Prefix(WeaponSystemHardpoint __instance, out bool __state)
        {
            __state = false;
            try
            {
                if (__instance._ignoreIfUndetected || !TorpedoRun(__instance) || !Contacts.TryGetValue(__instance, out var held)) return;
                if (held.Target != __instance._targetObject || GameTime.missionElapsedTime - held.At > Memory) return;
                __instance._ignoreIfUndetected = __state = true; // for this one check only
            }
            catch (Exception e) { Fail(e); }
        }

        static void Finalizer(WeaponSystemHardpoint __instance, bool __state)
        {
            if (__state) __instance._ignoreIfUndetected = false;
        }
    }
}
