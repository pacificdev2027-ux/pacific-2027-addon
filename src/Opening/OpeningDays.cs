using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Pacific2027.State;

namespace Pacific2027.Opening;

/// <summary>
/// A new campaign is played through its first days before the player gets it, under the loading screen: the first and the retaliatory strikes are
/// over, both sides' commanders have their forces at work, and nothing of it has to be clicked away. Every fight is settled by the core's own rules,
/// the same for both sides. Losses above the campaign's limit come back: ships damaged, in port; aircraft to their squadrons.
/// </summary>
internal static class OpeningDays
{
    private static CampaignSim _fresh; private static bool _starting;
    /// <summary>The opening days are being played: nothing may open a window.</summary>
    internal static bool Rolling { get; private set; }

    [HarmonyPatch(typeof(CampaignSession), nameof(CampaignSession.Start))]
    internal static class StartPatch { static void Prefix() { _starting = true; _fresh = null; } static void Finalizer() => _starting = false; }

    [HarmonyPatch(typeof(CampaignSession), "Make")]
    internal static class MakePatch { static void Postfix() => _fresh = CampaignSession.Sim; }

    [HarmonyPatch(typeof(CampaignSession), "UnderLoadScreen")]
    internal static class LoadPatch
    {
        static void Prefix(List<SeaPower.LoadAction> then) { if (_starting && Settings.SkipOpeningDays.Value) then?.Insert(0, new SeaPower.LoadAction(20000, "OpeningDays", UnderLoadScreen())); }
    }

    private static IEnumerator UnderLoadScreen()
    {
        var sim = _fresh; _fresh = null; if (sim == null) yield break;
        var steps = Play(sim);
        while (true)
        {
            bool more; try { more = steps.MoveNext(); } catch (Exception ex) { Plugin.Log.LogError("The opening days stopped early: " + ex); Rolling = false; yield break; }
            if (!more) yield break;
            yield return null;
        }
    }

    private static OpeningRules RulesOf(CampaignDefinition def)
    {
        try { return OpeningRules.Parse(JObject.Parse(File.ReadAllText(def.FilePath))); } catch (Exception ex) { Plugin.Log.LogWarning("Opening days: " + ex.Message); return null; }
    }

    private sealed class Ship { internal Hull Hull; internal TaskForce Group; internal string Side, Port; internal GeoPoint At; }
    private sealed class Plane { internal Airframe Frame; internal Squadron Squadron; }

    /// <summary>Plays the opening days; it pauses now and then so that the loading screen stays alive.</summary>
    internal static IEnumerator Play(CampaignSim sim)
    {
        var state = sim.State; var rules = RulesOf(state.Definition);
        if (rules == null || state.CareerStartPending) yield break;
        Missiles.MissileWar.EnsureSeeded(sim); Staff.InitialOrders.Give(sim);
        var addon = AddonState.For(state); var began = state.Now; var until = began.AddDays(rules.Days); var clock = System.Diagnostics.Stopwatch.StartNew(); long slice = 0; int fights = 0, stuck = 0;
        var ships = state.TaskForces.Where(t => t.Convoy == null && !t.HiddenSub).SelectMany(t => t.Ships.Select(h => new Ship { Hull = h, Group = t, Side = t.SideId, Port = t.PortId, At = t.Position })).ToList();
        var planes = state.Squadrons.SelectMany(q => q.Airframes.Select(a => new Plane { Frame = a, Squadron = q })).ToList();
        Rolling = true;
        try
        {
            while (state.Now < until && !state.Decided)
            {
                var before = state.Now; sim.Held = false; state.PendingMerge = null; state.WarWill.PauseNow = false;
                if (state.PendingEngagement is Engagement e)
                {
                    fights++; string done = null; try { done = CommandBattles.Settle(sim, e); } catch (Exception ex) { Plugin.Log.LogWarning("Opening days: a fight could not be settled: " + ex.Message); }
                    if (state.PendingEngagement == e) { if (done == null) sim.Battles.Part(e); state.PendingEngagement = null; }
                }
                else { var to = state.Now.AddSeconds(CampaignSim.MaxStepSeconds); sim.Advance(to < until ? to : until); }
                if (state.Now > before) stuck = 0; else if (++stuck > 200) { Plugin.Log.LogWarning("Opening days: the clock stood still, stopped at " + state.Now); break; }
                if (clock.ElapsedMilliseconds - slice > 60) { slice = clock.ElapsedMilliseconds; yield return null; slice = clock.ElapsedMilliseconds; }
            }
            GiveBack(sim, addon, rules, ships, planes);
            Tidy(sim, addon, began);
            addon.OpeningEnded = Missiles.MissileWar.Hour(state);
            // The two reports are what is left in the Messages panel.
            Report(state); Story.TellOpening(state, sim.Catalog); ForcesReport.File(sim);
        }
        finally { Rolling = false; }
        Plugin.Log.LogInfo($"Opening days: {rules.Days} days in {clock.Elapsed.TotalSeconds:0.0} s, {fights} fights settled. {addon.OpeningText.Replace("\n", " ")}");
    }

    /// <summary>The opening report tells of the days that were played. The definition is read anew with every load, so this is done each time the map opens.</summary>
    internal static void Report(CampaignState state)
    {
        try
        {
            if (!AddonState.TryGet(state, out var addon) || addon.OpeningEnded <= 0 || RulesOf(state.Definition) is not OpeningRules r || string.IsNullOrEmpty(r.Situation)) return;
            if (state.Definition.story?.opening == null || !state.Definition.story.opening.TryGetValue(state.PlayerSideId, out var story) || story.situation == null || story.situation.Contains(r.Situation)) return;
            if (!string.IsNullOrEmpty(r.Instead)) for (int i = 0; i < story.situation.Count; i++) story.situation[i] = story.situation[i].Replace(r.Instead, "").TrimEnd();
            story.situation.Insert(Math.Min(1, story.situation.Count), r.Situation);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Opening report: " + ex.Message); }
    }

    // ---------------- losses ----------------

    private static void GiveBack(CampaignSim sim, AddonState addon, OpeningRules rules, List<Ship> ships, List<Plane> planes)
    {
        var state = sim.State; var values = state.Definition.values; double Value(string unit) => values != null && values.TryGetValue(unit, out var v) ? v : 0;
        var afloat = new HashSet<Hull>(state.TaskForces.SelectMany(t => t.Ships).Concat(state.Refitting).Concat(state.DepotEscorts.Values.SelectMany(x => x)));
        var flying = new HashSet<Airframe>(state.Squadrons.SelectMany(q => q.Airframes).Concat(state.Flights.SelectMany(f => f.Airframes)).Concat(state.PendingFlights.SelectMany(f => f.Airframes)));
        var text = new List<string>();
        foreach (var side in state.Definition.sides.Select(s => s.id))
        {
            var ours = ships.Where(s => s.Side == side).ToList(); var lost = ours.Where(s => !afloat.Contains(s.Hull)).ToList();
            var back = OpeningRules.Return(lost, ours.Count, rules.Ships, s => Value(s.Hull.UnitIni)).Where(s => ReturnShip(sim, s, rules.Damage)).ToList();
            var wings = planes.Where(p => p.Squadron.SideId == side).ToList(); var downed = wings.Where(p => !flying.Contains(p.Frame)).ToList();
            // A squadron that went down with its ship, or was broken up, can take none back.
            var home = new HashSet<Squadron>(state.Squadrons);
            var fresh = OpeningRules.Return(downed, wings.Count, rules.Aircraft, p => home.Contains(p.Squadron) ? 1 + Value(p.Frame.UnitIni) : 0).Where(p => home.Contains(p.Squadron)).ToList();
            foreach (var p in fresh) { p.Frame.Status = AirframeStatus.Ready; p.Frame.Until = default; p.Frame.HeldUntil = default; p.Squadron.Airframes.Add(p.Frame); }
            var downFor = downed.Except(fresh).ToList(); int fought = downFor.Count; downFor.AddRange(OnTheGround(sim, side, (int)Math.Ceiling(wings.Count * rules.AircraftLeast) - fought));
            var gone = lost.Except(back).ToList(); int planesGone = downFor.Count;
            addon.OpeningAirLosses[side] = string.Join(", ", downFor.GroupBy(p => state.Base(p.Squadron.BaseId)?.name ?? "at sea").OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count()));
            string names = gone.Count == 0 ? "" : " (" + string.Join(", ", gone.OrderByDescending(s => Value(s.Hull.UnitIni)).Take(6).Select(s => s.Hull.Name)) + (gone.Count > 6 ? $" and {gone.Count - 6} more" : "") + ")";
            addon.OpeningLosses[side] = $"{Count(gone.Count, "ship")}{names} and {planesGone} aircraft";
            text.Add($"{side}: {ours.Count} ships, {lost.Count} lost, {back.Count} given back; {wings.Count} aircraft, {downed.Count} lost, {fresh.Count} given back, {planesGone - fought} more on the ground.");
        }
        addon.OpeningText = string.Join("\n", text);
        state.Command?.Sync(state);
    }

    /// <summary>
    /// The core's missile strikes seldom find aircraft on the ground, and the player's own hardly fly before the player leads them. So that both sides pay
    /// for the first strikes in the air too, what is missing to the campaign's least is lost at the airfields, most of it at those nearest to the enemy.
    /// </summary>
    private static List<Plane> OnTheGround(CampaignSim sim, string side, int lose)
    {
        var list = new List<Plane>(); if (lose <= 0) return list; var state = sim.State;
        var enemy = state.Definition.bases.Where(b => state.OwnerOf(b.id) is string o && o != side && state.Definition.sides.Any(s => s.id == o)).Select(b => state.Position(b)).ToList(); if (enemy.Count == 0) return list;
        var ashore = state.Squadrons.Where(q => q.SideId == side && q.AirliftOf == null && q.BaseId != null && state.Base(q.BaseId) != null && q.Airframes.Count > 1).OrderBy(q => q.Id).ToList();
        double Near(Squadron q) { var at = state.Position(state.Base(q.BaseId)); double d = enemy.Min(p => GeoPoint.DistanceNm(p, at)); return 1 / (1 + d / 150 * (d / 150)); }
        var take = OpeningRules.Spread(ashore.Select(q => (q.Airframes.Count, Near(q))).ToList(), lose, new Random(unchecked(state.GroupSeed.GetHashCode() * 31 + (state.IsPlayerSide(side) ? 1 : 2))));
        for (int i = 0; i < take.Length; i++)
            for (int n = 0; n < take[i]; n++)
            {
                var q = ashore[i]; var a = q.Airframes[q.Airframes.Count - 1]; q.Airframes.Remove(a); list.Add(new Plane { Frame = a, Squadron = q });
                try { Logistics.DropAircraftStores(state, sim.Catalog, sim.Catalog.Aircraft(a.UnitIni), 1, q.BaseId); } catch (Exception ex) { Plugin.Log.LogWarning("Opening days: " + ex.Message); }
            }
        return list;
    }

    internal static string Count(int n, string what) => n + " " + what + (n == 1 ? "" : "s");

    private static bool ReturnShip(CampaignSim sim, Ship s, double damage)
    {
        var state = sim.State; var h = s.Hull; var group = s.Group;
        if (!state.TaskForces.Contains(group))
        {
            // The whole group was lost: what comes back lies in port.
            var port = (s.Port != null && state.OwnerOf(s.Port) == s.Side ? state.Base(s.Port) : null)
                ?? state.Definition.bases.Where(b => b.kind != BaseKind.AirBase && state.OwnerOf(b.id) == s.Side).OrderBy(b => GeoPoint.DistanceNm(s.At, state.Position(b))).FirstOrDefault();
            if (port == null) return false;
            group.Route.Clear(); group.Mission = null; group.PortId = port.id; group.DestinationPortId = null; group.Position = state.Position(port); group.InPortSince = state.Now; group.SailedFrom = null;
            state.TaskForces.Add(group);
        }
        h.Damage = damage; group.Ships.Add(h); group.SpeedKnots = Logistics.SpeedOf(group, sim.Catalog);
        state.HullNamesSunk.Remove(HullNames.SunkKey(s.Side, h.Name));
        state.Log.Losses.RemoveAll(l => l.Name == h.Name && l.UnitIni == h.UnitIni); state.Log.Kills.RemoveAll(l => l.Name == h.Name && l.UnitIni == h.UnitIni); state.Log.Version++;
        return true;
    }

    // ---------------- nothing left to click away ----------------

    private static void Tidy(CampaignSim sim, AddonState addon, DateTime began)
    {
        var state = sim.State;
        state.PendingEngagement = null; state.PendingMerge = null; state.WarWill.PauseNow = false;
        state.Messages.Clear(); state.Feed.Clear(); state.LastStops.Clear(); state.FeedTold++; state.FeedNotable = state.FeedSeen = 0;
        foreach (var r in state.Reports) r.Seen = true;
        state.Outcomes.Clear();
        // What was to be decided on those days is past; not answering has no effect.
        foreach (var fired in state.Events.Pending.ToList()) if (fired.At > began) state.Events.Remember(fired);
        foreach (var a in state.Service.Awards) a.Shown = true;
        addon.IntsumNotes.Clear();
    }
}
