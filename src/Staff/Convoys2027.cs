using System;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;

namespace Pacific2027.Staff;

/// <summary>
/// Buying a supply convoy, as the older Dynamic Conquest allowed: the cargo is everything the place lacks (munitions by
/// class, ship fuel, jet fuel), bought fresh for points, and sailed from its supply depot by the core's own convoy
/// dispatch (Supply.Sail), so it travels the lanes and can be escorted, attacked and sunk like any convoy.
/// </summary>
internal static class Convoys2027
{
    internal const int BasePrice = 40;

    /// <summary>The port a convoy for <paramref name="b"/> sails to (an airfield's own port), or null if it has none.</summary>
    internal static BaseDefinition PortFor(CampaignState state, BaseDefinition b)
    {
        if (b.kind != BaseKind.AirBase) return b;
        return string.IsNullOrEmpty(b.port) ? null : state.Base(b.port);
    }

    internal static BaseStock Cargo(CampaignSim sim, BaseDefinition b)
    {
        var lack = sim.Supply.Shortfall(b, always: true);
        var cargo = lack?.Copy(b.id);
        return cargo == null || cargo.IsEmpty ? null : cargo;
    }

    internal static double Tons(BaseStock cargo) =>
        cargo.Ammo.Sum(kv => kv.Value * SupplyClasses.TonsPerRound(SupplyClasses.OfKey(kv.Key))) + cargo.ShipFuelT + cargo.JetFuelT;

    internal static int Price(BaseStock cargo) =>
        (int)Math.Round((BasePrice + Math.Ceiling(Tons(cargo) / 50.0)) * CommanderEffects.ConvoyFactor(DynamicCampaignMod.Game.Session.CampaignSession.Sim?.State?.PlayerSideId));

    /// <summary>Price of a convoy to <paramref name="b"/> now, or null with the reason it cannot go.</summary>
    internal static int? Quote(CampaignSim sim, BaseDefinition b, out string why)
    {
        why = null;
        var port = PortFor(sim.State, b);
        if (port == null) { why = "no port: use an airlift"; return null; }
        if (Supply.SourceOf(sim.State, port) == null) { why = "no supply depot serves it"; return null; }
        var cargo = Cargo(sim, b);
        if (cargo == null) { why = "nothing lacking"; return null; }
        return Price(cargo);
    }

    /// <summary>Buys and sails a convoy to <paramref name="b"/>. Returns null on success, else the reason.</summary>
    internal static string Buy(CampaignSim sim, string side, BaseDefinition b) => Buy(sim, side, b, null);

    /// <summary>Buys a convoy carrying <paramref name="chosen"/> (null = everything the place lacks).</summary>
    internal static string Buy(CampaignSim sim, string side, BaseDefinition b, BaseStock chosen)
    {
        var state = sim.State;
        var port = PortFor(state, b);
        if (port == null) return "it has no port; use an airlift";
        var depot = Supply.SourceOf(state, port);
        if (depot == null) return "no supply depot serves it";
        var cargo = chosen ?? Cargo(sim, b);
        if (cargo == null || cargo.IsEmpty) return chosen != null ? "nothing chosen to send" : "it lacks nothing";
        cargo.BaseId = port.id;
        int price = Price(cargo);
        if (!Economy2027.TryPay(state, side, price, $"Supply convoy to {port.name}")) return $"not enough points ({price} needed)";
        var tf = sim.Supply.Sail(side, depot, port, cargo, fromDepot: true);
        if (tf == null)
        {
            state.Points[side] = state.PointsOf(side) + price; // refund: no convoy could be formed
            return "no merchant ships free at the depot";
        }
        state.Tell(side, $"Supply convoy bought: {tf.Name} sails from {depot.name} to {port.name} with {Tons(cargo):0} t.", MessageKind.Supply, MessageLevel.Notice, state.Position(port), tf.Id);
        return null;
    }
}
