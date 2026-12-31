using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Pacific2027.Missiles;

namespace Pacific2027.Battle;

/// <summary>
/// DCM gives an AI landing to the class whose lift fits the battalions best, whoever sails it: a landing of 4 battalions
/// always went to Russia's Ropucha, on Taiwan too. In the areas of "strikes.landingNavies" the named nation now carries the
/// given share of them, with its own escorts. Its ships may be larger, so they sail part-loaded: the landing keeps its size.
/// </summary>
internal static class LandingNavies
{
    [ThreadStatic] private static Func<string, bool> _wanted;
    [ThreadStatic] private static string _bigShip;

    private static readonly Type[] ComposeArgs = { typeof(CampaignState), typeof(CampaignAI), typeof(EnemyLanding), typeof(string),
        typeof(GeoPoint), typeof(string), typeof(BaseDefinition), typeof(bool), typeof(string).MakeByRefType() };

    [HarmonyPatch]
    internal static class ComposePatch
    {
        static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(typeof(EnemyLandings), "Compose", ComposeArgs);

        static void Prefix(CampaignState state, CampaignAI ai, EnemyLanding landing, string side, GeoPoint at)
        {
            _wanted = null; _bigShip = null;
            try
            {
                if (state.IsPlayerSide(side) || !Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
                var home = ai.Cast.Home;
                // A navy with no landing ships or no escorts left sends nobody: another one's ships go.
                var spent = new HashSet<string>((state.Definition.Side(side)?.nations ?? new List<string>()).Where(n => FiniteFleet.IsFinite(state, n)
                    && (FiniteFleet.Escorts(state, ai, side, n).Count == 0 || !(state.Definition.ground?.lift?.Any(l => l.Value > 0
                        && home.NationOfClass(side, l.Key) == n && FiniteFleet.Left(state, side, l.Key) > 0) ?? false))));
                if (spent.Count > 0) _wanted = unit => !spent.Contains(home.NationOfClass(side, unit));
                var rule = MissileData.For(state.Definition.FilePath)?.LandingNavies.FirstOrDefault(r => r.Covers(at.Lat, at.Lon));
                if (rule == null || spent.Contains(rule.Nation) || state.Definition.Side(side)?.nations.Contains(rule.Nation) != true) return;
                // Drawn from the landing's own key: the same answer when it is planned and when it is made.
                if (new Random(GroupTemplates.Seed(GroupTemplates.SeedOf(state) + ":" + side + ":" + landing.Key + ":navy")).NextDouble() >= rule.Share) return;
                _wanted = unit => home.NationOfClass(side, unit) == rule.Nation;
                // DCM takes the class with the least room to spare, so a big ship never sailed: she gets her share of the larger landings, part-loaded.
                if (rule.BigShip != null && landing.Battalions >= rule.BigFrom && FiniteFleet.Left(state, side, rule.BigShip) > 0
                    && new Random(GroupTemplates.Seed(GroupTemplates.SeedOf(state) + ":" + side + ":" + landing.Key + ":bigship")).NextDouble() < rule.BigShare) _bigShip = rule.BigShip;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Landing navies: " + e.Message); }
        }

        static void Finalizer() { _wanted = null; _bigShip = null; }
    }

    [HarmonyPatch(typeof(EnemyLandings), nameof(EnemyLandings.LiftClass))]
    internal static class LiftPatch
    {
        static void Prefix(ref IEnumerable<string> classes)
        {
            if (_wanted == null || classes == null) return;
            var own = classes.Where(_wanted).ToList();
            if (own.Count > 0) classes = own;
            if (_bigShip != null && own.Contains(_bigShip)) classes = new List<string> { _bigShip };
        }
    }

    [HarmonyPatch(typeof(EnemyLandings), nameof(EnemyLandings.MakeForce))]
    internal static class LoadPatch
    {
        static void Prefix(EnemyLanding landing, out int __state) => __state = landing?.Battalions ?? 0;

        static void Postfix(CampaignState state, EnemyLanding landing, DateTime sailAt, TaskForce __result, int __state)
        {
            if (__result == null || __state <= 0 || landing.Battalions <= __state || !Staff.CommanderEffects.IsOurs(state.Definition?.id)) return;
            try
            {
                var at = landing.BeachPoint ?? (state.Base(landing.TargetId) is BaseDefinition b ? state.Position(b) : (GeoPoint?)null);
                var rule = at == null ? null : MissileData.For(state.Definition.FilePath)?.LandingNavies.FirstOrDefault(r => r.Covers(at.Value.Lat, at.Value.Lon));
                if (rule == null || __result.Nation != rule.Nation) return;
                int left = __state;
                foreach (var ship in __result.Ships)
                {
                    if (state.Definition.ground?.lift == null || !state.Definition.ground.lift.TryGetValue(ship.UnitIni, out int lift) || lift <= 0) continue;
                    int load = Math.Min(lift, left);
                    left -= load;
                    if (load == lift) continue;
                    // A later "in port since" keeps the port from filling her up before she sails; at sea DCM clears it.
                    var part = new WornLift { ShipId = ship.Id, InPortSince = sailAt.AddDays(30) };
                    part.Strengths.AddRange(Enumerable.Repeat(1.0, load));
                    state.WornLifts.RemoveAll(w => w.ShipId == ship.Id);
                    state.WornLifts.Add(part);
                }
                landing.Battalions = __state;
                Plugin.Log.LogInfo($"Landing navies: {rule.Nation} lands {__state} battalions ({__result.Name}, {__result.Ships.Count} ships).");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Landing navies, load: " + e.Message); }
        }
    }
}
