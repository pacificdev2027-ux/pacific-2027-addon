using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Pacific2027.Battle;

/// <summary>
/// The Euromod pack's High Altitude Sky Fix samples each cloud at points along the line of sight, shifted a little from one pixel to the next by a
/// pattern that stands still on the screen, and does not smooth from frame to frame. While clouds move past, that pattern crawls over them: a shimmer,
/// the stronger the faster they move. It takes at most 256 points whatever its own settings file says; its shader can take 1024. More points make the
/// steps, and so the pattern, smaller. That costs graphics time in proportion. The finest crumbs of the clouds can be softened as well.
/// </summary>
[HarmonyPatch]
internal static class SteadyClouds
{
    private const float FinestCrumbs = 0.65f; // the mod's own _MicroErosionFactor, first two of four
    private static readonly int Points = Shader.PropertyToID("_NumPrimarySteps"), Crumbs = Shader.PropertyToID("_MicroErosionFactor");
    private static AccessTools.FieldRef<object, ComputeShader> _shader;
    private static FieldInfo _steps;
    private static bool _failed;

    private static MethodBase Target() => AccessTools.TypeByName("StormRenderer") is { } t ? AccessTools.Method(t, "Configure") : null;

    static bool Prepare() => Target() != null;
    static MethodBase TargetMethod() => Target();

    static void Postfix(object __instance, CommandBuffer __0, object __2)
    {
        int points = Mathf.RoundToInt(Settings.CloudPoints.Value);
        if (_failed || points <= 256 || __0 == null) return;
        try
        {
            _steps ??= AccessTools.Field(__2.GetType(), "steps");
            if ((int)_steps.GetValue(__2) < 128) return; // the game's Low or Medium quality: chosen for speed
            _shader ??= AccessTools.FieldRefAccess<ComputeShader>(__instance.GetType(), "cs");
            var cs = _shader(__instance);
            __0.SetComputeIntParam(cs, Points, Mathf.Min(points, 1024));
            float soft = FinestCrumbs * (1f - Mathf.Clamp01(Settings.CloudSoftness.Value));
            __0.SetComputeVectorParam(cs, Crumbs, new Vector4(soft, soft, soft * 0.5f / FinestCrumbs, soft * 0.6f / FinestCrumbs));
        }
        catch (Exception ex) { _failed = true; Plugin.Log.LogWarning("Steady clouds: " + ex.GetBaseException().Message); }
    }
}
