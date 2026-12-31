using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// An enemy surface group sent to intercept looked at fuel, time and its leash, never at our airfields: three small
/// ships chased a group of ours into the Tsugaru Strait, beside Misawa, with no fighters of their own. The enemy's
/// surface groups now do not chase or hunt submarines in the waters round a working airfield of ours unless fighters of
/// theirs are over them; one that comes to the edge of those waters gives the chase up, and one inside goes home.
/// Raids on our supply lanes, scouting and patrols off our coast are held to wider waters (300 nm): what was left of the
/// Shandong's group, her escorts alone, sailed through the Philippines 675 nm from its nearest airfield. A carrier of theirs close by counts as cover.
/// Waters nearer to a working field of their own are theirs. Carrier groups, landings, home defence, blockades and
/// submarines are left to DCM. The distance is a plain closeness rule, not any aircraft's or weapon's reach.
/// </summary>
internal static class EnemyShipsAirSense
{
    private const double FieldNm = 150.0, RaidFieldNm = 300.0, CoverNm = 60.0, CarrierNm = 100.0, LookAheadNm = 40.0;
    private const int LeastAircraft = 4;

    private static CampaignState _of;
    private static DateTime _at;
    private static readonly List<(string Side, GeoPoint At, string Name)> Fields = new List<(string, GeoPoint, string)>();
    private static readonly HashSet<string> Told = new HashSet<string>();

    /// <summary>Airfields that can fly now: a runway in use and at least a few aircraft based there.</summary>
    private static void Refresh(CampaignState state)
    {
        if (ReferenceEquals(_of, state) && _at == state.Now) return;
        _of = state; _at = state.Now;
        Fields.Clear();
        foreach (var g in state.Squadrons.Where(q => q.BaseId != null).GroupBy(q => q.BaseId))
        {
            if (g.Sum(q => q.Airframes.Count) < LeastAircraft) continue;
            var b = state.Base(g.Key);
            string owner = b == null ? null : state.OwnerOf(b.id);
            if (owner == null || BaseStrikes.RunwayOutText(state, b.id) != null) continue;
            Fields.Add((owner, state.Position(b), b.name));
        }
    }

    /// <summary>The airfield of ours whose waters this is, or null.</summary>
    private static string FieldOver(CampaignState state, string side, GeoPoint p, double within = FieldNm)
    {
        Refresh(state);
        string name = null;
        double his = within, own = double.MaxValue;
        foreach (var f in Fields)
        {
            double d = GeoPoint.DistanceNm(f.At, p);
            if (f.Side == side) own = Math.Min(own, d);
            else if (state.IsPlayerSide(f.Side) && d <= his) { his = d; name = f.Name; }
        }
        return own <= his ? null : name;
    }

    /// <summary>How far the nearest working airfield of that side, and of ours, is from a point.</summary>
    internal static (double Own, double His) FieldsFrom(CampaignState state, string side, GeoPoint p)
    {
        Refresh(state);
        double own = double.MaxValue, his = double.MaxValue;
        foreach (var f in Fields)
        {
            double d = GeoPoint.DistanceNm(f.At, p);
            if (f.Side == side) own = Math.Min(own, d);
            else if (state.IsPlayerSide(f.Side)) his = Math.Min(his, d);
        }
        return (own, his);
    }

    private static bool Concerns(CampaignState state, IUnitCatalog catalog, string side, TaskForce group) =>
        Settings.EnemyShipsAirSense.Value && group != null && group.Ships.Count > 0 && !state.IsPlayerSide(side) &&
        !group.Ships.Any(s => catalog.IsSubmarine(s.UnitIni)) && !Commander.HasCarrier(catalog, group);

    private static bool Covered(CampaignState state, SideAiState ai, TaskForce group) =>
        ai.Tasks.OfType<AirMissionTask>().Any(t => t.MoverId != 0 && (t.Mission == AirMission.Cover || t.Mission == AirMission.Cap) &&
            state.Flights.Any(f => f.Id == t.MoverId && !f.Returning && GeoPoint.DistanceNm(f.Position, group.Position) <= CoverNm));

    /// <summary>A lane job far out that a surface group should not sail alone.</summary>
    private static bool Raid(LaneTask lane) => !lane.Distraction && (lane.Kind == Commander.LaneRaid || lane.Kind == LaneTask.Scout || lane.Kind == LaneTask.Sortie);

    private static bool CarrierNear(CampaignState state, IUnitCatalog catalog, TaskForce group) =>
        state.TaskForces.Any(t => t.SideId == group.SideId && t.AtSea && t.Id != group.Id && Commander.HasCarrier(catalog, t) && GeoPoint.DistanceNm(t.Position, group.Position) <= CarrierNm);

    private static void Tell(string key, string text)
    {
        if (Told.Count > 500) Told.Clear();
        if (Told.Add(key)) Plugin.Log.LogInfo("Enemy ships, air sense: " + text);
    }

    /// <summary>The order is not given (DCM then tries its next choice, as when it refuses one itself).</summary>
    [HarmonyPatch(typeof(Commander), nameof(Commander.Assign))]
    internal static class AssignPatch
    {
        static bool Prefix(Commander __instance, SideAiState ai, AiTask task, ref bool __result)
        {
            try
            {
                if (__instance.ForPlayer || !Settings.EnemyShipsAirSense.Value) return true;
                var state = __instance._state;
                GeoPoint goal;
                double within = FieldNm;
                if (task is InterceptTask chase)
                {
                    if (chase.HomeDefence || chase.AgainstLanding) return true;
                    var target = state.Mover(chase.TargetId);
                    if (target == null) return true;
                    goal = target.Position;
                }
                else if (task is LaneTask lane && lane.Kind == LaneTask.Hunt) goal = lane.Center;
                else if (task is LaneTask raid && Raid(raid)) { goal = raid.Center; within = RaidFieldNm; }
                else return true;

                var group = state.TaskForces.FirstOrDefault(t => t.Id == task.MoverId);
                if (!Concerns(state, __instance._catalog, ai.SideId, group)) return true;
                string field = FieldOver(state, ai.SideId, goal, within);
                if (field == null || Covered(state, ai, group) || within == RaidFieldNm && CarrierNear(state, __instance._catalog, group)) return true;
                Tell($"{group.Id}:{field}", $"{group.Name} is not sent into the waters off {field} without fighters over it.");
                __result = false;
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy ships, air sense: " + e.Message); return true; }
        }
    }

    /// <summary>A chase under way stops at the edge of those waters.</summary>
    [HarmonyPatch(typeof(InterceptTask), nameof(InterceptTask.Execute))]
    internal static class ChasePatch
    {
        static bool Prefix(InterceptTask __instance, AiContext context, ref bool __result)
        {
            try
            {
                if (__instance.Homeward || __instance.HomeDefence || __instance.AgainstLanding || context?.Ai == null) return true;
                var state = context.State;
                var group = state.TaskForces.FirstOrDefault(t => t.Id == __instance.MoverId);
                if (!Concerns(state, context.Catalog, context.Ai.SideId, group) || !group.AtSea) return true;
                var aim = context.Locate(group.SideId, __instance.TargetId);
                if (!aim.HasValue) return true;
                double nm = GeoPoint.DistanceNm(group.Position, aim.Value);
                var ahead = nm <= LookAheadNm ? aim.Value
                    : GeoPoint.Offset(group.Position, GeoPoint.BearingDeg(group.Position, aim.Value), LookAheadNm);
                string inside = FieldOver(state, group.SideId, group.Position);
                string field = inside ?? FieldOver(state, group.SideId, ahead);
                if (field == null || Covered(state, context.Ai, group)) return true;
                Tell($"{group.Id}:{__instance.TargetId}:stop", $"{group.Name} gives up its chase off {field}: no fighters over it.");
                __result = __instance.End(context, group, true);
                if (inside != null && !__result)
                    __result = __instance.Homeward = AiTask.GoHome(context, group);
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy ships, air sense: " + e.Message); return true; }
        }
    }

    /// <summary>A raid under way turns for home at the edge of those waters, and the job ends once it is in port.</summary>
    [HarmonyPatch(typeof(LaneTask), nameof(LaneTask.Execute))]
    internal static class RaidPatch
    {
        static bool Prefix(LaneTask __instance, AiContext context, ref bool __result)
        {
            try
            {
                if (context?.Ai == null || !Raid(__instance)) return true;
                var state = context.State;
                var group = state.TaskForces.FirstOrDefault(t => t.Id == __instance.MoverId);
                if (!Concerns(state, context.Catalog, context.Ai.SideId, group) || !__instance.Plotted) return true;
                if (!group.AtSea) { __result = false; return false; }
                // On its way home already (a raid's own course never ends in a port).
                if (group.DestinationPortId != null && group.Route.Count > 0) { __result = true; return false; }
                var next = group.Route.Count > 0 ? group.Route[0].Point : __instance.Center;
                double nm = GeoPoint.DistanceNm(group.Position, next);
                var ahead = nm <= LookAheadNm ? next : GeoPoint.Offset(group.Position, GeoPoint.BearingDeg(group.Position, next), LookAheadNm);
                string field = FieldOver(state, group.SideId, group.Position, RaidFieldNm) ?? FieldOver(state, group.SideId, ahead, RaidFieldNm);
                if (field == null || Covered(state, context.Ai, group) || CarrierNear(state, context.Catalog, group)) return true;
                Tell($"{group.Id}:{__instance.Lane}:home", $"{group.Name} gives up its raid on the {__instance.Name} lane off {field} and turns for home: no fighters over it.");
                __result = AiTask.GoHome(context, group);
                if (!__result) { group.Route.Clear(); group.DestinationPortId = null; }
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy ships, air sense: " + e.Message); return true; }
        }
    }
}
