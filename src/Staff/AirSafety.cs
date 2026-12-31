using System;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Commanders don't willingly send big, slow aircraft (maritime patrol, AEW, tankers, transports) into the enemy's air
/// cover, nor fighters on CAP, intercepts or searches over enemy warships and SAM sites (strikes are left to plan their own way in). Before such a job is handed out, its point is checked against what the side knows: enemy warships seen in the
/// last 12 h (area SAMs, ~110 nm), enemy aircraft seen in the last 2 h (~80 nm), enemy airfields (~130 nm) and places
/// with known SAM sites (~100 nm). A point inside is pulled back toward the aircraft's own base or carrier until clear;
/// if no clear point is close enough to still do the job, the commander drops it. Orders you give yourself are not checked.
/// </summary>
internal static class AirSafety
{
    internal const double ShipSamNm = 110, FighterNm = 150, AirfieldNm = 130, SamSiteNm = 100;
    /// <summary>Big aircraft work only where our fighters can reach them: within this of a field or deck with fighters, or of a CAP station.</summary>
    internal const double CoverFromFieldNm = 200, CoverFromCapNm = 100;
    /// <summary>Big aircraft also keep this far from enemy naval bases and ports: their surface action groups work there, often unseen.</summary>
    internal const double EnemyWatersNm = 200;
    /// <summary>Big aircraft remember warships longer and give them more room: a group seen in the last two days may still be near.</summary>
    internal const double ShipSamNmHva = 150, ShipMemoryHoursHva = 48;

    internal static bool HighValue(CampaignSim sim, string unitIni)
    {
        try
        {
            var spec = sim.Catalog.Aircraft(unitIni);
            if (spec == null) return false;
            return spec.Large || spec.HasRole("MPA") || spec.HasRole("AEW") || spec.HasRole("AWACS") || spec.HasRole("Tanker") || spec.HasRole("Transport") || spec.HasRole("ELINT");
        }
        catch { return false; }
    }

    /// <summary>Why <paramref name="p"/> is in the enemy's air cover as <paramref name="side"/> knows it, or null.</summary>
    internal static string Danger(CampaignSim sim, string side, GeoPoint p, bool samsOnly = false, bool needCap = false, bool capComing = false)
    {
        var state = sim.State;
        SideView view = null;
        try { view = sim.Airlift.View(side); } catch { }
        if (view != null)
        {
            foreach (var e in view.Enemies)
            {
                double h = (state.Now - e.Seen).TotalHours, nm = GeoPoint.DistanceNm(p, e.Position);
                if (e.Kind == ContactKind.Surface && h <= (samsOnly ? 12 : ShipMemoryHoursHva) && nm <= (samsOnly ? ShipSamNm : ShipSamNmHva))
                    return $"enemy warships {(h < 1 ? "" : $"seen {h:0} h ago ")}{nm:0} nm away (ship SAMs)";
                if (!samsOnly && e.Kind == ContactKind.Air && h <= 2 && nm <= FighterNm) return $"enemy aircraft seen {nm:0} nm away";
            }
        }
        if (!samsOnly && needCap && !UnderCap(sim, side, p)) return $"no CAP of ours within {CoverFromCapNm:0} nm (patrol aircraft fly only under fighter cover)";
        // (A CAP just ordered up is cover enough: it is no station yet.)
        if (!samsOnly && !needCap && !capComing && !Covered(sim, side, p)) return "outside our fighters' cover (no fighter field, carrier or CAP within reach)";
        foreach (var b in state.Definition.bases)
        {
            string owner = state.OwnerOf(b.id);
            if (owner == null || owner == side) continue;
            double nm = GeoPoint.DistanceNm(p, state.Position(b));
            if (!samsOnly && b.kind != BaseKind.AirBase && nm <= EnemyWatersNm) return $"{nm:0} nm from {b.name} (enemy waters: its warships may be about unseen)";
            if (!samsOnly && b.kind == BaseKind.AirBase && nm <= AirfieldNm) return $"{nm:0} nm from {b.name} (an enemy airfield)";
            if (nm <= SamSiteNm)
            {
                BaseSighting seen = null;
                try { seen = sim.Invasions.Known(side, b); } catch { }
                if (seen != null && seen.SamSites > 0) return $"{nm:0} nm from {b.name}'s SAM sites";
            }
        }
        return null;
    }

    /// <summary>Our interceptors break off a chase this near an enemy airfield, where it is nearer than any airfield of ours.</summary>
    private const double ChaseFieldNm = 60;

    /// <summary>The enemy airfield a chase to <paramref name="p"/> would run up to, or null.</summary>
    private static string ChaseInto(CampaignState state, string side, GeoPoint p)
    {
        double own = double.MaxValue, his = ChaseFieldNm;
        string name = null;
        foreach (var b in state.Definition.bases)
        {
            if (b.kind != BaseKind.AirBase) continue;
            string owner = state.OwnerOf(b.id);
            if (owner == null) continue;
            double nm = GeoPoint.DistanceNm(p, state.Position(b));
            if (owner == side) own = Math.Min(own, nm);
            else if (nm <= his) { his = nm; name = b.name; }
        }
        return name == null || own <= his ? null : $"{his:0} nm from {name} (an enemy airfield)";
    }

    /// <summary>A radar heard from farther off than this gives no usable position (a submarine's bearing across the sea).</summary>
    private const double BearingNm = 250;
    private const double ShipSeenHours = 3, ShipHeardHours = 0.5;

    /// <summary>The enemy warships a chase to <paramref name="p"/> would run up to, or null: ships seen in the last 3 h, or whose
    /// radar was just heard from close enough to place it. Not where a surface group or airfield of ours is nearer than they
    /// are: there the raiders are after us, and our fighters stay.</summary>
    private static string ChaseIntoShips(CampaignSim sim, string side, GeoPoint p)
    {
        var state = sim.State;
        if (!state.Intel.TryGetValue(side, out var intel) || intel == null) return null;
        bool Surface(Hull h) { try { return !sim.Catalog.IsSubmarine(h.UnitIni); } catch { return false; } }
        double his = double.MaxValue;
        foreach (var c in intel.Contacts.Values)
            if (c != null && c.Kind == ContactKind.Surface && !c.Convoy && (state.Now - c.LastSeen).TotalHours <= ShipSeenHours) his = Math.Min(his, GeoPoint.DistanceNm(p, c.Position));
        foreach (var d in intel.Datums.Values)
            if (d != null && d.Kind == ContactKind.Surface && d.DatumOuterNm <= BearingNm && (state.Now - d.LastSeen).TotalHours <= ShipHeardHours) his = Math.Min(his, GeoPoint.DistanceNm(p, d.Position));
        if (his > ShipSamNm) return null;
        if (state.TaskForces.Any(t => t.SideId == side && t.AtSea && t.Ships.Any(Surface) && GeoPoint.DistanceNm(p, t.Position) <= his)) return null;
        if (state.Definition.bases.Any(b => b.kind == BaseKind.AirBase && state.OwnerOf(b.id) == side && GeoPoint.DistanceNm(p, state.Position(b)) <= his)) return null;
        return $"enemy warships about {his:0} nm away (ship SAMs)";
    }

    private static readonly System.Collections.Generic.Dictionary<string, bool> FighterType = new System.Collections.Generic.Dictionary<string, bool>();

    /// <summary>Whether an aircraft type can fly fighter cover (a small aircraft with an air-to-air loadout).</summary>
    internal static bool Fighter(CampaignSim sim, string unit)
    {
        if (string.IsNullOrEmpty(unit)) return false;
        if (FighterType.TryGetValue(unit, out var known)) return known;
        bool yes = false;
        try
        {
            var spec = sim.Catalog.Aircraft(unit);
            yes = spec != null && !spec.Large && !spec.HasRole("MPA") && AirRoles.Pick(spec.LoadoutsIn(sim.State.Now.Year), AirRole.AirSuperiority, sim.Catalog) != null;
        }
        catch { }
        FighterType[unit] = yes;
        return yes;
    }

    /// <summary>Whether this aircraft must work under one of our CAPs: our side's maritime patrol, AEW and ELINT aircraft,
    /// while "Patrol aircraft only fly under a CAP" is on.</summary>
    internal static bool NeedsCap(CampaignSim sim, string side, string unitIni)
    {
        try
        {
            if (!Settings.PatrolsUnderCap.Value || !sim.State.IsPlayerSide(side)) return false;
            var spec = sim.Catalog.Aircraft(unitIni);
            return spec != null && (spec.HasRole("MPA") || spec.HasRole("AEW") || spec.HasRole("AWACS") || spec.HasRole("AEW&C") || spec.HasRole("ELINT"));
        }
        catch { return false; }
    }

    /// <summary>Whether our side keeps patrol aircraft under a CAP at all (the option, our side only).</summary>
    internal static bool Strict(CampaignSim sim, string side) => Settings.PatrolsUnderCap.Value && sim.State.IsPlayerSide(side);

    /// <summary>Whether fighters of ours are actually up over <paramref name="p"/> (within <paramref name="nm"/>): a CAP or
    /// cover flight in the air, by mission or on a commander's task, or one launching. Fighters sitting on a field don't
    /// count, nor does a CAP station with no aircraft to fly it.</summary>
    internal static bool UnderCap(CampaignSim sim, string side, GeoPoint p, double nm = CoverFromCapNm)
    {
        var state = sim.State;
        string SideOf(int squadronId, int hullId)
        {
            var sq = squadronId != 0 ? state.Squadrons.FirstOrDefault(q => q.Id == squadronId) : null;
            if (sq != null) return sq.SideId;
            if (hullId != 0) return state.TaskForces.FirstOrDefault(t => t.Ships.Any(h => h.Id == hullId))?.SideId;
            return null;
        }
        bool Near(GeoPoint at) => GeoPoint.DistanceNm(p, at) <= nm;
        if (state.Flights.Any(f => f.SideId == side && !f.Returning && Fighter(sim, f.UnitIni)
                                   && (f.Mission?.Kind == MissionKind.Cap && Near(f.Mission.Point) || f.Mission?.Kind == MissionKind.Cover && Near(f.Position)))) return true;
        if (state.PendingFlights.Any(q => q.Order != null && q.Order.Kind == MissionKind.Cap && q.Airframes.Count > 0 && Near(q.Order.Point) && SideOf(q.SquadronId, q.CarrierHullId) == side)) return true;
        // A relief getting ready for a station whose flight has just gone home.
        if (state.IsPlayerSide(side) && state.ReliefStations.Any(r => r.Mission?.Kind == MissionKind.Cap && Near(r.Mission.Point) && r.ReliefPendingId != 0
                                                                      && state.PendingFlights.Any(q => q.Id == r.ReliefPendingId && q.Airframes.Count > 0))) return true;
        if (!state.IsPlayerSide(side)) return false;
        foreach (var t in state.Command?.Memory?.Tasks.OfType<AirMissionTask>() ?? Enumerable.Empty<AirMissionTask>())
        {
            if (t.Mission != AirMission.Cap && t.Mission != AirMission.Cover || !t.Launched || !Fighter(sim, t.UnitIni)) continue;
            var f = t.MoverId == 0 ? null : state.Flights.FirstOrDefault(x => x.Id == t.MoverId);
            if (f != null ? !f.Returning && (Near(f.Position) || t.Mission == AirMission.Cap && Near(t.Point))
                          : t.MoverId == 0 && Near(t.Point) && state.PendingFlights.Any(q => q.Id == t.PendingId)) return true;
        }
        return false;
    }

    /// <summary>Whether our fighters cover <paramref name="p"/>: a field of ours with fighters or a deck with fighters within
    /// 200 nm, or one of our CAP stations within 100 nm.</summary>
    internal static bool Covered(CampaignSim sim, string side, GeoPoint p)
    {
        var state = sim.State;
        if (state.ReliefStations.Any(r => r.Mission != null && r.Mission.Kind == MissionKind.Cap && GeoPoint.DistanceNm(p, r.Mission.Point) <= CoverFromCapNm
                                          && (state.Squadrons.FirstOrDefault(q => q.Id == r.SquadronId)?.SideId ?? side) == side)) return true;
        foreach (var b in state.Definition.bases)
        {
            if (state.OwnerOf(b.id) != side || GeoPoint.DistanceNm(p, state.Position(b)) > CoverFromFieldNm) continue;
            if (state.Squadrons.Any(q => q.BaseId == b.id && q.SideId == side && q.Airframes.Any(a => Fighter(sim, a.UnitIni)))) return true;
        }
        foreach (var tf in state.TaskForces.Where(t => t.SideId == side && GeoPoint.DistanceNm(p, t.AtSea ? t.Position : state.Position(state.Base(t.PortId))) <= CoverFromFieldNm))
        {
            try { if (sim.Deck != null && sim.Deck.Carriers(tf).Any(h => sim.Deck.Wing(h).Any(w => w.Flies && Fighter(sim, w.Type)))) return true; } catch { }
        }
        return false;
    }

    /// <summary>A clear point on the way back from <paramref name="p"/> toward <paramref name="home"/> (at most <paramref name="maxPullNm"/> back), or null.</summary>
    internal static GeoPoint? PullBack(CampaignSim sim, string side, GeoPoint p, GeoPoint home, double maxPullNm, bool samsOnly = false, bool needCap = false)
    {
        double total = GeoPoint.DistanceNm(p, home), bearing = GeoPoint.BearingDeg(p, home);
        for (double d = 20; d <= Math.Min(maxPullNm, total); d += 20)
        {
            var q = GeoPoint.Offset(p, bearing, d);
            if (Danger(sim, side, q, samsOnly, needCap) == null) return q;
        }
        return null;
    }

    private static GeoPoint? Home(CampaignState state, AirMissionTask t)
    {
        if (!string.IsNullOrEmpty(t.BaseId) && state.Base(t.BaseId) is BaseDefinition b) return state.Position(b);
        var sq = state.Squadrons.FirstOrDefault(q => q.Id == t.SquadronId);
        if (sq?.BaseId != null && state.Base(sq.BaseId) is BaseDefinition b2) return state.Position(b2);
        if (t.CarrierHullId != 0)
        {
            var tf = state.TaskForces.FirstOrDefault(g => g.Ships.Any(h => h.Id == t.CarrierHullId));
            if (tf != null) return tf.AtSea ? tf.Position : state.Position(state.Base(tf.PortId));
        }
        return null;
    }

    private static DateTime _lastSweep;
    /// <summary>Since when each patrol flight has had no fighters over it: a gap between two CAP reliefs is let pass.</summary>
    private static readonly System.Collections.Generic.Dictionary<int, DateTime> Alone = new System.Collections.Generic.Dictionary<int, DateTime>();
    /// <summary>A campaign was loaded: what is remembered of the last one must not steer it.</summary>
    internal static void Forget() { _lastSweep = default; Alone.Clear(); }
    private const double AloneMinutes = 30, AloneAtWorkMinutes = 10;

    /// <summary>Whether a patrol flight has fighters over it; on the way out, whether they are up where it is going.</summary>
    private static bool Escorted(CampaignSim sim, Flight f, AirMissionTask task)
    {
        // A commander's search: once at its area, fighters must be in the air beside it.
        if (task != null && task.Mission == AirMission.Search)
            return !PatrolFighters.AtWork(sim.State, task, f) || PatrolFighters.With(sim, f.SideId, f.Position);
        if (UnderCap(sim, f.SideId, f.Position)) return true;
        var to = task?.Point ?? f.Mission?.Point ?? f.Position;
        return GeoPoint.DistanceNm(f.Position, to) > CoverFromCapNm && UnderCap(sim, f.SideId, to);
    }
    private static readonly System.Collections.Generic.Dictionary<string, DateTime> Logged = new System.Collections.Generic.Dictionary<string, DateTime>();

    private static void Note(string key, string line)
    {
        var now = CampaignSession.Sim?.State?.Now ?? DateTime.MinValue;
        if (Logged.TryGetValue(key, out var last) && (now - last).TotalHours < 1 && now >= last) return;
        Logged[key] = now;
        if (Logged.Count > 2000) Logged.Clear();
        Plugin.Log.LogInfo(line);
    }

    /// <summary>
    /// Every five game minutes, aircraft already up react to what the side has just seen: patrol, AEW, tanker and
    /// transport aircraft turn for home when enemy fighters close within 80 nm (seen in the last 15 minutes) or they
    /// stand inside warship or SAM-site cover; fighters and others turn for home inside warship or SAM-site cover.
    /// Strikes and flights already going home are left alone. A relieved station at a dangerous point is stood down so
    /// the relief doesn't fly into the same trap (standing patrol orders put it back up somewhere clear).
    /// </summary>
    internal static void Sweep(CampaignSim sim)
    {
        try
        {
            if (!Settings.SafeHighValueAir.Value) return;
            var state = sim.State;
            if ((state.Now - _lastSweep).TotalMinutes < 5 && state.Now >= _lastSweep) return;
            _lastSweep = state.Now;
            PatrolFighters.Follow(sim);
            foreach (var f in state.Flights.ToList())
            {
                if (f.Returning || f.Airlift != null && f.Mission == null) continue;
                // An interception our commanders ordered breaks off when the chase runs up to an enemy airfield or warships.
                if (f.Mission == null && state.IsPlayerSide(f.SideId) && PatrolFighters.TaskOf(state, f.Id)?.Mission == AirMission.Intercept)
                {
                    string into = ChaseInto(state, f.SideId, f.Position) ?? ChaseIntoShips(sim, f.SideId, f.Position);
                    if (into == null) continue;
                    sim.Air.ReturnToBase(f, "chase broken off: " + into);
                    state.Tell(f.SideId, $"{f.Name} breaks off its interception: {into}.", MessageKind.Fleet, MessageLevel.Notice, f.Position);
                    Plugin.Log.LogInfo($"Air safety: {f.Name} ({f.UnitIni}) breaks off its interception: {into}.");
                    continue;
                }
                var kind = f.Mission?.Kind;
                bool cap = NeedsCap(sim, f.SideId, f.UnitIni);
                // Patrols our commanders send out carry no mission: they are on the commander's task list.
                var task = kind == null && cap ? PatrolFighters.TaskOf(state, f.Id) : null;
                if (task != null) kind = task.Mission == AirMission.Search ? MissionKind.Search : task.Mission == AirMission.Cover ? MissionKind.Cover : (MissionKind?)null;
                // Only station work (CAP, searches, cover, tanker tracks): strikes, escorts and follow-ups chase their target on purpose.
                if (!(kind == MissionKind.Cap || kind == MissionKind.Search || kind == MissionKind.Cover || kind == MissionKind.CoverLane || kind == MissionKind.TankerStation)) continue;
                bool hva = HighValue(sim, f.UnitIni);
                string why = null;
                if (cap)
                {
                    if (Escorted(sim, f, task)) Alone.Remove(f.Id);
                    else if (!Alone.TryGetValue(f.Id, out var since) || since > state.Now) Alone[f.Id] = state.Now;
                    else if ((state.Now - since).TotalMinutes >= (task != null && task.Mission == AirMission.Search && !PatrolFighters.PairComing(state, task) ? AloneAtWorkMinutes : AloneMinutes)) { why = "no CAP of ours over it (patrol aircraft fly only under fighter cover)"; Alone.Remove(f.Id); }
                }
                if (why == null && !(task != null && kind == MissionKind.Cover)) why = Danger(sim, f.SideId, f.Position, samsOnly: !hva);
                // On the way across open sea a commander's patrol is outside every field's reach: only known enemies count.
                // So is a tanker sent out to refuel a rebase.
                if ((task != null || TankerRebase.IsTanker(state, f.Id)) && why != null && why.StartsWith("outside our fighters")) why = null;
                if (why == null && hva) why = FightersClosing(sim, f.SideId, f.Position);
                if (why == null) continue;
                foreach (var st in state.ReliefStations.Where(r => r.FlightId == f.Id && r.Mission != null).ToList())
                    if (Danger(sim, f.SideId, st.Mission.Point, samsOnly: !hva) != null) { try { sim.Reliefs.Stop(st); } catch { } }
                // No CAP over it: the station is stood down too, or its relief would fly straight back out uncovered
                // (standing patrol orders put it back up once a CAP is over it).
                if (cap && why.StartsWith("no CAP"))
                    foreach (var st in state.ReliefStations.Where(r => r.FlightId == f.Id).ToList()) { try { sim.Reliefs.Stop(st); } catch { } }
                sim.Air.ReturnToBase(f, "withdrawn: " + why);
                if (state.IsPlayerSide(f.SideId))
                    state.Tell(f.SideId, $"{f.Name} withdrawn: {why}.", MessageKind.Fleet, MessageLevel.Notice, f.Position);
                Plugin.Log.LogInfo($"Air safety: {f.Name} ({f.UnitIni}) withdrawn: {why}.");
            }
            if (Alone.Count > 200) Alone.Clear();
            PatrolFighters.StandDown(sim);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Air safety sweep: " + ex.Message); }
    }

    private static string FightersClosing(CampaignSim sim, string side, GeoPoint p)
    {
        SideView view = null;
        try { view = sim.Airlift.View(side); } catch { }
        var e = view?.Enemies.Where(x => x.Kind == ContactKind.Air && (sim.State.Now - x.Seen).TotalHours <= 0.25)
            .OrderBy(x => GeoPoint.DistanceNm(p, x.Position)).FirstOrDefault();
        if (e == null) return null;
        double nm = GeoPoint.DistanceNm(p, e.Position);
        return nm <= FighterNm ? $"enemy aircraft {nm:0} nm away and closing" : null;
    }

    [HarmonyPatch(typeof(Commander), nameof(Commander.Assign))]
    internal static class AssignPatch
    {
        static bool Prefix(SideAiState ai, AiTask task, ref bool __result)
        {
            try
            {
                if (!(task is AirMissionTask t) || t.Launched) return true;
                // Strikes are meant to go at the enemy (and plan their own stand-off); everything else stays clear.
                if (t.Mission == AirMission.Strike || t.Mission == AirMission.StrikeBase || t.Mission == AirMission.StrikeRail || t.Mission == AirMission.Ferry) return true;
                var sim = CampaignSession.Sim;
                if (sim == null || !Settings.SafeHighValueAir.Value) return true;
                // Big, slow aircraft keep clear of everything; fighters and others of SAM cover (warships, SAM sites) -
                // an air-to-air loadout has nothing to fight a destroyer with.
                bool samsOnly = !HighValue(sim, t.UnitIni);
                bool cap = NeedsCap(sim, ai.SideId, t.UnitIni);
                string why = Danger(sim, ai.SideId, t.Point, samsOnly);
                if (why == null && t.Mission == AirMission.Intercept && sim.State.IsPlayerSide(ai.SideId)) why = ChaseInto(sim.State, ai.SideId, t.Point) ?? ChaseIntoShips(sim, ai.SideId, t.Point);
                if (cap && (why == null || why.StartsWith("outside our fighters")))
                {
                    // A patrol brings its own pair of fighters when none are up there.
                    why = Danger(sim, ai.SideId, t.Point, samsOnly, capComing: true);
                    if (why == null && !PatrolFighters.Ensure(sim, ai.SideId, t)) why = $"no CAP of ours within {CoverFromCapNm:0} nm and no fighters to spare for one";
                }
                if (why == null) return true;
                // An interception chases its target: there is no safer point to move it to, so it is dropped.
                var home = t.Mission == AirMission.Intercept || t.Mission == AirMission.Escort ? null : Home(sim.State, t);
                var safe = home.HasValue ? PullBack(sim, ai.SideId, t.Point, home.Value, samsOnly ? 150 : 400, samsOnly) : null;
                if (safe.HasValue)
                {
                    var was = t.Point;
                    t.Point = safe.Value;
                    if (cap && !PatrolFighters.Ensure(sim, ai.SideId, t))
                    {
                        t.Point = was;
                        Note($"{t.Callsign}|dropped|{t.Mission}", $"Air safety: {t.UnitIni} ({t.Callsign}) {t.Mission} not flown: no fighters to spare for it.");
                        __result = false;
                        return false;
                    }
                    Note($"{t.Callsign}|moved|{t.Mission}", $"Air safety: {t.UnitIni} ({t.Callsign}) {t.Mission} moved back out of enemy cover ({why}).");
                    return true;
                }
                Note($"{t.Callsign}|dropped|{t.Mission}", $"Air safety: {t.UnitIni} ({t.Callsign}) {t.Mission} not flown: {why}.");
                __result = false;
                return false;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Air safety: " + ex.Message); return true; }
        }
    }
}
