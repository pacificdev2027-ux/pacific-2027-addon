using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// Air assault: one order on an enemy port or island airfield, in the menu that has "Invade". The group sails until its
/// transport helicopters and MV-22s reach the target, stops there, and they bring battalions of its landing force in by
/// two trips; the fight ashore is settled with the core's own ground resolver, against the same defenders a landing meets.
/// SAM sites, anti-aircraft guns and unopposed enemy fighters shoot aircraft down, with the troops aboard. Won, the base is
/// ours and the ships keep the battalions that did not go; lost, the survivors are flown back. Which aircraft lift how
/// much, and how far, is in the campaign file ("strikes.airAssault").
/// </summary>
internal static class AirAssault
{
    private const double SamRisk = 0.06, GunRisk = 0.04, FighterRisk = 0.15, MostRisk = 0.6;
    private const double AttackSupport = 0.25, GunshipSupport = 0.25;
    private const double ScoutedHours = 48;

    private sealed class Lift { public Hull Hull; public ShipSpec Spec; public string Type; public int Count; public double Each; }

    private static AirAssaultDef Rules(CampaignState state) => MissileData.For(state?.Definition?.FilePath)?.AirAssault;

    /// <summary>The share of a battalion one aircraft lifts: listed in the campaign file, or the common figure for any other
    /// helicopter with a Transport loadout that is not a submarine hunter (those stay with the ships).</summary>
    private static double Each(CampaignSim sim, AirAssaultDef def, string type)
    {
        if (def.Aircraft.TryGetValue(type, out double each)) return each;
        var spec = def.Other > 0 ? sim.Catalog.Aircraft(type) : null;
        return spec != null && spec.Helicopter && spec.Loadouts.Any(l => l.Name == "Transport")
               && !spec.Loadouts.Any(l => l.Name.StartsWith("ASW", StringComparison.OrdinalIgnoreCase)) ? def.Other : 0;
    }

    private static List<Lift> Lifts(CampaignSim sim, TaskForce tf, AirAssaultDef def)
    {
        var lifts = new List<Lift>();
        foreach (var hull in tf.Ships)
        {
            var spec = sim.Catalog.Ship(hull.UnitIni);
            if (spec == null || !CarrierWings.Tracked(spec, hull)) continue;
            foreach (var g in CarrierWings.Aboard(spec, hull))
                if (g.Count > 0 && Each(sim, def, g.Aircraft) is double each && each > 0)
                    lifts.Add(new Lift { Hull = hull, Spec = spec, Type = g.Aircraft, Count = g.Count, Each = each });
        }
        return lifts;
    }

    private static int Battalions(CampaignSim sim, TaskForce tf, AirAssaultDef def, List<Lift> lifts)
    {
        int perTrip = (int)Math.Floor(lifts.Sum(l => l.Count * l.Each) + 0.25);
        return Math.Min(Math.Min(perTrip * def.Trips, def.Most), sim.Invasions.BattalionsAboard(tf).Count);
    }

    private static AirAssaultOp OpOf(CampaignState state, TaskForce tf) => AddonState.For(state).AirAssaults.FirstOrDefault(o => o.GroupId == tf.Id);

    private static double Distance(CampaignState state, TaskForce tf, BaseDefinition b) =>
        GeoPoint.DistanceNm(tf.AtSea ? tf.Position : state.Position(state.Base(tf.PortId)), state.Position(b));

    /// <summary>The share of the aircraft expected to be shot down.</summary>
    private static double Risk(CampaignSim sim, string side, BaseDefinition b)
    {
        var state = sim.State;
        var stored = sim.Invasions.StoredAt(b);
        double risk = stored.Count(d => d.Kind == DefenderKind.Sam) * SamRisk + stored.Count(d => d.Kind == DefenderKind.AaGun) * GunRisk;
        var at = state.Position(b);
        var place = new HashSet<string>(sim.Invasions.Place(b).Select(x => x.id));
        bool fighters = state.Squadrons.Any(q => q.SideId != side && place.Contains(q.BaseId) && q.Airframes.Any(a => AirSafety.Fighter(sim, a.UnitIni)))
                        || state.Flights.Any(f => f.SideId != side && !f.Returning && GeoPoint.DistanceNm(f.Position, at) <= 80 && AirSafety.Fighter(sim, f.UnitIni));
        if (fighters && !AirSafety.UnderCap(sim, side, at)) risk += FighterRisk;
        return Math.Min(MostRisk, risk);
    }

    private static bool Gunships(CampaignSim sim, TaskForce tf) =>
        tf.Ships.Any(h => sim.Catalog.Ship(h.UnitIni) is ShipSpec s && CarrierWings.Tracked(s, h)
                          && CarrierWings.Aboard(s, h).Any(g => g.Count >= 2 && (g.Aircraft.IndexOf("ah-1", StringComparison.OrdinalIgnoreCase) >= 0
                                                                                || g.Aircraft.IndexOf("ah-64", StringComparison.OrdinalIgnoreCase) >= 0 || AirSafety.Fighter(sim, g.Aircraft))));

    private sealed class Fight
    {
        public List<(Invasions.Battalion Bn, List<string> Units, double Strength)> Force;
        public List<string> Defenders;
        public HashSet<string> Lost;
        public bool Taken;
        public int Rounds;
    }

    private static Fight Settle(CampaignSim sim, TaskForce tf, BaseDefinition b, int battalions, double survivingShare, int seed)
    {
        var fight = new Fight
        {
            Defenders = sim.Invasions.AssaultDefenders(b),
            Force = sim.Invasions.LandingForce(tf).OrderByDescending(f => f.Battalion.Strength).Take(battalions)
                .Select(f => (f.Battalion, f.Units.Take(PortAssault.Fielded(f.Units.Count, survivingShare)).ToList(), f.Battalion.Strength * survivingShare)).ToList()
        };
        var fighters = new List<PortAssault.Fighter>();
        for (int i = 0; i < fight.Force.Count; i++)
            for (int k = 0; k < fight.Force[i].Units.Count; k++)
                fighters.Add(new PortAssault.Fighter { Tag = $"a{i}-{k}", Attacker = true, Rating = PortAssaultTables.GroundRating(fight.Force[i].Units[k]) });
        for (int j = 0; j < fight.Defenders.Count; j++)
            fighters.Add(new PortAssault.Fighter { Tag = $"d{j}", Attacker = false, Rating = PortAssaultTables.GroundRating(fight.Defenders[j]) });
        (fight.Lost, fight.Taken, fight.Rounds) = PortAssault.Ground(fighters, AttackSupport + (Gunships(sim, tf) ? GunshipSupport : 0), 0, seed);
        return fight;
    }

    private static double Chance(CampaignSim sim, TaskForce tf, BaseDefinition b, int battalions, double risk)
    {
        const int n = 80;
        int won = 0;
        for (int i = 0; i < n; i++) if (Settle(sim, tf, b, battalions, 1 - risk, 1000 + i * 37).Taken) won++;
        return won / (double)n;
    }

    /// <summary>The odds as the staff puts them: only for a place whose defences we have seen lately.</summary>
    private static string Odds(CampaignSim sim, TaskForce tf, BaseDefinition b, int battalions, int aircraft)
    {
        var seen = sim.Invasions.Known(tf.SideId, b);
        if (seen == null || !seen.LandSeen || (sim.State.Now - seen.At).TotalHours > ScoutedHours) return "defences not scouted lately";
        double risk = Risk(sim, tf.SideId, b);
        int down = (int)Math.Round(aircraft * risk);
        return $"about {Math.Round(Chance(sim, tf, b, battalions, risk) * 10) * 10:0} % to win, {down} of {aircraft} aircraft likely lost";
    }

    private static string Refused(CampaignSim sim, TaskForce tf, BaseDefinition b, AirAssaultDef def, List<Lift> lifts)
    {
        var state = sim.State;
        if (Career.OutsideText(state, tf) is string outside) return outside;
        if (tf.Convoy != null || !sim.Invasions.Invadable(b, tf.SideId)) return b.name + " is not an enemy port or island airfield.";
        if (lifts.Count == 0) return tf.Name + "'s transport aircraft are all lost or away.";
        if (sim.Invasions.BattalionsAboard(tf).Count == 0) return tf.Name + " carries no battalions now: its landing ships embark them again in a port of ours.";
        if (Battalions(sim, tf, def, lifts) == 0) return tf.Name + " has too few transport aircraft left to lift a battalion.";
        return null;
    }

    private static string Order(CampaignSim sim, TaskForce tf, BaseDefinition b)
    {
        var state = sim.State;
        var def = Rules(state);
        var lifts = Lifts(sim, tf, def);
        if (Refused(sim, tf, b, def, lifts) is string no) return no;
        var addon = AddonState.For(state);
        if (addon.AirAssaults.Any(o => o.GroupId == tf.Id && o.SettleHour > 0)) return tf.Name + "'s aircraft are still out on an air assault.";
        var op = new AirAssaultOp { GroupId = tf.Id, BaseId = b.id, SideId = tf.SideId };
        if (Distance(state, tf, b) > def.RangeNm)
        {
            string refused = sim.Missions.Course(tf, state.Position(b), append: false);
            if (refused != null) return refused;
            if (tf.Route.Count == 0) return tf.Name + " finds no way there by sea.";
            var end = tf.Route[tf.Route.Count - 1].Point;
            op.Lat = end.Lat;
            op.Lon = end.Lon;
            state.Tell(tf.SideId, $"{tf.Name} sails to launch an air assault on {b.name}: its aircraft go in from {def.RangeNm:0} nm.", MessageKind.Landing, MessageLevel.Notice, tf.Position, tf.Id);
        }
        addon.AirAssaults.RemoveAll(o => o.GroupId == tf.Id);
        addon.AirAssaults.Add(op);
        Plugin.Log.LogInfo($"Air assault: {tf.Name} ordered against {b.name}, {Distance(state, tf, b):0} nm away.");
        Advance(sim, addon, op);
        return null;
    }

    private static double Hour(CampaignState state) => (state.Now - new DateTime(2000, 1, 1, 0, 0, 0, state.Now.Kind)).TotalHours;

    internal static void Step(CampaignSim sim, AddonState addon)
    {
        if (addon.AirAssaults.Count == 0) return;
        foreach (var op in addon.AirAssaults.ToList())
        {
            try { Advance(sim, addon, op); }
            catch (Exception ex)
            {
                addon.AirAssaults.Remove(op);
                Plugin.Log.LogError("Air assault dropped: " + ex);
            }
        }
    }

    private static void Advance(CampaignSim sim, AddonState addon, AirAssaultOp op)
    {
        var state = sim.State;
        var def = Rules(state);
        var tf = state.TaskForces.FirstOrDefault(t => t.Id == op.GroupId);
        var b = state.Base(op.BaseId);
        if (def == null || b == null || tf == null)
        {
            addon.AirAssaults.Remove(op);
            if (tf == null && op.SettleHour > 0) state.Tell(op.SideId, $"The air assault on {b?.name} is lost with its ships.", MessageKind.Landing, MessageLevel.Alert);
            return;
        }
        if (op.SettleHour > 0)
        {
            if (!op.Settled && Hour(state) >= op.SettleHour && state.PendingEngagement == null)
            {
                op.Settled = true;
                Land(sim, tf, b, op);
            }
            if (op.Settled && Hour(state) >= op.BackHour)
            {
                addon.AirAssaults.Remove(op);
                foreach (var a in op.Aircraft.Where(a => a.Count > 0))
                    if (tf.Ships.FirstOrDefault(h => h.Id == a.HullId) is Hull hull && sim.Catalog.Ship(hull.UnitIni) is ShipSpec spec)
                    {
                        CarrierWings.GiveBack(spec, hull, a.Type, a.Count);
                        CarrierWings.Tidy(spec, hull);
                    }
            }
            return;
        }

        // On the way: any other order given to the group calls it off.
        if (state.OwnerOf(b.id) == tf.SideId || state.OwnerOf(b.id) == null) { addon.AirAssaults.Remove(op); return; }
        if (Distance(state, tf, b) > def.RangeNm)
        {
            bool same = tf.Mission == null && tf.Route.Count > 0 && GeoPoint.DistanceNm(tf.Route[tf.Route.Count - 1].Point, new GeoPoint(op.Lat, op.Lon)) < 1;
            if (same) return;
            addon.AirAssaults.Remove(op);
            state.Tell(tf.SideId, $"{tf.Name} no longer makes for {b.name}: its air assault is off.", MessageKind.Landing, MessageLevel.Notice, tf.Position, tf.Id);
            return;
        }
        if (state.PendingEngagement != null) return;

        var lifts = Lifts(sim, tf, def);
        if (Refused(sim, tf, b, def, lifts) is string no)
        {
            addon.AirAssaults.Remove(op);
            state.Tell(tf.SideId, $"The air assault on {b.name} is off: {no}", MessageKind.Landing, MessageLevel.Notice, tf.Position, tf.Id);
            return;
        }
        op.Battalions = Battalions(sim, tf, def, lifts);
        int all = lifts.Sum(l => l.Count);
        string odds = Odds(sim, tf, b, op.Battalions, all);
        double leg = Distance(state, tf, b) / def.Knots;
        op.SettleHour = Hour(state) + leg * (2 * def.Trips - 1) + (def.Trips - 1);
        op.BackHour = op.SettleHour + leg;
        foreach (var l in lifts)
            if (CarrierWings.Take(l.Spec, l.Hull, l.Type, l.Count)) op.Aircraft.Add(new AirAssaultLift { HullId = l.Hull.Id, Type = l.Type, Count = l.Count });
        if (tf.AtSea) tf.Route.Clear();
        string what = string.Join(", ", op.Aircraft.GroupBy(a => a.Type).Select(g => $"{g.Sum(a => a.Count)} {sim.Catalog.DisplayName(g.Key)}"));
        state.Tell(tf.SideId, $"{tf.Name} launches its air assault on {b.name}: {op.Battalions} battalion{(op.Battalions == 1 ? "" : "s")} in {what} ({odds}). The fight is decided in {op.SettleHour - Hour(state):0.0} h.",
            MessageKind.Landing, MessageLevel.Notice, tf.Position, tf.Id);
        Plugin.Log.LogInfo($"Air assault: {tf.Name} launches against {b.name}, {op.Battalions} battalions, {what}, {odds}.");
    }

    private static void Land(CampaignSim sim, TaskForce tf, BaseDefinition b, AirAssaultOp op)
    {
        var state = sim.State;
        var inv = sim.Invasions;
        if (!inv.Invadable(b, tf.SideId))
        {
            state.Tell(tf.SideId, $"The air assault on {b.name} turns back: it is no longer the enemy's.", MessageKind.Landing, MessageLevel.Notice, state.Position(b), tf.Id);
            return;
        }
        int seed = b.id.Aggregate(17, (h, c) => h * 31 + c) ^ (int)(state.Now.Ticks / TimeSpan.TicksPerMinute);
        var rng = new Random(seed);
        double risk = Risk(sim, tf.SideId, b);
        int sent = op.Aircraft.Sum(a => a.Count), down = 0;
        foreach (var a in op.Aircraft)
        {
            int lost = Enumerable.Range(0, a.Count).Count(_ => rng.NextDouble() < risk);
            if (lost == 0) continue;
            a.Count -= lost;
            down += lost;
            CampaignLogs.AircraftLost(state, sim.Catalog, new Flight { SideId = tf.SideId, UnitIni = a.Type, CarrierHullId = a.HullId, Position = state.Position(b), Name = tf.Name + " air assault", Nation = tf.Nation },
                lost, "air assault on " + b.name);
        }
        string downText = down == 0 ? "no aircraft lost" : $"{down} of {sent} aircraft shot down";
        double share = sent == 0 ? 0 : (sent - down) / (double)sent;

        var aboard = inv.BattalionsAboard(tf);
        var fight = share > 0 ? Settle(sim, tf, b, op.Battalions, share, seed + 1) : null;
        if (fight == null || fight.Force.Count == 0)
        {
            state.Tell(tf.SideId, $"The air assault on {b.name} never got there: {downText}.", MessageKind.Landing, MessageLevel.Alert, state.Position(b), tf.Id).Stops(FastForwardStop.LandingBeaten);
            return;
        }
        var after = new Dictionary<(int, int), double>();
        for (int i = 0; i < fight.Force.Count; i++)
        {
            var f = fight.Force[i];
            after[(f.Bn.ShipId, f.Bn.Index)] = PortAssault.StrengthAfter(f.Strength, f.Units.Select((u, k) => (u, !fight.Lost.Contains($"a{i}-{k}"))));
        }
        var survivors = after.Values.Where(s => s > 0).ToList();
        bool taken = fight.Taken && survivors.Count > 0;
        int beaten = fight.Lost.Count(t => t[0] == 'd');

        // What the ships hold afterwards: the battalions that stayed, and after a defeat what is left of the others.
        var byShip = new Dictionary<int, List<double>>();
        foreach (var bn in aboard)
        {
            if (!byShip.TryGetValue(bn.ShipId, out var list)) byShip[bn.ShipId] = list = new List<double>();
            if (!after.TryGetValue((bn.ShipId, bn.Index), out double s)) list.Add(bn.Strength);
            else if (!taken && s > 0) list.Add(s);
        }

        if (!taken)
        {
            inv.SetWorn(tf, byShip);
            // Batteries and SAM sites destroyed are gone, as in a battle; the garrison's vehicles are down 48 h.
            state.Defenders.TryGetValue(inv.PlaceKey(b), out var stored);
            for (int j = 0; j < fight.Defenders.Count; j++)
                if (!fight.Lost.Contains($"d{j}")) continue;
                else if (stored?.FirstOrDefault(d => d.UnitIni == fight.Defenders[j]) is BaseDefender site) { stored.Remove(site); state.DefendersVersion++; }
                else state.LandUnitsLost.Add(new LandUnitLoss { BaseId = b.id, UnitIni = fight.Defenders[j], Until = state.Now.AddHours(48) });
            state.Tell(tf.SideId, $"The air assault on {b.name} is beaten off: {beaten} of its {fight.Defenders.Count} defenders destroyed (its garrison makes up vehicles in 48 h, batteries and SAM sites are gone), {downText}. " +
                (survivors.Count == 0 ? "None of the battalions that went in come back." : $"What is left of {survivors.Count} battalion{(survivors.Count == 1 ? "" : "s")} is flown back."),
                MessageKind.Landing, MessageLevel.Alert, state.Position(b), tf.Id).Stops(FastForwardStop.LandingBeaten);
        }
        else
        {
            var empty = new HashSet<int>(state.Fronts.EmptyShips.Select(e => e.ShipId));
            var busy = new HashSet<int>(state.Consolidating.Select(c => c.ShipId));
            var ours = new HashSet<int>(tf.Ships.Select(h => h.Id));
            inv.Take(b, tf, survivors, $"{b.name} is taken by air assault: every defender destroyed, {downText}. {survivors.Count} battalion{(survivors.Count == 1 ? "" : "s")} of {tf.Name}'s hold it.");
            // The core takes the whole landing force ashore; here only those flown in are.
            state.Fronts.EmptyShips.RemoveAll(e => ours.Contains(e.ShipId) && !empty.Contains(e.ShipId));
            state.Consolidating.RemoveAll(c => ours.Contains(c.ShipId) && !busy.Contains(c.ShipId));
            string all = tf.Name + "'s battalions are ashore";
            state.Messages.RemoveAll(m => m.At == state.Now && m.Text != null && m.Text.StartsWith(all, StringComparison.Ordinal));
            inv.SetWorn(tf, byShip);
        }
        Plugin.Log.LogInfo($"Air assault on {b.name}: {(taken ? "taken" : "beaten off")}, {op.Battalions} battalions sent, {survivors.Count} left, {beaten}/{fight.Defenders.Count} defenders destroyed, {downText}, risk {risk:0.00}, {fight.Rounds} rounds.");
    }

    private static string CallOff(CampaignSim sim, TaskForce tf)
    {
        var op = OpOf(sim.State, tf);
        if (op == null) return null;
        if (op.SettleHour > 0) return "Its aircraft are already on their way.";
        AddonState.For(sim.State).AirAssaults.Remove(op);
        if (tf.AtSea) tf.Route.Clear();
        return null;
    }

    private static OrderEntry Entry(CampaignSim sim, TaskForce tf, BaseDefinition b)
    {
        var def = Rules(sim.State);
        if (def == null || !tf.Ships.Any(h => sim.Catalog.Ship(h.UnitIni) is ShipSpec s && CarrierWings.Tracked(s, h) && CarrierWings.Full(s, h).Any(g => Each(sim, def, g.Aircraft) > 0))) return null;
        var op = OpOf(sim.State, tf);
        if (op != null)
            return new OrderEntry
            {
                By = tf, Key = "p27airassault", Checked = true, Enabled = op.SettleHour <= 0,
                Header = op.BaseId == b.id ? $"Air assault {b.name} (under way)" : $"Air assault {sim.State.Base(op.BaseId)?.name} (under way)",
                Tip = op.SettleHour > 0 ? "Its aircraft are out." : "Sailing to launch it. Click to call it off.",
                Order = () => CallOff(sim, tf)
            };
        var lifts = Lifts(sim, tf, def);
        string no = Refused(sim, tf, b, def, lifts);
        int n = no == null ? Battalions(sim, tf, def, lifts) : 0;
        double nm = Distance(sim.State, tf, b);
        return new OrderEntry
        {
            By = tf, Key = "p27airassault", Enabled = no == null,
            Header = no != null ? $"Air assault {b.name}" : $"Air assault {b.name} ({n} battalion{(n == 1 ? "" : "s")}: {Odds(sim, tf, b, n, lifts.Sum(l => l.Count))})",
            Tip = no ?? $"Everything in one order: {(nm > def.RangeNm ? $"the group sails to {def.RangeNm:0} nm from it ({nm:N0} nm now), then " : "")}its MV-22s and transport helicopters fly the troops in, fight for {b.name} and come back. " +
                  "The ships stay out of reach of its shore defences. SAM sites and enemy fighters cost aircraft: strike the place first, and keep a CAP over it.",
            Order = () => Order(sim, tf, b)
        };
    }

    private static (TaskForce Group, BaseDefinition Base)? _menu;

    [HarmonyPatch(typeof(OrdersMenu), "OpenOn", typeof(CampaignSim), typeof(TaskForce), typeof(BaseDefinition), typeof(GeoPoint), typeof(Noesis.FrameworkElement))]
    internal static class MenuPatch
    {
        static void Prefix(TaskForce taskForce, BaseDefinition port) => _menu = (taskForce, port);
        static void Finalizer() => _menu = null;
    }

    [HarmonyPatch(typeof(OrdersMenu), "ShowMenu")]
    internal static class EntryPatch
    {
        static void Prefix(CampaignSim sim, List<OrderEntry> entries)
        {
            if (_menu == null || !Settings.AirAssault.Value || entries == null) return;
            try
            {
                var entry = Entry(sim, _menu.Value.Group, _menu.Value.Base);
                if (entry != null) entries.Add(entry);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Air assault menu: " + ex); }
        }
    }
}
