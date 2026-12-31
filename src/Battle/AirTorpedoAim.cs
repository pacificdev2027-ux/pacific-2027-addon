using System;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// An aircraft's torpedo came down behind a moving target: the game works out how far ahead to aim as if the torpedo
/// fell freely (WeaponSystemHardpoint.GetAircraftTorpedoAimPoint), but it falls under a parachute, so it enters the water
/// shorter and later and has further to run. This follows the fall as the game itself does it
/// (Torpedo.performTorpedoParachuteDropping) and aims for the time that really takes. Nothing about the torpedo changes.
/// </summary>
[HarmonyPatch(typeof(WeaponSystemHardpoint), "GetAircraftTorpedoAimPoint")]
internal static class AirTorpedoAim
{
    private const float KnotsToUnity = 0.0076554087f, Gravity = 0.145982f, Tick = 1f / 30f, ChuteOpens = 0.5f;
    private static bool _failedLogged;

    static void Postfix(ObjectBase aircraft, ObjectBase target, Vector3 targetPosition, AmmunitionParameters ap, ref Vector3 __result)
    {
        if (!Settings.AirTorpedoAim.Value || target == null || aircraft == null || ap == null || ap._maxVelocityInKnots <= 0f) return;
        try
        {
            var speed = aircraft.UnityVelocityVector;
            float ahead = new Vector2(speed.x, speed.z).magnitude, down = speed.y, height = Mathf.Max(aircraft.transform.position.y, 0f);
            float end = ap._parachuteEndVelocityInKnots, slow = Mathf.Pow(ap._parachuteSlowDown, Tick * 60f);
            float knots = speed.magnitude / KnotsToUnity, fall = 0f, forward = 0f;
            while (height > 0f && fall < 60f)
            {
                forward += ahead * Tick;
                height += down * Tick;
                down -= Gravity * Tick;
                if (fall > ChuteOpens && knots > end) { ahead *= slow; down *= slow; }
                knots = Mathf.Sqrt(ahead * ahead + down * down) / KnotsToUnity;
                if (Mathf.Abs(end - knots) < 15f) knots = end;
                fall += Tick;
            }
            float run = Mathf.Max(0f, DropRange(ap) - forward) / (ap._maxVelocityInKnots * KnotsToUnity);
            var moving = target.UnityVelocityVector;
            moving.y = 0f;
            __result = targetPosition + moving * (fall + run);
        }
        catch (Exception e)
        {
            if (!_failedLogged) { _failedLogged = true; Plugin.Log.LogWarning("Torpedo aim: " + e); }
        }
    }

    private static readonly Func<AmmunitionParameters, float> DropRange =
        AccessTools.MethodDelegate<Func<AmmunitionParameters, float>>(AccessTools.Method(typeof(WeaponSystemHardpoint), "GetAircraftTorpedoDropRange"));
}
