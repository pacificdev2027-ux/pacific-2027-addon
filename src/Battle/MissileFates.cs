using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// Writes one line to the log for each of our missiles fired at an aircraft, and each anti-ship missile of either side: how long it flew, how far from its target it ended,
/// and why it lost its guidance, if it did. The game knows the reason but does not show it.
/// </summary>
internal static class MissileFates
{
    private const float NmPerUnit = 0.036285132f, FeetPerUnit = 220.47266f;

    private sealed class Loss { public string Reason; public double At; public int Times; public ObjectBase Target; }

    private static readonly ConditionalWeakTable<Missile, Loss> Losses = new ConditionalWeakTable<Missile, Loss>();
    private static bool _failedLogged;

    private static bool Ours(Missile m) => Settings.MissileFates.Value && m._taskforce != null && (m.IsPlayerObject || AntiShip(m));
    private static bool AntiShip(Missile m) => m._ap != null && m._ap._targetType == Ammunition.Target.ASuW;

    private static void Failed(Exception e)
    {
        if (!_failedLogged) Plugin.Log.LogWarning("Missile fates: " + e.GetBaseException());
        _failedLogged = true;
    }

    [HarmonyPatch(typeof(Missile), "LogConnectionLoss")]
    internal static class LossPatch
    {
        static void Prefix(Missile __instance, string reasonKey, string ____lastConnectionLossReason)
        {
            if (reasonKey == null || reasonKey == ____lastConnectionLossReason) return;
            try
            {
                if (!Ours(__instance)) return;
                var loss = Losses.GetOrCreateValue(__instance);
                loss.Reason = reasonKey; loss.At = GameTime.missionElapsedTime - __instance._launchTime; loss.Times++;
                if (__instance.CurrentIntendedTargetObject != null) loss.Target = __instance.CurrentIntendedTargetObject;
            }
            catch (Exception e) { Failed(e); }
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.destroyObject))]
    internal static class EndPatch
    {
        static void Prefix(Missile __instance, double ____flightStartTime, ObjectBase ____initialSetTargetObject)
        {
            try
            {
                Losses.TryGetValue(__instance, out var loss);
                Losses.Remove(__instance); // missiles are used again
                if (____flightStartTime < 0 || !Ours(__instance)) return;
                var target = __instance.CurrentIntendedTargetObject != null ? __instance.CurrentIntendedTargetObject : loss?.Target;
                // A missile that lost its aircraft no longer names it: those are the misses we want to read about.
                bool forgot = target == null && ____initialSetTargetObject != null;
                if (forgot) target = ____initialSetTargetObject;
                var from = __instance._launchPlatform;
                if (target == null && AntiShip(__instance))
                    Plugin.Log.LogInfo($"Missile ended: {__instance.getUIDAndName()} from {(from == null ? "?" : from.getUIDAndName())}, fired at no target: flew {GameTime.missionElapsedTime - __instance._launchTime:0} s");
                if (target == null || !(target is Aircraft) && !(target is Vessel)) return;   // it may be gone from the game already
                var at = target.transform.position;
                Plugin.Log.LogInfo($"Missile ended: {__instance.getUIDAndName()} from {(from == null ? "?" : from.getUIDAndName())} at {target.getUIDAndName()}"
                    + $"{(target.IsDestroyed ? " (destroyed)" : "")}{(forgot ? " (target lost)" : "")}: flew {GameTime.missionElapsedTime - __instance._launchTime:0} s, "
                    + $"{(at - __instance.transform.position).magnitude * NmPerUnit:0.0} nm from the target, target at {at.y * FeetPerUnit:0} ft"
                    + (from == null ? "" : $" and {(at - from.transform.position).magnitude * NmPerUnit:0} nm from the shooter")
                    + (loss == null ? ", guidance never lost" : $", guidance lost {loss.Times}x, last after {loss.At:0} s: {loss.Reason}")
                    + (__instance.ConnectionLostForever.Value ? " (for good)" : ""));
            }
            catch (Exception e) { Failed(e); }
        }
    }
}
