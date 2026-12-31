using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Intent;

/// <summary>
/// Commander intent: the player tells a commander what to achieve (an objective, an aim, how many losses are
/// acceptable and by when), and the commander works it out with their own forces: missile brigades first where
/// the aim calls for it, then air strikes flown by the core's own planner (escorts, loadouts, SAM-aware sizing),
/// reporting progress in their "Doing" line and in messages.
/// </summary>
internal static class Intents
{
    internal static readonly string[] Aims = { "Strike", "Suppress", "Shipping", "Missiles" };
    internal static readonly string[] AimNames =
    {
        "Strike the base (runway and aircraft)",
        "Suppress its air defences, then strike",
        "Hit the shipping in port",
        "Missile strike only",
    };
    internal static readonly string[] Losses = { "Low", "Moderate", "High" };
    internal static readonly int[] WindowHours = { 12, 24, 48, 72 };

    internal static CommanderIntent ActiveFor(AddonState addon, int nodeId) =>
        addon.Intents.Where(i => i.HeldBy(nodeId) && i.Status == "Active").OrderBy(i => i.IsHunt).FirstOrDefault(); // a standing launcher order comes second

    internal static CommanderIntent Issue(CampaignSim sim, CommandNode node, string aim, BaseDefinition target, string losses, int hours, string words, bool alongside = false)
    {
        if (Coop.Theaters.ForeignNode(sim.State, node) is string notYours) { Coop.CoopGame.Say(notYours); return null; }
        var state = sim.State;
        var addon = AddonState.For(state);
        if (!alongside) Release(sim, addon, node);

        double now = MissileWar.Hour(state);
        var at = state.Position(target);
        var intent = new CommanderIntent
        { CoopFor = Coop.Theaters.Tag(state),
            Id = addon.NewId(), NodeId = node.Id, SideId = state.PlayerSideId, CommanderName = Who(state, node),
            Aim = aim, ObjectiveKind = "base", ObjectiveId = target.id, ObjectiveName = target.name,
            ObjectiveLat = at.Lat, ObjectiveLon = at.Lon, LossTolerance = losses, IssuedHour = now, DeadlineHour = now + hours,
            PlayerWords = words,
        };
        Judgement.Apply(sim, node, intent);
        intent.Plan.AddRange(PlanFor(sim, addon, intent));
        addon.Intents.Add(intent);

        // A Defend stance would keep the commander from striking at all.
        if (node.Steering.Stance == Stance.Defend)
            state.Command.PlayerSets(node, "stance", s => s.Stance = Stance.Hold);

        Tell(sim, intent, $"orders received: {Describe(intent)}. Plan: {string.Join(" ", intent.Plan)}" + Remarks(intent), MessageLevel.Notice);
        try { sim.AI.Replan(node); } catch (Exception ex) { Plugin.Log.LogWarning("Replan after intent: " + ex.Message); }
        return intent;
    }

    /// <summary>An area intent: a class of targets in a region, worked through by the staff until all are silenced.</summary>
    internal static CommanderIntent IssueArea(CampaignSim sim, CommandNode node, string targetClass, string region, string means, string losses, int hours, bool alongside = false,
        string launcherType = null, int salvoMin = 0, int salvoMax = 0)
    {
        if (Coop.Theaters.ForeignNode(sim.State, node) is string notYours) { Coop.CoopGame.Say(notYours); return null; }
        var state = sim.State;
        var addon = AddonState.For(state);
        bool hunt = targetClass == "Launchers" && salvoMax > 0;
        if (hunt)
        {
            // Stands beside the commander's other orders; it only replaces their earlier one against the same launchers.
            foreach (var old in addon.Intents.Where(x => x.IsHunt && x.Status == "Active" && x.NodeId == node.Id && x.LauncherType == launcherType && x.Region == region).ToList())
                Close(sim, old, "Cancelled", "superseded by new orders");
        }
        else if (!alongside) Release(sim, addon, node);
        double now = MissileWar.Hour(state);
        var intent = new CommanderIntent
        { CoopFor = Coop.Theaters.Tag(state),
            Id = addon.NewId(), NodeId = node.Id, SideId = state.PlayerSideId,
            CommanderName = node.Level == CommandLevel.Theatre ? "Joint fires cell" : Who(state, node),
            Aim = "Area", TargetClass = targetClass, Region = region, Means = means, ObjectiveKind = "area",
            ObjectiveName = AreaIntents.RegionNames[Math.Max(0, Array.IndexOf(AreaIntents.Regions, region))],
            LossTolerance = losses, IssuedHour = now, DeadlineHour = now + hours,
            LauncherType = targetClass == "Launchers" ? launcherType : null, SalvoMin = hunt ? salvoMin : 0, SalvoMax = hunt ? salvoMax : 0,
        };
        intent.Targets.AddRange(AreaIntents.Find(sim, addon, intent));
        intent.TargetsFound = intent.Targets.Count;
        if (hunt) foreach (var id in intent.Targets) intent.LastStruck["seen:" + id] = 0;
        var first = intent.Targets.Select(id => state.Base(id)).FirstOrDefault(b => b != null);
        if (first != null) { var p = state.Position(first); intent.ObjectiveLat = p.Lat; intent.ObjectiveLon = p.Lon; }
        Judgement.Apply(sim, node, intent);
        intent.Plan.AddRange(AreaIntents.PlanFor(sim, addon, intent));
        addon.Intents.Add(intent);
        if (!hunt && node.Steering.Stance == Stance.Defend)
            state.Command.PlayerSets(node, "stance", s => s.Stance = Stance.Hold);
        Tell(sim, intent, $"orders received: {Describe(intent)}. Plan: {string.Join(" ", intent.Plan)}" + Remarks(intent), MessageLevel.Notice);
        try { sim.AI.Replan(node); } catch { }
        return intent;
    }

    internal static string Remarks(CommanderIntent i) => i.Remarks.Count == 0 ? "" : " " + string.Join(" ", i.Remarks);

    internal static void Cancel(CampaignSim sim, CommanderIntent intent) => Close(sim, intent, "Cancelled", "orders withdrawn");

    internal static string Describe(CommanderIntent i)
    {
        if (i.IsArea) return AreaIntents.Describe(i);
        if (i.IsStaff) return Staff.StaffIntents.Describe(i);
        string aim = AimNames[Math.Max(0, Array.IndexOf(Aims, i.Aim))].ToLowerInvariant();
        return $"{aim} at {i.ObjectiveName}, {i.LossTolerance.ToLowerInvariant()} losses acceptable";
    }

    private static IEnumerable<string> PlanFor(CampaignSim sim, AddonState addon, CommanderIntent i)
    {
        var data = MissileData.For(sim.State.Definition.FilePath);
        int batteries = addon.Batteries.Count(b => !b.Destroyed && b.BaseId == i.ObjectiveId);
        bool missiles = data != null && MissilesInReach(sim, addon, data, i) > 0;
        int step = 1;
        if (i.Aim == "Suppress")
        {
            if (batteries > 0 && missiles) yield return $"{step++}. Missile strikes on its {batteries} air-defence batteries.";
            else if (batteries > 0) yield return $"{step++}. No missiles in reach: stand-off air strikes on its defences.";
            yield return $"{step++}. Air strikes on the base once its defences are down.";
        }
        else if (i.Aim == "Missiles")
        {
            yield return missiles ? $"{step++}. Missile strikes from the brigades in reach, every 12 h." : $"{step++}. No brigade has it in reach: nothing to fire until one does.";
        }
        else
        {
            if (missiles) yield return $"{step++}. Open with a missile strike.";
            yield return $"{step++}. Air strikes from the bases and carriers under my command, " + Pace(i.LossTolerance) + ".";
        }
        yield return $"{step}. Report when " + Goal(i) + ".";
    }

    private static string Pace(string losses) => losses == "High" ? "pressed hard, several raids at a time"
        : losses == "Moderate" ? "a raid every few hours" : "one well-escorted raid at a time";

    private static string Goal(CommanderIntent i) => i.Aim == "Shipping" ? "no ships are left in port"
        : i.Aim == "Suppress" ? "its air defences are out and the runway is closed"
        : "its runway is out for a day or more";

    // -------- each commander pass (every half hour) --------

    internal static void Pass(CampaignSim sim)
    {
        var state = sim.State;
        if (!AddonState.TryGet(state, out var addon) || addon.Intents.Count == 0) return;
        double now = MissileWar.Hour(state);
        var data = MissileData.For(state.Definition.FilePath);
        bool rigidSkip = Staff.CommanderEffects.Rigid() && ((int)Math.Floor(now * 2)) % 2 == 1;
        foreach (var i in addon.Intents.Where(x => x.Status == "Active").ToList())
        {
            using var turn = Coop.Theaters.For(i.CoopFor);
            if (rigidSkip && state.IsPlayerSide(i.SideId) && (i.IsStaff || i.IsArea) && now <= i.DeadlineHour) continue;
            var node = state.Command.Node(i.NodeId);
            if (node == null) { Close(sim, i, "Cancelled", "the command no longer exists"); continue; }
            if (i.IsStaff)
            {
                if (now > i.DeadlineHour) { Close(sim, i, "Done", "time is up: " + Staff.StaffIntents.Progress(i)); continue; }
                Staff.StaffIntents.Pass(sim, addon, data, i, now);
                SetDoing(state, i, $"Intent: {Describe(i)}; {Staff.StaffIntents.Progress(i)}; {Math.Max(0, i.DeadlineHour - now):0} h left.");
                continue;
            }
            if (i.IsArea)
            {
                AreaIntents.Pass(sim, addon, data, i, now);
                int done = i.Silenced.Count;
                if (i.IsHunt)
                {
                    if (now > i.DeadlineHour) Close(sim, i, "Done", "time is up: " + AreaIntents.HuntProgress(i));
                    else if (ActiveFor(addon, i.NodeId) == i) SetDoing(state, i, $"Intent: {Describe(i)}; {AreaIntents.HuntProgress(i)}.");
                    continue;
                }
                if (i.TargetsFound > 0 && i.Targets.Count == 0) { Close(sim, i, "Done", $"all {done} target(s) silenced"); continue; }
                if (now > i.DeadlineHour) { Close(sim, i, done > 0 ? "Done" : "Failed", $"time is up: {done} of {i.TargetsFound} target(s) silenced"); continue; }
                SetDoing(state, i, $"Intent: {Describe(i)}; {done} of {i.TargetsFound} silenced, {i.Targets.Count} to go; "
                             + $"{i.Sorties} raid(s), {i.MissilesFired} missile(s); {Math.Max(0, i.DeadlineHour - now):0} h left.");
                continue;
            }
            if (state.OwnerOf(i.ObjectiveId) == i.SideId) { Close(sim, i, "Done", $"{i.ObjectiveName} is ours"); continue; }
            if (Achieved(state, addon, i)) { Close(sim, i, "Done", Goal(i).Replace("no ships are left", "no ships left").Replace("is out", "is out")); continue; }
            if (now > i.DeadlineHour) { Close(sim, i, "Failed", "the time allowed has run out"); continue; }

            // Missile phase.
            if (data != null) FireMissiles(sim, addon, data, i, now);
            else if (i.Phase == 0 && i.Aim != "Missiles") i.Phase = 1; // a campaign without missile brigades

            SetDoing(state, i, $"Intent: {Describe(i)}; phase {Math.Min(i.Plan.Count, i.Phase + 1)} of {i.Plan.Count}; "
                         + $"{i.Sorties} raid(s), {i.MissilesFired} missile(s); {Math.Max(0, i.DeadlineHour - now):0} h left.");
        }
    }

    private static void FireMissiles(CampaignSim sim, AddonState addon, MissileData data, CommanderIntent i, double now)
    {
        var target = new Geo(i.ObjectiveLat, i.ObjectiveLon);
        if (addon.Salvos.Any(s => s.TargetId == i.ObjectiveId && s.Side == i.SideId)) return; // let the last one land
        bool due = now - i.LastActionHour >= (i.Aim == "Missiles" ? 12 : 6);
        if (!due) return;

        int batteries = addon.Batteries.Count(b => !b.Destroyed && b.BaseId == i.ObjectiveId);
        if (i.Aim == "Suppress" && batteries == 0 && i.Phase == 0) { i.Phase = 1; return; }
        if ((i.Aim == "Strike" || i.Aim == "Shipping") && i.Phase > 0) return; // they open with one missile strike only
        int want;
        if (i.Aim == "Suppress") want = batteries > 0 ? 6 * batteries : 0;
        else if (i.Aim == "Shipping") want = sim.State.TaskForces.Where(t => t.PortId == i.ObjectiveId).Sum(t => t.Ships.Count) * 4;
        else want = 12;
        if (want <= 0) { if (i.Phase == 0) i.Phase = 1; return; }

        int fired = StrikeAi.Fire(sim, addon, data, i.SideId, "base", i.ObjectiveId, i.ObjectiveName, target, want,
            preferAntiShip: i.Aim == "Shipping", keepReserve: i.LossTolerance == "Low");
        if (fired > 0)
        {
            i.MissilesFired += fired;
            i.LastActionHour = now;
            i.Log.Add($"{fired} missiles fired at {i.ObjectiveName}.");
            if (i.Aim == "Strike" || i.Aim == "Shipping") i.Phase = 1;
        }
        else if (i.Phase == 0) i.Phase = 1; // nothing in reach: go straight to the air phase
    }

    private static int MissilesInReach(CampaignSim sim, AddonState addon, MissileData data, CommanderIntent i)
    {
        var target = new Geo(i.ObjectiveLat, i.ObjectiveLon);
        return data.Pools.Values.Where(p => p.Side == i.SideId).Sum(p => addon.Brigades
            .Where(b => !b.Destroyed && b.Side == i.SideId && Geo.Nm(new Geo(b.Lat, b.Lon), target) <= p.RangeNm)
            .Sum(b => b.Stock.TryGetValue(p.Id, out var r) ? r : 0));
    }

    private static bool Achieved(CampaignState state, AddonState addon, CommanderIntent i)
    {
        bool runwayOut = state.RunwayDamagedUntil.TryGetValue(i.ObjectiveId, out var until) && (until - state.Now).TotalHours >= 24;
        switch (i.Aim)
        {
            case "Shipping":
                return i.Sorties + i.MissilesFired > 0 && !state.TaskForces.Any(t => t.PortId == i.ObjectiveId && t.Ships.Count > 0);
            case "Suppress":
                return !addon.Batteries.Any(b => !b.Destroyed && b.BaseId == i.ObjectiveId) && runwayOut;
            default:
                return runwayOut;
        }
    }

    /// <summary>Whether the intent wants an air strike now (and from how many sources this hour), by aim, phase and loss tolerance.</summary>
    internal static bool WantsAirStrike(CampaignState state, CommanderIntent i)
    {
        if (i.Status != "Active" || i.Aim == "Missiles") return false;
        if (i.Aim == "Suppress" && i.Phase == 0) return false;
        double now = MissileWar.Hour(state);
        if (Math.Floor(now) != i.SortieHour) { i.SortieHour = Math.Floor(now); i.SortiesThisHour = 0; }
        if (i.IsArea)
        {
            // Area intents pace each target separately (AreaIntents.Gap); here only the raids per hour are capped.
            if (i.Means == "Missiles" || i.TargetClass == "Launchers") return false;
            int areaPerHour = i.LossTolerance == "High" ? 8 : i.LossTolerance == "Moderate" ? 4 : 2;
            return i.SortiesThisHour < areaPerHour;
        }
        int perHour = i.LossTolerance == "High" ? 3 : i.LossTolerance == "Moderate" ? 2 : 1;
        double gap = i.LossTolerance == "High" ? 4 : i.LossTolerance == "Moderate" ? 8 : 16;
        if (i.SortiesThisHour >= perHour) return false;
        if (i.SortiesThisHour == 0 && now - i.LastActionHour < gap && i.Sorties > 0) return false;
        return true;
    }

    internal static void OnStrikeLanded(CampaignSim sim, StrikeLanded e)
    {
        if (e?.Base == null || !AddonState.TryGet(sim.State, out var addon)) return;
        foreach (var a in addon.Intents.Where(x => x.Status == "Active" && x.IsArea && x.SideId == e.AttackerSideId && x.Targets.Contains(e.Base.id)))
        {
            a.LastStruck[e.Base.id] = MissileWar.Hour(sim.State);
            a.Log.Add($"Air strike on {e.Base.name}: {e.Done}");
        }
        foreach (var i in addon.Intents.Where(x => x.Status == "Active" && !x.IsArea && x.ObjectiveId == e.Base.id && x.SideId == e.AttackerSideId))
        {
            i.Log.Add($"Air strike landed: {e.Done}");
            if (i.Aim == "Suppress" && i.Phase == 0) i.Phase = 1;
        }
    }


    private static void SetDoing(CampaignState state, CommanderIntent i, string text)
    {
        foreach (var h in i.Holders())
        {
            var n = state.Command.Node(h);
            if (n == null || n.Level == CommandLevel.Theatre) continue;
            n.Doing = h == i.NodeId ? text : $"With {i.CommanderName}: " + text;
        }
    }

    /// <summary>Frees a commander for new orders: their own active intent is cancelled; one they joined, they leave.</summary>
    internal static void Release(CampaignSim sim, AddonState addon, CommandNode node)
    {
        foreach (var old in addon.Intents.Where(i => i.Status == "Active" && !i.IsHunt && i.HeldBy(node.Id)).ToList())
        {
            if (old.NodeId == node.Id) Close(sim, old, "Cancelled", "superseded by new orders");
            else Leave(sim, old, node);
        }
    }

    /// <summary>Another commander takes up an active intent: one plan, carried out by all its holders.</summary>
    internal static string Join(CampaignSim sim, CommanderIntent i, CommandNode node)
    {
        var state = sim.State;
        var addon = AddonState.For(state);
        if (i.Status != "Active") return "That intent is no longer active.";
        if (i.HeldBy(node.Id)) return "Already part of it.";
        if (i.Aim == "AirPatrols" || i.Aim == "AirPatrolsAll" || i.Aim == "Production") return "Only one commander can carry that out.";
        Release(sim, addon, node);
        i.Members.Add(node.Id);
        if (i.IsStaff) Staff.StaffIntents.ApplyTo(sim, node, i);
        else if (node.Steering.Stance == Stance.Defend) state.Command.PlayerSets(node, "stance", s => s.Stance = Stance.Hold);
        string who = Who(state, node);
        i.Log.Add($"{who} joined.");
        var msg = state.Tell(i.SideId, $"{who}: joining {i.CommanderName}'s intent: {Describe(i)}.", MessageKind.Fleet, MessageLevel.Notice, new GeoPoint(i.ObjectiveLat, i.ObjectiveLon));
        msg.Sent(node.Commander);
        try { sim.AI.Replan(node); } catch { }
        return null;
    }

    /// <summary>A member leaves a shared intent (the one who was given it cancels it instead).</summary>
    internal static void Leave(CampaignSim sim, CommanderIntent i, CommandNode node)
    {
        if (!i.Members.Remove(node.Id)) return;
        if (i.IsStaff) { try { Staff.StaffIntents.RestoreUnder(sim, i, node); } catch (Exception ex) { Plugin.Log.LogWarning("Restoring steering: " + ex.Message); } }
        node.Doing = null;
        i.Log.Add($"{Who(sim.State, node)} left.");
    }

    internal static void CloseFromStaff(CampaignSim sim, CommanderIntent i, string status, string why) => Close(sim, i, status, why);
    internal static void TellFromStaff(CampaignSim sim, CommanderIntent i, string text, MessageLevel level) => Tell(sim, i, text, level);

    private static void Close(CampaignSim sim, CommanderIntent i, string status, string why)
    {
        if (i.IsStaff) { try { Staff.StaffIntents.Restore(sim, i); } catch (Exception ex) { Plugin.Log.LogWarning("Restoring steering: " + ex.Message); } }
        i.Status = status;
        i.Note = why;
        foreach (var h in i.Holders()) { var hn = sim.State.Command.Node(h); if (hn != null) hn.Doing = null; }
        i.ClosedHour = MissileWar.Hour(sim.State);
        try { i.Report = AfterAction.Write(sim, i, status, why); }
        catch (Exception ex) { i.Report = $"{status}: {why}."; Plugin.Log.LogWarning("After-action report: " + ex.Message); }
        string head = status == "Done" ? "objective achieved" : status == "Failed" ? "objective NOT achieved" : "orders cancelled";
        Tell(sim, i, $"{head}. " + i.Report.Replace("\n", " "), status == "Failed" ? MessageLevel.Alert : MessageLevel.Notice);
    }

    private static void Tell(CampaignSim sim, CommanderIntent i, string text, MessageLevel level)
    {
        var state = sim.State;
        var node = state.Command.Node(i.NodeId);
        var msg = state.Tell(i.SideId, $"{i.CommanderName}: {text}", MessageKind.Fleet, level, new GeoPoint(i.ObjectiveLat, i.ObjectiveLon));
        if (node != null) msg.Sent(node.Commander);
    }

    internal static string WhoIs(CampaignState state, int nodeId) { var n = state.Command.Node(nodeId); return n == null ? "?" : Who(state, n); }

    private static string Who(CampaignState state, CommandNode node)
    {
        try { return Commanders.Who(state, node); } catch { return node.Commander ?? "Commander"; }
    }
}
