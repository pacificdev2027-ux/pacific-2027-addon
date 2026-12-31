using System;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Intent;

internal static class IntentPatches
{
    /// <summary>Every commander pass of the player's side: move intents along, then subscribe to strike results once per sim.</summary>
    [HarmonyPatch(typeof(Commander), nameof(Commander.Command))]
    internal static class CommandPatch
    {
        private static readonly ConditionalWeakTable<CampaignSim, object> Subscribed = new ConditionalWeakTable<CampaignSim, object>();

        static void Postfix(Commander __instance)
        {
            try
            {
                var sim = CampaignSession.Sim;
                if (sim == null || !Settings.CommanderIntent.Value || __instance != sim.AI.PlayerCommander) return;
                if (!Subscribed.TryGetValue(sim, out _))
                {
                    Subscribed.Add(sim, new object());
                    sim.Strikes.Landed += e => { try { Intents.OnStrikeLanded(sim, e); } catch { } };
                }
                Intents.Pass(sim);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Commander intent pass: " + ex.Message); }
        }
    }

    /// <summary>
    /// The core's commanders give a target "handed down" from above top priority when planning air strikes.
    /// While a commander holds an intent, their bases and carriers get its objective that way, so the core's
    /// own planner flies it (escorts, loadouts, SAM-aware sizing), paced by the intent's loss tolerance.
    /// </summary>
    [HarmonyPatch(typeof(Commander), "HandedStrikeOn")]
    internal static class HandedStrikePatch
    {
        static void Postfix(Commander __instance, CommandNode source, ref CommandNode striker, ref BaseDefinition target, ref AdmiraltyOperation __result)
        {
            try
            {
                if (__result != null || source == null || !Settings.CommanderIntent.Value) return;
                var sim = CampaignSession.Sim;
                if (sim == null || __instance != sim.AI.PlayerCommander || !AddonState.TryGet(sim.State, out var addon)) return;
                var tree = sim.State.Command;
                double now = MissileWar.Hour(sim.State);
                foreach (var i in addon.Intents.Where(x => x.Status == "Active"))
                {
                    var holder = i.Holders().Select(h => tree.Node(h)).FirstOrDefault(h => h != null && Commands(tree, h, source));
                    if (holder == null) continue;
                    if (!Intents.WantsAirStrike(sim.State, i)) continue;
                    var b = i.IsArea ? AreaIntents.NextAirTarget(sim, i, SourcePosition(sim.State, source), now) : sim.State.Base(i.ObjectiveId);
                    if (b == null) continue;
                    if (i.IsArea) i.LastStruck[b.id] = now;
                    striker = holder;
                    target = b;
                    __result = new AdmiraltyOperation { Id = -i.Id, SideId = i.SideId, Name = "Intent: " + Intents.Describe(i), Status = OrderStatus.Active };
                    i.SortiesThisHour++;
                    i.Sorties++;
                    i.LastActionHour = MissileWar.Hour(sim.State);
                    if (i.Phase == 0) i.Phase = 1;
                    return;
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Commander intent strike: " + ex.Message); }
        }
    }

    /// <summary>Whether <paramref name="holder"/> is <paramref name="source"/> or one of its superiors (up to the theatre).</summary>
    internal static bool Commands(CommandTree tree, CommandNode holder, CommandNode source)
    {
        for (var n = source; n != null; n = tree.Superior(n))
            if (n == holder) return true;
        return false;
    }

    private static DynamicCampaignMod.Core.Geo.GeoPoint? SourcePosition(CampaignState state, CommandNode source)
    {
        if (!string.IsNullOrEmpty(source.BaseId) && state.Base(source.BaseId) != null) return state.Position(state.Base(source.BaseId));
        var tf = state.TaskForces.FirstOrDefault(t => t.Id == source.MoverId);
        return tf == null ? (DynamicCampaignMod.Core.Geo.GeoPoint?)null : tf.Position;
    }

    /// <summary>
    /// The core plans no strike when the expected losses are too high. Under an intent with moderate or high loss
    /// tolerance, the commander strikes anyway: stand-off weapons first (moderate), or a full eight-aircraft raid (high).
    /// </summary>
    [HarmonyPatch(typeof(Commander), nameof(Commander.StrikePlanAgainst))]
    internal static class StrikePlanPatch
    {
        static void Postfix(Commander __instance, BaseDefinition field, ref (bool StandOffOnly, int Count)? __result)
        {
            try
            {
                if (__result.HasValue || field == null) return;
                var sim = CampaignSession.Sim;
                if (sim == null || __instance != sim.AI.PlayerCommander || !AddonState.TryGet(sim.State, out var addon)) return;
                var i = addon.Intents.FirstOrDefault(x => x.Status == "Active" && (x.ObjectiveId == field.id || x.IsArea && x.Targets.Contains(field.id)));
                if (i == null) return;
                if (i.LossTolerance == "High") __result = (false, 8);
                else if (i.LossTolerance == "Moderate") __result = (true, 6);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Commander intent losses: " + ex.Message); }
        }
    }
}
