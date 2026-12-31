using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Pacific2027.Intent;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// Standing air patrols for an airfield: fighter CAP over the base, an ASW patrol and a maritime search over a sea area.
/// Each is set up as one of the core's relieved patrols (a fresh flight relieves the one on station before it turns for
/// home), from the squadrons at the base, with loadouts picked by role. Every half hour the commander refills any station
/// that has lapsed (no aircraft ready, base was closed...). While it stands, the base's own automatic CAP and ASW searches
/// stand aside. When the intent ends, its stations are stood down; the flights on station finish their sortie.
/// </summary>
internal static class StandingAir
{
    private sealed class Task
    {
        public string Key, Name;
        public MissionKind Kind;
        public AirRole Role;
    }

    private static readonly Task[] Tasks =
    {
        new Task { Key = "cap", Name = "fighter CAP", Kind = MissionKind.Cap, Role = AirRole.AirSuperiority },
        new Task { Key = "asw", Name = "ASW patrol", Kind = MissionKind.Search, Role = AirRole.Asw },
        new Task { Key = "search", Name = "maritime search", Kind = MissionKind.Search, Role = AirRole.Recon },
        new Task { Key = "aew", Name = "AEW orbit", Kind = MissionKind.Search, Role = AirRole.Recon },
    };

    private static readonly Dictionary<string, (bool Fighter, bool Asw, bool Mpa, bool Aew)> Kinds = new Dictionary<string, (bool, bool, bool, bool)>();

    /// <summary>What an aircraft type can do on a standing station: fighter CAP, ASW, maritime patrol, airborne early warning.</summary>
    internal static (bool Fighter, bool Asw, bool Mpa, bool Aew) KindOf(CampaignSim sim, string unit)
    {
        if (string.IsNullOrEmpty(unit)) return default;
        if (Kinds.TryGetValue(unit, out var k)) return k;
        try
        {
            var spec = sim.Catalog.Aircraft(unit);
            if (spec != null)
            {
                var lo = spec.LoadoutsIn(sim.State.Now.Year);
                bool aew = spec.HasRole("AEW") || spec.HasRole("AWACS") || spec.HasRole("AEW&C");
                bool mpa = spec.HasRole("MPA");
                bool fighter = !spec.Large && !mpa && !aew && AirRoles.Pick(lo, AirRole.AirSuperiority, sim.Catalog) != null;
                bool asw = !aew && AirRoles.Pick(lo, AirRole.Asw, sim.Catalog) != null;
                k = (fighter, asw, mpa, aew);
            }
        }
        catch { }
        Kinds[unit] = k;
        return k;
    }

    private static bool Fits(CampaignSim sim, Task t, string unit)
    {
        var k = KindOf(sim, unit);
        return t.Key switch { "cap" => k.Fighter, "asw" => k.Asw, "aew" => k.Aew, _ => !k.Aew && (k.Mpa || !k.Fighter) };
    }

    /// <summary>How many to keep on a station: half of what the base has of that kind (8 F-15s: 4 on CAP; 4 P-8s: 2 on ASW), and never more than one flight of four on CAP.</summary>
    private static int Share(CampaignSim sim, BaseDefinition b, string side, Task t)
    {
        int have = sim.State.Squadrons.Where(q => q.BaseId == b.id && q.SideId == side && q.AirliftOf == null)
            .Sum(q => q.Airframes.Count(a => Fits(sim, t, a.UnitIni)));
        // Patrol aircraft (P-8s, P-3s, AEW) and ASW patrols each fly alone: one aircraft per station.
        if (t.Key == "aew" || t.Key == "search" || t.Key == "asw") return 1;
        int half = have / 2;
        return t.Key == "cap" ? Math.Min(MaxCapFighters, Math.Max(2, half)) : Math.Max(1, half);
    }

    /// <summary>A CAP station is one flight: no more than four fighters.</summary>
    internal const int MaxCapFighters = 4;

    internal const int DefaultRangeNm = 150;

    private static IEnumerable<Task> Wanted(CommanderIntent i)
    {
        var kinds = (i.PatrolKinds ?? "").Split(',').Select(k => k.Trim()).Where(k => k.Length > 0).ToList();
        // Only what was asked for: a CAP order brings no AEW or ASW along.
        // Patrol aircraft fly only under a CAP: a patrol order brings its own fighters.
        if (Settings.PatrolsUnderCap.Value && kinds.Any(k => k != "cap") && !kinds.Contains("cap")) kinds.Insert(0, "cap");
        return kinds.Count == 0 ? Tasks : Tasks.Where(t => kinds.Contains(t.Key));
    }

    internal static string KindsText(CommanderIntent i)
    {
        var w = Wanted(i).Select(t => t.Key == "cap" ? "CAP" : t.Key == "asw" ? "ASW" : t.Key == "aew" ? "AEW" : "search").ToList();
        return w.Count == 1 ? w[0] : string.Join(", ", w.Take(w.Count - 1)) + " and " + w.Last();
    }

    /// <summary>Whether a base lies on the coast: open sea within about 25 nm.</summary>
    internal static bool Coastal(CampaignSim sim, BaseDefinition b)
    {
        if (!string.IsNullOrEmpty(b.port)) return true;
        try
        {
            var nav = sim.Orders?.Nav;
            if (nav == null) return true;
            var at = sim.State.Position(b);
            for (int bearing = 0; bearing < 360; bearing += 30)
                foreach (var nm in new[] { 8.0, 16.0, 25.0 })
                    if (nav.IsSeaAt(GeoPoint.Offset(at, bearing, nm))) return true;
            return false;
        }
        catch { return true; }
    }

    internal static string RangeText(CommanderIntent i) => (i.RangeNm > 0 ? $" out to {Range(i)} nm" : "") + (i.AswRangeNm > 0 ? $", ASW within {i.AswRangeNm} nm" : "")
        + (i.AswCoastalOnly && Wanted(i).Any(t => t.Key == "asw") ? ", ASW from coastal bases" : "") + (i.InsideCover && Wanted(i).Any(t => t.Key == "asw" || t.Key == "search") ? ", inside fighter cover" : "")
        + (Areas.ById(i.ScopeAreaId) is Areas.Area sa ? $", in {sa.Name}" : "");

    internal const int CoverNm = 80;
    private static int Range(CommanderIntent i)
    {
        int r = (int)Math.Round((i.RangeNm > 0 ? Math.Max(40, Math.Min(600, i.RangeNm)) : DefaultRangeNm) * CommanderEffects.PatrolRangeFactor());
        return i.InsideCover ? Math.Min(r, CoverNm) : r;
    }

    internal static IEnumerable<string> Plan(CommanderIntent i)
    {
        int pairs = i.LossTolerance == "High" ? 2 : 1;
        var w = Wanted(i).Select(t => t.Key).ToList();
        string from = i.Aim == "AirPatrolsAll" ? "every air base and carrier under my command" + (Areas.ById(i.ScopeAreaId) is Areas.Area sc ? $" in or near {sc.Name}" : "") : i.ObjectiveKind == "group" ? $"the carrier(s) of {i.ObjectiveName}" : i.ObjectiveName;
        int step = 1;
        yield return $"{step++}. Each base keeps half of what it has of each kind on station (8 F-15s: 4 on CAP; 4 P-8s: 2 on ASW), never more than four fighters on a CAP; only what a base can fly." + (w.Contains("aew") ? " An AEW aircraft, where there is one, orbits over the base." : "");
        if (w.Contains("cap")) yield return i.ObjectiveKind == "group" ? $"{step++}. Fighter CAP over the group from {from}: {pairs} pair(s), relieved on station and kept over the group as it moves."
                                       : $"{step++}. Fighter CAP over {from}: {pairs} pair(s) each, relieved on station.";
        var sea = w.Where(k => k == "asw" || k == "search").Select(k => k == "asw" ? "an ASW patrol" : "a maritime search").ToList();
        if (sea.Count > 0)
            yield return $"{step++}. {char.ToUpper(string.Join(" and ", sea)[0]) + string.Join(" and ", sea).Substring(1)} from {from} "
                         + (Areas.ById(i.AreaId) is Areas.Area a ? $"over {a.Name}" : $"covering out to {Range(i)} nm toward the threat") + ", relieved on station.";
        if (i.InsideCover && sea.Count > 0) yield return $"{step++}. Searches and patrols stay within {CoverNm} nm of a base or deck flying CAP: nothing goes beyond the fighters' cover.";
        if (Settings.PatrolsUnderCap.Value && sea.Count > 0) yield return $"{step++}. Patrol aircraft go up only once a CAP is over their area (within {AirSafety.CoverFromCapNm:0} nm); a base's CAP stands {CapOutNm} nm out toward the search so it covers both.";
        yield return $"{step}. Every half hour any lapsed station is refilled from the squadrons there; those bases' own automatic CAP and searches stand aside.";
    }

    /// <summary>Whether an aircraft is the type the order asked for ("p-8" matches usn_p-8a, raaf_p8...).</summary>
    internal static bool Prefers(CommanderIntent i, string unitIni)
    {
        if (string.IsNullOrEmpty(i?.PreferAircraft) || string.IsNullOrEmpty(unitIni)) return false;
        string u = unitIni.ToLowerInvariant().Replace("/", ""), want = i.PreferAircraft.ToLowerInvariant();
        return u.Contains(want) || u.Contains(want.Replace("-", "")) || u.Contains(want.Replace("-", "_"));
    }

    /// <summary>Alert orders: keep aircraft at the base armed and held (the core's alert lines), topped up hourly.</summary>
    internal static void PassAlert(CampaignSim sim, CommanderIntent i)
    {
        var state = sim.State;
        var b = state.Base(i.ObjectiveId);
        if (b == null || state.OwnerOf(b.id) != i.SideId) return;
        var mine = new HashSet<int>(i.Tally.Keys.Where(k => k.StartsWith("line:")).Select(k => int.Parse(k.Substring(5))));
        if (state.AlertLines.Any(l => mine.Contains(l.Id))) { i.Tally["armed"] = state.AlertLines.Where(l => mine.Contains(l.Id)).Sum(l => sim.Alerts.Armed(l)); return; }
        var role = i.PatrolKinds == "aa" ? AirRole.AirSuperiority : AirRole.AntiShip;
        int want = Math.Max(2, i.AlertCount);
        foreach (var sq in state.Squadrons.Where(q => q.BaseId == b.id && q.SideId == i.SideId && q.AirliftOf == null)
                     .OrderByDescending(q => Prefers(i, q.Airframes.FirstOrDefault()?.UnitIni)).ThenByDescending(q => q.Airframes.Count))
        {
            string unit = sq.Airframes.FirstOrDefault()?.UnitIni;
            if (unit == null) continue;
            AircraftSpec spec;
            try { spec = sim.Catalog.Aircraft(unit); } catch { continue; }
            if (spec == null) continue;
            var loadouts = spec.LoadoutsIn(state.Now.Year);
            LoadoutSpec pick = null;
            try { pick = AirRoles.Pick(loadouts, role, sim.Catalog); } catch { }
            if (pick == null) continue;
            var line = sim.Alerts.Add(b.id, unit, pick.Name, want, out var refused);
            if (line == null) { i.Log.Add($"{sim.Catalog.DisplayName(unit)}: {refused}"); continue; }
            i.Tally["line:" + line.Id] = 1;
            i.Log.Add($"{line.Count} × {sim.Catalog.DisplayName(unit)} kept armed ({pick.Name}) at {b.name}.");
            return;
        }
        if (!i.Tally.ContainsKey("told:alert")) { i.Tally["told:alert"] = 1; i.Log.Add($"No aircraft at {b.name} can carry {(role == AirRole.AntiShip ? "anti-ship" : "air-to-air")} loads."); }
    }

    internal static void StandDownAlert(CampaignSim sim, CommanderIntent i)
    {
        var mine = new HashSet<int>(i.Tally.Keys.Where(k => k.StartsWith("line:")).Select(k => int.Parse(k.Substring(5))));
        foreach (var l in sim.State.AlertLines.Where(l => mine.Contains(l.Id)).ToList()) sim.Alerts.Remove(l);
    }

    // ---------------- carrier groups ----------------

    /// <summary>The flying carriers (decks with a wing) in a task force.</summary>
    /// <summary>The ships in a task force that fly aircraft off their deck: carriers and amphibious ships with an air wing (the core's own Air Ops list).</summary>
    internal static System.Collections.Generic.IEnumerable<Hull> Carriers(TaskForce tf)
    {
        if (tf == null) return Enumerable.Empty<Hull>();
        try { var decks = CampaignSession.Sim?.Deck?.Carriers(tf); if (decks != null) return decks; } catch { }
        return tf.Ships.Where(h => h.Wing != null);
    }

    private static bool CoveredDeck(CampaignState state, Hull hull, Task t, GeoPoint over, double driftNm, CampaignSim sim)
    {
        bool covered = false;
        foreach (var s in state.ReliefStations.Where(s => s.CarrierHullId == hull.Id && s.Mission != null && Matches(t, s.Mission.Kind, s.LoadoutName)).ToList())
        {
            // A station left behind by the moving group is stood down, to be refilled over the group.
            if (t.Key == "cap" && GeoPoint.DistanceNm(s.Mission.Point, over) > driftNm) { try { sim.Reliefs.Stop(s); } catch { } continue; }
            covered = true;
        }
        return covered || state.PendingFlights.Any(p => p.OrderRelieved && p.Order != null && p.CarrierHullId == hull.Id && Matches(t, p.Order.Kind, p.LoadoutName));
    }

    private static string LaunchDeck(CampaignSim sim, CommanderIntent i, TaskForce tf, Hull hull, Task t)
    {
        var state = sim.State;
        var deck = sim.Deck;
        if (deck == null) return "no deck operations";
        string shut = deck.LaunchRefused(hull);
        if (shut != null) return shut;
        int want = t.Key == "cap" ? (i.LossTolerance == "High" ? 4 : 2) : 1;
        var deckSpec = sim.Catalog.Ship(hull.UnitIni);
        foreach (var type in deck.Wing(hull).Where(w => w.Flies && w.Launchable >= want).OrderByDescending(w => Prefers(i, w.Type)))
        {
            AircraftSpec spec;
            try { spec = sim.Catalog.Aircraft(type.Type); } catch { continue; }
            if (spec == null || Tankers.IsTanker(state.Definition, type.Type)) continue;
            bool mpa = spec.HasRole("MPA");
            var loadouts = CarrierAir.Loadouts(sim.Catalog, type.Type, deckSpec, state.Now.Year)
                .Where(l => CarrierAir.StoresMissing(sim.Catalog, deckSpec, hull, l).Count == 0).ToList();
            LoadoutSpec pick = null;
            try { pick = AirRoles.Pick(loadouts, t.Role, sim.Catalog); } catch { }
            if (pick == null && t.Key == "search" && (mpa || RoleOf(type.Type) == AirRole.Recon)) pick = loadouts.FirstOrDefault(l => RoleOf(l.Name) != AirRole.Asw);
            if (pick == null) continue;
            if (t.Key == "search" && RoleOf(pick.Name) == AirRole.AirSuperiority) continue; // fighters don't fly the sea search
            string callsign = Callsigns.Available(state, i.SideId, 1).FirstOrDefault();
            var pending = deck.Prepare(hull, type.Type, pick.Name, want, callsign, false, out var refused);
            if (pending == null) continue;
            var standIn = sim.Missions.StandIn(pending);
            int range = t.Key == "asw" && i.AswRangeNm > 0 ? Math.Max(20, i.AswRangeNm) : Range(i);
            var pos = tf.Position;
            if (t.Key != "cap" && AirSafety.NeedsCap(sim, i.SideId, type.Type))
            {
                var at = Approach(state, pos, i.SideId, range / 2.0);
                if (!AirSafety.UnderCap(sim, i.SideId, at)) { sim.Air.Cancel(pending); return $"waiting for a CAP over the search area ({hull.Name})"; }
            }
            string err = t.Key == "cap" ? sim.Missions.Cap(standIn, pos, relieved: true)
                : sim.Missions.Search(standIn, Approach(state, pos, i.SideId, range / 2.0), Math.Max(30, range / 2.0), relieved: true);
            if (err != null) { sim.Air.Cancel(pending); return err; }
            if (!i.Tally.ContainsKey("cs:" + callsign)) i.Tally["cs:" + callsign] = 1;
            return null;
        }
        return t.Key == "cap" ? $"no {want} fighters ready on {hull.Name} (only decks with fighters or F-35Bs fly CAP)" : t.Key == "asw" ? $"no ASW helicopters or aircraft ready on {hull.Name}" : $"no search aircraft ready on {hull.Name}";
    }

    /// <summary>Standing patrols over a carrier group: CAP over the group, ASW and search out toward the threat.</summary>
    internal static void PassGroup(CampaignSim sim, CommanderIntent i, TaskForce tf, double now, string prefix)
    {
        if (tf == null || !tf.AtSea) return;
        var state = sim.State;
        foreach (var hull in Carriers(tf).ToList())
            foreach (var task in Wanted(i))
            {
                if (CoveredDeck(state, hull, task, tf.Position, 40, sim)) continue;
                string key = prefix + hull.Id + ":try:" + task.Key;
                if (i.Tally.TryGetValue(key, out var last) && now - last < 1) continue;
                i.Tally[key] = (int)now;
                string result = LaunchDeck(sim, i, tf, hull, task);
                if (result == null) { StaffIntents.Count(i, task.Key); i.Log.Add($"{task.Name} up from {hull.Name}."); }
                else if (!i.Tally.ContainsKey(prefix + hull.Id + ":told:" + task.Key)) { i.Tally[prefix + hull.Id + ":told:" + task.Key] = 1; i.Log.Add($"{task.Name}: {result}"); }
            }
    }

    internal static bool ActiveOnDeck(CampaignState state, Hull hull) =>
        hull != null && AddonState.TryGet(state, out var addon) && addon.Intents.Any(x => x.Status == "Active"
            && (x.Aim == "AirPatrols" && x.ObjectiveKind == "group" && state.TaskForces.FirstOrDefault(t => t.Id.ToString() == x.ObjectiveId) is TaskForce g && g.Ships.Contains(hull)
                || x.Aim == "AirPatrolsAll" && state.Command.Node(x.NodeId) is CommandNode n && Groups(state, n, x.SideId).Any(g2 => g2.Ships.Contains(hull) && InScope(x, g2.Position))));

    /// <summary>Our carrier groups at sea under <paramref name="node"/> (every one, for the theatre).</summary>
    internal static System.Collections.Generic.IEnumerable<TaskForce> Groups(CampaignState state, CommandNode node, string side)
    {
        var tree = state.Command;
        foreach (var tf in state.TaskForces.Where(t => t.SideId == side && t.AtSea && Carriers(t).Any() && Coop.Theaters.Foreign(state, t) == null))
        {
            if (node.Level != CommandLevel.Theatre)
            {
                var tn = tree.Nodes.FirstOrDefault(n => n.MoverId == tf.Id);
                if (tn == null || !IntentPatches.Commands(tree, node, tn)) continue;
            }
            yield return tf;
        }
    }

    internal static void Pass(CampaignSim sim, CommanderIntent i, double now)
    {
        var state = sim.State;
        if (i.ObjectiveKind == "group") { PassGroup(sim, i, state.TaskForces.FirstOrDefault(t => t.Id.ToString() == i.ObjectiveId), now, ""); return; }
        var b = state.Base(i.ObjectiveId);
        if (b == null || state.OwnerOf(b.id) != i.SideId) return;
        PassBase(sim, i, b, now, "");
    }

    /// <summary>The air bases of ours under <paramref name="node"/> (every one, for the theatre) that have squadrons.</summary>
    internal static IEnumerable<BaseDefinition> Fields(CampaignState state, CommandNode node, string side)
    {
        var tree = state.Command;
        foreach (var b in state.Definition.bases.Where(b => b.kind == BaseKind.AirBase && state.OwnerOf(b.id) == side && Coop.Theaters.ForeignBase(state, b.id) == null))
        {
            if (!state.Squadrons.Any(q => q.BaseId == b.id && q.SideId == side)) continue;
            if (node.Level != CommandLevel.Theatre)
            {
                var bn = tree.NodeOfBase(b.id);
                if (bn == null || !IntentPatches.Commands(tree, node, bn)) continue;
            }
            yield return b;
        }
    }

    /// <summary>Whether an order for an area (or everywhere) reaches this point.</summary>
    internal static bool InScope(CommanderIntent i, GeoPoint at) => !(Areas.ById(i.ScopeAreaId) is Areas.Area scope) || Areas.Near(scope, at);

    /// <summary>Theatre-wide (or command-wide) standing patrols: every air base under the commander keeps its stations.</summary>
    internal static void PassAll(CampaignSim sim, CommanderIntent i, double now)
    {
        var state = sim.State;
        var node = state.Command.Node(i.NodeId);
        if (node == null) return;
        var addon = Pacific2027.State.AddonState.For(state);
        // A base or group with a more specific standing-air order (its own, or a lower commander's) flies that one instead.
        foreach (var b in Fields(state, node, i.SideId).Where(b => InScope(i, state.Position(b))).ToList())
            if (!Chain.BaseTakenBy(state, addon, i, b.id)) PassBase(sim, i, b, now, b.id + ":");
        foreach (var g in Groups(state, node, i.SideId).Where(g => InScope(i, g.Position)).ToList())
            if (!Chain.GroupTakenBy(state, addon, i, g)) PassGroup(sim, i, g, now, "tf" + g.Id + ":");
    }

    private static void PassBase(CampaignSim sim, CommanderIntent i, BaseDefinition b, double now, string prefix)
    {
        var state = sim.State;
        foreach (var task in Wanted(i))
        {
            if (task.Key == "asw" && i.AswCoastalOnly && !Coastal(sim, b)) continue;
            // Only what the base can fly: no ASW aircraft, no ASW station (and no complaint).
            if (task.Key != "cap" && !state.Squadrons.Any(q => q.BaseId == b.id && q.SideId == i.SideId && q.Airframes.Any(a => Fits(sim, task, a.UnitIni)))) continue;
            if (Covered(state, b.id, task)) continue;
            string key = prefix + "try:" + task.Key;
            if (i.Tally.TryGetValue(key, out var last) && now - last < 1) continue; // at most one attempt an hour per station
            i.Tally[key] = (int)now;
            string result = Launch(sim, i, b, task);
            if (result == null) { StaffIntents.Count(i, task.Key); i.Log.Add($"{task.Name} set up from {b.name}."); }
            else if (!i.Tally.ContainsKey(prefix + "told:" + task.Key)) { i.Tally[prefix + "told:" + task.Key] = 1; if (prefix.Length == 0) i.Log.Add($"{task.Name}: {result}"); }
        }
    }

    private static AirRole RoleOf(string loadout) { try { return AirRoles.Of(loadout ?? ""); } catch { return AirRole.Other; } }

    private static bool Matches(Task t, MissionKind kind, string loadout)
    {
        if (kind != t.Kind) return false;
        var role = RoleOf(loadout);
        return t.Role == AirRole.Recon ? role != AirRole.Asw : role == t.Role;
    }

    private static bool Covered(CampaignState state, string baseId, Task t)
    {
        var sim = CampaignSession.Sim;
        bool Same(MissionKind kind, string loadout, string unit) =>
            t.Key == "aew" ? kind == MissionKind.Search && sim != null && KindOf(sim, unit).Aew
            : Matches(t, kind, loadout) && !(sim != null && KindOf(sim, unit).Aew);
        return state.ReliefStations.Any(s => s.BaseId == baseId && s.Mission != null && Same(s.Mission.Kind, s.LoadoutName, s.UnitIni))
            || state.PendingFlights.Any(p => p.OrderRelieved && p.Order != null && Same(p.Order.Kind, p.LoadoutName, p.UnitIni)
                                             && state.Squadrons.Any(q => q.Id == p.SquadronId && q.BaseId == baseId));
    }

    private static string Launch(CampaignSim sim, CommanderIntent i, BaseDefinition b, Task t)
    {
        var state = sim.State;
        int want = Share(sim, b, i.SideId, t);
        foreach (var sq in state.Squadrons.Where(q => q.BaseId == b.id && q.SideId == i.SideId && q.AirliftOf == null)
                     .OrderByDescending(q => Prefers(i, q.Airframes.FirstOrDefault()?.UnitIni))
                     .ThenByDescending(q => t.Key == "search" && KindOf(sim, q.Airframes.FirstOrDefault()?.UnitIni).Mpa))
        {
            var ready = sq.Airframes.Where(a => a.Status == AirframeStatus.Ready).ToList();
            if (ready.Count == 0 || !Fits(sim, t, ready[0].UnitIni)) continue;
            int take = Math.Min(want, ready.Count);
            if (t.Key == "cap" && take < 2) continue;
            string unit = ready[0].UnitIni;
            AircraftSpec spec;
            try { spec = sim.Catalog.Aircraft(unit); } catch { continue; }
            if (spec == null) continue;
            bool mpa = spec.HasRole("MPA");
            if (t.Key == "cap" && (spec.Large || mpa)) continue;
            var loadouts = spec.LoadoutsIn(state.Now.Year);
            LoadoutSpec pick = null;
            try { pick = AirRoles.Pick(loadouts, t.Role, sim.Catalog); } catch { }
            if (pick == null && (t.Key == "search" && mpa || t.Key == "aew")) pick = loadouts.FirstOrDefault(l => RoleOf(l.Name) != AirRole.Asw) ?? loadouts.FirstOrDefault();
            if (pick == null) continue;

            bool strict = AirSafety.Strict(sim, i.SideId);
            if (t.Key != "cap" && AirSafety.NeedsCap(sim, i.SideId, unit) && !AirSafety.UnderCap(sim, i.SideId, SeaPoint(sim, i, b, t)))
                return $"waiting for a CAP over the {(t.Key == "aew" ? "base" : "search area")} at {b.name}";
            string callsign = Callsigns.Available(state, i.SideId, 1).FirstOrDefault();
            var pending = sim.Air.Prepare(sq, unit, pick.Name, take, callsign, false, out var refused);
            if (pending == null) continue;
            var standIn = sim.Missions.StandIn(pending);
            string err;
            var pos = state.Position(b);
            if (t.Key == "cap") err = sim.Missions.Cap(standIn, strict ? CapPoint(sim, i, b) : pos, relieved: true);
            else if (t.Key == "aew") err = sim.Missions.Search(standIn, pos, 20, relieved: true); // orbits over the base, under the CAP
            else
            {
                var area = Areas.ById(i.AreaId);
                int range = t.Key == "asw" && i.AswRangeNm > 0 ? Math.Max(20, i.AswRangeNm) : Range(i);
                if (area != null && area.Sea) err = sim.Missions.Search(standIn, area.Centre, 60, relieved: true, area: area.Polygon);
                else err = sim.Missions.Search(standIn, Approach(state, b, i.SideId, range / 2.0), Math.Max(30, range / 2.0), relieved: true);
            }
            if (err != null) { sim.Air.Cancel(pending); return err; }
            if (!i.Tally.ContainsKey("cs:" + callsign)) i.Tally["cs:" + callsign] = 1;
            return null;
        }
        return t.Key == "cap" ? $"no fighters ready at {b.name}" : t.Key == "asw" ? $"no ASW aircraft at {b.name}" : t.Key == "aew" ? $"no AEW aircraft at {b.name}" : $"no patrol aircraft ready at {b.name}";
    }

    /// <summary>How far out a base's CAP stands toward its patrols' search while patrols fly only under a CAP.</summary>
    internal const int CapOutNm = 60;

    /// <summary>Where a base's patrol of this kind works: its sea area, a point out toward the threat, or (AEW) the base.</summary>
    private static GeoPoint SeaPoint(CampaignSim sim, CommanderIntent i, BaseDefinition b, Task t)
    {
        var state = sim.State;
        if (t.Key == "aew" || t.Key == "cap") return state.Position(b);
        var area = Areas.ById(i.AreaId);
        if (area != null && area.Sea) return area.Centre;
        int range = t.Key == "asw" && i.AswRangeNm > 0 ? Math.Max(20, i.AswRangeNm) : Range(i);
        return Approach(state, b, i.SideId, range / 2.0);
    }

    /// <summary>The base's CAP point: out toward where its patrols search (at most 60 nm), so one CAP covers the base and the patrols.</summary>
    private static GeoPoint CapPoint(CampaignSim sim, CommanderIntent i, BaseDefinition b)
    {
        var home = sim.State.Position(b);
        var sea = Wanted(i).FirstOrDefault(t => t.Key == "asw" || t.Key == "search");
        if (sea == null) return home;
        var to = SeaPoint(sim, i, b, sea);
        double nm = GeoPoint.DistanceNm(home, to);
        return nm < 1 ? home : GeoPoint.Offset(home, GeoPoint.BearingDeg(home, to), Math.Min(CapOutNm, nm));
    }

    /// <summary>A point 100 nm out from the base toward the nearest enemy base: where searches look by default.</summary>
    private static GeoPoint Approach(CampaignState state, BaseDefinition b, string side, double outNm = 100) => Approach(state, state.Position(b), side, outNm);

    private static GeoPoint Approach(CampaignState state, GeoPoint at, string side, double outNm)
    {
        var raw = ApproachRaw(state, at, side, outNm);
        var sim = CampaignSession.Sim;
        if (sim == null || !Settings.SafeHighValueAir.Value || AirSafety.Danger(sim, side, raw) == null) return raw;
        return AirSafety.PullBack(sim, side, raw, at, outNm) ?? at; // stay over home rather than fly into enemy cover
    }

    private static GeoPoint ApproachRaw(CampaignState state, GeoPoint at, string side, double outNm)
    {
        var enemy = state.Definition.bases.Where(x => state.OwnerOf(x.id) != null && state.OwnerOf(x.id) != side)
            .OrderBy(x => GeoPoint.DistanceNm(at, state.Position(x))).FirstOrDefault();
        if (enemy == null) return at;
        return GeoPoint.Offset(at, GeoPoint.BearingDeg(at, state.Position(enemy)), outNm);
    }

    /// <summary>Stands down the stations this intent set up (matched by the callsigns it used).</summary>
    internal static void StandDown(CampaignSim sim, CommanderIntent i)
    {
        var state = sim.State;
        var ours = new HashSet<string>(i.Tally.Keys.Where(k => k.StartsWith("cs:")).Select(k => k.Substring(3)));
        var hulls = new HashSet<int>(state.TaskForces.Where(t => i.ObjectiveKind == "group" && t.Id.ToString() == i.ObjectiveId).SelectMany(t => t.Ships.Select(h => h.Id)));
        foreach (var s in state.ReliefStations.Where(s => i.Aim == "AirPatrolsAll" || (i.ObjectiveKind == "group" ? hulls.Contains(s.CarrierHullId) : s.BaseId == i.ObjectiveId)).ToList())
        {
            var flight = state.Flights.FirstOrDefault(f => f.Id == s.FlightId);
            if (flight == null || ours.Any(c => !string.IsNullOrEmpty(c) && (flight.Name ?? "").StartsWith(c, StringComparison.OrdinalIgnoreCase)))
                try { sim.Reliefs.Stop(s); } catch { }
        }
    }

    internal static bool Active(CampaignState state, string baseId) =>
        baseId != null && AddonState.TryGet(state, out var addon)
        && addon.Intents.Any(x => x.Status == "Active" && (x.Aim == "AirPatrols" && x.ObjectiveId == baseId
                                  || x.Aim == "AirPatrolsAll" && state.Command.Node(x.NodeId) is CommandNode n && Fields(state, n, x.SideId).Any(f => f.id == baseId && InScope(x, state.Position(f)))));

    /// <summary>While a base keeps standing patrols, its own automatic CAP and ASW searches stand aside.</summary>
    [HarmonyPatch(typeof(Commander), "Caps")]
    internal static class CapsPatch
    {
        static bool Prefix(Commander __instance, Commander.AirSource source)
        {
            var sim = CampaignSession.Sim;
            return !(sim != null && __instance == sim.AI.PlayerCommander && (Active(sim.State, source?.Base?.id) || ActiveOnDeck(sim.State, source?.Hull)));
        }
    }

    [HarmonyPatch(typeof(Commander), "Search")]
    internal static class SearchPatch
    {
        static bool Prefix(Commander __instance, Commander.AirSource source)
        {
            var sim = CampaignSession.Sim;
            return !(sim != null && __instance == sim.AI.PlayerCommander && (Active(sim.State, source?.Base?.id) || ActiveOnDeck(sim.State, source?.Hull)));
        }
    }
}
