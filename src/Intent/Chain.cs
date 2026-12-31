using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.State;
using Pacific2027.State;

namespace Pacific2027.Intent;

/// <summary>
/// Orders flow down the chain of command: an intent given to the theatre (or a fleet, sector, front or area) is in force
/// for every commander under it, in its area if it has one. A more specific order - one given lower down, or to a single
/// base or group - takes priority wherever the two conflict.
/// </summary>
internal static class Chain
{
    private static readonly HashSet<string> NotOrders = new HashSet<string> { "Production", "Supply" };

    internal static int Depth(CommandTree tree, CommandNode n)
    {
        int d = 0;
        for (var p = tree.Superior(n); p != null && d < 20; p = tree.Superior(p)) d++;
        return d;
    }

    /// <summary>True when <paramref name="holder"/> is above <paramref name="node"/> (the theatre is above everyone).</summary>
    internal static bool Above(CommandTree tree, CommandNode holder, CommandNode node) =>
        holder != null && node != null && holder != node && (holder.Level == CommandLevel.Theatre || IntentPatches.Commands(tree, holder, node));

    internal static GeoPoint? PositionOf(CampaignState state, CommandNode n)
    {
        if (!string.IsNullOrEmpty(n.BaseId) && state.Base(n.BaseId) is var b && b != null) return state.Position(b);
        var tf = state.TaskForces.FirstOrDefault(t => t.Id == n.MoverId);
        return tf?.Position;
    }

    internal static bool InScope(CommanderIntent i, GeoPoint? at)
    {
        var area = Areas.ById(i.ScopeAreaId);
        return area == null || at.HasValue && Areas.Near(area, at.Value, 120);
    }

    /// <summary>Active orders from commanders above <paramref name="node"/> that reach it, nearest superior first.</summary>
    internal static List<CommanderIntent> Inherited(CampaignState state, AddonState addon, CommandNode node)
    {
        var tree = state.Command;
        var at = PositionOf(state, node);
        return addon.Intents
            .Where(i => i.Status == "Active" && i.SideId == state.PlayerSideId && !i.HeldBy(node.Id) && !NotOrders.Contains(i.Aim))
            .Where(i => i.Holders().Any(h => Above(tree, tree.Node(h), node)) && InScope(i, at))
            .OrderByDescending(i => i.Holders().Max(h => tree.Node(h) is CommandNode hn ? Depth(tree, hn) : -1))
            .ThenByDescending(i => i.IssuedHour)
            .ToList();
    }

    /// <summary>How specific a standing air order is for one base or group: a direct order beats any wider one, and a lower
    /// commander's beats a higher one's (an area-limited order a little more than the same commander's open one).</summary>
    private static int Specificity(CommandTree tree, CommanderIntent i)
    {
        if (i.Aim == "AirPatrols") return 1000;
        var n = tree.Node(i.NodeId);
        return (n == null ? 0 : Depth(tree, n) * 2) + (i.ScopeAreaId != null ? 1 : 0);
    }

    /// <summary>True when another active standing-air order covers this base more specifically (or as specifically, but later).</summary>
    internal static bool BaseTakenBy(CampaignState state, AddonState addon, CommanderIntent i, string baseId)
    {
        var tree = state.Command;
        var b = state.Base(baseId);
        if (b == null) return false;
        var at = state.Position(b);
        var bn = tree.NodeOfBase(baseId);
        int mine = Specificity(tree, i);
        return addon.Intents.Any(x => x != i && x.Status == "Active" && x.SideId == i.SideId
            && (x.Aim == "AirPatrols" && x.ObjectiveKind != "group" && x.ObjectiveId == baseId
                || x.Aim == "AirPatrolsAll" && tree.Node(x.NodeId) is CommandNode xn && (xn.Level == CommandLevel.Theatre || bn != null && IntentPatches.Commands(tree, xn, bn)) && InScope(x, at))
            && (Specificity(tree, x) > mine || Specificity(tree, x) == mine && x.IssuedHour > i.IssuedHour));
    }

    internal static bool GroupTakenBy(CampaignState state, AddonState addon, CommanderIntent i, TaskForce tf)
    {
        var tree = state.Command;
        var tn = tree.Nodes.FirstOrDefault(n => n.MoverId == tf.Id);
        int mine = Specificity(tree, i);
        return addon.Intents.Any(x => x != i && x.Status == "Active" && x.SideId == i.SideId
            && (x.Aim == "AirPatrols" && x.ObjectiveKind == "group" && x.ObjectiveId == tf.Id.ToString()
                || x.Aim == "AirPatrolsAll" && tree.Node(x.NodeId) is CommandNode xn && (xn.Level == CommandLevel.Theatre || tn != null && IntentPatches.Commands(tree, xn, tn)) && InScope(x, tf.Position))
            && (Specificity(tree, x) > mine || Specificity(tree, x) == mine && x.IssuedHour > i.IssuedHour));
    }

    private static readonly HashSet<string> FleetTasks = new HashSet<string> { "HuntSubs", "Intercept", "CloseArea", "Protect", "Withdraw" };

    /// <summary>A group whose own commander, or one between it and the order's holder, has a fleet task of its own keeps it.</summary>
    internal static bool GroupHasOwnTask(CampaignState state, AddonState addon, CommanderIntent i, CommandNode groupNode)
    {
        var tree = state.Command;
        var holder = tree.Node(i.NodeId);
        int top = holder == null ? -1 : Depth(tree, holder);
        var at = PositionOf(state, groupNode);
        return addon.Intents.Any(x => x != i && x.Status == "Active" && x.SideId == i.SideId && FleetTasks.Contains(x.Aim) && InScope(x, at)
            && x.Holders().Any(h => tree.Node(h) is CommandNode hn && (hn == groupNode || IntentPatches.Commands(tree, hn, groupNode)) && Depth(tree, hn) > top));
    }
}
