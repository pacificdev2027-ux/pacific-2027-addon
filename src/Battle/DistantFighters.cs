using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// Enemy airfields send nobody to most battles: in a contact with rings only fields within 250 nm of it count, and only when their
/// flight turns the odds, so a strong destroyer group "needs" no fighters and one farther out gets none (Jeju, 3 Jun 2027: three
/// destroyers against 17 aircraft of ours, the nearest Chinese fighters 328 nm away).
/// When aircraft of ours are in a fight and the enemy's fields would send nothing, they now send a flight of four fighters, two flights
/// against more than six aircraft, from fields up to 400 nm away. The base mod's other rules stand: fuel for the way there and back, weapons in
/// stock, runway open, not flown in the last two hours, a third kept home. A flight from far off was on its way when the battle starts:
/// it begins 150 nm from the contact at the nearest, with the fuel for the way used.
/// </summary>
[HarmonyPatch(typeof(Battles), nameof(Battles.EnemySorties))]
internal static class DistantFighters
{
    private const double FieldNm = 400.0, StartNm = 150.0;
    private const int Flight = 4, ManyOfOurs = 6;

    [ThreadStatic] private static bool _asking;
    private static readonly ConditionalWeakTable<AirfieldSortie, object> Underway = new ConditionalWeakTable<AirfieldSortie, object>();
    private static readonly ConditionalWeakTable<Engagement, object> Ours = new ConditionalWeakTable<Engagement, object>();
    private static bool _failed;

    internal static int Wanted(int ours) => ours <= 0 ? 0 : ours > ManyOfOurs ? 2 * Flight : Flight;

    /// <summary>How far along its way a flight starts: never past the start distance, never back behind its field.</summary>
    internal static double HeadStartNm(double fieldNm) => Math.Max(0.0, fieldNm - StartNm);

    [HarmonyPriority(Priority.Last)]
    static void Postfix(Battles __instance, Engagement engagement, int fighters, Dictionary<string, BaseStock> fieldStocks, List<AirfieldSortie> __result)
    {
        if (_asking || _failed || !Settings.DistantFighters.Value || engagement == null || __result == null || __result.Count > 0 || fighters <= 0
            || Battles.HiddenSub(engagement) || !Staff.CommanderEffects.IsOurs(__instance._state.Definition?.id)) return;
        var ranges = engagement.Ranges; double ring = engagement.RingNm;
        try
        {
            _asking = true;
            int ours = Ours.TryGetValue(engagement, out var n) ? (int)n : 1;
            var r = ranges ?? ContactRanges.OpenSea;
            engagement.Ranges = new ContactRanges(r.ContactNm, r.CloseMinNm, r.CloseMaxNm, r.SurfaceJoinNm, Math.Max(r.AirJoinNm, FieldNm), r.Waters);
            engagement.RingNm = 0;               // counted out as in a contact without rings: so many fighters, no odds
            foreach (var s in __instance.EnemySorties(engagement, 0, Wanted(ours), fieldStocks))
            {
                Underway.Add(s, null);
                __result.Add(s);
                Plugin.Log.LogInfo($"Battle {engagement.Id}: {s.Count} {s.UnitIni} come from {s.Squadron?.BaseId} for {ours} aircraft of ours.");
            }
        }
        catch (Exception ex) { _failed = true; Plugin.Log.LogWarning($"Distant fighters: {ex}"); }
        finally { engagement.Ranges = ranges; engagement.RingNm = ring; _asking = false; }
    }

    /// <summary>How many aircraft of ours the plan holds, for the number of fighters sent.</summary>
    [HarmonyPatch(typeof(Battles), nameof(Battles.KindsNeeded))]
    internal static class CountPatch
    {
        static void Postfix(BattlePlan plan)
        {
            var e = plan?.Engagement; if (e == null) return;
            Ours.Remove(e);
            Ours.Add(e, plan.Units.Count(u => u.SideId == e.PlayerSideId && u.Kind == BattleUnitKind.Aircraft));
        }
    }

    [HarmonyPatch(typeof(Battles), nameof(Battles.AddSortie))]
    internal static class StartPatch
    {
        static void Prefix(BattlePlan plan, out int __state) => __state = plan.Units.Count;

        static void Postfix(BattlePlan plan, AirfieldSortie sortie, int __state)
        {
            if (sortie == null || plan.Engagement == null || !Underway.TryGetValue(sortie, out _)) return;
            foreach (var u in plan.Units.Skip(__state))
            {
                double moved = HeadStartNm(GeoPoint.DistanceNm(u.HomeField ?? u.Position, plan.Engagement.Point));
                if (moved <= 0.1) continue;
                u.Position = GeoPoint.Offset(u.Position, u.HeadingDeg, moved);
                if (u.FullFuelNm > 0) u.FuelShare = Math.Max(0.1, u.FuelShare - moved / u.FullFuelNm);
            }
        }
    }
}
