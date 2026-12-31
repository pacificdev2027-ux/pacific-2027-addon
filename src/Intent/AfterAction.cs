using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Intent;

/// <summary>The commander's after-action report when an intent ends: what was ordered, what was done, at what cost, what is left.</summary>
internal static class AfterAction
{
    internal static string Write(CampaignSim sim, CommanderIntent i, string status, string why)
    {
        var state = sim.State;
        var addon = AddonState.For(state);
        double now = MissileWar.Hour(state);
        var node = state.Command.Node(i.NodeId);
        var lines = new List<string>
        {
            $"AFTER-ACTION REPORT — {i.CommanderName}",
            $"Ordered: {Intents.Describe(i)}" + (i.PlayerLosses != null && i.PlayerLosses != i.LossTolerance ? $" (you ordered {i.PlayerLosses.ToLowerInvariant()} losses)" : "") + ".",
            $"Outcome: {Head(status)} after {Math.Max(0, now - i.IssuedHour):0} h — {why}.",
        };

        var done = new List<string>();
        if (i.MissilesFired > 0) done.Add($"{i.MissilesFired} missiles fired");
        if (i.Sorties > 0) done.Add($"{i.Sorties} air raid(s) flown");
        foreach (var (key, label) in new[] { ("groups", "group(s) sent"), ("airlifts", "airlift(s)"), ("convoys", "convoy(s) bought"), ("priorities", "supply priority raise(s)"), ("changes", "production change(s)") })
            if (i.Tally.TryGetValue(key, out var n) && n > 0) done.Add($"{n} {label}");
        lines.Add("Done: " + (done.Count == 0 ? "nothing could be done" : string.Join(", ", done)) + ".");

        if (i.IsArea)
        {
            lines.Add($"Targets: {i.Silenced.Count} of {i.TargetsFound} {(i.IsHunt ? "brigade(s) spotted destroyed" : "silenced")}" +
                      (i.Silenced.Count > 0 ? ": " + string.Join(", ", i.Silenced.Take(10).Select(id => AreaIntents.TargetName(sim, addon, id))) + (i.Silenced.Count > 10 ? ", ..." : "") : "") + ".");
            if (i.Targets.Count > 0)
                lines.Add("Still to do: " + string.Join(", ", i.Targets.Take(10).Select(id => AreaIntents.TargetName(sim, addon, id))) + (i.Targets.Count > 10 ? ", ..." : "") + ".");
        }
        else if (!i.IsStaff && i.ObjectiveId != null)
        {
            var b = state.Base(i.ObjectiveId);
            if (b != null)
            {
                state.RunwayDamagedUntil.TryGetValue(b.id, out var until);
                double runway = (until - state.Now).TotalHours;
                int ships = state.TaskForces.Where(t => t.PortId == b.id).Sum(t => t.Ships.Count);
                lines.Add($"{b.name} now: " + (runway > 0 ? $"runway out for {runway:0} h" : "runway open") + $", {ships} ship(s) in port"
                          + $", {addon.Batteries.Count(x => !x.Destroyed && x.BaseId == b.id)} battery(ies) still up.");
            }
        }
        else if (i.IsStaff && i.Tally.TryGetValue("enemyNow", out var enemy))
            lines.Add($"In the area at the end: {enemy} enemy group(s), {(i.Tally.TryGetValue("oursNow", out var o) ? o : 0)} of ours.");

        if (node != null && i.Aim != "Supply" && i.Aim != "Production")
        {
            int aircraftNow = Judgement.AircraftUnder(sim, node);
            int change = aircraftNow - i.AircraftAtStart;
            lines.Add($"Aircraft under my command: {i.AircraftAtStart} → {aircraftNow}" + (change < 0 ? $" ({-change} fewer: losses and transfers)" : "") + ".");
        }
        if (i.Log.Count > 0) lines.Add("Last: " + i.Log.Last());
        return string.Join("\n", lines);
    }

    private static string Head(string status) => status == "Done" ? "achieved" : status == "Failed" ? "not achieved" : "cancelled";
}
