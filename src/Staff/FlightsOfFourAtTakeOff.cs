using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>
/// Fighters take off in flights of four at most, whoever ordered them up (DCM's own air operations, commanders'
/// intents, standing orders), not only from the Air Ops window (FlightsOfFour). A land-based flight of ours with an
/// air-to-air loadout and more than four fighters is split, just before it takes off, into balanced flights
/// (10 -> 4, 3 and 3) with their own callsigns, each with a copy of the order.
/// Left alone: carrier flights (the deck keeps its own lists), alert lines and relief stations (tracked per flight),
/// rebases and airlifts, and flights whose order is anything but CAP, cover or escort.
/// </summary>
[HarmonyPatch(typeof(AirOperations), "TakeOff")]
internal static class FlightsOfFourAtTakeOff
{
    private static bool _inside;
    private static bool _failedLogged;
    private static readonly MethodInfo TakeOff = AccessTools.Method(typeof(AirOperations), "TakeOff");
    private static readonly MethodInfo Clone = AccessTools.Method(typeof(object), "MemberwiseClone");

    static void Prefix(AirOperations __instance, PendingFlight pending, bool deferred)
    {
        if (_inside || !Settings.FlightsOfFour.Value) return;
        try
        {
            int count = pending?.Airframes.Count ?? 0;
            if (count <= 1 || pending.CarrierHullId != 0 || pending.Rebase != null || pending.Airlift != null
                || pending.AlertLineId != 0 || pending.StationId != 0) return;
            var state = __instance._state;
            if (state == null || !state.PendingFlights.Contains(pending)) return;
            var squadron = state.Squadron(pending.SquadronId);
            if (squadron == null || !state.IsPlayerSide(squadron.SideId)) return;
            var kind = pending.Order?.Kind;
            int most;
            if (Patrol(__instance, pending))
            {
                // Maritime patrol aircraft fly their searches alone: a pair of P-8s goes up as two single aircraft.
                if (kind != null && kind != MissionKind.Search && kind != MissionKind.Patrol && kind != MissionKind.Hunt) return;
                most = 1;
            }
            else
            {
                if (AirRoles.Of(pending.LoadoutName) != AirRole.AirSuperiority) return;
                if (kind != null && kind != MissionKind.Cap && kind != MissionKind.Cover && kind != MissionKind.Escort) return;
                most = FlightsOfFour.Most;
            }
            if (count <= most) return;
            if (pending.Airframes.Any(a => a.Status != AirframeStatus.Armed)) return;   // Detach moves armed airframes only

            int flights = (count + most - 1) / most;
            var sizes = Enumerable.Range(0, flights).Select(k => count / flights + (k < count % flights ? 1 : 0)).ToList();
            var callsigns = Callsigns.Available(state, squadron.SideId, flights - 1);
            var parts = new List<PendingFlight>();
            for (int k = 1; k < flights; k++)
            {
                string callsign = k - 1 < callsigns.Count ? callsigns[k - 1] : $"{pending.Callsign} {k + 1}";
                var part = __instance.Detach(pending, sizes[k], callsign);
                if (part == null) break;
                part.Order = CopyOf(pending.Order);
                part.OrderRelieved = pending.OrderRelieved;
                part.LaunchWhenReady = pending.LaunchWhenReady;
                part.Commanded = pending.Commanded;
                part.FrontSupportId = pending.FrontSupportId;
                parts.Add(part);
            }
            if (parts.Count == 0) return;
            Plugin.Log.LogInfo($"Flights of {(most == 1 ? "one" : "four")}: {pending.Callsign} ({count} aircraft) takes off as {pending.Callsign} ({pending.Airframes.Count})"
                + string.Concat(parts.Select(p => $", {p.Callsign} ({p.Airframes.Count})")) + ".");
            _inside = true;
            try
            {
                foreach (var part in parts) TakeOff.Invoke(__instance, new object[] { part, deferred });
            }
            finally { _inside = false; }
        }
        catch (Exception ex)
        {
            _inside = false;
            if (!_failedLogged) Plugin.Log.LogWarning("Flights of four at take-off: " + ex);
            _failedLogged = true;
        }
    }

    /// <summary>A maritime patrol aircraft (P-8, P-3 and the like): the MPA role in its unit file.</summary>
    private static bool Patrol(AirOperations ops, PendingFlight pending)
    {
        string ini = pending.Airframes.FirstOrDefault()?.UnitIni ?? pending.UnitIni;
        if (string.IsNullOrEmpty(ini)) return false;
        try { return ops._catalog.Aircraft(ini)?.HasRole("MPA") == true; } catch { return false; }
    }

    private static GroupMission CopyOf(GroupMission m)
    {
        if (m == null) return null;
        var copy = (GroupMission)Clone.Invoke(m, null);
        if (m.Area != null) copy.Area = new List<DynamicCampaignMod.Core.Geo.GeoPoint>(m.Area);
        return copy;
    }
}
