using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;

namespace Pacific2027.WarRoom;

/// <summary>The player's own aircraft for the war room: flights in the air, the wings of carriers, and the squadrons ashore, field by field. Transport pools are left out, as on the base screens.</summary>
internal static class AirList
{
    private static IEnumerable<Flight> Flights(CampaignState s) => s.Flights.Where(f => s.IsPlayerSide(f.SideId) && f.Airframes.Count > 0);
    private static IEnumerable<Squadron> Squadrons(CampaignState s) => s.Squadrons.Where(q => s.IsPlayerSide(q.SideId) && q.AirliftOf == null && q.Airframes.Count > 0);

    /// <summary>Changes when the table would read differently; fuel and places count by the quarter of an hour.</summary>
    internal static int Key(CampaignState s)
    {
        unchecked
        {
            int h = (s.Now.DayOfYear * 24 + s.Now.Hour) * 4 + s.Now.Minute / 15;
            foreach (var f in Flights(s)) h = ((h * 31 + f.Id) * 31 + f.Airframes.Count) * 31 + (f.Returning ? 1 : 0) + (f.Mission == null ? 0 : 2 + (int)f.Mission.Kind);
            foreach (var q in Squadrons(s)) h = ((h * 31 + q.Id) * 31 + (q.BaseId?.GetHashCode() ?? 0)) * 31 + q.Airframes.Count * 100 + q.Airframes.Count(a => a.Status == AirframeStatus.Ready);
            return h;
        }
    }

    internal static List<TablePart> Read(CampaignSim sim, CampaignState s)
    {
        string Type(string unit) => sim?.Catalog.DisplayName(unit) ?? unit;
        string Types(IEnumerable<(string Unit, int Count)> of) => string.Join(", ", of.Where(g => g.Count > 0).GroupBy(g => Type(g.Unit)).Select(g => (Type: g.Key, Count: g.Sum(x => x.Count))).OrderByDescending(g => g.Count).Select(g => $"{g.Count} {g.Type}"));

        var up = Flights(s).Select(f =>
        {
            double fuel = f.FuelNm / Math.Max(1, f.MaxFuelNm);
            string task = f.Returning ? "returning" : f.Mission != null && sim != null ? MissionNames.Of(sim, f).Replace(" (relieved)", "").Replace("Combat air patrol", "CAP") : f.Route.Count > 0 ? "under way" : "holding";
            return new TableRow
            {
                Kind = RowKind.Flight, Id = f.Id, Name = f.Name, Unit = f.UnitIni, Line = $"{f.Airframes.Count} {Type(f.UnitIni)}  ·  {task}  ·  {CampaignLogs.Place(s, f.Position)}",
                Right = $"fuel {fuel * 100:0} %", Low = fuel < 0.25 && !f.Returning,
                Alert = f.AircraftAtTakeOff > f.Airframes.Count ? $"{f.AircraftAtTakeOff - f.Airframes.Count} lost" : null,
            };
        }).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var wings = new List<TableRow>();
        if (sim != null)
            foreach (var t in s.TaskForces.Where(t => s.IsPlayerSide(t.SideId) && t.Convoy == null))
                foreach (var h in t.Ships)
                {
                    var spec = sim.Catalog.Ship(h.UnitIni);
                    if (spec == null || !CarrierWings.Full(spec, h).Any(g => g.Count > 0 && sim.Catalog.Aircraft(g.Aircraft) is AircraftSpec a && !a.Helicopter)) continue;
                    var aboard = CarrierWings.Aboard(spec, h); int have = aboard.Sum(g => g.Count), gone = CarrierWings.Missing(spec, h);
                    var most = aboard.OrderByDescending(g => g.Count).First();
                    wings.Add(new TableRow
                    {
                        Kind = RowKind.Wing, Id = t.Id, Name = h.Name, Unit = most.Aircraft, Line = Types(aboard), Right = $"{have} aboard",
                        Alert = gone > 0 ? $"{gone} away or lost" : null,
                    });
                }

        var ashore = Squadrons(s).Select(q =>
        {
            int ready = q.Airframes.Count(a => a.Status == AirframeStatus.Ready || a.Status == AirframeStatus.Armed), flying = q.Airframes.Count(a => a.Status == AirframeStatus.Airborne);
            var types = q.Airframes.GroupBy(a => a.UnitIni).Select(g => (Unit: g.Key, Count: g.Count())).OrderByDescending(g => g.Count).ToList();
            bool shut = s.RunwayDamagedUntil.TryGetValue(q.BaseId ?? "", out var until) && until > s.Now;
            return new TableRow
            {
                Kind = RowKind.Squadron, Id = q.Id, BaseId = q.BaseId, Name = q.Name, Unit = types[0].Unit, Line = $"{s.Base(q.BaseId)?.name}  ·  {Types(types)}",
                Right = $"{ready} ready" + (flying > 0 ? $"  ·  {flying} up" : ""), Low = ready == 0 && flying == 0, Alert = shut ? $"runway out, {Math.Ceiling((until - s.Now).TotalHours):0} h" : null,
            };
        }).OrderBy(r => s.Base(r.BaseId)?.name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

        int inAir = Flights(s).Sum(f => f.Airframes.Count), land = Squadrons(s).Sum(q => q.Airframes.Count);
        var parts = new List<TablePart>();
        if (up.Count > 0) parts.Add(new TablePart { Head = $"In the air   ·   {up.Count} flights, {inAir} aircraft", Rows = up });
        if (wings.Count > 0) parts.Add(new TablePart { Head = $"Aboard carriers   ·   {wings.Count}", Rows = wings });
        if (ashore.Count > 0) parts.Add(new TablePart { Head = $"Squadrons   ·   {ashore.Count}, {land} aircraft", Rows = ashore });
        return parts;
    }
}
