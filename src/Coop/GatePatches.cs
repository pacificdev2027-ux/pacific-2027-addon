using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Pacific2027.State;

namespace Pacific2027.Coop;

/// <summary>In co-op: orders for another player's units are refused, and each player pays from their own purse.</summary>
internal static class GatePatches
{
    private static CampaignState State => CampaignSession.Sim?.State;
    private static bool Off => !CoopGame.Playing || (Theaters.InStep > 0 && Theaters.Acting == null) || State == null;

    /// <summary>Why this player may not give this order, or null.</summary>
    private static string Refusal(MethodBase method, object[] args)
    {
        var s = State; if (Theaters.Mine(s) == null) return null;
        var units = args.OfType<Mover>().ToList();
        if (units.Count > 0)
        {
            // Merging needs both groups; all else is about the first: the second is only escorted, refuelled or met.
            int count = method.Name is "Join" or "MergeAll" ? units.Count : 1;
            foreach (var u in units.Take(count)) if (Theaters.Foreign(s, u) is string owner) return Theaters.Text(s, u.Name, owner);
            if (args[0] is not IEnumerable) return null;
        }
        // Supply settings name only the base's id.
        var named = method.GetParameters();
        for (int i = 0; i < named.Length; i++) if (named[i].Name == "baseId" && args[i] is string id && Base(id, s.Base(id)?.name ?? id) is string kept) return kept;
        foreach (var a in args)
            switch (a)
            {
                case Squadron q: return Base(q.BaseId, q.Name);
                case PendingFlight p: return p.CarrierHullId != 0 ? Ship(p.CarrierHullId, p.Callsign) : Base(s.Squadron(p.SquadronId)?.BaseId, p.Callsign);
                case Hull h: return Ship(h.Id, h.Name);
                case CatalogueEntry e: return s.IsPlayerSide(e.side) ? Nation(e.nation, "This purchase") : null;
                case BuildOrder o: return s.IsPlayerSide(o.SideId) ? Nation(o.Nation, "This purchase") : null;
                case string: break;
                case IEnumerable list:
                    foreach (var item in list)
                        if (item is System.Runtime.CompilerServices.ITuple t && t.Length > 0 && t[0] is TaskForce g && Theaters.Foreign(s, g) is string who) return Theaters.Text(s, g.Name, who);
                    return null;
                case BaseDefinition b: return Base(b.id, b.name);
            }
        return null;

        string Base(string id, string what) => id != null && s.IsPlayerSide(s.OwnerOf(id)) && Theaters.ForeignBase(s, id) is string owner ? Theaters.Text(s, what, owner) : null;
        string Ship(int hull, string what) => s.TaskForces.FirstOrDefault(t => t.Ships.Any(x => x.Id == hull)) is TaskForce t && Theaters.Foreign(s, t) is string owner ? Theaters.Text(s, what, owner) : null;
        string Nation(string nation, string what) => Theaters.ForeignNation(s, nation) is string owner ? Theaters.Text(s, what, owner) : null;
    }

    [HarmonyPatch] internal static class OrderPatch
    {
        static IEnumerable<MethodBase> TargetMethods() => Gates.Find(Gates.Orders, typeof(string));
        [HarmonyPriority(Priority.High)]
        static bool Prefix(MethodBase __originalMethod, object[] __args, ref string __result)
        {
            if (Off || Refusal(__originalMethod, __args) is not string no) return true;
            __result = no; return false;
        }
    }

    [HarmonyPatch] internal static class SilentPatch
    {
        static IEnumerable<MethodBase> TargetMethods() => Gates.Find(Gates.Silent, typeof(void));
        static bool Prefix(MethodBase __originalMethod, object[] __args)
        {
            if (Off || Refusal(__originalMethod, __args) is not string no) return true;
            if (Theaters.InStep == 0) CoopGame.Say(no);
            return false;
        }
    }

    [HarmonyPatch] internal static class MakerPatch
    {
        static IEnumerable<MethodBase> TargetMethods() => Gates.Find(Gates.Makers, null);
        static bool Prefix(MethodBase __originalMethod, object[] __args, ref PendingFlight __result, ref string refused)
        {
            if (Off || Refusal(__originalMethod, __args) is not string no) return true;
            // Harmony copies __args back over the parameters after this, so the reason has to be in there too.
            for (int i = 0; i < __args.Length; i++) if (__originalMethod.GetParameters()[i].Name == "refused") __args[i] = no;
            refused = no; __result = null; return false;
        }
    }

    /// <summary>The share of its stores a base keeps back.</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.BaseOrders), nameof(DynamicCampaignMod.Core.Sim.BaseOrders.SetReserve))]
    internal static class ReservePatch
    {
        static bool Prefix(MethodBase __originalMethod, object[] __args, ref bool __result)
        {
            if (Off || Refusal(__originalMethod, __args) is not string no) return true;
            if (Theaters.InStep == 0) CoopGame.Say(no);
            __result = false; return false;
        }
    }

    /// <summary>A new group may not take ships from another player's group.</summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.Core.Sim.Orders), nameof(DynamicCampaignMod.Core.Sim.Orders.FormTaskForce))]
    internal static class FormPatch
    {
        static bool Prefix(MethodBase __originalMethod, object[] __args, ref TaskForce __result)
        {
            if (Off || Refusal(__originalMethod, __args) is not string no) return true;
            if (Theaters.InStep == 0) CoopGame.Say(no);
            __result = null; return false;
        }
    }

    /// <summary>Nor may a player steer the commanders of another's units.</summary>
    [HarmonyPatch(typeof(CommandTree), nameof(CommandTree.PlayerSets))]
    internal static class SteerPatch
    {
        static bool Prefix(CommandNode node)
        {
            if (Off || Theaters.ForeignNode(State, node) is not string no) return true;
            if (Theaters.InStep == 0) CoopGame.Say(no);
            return false;
        }
    }

    /// <summary>What a fight does to the units is not an order.</summary>
    [HarmonyPatch] internal static class FightPatch
    {
        static IEnumerable<MethodBase> TargetMethods() => Gates.Find(Gates.NobodysOrders, null);
        // A staff order runs in a player's name (Acting); what comes of it does not.
        static void Prefix(out (bool Ran, List<string> Acting) __state) { __state = (true, Theaters.Acting); Theaters.InStep++; Theaters.Acting = null; }
        static void Finalizer((bool Ran, List<string> Acting) __state) { if (!__state.Ran) return; Theaters.InStep--; Theaters.Acting = __state.Acting; }
    }

    // ---------------- purses ----------------

    private static int _depth; private static List<string> _payer; private static int _total, _had;

    /// <summary>While a purchase runs, the side seems to have only what is in this player's purse.</summary>
    [HarmonyPatch] internal static class SpendPatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var m in Gates.Find(Gates.Spenders, null)) yield return m;
            yield return AccessTools.Method(typeof(Staff.Economy2027), nameof(Staff.Economy2027.TryPay));
            yield return AccessTools.Method(typeof(Staff.StocksOrdersViewModel), "Rush");
            yield return AccessTools.Method(typeof(Staff.WingRestock), nameof(Staff.WingRestock.Buy));
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(Staff.Convoys2027)).Where(m => m.Name == "Buy" && m.GetParameters().Length == 4)) yield return m;
        }

        // Where another patch has refused the purchase, this prefix may not have run: then there is nothing to put back.
        static void Prefix(out bool __state)
        {
            __state = true; if (_depth++ > 0) return;
            _payer = null; if (Off) return;
            var s = State; var mine = Theaters.Mine(s); if (mine == null || AddonState.For(s) is not AddonState addon || addon.CoopPurses.Count == 0) return;
            _payer = mine; _total = s.Points.TryGetValue(s.PlayerSideId, out int n) ? n : 0; _had = Purses.Of(addon.CoopPurses, mine);
            s.Points[s.PlayerSideId] = _had;
        }

        static void Finalizer(bool __state)
        {
            if (!__state || --_depth > 0 || _payer == null) return;
            var s = State; int change = s.Points[s.PlayerSideId] - _had;
            Purses.Give(AddonState.For(s).CoopPurses, _payer, change); s.Points[s.PlayerSideId] = _total + change; _payer = null;
        }
    }

    [HarmonyPatch(typeof(CampaignState), nameof(CampaignState.PointsOf))]
    internal static class PointsPatch
    {
        static void Postfix(CampaignState __instance, string sideId, ref int __result)
        {
            if (_payer != null || _settling || Off || !ReferenceEquals(__instance, State) || !__instance.IsPlayerSide(sideId)) return;
            if (Theaters.Mine(__instance) is List<string> mine && AddonState.TryGet(__instance, out var addon) && addon.CoopPurses.Count > 0) __result = Purses.Of(addon.CoopPurses, mine);
        }
    }

    private static bool _settling;
    /// <summary>Shares out what came in or went out for the whole side.</summary>
    internal static void Settle(CampaignState s)
    {
        if (Theaters.For(s.Definition) is not Commands c || !AddonState.TryGet(s, out var addon) || addon.CoopSeats.Count == 0) return;
        _settling = true; try { Purses.Settle(s, c, addon.CoopPurses); } finally { _settling = false; }
    }
}
