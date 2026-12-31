using System;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Missiles;

/// <summary>
/// When a campaign gets a better model for a ship it had only a stand-in for ("strikes.replaceUnits": from, to, nation), the ships of a war
/// already running change over as it is loaded. They keep their place, fuel and damage, and come with their new weapons filled.
/// </summary>
[HarmonyPatch(typeof(CampaignSim), MethodType.Constructor, typeof(CampaignState), typeof(DynamicCampaignMod.Core.Geo.NavGrid), typeof(IUnitCatalog))]
internal static class ReplacedUnits
{
    static void Prefix(CampaignState state, IUnitCatalog catalog)
    {
        try
        {
            var data = MissileData.For(state?.Definition?.FilePath);
            if (data == null || catalog == null) return;
            foreach (var (from, to, nation) in data.ReplaceUnits)
            {
                // batteries and air defences at the bases
                foreach (var d in state.Defenders.Values.SelectMany(x => x).Where(d => d.UnitIni == from)) d.UnitIni = to;
                foreach (var r in state.BatteryReloads.Where(r => r.UnitIni == from)) r.UnitIni = to;
                foreach (var o in state.BuildOrders.Where(o => o.Defence && o.UnitIni == from)) o.UnitIni = to;
                if (state.TaskForces.All(t => t.Ships.All(h => h.UnitIni != from)) || !(catalog.Ship(to) is ShipSpec spec)) continue;
                // a ship without a nation of her own belongs to her side's leading one
                foreach (var ship in state.TaskForces.SelectMany(t => t.Ships).Where(h => h.UnitIni == from && (h.Nation ?? nation) == nation && h.RefitTo == null).ToList())
                {
                    var was = ship.Name;
                    ship.UnitIni = to;
                    ship.Variant = ship.Loadout = null;
                    ship.Fit = null;
                    ship.Helicopters = null;
                    double fuel = ship.Fuel;
                    ship.Ammo.Clear();
                    Logistics.Fill(ship, spec);
                    ship.Fuel = fuel;
                    Plugin.Log.LogInfo($"Replaced units: {was} is now a {to} ({ship.Name}).");
                }
            }
            Staff.NewerShipMissiles.Carry(state, catalog);
        }
        catch (Exception e) { Plugin.Log.LogWarning("Replaced units: " + e.Message); }
    }
}
