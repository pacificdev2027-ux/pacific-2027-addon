using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// The base mod lets a dry ship group limp at 5 knots, which its map factor makes 15: ships crossed whole seas on empty tanks. A group with a dry ship now
/// stops. Its own supply ship refuels it if it has one; else an oiler sails from the nearest port of its side with fuel, a ship like any other that can be found and sunk.
/// It costs points, gives just enough to reach that port, and goes home. The same for both sides.
/// </summary>
internal static class FuelRescue
{
    internal static bool On => Settings.DryShipsStop.Value && CommanderEffects.IsOurs(CampaignSession.Sim?.State?.Definition?.Id);
    private static double _last = -1;

    internal static bool IsOiler(AddonState addon, int id) => addon.OilersHome.Contains(id) || addon.FuelRescues.Any(r => r.OilerId == id);
    private static bool Counts(TaskForce t) => t.AtSea && t.Convoy == null && !t.HiddenSub && t.Ships.Count > 0;
    private static bool Burns(ShipSpec s) => s != null && !s.Nuclear && s.EnduranceNm > 0;

    internal static double WayNm(TaskForce tf)
    {
        double nm = 0; var at = tf.Position;
        foreach (var p in tf.Route) { nm += GeoPoint.DistanceNm(at, p.Point); at = p.Point; }
        return nm;
    }

    internal static int Price(CampaignState state) =>
        MissileData.For(state.Definition.FilePath)?.Oilers.TryGetValue(state.PlayerSideId, out var o) == true ? o.Points : 0;

    internal static void Step(CampaignSim sim, AddonState addon, MissileData data, double now)
    {
        if (!On) return;
        if (now >= _last && now - _last < 0.1) return;
        bool hour = now < _last || (int)now != (int)_last;
        _last = now;
        var state = sim.State;
        FuelAsk.Quiet = true;
        try
        {
            foreach (var ship in state.TaskForces.Where(t => IsOiler(addon, t.Id)).SelectMany(t => t.Ships)) ship.Fuel = 1; // it burns what it carries
            foreach (var tf in state.TaskForces.Where(Counts).ToList())
                try { if (hour) OwnSupplyShip(sim, tf); if (Logistics.OutOfFuel(tf)) Stop(sim, addon, tf, now); }
                catch (Exception e) { Plugin.Log.LogWarning($"Out of fuel, {tf.Name}: {e.Message}"); }
            foreach (var r in addon.FuelRescues.ToList())
                try { if (!Look(sim, addon, data, r, now)) addon.FuelRescues.Remove(r); }
                catch (Exception e) { r.NextTry = now + 1; Plugin.Log.LogWarning($"Oiler for {r.GroupId}: {e.Message}"); }
            foreach (int id in addon.OilersHome.ToList())
                try { if (Home(sim, id)) addon.OilersHome.Remove(id); }
                catch (Exception e) { Plugin.Log.LogWarning($"Oiler {id} home: {e.Message}"); }
        }
        finally { FuelAsk.Quiet = false; }
    }

    /// <summary>A supply ship in the group fills its own group: the base mod lets it supply only others.</summary>
    private static void OwnSupplyShip(CampaignSim sim, TaskForce tf)
    {
        if (Logistics.FuelLevel(tf) > 0.4) return;
        var from = tf.Ships.Where(s => s.Cargo != null && s.Cargo.ShipFuelT >= 1).ToList();
        if (from.Count == 0) return;
        bool dry = Logistics.OutOfFuel(tf); double given = 0;
        foreach (var ship in tf.Ships.OrderBy(s => s.Fuel))
        {
            var spec = sim.Catalog.Ship(ship.UnitIni);
            if (!Burns(spec) || spec.FuelT <= 0) continue;
            foreach (var s in from)
            {
                double t = Math.Min((1 - ship.Fuel) * spec.FuelT, s.Cargo.ShipFuelT);
                if (t <= 0) continue;
                s.Cargo.ShipFuelT -= t; ship.Fuel = Math.Min(1, ship.Fuel + t / spec.FuelT); given += t;
            }
        }
        if (given < 1) return;
        tf.FuelWarned = 1; tf.SpeedKnots = Logistics.SpeedOf(tf, sim.Catalog);
        sim.State.Tell(tf.SideId, $"{tf.Name} refuelled at sea from {from[0].Name}, {given:N0} t{(dry ? ": its tanks were dry" : "")}. Left aboard: {from.Sum(s => s.Cargo.ShipFuelT):N0} t.", MessageKind.Fleet, MessageLevel.Notice, tf.Position, tf.Id);
    }

    private static void Stop(CampaignSim sim, AddonState addon, TaskForce tf, double now)
    {
        if (!addon.FuelRescues.Any(r => r.GroupId == tf.Id) && !addon.FuelRescues.Any(r => r.OilerId == tf.Id))
            addon.FuelRescues.Add(new FuelRescueOp { GroupId = tf.Id, SideId = tf.SideId, NextTry = now, Orders = FuelReturn.Orders(tf) });
        if (tf.Mission != null) sim.Missions.Cancel(tf);
        tf.Route.Clear(); tf.DestinationPortId = null; tf.SpeedKnots = 0;
    }

    private static List<(Hull Hull, ShipSpec Spec, double To)> Wants(CampaignSim sim, TaskForce tf, double portNm) =>
        tf.Ships.Select(h => (h, sim.Catalog.Ship(h.UnitIni))).Where(x => Burns(x.Item2)).Select(x => (x.h, x.Item2, FuelRules.Rescue(x.Item2.EnduranceNm, portNm))).ToList();

    /// <summary>False when it is over.</summary>
    private static bool Look(CampaignSim sim, AddonState addon, MissileData data, FuelRescueOp r, double now)
    {
        var state = sim.State;
        var tf = state.TaskForces.FirstOrDefault(t => t.Id == r.GroupId);
        var oiler = r.OilerId == 0 ? null : state.TaskForces.FirstOrDefault(t => t.Id == r.OilerId);
        if (tf == null || !Counts(tf) || !Logistics.OutOfFuel(tf)) // sunk, or refuelled by somebody else
        {
            if (oiler != null) addon.OilersHome.Add(oiler.Id);
            return false;
        }
        bool ours = state.IsPlayerSide(tf.SideId);
        if (r.OilerId != 0 && oiler == null)
        {
            r.OilerId = 0; r.NextTry = now + 6; r.Told = null;
            if (ours) state.Tell(tf.SideId, $"The oiler for {tf.Name} was lost on the way. Another sails in 6 hours.", MessageKind.Fleet, MessageLevel.Notice, tf.Position, tf.Id);
        }
        if (oiler != null)
        {
            if (GeoPoint.DistanceNm(oiler.Position, tf.Position) <= 5 || oiler.Route.Count == 0 && GeoPoint.DistanceNm(oiler.Position, tf.Position) <= 20) { Give(sim, addon, r, tf, oiler); return false; }
            if (oiler.Mission != null) sim.Missions.Cancel(oiler);
            if (oiler.Route.Count == 0 || GeoPoint.DistanceNm(oiler.Route[oiler.Route.Count - 1].Point, tf.Position) > 20) sim.Orders.SetCourse(oiler, tf.Position, append: false, enterPort: false);
            return true;
        }
        if (now < r.NextTry || !data.Oilers.TryGetValue(tf.SideId, out var kind)) return true;
        r.NextTry = now + 1;
        string no = null;
        int points = state.PointsOf(tf.SideId);
        if (ours && points < kind.Points) no = $"an oiler costs {kind.Points} points and we have {points}. It sails as soon as we can pay";
        else foreach (var port in sim.Missions.PortsOf(tf).Take(8))
        {
            double nm = GeoPoint.DistanceNm(tf.Position, state.Position(port));
            double tons = Wants(sim, tf, nm).Sum(x => Math.Max(0, x.To - x.Hull.Fuel) * x.Spec.FuelT);
            var stock = state.StockOf(port.id);
            if (stock.ShipFuelT < tons) continue;
            var sent = sim.Shipyards.Replace(kind.Unit, kind.Nation, port, tf.SideId);
            sent.Rules = Rules.AvoidContact;
            if (sim.Orders.Sortie(sent, force: true) != null || sim.Orders.SetCourse(sent, tf.Position, append: false, enterPort: false) != null) { state.TaskForces.Remove(sent); continue; }
            stock.ShipFuelT -= tons;
            state.Points[tf.SideId] = points - Math.Min(points, kind.Points);
            r.OilerId = sent.Id; r.PortId = port.id;
            if (ours)
            {
                double knots = Movement.MapKnots(sent);
                state.Tell(tf.SideId, $"{tf.Name} is out of fuel and has stopped. The oiler {sent.Name} sails from {port.name} with {tons:N0} t ({kind.Points} points)" + (knots > 0 ? $", there in about {WayNm(sent) / knots:0} h" : "") + ". It has no escort.", MessageKind.Fleet, MessageLevel.Notice, tf.Position, tf.Id);
            }
            return true;
        }
        no ??= "no port of ours has fuel to send";
        if (ours && r.Told != no) state.Tell(tf.SideId, $"{tf.Name} is out of fuel and has stopped: {no}.", MessageKind.Fleet, MessageLevel.Notice, tf.Position, tf.Id);
        r.Told = no;
        return true;
    }

    private static void Give(CampaignSim sim, AddonState addon, FuelRescueOp r, TaskForce tf, TaskForce oiler)
    {
        var state = sim.State;
        var port = sim.Missions.PortsOf(tf).FirstOrDefault(b => b.id == r.PortId) ?? sim.Missions.PortsOf(tf).FirstOrDefault();
        double nm = port == null ? 500 : GeoPoint.DistanceNm(tf.Position, state.Position(port));
        foreach (var x in Wants(sim, tf, nm)) x.Hull.Fuel = Math.Max(x.Hull.Fuel, x.To);
        tf.FuelWarned = 0; // no second round of "fuel down to" on the way in
        tf.SpeedKnots = Logistics.SpeedOf(tf, sim.Catalog);
        addon.OilersHome.Add(oiler.Id);
        string bound = port != null && sim.Missions.ReturnToPort(tf, port) == null ? $"makes for {port.name}, {nm:0} nm" : "waits for orders";
        if (!state.IsPlayerSide(tf.SideId)) return;
        if (port != null && r.Orders != null && !(state.Command != null && state.Command.Automatic(tf.Id)))
        {
            r.Orders.PortId = port.id;
            addon.FuelResumes[tf.Id] = r.Orders;
            addon.FuelReturns[tf.Id] = 2;
        }
        state.Tell(tf.SideId, $"{oiler.Name} has reached {tf.Name}: it has fuel for a port again and {bound}.", MessageKind.Fleet, MessageLevel.Notice, tf.Position, tf.Id);
    }

    /// <summary>True when the oiler is home (and gone from the map) or lost.</summary>
    private static bool Home(CampaignSim sim, int id)
    {
        var state = sim.State;
        var tf = state.TaskForces.FirstOrDefault(t => t.Id == id);
        if (tf == null) return true;
        if (tf.AtSea)
        {
            if (tf.Mission?.Kind != MissionKind.ReturnToPort) sim.Missions.ReturnToPort(tf, sim.Missions.PortsOf(tf).FirstOrDefault());
            return false;
        }
        state.TaskForces.Remove(tf);
        state.Disengaged.RemoveAll(d => d.A == id || d.B == id);
        return true;
    }

    /// <summary>When help comes to a dry group: short for the bar, whole for the box over it.</summary>
    internal static (string Short, string Whole) Waiting(TaskForce tf)
    {
        var state = CampaignSession.Sim.State;
        var r = AddonState.For(state).FuelRescues.FirstOrDefault(x => x.GroupId == tf.Id);
        var oiler = r == null || r.OilerId == 0 ? null : state.TaskForces.FirstOrDefault(t => t.Id == r.OilerId);
        if (oiler != null)
        {
            var hours = Movement.HoursToRoutePoints(oiler);
            double h = hours == null || hours.Length == 0 ? double.NaN : hours[hours.Length - 1];
            if (double.IsNaN(h) || double.IsInfinity(h)) return ("oiler held up", $"Oiler {oiler.Name} is on its way, but held up");
            string at = TimeText.At(state.Now.AddHours(h), state.Now), from = r.PortId == null ? null : state.Base(r.PortId)?.name;
            return ("oiler " + at, $"Oiler arrives {at}, in {(h < 1 ? "under an hour" : $"{h:0} h")}" + (from == null ? "" : $" (from {from})"));
        }
        if (r?.Told != null) return ("no oiler yet", "No oiler yet: " + r.Told);
        double wait = r == null ? 0 : r.NextTry - MissileWar.Hour(state);
        return wait >= 1 ? ($"oiler sails in {wait:0} h", $"The next oiler sails in {wait:0} h") : ("oiler about to sail", "An oiler sails as soon as the clock runs");
    }

    [HarmonyPatch(typeof(Logistics), nameof(Logistics.SpeedOf), typeof(TaskForce), typeof(IUnitCatalog))]
    internal static class SpeedPatch
    {
        static void Postfix(TaskForce taskForce, ref double __result)
        {
            if (__result > 0 && taskForce.Convoy == null && taskForce.AtSea && Logistics.OutOfFuel(taskForce) && On) __result = 0;
        }
    }

    [HarmonyPatch(typeof(Logistics), nameof(Logistics.Burn))]
    internal static class TextPatch
    {
        static void Prefix(TaskForce taskForce, out bool __state) => __state = Logistics.OutOfFuel(taskForce);
        static void Postfix(Logistics __instance, TaskForce taskForce, bool __state)
        {
            if (__state || !Logistics.OutOfFuel(taskForce) || !On) return;
            string end = $" is out of fuel: limping at {Logistics.LimpKnots:0} kn.";
            foreach (var m in __instance._state.Messages.Skip(Math.Max(0, __instance._state.Messages.Count - 5)).Concat(__instance._state.Feed.Skip(Math.Max(0, __instance._state.Feed.Count - 5))))
                if (m.MoverId == taskForce.Id && m.Text != null && m.Text.EndsWith(end, StringComparison.Ordinal)) m.Text = m.Text.Replace(end, " is out of fuel and stops.");
        }
    }

    [HarmonyPatch(typeof(Orders), nameof(Orders.CourseRefused))]
    internal static class CoursePatch
    {
        static void Postfix(Mover mover, ref string __result)
        {
            if (__result == null && mover is TaskForce tf && Counts(tf) && Logistics.OutOfFuel(tf) && On) __result = tf.Name + " is out of fuel: it can't move until it is refuelled.";
        }
    }
}
