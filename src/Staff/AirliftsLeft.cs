using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.UI.Strategy;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Logistics, Airlift: how many airlifts can still be sent now, and from where. The core's tab counts aircraft ("12 ready") and its list of
/// transports stands below the long table; its "up to 308 t" is the first field's load, though a KC-130J flight carries a quarter of a C-17's. An airlift takes up to four transports of one kind from one field, fewer if no more are ready there.
/// </summary>
internal static class AirliftsLeft
{
    private const int PerAirlift = 4;
    private const string Tip = "Airlifts you can send now. One takes up to four transports of one kind from one field, and carries what they can lift together.\nTransports in the air come back and can go again. The line on the page says which fields have them.";
    private static bool _failed;

    private static void Failed(Exception ex)
    {
        if (!_failed) Plugin.Log.LogWarning("Airlifts left: " + ex);
        _failed = true;
    }

    private static (List<(string Field, int Airlifts, double Tonnes)> Fields, int Ready, int Busy) Count(ConvoysViewModel page)
    {
        var state = page._sim.State;
        var fields = new List<(string, int, double)>();
        int ready = 0, busy = 0;
        foreach (var fleet in state.Squadrons.Where(s => s.AirliftOf != null && s.SideId == page._sideId).GroupBy(s => s.BaseId))
        {
            bool open = state.OwnerOf(fleet.Key) == page._sideId;
            int lifts = 0; double most = 0;
            foreach (var kind in fleet.SelectMany(s => s.Airframes.Select(a => (s.Id, a.UnitIni, a.Status))).GroupBy(a => (a.Id, a.UnitIni)))
            {
                int here = open ? kind.Count(a => a.Status == AirframeStatus.Ready) : 0;
                ready += here; busy += kind.Count() - here;
                lifts += (here + PerAirlift - 1) / PerAirlift;
                most = Math.Max(most, Math.Min(here, PerAirlift) * Airlift.PayloadT(kind.Key.UnitIni));
            }
            if (lifts > 0) fields.Add((state.Base(fleet.Key)?.name ?? fleet.Key, lifts, most));
        }
        return (fields.OrderByDescending(f => f.Item2).ThenBy(f => f.Item1, StringComparer.Ordinal).ToList(), ready, busy);
    }

    [HarmonyPatch(typeof(ConvoysViewModel), "RefreshAirliftCount")]
    internal static class TabPatch
    {
        static void Postfix(ConvoysViewModel __instance)
        {
            if (_failed) return;
            try
            {
                int left = Count(__instance).Fields.Sum(f => f.Airlifts);
                string text = left > 0 ? $"{left} left" : "none left now";
                if (__instance.AirliftsTab.Count != text) __instance.AirliftsTab.Count = text;
                if (__instance.AirliftsTab.ToolTip != Tip) __instance.AirliftsTab.ToolTip = Tip;
            }
            catch (Exception ex) { Failed(ex); }
        }
    }

    [HarmonyPatch(typeof(ConvoysViewModel), "RefreshAirlifts")]
    internal static class LinePatch
    {
        static void Postfix(ConvoysViewModel __instance)
        {
            if (_failed) return;
            try
            {
                var (fields, _, busy) = Count(__instance);
                int left = fields.Sum(f => f.Airlifts);
                // One line of the page holds about 200 letters: the fields stand together by what they carry.
                string now = left == 0 ? "No airlift left to send now."
                    : $"{left} left to send now. " + string.Join(" ", fields.GroupBy(f => $"{f.Tonnes:0} t").Select(g => $"{g.Key} each: {string.Join(", ", g.Select(f => $"{f.Airlifts} {f.Field}"))}."));
                string later = busy > 0 ? $" {busy} transport{(busy == 1 ? "" : "s")} busy." : "";
                __instance.AirliftText = $"{now}{later} No fighter cover.";
            }
            catch (Exception ex) { Failed(ex); }
        }
    }
}
