using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// How a computer-run side uses its missile brigades: an opening barrage on the first day, then a raid every
/// few days ("aiRaidDays"), plus anti-ship shots at enemy groups at sea that its own forces can see.
/// Also used for the player's side when a commander is given a missile-strike intent.
/// </summary>
internal static class StrikeAi
{
    private static readonly string[] KindOrder = { "rocket", "srbm", "cruise", "mrbm", "glide", "irbm" };

    /// <summary>
    /// Prepares and supports the side's own landings: while a landing fleet closes on its objective, the defences around
    /// the landing point (shore batteries, SAM sites, missile batteries within 120 nm) are struck, without holding a reserve,
    /// every 12 hours until the landing goes in.
    /// </summary>
    internal static void SupportLandings(CampaignSim sim, AddonState addon, MissileData data, string side, double now)
    {
        var state = sim.State;
        foreach (var tf in state.TaskForces.Where(t => t.SideId == side && t.AtSea && t.Mission != null))
        {
            var kind = tf.Mission.Kind;
            if (kind != MissionKind.Invade && kind != MissionKind.LandBeach && kind != MissionKind.CoverLanding) continue;
            var objective = !string.IsNullOrEmpty(tf.Mission.BaseId) && state.Base(tf.Mission.BaseId) != null
                ? state.Position(state.Base(tf.Mission.BaseId)) : tf.Mission.Point;
            var at = MissileWar.G(objective);
            if (Geo.Nm(MissileWar.G(tf.Position), at) > 500) continue;
            foreach (var b in state.Definition.bases)
            {
                string owner = state.OwnerOf(b.id);
                if (owner == null || owner == side || Geo.Nm(new Geo(b.lat, b.lon), at) > 120) continue;
                string key = $"{side}:landing:{b.id}";
                if (addon.LastRaidHour.TryGetValue(key, out var last) && now - last < 12) continue;
                if (addon.Salvos.Any(s => s.TargetId == b.id && s.Side == side)) continue;
                var seen = sim.Invasions.Known(side, b);
                int defences = (seen?.Batteries ?? 0) + (seen?.SamSites ?? 0) + addon.Batteries.Count(x => !x.Destroyed && x.BaseId == b.id);
                if (defences == 0) continue;
                int fired = Fire(sim, addon, data, side, "base", b.id, b.name, new Geo(b.lat, b.lon), Math.Min(24, Math.Max(8, 4 * defences)), keepReserve: false);
                if (fired > 0)
                {
                    addon.LastRaidHour[key] = now;
                    Plugin.Log.LogInfo($"{side} missile strike on {b.name} ahead of its landing ({fired} missiles).");
                }
            }
        }
    }

    internal static void Plan(CampaignSim sim, AddonState addon, MissileData data, string side, double now)
    {
        var state = sim.State;
        SupportLandings(sim, addon, data, side, now);
        bool opening = now - addon.SeededHour < 24 && !addon.LastRaidHour.ContainsKey(side);
        addon.LastRaidHour.TryGetValue(side, out var last);
        bool raidDue = opening || (addon.LastRaidHour.ContainsKey(side) && now - last >= data.RaidDays * 24);

        if (raidDue)
        {
            int targets = opening ? 8 : 4;
            int fired = 0;
            foreach (var (b, score) in Targets(sim, addon, side).Take(targets))
            {
                int ships = state.TaskForces.Where(t => t.PortId == b.id).Sum(t => t.Ships.Count);
                int want = ships > 0 ? Math.Min(24, 4 * ships + 8) : (b.kind == BaseKind.AirBase ? 12 : 8);
                fired += Fire(sim, addon, data, side, "base", b.id, b.name, MissileWar.G(state.Position(b)), want,
                    preferAntiShip: ships > 0, keepReserve: !opening);
            }
            // Retry in 6 h if nothing could be fired (no brigade in reach or no stock), else wait for the next raid.
            addon.LastRaidHour[side] = fired > 0 ? now : now - data.RaidDays * 24 + 6;
        }

        // Anti-ship shots at seen groups at sea, at most one strike in flight per group.
        foreach (var tf in state.TaskForces.Where(t => t.AtSea && t.SideId != side && t.Ships.Count > 0))
        {
            string id = tf.Id.ToString();
            if (addon.Salvos.Any(s => s.TargetId == id)) continue;
            if (!Seen(state, side, MissileWar.G(tf.Position))) continue;
            bool capital = tf.Ships.Any(h => h.UnitIni != null && (h.UnitIni.Contains("_cv") || h.UnitIni.Contains("_lh")));
            if (!capital && tf.Ships.Count < 3) continue;
            Fire(sim, addon, data, side, "group", id, tf.Name, MissileWar.G(tf.Position), capital ? 12 : 6, preferAntiShip: true, antiShipOnly: true, keepReserve: true);
        }
    }

    /// <summary>Enemy bases worth a missile strike for <paramref name="side"/>, best first.</summary>
    internal static IEnumerable<(BaseDefinition Base, double Score)> Targets(CampaignSim sim, AddonState addon, string side)
    {
        var state = sim.State;
        var list = new List<(BaseDefinition, double)>();
        foreach (var b in state.Definition.bases)
        {
            string owner = state.OwnerOf(b.id);
            if (owner == null || owner == side) continue;
            if (addon.Salvos.Any(s => s.TargetId == b.id)) continue;
            if (!Satellites.Known(state, addon, side, b, MissileWar.Hour(state))) continue;
            double aircraft = state.Squadrons.Where(q => q.BaseId == b.id).Sum(q => q.Airframes.Count);
            double ships = state.TaskForces.Where(t => t.PortId == b.id).Sum(t => t.Ships.Count);
            double batteries = addon.Batteries.Count(x => !x.Destroyed && x.BaseId == b.id);
            double score = aircraft + 3 * ships + 4 * batteries + (b.kind == BaseKind.AirBase ? 2 : 0);
            if (score > 0) list.Add((b, score));
        }
        return list.OrderByDescending(x => x.Item2);
    }

    /// <summary>Fires up to <paramref name="want"/> missiles at a target from the cheapest suitable stocks in reach.</summary>
    internal static int Fire(CampaignSim sim, AddonState addon, MissileData data, string side, string kind, string id, string name,
        Geo target, int want, bool preferAntiShip = false, bool antiShipOnly = false, bool keepReserve = true, IEnumerable<string> onlyPools = null)
    {
        double now = MissileWar.Hour(sim.State);
        var pools = data.Pools.Values.Where(p => p.Side == side)
            .Where(p => onlyPools == null || onlyPools.Contains(p.Id))
            .Where(p => !antiShipOnly || p.AntiShip || p.Seeker)
            .Where(p => !keepReserve || Remaining(addon, p) >= 0.3 * Math.Max(1, p.Stock))
            .Where(p => addon.Brigades.Any(b => !b.Destroyed && b.Side == side && now >= b.ReadyAtHour
                                                && b.Stock.TryGetValue(p.Id, out var r) && r > 0
                                                && Geo.Nm(new Geo(b.Lat, b.Lon), target) <= p.RangeNm))
            .OrderByDescending(p => preferAntiShip && (p.AntiShip || p.Seeker))
            .ThenBy(p => Array.IndexOf(KindOrder, p.Kind) < 0 ? 9 : Array.IndexOf(KindOrder, p.Kind))
            .ToList();
        int strikeId = addon.NewId(), fired = 0;
        foreach (var p in pools)
        {
            if (fired >= want) break;
            fired += MissileWar.Launch(sim, addon, data, p, want - fired, kind, id, name, target, strikeId);
        }
        return fired;
    }

    internal static int Remaining(AddonState addon, PoolDef p)
    {
        addon.PoolStock.TryGetValue(p.Id, out var national);
        return national + addon.Brigades.Sum(b => b.Stock.TryGetValue(p.Id, out var r) ? r : 0);
    }

    /// <summary>A side "sees" a point when one of its groups at sea, bases or flights is within 250 nm (a spotting proxy).</summary>
    /// <summary>A place <paramref name="side"/> can see well enough to aim at: within 250 nm of one of its own units or bases.</summary>
    internal static bool Seen(CampaignState state, string side, Geo at)
    {
        foreach (var m in state.Movers)
            if (m.SideId == side && Geo.Nm(MissileWar.G(m.Position), at) <= 250) return true;
        foreach (var b in state.Definition.bases)
            if (state.OwnerOf(b.id) == side && Geo.Nm(new Geo(b.lat, b.lon), at) <= 250) return true;
        return false;
    }
}
