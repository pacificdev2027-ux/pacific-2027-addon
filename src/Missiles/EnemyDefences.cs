using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// The computer's side buys base defences as the player does: from its nations' own lists (ground.defences), at the same
/// prices, delivery times, places and SAM limits, and only at bases that were struck lately, the hardest hit first.
/// The core pays such a side no daily income (its reinforcements come free), so it has a purse for this alone: a share of
/// what its bases would earn (p2027EnemyDefences). Its points stay for its missile production.
/// </summary>
internal static class EnemyDefences
{
    internal static void Step(CampaignSim sim, AddonState addon, MissileData data, double now)
    {
        var state = sim.State;
        if (!Settings.EnemyBuysDefences.Value || data.EnemyDefenceShare <= 0 || Opening.OpeningDays.Rolling) return;
        double day = Math.Floor(now / 24);
        foreach (var side in state.Definition.sides.Select(s => s.id).Where(id => !state.IsPlayerSide(id)))
        {
            if (!addon.DefencePurses.TryGetValue(side, out var purse)) addon.DefencePurses[side] = purse = new DefencePurse { Day = day - 1 };
            if (day <= purse.Day) continue;
            double income = sim.Economy.IncomePerDay(side) * data.EnemyDefenceShare * (day - purse.Day);
            purse.Day = day;
            purse.Points = Math.Min(data.EnemyDefenceMost, purse.Points + income);
            var struck = Struck(state, addon, data, side, now);
            for (int n = 0; n < data.EnemyDefencesPerDay; n++)
                if (!BuyOne(sim, addon, data, side, purse, struck)) break;
        }
    }

    /// <summary>Its bases struck in the last days, by how often, and whether ballistic missiles were among it.</summary>
    private static List<(BaseDefinition Base, int Times, bool Ballistic)> Struck(CampaignState state, AddonState addon, MissileData data, string side, double now)
    {
        double days = data.EnemyDefenceMemoryDays;
        var times = new Dictionary<string, int>();
        foreach (var r in state.Reports)
            if (r.StrikeOn != null && r.Striker != null && r.Striker != side && (state.Now - r.At).TotalDays <= days)
                times[r.StrikeOn] = times.TryGetValue(r.StrikeOn, out var n) ? n + 1 : 1;
        // The missile war's own reports also know the strikes that were all shot down.
        var ballistic = new HashSet<string>();
        var fast = data.Pools.Values.Where(p => p.Ballistic && p.Side != side).Select(p => p.Label + " strike on ").ToList();
        foreach (var r in addon.Reports)
        {
            if (r.Side == side || now - r.Hour > days * 24 || r.TargetName == null) continue;
            if (!times.ContainsKey(r.TargetName)) times[r.TargetName] = 1;
            if (r.Summary != null && fast.Any(r.Summary.StartsWith)) ballistic.Add(r.TargetName);
        }
        return state.Definition.bases.Where(b => b.name != null && times.ContainsKey(b.name) && state.OwnerOf(b.id) == side)
            .Select(b => (b, times[b.name], ballistic.Contains(b.name))).OrderByDescending(x => x.Item2).ThenBy(x => x.Item1.id, StringComparer.Ordinal).ToList();
    }

    private static bool BuyOne(CampaignSim sim, AddonState addon, MissileData data, string side, DefencePurse purse, List<(BaseDefinition Base, int Times, bool Ballistic)> struck)
    {
        var inv = sim.Invasions;
        foreach (var (b, _, ballistic) in struck)
        {
            var wanted = Wanted(inv, sim.State, data, b, ballistic);
            if (wanted == null) continue;
            var (points, days) = Invasions.PriceOf(wanted.tier);
            if (points > purse.Points) return false; // saves up for it: the hardest hit base comes first
            purse.Points -= points;
            var state = sim.State;
            state.BuildOrders.Add(new BuildOrder
            {
                Id = state.NextId(), SideId = side, UnitIni = wanted.unit, BaseId = inv.PlaceKey(b), Defence = true, Cost = points, Days = days,
                Ordered = state.Now, Started = state.Now,
            });
            Plugin.Log.LogInfo($"Enemy defences: {side} orders {wanted.name ?? wanted.unit} for {b.name} ({points} points, {purse.Points:0} left).");
            return true;
        }
        return false;
    }

    /// <summary>Against ballistic missiles their interceptors first; else the SAM site it has fewest of (the better of equals), then a radar.</summary>
    private static DefenceOffer Wanted(Invasions inv, CampaignState state, MissileData data, BaseDefinition b, bool ballistic)
    {
        string place = inv.PlaceKey(b);
        if (state.OwnerOf(place) != state.OwnerOf(b.id)) return null;
        var offers = inv.OffersAt(b).Where(o => o.unit != null && !Full(inv, state, b, o)).ToList();
        if (ballistic && offers.FirstOrDefault(o => data.MissileOnlyUnits.ContainsKey(o.unit)) is DefenceOffer abm) return abm;
        var here = inv.StoredAt(b).Select(d => d.UnitIni).Concat(state.BuildOrders.Where(o => o.Defence && o.BaseId == place).Select(o => o.UnitIni)).ToList();
        return offers.Where(o => !data.MissileOnlyUnits.ContainsKey(o.unit) && Invasions.KindOf(o.unit) == DefenderKind.Sam)
                   .OrderBy(o => here.Count(u => u == o.unit)).ThenByDescending(o => Invasions.PriceOf(o.tier).Points).FirstOrDefault()
               ?? offers.FirstOrDefault(o => Invasions.KindOf(o.unit) == DefenderKind.Radar && !here.Contains(o.unit));
    }

    /// <summary>The limits of the Defences tab (Invasions.DefenceRefused), which answers for the player's bases only.</summary>
    private static bool Full(Invasions inv, CampaignState state, BaseDefinition b, DefenceOffer offer)
    {
        if (BoughtBatteries.Enough(inv, b, offer.unit, out _)) return true;
        var (places, sams) = inv.LimitsOf(b);
        int used = inv.PlacesUsed(b) + inv.OnOrderAt(b);
        if (used >= places || used + inv.TroopsOf(b) >= inv._battles.LandRoom(b)) return true;
        return Invasions.KindOf(offer.unit) == DefenderKind.Sam
               && inv.SamSitesAt(b) + inv.OnOrderAt(b, o => Invasions.KindOf(o.UnitIni) == DefenderKind.Sam) >= sams;
    }
}
