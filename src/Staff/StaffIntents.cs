using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.Intent;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// Intents the staff carries out by steering the core's own commanders rather than by firing:
///  - HuntSubs / Intercept / CloseArea (a sea area): priorities and stance set on the commander, the area as the limit for
///    its task forces, and for HuntSubs / CloseArea some groups put on a hunt or patrol mission there;
///  - Protect (a land area): Defend stance on the commander and on the bases in the area (CAP and intercepts stay up);
///  - Supply (keep the places in an area supplied): supply priority raised and airlifts called as they run short;
///  - Production (keep munitions coming): production levels raised or cut by days of cover, emergency buys when short.
/// The previous steering is saved and put back when the intent ends.
/// </summary>
internal static class StaffIntents
{
    internal static readonly string[] Aims = { "HuntSubs", "Intercept", "CloseArea", "Protect", "ProtectBase", "AirPatrols", "AirPatrolsAll", "Withdraw", "Alert", "Supply", "Production" };
    internal static readonly string[] AimNames =
    {
        "Hunt submarines in a sea area", "Intercept enemy surface and amphibious groups", "Close a sea area or strait to the enemy",
        "Defend an area (bases, air cover)", "Defend this base", "Standing air patrols from this base", "Standing air patrols from every air base under this command", "Pull groups back to a port", "Keep aircraft armed on alert at this base", "Keep the places in an area supplied", "Keep munitions production up",
    };

    internal static bool SeaAim(string aim) => aim == "HuntSubs" || aim == "Intercept" || aim == "CloseArea";

    internal static string Describe(CommanderIntent i)
    {
        string aim = AimNames[Math.Max(0, Array.IndexOf(Aims, i.Aim))].ToLowerInvariant();
        string where = i.Aim == "Production" ? "" : i.Aim == "ProtectBase" ? $" ({i.ObjectiveName})" : $" ({Areas.ById(i.AreaId)?.Name ?? "everywhere"})";
        if (i.Aim == "ProtectBase") return $"defend {i.ObjectiveName}, {i.LossTolerance.ToLowerInvariant()} effort";
        if (i.Aim == "AirPatrols") return $"standing air patrols from {i.ObjectiveName} ({StandingAir.KindsText(i)}{StandingAir.RangeText(i)})" + (Areas.ById(i.AreaId) is Areas.Area a ? $" over {a.Name}" : "");
        if (i.Aim == "Alert") return $"keep {Math.Max(2, i.AlertCount)} aircraft armed on alert at {i.ObjectiveName} ({(i.PatrolKinds == "aa" ? "air-to-air" : "anti-ship")})";
        if (i.Aim == "Withdraw") return $"pull {WithdrawWhat(i)} back to {i.ObjectiveName}" + (Areas.ById(i.ScopeAreaId) is Areas.Area wa ? $" from {wa.Name}" : "");
        if (i.Aim == "AirPatrolsAll") return $"standing air patrols from every air base under {i.CommanderName} ({StandingAir.KindsText(i)}{StandingAir.RangeText(i)})";
        return $"{aim}{where}, {i.LossTolerance.ToLowerInvariant()} effort";
    }

    internal static CommanderIntent Issue(CampaignSim sim, CommandNode node, string aim, string areaId, string losses, int hours, string baseId = null, string kinds = null, int rangeNm = 0, string scopeAreaId = null, bool insideCover = false, bool alongside = false, string prefer = null, int alertCount = 0, int aswRangeNm = 0, bool aswCoastalOnly = false)
    {
        if (Coop.Theaters.ForeignNode(sim.State, node) is string notYours) { Coop.CoopGame.Say(notYours); return null; }
        if ((aim == "ProtectBase" || aim == "AirPatrols" || aim == "Alert") && baseId == null && !string.IsNullOrEmpty(node.BaseId)) baseId = node.BaseId;
        var state = sim.State;
        var addon = AddonState.For(state);
        if (!alongside) Intents.Release(sim, addon, node); // parts of one order stand together
        double now = MissileWar.Hour(state);
        var area = Areas.ById(areaId);
        var i = new CommanderIntent
        { CoopFor = Coop.Theaters.Tag(state),
            Id = addon.NewId(), NodeId = node.Id, SideId = state.PlayerSideId, Aim = aim, AreaId = areaId,
            CommanderName = node.Level == CommandLevel.Theatre ? (aim == "Supply" ? "Logistics staff" : aim == "Production" ? "Munitions board" : "Theatre staff") : Who(state, node),
            ObjectiveKind = "staff", ObjectiveName = area?.Name ?? "theatre", PatrolKinds = kinds, RangeNm = rangeNm, ScopeAreaId = scopeAreaId, InsideCover = insideCover, PreferAircraft = prefer, AlertCount = alertCount, AswRangeNm = aswRangeNm, AswCoastalOnly = aswCoastalOnly, LossTolerance = losses, IssuedHour = now, DeadlineHour = now + hours,
        };
        if (area != null) { var c = area.Centre; i.ObjectiveLat = c.Lat; i.ObjectiveLon = c.Lon; }
        var group = aim == "AirPatrols" && (baseId == null || baseId.StartsWith("tf:"))
            ? state.TaskForces.FirstOrDefault(t => baseId != null ? "tf:" + t.Id == baseId : t.Id == node.MoverId) : null;
        if (group != null && StandingAir.Carriers(group).Any())
        {
            i.ObjectiveKind = "group"; i.ObjectiveId = group.Id.ToString(); i.ObjectiveName = group.Name;
            i.ObjectiveLat = group.Position.Lat; i.ObjectiveLon = group.Position.Lon;
        }
        else if (aim == "Withdraw")
        {
            var port = state.Base(baseId);
            if (port == null) return null;
            var pp = state.Position(port);
            i.ObjectiveId = port.id; i.ObjectiveName = port.name; i.ObjectiveLat = pp.Lat; i.ObjectiveLon = pp.Lon;
        }
        else if (aim == "ProtectBase" || aim == "AirPatrols" || aim == "Alert")
        {
            var pb = state.Base(baseId);
            if (pb == null) return null;
            var p = state.Position(pb);
            i.ObjectiveId = pb.id; i.ObjectiveName = pb.name; i.ObjectiveLat = p.Lat; i.ObjectiveLon = p.Lon;
        }
        Judgement.Apply(sim, node, i);
        i.Plan.AddRange(Plan(i));
        addon.Intents.Add(i);
        Apply(sim, node, i, area);
        Intents.TellFromStaff(sim, i, $"orders received: {Describe(i)}. Plan: {string.Join(" ", i.Plan)}" + Intents.Remarks(i), MessageLevel.Notice);
        try { sim.AI.Replan(node); } catch { }
        return i;
    }

    private static IEnumerable<string> Plan(CommanderIntent i)
    {
        int groups = Groups(i);
        switch (i.Aim)
        {
            case "HuntSubs":
                yield return "1. Submarines first for every group under my command, the area as our hunting ground.";
                yield return $"2. Up to {groups} group(s) sent to hunt there; the rest chase contacts that come into it.";
                break;
            case "Intercept":
                yield return "1. Enemy surface and amphibious groups first, attack stance, carriers allowed forward.";
                yield return "2. Every group chases what enters the area; landings on our bases still come first.";
                break;
            case "CloseArea":
                yield return $"1. Up to {groups} group(s) put on patrol across it; anything entering is engaged.";
                yield return "2. Surface groups first, then submarines.";
                break;
            case "Protect":
                yield return "1. Defend stance: our bases in the area keep fighters on combat air patrol and intercept raids.";
                yield return "2. Naval groups guard the bases threatened from the sea; no offensive strikes from here.";
                break;
            case "AirPatrols":
            case "AirPatrolsAll":
                foreach (var line in StandingAir.Plan(i)) yield return line;
                break;
            case "Alert":
                yield return $"1. {Math.Max(2, i.AlertCount)} aircraft at {i.ObjectiveName} kept armed with {(i.PatrolKinds == "aa" ? "air-to-air" : "the heaviest anti-ship")} loads, ready to launch" + (i.PreferAircraft != null ? $" ({i.PreferAircraft.ToUpperInvariant()} first)" : "") + ".";
                yield return "2. Topped up as aircraft come back from maintenance; launch them yourself from Air Ops, or they go when the commander strikes.";
                break;
            case "Withdraw":
                yield return $"1. Every {WithdrawWhat(i)} under my command" + (Areas.ById(i.ScopeAreaId) is Areas.Area pa ? $" in or near {pa.Name}" : "") + $" sails for {i.ObjectiveName} and stays there.";
                yield return "2. Groups on a mission are recalled; any that cannot reach it put in at the nearest port of ours instead.";
                break;
            case "ProtectBase":
                yield return $"1. {i.ObjectiveName} goes to Defend: its fighters fly combat air patrol and meet every raid; no strikes from it.";
                yield return $"2. Up to {groups} naval group(s) guard it from the sea; its missile batteries engage everything inbound.";
                break;
            case "Supply":
                yield return "1. Every 2 h: places short of weapons or fuel get high supply priority.";
                yield return "2. If still short, an airlift is called in" + (i.LossTolerance == "Low" ? "" : i.LossTolerance == "High" ? " and a supply convoy bought for ports" : ", or a supply convoy bought when no airlift can go") + "; priority goes back down once stocks recover.";
                break;
            case "Production":
                yield return "1. Daily: production raised where stocks will last less than " + Low(i) + " days, cut back above " + High(i) + ".";
                yield return "2. Emergency buys when a line is under 3 days of cover (if we can afford it).";
                break;
        }
        yield return "Report at the end of the time allowed, and on anything important.";
    }

    private static int Groups(CommanderIntent i) => (i.LossTolerance == "High" ? 3 : i.LossTolerance == "Moderate" ? 2 : 1) + (i.Aim == "HuntSubs" ? CommanderEffects.ExtraHuntGroups() : 0);
    private static double Low(CommanderIntent i) => i.LossTolerance == "High" ? 20 : i.LossTolerance == "Moderate" ? 10 : 7;
    private static double High(CommanderIntent i) => i.LossTolerance == "High" ? 60 : i.LossTolerance == "Moderate" ? 30 : 21;

    internal static string WithdrawWhat(CommanderIntent i) => i.PatrolKinds == "surface" ? "surface group" : i.PatrolKinds == "subs" ? "submarine" : "group";

    /// <summary>Sends the groups in scope back to the port (once each; a group sent off again by you stays sent).</summary>
    private static void Withdraw(CampaignSim sim, CommanderIntent i)
    {
        var state = sim.State;
        var port = state.Base(i.ObjectiveId);
        var node = state.Command.Node(i.NodeId);
        if (port == null || node == null || state.OwnerOf(port.id) != i.SideId) return;
        var scope = Areas.ById(i.ScopeAreaId);
        foreach (var n in TaskForceNodes(state.Command, node))
        {
            var tf = state.TaskForces.FirstOrDefault(t => t.Id == n.MoverId);
            if (tf == null || tf.SideId != i.SideId || tf.Convoy != null) continue;
            // A group with a fleet task of its own (from its commander or one below this order's holder) keeps it.
            if (Intent.Chain.GroupHasOwnTask(state, AddonState.For(state), i, n)) continue;
            if (i.Tally.ContainsKey("sent:" + tf.Id))
            {
                // Kept there: a group its commander sends out again is called back (your own orders - direct control - stand).
                if (tf.PortId != port.id && state.Command.Automatic(n) && tf.Mission?.Kind != MissionKind.ReturnToPort && sim.Missions.ReturnToPort(tf, port) == null)
                    i.Log.Add($"{tf.Name} called back to {port.name}.");
                continue;
            }
            if (tf.PortId == port.id) { i.Tally["sent:" + tf.Id] = 1; continue; }
            var at = tf.AtSea ? tf.Position : state.Position(state.Base(tf.PortId));
            if (scope != null && !Areas.Near(scope, at, 120)) continue;
            bool sub = tf.Ships.All(h => { try { return sim.Catalog.IsSubmarine(h.UnitIni); } catch { return false; } });
            if (i.PatrolKinds == "surface" && sub || i.PatrolKinds == "subs" && !sub) continue;
            string refused = sim.Missions.ReturnToPort(tf, port);
            if (refused != null) refused = sim.Missions.ReturnToPort(tf);
            i.Tally["sent:" + tf.Id] = 1;
            if (refused == null) { Count(i, "groups"); i.Log.Add($"{tf.Name} sails for {port.name}."); }
            else i.Log.Add($"{tf.Name}: {refused}");
        }
    }

    // ------------- steering -------------

    private static void Apply(CampaignSim sim, CommandNode node, CommanderIntent i, Areas.Area area)
    {
        var state = sim.State;
        var tree = state.Command;
        switch (i.Aim)
        {
            case "HuntSubs":
                Steer(tree, node, i, Stance.Hold, new[] { CommandPriority.Submarines, CommandPriority.Surface, CommandPriority.Lanes, CommandPriority.Bases });
                foreach (var tf in TaskForceNodes(tree, node)) Limit(tree, tf, i, area, keepCarrierBack: null);
                SendGroups(sim, node, i, area, hunt: true);
                break;
            case "Intercept":
                Steer(tree, node, i, Stance.Attack, new[] { CommandPriority.Surface, CommandPriority.Lanes, CommandPriority.Submarines, CommandPriority.Bases });
                foreach (var tf in TaskForceNodes(tree, node)) Limit(tree, tf, i, area, keepCarrierBack: false);
                break;
            case "CloseArea":
                Steer(tree, node, i, Stance.Hold, new[] { CommandPriority.Surface, CommandPriority.Submarines, CommandPriority.Lanes, CommandPriority.Bases });
                foreach (var tf in TaskForceNodes(tree, node)) Limit(tree, tf, i, area, keepCarrierBack: null);
                SendGroups(sim, node, i, area, hunt: false);
                break;
            case "ProtectBase":
            {
                var pb = state.Base(i.ObjectiveId);
                if (pb == null) break;
                var bn = tree.NodeOfBase(pb.id);
                if (bn != null) Steer(tree, bn, i, Stance.Defend, new[] { CommandPriority.Bases, CommandPriority.Surface, CommandPriority.Submarines, CommandPriority.Lanes });
                GuardBase(sim, node, i, pb);
                break;
            }
            case "Protect":
                Steer(tree, node, i, Stance.Defend, new[] { CommandPriority.Bases, CommandPriority.Surface, CommandPriority.Submarines, CommandPriority.Lanes });
                if (area != null)
                    foreach (var b in state.Definition.bases.Where(b => state.OwnerOf(b.id) == i.SideId && Areas.Inside(area, state.Position(b))))
                    {
                        var bn = tree.NodeOfBase(b.id);
                        if (bn != null && bn != node) Steer(tree, bn, i, Stance.Defend, null);
                    }
                break;
        }
    }

    /// <summary>A commander who joins the intent steers their own command the same way.</summary>
    internal static void ApplyTo(CampaignSim sim, CommandNode node, CommanderIntent i) => Apply(sim, node, i, Areas.ById(i.AreaId));

    /// <summary>Gives back the steering saved for a member's command (the member and everything under it).</summary>
    internal static void RestoreUnder(CampaignSim sim, CommanderIntent i, CommandNode member)
    {
        var tree = sim.State.Command;
        var mine = i.Saved.Where(s => { var n = tree.Node(s.NodeId); return n != null && IntentPatches.Commands(tree, member, n); }).ToList();
        if (mine.Count == 0) return;
        var keep = i.Saved.Except(mine).ToList();
        i.Saved.Clear(); i.Saved.AddRange(mine);
        string aim = i.Aim; if (aim == "AirPatrols" || aim == "AirPatrolsAll") i.Aim = "_"; // never stand down the owner's patrols here
        try { Restore(sim, i); } finally { i.Aim = aim; i.Saved.Clear(); i.Saved.AddRange(keep); }
    }

    private static SavedSteering Save(CommandTree tree, CommandNode node, CommanderIntent i)
    {
        var s = i.Saved.FirstOrDefault(x => x.NodeId == node.Id);
        if (s != null) return s;
        s = new SavedSteering
        {
            NodeId = node.Id, Stance = node.Steering.Stance.ToString(),
            Priorities = node.Steering.Priorities?.Select(p => p.ToString()).ToList(),
            Limit = node.Steering.Limit?.Select(p => new[] { p.Lat, p.Lon }).ToList(),
            KeepCarrierBack = node.Steering.KeepCarrierBack,
        };
        foreach (var key in new[] { "stance", "priorities" })
            if (node.Locked != null && node.Locked.Contains(key)) s.WasLocked.Add(key);
        i.Saved.Add(s);
        return s;
    }

    private static void Steer(CommandTree tree, CommandNode node, CommanderIntent i, Stance stance, CommandPriority[] priorities)
    {
        if (Coop.Theaters.ForeignNode(DynamicCampaignMod.Game.Session.CampaignSession.Sim?.State, node) != null) return;
        Save(tree, node, i);
        tree.PlayerSets(node, "stance", st => st.Stance = stance);
        if (priorities != null) tree.PlayerSets(node, "priorities", st => st.Priorities = priorities.ToList());
    }

    private static void Limit(CommandTree tree, CommandNode tfNode, CommanderIntent i, Areas.Area area, bool? keepCarrierBack)
    {
        if (area == null || Coop.Theaters.ForeignNode(DynamicCampaignMod.Game.Session.CampaignSession.Sim?.State, tfNode) != null) return;
        Save(tree, tfNode, i);
        var poly = area.Polygon;
        if (DrawnAreas.Refused(poly) == null) tfNode.Steering.Limit = DrawnAreas.Continuous(poly);
        if (keepCarrierBack.HasValue) tfNode.Steering.KeepCarrierBack = keepCarrierBack.Value;
    }

    private static IEnumerable<CommandNode> TaskForceNodes(CommandTree tree, CommandNode root)
    {
        if (root.Level == CommandLevel.TaskForce) { yield return root; yield break; }
        foreach (var c in tree.Children(root))
            foreach (var n in TaskForceNodes(tree, c)) yield return n;
    }

    /// <summary>Puts the nearest free groups under the commander on a hunt / patrol mission over the area (they stay automatic).</summary>
    private static void SendGroups(CampaignSim sim, CommandNode node, CommanderIntent i, Areas.Area area, bool hunt)
    {
        if (area == null) return;
        var state = sim.State;
        var tree = state.Command;
        var centre = area.Centre;
        var free = TaskForceNodes(tree, node)
            .Select(n => (Node: n, Tf: state.TaskForces.FirstOrDefault(t => t.Id == n.MoverId)))
            .Where(x => x.Tf != null && x.Tf.Convoy == null && Coop.Theaters.Foreign(state, x.Tf) == null && x.Node.Work == null && tree.Automatic(x.Node)
                        && !x.Tf.Ships.Any(h => h.Wing != null))
            .OrderBy(x => GeoPoint.DistanceNm(x.Tf.AtSea ? x.Tf.Position : state.Position(state.Base(x.Tf.PortId)), centre))
            .Take(Groups(i)).ToList();
        foreach (var (n, tf) in free)
        {
            string refused = hunt ? sim.Missions.Hunt(tf, centre, 60, area.Polygon) : sim.Missions.Patrol(tf, centre, 60, area.Polygon);
            if (refused != null) { i.Log.Add($"{tf.Name}: {refused}"); continue; }
            CommandTree.HandOver(n, tf);
            if (!tree.Automatic(n)) tree.ReturnToAutomatic(n);
            Save(tree, n, i).GaveMission = true;
            i.Log.Add($"{tf.Name} sent to {(hunt ? "hunt" : "patrol")} {area.Name}.");
            Count(i, "groups");
        }
    }

    /// <summary>The nearest free automatic groups (under the commander, or any of ours near a base commander) guard the base.</summary>
    private static void GuardBase(CampaignSim sim, CommandNode node, CommanderIntent i, BaseDefinition b)
    {
        var state = sim.State;
        var tree = state.Command;
        var at = state.Position(b);
        var pool = node.Level == CommandLevel.Base || node.Level == CommandLevel.Theatre
            ? tree.Nodes.Where(n => n.Level == CommandLevel.TaskForce)
            : TaskForceNodes(tree, node);
        var free = pool
            .Select(n => (Node: n, Tf: state.TaskForces.FirstOrDefault(t => t.Id == n.MoverId)))
            .Where(x => x.Tf != null && x.Tf.SideId == i.SideId && x.Tf.Convoy == null && Coop.Theaters.Foreign(state, x.Tf) == null && x.Node.Work == null && tree.Automatic(x.Node))
            .Select(x => (x.Node, x.Tf, Nm: GeoPoint.DistanceNm(x.Tf.AtSea ? x.Tf.Position : state.Position(state.Base(x.Tf.PortId)), at)))
            .Where(x => x.Nm <= 600)
            .OrderBy(x => x.Nm).Take(Groups(i)).ToList();
        foreach (var (n, tf, _) in free)
        {
            string refused = sim.Missions.GuardBase(tf, b);
            if (refused != null) { i.Log.Add($"{tf.Name}: {refused}"); continue; }
            CommandTree.HandOver(n, tf);
            if (!tree.Automatic(n)) tree.ReturnToAutomatic(n);
            Save(tree, n, i).GaveMission = true;
            i.Log.Add($"{tf.Name} guards {b.name}.");
            Count(i, "groups");
        }
    }

    internal static void Restore(CampaignSim sim, CommanderIntent i)
    {
        if (i.Aim == "Alert") { try { StandingAir.StandDownAlert(sim, i); } catch (Exception ex) { Plugin.Log.LogWarning("Alert lines: " + ex.Message); } }
        if (i.Aim == "AirPatrols" || i.Aim == "AirPatrolsAll") { try { StandingAir.StandDown(sim, i); } catch (Exception ex) { Plugin.Log.LogWarning("Standing patrols: " + ex.Message); } }
        var state = sim.State;
        var tree = state.Command;
        foreach (var s in i.Saved)
        {
            var node = tree.Node(s.NodeId);
            if (node == null) continue;
            if (Enum.TryParse<Stance>(s.Stance, out var stance)) node.Steering.Stance = stance;
            node.Steering.Priorities = s.Priorities?.Select(p => Enum.TryParse<CommandPriority>(p, out var cp) ? cp : CommandPriority.Surface).ToList();
            node.Steering.Limit = s.Limit?.Select(p => new GeoPoint(p[0], p[1])).ToList();
            node.Steering.KeepCarrierBack = s.KeepCarrierBack;
            foreach (var key in new[] { "stance", "priorities" })
                if (!s.WasLocked.Contains(key)) tree.LetCommanderSteer(node, key);
            if (s.GaveMission)
            {
                var tf = state.TaskForces.FirstOrDefault(t => t.Id == node.MoverId);
                if (tf != null) tf.Mission = null;
                node.Work = null;
            }
        }
        i.Saved.Clear();
    }

    // ------------- each pass -------------

    internal static void Pass(CampaignSim sim, AddonState addon, MissileData data, CommanderIntent i, double now)
    {
        var state = sim.State;
        var area = Areas.ById(i.AreaId);
        switch (i.Aim)
        {
            case "AirPatrols":
                if (now - i.LastActionHour >= 0.5) { i.LastActionHour = now; StandingAir.Pass(sim, i, now); }
                break;
            case "AirPatrolsAll":
                if (now - i.LastActionHour >= 0.5) { i.LastActionHour = now; StandingAir.PassAll(sim, i, now); }
                break;
            case "Withdraw":
                if (now - i.LastActionHour >= 1) { i.LastActionHour = now; Withdraw(sim, i); }
                break;
            case "Alert":
                if (now - i.LastActionHour >= 1) { i.LastActionHour = now; StandingAir.PassAlert(sim, i); }
                break;
            case "Supply":
                if (now - i.LastActionHour >= 2) { i.LastActionHour = now; Supply(sim, i, area); }
                break;
            case "Production":
                if (data != null && now - i.LastActionHour >= 24)
                {
                    i.LastActionHour = now;
                    Production.Manage(addon, data, i.SideId, now, Low(i), High(i),
                        cost => Economy2027.TryPay(state, i.SideId, cost, "Emergency munitions buy"), line => { i.Log.Add(line); Count(i, "changes"); });
                }
                break;
            default:
                if (area != null)
                {
                    int enemy = state.TaskForces.Count(t => t.AtSea && t.SideId != i.SideId && Areas.Inside(area, t.Position));
                    int ours = state.TaskForces.Count(t => t.AtSea && t.SideId == i.SideId && Areas.Inside(area, t.Position));
                    i.Tally["enemyNow"] = enemy;
                    i.Tally["oursNow"] = ours;
                    if (enemy > 0 && !i.Tally.ContainsKey("warned"))
                    {
                        i.Tally["warned"] = 1;
                        Intents.TellFromStaff(sim, i, $"enemy group(s) in {area.Name}: {enemy}; engaging.", MessageLevel.Notice);
                    }
                    if (enemy == 0) i.Tally.Remove("warned");
                }
                break;
        }
    }

    private static void Supply(CampaignSim sim, CommanderIntent i, Areas.Area area)
    {
        var state = sim.State;
        foreach (var b in state.Definition.bases.Where(b => state.OwnerOf(b.id) == i.SideId && Coop.Theaters.ForeignBase(state, b.id) == null && (area == null || Areas.Inside(area, state.Position(b)))))
        {
            bool shortNow = sim.Supply.WeaponShort(b);
            string raisedKey = "raised:" + b.id;
            if (shortNow)
            {
                if (!i.Tally.ContainsKey(raisedKey))
                {
                    BaseOrders.PlayerSetsPriority(state, sim.Flow, b.id, SupplyPriority.High);
                    i.Tally[raisedKey] = 1;
                    Count(i, "priorities");
                    i.Log.Add($"{b.name}: supply priority raised.");
                }
                string lastKey = "airlift:" + b.id;
                i.Tally.TryGetValue(lastKey, out var last);
                double now = MissileWar.Hour(state);
                if (now - last >= (i.LossTolerance == "High" ? 6 : i.LossTolerance == "Moderate" ? 12 : 24))
                {
                    string refused = sim.Airlift.Request(i.SideId, b, out _);
                    if (refused == null) { i.Tally[lastKey] = (int)now; Count(i, "airlifts"); i.Log.Add($"{b.name}: airlift called in."); }
                    // Convoys: bought when an airlift cannot do it (moderate effort) or as well (high effort), one per place per 48 h.
                    string convoyKey = "convoy:" + b.id;
                    i.Tally.TryGetValue(convoyKey, out var lastConvoy);
                    bool wantConvoy = i.LossTolerance == "High" || (i.LossTolerance == "Moderate" && refused != null);
                    if (wantConvoy && now - lastConvoy >= 48 && Convoys2027.Quote(sim, b, out _).HasValue)
                    {
                        string no = Convoys2027.Buy(sim, i.SideId, b);
                        if (no == null) { i.Tally[convoyKey] = (int)now; Count(i, "convoys"); i.Log.Add($"{b.name}: supply convoy bought."); }
                    }
                }
            }
            else if (i.Tally.ContainsKey(raisedKey))
            {
                BaseOrders.PlayerSetsPriority(state, sim.Flow, b.id, SupplyPriority.Medium);
                i.Tally.Remove(raisedKey);
                i.Log.Add($"{b.name}: stocks recovered, priority back to normal.");
            }
        }
    }

    internal static string Progress(CommanderIntent i)
    {
        int Get(string k) => i.Tally.TryGetValue(k, out var v) ? v : 0;
        switch (i.Aim)
        {
            case "AirPatrols":
            case "AirPatrolsAll": return $"{Get("cap")} CAP, {Get("asw")} ASW and {Get("search")} search station(s) set up";
            case "Supply": return $"{Get("priorities")} priority raise(s), {Get("airlifts")} airlift(s), {Get("convoys")} convoy(s)";
            case "Production": return $"{Get("changes")} production change(s)";
            case "Withdraw": return $"{Get("groups")} group(s) sent back to {i.ObjectiveName}";
            case "Alert": return $"{Get("armed")} aircraft on alert";
            default: return $"{Get("groups")} group(s) sent; enemy groups in the area now: {Get("enemyNow")}, ours: {Get("oursNow")}";
        }
    }

    internal static void Count(CommanderIntent i, string key) { i.Tally.TryGetValue(key, out var n); i.Tally[key] = n + 1; }

    private static string Who(CampaignState state, CommandNode node)
    {
        try { return Commanders.Who(state, node); } catch { return node.Commander ?? "Commander"; }
    }
}
