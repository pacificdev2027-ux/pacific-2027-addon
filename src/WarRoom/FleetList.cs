using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;

namespace Pacific2027.WarRoom;

/// <summary>The player's own groups for the war room's table: those at sea first, then those in port, port by port. Convoys are left out.</summary>
internal static class FleetList
{
    internal static IEnumerable<TaskForce> Groups(CampaignState s) => s.TaskForces.Where(t => s.IsPlayerSide(t.SideId) && t.Convoy == null && t.Ships.Count > 0);

    /// <summary>Changes when the table would read differently; positions, fuel and stores count by the hour.</summary>
    internal static int Key(CampaignState s)
    {
        unchecked
        {
            int h = s.Now.DayOfYear * 24 + s.Now.Hour;
            foreach (var t in Groups(s)) h = ((((h * 31 + t.Id) * 31 + (t.PortId?.GetHashCode() ?? 0)) * 31 + t.Ships.Count) * 31 + t.Route.Count) * 31 + (t.Mission == null ? 0 : 1 + (int)t.Mission.Kind) + (t.DestinationPortId?.GetHashCode() ?? 0);
            return h;
        }
    }

    internal static List<TablePart> Read(CampaignSim sim, CampaignState s)
    {
        var sea = Groups(s).Where(t => t.AtSea).Select(t => One(sim, s, t)).ToList();
        var port = Groups(s).Where(t => !t.AtSea).OrderBy(t => s.Base(t.PortId)?.name, StringComparer.OrdinalIgnoreCase).Select(t => One(sim, s, t)).ToList();
        var parts = new List<TablePart>();
        if (sea.Count > 0) parts.Add(new TablePart { Head = $"At sea   ·   {sea.Count}", Rows = sea });
        if (port.Count > 0) parts.Add(new TablePart { Head = $"In port   ·   {port.Count}", Rows = port });
        return parts;
    }

    private static TableRow One(CampaignSim sim, CampaignState s, TaskForce t)
    {
        var armed = sim == null ? new List<Hull>() : t.Ships.Where(h => !sim.Catalog.Ship(h.UnitIni).Unarmed).ToList();
        bool nuclear = sim != null && t.Ships.All(h => sim.Catalog.Ship(h.UnitIni).Nuclear);
        double fuel = Logistics.FuelLevel(t), ammo = armed.Count == 0 ? 1 : armed.Average(h => sim.Logistics.AmmoLevel(h)), worst = t.Ships.Max(h => h.Damage);
        var line = new List<string> { t.Ships.Count == 1 ? "1 ship" : $"{t.Ships.Count} ships" };
        if (!t.AtSea) line.Add(s.Base(t.PortId)?.name ?? "in port");
        else
        {
            if (t.Mission != null && sim != null) line.Add(MissionNames.Of(sim, t));
            if (t.Route.Count > 0 && t.DestinationPortId != null)
            {
                var hours = Movement.HoursToRoutePoints(t); double left = hours.Length == 0 ? double.NaN : hours[hours.Length - 1];
                line.Add("to " + s.Base(t.DestinationPortId)?.name + (left >= 0 && left < 2000 ? $", {left:0} h" : ""));
            }
            else line.Add((t.Mission != null ? "" : t.Route.Count > 0 ? "under way, " : "holding, ") + CampaignLogs.Place(s, t.Position));
        }
        return new TableRow
        {
            Kind = RowKind.Group, Id = t.Id, Name = t.Name, Unit = t.Ships[0].UnitIni, Line = string.Join("  ·  ", line),
            Right = (nuclear ? "nuclear" : $"fuel {fuel * 100:0} %") + (armed.Count == 0 ? "" : $"  ·  ammo {ammo * 100:0} %"),
            Low = !nuclear && fuel < 0.25 || ammo < 0.4, Alert = worst < 0.005 ? null : t.Ships.Count == 1 ? $"damaged {worst * 100:0} %" : $"worst damage {worst * 100:0} %",
        };
    }
}
