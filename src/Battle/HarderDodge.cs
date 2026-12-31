using System;
using System.Collections.Generic;
using AircraftStates;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Our aircraft defend against missiles as hard as the enemy's. The game's dodge is the same for both sides, but ours
/// entered it with a handicap: a speed the player once set stays locked, so the aircraft cruises through combat where the
/// AI's is already at full throttle; and an attack that was broken off can leave the altitude hold off, so the dive never
/// comes. Here a missile inbound at one of ours lifts the speed lock, the dodge keeps full speed and the dive all the way
/// through, and it begins earlier (<see cref="Settings.EarlyDodgeSeconds"/>), also while the aircraft still guides a missile
/// of its own unless <see cref="Settings.DodgeWhileGuiding"/> is off (the game's own later moment then applies). Large aircraft do not dodge, as in the game.
/// The full speed, the dive and the earlier start hold for the enemy too (<see cref="SameRules"/>).
/// </summary>
internal static class HarderDodge
{
    private static readonly AccessTools.FieldRef<Aircraft, HashSet<Missile>> Ignored =
        AccessTools.FieldRefAccess<Aircraft, HashSet<Missile>>("_ignoredMissiles");
    private static bool _failedLogged;

    private static bool Applies(Aircraft a) => Settings.HarderDodge.Value && (object)a != null && SameRules.For(a) && !a.IsDestroyed;

    private static void Failed(Exception ex)
    {
        if (!_failedLogged) Plugin.Log.LogWarning("Harder dodge: " + ex);
        _failedLogged = true;
    }

    /// <summary>The missile is alive, tracks this aircraft, and Cease Fire has not told the aircraft to ignore it.</summary>
    private static bool Inbound(Aircraft a, Missile m) =>
        m != null && !m.IsDestroyed && m.CurrentTarget == a && !m._targetLost && !m.ConnectionLostForever.Value
        && !(Ignored(a)?.Contains(m) ?? false);

    private static bool Guiding(Aircraft a)
    {
        foreach (var task in a._alignmentTasks)
        {
            var w = task?._guidedWeapon;
            if (task != null && task._isGuidingWeapon && w != null && !w.IsDestroyed && !w.ConnectionLostForever.Value) return true;
        }
        return false;
    }

    [HarmonyPatch(typeof(Aircraft), "ShouldEvadeMissile")]
    internal static class Sooner
    {
        static void Postfix(Aircraft __instance, ref bool __result)
        {
            try
            {
                if (__result || !Applies(__instance)) return;
                float limit = Settings.EarlyDodgeSeconds.Value;
                var missile = __instance.ThreateningMissile;
                if (limit <= 0f || !Inbound(__instance, missile) || !Settings.DodgeWhileGuiding.Value && Guiding(__instance)) return;
                Vector3 gap = __instance.transform.position - missile.transform.position;
                float closing = Vector3.Dot(missile._velocityVecInUnity - __instance._velocityVecInUnity, gap.normalized);
                if (closing >= 0.5f && gap.magnitude / closing <= limit) __result = true;
            }
            catch (Exception ex) { Failed(ex); }
        }
    }

    [HarmonyPatch(typeof(AdvancedMissileEvasion), nameof(AdvancedMissileEvasion.onEnter))]
    internal static class Begin
    {
        static void Prefix(AdvancedMissileEvasion __instance)
        {
            try
            {
                var a = __instance?._aircraft;
                if (!Applies(a) || !a._speedSetByPlayer) return;
                a._speedSetByPlayer = false; // the AI's aircraft never have this lock
                Plugin.Log.LogInfo($"Missile inbound: {a.name} is free to choose its own combat speed again.");
            }
            catch (Exception ex) { Failed(ex); }
        }
    }

    [HarmonyPatch(typeof(AdvancedMissileEvasion), nameof(AdvancedMissileEvasion.onFixedUpdate))]
    internal static class Hold
    {
        static void Postfix(AdvancedMissileEvasion __instance)
        {
            try
            {
                var a = __instance?._aircraft;
                if (!Applies(a) || __instance.IsFinished || !(a.Motioncontroller is FixedWingFlightPhysics physics)) return;
                physics._directPoint = false;            // left on by a broken-off attack: no dive while it is set
                physics.commandAltitudeOverride = false;
                var speeds = a.Ap._speedValuesInMach;
                float full = speeds[speeds.Length - 1];
                if (a.SpeedCommand.Value == null || a.SpeedCommand.Value.SpeedInMach < full - 0.01f)
                    a.SetSpeedCommand<ConstantMach>(new ConstantMach(full, a));
                float low = a.Ap._presetAltitudes[0];
                if (a.DesiredAltitude.Value != low) a.DesiredAltitude.Value = low;
            }
            catch (Exception ex) { Failed(ex); }
        }
    }
}
