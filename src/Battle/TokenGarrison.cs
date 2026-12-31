using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// When your landing takes an island that has no defenders left ashore, the core still puts every landing ship within
/// 20 nm "ashore consolidating" for 3 days, so the whole amphibious group is tied up holding an empty reef. With this on,
/// one battalion goes ashore to hold it (taken from one landing ship, made up again the next time that ship is in a port
/// of ours, as the core does for worn battalions) and the rest stay aboard, free to invade again at once.
/// Islands on a land front are left to the core, whose landing force goes on to fight there.
/// </summary>
internal static class TokenGarrison
{
    [ThreadStatic] private static bool _unopposed;

    internal static void MarkUnopposed() => _unopposed = true;

    [HarmonyPatch(typeof(Invasions), nameof(Invasions.TakeUnopposed))]
    internal static class Unopposed
    {
        static void Prefix() => _unopposed = true;
        static void Finalizer() => _unopposed = false;
    }

    [HarmonyPatch(typeof(Invasions), nameof(Invasions.Capture))]
    internal static class AfterCapture
    {
        static void Postfix(Invasions __instance, BaseDefinition target, string sideId, Invasions.FrontFall front, TaskForce landing)
        {
            if (!_unopposed) return;
            _unopposed = false;
            if (!Settings.TokenGarrison.Value) return;
            try
            {
                var state = __instance._state;
                if (front != null || landing == null || target == null || !state.IsPlayerSide(sideId)) return;
                if (!state.TaskForces.Contains(landing) || state.OwnerOf(target.id) != sideId) return;
                // The core's land front took the force ashore (its ships are empty): leave that alone.
                if (landing.Ships.Any(s => state.Fronts.EmptyShips.Any(e => e.ShipId == s.Id))) return;

                var locked = state.Consolidating.Where(c => c.BaseId == target.id).ToList();
                var lockedShips = new HashSet<int>(locked.Select(c => c.ShipId));
                foreach (var c in locked) state.Consolidating.Remove(c);
                string said = "ashore consolidating " + target.name;
                state.Messages.RemoveAll(m => m.SideId == sideId && m.At == state.Now && m.Text != null && m.Text.Contains(said));

                // One battalion off the ship carrying the most, its weakest one.
                var ship = landing.Ships.Where(s => __instance.BattalionsOf(s) > 0)
                                        .OrderByDescending(s => __instance.BattalionsOf(s)).FirstOrDefault();
                string held = "";
                if (ship != null)
                {
                    var worn = __instance.Worn(ship);
                    int n = __instance.BattalionsOf(ship);
                    var strengths = Enumerable.Range(0, n)
                        .Select(i => worn != null && i < worn.Strengths.Count ? worn.Strengths[i] : 1.0).ToList();
                    strengths.Remove(strengths.Min());
                    state.WornLifts.RemoveAll(w => w.ShipId == ship.Id);
                    var lift = new WornLift { ShipId = ship.Id };
                    lift.Strengths.AddRange(strengths.Select(s => Math.Round(s, 3)));
                    state.WornLifts.Add(lift);
                    held = $" ({ship.Name}'s, made up again in port)";
                }
                int aboard = landing.Ships.Sum(s => __instance.BattalionsOf(s));
                state.Tell(sideId, $"{landing.Name} leaves 1 battalion{held} to hold {target.name}; its other {aboard} battalion{(aboard == 1 ? "" : "s")} " +
                                   "stay aboard and can invade again at once.", MessageKind.Landing, MessageLevel.Notice, state.Position(target), landing.Id);
                Plugin.Log.LogInfo($"Token garrison: {landing.Name} holds {target.name} with 1 battalion; {aboard} stay aboard, " +
                                   $"consolidation lifted on {lockedShips.Count} ship(s).");
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Token garrison: " + ex); }
        }
    }
}
