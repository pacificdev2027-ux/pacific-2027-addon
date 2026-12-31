using System;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.Intent;
using Pacific2027.State;

namespace Pacific2027.Staff;

/// <summary>
/// At the start of a campaign no group of ours sits idle: each warship group without a mission is handed to its
/// commander (who plans for it at once), and any still idle after that gets a first mission of its own: submarines hunt
/// in the nearest sea area, surface groups patrol it, carrier groups stay with their commander's plan. Runs once per
/// campaign; groups the player puts under direct control later are left alone.
/// </summary>
internal static class InitialOrders
{
    internal static void Give(CampaignSim sim)
    {
        try
        {
            var state = sim.State;
            var addon = AddonState.For(state);
            if (addon.InitialOrders || state.Command == null) return;
            addon.InitialOrders = true;
            // Only for a campaign that has just begun: a save played on keeps the player's own arrangements.
            if ((state.Now - state.Definition.start).TotalHours > 24) return;
            var tree = state.Command;
            string me = state.PlayerSideId;
            int handed = 0, sent = 0;
            var groups = state.TaskForces.Where(t => t.SideId == me && t.Convoy == null && t.Mission == null && t.Ships.Count > 0).ToList();
            foreach (var tf in groups)
            {
                var node = tree.Nodes.FirstOrDefault(n => n.MoverId == tf.Id);
                if (node == null) continue;
                if (!tree.Automatic(node)) { tree.ReturnToAutomatic(node); handed++; }
                try { sim.AI.Replan(node); } catch { }
            }
            foreach (var tf in groups.Where(t => t.Mission == null))
            {
                if (StandingAir.Carriers(tf).Any()) continue; // carriers: their commander keeps them with the plan
                var at = tf.AtSea ? tf.Position : state.Position(state.Base(tf.PortId));
                var area = Areas.Nearest(at, sea: true);
                if (area == null) continue;
                bool subs = tf.Ships.All(h => { try { return sim.Catalog.IsSubmarine(h.UnitIni); } catch { return false; } });
                string refused = subs ? sim.Missions.Hunt(tf, area.Centre, 60, area.Polygon) : sim.Missions.Patrol(tf, area.Centre, 60, area.Polygon);
                if (refused == null) sent++;
            }
            if (handed + sent > 0)
                state.Tell(me, $"Opening orders: {handed} group(s) handed to their commanders, {sent} sent to patrol or hunt the nearest sea area. " +
                               "Tick Direct control on a group to run it yourself.", MessageKind.Fleet, MessageLevel.Notice, null);
            Plugin.Log.LogInfo($"Opening orders: {handed} handed to commanders, {sent} given a patrol or hunt.");
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Opening orders: " + ex.Message); }
    }
}
