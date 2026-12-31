using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;
using Pacific2027.State;
using SeapowerUI;

namespace Pacific2027.Map;

/// <summary>
/// With a group or flight of ours selected, a right-click on an enemy ship group on the campaign map opens a menu: go there, track it or engage it.
/// Track follows it from outside our own contact ring, engage goes for it and nothing else. Both go by what we know of it, never by where it really is.
/// A ship group does it as a Hunt whose quarry is fixed, so its orders, readouts and saves are the base mod's own.
/// </summary>
internal static class TrackEnemy
{
    private const double MarginNm = 15;
    private static bool _giving;
    private static double _last = -1;

    private static bool Enemy(CampaignSim sim, Mover mover, Mover other) =>
        mover != null && other is TaskForce tf && other.SideId != mover.SideId && Staff.CommanderEffects.IsOurs(sim.State.Definition?.Id)
        && sim.State.IsPlayerSide(mover.SideId) && ContactMarkers.OnMap(sim.State, tf) && OrdersMenu.CanTakeMission(sim, mover);

    private static double StandOff(CampaignSim sim, Mover mover) => sim.Battles.RingOf(mover).Nm + MarginNm;

    private static GeoPoint OffTo(GeoPoint enemy, GeoPoint own, double nm) => GeoPoint.Offset(enemy, GeoPoint.BearingDeg(enemy, own), nm);

    private static string Give(CampaignSim sim, Mover mover, TaskForce target, bool engage)
    {
        var chases = AddonState.For(sim.State).Chases;
        var at = ContactMarkers.ShownAt(sim.State, target);
        chases.TryGetValue(mover.Id, out var old);
        chases[mover.Id] = new ChaseOrder { TargetId = target.Id, Engage = engage };
        string no; _giving = true;
        var tf = mover as TaskForce; var rules = tf?.Rules;
        try
        {
            if (tf != null) { tf.Rules = engage ? Rules.EngageAll : Rules.AvoidContact; no = sim.Missions.Hunt(tf, at); }
            else no = engage ? sim.Missions.Course(mover, at, append: false) : sim.Missions.Search((Flight)mover, at, 20);
        }
        finally { _giving = false; }
        if (no == null) return null;
        if (tf != null) tf.Rules = rules.Value;
        if (old != null) chases[mover.Id] = old; else chases.Remove(mover.Id);
        return no;
    }

    private static KnownEnemy Known(SideView view, int id) => view.Enemies.FirstOrDefault(e => e.MoverId == id);

    [HarmonyPatch(typeof(OrdersMenu), nameof(OrdersMenu.HasMenuOn), typeof(CampaignSim), typeof(Mover), typeof(Mover))]
    internal static class HasMenuPatch
    {
        static void Postfix(CampaignSim sim, Mover mover, Mover other, ref bool __result)
        {
            if (__result) return;
            try { __result = Enemy(sim, mover, other); } catch (Exception e) { Plugin.Log.LogWarning("Track and engage: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(OrdersMenu), nameof(OrdersMenu.OpenOnRelease), typeof(CampaignSim), typeof(Mover), typeof(TaskForce), typeof(GeoPoint))]
    internal static class MenuPatch
    {
        static bool Prefix(CampaignSim sim, Mover mover, TaskForce other, GeoPoint at)
        {
            if (other == null || mover == null || other.SideId == mover.SideId) return true;
            OrdersMenu.OnRelease(() =>
            {
                if (!Enemy(sim, mover, other) || CampaignView.Instance == null) return;
                string name = ContactMarkers.NameOf(sim.State, other);
                AddonState.For(sim.State).Chases.TryGetValue(mover.Id, out var now);
                bool? Is(bool engage) => now != null && now.TargetId == other.Id && now.Engage == engage ? true : (bool?)null;
                bool air = mover is Flight;
                OrdersMenu.ShowMenu(sim, CampaignView.Instance, $"Orders menu for {mover.Name} on {name}.", new List<OrderEntry>
                {
                    OrdersMenu.E(mover, "engage", "Engage " + name, () => Give(sim, mover, other, true),
                        "Goes for this group and no other, and follows it as it moves. When the contact is lost it searches where it was last seen.", Is(true)),
                    OrdersMenu.E(mover, "track", "Track " + name, () => Give(sim, mover, other, false),
                        air ? "Searches round this group and moves with it, until its fuel sends it home."
                            : $"Follows it at about {StandOff(sim, mover):0} nm, outside our own contact ring, and avoids a fight. The enemy can still come for it.", Is(false)),
                    OrdersMenu.E(mover, "course", air ? "Fly here" : "Sail here", () => sim.Missions.Course(mover, at, append: false), "A plain course to this point, as a right-click on the open map."),
                });
            });
            return false;
        }
    }

    /// <summary>The group's hunt has one quarry.</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.Missions), "Quarry", typeof(TaskForce), typeof(GroupMission), typeof(SideView))]
    internal static class QuarryPatch
    {
        static bool Prefix(TaskForce taskForce, GroupMission m, SideView view, CampaignState ____state, ref KnownEnemy __result)
        {
            if (m.Kind != MissionKind.Hunt || !____state.IsPlayerSide(taskForce.SideId)) return true;
            var chases = AddonState.For(____state).Chases;
            if (!chases.TryGetValue(taskForce.Id, out var order)) return true;
            var e = Known(view, order.TargetId);
            if (e == null)
            {
                if (!order.Lost) ____state.Tell(taskForce.SideId, $"{taskForce.Name} has lost its contact and searches where it was last seen.", MessageKind.Fleet, MessageLevel.Notice, m.Point, taskForce.Id);
                order.Lost = true;
                return true;
            }
            order.Lost = false;
            m.Point = e.Position;
            if (order.Engage) { __result = e; return false; }
            var sim = CampaignSession.Sim;
            double keep = sim == null ? 100 : StandOff(sim, taskForce), nm = GeoPoint.DistanceNm(e.Position, taskForce.Position);
            bool there = nm > keep - 10 && nm < keep + 15;
            if (there) { taskForce.Route.Clear(); m.AimedAt = null; }
            __result = new KnownEnemy { MoverId = e.MoverId, Kind = e.Kind, Count = e.Count, Identified = e.Identified, Seen = e.Seen, Spotted = e.Spotted, Position = there ? taskForce.Position : OffTo(e.Position, taskForce.Position, keep) };
            return false;
        }
    }

    /// <summary>Any other order ends it.</summary>
    private static void Other(Mover mover)
    {
        if (_giving || mover == null || CampaignSession.Sim?.State is not CampaignState state || !state.IsPlayerSide(mover.SideId)) return;
        AddonState.For(state).Chases.Remove(mover.Id);
    }

    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.Missions), "Assign")]
    internal static class MissionPatch { static void Postfix(TaskForce taskForce, string __result) { if (__result == null) Other(taskForce); } }

    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.Missions), nameof(DynamicCampaignMod.Core.Sim.Missions.Course))]
    internal static class CoursePatch { static void Postfix(Mover mover, string __result) { if (__result == null) Other(mover); } }

    /// <summary>Flights are steered here, and orders that are over are dropped.</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.Missions), nameof(DynamicCampaignMod.Core.Sim.Missions.Update))]
    internal static class StepPatch
    {
        static void Prefix(DynamicCampaignMod.Core.Sim.Missions __instance)
        {
            try
            {
                var sim = CampaignSession.Sim;
                if (sim == null || sim.Missions != __instance) return;
                var state = sim.State; var chases = AddonState.For(state).Chases;
                if (chases.Count == 0) return;
                double now = (state.Now - DateTime.MinValue).TotalHours;
                if (now >= _last && now - _last < 0.05) return;
                _last = now;
                SideView view = null;
                foreach (var c in chases.ToList())
                {
                    var mover = state.Mover(c.Key);
                    bool over = mover == null || state.Mover(c.Value.TargetId) == null
                        || mover is TaskForce tf && (!tf.AtSea || tf.Mission?.Kind != MissionKind.Hunt)
                        || mover is Flight f && (f.Returning || (c.Value.Engage ? f.Mission != null : f.Mission?.Kind != MissionKind.Search));
                    if (over) { chases.Remove(c.Key); continue; }
                    if (!(mover is Flight flight)) continue;
                    var e = Known(view ??= __instance.View(flight.SideId), c.Value.TargetId);
                    if (e == null) continue;
                    if (c.Value.Engage)
                    {
                        if (flight.Route.Count > 0 && GeoPoint.DistanceNm(flight.Route[flight.Route.Count - 1].Point, e.Position) <= 5) continue;
                        _giving = true;
                        try { sim.Orders.SetCourse(flight, e.Position, append: false, enterPort: false, toField: false); } finally { _giving = false; }
                    }
                    else if (GeoPoint.DistanceNm(flight.Mission.Point, e.Position) > 10) { flight.Mission.Point = e.Position; flight.Mission.Area = null; flight.Route.Clear(); }
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Track and engage, step: " + ex.Message); }
        }
    }
}
