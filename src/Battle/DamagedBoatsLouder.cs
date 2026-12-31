using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// A damaged submarine is louder, in step with her damage: by default 2 dB for every 10 % of her hull strength lost, 5 dB at 25 %.
/// Both sides alike. The machinery noise she makes also covers what her own sonar hears. She gets quieter again as she is repaired.
/// </summary>
[HarmonyPatch(typeof(Submarine), nameof(Submarine.OnFixedUpdate))]
internal static class DamagedBoatsLouder
{
    private sealed class Quiet { public float Base, Set; }
    private static readonly ConditionalWeakTable<SensorData, Quiet> Known = new ConditionalWeakTable<SensorData, Quiet>();
    private static bool _failed;

    internal static float ExtraDb(float integrityPercent, float dbAtFull) => Math.Max(0f, dbAtFull) * (1f - Math.Min(100f, Math.Max(0f, integrityPercent)) / 100f);

    static void Postfix(Submarine __instance)
    {
        if (_failed || Time.frameCount % 30 != 0) return;
        try
        {
            var data = __instance._sensorData;
            var hull = __instance._compartments;
            if (data == null || hull == null || data._baseNoise < 0f) return;
            if (!Known.TryGetValue(data, out var q)) Known.Add(data, q = new Quiet { Base = data._baseNoise, Set = data._baseNoise });
            if (Math.Abs(data._baseNoise - q.Set) > 0.001f) q.Base += data._baseNoise - q.Set; // changed by someone else: build on that
            q.Set = data._baseNoise = q.Base + ExtraDb(hull.IntegrityPercentage, Settings.DamageNoiseDb.Value);
        }
        catch (Exception e) { _failed = true; Plugin.Log.LogWarning("Damaged submarines louder: " + e.GetBaseException().Message); }
    }
}
