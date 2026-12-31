using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Pacific2027.Missiles;

namespace Pacific2027.Battle;

/// <summary>
/// DCM makes the enemy's groups without looking at how many ships of a class exist: once the named hulls are used up it goes on
/// with numbered ones (19 Grigorovich frigates and 141 Type 056As in one campaign). For the nations in "strikes.finiteFleets"
/// the catalogue's "limit" times the nation's figure there is now all there ever are: a sunk ship is gone, and a class whose
/// hulls have all come is not drawn again.
/// </summary>
internal static class FiniteFleet
{
    /// <summary>Hulls of the class still to come; a large number where the fleet has no limit.</summary>
    internal static int Left(CampaignState state, string side, string unit)
    {
        if (state.IsPlayerSide(side) || !Staff.CommanderEffects.IsOurs(state.Definition?.id)) return int.MaxValue;
        var entry = state.Definition.catalogue.FirstOrDefault(e => e.unit == unit && e.side == side);
        if (entry?.limit == null || entry.nation == null || MissileData.For(state.Definition.FilePath)?.FiniteFleets.TryGetValue(entry.nation, out double times) != true) return int.MaxValue;
        string start = (side + "|" + unit + "|").ToLowerInvariant();
        // A hull is noted twice, with and without its number ("varyag rkr-100", "varyag").
        int came = state.HullNamesGiven.Where(k => k.StartsWith(start, StringComparison.OrdinalIgnoreCase))
            .Select(k => Hull.ShortName(k.Substring(start.Length)).Trim().ToLowerInvariant()).Distinct().Count();
        return Math.Max(0, (int)Math.Round(entry.limit.Value * times) - came);
    }

    internal static bool IsFinite(CampaignState state, string nation) =>
        nation != null && MissileData.For(state.Definition.FilePath)?.FiniteFleets.ContainsKey(nation) == true;

    /// <summary>The nation's escort classes with hulls still to come.</summary>
    internal static List<string> Escorts(CampaignState state, CampaignAI ai, string side, string nation)
    {
        var catalog = ai.Context.Catalog;
        return state.Definition.catalogue
            .Where(e => e.side == side && !e.aircraft && !e.ground && !(state.Definition.ground?.lift?.ContainsKey(e.unit) ?? false)
                && Known(catalog, e.unit) && Commander.RoleOf(state, catalog, e.unit) == Commander.ShipRole.Escort
                && ai.Cast.Home.NationOfClass(side, e.unit) == nation && Left(state, side, e.unit) > 0)
            .Select(e => e.unit).Distinct().OrderBy(u => u, StringComparer.Ordinal).ToList();
    }

    private static bool Known(DynamicCampaignMod.Core.Data.IUnitCatalog catalog, string unit)
    {
        try { return catalog.Ship(unit) != null; }
        catch (KeyNotFoundException) { return false; }
    }
}

/// <summary>The enemy's ordinary groups: a class with no hulls left is not in the draw, and no group has more than are left.</summary>
[HarmonyPatch]
internal static class FiniteGroups
{
    [HarmonyPatch(typeof(Cast), "Classes")]
    internal static class ClassesPatch
    {
        static void Postfix(Cast __instance, ref List<(string Unit, double Weight)> __result)
        {
            if (__result == null || __result.Count == 0) return;
            try
            {
                var state = __instance._state;
                __result = __result.Where(c => FiniteFleet.Left(state, SideOf(state, c.Unit), c.Unit) > 0).ToList();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Finite fleets: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(Cast), "DrawSized", new[] { typeof(DynamicCampaignMod.Core.Data.GroupTemplateDefinition), typeof(Random), typeof(int), typeof(double), typeof(List<int>) },
        new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out })]
    internal static class DrawPatch
    {
        static void Postfix(Cast __instance, DynamicCampaignMod.Core.Data.GroupTemplateDefinition template, ref List<string> __result, ref List<int> slots)
        {
            if (__result == null) return;
            try
            {
                var state = __instance._state;
                for (int i = __result.Count - 1; i >= 0; i--)
                {
                    string unit = __result[i];
                    if (__result.Count(u => u == unit) <= FiniteFleet.Left(state, SideOf(state, unit), unit)) continue;
                    __result.RemoveAt(i);
                    if (slots != null && i < slots.Count) slots.RemoveAt(i);
                }
                // A group that a spent class leaves below its least size does not sail: no lone frigates.
                if (Staff.CommanderEffects.IsOurs(state.Definition?.id) && !state.IsPlayerSide(template.side) && __result.Count < template.slots.Sum(s => Math.Max(0, s.Least))) __result = null;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Finite fleets, group: " + e.Message); }
        }
    }

    private static string SideOf(CampaignState state, string unit) =>
        state.Definition.catalogue.FirstOrDefault(e => e.unit == unit && !state.IsPlayerSide(e.side))?.side ?? state.PlayerSideId;
}

/// <summary>
/// The escorts of a landing are drawn another way: each at random from every escort class, all equally likely (one came with
/// four Slavas, another with four Gorshkovs). A finite fleet now sends a mix: the class least used in this force first, one
/// cruiser at most, and only hulls that have not come yet. With none left the landing is not made.
/// </summary>
[HarmonyPatch(typeof(EnemyLandings), "Compose", new[] { typeof(CampaignState), typeof(CampaignAI), typeof(EnemyLanding),
    typeof(string), typeof(GeoPoint), typeof(string), typeof(DynamicCampaignMod.Core.Data.BaseDefinition), typeof(bool), typeof(string) },
    new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Normal,
        ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out })]
internal static class FiniteLandingEscorts
{
    internal static readonly HashSet<string> Cruisers = new HashSet<string>
        { "wp_rkr_slava_16", "wp_rkr_varyag_12", "wp_rkr_admiral_nakhimov_refit" };

    static void Postfix(CampaignState state, CampaignAI ai, EnemyLanding landing, string side, ref EnemyLandings.Force __result, ref string refused)
    {
        if (__result?.Classes == null || state.IsPlayerSide(side) || !Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
        try
        {
            if (!FiniteFleet.IsFinite(state, __result.Navy)) return;
            var catalog = ai.Context.Catalog;
            bool Lifts(string u) => state.Definition.ground?.lift != null && state.Definition.ground.lift.TryGetValue(u, out int n) && n > 0;
            var lift = __result.Classes.Where(Lifts).ToList();
            int wanted = __result.Classes.Count - lift.Count;
            var left = FiniteFleet.Escorts(state, ai, side, __result.Navy).ToDictionary(u => u, u => FiniteFleet.Left(state, side, u));
            if (left.Count == 0 && wanted > 0 || lift.GroupBy(u => u).Any(g => g.Count() > FiniteFleet.Left(state, side, g.Key)))
            {
                refused = __result.Navy + " has no ships left for it";
                __result = null;
                return;
            }
            var rng = new Random(GroupTemplates.Seed(GroupTemplates.SeedOf(state) + ":" + side + ":" + landing.Key + ":mix"));
            var picked = new List<string>();
            while (picked.Count < wanted)
            {
                var open = left.Where(kv => kv.Value > picked.Count(p => p == kv.Key)
                    && !(Cruisers.Contains(kv.Key) && picked.Any(Cruisers.Contains))).Select(kv => kv.Key).ToList();
                if (open.Count == 0) break;
                int least = open.Min(u => picked.Count(p => p == u));
                open = open.Where(u => picked.Count(p => p == u) == least).ToList();
                picked.Add(open[rng.Next(open.Count)]);
            }
            __result.Classes = lift.Concat(picked).ToList();
            __result.Knots = __result.Classes.Min(u => catalog.ShipSpeedKnots(u));
        }
        catch (Exception e) { Plugin.Log.LogWarning("Finite fleets, landing: " + e.Message); }
    }
}
