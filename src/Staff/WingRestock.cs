using Pacific2027.Missiles;
using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;

namespace Pacific2027.Staff;

/// <summary>
/// Restock a carrier's air wing in port: the fixed-wing aircraft she has lost are replaced for points, at the
/// aircraft's price in the Shipyard ("strikes.carrierRefill" may set a share of it), and land aboard a few a day, wherever she is by then. DCM has such a rule but gives the player no order
/// for it, and only at depots: here any port of ours does. They travel as DCM's own aircraft orders for a carrier: the Shipyard lists
/// them, and what finds no place aboard is paid back. Enemy carriers: EnemyAircraft. Lost helicopters come back free, as DCM has it. The player picks types and numbers (<see cref="WingPickerViewModel"/>);
/// the emptiest squadron lands first.
/// </summary>
internal static class WingRestock
{
    internal sealed class Gap { public Hull Hull; public ShipSpec Spec; public string Type; public int Full, Lost, Price; }

    internal static List<Gap> Gaps(CampaignSim sim, TaskForce tf)
    {
        var gaps = new List<Gap>();
        foreach (var hull in tf.Ships)
        {
            var spec = sim.Catalog.Ship(hull.UnitIni);
            if (spec == null || !CarrierWings.Tracked(spec, hull)) continue;
            foreach (var type in CarrierWings.Full(spec, hull).Select(g => g.Aircraft).Distinct())
            {
                if (sim.Catalog.Aircraft(type)?.Helicopter != false) continue;
                int lost = CarrierWings.LostOf(sim.State, spec, hull, type) - Admiralty.OnTheirWay(sim.State, hull, type);
                if (lost <= 0) continue;
                gaps.Add(new Gap
                {
                    Hull = hull, Spec = spec, Type = type, Lost = lost,
                    Full = CarrierWings.Full(spec, hull).Where(g => g.Aircraft == type).Sum(g => g.Count),
                    Price = PriceOf(sim.State, sim.Catalog, tf.SideId, type)
                });
            }
        }
        return gaps;
    }

    internal static CarrierRefillDef Rules(CampaignState state) => MissileData.For(state.Definition.FilePath)?.CarrierRefill ?? new CarrierRefillDef();

    internal static int PriceOf(CampaignState state, IUnitCatalog catalog, string side, string type)
    {
        int listed = state.Definition.catalogue.FirstOrDefault(e => e.side == side && e.aircraft && e.unit == type)?.cost ?? 0;
        return Rules(state).Price(listed > 0 ? listed : Scoring.AircraftValue(catalog.Aircraft(type)));
    }

    private static int OnTheirWay(CampaignState state, Hull hull) => state.BuildOrders.Where(o => o.HullId == hull.Id && o.HullId != 0).Sum(o => o.Count);

    internal static bool HasCarrier(CampaignSim sim, TaskForce tf) =>
        tf.Ships.Any(h => sim.Catalog.Ship(h.UnitIni) is ShipSpec s && CarrierWings.Tracked(s, h));

    internal static string Refused(CampaignSim sim, TaskForce tf)
    {
        var state = sim.State;
        if (tf == null || !state.TaskForces.Contains(tf)) return "That group is gone.";
        if (Career.OutsideText(state, tf) is string outside) return outside;
        if (tf.AtSea) return tf.Name + " is at sea: lost aircraft are replaced in port.";
        if (state.OwnerOf(tf.PortId) != tf.SideId) return "Lost aircraft are replaced in a port of ours.";
        var gaps = Gaps(sim, tf);
        if (gaps.Count == 0) return tf.Name + ": no aircraft to replace (those in the air or on their way to her are not lost).";
        int least = gaps.Min(g => g.Price);
        if (state.PointsOf(tf.SideId) < least) return $"Not enough points: {least} for one aircraft, {state.PointsOf(tf.SideId)} in hand.";
        return null;
    }

    /// <summary>Orders the aircraft picked, as far as they are lost and the points go. Returns why not, or null.</summary>
    internal static string Buy(CampaignSim sim, TaskForce tf, Dictionary<(int Hull, string Type), int> picked)
    {
        string no = Refused(sim, tf);
        if (no != null) return no;
        var state = sim.State;
        var gaps = Gaps(sim, tf);
        foreach (var g in gaps) g.Lost = Math.Min(g.Lost, picked.TryGetValue((g.Hull.Id, g.Type), out int n) ? Math.Max(0, n) : 0);
        int wanted = gaps.Sum(g => g.Lost), spent = 0;
        var bought = new Dictionary<string, int>();
        var rules = Rules(state);
        var last = state.Now;
        while (true)
        {
            var g = gaps.Where(x => x.Lost > 0 && x.Price <= state.PointsOf(tf.SideId)).OrderByDescending(x => (double)x.Lost / x.Full).ThenByDescending(x => x.Price).FirstOrDefault();
            if (g == null) break;
            double days = rules.DaysFor(OnTheirWay(state, g.Hull));
            var order = state.BuildOrders.FirstOrDefault(o => o.HullId == g.Hull.Id && o.UnitIni == g.Type && o.Ordered == state.Now && o.Days == days && !o.Requested);
            if (order == null)
                state.BuildOrders.Add(order = new BuildOrder { Id = state.NextId(), SideId = tf.SideId, UnitIni = g.Type, Aircraft = true, Count = 0, HullId = g.Hull.Id, YardId = tf.PortId, Nation = tf.Nation, Days = days, Ordered = state.Now, Started = state.Now });
            order.Count++;
            order.Cost += g.Price;
            if (order.Due > last) last = order.Due.Value;
            state.Points[tf.SideId] = state.PointsOf(tf.SideId) - g.Price;
            g.Lost--;
            spent += g.Price;
            bought[g.Type] = (bought.TryGetValue(g.Type, out var n) ? n : 0) + 1;
        }
        int got = bought.Values.Sum();
        if (got == 0) return wanted == 0 ? "No aircraft picked." : $"Not enough points: {state.PointsOf(tf.SideId)} in hand.";
        string msg = $"{tf.Name}: replacement aircraft ordered at {state.Base(tf.PortId).name}, {string.Join(", ", bought.OrderByDescending(b => b.Value).Select(b => $"{b.Value} {sim.Catalog.DisplayName(b.Key)}"))} ({spent} points). {rules.PerDay} a day land aboard each carrier, the last on {last:d MMM HH:mm}Z, at sea too"
                     + (got < wanted ? $"; {wanted - got} more when there are the points." : ".");
        state.Tell(tf.SideId, msg, MessageKind.Air, MessageLevel.Notice, tf.Position, tf.Id);
        Plugin.Log.LogInfo("Wing restock: " + msg);
        return null;
    }
}
