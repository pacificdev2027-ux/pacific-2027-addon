using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// The Deck Crew mod (Workshop 3840562628) works out a ship's scale from the extent of every mesh attached to her. One
/// stray mesh far from the hull makes that extent many times too long, and its own check only looks at the beam, so
/// her helicopter crew stood as tall as a skyscraper beside her. Every ship in the game is built to the same scale, so
/// a reading far from it is replaced by it. A reading of 0 (ship not shown) is left alone: no crew then.
/// </summary>
[HarmonyPatch]
internal static class DeckCrewScale
{
    private const float UnitsPerMeter = 0.0148809375f; // the game's own
    private const float Tolerance = 1.3f;
    private static readonly HashSet<string> Told = new HashSet<string>();

    private static MethodBase Target() => AccessTools.TypeByName("DeckCrew.CrewManager") is { } t
        ? AccessTools.Method(t, "ResolveUnitsPerMeter", new[] { typeof(Transform), typeof(float), typeof(string) })
        : null;

    static bool Prepare() => Target() != null;
    static MethodBase TargetMethod() => Target();

    static void Postfix(Transform __0, string __2, ref float __result)
    {
        if (!Settings.DeckCrewScale.Value || __result <= 0f) return;
        float scale = Mathf.Abs(__0.lossyScale.x);
        if (scale < 1e-6f) return;
        float right = UnitsPerMeter / scale;
        float off = __result / right;
        if (off <= Tolerance && off >= 1f / Tolerance) return;
        if (Told.Add(__2 ?? ""))
            Plugin.Log.LogInfo($"Deck crew scale: {__2} was measured {off:0.##} times its size; the game's own scale is used.");
        __result = right;
    }
}
