using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// A commander's groups go home when low on fuel, but a group under the player's own orders sailed on until it was dry and
/// limped. It now turns for the nearest port that can refuel it while it can still get there. It does so once when low and
/// once when dry: orders the player gives it after that stand. Refuelled, it sails and takes up what it was doing.
/// </summary>
internal static class FuelReturn
{
    private static readonly Dictionary<int, double> _tried = new Dictionary<int, double>();

    internal static void Step(CampaignSim sim, AddonState addon, double now)
    {
        if (!Settings.ReturnForFuel.Value) return;
        var state = sim.State;
        foreach (int id in addon.FuelReturns.Keys.Where(id => state.TaskForces.All(t => t.Id != id)).ToList()) addon.FuelReturns.Remove(id);
        foreach (int id in addon.FuelResumes.Keys.Where(id => state.TaskForces.All(t => t.Id != id)).ToList()) addon.FuelResumes.Remove(id);
        foreach (var tf in state.TaskForces.Where(t => state.IsPlayerSide(t.SideId) && !FuelRescue.IsOiler(addon, t.Id)).ToList())
        {
            try { Resume(sim, addon, tf, now); Look(sim, addon, tf, now); }
            catch (Exception e) { Plugin.Log.LogWarning($"Return for fuel, {tf.Name}: {e.Message}"); }
        }
    }

    private static void Look(CampaignSim sim, AddonState addon, TaskForce tf, double now)
    {
        var state = sim.State;
        if (!tf.AtSea || tf.Convoy != null || tf.HiddenSub || tf.Ships.Count == 0) { if (!tf.AtSea) addon.FuelReturns.Remove(tf.Id); return; }
        if (addon.FuelRescues.Any(r => r.GroupId == tf.Id)) return; // an oiler is coming
        double level = Logistics.FuelLevel(tf);
        bool dry = level <= 0;
        addon.FuelReturns.TryGetValue(tf.Id, out int done);
        if (level > 0.5 && done != 0 && done != FuelAsk.Accepted) { addon.FuelReturns.Remove(tf.Id); done = 0; }
        if (done >= (dry ? 2 : 1)) return;
        if (state.Command != null && state.Command.Automatic(tf.Id)) return; // its commander sees to it
        var kind = tf.Mission?.Kind;
        if (kind == MissionKind.ReturnToPort) return;
        if (kind == MissionKind.Invade || kind == MissionKind.LandBeach) return; // never breaks off a landing
        if (!dry && (kind == MissionKind.Replenish || kind == MissionKind.Rendezvous)) return; // on its way to an oiler
        if (_tried.TryGetValue(tf.Id, out var last) && now >= last && now - last < 1) return;

        double burn = Logistics.BurnFactor(tf), tons = 0;
        var thirsty = tf.Ships.Select(h => (Hull: h, Spec: sim.Catalog.Ship(h.UnitIni))).Where(x => x.Spec != null && !x.Spec.Nuclear && x.Spec.EnduranceNm > 0).ToList();
        if (thirsty.Count == 0) return;
        foreach (var x in thirsty) tons += (1 - x.Hull.Fuel) * x.Spec.FuelT;

        double Nm(DynamicCampaignMod.Core.Data.BaseDefinition b) => GeoPoint.DistanceNm(tf.Position, state.Position(b));
        var ports = sim.Missions.PortsOf(tf); // nearest first
        if (ports.Count == 0) return;
        var full = ports.Where(b => (state.StockOf(b.id)?.ShipFuelT ?? 0) >= tons).ToList();
        double nearest = Nm(full.FirstOrDefault() ?? ports[0]);
        var shortest = thirsty.Where(x => FuelRules.MustTurn(x.Hull.Fuel, x.Spec.EnduranceNm / burn, nearest)).OrderBy(x => x.Hull.Fuel).FirstOrDefault().Hull;
        if (shortest == null) return;

        _tried[tf.Id] = now;
        double left = thirsty.Min(x => x.Hull.Fuel * x.Spec.EnduranceNm / burn);
        // Already bound for a port of ours that it reaches: it goes on.
        if (tf.DestinationPortId != null && state.OwnerOf(tf.DestinationPortId) == tf.SideId && FuelRescue.WayNm(tf) < left) return;
        var before = Orders(tf);
        // A port that can fill it and is in reach; else any in reach; else the nearest.
        foreach (var port in full.Where(b => Nm(b) * FuelRules.Detour <= left).Concat(ports.Where(b => Nm(b) * FuelRules.Detour <= left)).Concat(ports).Distinct().Take(8))
        {
            if (sim.Missions.ReturnToPort(tf, port) != null) continue;
            addon.FuelReturns[tf.Id] = dry ? 2 : 1;
            before.PortId = port.id;
            addon.FuelResumes[tf.Id] = before;
            string name = string.IsNullOrEmpty(shortest.Name) ? "a ship" : shortest.Name;
            state.Tell(tf.SideId, dry ? $"{tf.Name} is out of fuel ({name}) and makes for {port.name}, {Nm(port):0} nm. Refuelled, it goes back to what it was doing."
                    : $"{tf.Name} is low on fuel ({name} {shortest.Fuel * 100:0} %) and returns to {port.name}, {Nm(port):0} nm, while it can. Refuelled, it goes back to what it was doing."
                    + " New orders from you replace that.",
                MessageKind.Fleet, MessageLevel.Notice, tf.Position, tf.Id);
            return;
        }
    }

    private static FuelPoint P(GeoPoint p) => new FuelPoint { Lat = p.Lat, Lon = p.Lon };
    private static GeoPoint G(FuelPoint p) => new GeoPoint(p.Lat, p.Lon);

    internal static FuelResume Orders(TaskForce tf)
    {
        var m = tf.Mission;
        var r = new FuelResume { FromLat = tf.Position.Lat, FromLon = tf.Position.Lon, Course = tf.Route.Where(x => x.IsWaypoint).Select(x => P(x.Point)).ToList() };
        if (m == null) return r;
        r.Kind = m.Kind.ToString(); r.Lat = m.Point.Lat; r.Lon = m.Point.Lon; r.AreaNm = m.AreaNm; r.TargetId = m.TargetId;
        r.BaseId = m.BaseId; r.SegmentId = m.SegmentId; r.CellId = m.CellId; r.Area = m.Area?.Select(P).ToList();
        return r;
    }

    private static void Resume(CampaignSim sim, AddonState addon, TaskForce tf, double now)
    {
        if (!addon.FuelResumes.TryGetValue(tf.Id, out var old)) return;
        var state = sim.State;
        // The player changed its orders, or a commander runs it now: the old ones are void. A port lost on the way is no change of mind.
        string port = tf.AtSea ? (tf.Mission?.Kind == MissionKind.ReturnToPort ? tf.Mission.BaseId : tf.Mission == null ? tf.DestinationPortId : null) : tf.PortId;
        if (port == null || port != old.PortId && state.OwnerOf(old.PortId) == tf.SideId || state.Command != null && state.Command.Automatic(tf.Id))
        {
            addon.FuelResumes.Remove(tf.Id);
            return;
        }
        if (tf.AtSea) return;
        if (_tried.TryGetValue(tf.Id, out var last) && now >= last && now - last < 1) return;
        _tried[tf.Id] = now;
        if (!FuelRules.MaySail(Logistics.FuelLevel(tf), tf.Ships.All(h => sim.Logistics.IsFull(h)), tf.Ships.Select(h => h.Damage).DefaultIfEmpty(0).Max(), (state.Now - tf.InPortSince).TotalHours)) return;
        string from = state.Base(tf.PortId)?.name ?? "port";
        if (sim.Orders.Sortie(tf) != null) return; // a storm, a refit: asked again in an hour

        addon.FuelResumes.Remove(tf.Id);
        _tried.Remove(tf.Id);
        string why = null, does = null;
        if (old.Kind != null && Enum.TryParse(old.Kind, out MissionKind kind))
        {
            why = Commander.Retake(new AiContext { State = state, Missions = sim.Missions }, tf, new GroupMission
            {
                Kind = kind, Point = new GeoPoint(old.Lat, old.Lon), AreaNm = old.AreaNm, Area = old.Area?.Select(G).ToList(),
                TargetId = old.TargetId, BaseId = old.BaseId, SegmentId = old.SegmentId, CellId = old.CellId,
            });
            if (why == null) does = "on its mission again: " + sim.Missions.Describe(tf);
        }
        if (does == null)
        {
            // No mission, or one that is over: its old course, else back to where it turned.
            var course = old.Kind == null && old.Course.Count > 0 ? old.Course : new List<FuelPoint> { new FuelPoint { Lat = old.FromLat, Lon = old.FromLon } };
            string no = null;
            for (int i = 0; i < course.Count && no == null; i++) no = sim.Orders.SetCourse(tf, G(course[i]), append: i > 0, enterPort: false);
            does = no != null ? "waiting for your orders: " + no : old.Kind == null && old.Course.Count > 0 ? "back on its course" : "on its way back to where it was";
            if (why != null) does += $" ({why})";
        }
        state.Tell(tf.SideId, $"{tf.Name} has refuelled and sails from {from}, {does}.", MessageKind.Fleet, MessageLevel.Notice, tf.Position, tf.Id);
    }
}
