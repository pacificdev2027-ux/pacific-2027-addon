using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// The core's rebase refuels only at our own fields, so a field beyond one leg with none between is "beyond its reach" even
/// with tankers standing by. Here such a field is reached with one or two refuellings on the way: our tankers (ready on the
/// ground, or up without a mission of their own relief) fly to points on the course, the aircraft take off so as to pass
/// them, and each tanker goes home once it has given. Points that leave fuel to divert to a field of ours are preferred, and
/// the aircraft turn back while they still can when their tanker is late.
/// </summary>
internal static class TankerRebase
{
    private const double LegShare = 0.9, SpareShare = 0.1, DivertShare = 0.05, EarlyHours = 0.25, AtPointNm = 30, PassNm = 15;

    private sealed class Source
    {
        public Squadron Squadron; public Flight Flight; public string Type;
        public GeoPoint At, Home; public double Knots, RangeNm, ReadyHours; public List<double> Loads; public string Field;
    }

    private sealed class Stop { public GeoPoint At; public double FromStartNm; public Source From; public int Count; }

    private sealed class Plan { public List<Stop> Stops; public double Nm, Hours; }

    /// <summary>The tanker plans of the last list of choices, by field: Send makes that list itself, just before it orders the flight.</summary>
    private static readonly Dictionary<string, Plan> Last = new Dictionary<string, Plan>();

    private static bool On(CampaignState state, string side) =>
        Settings.TankerRebase.Value && state.IsPlayerSide(side) && CommanderEffects.IsOurs(state.Definition?.id);

    // ---------------- planning ----------------

    private static List<Source> Sources(CampaignSim sim, string side)
    {
        var state = sim.State;
        var list = new List<Source>();
        foreach (var f in state.Flights.Where(f => f.SideId == side && !f.Returning && Tankers.TankerRefused(state, f) == null && f.TankerFuelT >= 1))
        {
            // One on a relief station, meeting somebody or promised to another rebase keeps its job.
            if (f.Mission != null && (f.Mission.Kind != MissionKind.TankerStation || f.Mission.StationId != 0) || f.CarrierHullId != 0 || IsTanker(state, f.Id)) continue;
            var home = state.Squadron(f.SquadronId);
            if (home == null) continue;
            list.Add(new Source
            {
                Flight = f, Type = f.UnitIni, At = f.Position, Home = state.Position(state.Base(home.BaseId)), Knots = f.SpeedKnots,
                RangeNm = f.FuelNm, Loads = new List<double> { f.TankerFuelT }, Field = f.Name,
            });
        }
        foreach (var q in state.Squadrons.Where(q => q.SideId == side && state.OwnerOf(q.BaseId) == side))
        {
            if (!q.Airframes.Any(a => a.Status == AirframeStatus.Ready && a.TankerFuelT >= 1)) continue;
            if (BaseStrikes.RunwayOut(state, q.BaseId) || sim.Rebases.Closed(q.BaseId) || !Career.CommandsSquadron(state, q)) continue;
            foreach (var type in q.Airframes.Select(a => a.UnitIni).Distinct().Where(t => Tankers.IsTanker(state.Definition, t)).ToList())
            {
                var spec = sim.Catalog.Aircraft(type);
                var fit = sim.Rebases.LoadoutOf(type);
                if (spec == null || fit == null) continue;
                var at = state.Position(state.Base(q.BaseId));
                // In the order the core takes them, so the loads are those of the aircraft that go.
                var loads = q.Airframes.Where(a => a.UnitIni == type && a.Status == AirframeStatus.Ready).Select(a => a.TankerFuelT).ToList();
                loads = loads.Take(Math.Max(0, loads.Count - FrontSupports.Reserved(state, q, type))).ToList();
                if (loads.Sum() < 1) continue;
                list.Add(new Source
                {
                    Squadron = q, Type = type, At = at, Home = at, Knots = spec.CruiseKnots, RangeNm = spec.RangeNm(fit), Loads = loads,
                    ReadyHours = fit.ReadyUpMinutes * BaseStrikes.TurnaroundFactor(state, q.BaseId) / 60.0, Field = Rebases.Short(state.Base(q.BaseId).name),
                });
            }
        }
        return list;
    }

    /// <summary>The nearest source able to bring <paramref name="tons"/> to a point and fly home, with how many of its aircraft that takes.</summary>
    private static Stop Serve(List<Source> sources, GeoPoint at, double fromStart, double tons, Source taken, int takenCount)
    {
        Stop best = null;
        double least = double.MaxValue;
        foreach (var s in sources)
        {
            double way = GeoPoint.DistanceNm(s.At, at);
            if (way + GeoPoint.DistanceNm(at, s.Home) + s.Knots > 0.9 * s.RangeNm) continue;   // an hour on station, a tenth kept
            double hours = s.ReadyHours + way / Math.Max(1, s.Knots);
            if (hours >= least) continue;
            int skip = s == taken ? takenCount : 0, n = 0;
            if (s.Flight != null && skip > 0) continue;
            double sum = 0;
            while (sum < tons && skip + n < s.Loads.Count) sum += s.Loads[skip + n++];
            if (sum < tons || n == 0) continue;
            least = hours;
            best = new Stop { At = at, FromStartNm = fromStart, From = s, Count = n };
        }
        return best;
    }

    private static Plan Find(CampaignSim sim, string side, GeoPoint start, GeoPoint to, string unitIni, int count, List<Source> sources, Dictionary<(double, double), bool> safe)
    {
        var state = sim.State;
        var spec = sim.Catalog.Aircraft(unitIni);
        var fit = sim.Rebases.LoadoutOf(unitIni);
        double range = spec.RangeNm(fit), leg = range * LegShare, nm = GeoPoint.DistanceNm(start, to);
        if (range <= 0 || nm <= leg || nm > 2.6 * leg) return null;
        double perNm = count * fit.FuelKg / 1000.0 / range;
        var fields = state.Definition.bases.Where(b => b.kind == BaseKind.AirBase && state.OwnerOf(b.id) == side && !sim.Rebases.Closed(b.id)).Select(b => state.Position(b)).ToList();
        double bearing = GeoPoint.BearingDeg(start, to);
        var points = Enumerable.Range(1, 18).Select(i => i * nm / 19).Select(d => (Nm: d, At: GeoPoint.Offset(start, bearing, d))).ToList();
        // A point with a field of ours in reach should the tanker fail is worth a longer way for the tanker.
        double Risk(GeoPoint p, double fuel) => fields.Any(f => GeoPoint.DistanceNm(p, f) <= fuel - DivertShare * range) ? 0 : 1000;

        var found = new List<(double Cost, List<Stop> Stops)>();
        foreach (var p in points.Where(p => p.Nm <= leg && nm - p.Nm <= leg))
        {
            var one = Serve(sources, p.At, p.Nm, (nm + SpareShare * range - range) * perNm + 1, null, 0);
            if (one != null) found.Add((GeoPoint.DistanceNm(one.From.At, p.At) + Risk(p.At, range - p.Nm), new List<Stop> { one }));
        }
        if (found.Count == 0)
            foreach (var p in points.Where(p => p.Nm <= leg))
            {
                var one = Serve(sources, p.At, p.Nm, p.Nm * perNm + 1, null, 0);   // filled up at the first
                if (one == null) continue;
                foreach (var r in points.Where(r => r.Nm > p.Nm && r.Nm - p.Nm <= leg && nm - r.Nm <= leg))
                {
                    double need = nm - p.Nm + SpareShare * range - range;
                    if (need <= 0) continue;
                    var two = Serve(sources, r.At, r.Nm, need * perNm + 1, one.From, one.Count);
                    if (two != null) found.Add((GeoPoint.DistanceNm(one.From.At, p.At) + GeoPoint.DistanceNm(two.From.At, r.At) + Risk(p.At, range - p.Nm) + Risk(r.At, range - (r.Nm - p.Nm)), new List<Stop> { one, two }));
                }
            }
        bool Safe(GeoPoint at)
        {
            var key = (at.Lat, at.Lon);
            if (safe.TryGetValue(key, out bool ok)) return ok;
            string why = AirSafety.Danger(sim, side, at);
            return safe[key] = why == null || why.StartsWith("outside our fighters");
        }
        foreach (var f in found.OrderBy(x => x.Cost).Take(40))
        {
            if (!f.Stops.All(s => Safe(s.At))) continue;
            double off = fit.ReadyUpMinutes / 60.0;
            foreach (var s in f.Stops)
                off = Math.Max(off, s.From.ReadyHours + GeoPoint.DistanceNm(s.From.At, s.At) / s.From.Knots + EarlyHours - s.FromStartNm / spec.CruiseKnots);
            return new Plan { Stops = f.Stops, Nm = nm, Hours = off + nm / spec.CruiseKnots };
        }
        return null;
    }

    private static string By(CampaignSim sim, Plan plan) => string.Join(" and ", plan.Stops.Select(s =>
        s.From.Flight != null ? s.From.Flight.Name : $"{s.Count} × {sim.Catalog.DisplayName(s.From.Type)} from {s.From.Field}"));

    [HarmonyPatch(typeof(Rebases), nameof(Rebases.Choices), typeof(Squadron), typeof(string), typeof(int))]
    internal static class ChoicesPatch
    {
        static void Postfix(Rebases __instance, Squadron from, string unitIni, int count, ref List<Rebases.Choice> __result)
        {
            Last.Clear();
            try
            {
                var sim = CampaignSession.Sim;
                if (sim == null || sim.Rebases != __instance || from == null || count < 1 || !On(sim.State, from.SideId)) return;
                if (Tankers.IsTanker(sim.State.Definition, unitIni) || Airlift.IsTransport(sim.State.Definition, unitIni)) return;
                var far = __result.Where(c => c.Carrier == null && c.NoWay != null && !__instance.Closed(c.Field.id)).ToList();
                if (far.Count == 0) return;
                var sources = Sources(sim, from.SideId);
                var start = sim.State.Position(sim.State.Base(from.BaseId));
                var safe = new Dictionary<(double, double), bool>();
                foreach (var c in far)
                {
                    if (sources.Count == 0) { c.NoWay += ", and no loaded tanker of ours is ready"; continue; }
                    var to = sim.State.Position(c.Field);
                    var plan = Find(sim, from.SideId, start, to, unitIni, count, sources, safe);
                    if (plan == null)
                    {
                        // Fewer aircraft need less fuel: say how many would do.
                        int lo = 0, hi = count;
                        while (hi - lo > 1)
                        {
                            int mid = (lo + hi) / 2;
                            if (Find(sim, from.SideId, start, to, unitIni, mid, sources, safe) != null) lo = mid; else hi = mid;
                        }
                        c.NoWay = lo > 0 ? $"no way: tankers can take only {lo} at once" : c.NoWay + ", even with our tankers";
                        continue;
                    }
                    c.NoWay = null;
                    c.Nm = plan.Nm;
                    c.Hours = plan.Hours;
                    c.Stops = new List<string>();
                    c.Way = "tanker: " + By(sim, plan);
                    try { c.Danger = sim.Airlift.Danger(sim.Airlift.View(from.SideId), new List<(GeoPoint, GeoPoint)> { (start, to) }); } catch { }
                    Last[c.Field.id] = plan;
                }
                __result = __result.OrderBy(c => c.NoWay != null).ThenBy(c => c.Nm).ToList();
            }
            catch (Exception e) { Plugin.Log.LogWarning("Rebase by tanker, fields: " + e); }
        }
    }

    // ---------------- ordering ----------------

    [HarmonyPatch]
    internal static class SendPatch
    {
        static MethodBase TargetMethod() => AccessTools.Method(typeof(Rebases), nameof(Rebases.Send),
            new[] { typeof(Squadron), typeof(string), typeof(int), typeof(string), typeof(string), typeof(string).MakeByRefType() });

        static void Postfix(Rebases __instance, Squadron from, string toId, ref string refused, ref PendingFlight __result)
        {
            if (__result == null || toId == null || !Last.TryGetValue(toId, out var plan)) return;
            Last.Clear();
            var sim = CampaignSession.Sim;
            var order = new TankerFerry();
            try
            {
                var state = sim.State;
                var addon = AddonState.For(state);
                order.Side = from.SideId; order.Callsign = __result.Callsign; order.PendingId = __result.Id; order.ToId = toId;
                string by = By(sim, plan);
                foreach (var s in plan.Stops)
                {
                    var meet = new TankerMeet { Lat = s.At.Lat, Lon = s.At.Lon, FromStartNm = s.FromStartNm };
                    if (s.From.Flight != null)
                    {
                        refused = sim.Missions.TankerStation(s.From.Flight, s.At);
                        meet.FlightId = s.From.Flight.Id;
                    }
                    else
                    {
                        string name = Callsigns.Available(state, from.SideId, 1).FirstOrDefault() ?? $"Tanker {state.NextId()}";
                        var up = sim.Air.Prepare(s.From.Squadron, s.From.Type, sim.Rebases.LoadoutOf(s.From.Type).Name, s.Count, name, true, out refused);
                        if (up != null)
                        {
                            up.Order = new GroupMission { Kind = MissionKind.TankerStation, Point = s.At, AreaNm = 15.0 / Math.Sqrt(2.0) };
                            meet.PendingId = up.Id;
                            meet.Callsign = name;
                            refused = null;
                        }
                    }
                    if (refused != null) break;
                    order.Meets.Add(meet);
                }
                if (refused != null)
                {
                    Release(sim, order);
                    sim.Air.Cancel(__result);
                    __result = null;
                    refused = "The tanker can't go: " + refused;
                    return;
                }
                addon.Ferries.Add(order);
                Time(sim, order, __result, first: true);
                state.Tell(from.SideId, $"{order.Callsign} rebases to {state.Base(toId).name} with tankers: {by} refuel{(plan.Stops.Count == 1 && plan.Stops[0].Count == 1 ? "s" : "")} it on the way, then return{(plan.Stops.Count == 1 && plan.Stops[0].Count == 1 ? "s" : "")}. It takes off {TimeText.At(__result.ReadyAt, state.Now)}.",
                    MessageKind.Air, MessageLevel.Routine, state.Position(state.Base(from.BaseId)));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Rebase by tanker, order: " + e);
                try { Release(sim, order); if (__result != null) sim.Air.Cancel(__result); AddonState.For(sim.State).Ferries.Remove(order); } catch { }
                __result = null;
                refused = "The tankers could not be ordered.";
            }
        }
    }

    /// <summary>Sets the take-offs so that each tanker is on its point a quarter of an hour before the aircraft pass it.</summary>
    private static void Time(CampaignSim sim, TankerFerry order, PendingFlight ferry, bool first)
    {
        var state = sim.State;
        double knots = Math.Max(1, sim.Catalog.Aircraft(ferry.UnitIni).CruiseKnots);
        var off = ferry.ReadyAt > state.Now ? ferry.ReadyAt : state.Now;
        var need = off;
        foreach (var m in order.Meets)
        {
            var there = Arrival(sim, m).AddHours(EarlyHours - m.FromStartNm / knots);
            if (there > need) need = there;
        }
        if (first || (need - off).TotalMinutes > 1) ferry.ReadyAt = need;
        if (!first) return;
        // A tanker with time in hand waits on the ground.
        foreach (var m in order.Meets)
        {
            var up = state.PendingFlights.FirstOrDefault(p => p.Id == m.PendingId);
            if (up == null) continue;
            double spare = (ferry.ReadyAt.AddHours(m.FromStartNm / knots - EarlyHours) - Arrival(sim, m)).TotalHours;
            if (spare > 0) up.ReadyAt = up.ReadyAt.AddHours(spare);
        }
    }

    private static DateTime Arrival(CampaignSim sim, TankerMeet m)
    {
        var state = sim.State;
        var at = new GeoPoint(m.Lat, m.Lon);
        var f = state.Flights.FirstOrDefault(x => x.Id == m.FlightId);
        if (f != null) return state.Now.AddHours(GeoPoint.DistanceNm(f.Position, at) / Math.Max(1, f.SpeedKnots));
        var p = state.PendingFlights.FirstOrDefault(x => x.Id == m.PendingId);
        if (p == null) return state.Now;
        var from = state.Position(state.Base(state.Squadron(p.SquadronId).BaseId));
        return (p.ReadyAt > state.Now ? p.ReadyAt : state.Now).AddHours(GeoPoint.DistanceNm(from, at) / Math.Max(1, sim.Catalog.Aircraft(p.UnitIni).CruiseKnots));
    }

    // ---------------- flying ----------------

    /// <summary>The core plots a rebase only through fields in reach: one with a tanker still to meet flies straight to its field.</summary>
    [HarmonyPatch(typeof(Rebases), "Plot")]
    internal static class PlotPatch
    {
        static bool Prefix(Rebases __instance, Flight flight, RebaseOrder order, ref bool __result)
        {
            try
            {
                var state = __instance._state;
                if (order == null || order != flight.Rebase || order.ToHullId != 0 || !state.IsPlayerSide(flight.SideId)) return true;
                var ferry = AddonState.For(state)?.Ferries.FirstOrDefault(f => Is(f, flight));
                if (ferry == null || ferry.Meets.All(m => m.Done)) return true;
                if (state.OwnerOf(order.ToId) != flight.SideId || __instance.Closed(order.ToId)) return true;
                order.Stops.Clear();
                flight.Route.Clear();
                flight.Route.Add(new RoutePoint { Point = state.Position(state.Base(order.ToId)), IsWaypoint = true });
                __result = true;
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Rebase by tanker, course: " + e.Message); return true; }
        }
    }

    private static bool Is(TankerFerry f, Flight flight) =>
        f.FlightId != 0 ? f.FlightId == flight.Id : f.Side == flight.SideId && f.Callsign == flight.Name && f.ToId == flight.Rebase?.ToId;

    /// <summary>Is this flight a tanker on its way to a rebase, or waiting for one?</summary>
    internal static bool IsTanker(CampaignState state, int flightId) =>
        AddonState.For(state)?.Ferries.Any(f => f.Meets.Any(m => !m.Done && m.FlightId == flightId)) == true;

    internal static void Step(CampaignSim sim, AddonState addon)
    {
        foreach (var f in addon.Ferries.ToList())
        {
            try { if (Over(sim, f)) { Release(sim, f); addon.Ferries.Remove(f); } }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Rebase by tanker: " + e);
                addon.Ferries.Remove(f);
                try { Release(sim, f); } catch { }
            }
        }
    }

    private static bool Over(CampaignSim sim, TankerFerry f)
    {
        var state = sim.State;
        foreach (var m in f.Meets.Where(m => !m.Done && m.FlightId == 0 && state.PendingFlights.All(p => p.Id != m.PendingId)))
            m.FlightId = state.Flights.FirstOrDefault(x => x.SideId == f.Side && x.Name == m.Callsign && x.Mission?.Kind == MissionKind.TankerStation)?.Id ?? 0;
        bool Coming(TankerMeet m) => state.PendingFlights.Any(p => p.Id == m.PendingId && p.Order != null && p.LaunchWhenReady)
            || state.Flights.Any(x => m.FlightId != 0 && x.Id == m.FlightId && !x.Returning && x.Mission?.Kind == MissionKind.TankerStation);

        var ground = state.PendingFlights.FirstOrDefault(p => p.Id == f.PendingId);
        if (ground != null)
        {
            if (f.Meets.All(Coming)) { Time(sim, f, ground, first: false); return false; }
            var home = state.Squadron(ground.SquadronId);
            sim.Air.Cancel(ground);
            state.Tell(f.Side, $"{f.Callsign}'s rebase to {state.Base(f.ToId).name} is off: its tanker is no longer coming.", MessageKind.Air, MessageLevel.Notice, home == null ? (GeoPoint?)null : state.Position(state.Base(home.BaseId)));
            return true;
        }
        var flight = state.Flights.FirstOrDefault(x => Is(f, x));
        if (flight?.Rebase == null || flight.Rebase.ToId != f.ToId) return true;   // called off, given other orders, or down
        f.FlightId = flight.Id;

        var to = state.Position(state.Base(f.ToId));
        double left = GeoPoint.DistanceNm(flight.Position, to), spare = DivertShare * flight.MaxFuelNm;
        int i = f.Meets.FindIndex(m => !m.Done);
        if (i < 0) return true;
        var meet = f.Meets[i];
        var at = new GeoPoint(meet.Lat, meet.Lon);
        var next = i + 1 < f.Meets.Count ? new GeoPoint(f.Meets[i + 1].Lat, f.Meets[i + 1].Lon) : to;
        bool there = left <= GeoPoint.DistanceNm(at, to) + PassNm;
        if (!there && Coming(meet))
        {
            // The last chance to turn back: go on only if the tanker will be there in time.
            double home = state.Definition.bases.Where(b => b.kind == BaseKind.AirBase && state.OwnerOf(b.id) == f.Side && !sim.Rebases.Closed(b.id))
                .Select(b => GeoPoint.DistanceNm(flight.Position, state.Position(b))).DefaultIfEmpty(double.MaxValue).Min();
            if (flight.FuelNm - home - spare > 60 || flight.FuelNm < home) return false;
            double pass = GeoPoint.DistanceNm(flight.Position, at) / Math.Max(1, flight.SpeedKnots);
            if ((Arrival(sim, meet) - state.Now).TotalHours <= pass + 0.1) return false;
            sim.Rebases.Stranded(flight, "its tanker is late");
            return true;
        }

        var tanker = state.Flights.FirstOrDefault(x => x.Id == meet.FlightId && meet.FlightId != 0);
        if (there && tanker != null && GeoPoint.DistanceNm(tanker.Position, at) <= AtPointNm)
        {
            double given = Tankers.Give(sim.Catalog, tanker, flight);
            if (given > 0)
                state.Tell(f.Side, $"{flight.Name} refuelled from {tanker.Name}: {given:N0} t, its fuel {100 * flight.FuelNm / Math.Max(1, flight.MaxFuelNm):0} %. {tanker.Name} goes home.", MessageKind.Air, MessageLevel.Routine, flight.Position, flight.Id);
        }
        if (flight.FuelNm < GeoPoint.DistanceNm(flight.Position, next) + spare)
        {
            sim.Rebases.Stranded(flight, there && tanker != null ? "its tanker could not give enough" : "its tanker is not there");
            return true;
        }
        meet.Done = true;
        SendHome(sim, meet);
        return f.Meets.All(m => m.Done);
    }

    private static void Release(CampaignSim sim, TankerFerry f)
    {
        foreach (var m in f.Meets.Where(m => !m.Done)) { m.Done = true; SendHome(sim, m); }
    }

    private static void SendHome(CampaignSim sim, TankerMeet m)
    {
        var state = sim.State;
        var p = state.PendingFlights.FirstOrDefault(x => x.Id == m.PendingId && m.PendingId != 0);
        if (p != null) { sim.Air.Cancel(p); return; }
        var t = state.Flights.FirstOrDefault(x => x.Id == m.FlightId && m.FlightId != 0);
        // Only from our station: with other orders since, it is no longer ours to send.
        if (t != null && !t.Returning && t.Mission?.Kind == MissionKind.TankerStation && GeoPoint.DistanceNm(t.Mission.Point, new GeoPoint(m.Lat, m.Lon)) < 1)
            sim.Air.ReturnToBase(t, "its rebase refuelled");
    }
}
