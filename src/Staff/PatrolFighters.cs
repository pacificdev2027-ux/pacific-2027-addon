using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// Fighters for the patrol aircraft our commanders send out (ASW screens and scouts ahead of ship groups, sea recon from
/// a base). These fly on the commander's own task list, not on a mission, so they need looking up there. A search with no
/// fighters over it gets a pair on a relieved CAP, from the nearest field or deck that can spare them. The pair takes off
/// in time to be there when the patrol arrives (it used to go up at once, hours early, and was home again by then) and its
/// station moves along with the patrol; it is stood down once the patrol is over.
/// </summary>
internal static class PatrolFighters
{
    internal const double MiddleNm = 50;
    private const double FieldNm = 500, DeckNm = 250, LegNm = 150, NeededNm = 120;
    private const int Pair = 2, Spare = 2, Most = 6;

    internal static AirMissionTask TaskOf(CampaignState state, int flightId) =>
        flightId == 0 ? null : state.Command?.Memory?.Tasks.OfType<AirMissionTask>().FirstOrDefault(t => t.MoverId == flightId);

    /// <summary>The middle of a commander's search: it flies to its point, then 150 nm across (AirMissionTask.Execute).</summary>
    internal static GeoPoint Middle(CampaignState state, AirMissionTask t)
    {
        if (t.Mission != AirMission.Search) return t.Point;
        var from = t.Origin(state) ?? t.Point;
        return GeoPoint.Offset(t.Point, GeoPoint.BearingDeg(from, t.Point) + 90.0, LegNm / 2);
    }

    /// <summary>Fighters must be this near a patrol to count as with it.</summary>
    internal const double WithNm = 60;
    /// <summary>A patrol this near its search area is at work there and needs its fighters.</summary>
    internal const double AtWorkNm = 100;
    private const double MoveNm = 25, ArmingHours = 1.0;

    private static double Knots(CampaignSim sim, string unit)
    {
        double k = 0;
        try { k = sim.Catalog.Aircraft(unit)?.CruiseKnots ?? 0; } catch { }
        return k > 50 ? k : 450;
    }

    /// <summary>Hours until a commander's search is at its area; 0 once it is there.</summary>
    private static double HoursToGo(CampaignSim sim, AirMissionTask t, Flight f)
    {
        var from = f != null ? f.Position : t.Origin(sim.State) ?? t.Point;
        return Math.Max(0, GeoPoint.DistanceNm(from, t.Point) - AtWorkNm) / Knots(sim, t.UnitIni);
    }

    /// <summary>Whether the search has reached its area (it then flies on across it, still at work).</summary>
    internal static bool AtWork(CampaignState state, AirMissionTask t, Flight f)
    {
        if (GeoPoint.DistanceNm(f.Position, t.Point) <= AtWorkNm) return true;
        var from = t.Origin(state) ?? t.Point;
        var end = GeoPoint.Offset(t.Point, GeoPoint.BearingDeg(from, t.Point) + 90.0, LegNm);
        return GeoPoint.DistanceNm(f.Position, end) <= AtWorkNm;
    }

    /// <summary>Whether fighters of ours are in the air near <paramref name="p"/>, on a CAP or covering a group.</summary>
    internal static bool With(CampaignSim sim, string side, GeoPoint p) => sim.State.Flights.Any(f =>
        f.SideId == side && !f.Returning && AirSafety.Fighter(sim, f.UnitIni) && GeoPoint.DistanceNm(p, f.Position) <= WithNm
        && (f.Mission?.Kind == MissionKind.Cap || f.Mission?.Kind == MissionKind.Cover || TaskOf(sim.State, f.Id)?.Mission is AirMission.Cap or AirMission.Cover));

    private static bool Here(GroupMission m, PatrolCap cap) =>
        m != null && m.Kind == MissionKind.Cap && GeoPoint.DistanceNm(m.Point, new GeoPoint(cap.Lat, cap.Lon)) < 1;

    /// <summary>Whether the pair of this station is flying, arming or taking over.</summary>
    private static bool Coming(CampaignState state, PatrolCap cap) =>
        state.PendingFlights.Any(p => Here(p.Order, cap)) || state.Flights.Any(f => !f.Returning && Here(f.Mission, cap))
        || state.ReliefStations.Any(r => Here(r.Mission, cap) && r.ReliefPendingId != 0);

    /// <summary>Whether the search's own fighters are on the way to it.</summary>
    internal static bool PairComing(CampaignState state, AirMissionTask t) =>
        t.Id != 0 && AddonState.For(state).PatrolCaps.Any(c => c.TaskId == t.Id && Coming(state, c));

    private static void Drop(CampaignSim sim, PatrolCap cap, string why)
    {
        var state = sim.State;
        foreach (var r in state.ReliefStations.Where(r => Here(r.Mission, cap)).ToList()) sim.Reliefs.Stop(r);
        foreach (var p in state.PendingFlights.Where(p => Here(p.Order, cap)).ToList()) sim.Air.Cancel(p);
        foreach (var f in state.Flights.Where(f => f.SideId == state.PlayerSideId && !f.Returning && Here(f.Mission, cap)).ToList()) sim.Air.ReturnToBase(f, why);
        AddonState.For(state).PatrolCaps.Remove(cap);
    }

    /// <summary>Moves a pair's station, with everyone flying or arming for it.</summary>
    private static void Move(CampaignSim sim, PatrolCap cap, GeoPoint to)
    {
        var state = sim.State;
        var stations = state.ReliefStations.Where(r => Here(r.Mission, cap)).ToList();
        var pending = state.PendingFlights.Where(p => Here(p.Order, cap)).ToList();
        var flights = state.Flights.Where(f => f.SideId == state.PlayerSideId && !f.Returning && Here(f.Mission, cap)).ToList();
        foreach (var r in stations) r.Mission.Point = to;
        foreach (var p in pending) p.Order.Point = to;
        foreach (var f in flights)
        {
            var station = stations.FirstOrDefault(r => r.Id == f.Mission.StationId);
            string refused = sim.Missions.Quietly(() => station != null ? sim.Missions.Relieve(f, station) : sim.Missions.Cap(f, to));
            if (refused != null) sim.Air.ReturnToBase(f, "patrol out of reach");
        }
        cap.Lat = to.Lat;
        cap.Lon = to.Lon;
    }

    /// <summary>Every sweep: each search gets its fighters in time for its arrival, and they stay with it.</summary>
    internal static void Follow(CampaignSim sim)
    {
        var state = sim.State;
        string side = state.PlayerSideId;
        if (side == null || !AirSafety.Strict(sim, side)) return;
        var addon = AddonState.For(state);
        foreach (var t in state.Command?.Memory?.Tasks.OfType<AirMissionTask>().ToList() ?? new List<AirMissionTask>())
        {
            if (t.Mission != AirMission.Search || !t.Launched || t.MoverId == 0 || !AirSafety.NeedsCap(sim, side, t.UnitIni)) continue;
            var f = state.Flights.FirstOrDefault(x => x.Id == t.MoverId);
            if (f == null || f.Returning) continue;
            var at = AtWork(state, t, f) ? f.Position : t.Point;
            var cap = addon.PatrolCaps.FirstOrDefault(c => c.TaskId == t.Id)
                      ?? addon.PatrolCaps.FirstOrDefault(c => c.TaskId == 0 && GeoPoint.DistanceNm(new GeoPoint(c.Lat, c.Lon), at) <= LegNm);
            if (cap != null)
            {
                cap.TaskId = t.Id;
                if (Coming(state, cap))
                {
                    if (AirSafety.Danger(sim, side, at, samsOnly: true) == null && GeoPoint.DistanceNm(new GeoPoint(cap.Lat, cap.Lon), at) > MoveNm) Move(sim, cap, at);
                    continue;
                }
                // Its field has no relief ready: ask another one.
                if (With(sim, side, f.Position)) continue;
                Drop(sim, cap, "patrol over");
            }
            if (AtWork(state, t, f) ? With(sim, side, f.Position) : AirSafety.UnderCap(sim, side, t.Point, WithNm) && HoursToGo(sim, t, f) < 0.5) continue;
            Send(sim, side, at, t, HoursToGo(sim, t, f));
        }
    }

    /// <summary>Whether a commander's patrol has fighters over it, gets them now, or will have them when it arrives.</summary>
    internal static bool Ensure(CampaignSim sim, string side, AirMissionTask t)
    {
        var state = sim.State;
        if (t.Mission == AirMission.Search)
        {
            if (PairComing(state, t)) return true;
            double hours = HoursToGo(sim, t, null);
            return hours < 0.5 && AirSafety.UnderCap(sim, side, t.Point, WithNm) || Send(sim, side, t.Point, t, hours, atLaunch: true);
        }
        var middle = Middle(state, t);
        if (AirSafety.UnderCap(sim, side, middle, t.Mission == AirMission.Search ? MiddleNm : AirSafety.CoverFromCapNm)) return true;
        return Send(sim, side, middle, t) || AirSafety.UnderCap(sim, side, t.Point);
    }

    /// <summary>
    /// Sends a pair to <paramref name="at"/>, or, when it would be there well before the patrol (due in
    /// <paramref name="hours"/>), waits: true then only means that a field or deck can spare one.
    /// </summary>
    private static bool Send(CampaignSim sim, string side, GeoPoint at, AirMissionTask t, double hours = 0, bool atLaunch = false)
    {
        var state = sim.State;
        var addon = AddonState.For(state);
        if (addon.PatrolCaps.Count >= Most || AirSafety.Danger(sim, side, at, samsOnly: true) != null) return false;
        var sources = new List<(double Nm, string Unit, Func<string> Launch)>();
        foreach (var sq in state.Squadrons.Where(q => q.SideId == side && q.AirliftOf == null && q.BaseId != null))
        {
            var b = state.Base(sq.BaseId);
            if (b == null || state.OwnerOf(b.id) != side || Coop.Theaters.ForeignBase(state, b.id) != null) continue;
            double nm = GeoPoint.DistanceNm(state.Position(b), at);
            var ready = sq.Airframes.Where(a => a.Status == AirframeStatus.Ready).ToList();
            if (nm > FieldNm || ready.Count < Pair + Spare || !AirSafety.Fighter(sim, ready[0].UnitIni)) continue;
            string unit = ready[0].UnitIni;
            sources.Add((nm, unit, () =>
            {
                var load = AirRoles.Pick(sim.Catalog.Aircraft(unit).LoadoutsIn(state.Now.Year), AirRole.AirSuperiority, sim.Catalog);
                if (load == null || !BaseOrders.Affords(state, sim.Catalog, sq.BaseId, unit, load.Name, Pair)) return null;
                var pending = sim.Air.Prepare(sq, unit, load.Name, Pair, Callsigns.Available(state, side, 1).FirstOrDefault(), false, out _);
                return Order(sim, pending, at) ? $"{Pair} {unit} from {b.name}" : null;
            }));
        }
        if (sim.Deck != null)
            foreach (var tf in state.TaskForces.Where(g => g.SideId == side && g.AtSea && g.DestinationPortId == null && Coop.Theaters.Foreign(state, g) == null))
            {
                double nm = GeoPoint.DistanceNm(tf.Position, at);
                if (nm > DeckNm) continue;
                foreach (var hull in sim.Deck.Carriers(tf))
                    sources.Add((nm, null, () =>
                    {
                        if (sim.Deck.LaunchRefused(hull) != null) return null;
                        var deckSpec = sim.Catalog.Ship(hull.UnitIni);
                        foreach (var type in sim.Deck.Wing(hull).Where(w => w.Flies && w.Launchable >= Pair + Spare && AirSafety.Fighter(sim, w.Type)))
                        {
                            var loads = CarrierAir.Loadouts(sim.Catalog, type.Type, deckSpec, state.Now.Year)
                                .Where(l => CarrierAir.StoresMissing(sim.Catalog, deckSpec, hull, l).Count == 0).ToList();
                            var load = AirRoles.Pick(loads, AirRole.AirSuperiority, sim.Catalog);
                            if (load == null) continue;
                            var pending = sim.Deck.Prepare(hull, type.Type, load.Name, Pair, Callsigns.Available(state, side, 1).FirstOrDefault(), false, out _);
                            if (Order(sim, pending, at)) return $"{Pair} {type.Type} from {hull.Name}";
                        }
                        return null;
                    }));
            }
        foreach (var s in sources.OrderBy(s => s.Nm))
        {
            // Too early: the pair would be out of fuel before the patrol comes. Follow asks again.
            if (hours > ArmingHours + s.Nm / Knots(sim, s.Unit))
            {
                if (atLaunch) Plugin.Log.LogInfo($"Patrol fighters: a pair will meet {t.UnitIni} ({t.Callsign}) at its search area in {hours:0.0} h.");
                return true;
            }
            string sent;
            try { sent = s.Launch(); } catch (Exception e) { Plugin.Log.LogWarning("Patrol fighters: " + e.Message); continue; }
            if (sent == null) continue;
            addon.PatrolCaps.Add(new PatrolCap { Lat = at.Lat, Lon = at.Lon, NeededAt = state.Now, TaskId = t.Mission == AirMission.Search ? t.Id : 0 });
            Plugin.Log.LogInfo($"Patrol fighters: {sent} ({s.Nm:0} nm) go up over the {t.Mission} of {t.UnitIni} ({t.Callsign}).");
            return true;
        }
        return false;
    }

    private static bool Order(CampaignSim sim, PendingFlight pending, GeoPoint at)
    {
        if (pending == null) return false;
        if (sim.Missions.Cap(sim.Missions.StandIn(pending), at, relieved: true) == null) return true;
        sim.Air.Cancel(pending);
        return false;
    }

    /// <summary>Stands down the pairs sent up here once no patrol aircraft has worked under them for half an hour.</summary>
    internal static void StandDown(CampaignSim sim)
    {
        var state = sim.State;
        var addon = AddonState.For(state);
        if (addon.PatrolCaps.Count == 0) return;
        string side = state.PlayerSideId;
        var work = new List<GeoPoint>();
        foreach (var f in state.Flights.Where(f => f.SideId == side && !f.Returning && AirSafety.NeedsCap(sim, side, f.UnitIni)))
        {
            work.Add(f.Position);
            if (f.Mission != null) work.Add(f.Mission.Point);
        }
        foreach (var t in state.Command?.Memory?.Tasks.OfType<AirMissionTask>() ?? Enumerable.Empty<AirMissionTask>())
            if (AirSafety.NeedsCap(sim, side, t.UnitIni) && !state.Flights.Any(f => f.Id == t.MoverId && f.Returning)) work.Add(Middle(state, t));
        foreach (var cap in addon.PatrolCaps.ToList())
        {
            var at = new GeoPoint(cap.Lat, cap.Lon);
            bool Here(GroupMission m) => m != null && m.Kind == MissionKind.Cap && GeoPoint.DistanceNm(m.Point, at) < 1;
            var stations = state.ReliefStations.Where(r => Here(r.Mission)).ToList();
            var pending = state.PendingFlights.Where(p => Here(p.Order)).ToList();
            if (stations.Count == 0 && pending.Count == 0) { addon.PatrolCaps.Remove(cap); continue; }
            if (work.Any(w => GeoPoint.DistanceNm(w, at) <= NeededNm)) { cap.NeededAt = state.Now; continue; }
            if ((state.Now - cap.NeededAt).TotalMinutes < 30) continue;
            foreach (var r in stations) sim.Reliefs.Stop(r);
            foreach (var p in pending.Where(state.PendingFlights.Contains)) sim.Air.Cancel(p);
            foreach (var f in state.Flights.Where(f => f.SideId == side && !f.Returning && Here(f.Mission)).ToList()) sim.Air.ReturnToBase(f, "patrol over");
            addon.PatrolCaps.Remove(cap);
            Plugin.Log.LogInfo("Patrol fighters: a pair stood down, no patrol works under it any more.");
        }
    }
}
