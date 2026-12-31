using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.Sim;

namespace Pacific2027.Coop;

/// <summary>The functions of the campaign that carry out a player's order. Each has the unit, base or purchase it is about among its arguments.</summary>
internal static class Gates
{
    /// <summary>They answer with the reason when they refuse.</summary>
    internal static readonly (Type Type, string Names)[] Orders =
    {
        (typeof(DynamicCampaignMod.Core.Sim.Orders), "SetCourse LandAboard LandAtField Reaim CourseRefused MoveWaypoint AddWaypoint Sortie SortieWhenCalm CancelSailWhenCalm Rename RenameShip SetSpeedStep MoveShips MergeAll"),
        (typeof(Missions), "Patrol Hunt Relieve Cap Search Redraw StrikeBase StrikeRail Refuel TankerStation Cover CoverLane Escort Follow Rendezvous Replenish ReturnToPort CoverLanding GuardBase Invade LandBeach SupplyHarbour Join Course LandAtField LandAboard FlightRefused FlyOrder"),
        (typeof(BaseStrikes), "Refused Strike Release StrikeRail RailRefused FireRail RailFireRefused Fire FireRefused StrikeSite SiteRefused ReleaseAtSite FireSite SiteFireRefused"),
        (typeof(AirOperations), "Launch LaunchRefused"),
        (typeof(Rebases), "Refused FlyHome"),
        (typeof(Invasions), "Embark Disembark Land BuyDefence RemoveDefence CancelDefence"),
        (typeof(Shipyards), "Order Cancel Decommission DecommissionRefused"),
        (typeof(Refits), "Order Cancel Refused"),
        (typeof(CarrierWings), "Replenish"),
        (typeof(Airlift), "BuyAt Request"),
        (typeof(DynamicCampaignMod.Core.Sim.Supply), "SetSource"),
        (typeof(BaseOrders), "PlayerSetsLimits"),
    };

    /// <summary>They answer nothing.</summary>
    internal static readonly (Type Type, string Names)[] Silent =
    {
        (typeof(DynamicCampaignMod.Core.Sim.Orders), "ReturnToBase SetStation ResetFormation SetLeader"),
        (typeof(Missions), "Cancel ClearOrder"),
        (typeof(CarrierAir), "Launch Cancel"),
        (typeof(Battles), "SetRing"),
        (typeof(BaseOrders), "PlayerSetsPriority LetCommanderSet"),
    };

    /// <summary>They make something and tell the reason in "refused".</summary>
    internal static readonly (Type Type, string Names)[] Makers = { (typeof(CarrierAir), "Prepare"), (typeof(AirOperations), "Prepare"), (typeof(Rebases), "Send") };

    /// <summary>They spend the side's points or give some back.</summary>
    internal static readonly (Type Type, string Names)[] Spenders =
    {
        (typeof(Shipyards), "Order Cancel Decommission"), (typeof(Airlift), "BuyAt"), (typeof(CarrierWings), "Replenish"), (typeof(Invasions), "BuyDefence RemoveDefence CancelDefence"),
        (typeof(LaneAttrition), "SetEscortLevel"), (typeof(LaneFlow), "BuyTonnage"), (typeof(Missions), "SupplyHarbour"), (typeof(Refits), "Order Cancel Finish"),
        // Also reached from a click: event choices, requests to the admiralty, a landing called off, the cheat menu.
        (typeof(DynamicCampaignMod.Core.Sim.Events.EventEffects), "PointsNow"), (typeof(Admiralty), "Grant End EndOperation WingArrived"), (typeof(Invasions), "BreakOff"),
        (typeof(DynamicCampaignMod.UI.Cheats.CheatsViewModel), "Points"),
    };

    /// <summary>They change the points only while time passes, in a fight, or before the campaign begins.</summary>
    internal static readonly string[] Elsewhere = { "Economy.Update", "Lessons.TopUp", "CareerStarts.*", "GameStart.*", "StateFactory.*" };

    /// <summary>
    /// What happens in a fight or after it is no player's order, whoever's PC works it out. Rewards are here too: missiles fired at a base land on
    /// the click, and their reward has to go to the side's points, not be added to one purse and written back as the side's.
    /// </summary>
    internal static readonly (Type Type, string Names)[] NobodysOrders = { (typeof(Battles), "Apply Struck Abandon Part Avoid Resume ApplyResult SpiesSunk"), (typeof(CommandBattles), "Settle LeaveToCommanders"),
        (typeof(BaseStrikes), "Score"), (typeof(LaneAttrition), "PayEscorts"), (typeof(Shipyards), "DeliverShip"), (typeof(Rescues), "Pay") };

    internal static IEnumerable<MethodBase> Find((Type Type, string Names)[] list, Type returns, List<string> missing = null)
    {
        foreach (var (type, names) in list) foreach (var name in names.Split(' '))
        {
            var found = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => m.Name == name && (returns == null || m.ReturnType == returns)).ToList();
            if (found.Count == 0) missing?.Add(type.Name + "." + name);
            foreach (var m in found) yield return m;
        }
    }
}
