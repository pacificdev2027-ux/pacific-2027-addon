using System;
using DynamicCampaignMod.Core.AI;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// DCM's enemy saves its big efforts (new carrier groups, landings) for "peaks", every few days. After a battle that
/// cost us ships it holds the next peak until 2 days later, with no limit: in a war where we lose something every day
/// the peak is pushed back for ever, so the enemy never brings a carrier group and never lands anywhere (in the
/// player's campaign: no peak in 8 days, the Taoyuan landing put off from 3 to 10 June). The breather now holds a peak
/// back by a day at most, counted from the date it would have had without it.
/// </summary>
internal static class EnemyOffensives
{
    private const double MostDelayHours = 24;
    [ThreadStatic] private static bool _inner;
    private static DateTime _told;

    /// <summary>The latest date the next peak may be held to.</summary>
    private static DateTime Limit(Rhythm rhythm, string sideId, SideAiState ai)
    {
        var loss = ai.Rhythm.HisLossAt;
        _inner = true;
        try
        {
            ai.Rhythm.HisLossAt = default;
            return rhythm.NextPeak(sideId, ai).Due.AddHours(MostDelayHours);
        }
        finally { ai.Rhythm.HisLossAt = loss; _inner = false; }
    }

    [HarmonyPatch(typeof(Rhythm), nameof(Rhythm.NextPeak))]
    internal static class NextPeakPatch
    {
        static void Postfix(Rhythm __instance, string sideId, SideAiState ai, ref (DateTime Due, string Why) __result)
        {
            if (_inner || !Settings.EnemyOffensives.Value || ai.Rhythm.HisLossAt == default) return;
            try
            {
                var limit = Limit(__instance, sideId, ai);
                if (__result.Due <= limit) return;
                if (_told != limit)
                {
                    _told = limit;
                    Plugin.Log.LogInfo($"Enemy offensives: {sideId}'s next offensive was held to {__result.Due:d MMM HH:mm} by our losses; it is now due {limit:d MMM HH:mm}.");
                }
                __result = (limit, __result.Why);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy offensives: " + e.Message); }
        }
    }

    /// <summary>A peak already planned is pushed back by each new loss too: not past the same limit.</summary>
    [HarmonyPatch(typeof(Rhythm), "Peaks")]
    internal static class PeaksPatch
    {
        static void Prefix(Rhythm __instance, string sideId, SideAiState ai, out DateTime __state)
        {
            __state = default;
            if (!Settings.EnemyOffensives.Value) return;
            try
            {
                var r = ai.Rhythm;
                if (r.Peak == null || r.HisLossAt == default || r.HisLossAt.AddDays(2) <= Limit(__instance, sideId, ai)) return;
                __state = r.HisLossAt;
                r.HisLossAt = default;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy offensives: " + e.Message); }
        }

        static void Finalizer(SideAiState ai, DateTime __state)
        {
            if (__state != default) ai.Rhythm.HisLossAt = __state;
        }
    }
}
