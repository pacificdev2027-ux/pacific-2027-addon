using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Intent;

/// <summary>
/// How a commander takes an order. Their character changes how hard they press (aggressive and reckless commanders
/// accept more losses than ordered, cautious ones fewer), and they say what worries them: strong known defences
/// for a raid with low losses, nothing under them able to reach, no targets known yet, being outnumbered in a sea area.
/// They still carry the order out; the remarks come with their reply, so the player can change it.
/// </summary>
internal static class Judgement
{
    private static readonly string[] Levels = { "Low", "Moderate", "High" };

    internal static void Apply(CampaignSim sim, CommandNode node, CommanderIntent i)
    {
        var state = sim.State;
        i.PlayerLosses = i.LossTolerance;
        i.AircraftAtStart = AircraftUnder(sim, node);
        var person = node.Level == CommandLevel.Theatre ? null : SafePerson(state, node);
        var traits = person?.Traits?.ToList() ?? new List<string>();
        int step = 0;
        if (traits.Contains("aggressive")) step++;
        if (traits.Contains("reckless")) step++;
        if (traits.Contains("cautious")) step--;
        int at = Math.Max(0, Array.IndexOf(Levels, i.LossTolerance));
        int now = Math.Max(0, Math.Min(2, at + step));
        if (now != at && !i.IsHunt && i.Aim != "Supply" && i.Aim != "Production")
        {
            i.LossTolerance = Levels[now];
            string who = traits.Contains("cautious") ? "cautious" : traits.Contains("reckless") ? "reckless" : "aggressive";
            i.Remarks.Add(now > at
                ? $"Being {who}, I will press harder than ordered ({Levels[now].ToLowerInvariant()} losses)."
                : $"I will go carefully ({Levels[now].ToLowerInvariant()} losses rather than {Levels[at].ToLowerInvariant()}).");
        }

        var addon = AddonState.For(state);
        var data = MissileData.For(state.Definition.FilePath);
        if (i.IsArea) AreaConcerns(sim, addon, data, node, i);
        else if (i.IsStaff) StaffConcerns(sim, i);
        else PlaceConcerns(sim, addon, data, node, i);
    }

    private static void PlaceConcerns(CampaignSim sim, AddonState addon, MissileData data, CommandNode node, CommanderIntent i)
    {
        var state = sim.State;
        var b = state.Base(i.ObjectiveId);
        if (b == null) return;
        var seen = sim.Invasions.Known(i.SideId, b);
        int sams = (seen?.SamSites ?? 0) + addon.Batteries.Count(x => !x.Destroyed && x.BaseId == b.id && Satellites.Known(state, addon, i.SideId, b, MissileWar.Hour(state)));
        bool missiles = data != null && MissilesInReach(addon, data, i.SideId, new Geo(i.ObjectiveLat, i.ObjectiveLon)) > 0;
        int sources = AirSourcesInReach(sim, node, state.Position(b));
        if (sources == 0 && !missiles)
            i.Remarks.Add($"Concern: nothing under my command can reach {b.name}. Give this to a commander with bases or carriers in range.");
        else if (sources == 0 && i.Aim != "Missiles")
            i.Remarks.Add($"Concern: no aircraft of mine can reach {b.name}; it will be missiles only.");
        if (sams >= 3 && i.Aim == "Strike" && i.LossTolerance == "Low")
            i.Remarks.Add($"I recommend against a plain raid: {sams} air-defence sites known at {b.name}. Suppress them first, or accept more losses.");
        else if (sams >= 3 && i.Aim == "Strike")
            i.Remarks.Add($"{sams} air-defence sites known at {b.name}: expect losses.");
    }

    private static void AreaConcerns(CampaignSim sim, AddonState addon, MissileData data, CommandNode node, CommanderIntent i)
    {
        if (i.Targets.Count == 0)
            i.Remarks.Add("No such targets known yet; I will strike them as we find them.");
        if (i.Means != "Air" && data != null && !data.Pools.Values.Any(p => p.Side == i.SideId && addon.Brigades.Any(b => !b.Destroyed && b.Side == i.SideId && b.Stock.TryGetValue(p.Id, out var r) && r > 0)))
            i.Remarks.Add("Concern: we have no missiles ready; " + (i.IsHunt ? "I will fire once they reload." : "it will be air raids only."));
        if (i.Means != "Missiles" && i.TargetClass != "Launchers" && AirSourcesInReach(sim, node, null) == 0)
            i.Remarks.Add("Concern: no bases or carriers under my command for air raids.");
    }

    private static void StaffConcerns(CampaignSim sim, CommanderIntent i)
    {
        var area = Areas.ById(i.AreaId);
        if (area == null || !Staff.StaffIntents.SeaAim(i.Aim)) return;
        var state = sim.State;
        int enemy = state.TaskForces.Where(t => t.AtSea && t.SideId != i.SideId && Areas.Inside(area, t.Position)).Sum(t => t.Ships.Count);
        int ours = state.TaskForces.Where(t => t.AtSea && t.SideId == i.SideId && Areas.Inside(area, t.Position)).Sum(t => t.Ships.Count);
        if (enemy > 0 && enemy > ours * 1.5)
            i.Remarks.Add($"Concern: {enemy} known enemy ships in {area.Name} against {ours} of ours. " +
                          (i.Aim == "Intercept" ? "I recommend closing the area with patrols until we are stronger." : "Reinforce, or expect losses."));
    }

    internal static int AircraftUnder(CampaignSim sim, CommandNode node)
    {
        var state = sim.State;
        if (node.Level == CommandLevel.Theatre) return state.Squadrons.Where(q => q.SideId == state.PlayerSideId).Sum(q => q.Airframes.Count);
        var bases = Subtree(state.Command, node).Where(n => !string.IsNullOrEmpty(n.BaseId)).Select(n => n.BaseId).ToHashSet();
        return state.Squadrons.Where(q => bases.Contains(q.BaseId)).Sum(q => q.Airframes.Count);
    }

    private static int AirSourcesInReach(CampaignSim sim, CommandNode node, GeoPoint? target)
    {
        var state = sim.State;
        int n = 0;
        foreach (var c in Subtree(state.Command, node))
        {
            GeoPoint? at = null;
            if (!string.IsNullOrEmpty(c.BaseId) && state.Base(c.BaseId) != null && state.Squadrons.Any(q => q.BaseId == c.BaseId && q.Airframes.Count > 0))
                at = state.Position(state.Base(c.BaseId));
            var tf = state.TaskForces.FirstOrDefault(t => t.Id == c.MoverId);
            if (tf != null && tf.Ships.Any(h => h.Wing != null)) at = tf.AtSea ? tf.Position : state.Position(state.Base(tf.PortId));
            if (at.HasValue && (!target.HasValue || GeoPoint.DistanceNm(at.Value, target.Value) <= 700)) n++;
        }
        return n;
    }

    private static IEnumerable<CommandNode> Subtree(CommandTree tree, CommandNode root)
    {
        yield return root;
        foreach (var c in tree.Children(root))
            foreach (var n in Subtree(tree, c)) yield return n;
    }

    private static int MissilesInReach(AddonState addon, MissileData data, string side, Geo target) =>
        data.Pools.Values.Where(p => p.Side == side).Sum(p => addon.Brigades
            .Where(b => !b.Destroyed && b.Side == side && Geo.Nm(new Geo(b.Lat, b.Lon), target) <= p.RangeNm)
            .Sum(b => b.Stock.TryGetValue(p.Id, out var r) ? r : 0));

    private static CommanderPerson SafePerson(CampaignState state, CommandNode node)
    {
        try { return Commanders.PersonOf(state, node); } catch { return null; }
    }
}
