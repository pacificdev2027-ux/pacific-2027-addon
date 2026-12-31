using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// Shoot and scoot. A ballistic launch can give the brigade away (certainly with enemy forces within 300 nm,
/// rarely beyond 1200 nm). A located brigade can be hit until it has packed up and moved; the enemy fires at
/// it when its missiles can arrive in time. After packing up, a brigade drives to a new site in its area.
/// </summary>
internal static class CounterBattery
{
    /// <summary>Called for each brigade that has just fired.</summary>
    internal static void AfterLaunch(CampaignSim sim, MissileBrigade bde, PoolDef pool, double now, Random rng)
    {
        bde.LastFiredHour = now;
        if (!bde.MoveAtHour.HasValue) bde.MoveAtHour = now + pool.PackUpHours;
        if (!pool.Ballistic) return;
        double nearest = NearestEnemyNm(sim.State, bde);
        double p = nearest <= 300 ? 1 : nearest >= 1200 ? 0.1 : 1 - 0.9 * (nearest - 300) / 900;
        if (rng.NextDouble() < p) bde.RevealedHour = now;
    }

    internal static void Step(CampaignSim sim, AddonState addon, MissileData data, double now)
    {
        var rng = new Random((int)(now * 7) ^ addon.NextId);
        // Remember where each located brigade was, so the other side keeps a last-known position after it moves.
        foreach (var bde in addon.Brigades.Where(b => !b.Destroyed && b.RevealedHour.HasValue))
        {
            bde.SeenLat = bde.Lat; bde.SeenLon = bde.Lon; bde.SeenHour = now; bde.SeenSite = bde.SiteVersion;
        }
        if (Settings.LaunchersEvade.Value) Evade(addon, data, now);
        // Pack up and move.
        foreach (var bde in addon.Brigades.Where(b => !b.Destroyed && b.MoveAtHour.HasValue && now >= b.MoveAtHour.Value))
        {
            var pool = bde.Stock.Keys.Select(k => data.Pools.TryGetValue(k, out var p) ? p : null).FirstOrDefault(p => p != null);
            double road = pool?.RoadNmPerDay ?? 200;
            Relocate(sim, bde, data, rng);
            bde.MoveAtHour = null;
            bde.RevealedHour = null;
            bde.SiteVersion++;
            bde.LocatedSince = null;
            bde.Struck = false;
            bde.MovingUntilHour = now + 1.5 * 300 / Math.Max(50, road);
        }

        // Fire at located enemy brigades that are still on their site.
        foreach (var side in sim.State.Definition.sides.Select(s => s.id))
        {
            bool player = sim.State.IsPlayerSide(side);
            bool own = player ? Settings.PlayerCounterBattery.Value : Settings.EnemyMissileStrikes.Value;
            if (!own && !(player && addon.Intents.Any(i => i.IsHunt && i.Status == "Active"))) continue;
            foreach (var target in addon.Brigades.Where(b => !b.Destroyed && b.Side != side && b.RevealedHour.HasValue).ToList())
            {
                if (addon.Salvos.Any(s => s.TargetKind == "brigade" && s.TargetId == target.Id && s.Side == side)) continue;
                var tpool = target.Stock.Keys.Select(k => data.Pools.TryGetValue(k, out var p) ? p : null).FirstOrDefault(p => p != null);
                if (tpool != null && now < target.RevealedHour.Value + tpool.TargetingMinutes / 60) continue;
                // The player's standing order for these launchers decides on them alone, with its own salvo size.
                var order = player ? Intent.AreaIntents.HuntFor(sim.State, addon, data, side, target, now) : null;
                if (order != null)
                {
                    double leaves = target.MoveAtHour ?? double.PositiveInfinity;
                    if (leaves > now) Intent.AreaIntents.HuntFire(sim, addon, data, order, target, leaves, now);
                    continue;
                }
                if (!own) continue;
                double windowEnd = target.MoveAtHour ?? now;
                if (windowEnd <= now) continue;
                var at = new Geo(target.Lat, target.Lon);
                foreach (var p in data.Pools.Values.Where(p => p.Side == side && p.Ballistic)
                             .OrderByDescending(p => MissileWar.KnotsOf(sim, p)))
                {
                    double knots = MissileWar.KnotsOf(sim, p);
                    if (StrikeAi.Remaining(addon, p) < 0.25 * Math.Max(1, p.Stock)) continue;
                    bool inTime = addon.Brigades.Any(b => !b.Destroyed && b.Side == side && b.Stock.TryGetValue(p.Id, out var r) && r > 0
                                                          && Geo.Nm(new Geo(b.Lat, b.Lon), at) <= p.RangeNm
                                                          && now + Geo.Nm(new Geo(b.Lat, b.Lon), at) / knots + 0.1 <= windowEnd);
                    if (!inTime) continue;
                    int fired = MissileWar.Launch(sim, addon, data, p, 8, "brigade", target.Id, target.Name, at, addon.NewId(), target.SiteVersion);
                    if (fired > 0) break;
                }
            }
        }
    }

    /// <summary>
    /// A brigade whose site was struck packs up at once; one that has been located (by a satellite, or by a launch long ago)
    /// moves within 6 to 12 hours. Both sides alike, and it can be hit until it has gone.
    /// </summary>
    private static void Evade(AddonState addon, MissileData data, double now)
    {
        foreach (var bde in addon.Brigades.Where(b => !b.Destroyed))
        {
            if (!bde.RevealedHour.HasValue) bde.LocatedSince = null;
            else if (!bde.LocatedSince.HasValue) bde.LocatedSince = now;
            if (now < bde.MovingUntilHour || bde.MoveAtHour.HasValue) continue;
            double stay = 6 + new Random((bde.Id ?? "").Aggregate(17, (h, c) => unchecked(h * 31 + c)) ^ bde.SiteVersion).NextDouble() * 6;
            if (!bde.Struck && !(bde.LocatedSince.HasValue && now >= bde.LocatedSince.Value + stay)) continue;
            var pool = bde.Stock.Keys.Select(k => data.Pools.TryGetValue(k, out var p) ? p : null).FirstOrDefault(p => p != null);
            bde.MoveAtHour = now + (pool?.PackUpHours ?? 1);
        }
    }

    /// <summary>Missiles arriving at a brigade: they miss if it has moved; otherwise each hit kills a launcher.</summary>
    internal static string Hit(AddonState addon, MissileSalvo s, PoolDef pool, Random rng, out int points)
    {
        points = 0;
        var bde = addon.Brigades.FirstOrDefault(b => b.Id == s.TargetId);
        if (bde == null || bde.Destroyed) return "the launchers were already gone";
        if (bde.SiteVersion != s.TargetSite) return "the launchers had moved on: no hits";
        bde.Struck = true;
        int hits = Interception.Hits(s.Alive, Staff.CommanderEffects.Accuracy(s.Side, pool), 0.6, rng);
        bde.Launchers = Math.Max(0, bde.Launchers - hits);
        points = 2 * hits;
        if (bde.Launchers == 0)
        {
            bde.Destroyed = true;
            points += 6;
            return $"{bde.Name} destroyed";
        }
        return hits == 0 ? "no launchers hit" : $"{hits} launcher{(hits == 1 ? "" : "s")} of {bde.Name} destroyed, {bde.Launchers} left";
    }

    /// <summary>The missiles that hit, from the points <see cref="Hit"/> gave: 2 for each, and 6 more if they finished the brigade.</summary>
    internal static int HitsOf(int points, bool destroyed) => Math.Max(0, (points - (destroyed ? 6 : 0)) / 2);

    private static void Relocate(CampaignSim sim, MissileBrigade bde, MissileData data, Random rng)
    {
        Geo centre; double radius;
        if (bde.Home != null && data.Areas.TryGetValue(bde.Home, out var a)) { centre = new Geo(a.Lat, a.Lon); radius = a.RadiusNm; }
        else { centre = new Geo(bde.Lat, bde.Lon); radius = 20; }
        var p = DynamicCampaignMod.Core.Geo.GeoPoint.Offset(MissileWar.P(centre), rng.NextDouble() * 360, radius * Math.Sqrt(rng.NextDouble()) * 0.7);
        bde.Lat = p.Lat;
        bde.Lon = p.Lon;
    }

    private static double NearestEnemyNm(CampaignState state, MissileBrigade bde)
    {
        var at = new Geo(bde.Lat, bde.Lon);
        double best = double.MaxValue;
        foreach (var m in state.Movers)
            if (m.SideId != bde.Side) best = Math.Min(best, Geo.Nm(MissileWar.G(m.Position), at));
        foreach (var b in state.Definition.bases)
        {
            var owner = state.OwnerOf(b.id);
            if (owner != null && owner != bde.Side) best = Math.Min(best, Geo.Nm(new Geo(b.lat, b.lon), at));
        }
        return best;
    }
}
