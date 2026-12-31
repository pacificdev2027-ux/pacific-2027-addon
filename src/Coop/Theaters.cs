using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;
using Pacific2027.State;
using UnityEngine;

namespace Pacific2027.Coop;

/// <summary>
/// In co-op each player orders only the units of their own nations. This holds for what a player does here, never inside a step of the
/// campaign: that has to come out the same on every PC.
/// </summary>
internal static class Theaters
{
    private static Commands _commands; private static CampaignDefinition _read;
    private static readonly Dictionary<int, string> _groups = new Dictionary<int, string>(); private static int _frame = -1;
    internal static int InStep;
    /// <summary>Within a step: a staff order is being carried out for the player with these commands.</summary>
    internal static List<string> Acting;

    /// <summary>Written on a staff order: whose units and points it may use.</summary>
    internal static string Tag(CampaignState state) => Mine(state) is List<string> mine ? string.Join(",", mine) : null;

    internal static Turn For(string tag) => new Turn(CoopGame.Playing && !string.IsNullOrEmpty(tag) ? tag.Split(',').ToList() : null);

    internal readonly struct Turn : IDisposable
    {
        private readonly List<string> _before;
        internal Turn(List<string> commands) { _before = Acting; Acting = commands; }
        public void Dispose() => Acting = _before;
    }

    /// <summary>Why no staff order may be given to this commander, or null.</summary>
    internal static string ForeignNode(CampaignState state, CommandNode node)
    {
        if (node == null) return null;
        var tf = node.MoverId == 0 ? null : state.TaskForces.FirstOrDefault(t => t.Id == node.MoverId);
        if (tf != null) return Foreign(state, tf) is string a ? Text(state, tf.Name, a) : null;
        return !string.IsNullOrEmpty(node.BaseId) && ForeignBase(state, node.BaseId) is string b ? Text(state, state.Base(node.BaseId)?.name ?? node.BaseId, b) : null;
    }

    internal static string ForeignNation(CampaignState state, string nation)
    {
        if (nation == null || Mine(state) is not List<string> mine) return null;
        string owner = For(state.Definition).OfNation(nation); return mine.Contains(owner) ? null : owner;
    }

    /// <summary>Lends all ships of a group, or gives them back to their nation's command.</summary>
    internal static void Lend(CampaignState state, TaskForce tf, string to)
    {
        var c = For(state.Definition); var lent = AddonState.For(state).CoopLent;
        foreach (var ship in tf.Ships) if (to == null || c.OfNation(c.NationOf(ship, tf)) == to) lent.Remove(ship.Id); else lent[ship.Id] = to;
        _frame = -1;
    }

    internal static Commands For(CampaignDefinition def)
    {
        if (ReferenceEquals(def, _read)) return _commands;
        _read = def; _commands = null;
        try { _commands = Commands.Read(def, File.ReadAllText(def.FilePath)); if (_commands?.Wrong() is string wrong) { Plugin.Log.LogWarning("Co-op: \"coop\" block: " + wrong + ". All players command everything."); _commands = null; } }
        catch (Exception ex) { Plugin.Log.LogWarning("Co-op: the nations could not be read: " + ex.Message); }
        return _commands;
    }

    /// <summary>Host: gives each player (0 is the host) a share, and keeps the shares when the same number plays on.</summary>
    internal static void Seat(CampaignState state, IReadOnlyList<int> slots)
    {
        var addon = AddonState.For(state); var c = For(state.Definition); if (addon == null || c == null) return;
        GatePatches.Settle(state);
        OfficerRules.Reseat(addon.CoopOfficers, slots);
        if (addon.CoopSeats.Count == slots.Count && slots.All(addon.CoopSeats.ContainsKey)) return;
        // A guest who comes back has a new number: as many players as before keep their shares in order.
        var old = addon.CoopSeats.OrderBy(p => p.Key).Select(p => p.Value).ToList(); bool same = old.Count == slots.Count;
        addon.CoopSeats.Clear();
        for (int i = 0; i < slots.Count; i++) addon.CoopSeats[slots[i]] = same ? old[i] : i;
        GatePatches.Settle(state);
    }

    /// <summary>Host: everyone gets the share of the next player.</summary>
    internal static void Swap(CampaignState state)
    {
        var addon = AddonState.For(state); if (addon == null || addon.CoopSeats.Count < 2) return;
        foreach (var slot in addon.CoopSeats.Keys.ToList()) addon.CoopSeats[slot] = (addon.CoopSeats[slot] + 1) % addon.CoopSeats.Count;
    }

    private static List<string> Share(CampaignState state, int slot)
    {
        if (!AddonState.TryGet(state, out var addon) || !addon.CoopSeats.TryGetValue(slot, out int seat)) return null;
        var shares = For(state.Definition)?.Shares(addon.CoopSeats.Count);
        return shares != null && seat >= 0 && seat < shares.Count ? shares[seat] : null;
    }

    /// <summary>The commands of the player at this PC, or null when nothing is shared out.</summary>
    internal static List<string> Mine(CampaignState state) => InStep > 0 ? Acting : CoopGame.Playing && CoopGame.Session.Now == CoopSession.Stage.Running ? Share(state, CoopGame.Session.Slot) : null;

    internal static string MineText(CampaignState state) => Mine(state) is List<string> mine ? string.Join(", ", mine.Select(For(state.Definition).Name)) : null;

    /// <summary>Null: this player may order it. Otherwise the command it belongs to.</summary>
    internal static string Foreign(CampaignState state, Mover mover)
    {
        if (mover == null || Mine(state) is not List<string> mine) return null;
        string owner = Owner(state, mover); return owner == null || mine.Contains(owner) ? null : owner;
    }

    internal static string ForeignBase(CampaignState state, string baseId)
    {
        if (baseId == null || Mine(state) is not List<string> mine) return null;
        string owner = For(state.Definition).OfBase(state, baseId); return mine.Contains(owner) ? null : owner;
    }

    /// <summary>The player (0 is the host) who commands this group, or a unit of this nation without one.</summary>
    internal static int? SlotOf(CampaignState state, TaskForce tf, string nation)
    {
        var c = For(state.Definition); if (c == null || !AddonState.TryGet(state, out var addon)) return null;
        string owner = tf != null ? OfGroup(state, c, tf) : c.OfNation(state.NationOf(state.PlayerSideId, nation)); if (owner == null) return null;
        foreach (var slot in addon.CoopSeats.Keys) if (Share(state, slot)?.Contains(owner) == true) return slot;
        return null;
    }

    /// <summary>The other players with their share: number, name, commands.</summary>
    internal static List<(string Name, List<string> Commands)> Others(CampaignState state)
    {
        var list = new List<(string, List<string>)>(); if (!AddonState.TryGet(state, out var addon)) return list;
        foreach (var slot in addon.CoopSeats.Keys.OrderBy(x => x)) if (slot != CoopGame.Session.Slot && Share(state, slot) is List<string> share) list.Add((CoopGame.Session.NameOf(slot), share));
        return list;
    }

    internal static string OwnerOf(CampaignState state, TaskForce tf) => Owner(state, tf);

    /// <summary>The command the group belongs to by nation, whoever has it now.</summary>
    internal static string HomeOf(CampaignState state, TaskForce tf) => For(state.Definition)?.Of(tf, null);

    private static string Owner(CampaignState state, Mover mover)
    {
        var c = For(state.Definition);
        if (mover is TaskForce tf) return OfGroup(state, c, tf);
        if (mover is Flight f)
        {
            if (f.CarrierHullId != 0) return Carrier(state, c, f.CarrierHullId);
            var squadron = state.Squadron(f.SquadronId);
            if (squadron != null) return c.OfBase(state, squadron.BaseId);
            if (f.LeftHullId != 0 && Carrier(state, c, f.LeftHullId) is string left) return left;
            return f.LandingBaseId == null ? null : c.OfBase(state, f.LandingBaseId);
        }
        return null;
    }

    private static string Carrier(CampaignState state, Commands c, int hull) => state.TaskForces.FirstOrDefault(t => t.Ships.Any(s => s.Id == hull)) is TaskForce t ? OfGroup(state, c, t) : null;

    private static string OfGroup(CampaignState state, Commands c, TaskForce tf)
    {
        if (tf.Convoy != null || !state.IsPlayerSide(tf.SideId)) return null; // convoys sail for everyone
        if (_frame != Time.frameCount || InStep > 0) { _frame = Time.frameCount; _groups.Clear(); }
        if (_groups.TryGetValue(tf.Id, out var known)) return known;
        AddonState.TryGet(state, out var addon);
        return _groups[tf.Id] = c.Of(tf, addon?.CoopLent);
    }

    internal static string Text(CampaignState state, string what, string owner)
    {
        string who = null;
        if (AddonState.TryGet(state, out var addon)) foreach (var slot in addon.CoopSeats.Keys) if (Share(state, slot)?.Contains(owner) == true) who = CoopGame.Session.NameOf(slot);
        return what + " belongs to " + For(state.Definition).Name(owner) + (who == null ? "" : ", commanded by " + who) + ". You can look, not give orders.";
    }

    [HarmonyPatch(typeof(Career), nameof(Career.Commands))]
    internal static class UnitPatch { static void Postfix(CampaignState state, Mover mover, ref bool __result) { if (__result && !_sides && Foreign(state, mover) != null) __result = false; } }

    private static bool _sides;

    /// <summary>Who fights a battle as an ally, led by the battle AI, is decided by the post alone: the other players' ships are led by them.</summary>
    [HarmonyPatch]
    internal static class SidesPatch
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods() { yield return AccessTools.Method(typeof(BattleSides), nameof(BattleSides.Mark)); yield return AccessTools.Method(typeof(CommandBattles), nameof(CommandBattles.AlliedIn)); }
        static void Prefix(ref bool __state) { __state = _sides; _sides = true; }
        static void Finalizer(bool __state) => _sides = __state;
    }

    [HarmonyPatch(typeof(Career), nameof(Career.CommandsBase))]
    internal static class BasePatch { static void Postfix(CampaignState state, string baseId, ref bool __result) { if (__result && ForeignBase(state, baseId) != null) __result = false; } }

    [HarmonyPatch(typeof(Career), nameof(Career.CommandsSquadron))]
    internal static class SquadronPatch { static void Postfix(CampaignState state, Squadron squadron, ref bool __result) { if (__result && ForeignBase(state, squadron.BaseId) != null) __result = false; } }

    [HarmonyPatch(typeof(Career), nameof(Career.OutsideText))]
    internal static class TextPatch { static void Postfix(CampaignState state, Mover mover, ref string __result) { if (__result != null && Foreign(state, mover) is string owner) __result = Text(state, mover.Name, owner); } }

    [HarmonyPatch(typeof(Career), nameof(Career.OutsideBaseText))]
    internal static class BaseTextPatch { static void Postfix(CampaignState state, string baseId, ref string __result) { if (__result != null && ForeignBase(state, baseId) is string owner) __result = Text(state, state.Base(baseId)?.name ?? baseId, owner); } }

    [HarmonyPatch(typeof(CampaignSim), nameof(CampaignSim.Advance))]
    internal static class StepPatch { static void Prefix() => InStep++; static void Finalizer(CampaignSim __instance) { if (--InStep == 0 && CoopGame.Playing) GatePatches.Settle(__instance.State); } }
}
