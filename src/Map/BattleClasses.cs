using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Contact;
using HarmonyLib;

namespace Pacific2027.Map;

/// <summary>
/// The battle window says which classes are in the fight: our groups and those that can join always
/// ("Virginia-class SSN", "2 × Arleigh Burke-class (Flight IIA)"), the enemy's only as far as our side has identified them.
/// Our flights say what they still carry ("8 × AIM-424, 8 × AIM-120D3").
/// </summary>
internal static class BattleClasses
{
    internal static string Classes(IEnumerable<string> unitInis)
    {
        var sim = CampaignSession.Sim;
        if (sim == null) return null;
        var groups = unitInis.Where(u => !string.IsNullOrEmpty(u)).GroupBy(u => u).Select(g =>
        {
            string name;
            try { name = sim.Catalog.DisplayName(g.Key); } catch { name = null; }
            if (string.IsNullOrEmpty(name)) name = g.Key;
            return g.Count() > 1 ? $"{g.Count()} × {name}" : name;
        }).ToList();
        if (groups.Count == 0) return null;
        return groups.Count > 4 ? string.Join(", ", groups.Take(4)) + $", +{groups.Count - 4} more" : string.Join(", ", groups);
    }

    /// <summary>What a flight still carries, the longest-ranged first; without weapons, what it flies for ("AEW"), or that it is out of them.</summary>
    internal static string Carries(Flight flight)
    {
        var catalog = CampaignSession.Sim?.Catalog;
        if (catalog == null) return null;
        var left = flight.Weapons.Where(w => w.Value > 0).ToList();
        if (left.Count == 0) return flight.Weapons.Count > 0 ? "no weapons left" : string.IsNullOrEmpty(flight.LoadoutName) ? null : DynamicCampaignMod.Core.Sim.Refits.LoadoutName(flight.LoadoutName);
        return string.Join(", ", left.OrderByDescending(w => catalog.Weapon(w.Key).RangeNm)
            .Select(w => (Name: Missiles.MissileWar.AmmoName(CampaignSession.Sim, w.Key), w.Value))
            .GroupBy(w => w.Name).Select(g => $"{g.Sum(w => w.Value)} × {g.Key}"));
    }

    /// <summary>The task force window's header names its classes: "· 3 ships: Arleigh Burke-class (Flight IIA), 2 × ...".</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.UI.Details.TaskForceDetailsViewModel), nameof(DynamicCampaignMod.UI.Details.TaskForceDetailsViewModel.Refresh))]
    internal static class TaskForceHeaderPatch
    {
        static void Postfix(DynamicCampaignMod.UI.Details.TaskForceDetailsViewModel __instance)
        {
            try
            {
                var tf = __instance.TaskForce;
                if (tf == null || tf.Ships.Count == 0) return;
                string classes = Classes(tf.Ships.Select(s => s.UnitIni));
                if (classes == null) return;
                string text = $" · {tf.Ships.Count} ship{(tf.Ships.Count == 1 ? "" : "s")}: {classes}";
                if (__instance.ShipCount != text) AccessTools.Property(__instance.GetType(), "ShipCount").SetValue(__instance, text);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Task force classes: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(DeploymentViewModel), "OurSummary")]
    internal static class OurSummaryPatch
    {
        static void Postfix(Mover mover, ref string __result)
        {
            try
            {
                if (mover is TaskForce tf && Classes(tf.Ships.Select(s => s.UnitIni)) is string c) __result = c + " · " + __result;
                if (mover is Flight flight && Carries(flight) is string load) __result += " · " + load;
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(DeploymentViewModel), "Describe")]
    internal static class DescribePatch
    {
        static void Postfix(Mover mover, ref string __result)
        {
            try
            {
                if (mover is TaskForce tf && Classes(tf.Ships.Select(s => s.UnitIni)) is string c) __result = __result + ": " + c;
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(DeploymentViewModel), "DescribeSeen")]
    internal static class DescribeSeenPatch
    {
        static void Postfix(DynamicCampaignMod.Core.State.Contact contact, ref string __result)
        {
            try
            {
                // Only what our side has identified (the contact's unit list); unidentified contacts stay as they are.
                if (contact?.Units != null && contact.Units.Count > 0 && contact.Kind != ContactKind.Air && Classes(contact.Units) is string c)
                    __result = __result + ": " + c;
            }
            catch { }
        }
    }
}
