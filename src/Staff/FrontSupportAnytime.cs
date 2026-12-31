using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.AirBase;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// The core lets aircraft support a front only while the Admiralty has an order for it. Here every front that is being
/// fought can be picked: without an order the squadron flies under a standing one, which gives no reward, has no deadline
/// and is not in the Admiralty's list. It ends when the player recalls the squadron or the front has been quiet for a day.
/// When the Admiralty does order support there, the same squadron's days count for it.
/// The standing order is never saved: a support remembers it by its number, and it is made again when asked for.
/// </summary>
internal static class FrontSupportAnytime
{
    internal const int StandingId = -2027;

    private sealed class Front { public AdmiraltyOrder Order; public DateTime Fought; }
    private sealed class Book { public readonly Dictionary<string, Front> Fronts = new Dictionary<string, Front>(); public HashSet<string> Fought; public DateTime Looked; }
    private static readonly ConditionalWeakTable<CampaignState, Book> _books = new ConditionalWeakTable<CampaignState, Book>();

    private static bool Is(AdmiraltyOrder order) => order != null && order.Id == StandingId;

    private static bool Fought(FrontSupports supports, Book book, string frontId)
    {
        var state = supports._state;
        if (book.Fought == null || state.Now < book.Looked || (state.Now - book.Looked).TotalMinutes >= 10)
        {
            book.Looked = state.Now;
            book.Fought = supports.Staff?.FoughtFronts() ?? new HashSet<string>();
        }
        return book.Fought.Contains(frontId) && state.Fronts.Front(frontId)?.WonBy == null;
    }

    private static AdmiraltyOrder Standing(FrontSupports supports, string side, string frontId, bool fought)
    {
        if (side == null || frontId == null || !supports.HasLandWar) return null;
        var state = supports._state;
        var book = _books.GetOrCreateValue(state);
        bool now = Fought(supports, book, frontId);
        if (fought && !now) return null;
        string key = side + "|" + frontId;
        if (!book.Fronts.TryGetValue(key, out var front))
            book.Fronts[key] = front = new Front
            {
                Fought = state.Now,
                Order = new AdmiraltyOrder { Id = StandingId, Kind = OrderKind.AirSupport, StrikeTarget = LandTargetKind.AirSupport, SideId = side, SiteFrontId = frontId, Title = "Air support", SiteName = supports.Phrase(frontId) },
            };
        if (now || state.Now < front.Fought) front.Fought = state.Now;
        front.Order.Status = (state.Now - front.Fought).TotalHours < 24 ? OrderStatus.Active : OrderStatus.Cancelled;
        front.Order.Deadline = state.Now.AddDays(30);
        return front.Order;
    }

    private static string SideOf(FrontSupports supports, FrontSupport fs)
    {
        if (fs.CarrierHullId == 0) return supports._state.Squadron(fs.SquadronId)?.SideId;
        TaskForce group = null;
        return supports._air.Deck?.HullOf(fs.CarrierHullId, out group) == null ? null : group?.SideId;
    }

    [HarmonyPatch(typeof(FrontSupports), nameof(FrontSupports.OrderOn))]
    internal static class OrderOnPatch
    {
        static void Postfix(FrontSupports __instance, string sideId, string frontId, ref AdmiraltyOrder __result)
        {
            if (__result == null && Settings.FrontSupportAnytime.Value) __result = Standing(__instance, sideId, frontId, true);
        }
    }

    [HarmonyPatch(typeof(FrontSupports), nameof(FrontSupports.OrderOf))]
    internal static class OrderOfPatch
    {
        static void Postfix(FrontSupports __instance, FrontSupport fs, ref AdmiraltyOrder __result)
        {
            if (__result != null || fs.OrderId != StandingId || !Settings.FrontSupportAnytime.Value) return;
            string side = SideOf(__instance, fs) ?? __instance._state.PlayerSideId;
            __result = __instance.OrderOn(side, fs.FrontId) ?? Standing(__instance, side, fs.FrontId, false); // the Admiralty's own first
        }
    }

    [HarmonyPatch(typeof(FrontSupports), "Drop")]
    internal static class DropPatch
    {
        static void Prefix(FrontSupport fs, ref string why) { if (fs.OrderId == StandingId && why == FrontSupports.OrderOver) why = "that front is quiet"; }
    }

    // ---------------- what the screens say ----------------

    [HarmonyPatch(typeof(FrontSupports), nameof(FrontSupports.DaysFlown))]
    internal static class DaysPatch
    {
        static bool Prefix(AdmiraltyOrder order, ref string __result) { if (!Is(order)) return true; __result = "until you recall it"; return false; }
    }

    [HarmonyPatch(typeof(FrontSupports), nameof(FrontSupports.Choices))]
    internal static class ChoicesPatch
    {
        static void Postfix(FrontSupports __instance, string sideId, ref List<FrontChoice> __result)
        {
            if (__result == null || !Settings.FrontSupportAnytime.Value) return;
            var standing = new HashSet<string>();
            foreach (var row in __result)
                if (Is(__instance.OrderOn(sideId, row.FrontId))) { standing.Add(row.FrontId); if (row.Can) row.Order = "No mission needed"; }
            __result = __result.OrderByDescending(r => r.Can).ThenBy(r => standing.Contains(r.FrontId)).ThenBy(r => r.Nm).ToList();
        }
    }

    [HarmonyPatch(typeof(FrontSupports), nameof(FrontSupports.Verdict))]
    internal static class VerdictPatch
    {
        static void Postfix(FrontSupports __instance, Flight flight, ref (string Verdict, string Line, bool Good) __result)
        {
            var fs = __instance.Of(flight);
            if (fs == null || !Is(__instance.OrderOf(fs))) return;
            int over = Math.Min(8, __instance.AircraftOver(flight.SideId, fs.FrontId));
            __result = ("Front support, until you recall it", "The " + __instance.Phrase(fs.FrontId) + ": " + (over > 0 ? $"{over} aircraft, {FrontSupports.GivesWords(over)} in attack and defence." : "it counts once it reaches the front."), true);
        }
    }

    [HarmonyPatch(typeof(FrontsList), "Effects")]
    internal static class FrontsPatch
    {
        static void Postfix(CampaignSim sim, FrontsEntry e, string frontId, string viewer)
        {
            if (e.Air == null || !Is(sim.Supports?.OrderOn(viewer, frontId))) return;
            e.Air.Due = "without a mission";
            int at = e.Air.Line.IndexOf("Flown on ", StringComparison.Ordinal);
            if (at >= 0) e.Air.Line = e.Air.Line.Substring(0, at).TrimEnd();
        }
    }

    [HarmonyPatch(typeof(AirOpsViewModel), "TimeFronts")]
    internal static class HintPatch
    {
        static void Postfix(AirOpsViewModel __instance)
        {
            if (!Settings.FrontSupportAnytime.Value || !__instance._fronting) return;
            if (__instance._frontTo == null) __instance.FrontFoot = "Nothing to assign: no fought front is within this loadout's radius.";
            else __instance.FrontHint = "Assigned once: it needs no mission. It flies until you recall it, the front falls quiet or a mission for it ends.";
        }
    }

    [HarmonyPatch(typeof(AirOpsViewModel), "FillFrontButton")]
    internal static class TipPatch
    {
        static void Postfix(AirOpsViewModel __instance)
        {
            if (Settings.FrontSupportAnytime.Value && __instance.FrontTip != null) __instance.FrontTip = __instance.FrontTip.Replace(" on a front under an air support order:", " on any front being fought:");
        }
    }
}
