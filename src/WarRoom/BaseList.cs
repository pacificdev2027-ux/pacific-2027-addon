using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;

namespace Pacific2027.WarRoom;

/// <summary>The bases the player's side holds, country by country. A port and the airfield beside it are one line, as they share one screen in the game.</summary>
internal static class BaseList
{
    private static IEnumerable<BaseDefinition> Own(CampaignState s) => s.Definition.bases.Where(b => s.IsPlayerSide(s.OwnerOf(b.id)) && s.Definition.ColocatedPort(b) == null);

    internal static int Key(CampaignState s)
    {
        unchecked
        {
            int h = (s.Now.DayOfYear * 24 + s.Now.Hour) * 4 + s.Now.Minute / 15;
            foreach (var o in s.BaseOwner) if (s.IsPlayerSide(o.Value)) h += o.Key.GetHashCode();
            foreach (var t in s.TaskForces) if (t.PortId != null) h = h * 31 + t.Id + t.PortId.GetHashCode();
            foreach (var r in s.RunwayDamagedUntil) h += r.Key.GetHashCode() ^ r.Value.GetHashCode();
            return h;
        }
    }

    internal static List<TablePart> Read(CampaignSim sim, CampaignState s)
    {
        var rows = Own(s).Select(b => (Nation: b.nation ?? "", Row: One(s, b))).ToList();
        return rows.GroupBy(r => r.Nation).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new TablePart { Head = $"{CareerRecord.NationName(g.Key)}   ·   {g.Count()}", Rows = g.Select(r => r.Row).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList() }).ToList();
    }

    private static TableRow One(CampaignState s, BaseDefinition b)
    {
        var field = b.kind == BaseKind.AirBase ? b : s.Definition.ColocatedAirfield(b); if (field != null && !s.IsPlayerSide(s.OwnerOf(field.id))) field = null;
        bool port = b.kind != BaseKind.AirBase;
        var groups = port ? s.TaskForces.Where(t => t.PortId == b.id && t.Convoy == null && s.IsPlayerSide(t.SideId) && t.Ships.Count > 0).ToList() : new List<TaskForce>();
        var planes = field == null ? new List<Airframe>() : s.Squadrons.Where(q => q.BaseId == field.id && q.AirliftOf == null && s.IsPlayerSide(q.SideId)).SelectMany(q => q.Airframes).ToList();
        var here = new List<string>();
        int ships = groups.Sum(t => t.Ships.Count), home = planes.Count(a => a.Status != AirframeStatus.Airborne), ready = planes.Count(a => a.Status == AirframeStatus.Ready || a.Status == AirframeStatus.Armed);
        if (ships > 0) here.Add(ships == 1 ? "1 ship" : $"{ships} ships");
        if (planes.Count > 0) here.Add($"{home} aircraft, {ready} ready");
        string what = b.kind == BaseKind.NavalBase ? "Naval base" : port ? "Port" : "Airfield"; if (port && field != null) what += " and airfield"; if (b.shipyard) what += ", shipyard";

        double fuel = 1, arms = 1; bool stock = false;
        foreach (var at in new[] { b, field == b ? null : field })
        {
            if (at == null || !s.Targets.TryGetValue(at.id, out var want)) continue;
            s.Stocks.TryGetValue(at.id, out var have);
            if (want.ShipFuelT > 0) { fuel = Math.Min(fuel, (have?.ShipFuelT ?? 0) / want.ShipFuelT); stock = true; }
            if (want.JetFuelT > 0) { fuel = Math.Min(fuel, (have?.JetFuelT ?? 0) / want.JetFuelT); stock = true; }
            var kinds = want.Ammo.Where(a => a.Value > 0).Select(a => Math.Min(1.0, (have == null || !have.Ammo.TryGetValue(a.Key, out int n) ? 0 : n) / (double)a.Value)).ToList();
            if (kinds.Count > 0) { arms = Math.Min(arms, kinds.Average()); stock = true; }
        }
        bool shut = field != null && s.RunwayDamagedUntil.TryGetValue(field.id, out var until) && until > s.Now;
        return new TableRow
        {
            Kind = RowKind.Base, BaseId = b.id, Name = field != null && field != b && field.name != b.name ? $"{b.name} / {field.name}" : b.name, Unit = ships > 0 ? groups.OrderByDescending(t => t.Ships.Count).First().Ships[0].UnitIni : planes.GroupBy(a => a.UnitIni).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key,
            Line = here.Count > 0 ? string.Join("  ·  ", here) : what, Right = stock ? $"fuel {fuel * 100:0} %  ·  arms {arms * 100:0} %" : "", Low = stock && (fuel < 0.3 || arms < 0.3),
            Alert = shut ? $"runway out, {Math.Ceiling((s.RunwayDamagedUntil[field.id] - s.Now).TotalHours):0} h" : null,
        };
    }
}
