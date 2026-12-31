using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.State;

namespace Pacific2027.Missiles;

/// <summary>
/// The strategic missile war, run each sim step after the core moves its salvos (postfix of BaseStrikes.FlySalvos).
/// Strikes never stop the clock: defenders in reach always engage, the damage is applied, and the defending side
/// gets one message, which only becomes an alert (and pauses) past the damage threshold in the settings.
/// </summary>
internal static class MissileWar
{
    internal static readonly DateTime Epoch = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    internal static double Hour(CampaignState s) => (s.Now - Epoch).TotalHours;
    internal static Geo G(GeoPoint p) => new Geo(p.Lat, p.Lon);
    internal static GeoPoint P(Geo g) => new GeoPoint(g.Lat, g.Lon);

    /// <summary>Core salvos we created for missiles that got through to a base: core salvo id -> our strike.</summary>
    internal static readonly Dictionary<int, PendingImpact> Impacts = new Dictionary<int, PendingImpact>();

    internal sealed class PendingImpact
    {
        public MissileSalvo Salvo;
        public InterceptResult Intercept;
        public int Hits;
        public double Weight;
    }

    /// <summary>The land target of an Admiralty strike order (a refinery, a radio station, a rail junction...), or null.</summary>
    internal static AdmiraltyOrder SiteOrder(CampaignState state, string targetId) =>
        targetId != null && targetId.StartsWith("site") && int.TryParse(targetId.Substring(4), out var id)
            ? state.AdmiraltyOrders.FirstOrDefault(o => o.Id == id && o.IsSite) : null;

    private static int _failures;

    /// <summary>Counts stocks and deploys the brigades and batteries as soon as a campaign opens (not at the first tick),
    /// so the Staff window shows them before the clock runs.</summary>
    internal static void EnsureSeeded(CampaignSim sim)
    {
        try
        {
            var data = MissileData.For(sim?.State?.Definition?.FilePath);
            if (data == null) return;
            var addon = AddonState.For(sim.State);
            if (!addon.Seeded) Seed(sim, addon, data);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Missile war seeding: " + ex.Message); }
    }

    internal static void Step(CampaignSim sim)
    {
        try
        {
            var state = sim.State;
            var data = MissileData.For(state.Definition?.FilePath);
            if (data == null) return;
            var addon = AddonState.For(state);
            if (!addon.Seeded) Seed(sim, addon, data);
            AirfieldStocks.Settle(state, addon);
            Staff.AirSafety.Sweep(sim);
            Staff.AirAssault.Step(sim, addon);
            Staff.TankerRebase.Step(sim, addon);

            double now = Hour(state);
            BoughtBatteries.Step(state, addon, data);
            EnemyDefences.Step(sim, addon, data, now);
            Supply.Step(sim, addon, data, now);
            Staff.FuelRescue.Step(sim, addon, data, now);
            Staff.FuelAsk.Quiet = true; // orders of our own, not the player's
            try { Staff.FuelReturn.Step(sim, addon, now); } finally { Staff.FuelAsk.Quiet = false; }
            Reload(addon, data, now);
            Satellites.Step(sim, addon, data, now);
            CounterBattery.Step(sim, addon, data, now);
            LauncherStrikes.Raid(sim, addon, now);
            if (Settings.EnemyMissileStrikes.Value)
                foreach (var side in state.Definition.sides.Select(x => x.id).Where(id => !state.IsPlayerSide(id)))
                    StrikeAi.Plan(sim, addon, data, side, now);

            foreach (var salvo in addon.Salvos.ToList())
            {
                double left = salvo.ArriveHour - now;
                if (!salvo.Engaged && left <= EngageLead(data, salvo)) Engage(sim, addon, data, salvo);
                if (left <= 0) Arrive(sim, addon, data, salvo);
            }
            addon.Tracks.RemoveAll(t => now > t.MeetHour + 0.25 || addon.Salvos.All(s => s.Id != t.SalvoId) && now > t.MeetHour);
            _failures = 0;
        }
        catch (Exception ex)
        {
            // Never let the add-on stop the core's simulation; report the first few failures only.
            if (_failures++ < 3) Plugin.Log.LogError("Missile war step failed: " + ex);
        }
    }

    // ---------------- seeding ----------------

    private static void Seed(CampaignSim sim, AddonState addon, MissileData data)
    {
        var state = sim.State;
        addon.SeededHour = Hour(state);
        AirfieldStocks.Begin(state, addon);
        foreach (var pool in data.Pools.Values)
            addon.PoolStock[pool.Id] = pool.Stock;

        var rng = new Random(state.Definition.Id.GetHashCode());
        foreach (var (poolId, count, home) in data.Battalions)
        {
            if (!data.Pools.TryGetValue(poolId, out var pool)) continue;
            Geo centre; double radius;
            if (data.Areas.TryGetValue(home, out var area)) { centre = new Geo(area.Lat, area.Lon); radius = area.RadiusNm; }
            else
            {
                var b = state.Base(home);
                if (b == null) continue;
                centre = G(state.Position(b)); radius = 20;
            }
            for (int i = 0; i < count; i++)
            {
                double bearing = rng.NextDouble() * 360, dist = radius * Math.Sqrt(rng.NextDouble()) * 0.7;
                var at = GeoPoint.Offset(P(centre), bearing, dist);
                int launchers = 12;
                int load = launchers * pool.RoundsPerLauncher;
                int taken = Math.Min(load, addon.PoolStock[pool.Id]);
                addon.PoolStock[pool.Id] -= taken;
                addon.Brigades.Add(new MissileBrigade
                {
                    Id = $"bde{addon.NewId()}", Name = $"{pool.Launcher ?? pool.Label} brigade {i + 1}",
                    Side = pool.Side, Nation = pool.Nation, Lat = at.Lat, Lon = at.Lon, Launchers = launchers, Home = home,
                    Stock = { [pool.Id] = taken },
                });
            }
        }

        MissileBrigade.NameApart(addon.Brigades);

        foreach (var (name, side, nation, baseId, units) in data.BatteryForces)
        {
            var b = state.Base(baseId);
            if (b == null) continue;
            var at = state.Position(b);
            int n = 0;
            foreach (var unit in units)
            {
                var key = unit.Split(new[] { " named " }, StringSplitOptions.None)[0].Trim();
                var battery = new Battery
                {
                    Id = $"bty{addon.NewId()}", Name = units.Count > 1 ? $"{name} {++n}" : name, Side = side, Nation = nation,
                    BaseId = baseId, Unit = key, Lat = at.Lat, Lon = at.Lon,
                };
                if (data.BatteryKits.TryGetValue(key, out var kit))
                    foreach (var kv in kit) battery.Rounds[kv.Key] = kv.Value;
                addon.Batteries.Add(battery);
            }
        }
        Satellites.OpeningIntel(state, addon);
        addon.Seeded = true;
        Plugin.Log.LogInfo($"Missile war seeded: {addon.Brigades.Count} brigades, {addon.Batteries.Count} batteries, {data.Pools.Count} missile stocks.");
    }

    private static void Reload(AddonState addon, MissileData data, double now)
    {
        foreach (var bde in addon.Brigades)
        {
            if (bde.Destroyed || now < bde.ReadyAtHour) continue;
            foreach (var poolId in bde.Stock.Keys.ToList())
            {
                if (!data.Pools.TryGetValue(poolId, out var pool)) continue;
                int full = bde.Launchers * pool.RoundsPerLauncher;
                int need = full - bde.Stock[poolId];
                if (need <= 0) continue;
                addon.PoolStock.TryGetValue(poolId, out var national);
                int take = Math.Min(need, national);
                bde.Stock[poolId] += take;
                addon.PoolStock[poolId] = national - take;
                Production.Used(addon, "pool:" + poolId, take, now);
            }
        }
    }

    // ---------------- launching ----------------

    internal static double KnotsOf(CampaignSim sim, PoolDef pool)
    {
        double k = 0;
        try { k = sim.Catalog.Weapon(pool.Ammo)?.SpeedKnots ?? 0; } catch { }
        if (k > 0) return k;
        switch (pool.Kind)
        {
            case "rocket": return 2500;
            case "srbm": return 4000;
            case "mrbm": return 6000;
            case "irbm": return 8000;
            case "glide": return 6000;
            default: return 500;
        }
    }

    /// <summary>Fires up to <paramref name="count"/> missiles of <paramref name="pool"/> from brigades in reach. Returns how many were fired.</summary>
    internal static int Launch(CampaignSim sim, AddonState addon, MissileData data, PoolDef pool, int count,
        string targetKind, string targetId, string targetName, Geo target, int strikeId, int targetSite = 0)
    {
        var state = sim.State;
        double now = Hour(state), knots = KnotsOf(sim, pool);
        int fired = 0;
        foreach (var bde in addon.Brigades
                     .Where(b => !b.Destroyed && b.Side == pool.Side && now >= b.ReadyAtHour && now >= b.MovingUntilHour && b.Stock.TryGetValue(pool.Id, out var r) && r > 0)
                     .Where(b => Geo.Nm(new Geo(b.Lat, b.Lon), target) <= pool.RangeNm)
                     .OrderBy(b => Geo.Nm(new Geo(b.Lat, b.Lon), target)))
        {
            if (fired >= count) break;
            int n = Math.Min(count - fired, bde.Stock[pool.Id]);
            bde.Stock[pool.Id] -= n;
            if (bde.Stock[pool.Id] == 0) bde.ReadyAtHour = now + pool.ReloadHours;
            var from = new Geo(bde.Lat, bde.Lon);
            double hours = Geo.Nm(from, target) / knots + (pool.Ballistic ? 0.1 : 0);
            addon.Salvos.Add(new MissileSalvo
            {
                Id = addon.NewId(), Side = pool.Side, Missile = pool.Id, Count = n, Alive = n,
                FromId = bde.Id, FromName = bde.Name, FromLat = from.Lat, FromLon = from.Lon,
                TargetKind = targetKind, TargetId = targetId, TargetName = targetName, ToLat = target.Lat, ToLon = target.Lon,
                LaunchHour = now, ArriveHour = now + hours, StrikeId = strikeId, TargetSite = targetSite,
            });
            CounterBattery.AfterLaunch(sim, bde, pool, now, new Random(addon.NextId * 7919 ^ (int)(now * 60)));
            fired += n;
        }
        return fired;
    }

    // ---------------- interception ----------------

    private static double EngageLead(MissileData data, MissileSalvo s)
    {
        var pool = data.Pools[s.Missile];
        // Ballistic threats are tracked from launch and met high and early; cruise missiles late, near the target.
        return pool.Ballistic ? Math.Max(0.05, (s.ArriveHour - s.LaunchHour) * 0.5) : 0.05;
    }

    private static void Engage(CampaignSim sim, AddonState addon, MissileData data, MissileSalvo s)
    {
        s.Engaged = true;
        var state = sim.State;
        var pool = data.Pools[s.Missile];
        string defender = DefendingSide(sim, s);
        if (defender == null) return;
        var target = new Geo(s.ToLat, s.ToLon);
        var from = new Geo(s.FromLat, s.FromLon);
        var defenders = Defenders(sim, addon, defender, s).ToList();
        var rng = new Random(s.Id * 7919 + (int)s.LaunchHour);
        var result = Interception.Resolve(data, pool, KnotsOf(sim, pool), s.Alive, from, target, defenders, rng);
        s.Alive = result.Leaked;
        LastIntercepts[s.Id] = result;

        double now = Hour(state);
        double flight = Math.Max(1, Geo.Nm(from, target));
        foreach (var shot in result.Shots)
        {
            // The interceptor meets the salvo where it is along its flight (midcourse shots well before arrival).
            double share = Math.Max(0, Math.Min(1, Geo.Nm(from, shot.Meet) / flight));
            double meetHour = s.LaunchHour + (s.ArriveHour - s.LaunchHour) * share;
            addon.Tracks.Add(new InterceptTrack
            {
                SalvoId = s.Id, Side = defender, ShooterId = shot.By.Id, ShooterName = shot.By.Name,
                Interceptor = shot.Ammo, Fired = shot.Fired, Kills = shot.Kills,
                FromLat = shot.By.At.Lat, FromLon = shot.By.At.Lon, MeetLat = shot.Meet.Lat, MeetLon = shot.Meet.Lon,
                FiredHour = now, MeetHour = Math.Max(now + 0.02, Math.Min(s.ArriveHour - 0.01, meetHour)), DefendedName = s.TargetName,
            });
        }
    }

    /// <summary>Intercept results of salvos still in flight, for the arrival report.</summary>
    internal static readonly Dictionary<int, InterceptResult> LastIntercepts = new Dictionary<int, InterceptResult>();

    private static string DefendingSide(CampaignSim sim, MissileSalvo s)
    {
        var state = sim.State;
        if (s.TargetKind == "site") return sim.Strikes?.SiteHolder(SiteOrder(state, s.TargetId));
        if (s.TargetKind == "base") return state.OwnerOf(s.TargetId);
        if (s.TargetKind == "brigade") return AddonState.For(state).Brigades.FirstOrDefault(b => b.Id == s.TargetId)?.Side;
        var tf = state.TaskForces.FirstOrDefault(t => t.Id.ToString() == s.TargetId);
        return tf?.SideId;
    }

    private static IEnumerable<Defender> Defenders(CampaignSim sim, AddonState addon, string side, MissileSalvo s)
    {
        var state = sim.State;
        foreach (var b in addon.Batteries.Where(x => !x.Destroyed && x.Side == side && !Supply.Captured(state, x)))
            yield return new Defender
            {
                Id = b.Id, Name = b.Name, Side = side, At = new Geo(b.Lat, b.Lon), Rounds = b.Rounds,
                AtTarget = s.TargetKind == "base" && b.BaseId == s.TargetId,
                PkFactor = Staff.CommanderEffects.PkFactor(side, false, s.Side),
            };
        var target = new Geo(s.ToLat, s.ToLon);
        foreach (var tf in state.TaskForces.Where(t => t.SideId == side))
        {
            var at = tf.AtSea ? G(tf.Position) : G(state.Position(state.Base(tf.PortId)));
            // Skip groups far from both the target and the flight path (cheap filter).
            if (Geo.Nm(at, target) > 1500) continue;
            bool atTarget = s.TargetKind == "base" ? tf.PortId == s.TargetId : tf.Id.ToString() == s.TargetId;
            foreach (var hull in tf.Ships)
                yield return new Defender
                {
                    Id = $"hull{hull.Id}", Name = string.IsNullOrEmpty(hull.Name) ? tf.Name : hull.Name, Side = side, At = at,
                    Rounds = hull.Ammo, IsShip = true, AtSea = tf.AtSea, AtTarget = atTarget,
                    RangeOf = ammo => { try { return sim.Catalog.Weapon(ammo)?.RangeNm ?? 0; } catch { return 0; } },
                    PkFactor = Staff.CommanderEffects.PkFactor(side, true, s.Side),
                };
        }
    }

    // ---------------- arrival ----------------

    private static void Arrive(CampaignSim sim, AddonState addon, MissileData data, MissileSalvo s)
    {
        addon.Salvos.Remove(s);
        var state = sim.State;
        var pool = data.Pools[s.Missile];
        LastIntercepts.TryGetValue(s.Id, out var intercept);
        LastIntercepts.Remove(s.Id);
        intercept = intercept ?? new InterceptResult { Fired = s.Count, Leaked = s.Alive };
        var rng = new Random(s.Id * 104729);

        if (s.TargetKind == "base")
        {
            var b = state.Base(s.TargetId);
            if (b == null || state.OwnerOf(b.id) == s.Side) { Report(sim, addon, s, intercept, 0, 0, "the place was already ours"); return; }
            int hits = Interception.Hits(s.Alive, Staff.CommanderEffects.Accuracy(s.Side, pool), 1.5, rng);
            int dp = HitBatteries(addon, s, hits, rng, Hour(state));
            if (hits == 0) { Report(sim, addon, s, intercept, hits, dp, null); return; }
            // The core applies the damage of the missiles that hit (runway, aircraft, ships in port, stocks) and writes
            // the battle report; ArrivePatch then folds its result into one message and applies the alert threshold.
            var core = new Salvo
            {
                Id = state.NextId(), Name = pool.Label, SideId = s.Side, Nation = pool.Nation, Position = state.Position(b),
                SpeedKnots = KnotsOf(sim, pool), Weapon = pool.Ammo, Count = hits, BaseId = b.id, LaunchedAt = state.Now,
                LaunchedFrom = new GeoPoint(s.FromLat, s.FromLon), Told = true,
                ByHisCommand = state.IsPlayerSide(s.Side), // else a career strike order would not count it
            };
            state.Salvos.Add(core);
            Impacts[core.Id] = new PendingImpact { Salvo = s, Intercept = intercept, Hits = hits };
            BatteryDamage[core.Id] = dp;
        }
        else if (s.TargetKind == "site")
        {
            var order = SiteOrder(state, s.TargetId);
            if (order == null || order.Status != OrderStatus.Active) { Report(sim, addon, s, intercept, 0, 0, "the order for it was already over"); return; }
            int hits = Interception.Hits(s.Alive, Staff.CommanderEffects.Accuracy(s.Side, pool), 1.5, rng);
            if (hits == 0) { Report(sim, addon, s, intercept, 0, 0, null); return; }
            // As for a base: the core decides what the hits do to it and whether the order is carried out.
            var core = new Salvo
            {
                Id = state.NextId(), Name = pool.Label, SideId = s.Side, Nation = pool.Nation, Position = order.Area,
                SpeedKnots = KnotsOf(sim, pool), Weapon = pool.Ammo, Count = hits, LaunchedAt = state.Now,
                LaunchedFrom = new GeoPoint(s.FromLat, s.FromLon), Told = true, ByHisCommand = state.IsPlayerSide(s.Side),
            };
            if (order.IsRailSite) core.RailNodeId = order.SiteRailId; else core.SiteOrderId = order.Id;
            state.Salvos.Add(core);
            Impacts[core.Id] = new PendingImpact { Salvo = s, Intercept = intercept, Hits = hits };
        }
        else if (s.TargetKind == "brigade")
        {
            string done = CounterBattery.Hit(addon, s, pool, rng, out int dp);
            Report(sim, addon, s, intercept, CounterBattery.HitsOf(dp, addon.Brigades.Any(b => b.Id == s.TargetId && b.Destroyed)), dp, done);
        }
        else
        {
            var tf = state.TaskForces.FirstOrDefault(t => t.Id.ToString() == s.TargetId);
            if (tf == null) { Report(sim, addon, s, intercept, 0, 0, "the group was no longer there"); return; }
            int hits = Interception.Hits(s.Alive, Staff.CommanderEffects.Accuracy(s.Side, pool), 1.0, rng);
            string done = HitShips(sim, tf, pool, hits, rng, out int dp);
            Report(sim, addon, s, intercept, hits, dp, done);
        }
    }

    internal static readonly Dictionary<int, int> BatteryDamage = new Dictionary<int, int>();

    /// <summary>Hits that land on the batteries at the struck base (each hit 30%): a hit battery loses its magazine and is out.</summary>
    private static int HitBatteries(AddonState addon, MissileSalvo s, int hits, Random rng, double now)
    {
        int points = 0;
        var here = addon.Batteries.Where(x => !x.Destroyed && x.BaseId == s.TargetId).ToList();
        for (int i = 0; i < hits && here.Count > 0; i++)
        {
            if (rng.NextDouble() >= 0.3) continue;
            var bty = here[rng.Next(here.Count)];
            bty.Destroyed = true;
            bty.RepairedAtHour = now + 10 * 24;
            foreach (var k in bty.Rounds.Keys.ToList()) bty.Rounds[k] = 0;
            here.Remove(bty);
            points += 3;
        }
        return points;
    }

    private static string HitShips(CampaignSim sim, TaskForce tf, PoolDef pool, int hits, Random rng, out int points)
    {
        points = 0;
        if (hits == 0 || tf.Ships.Count == 0) return null;
        double power = pool.Power;
        if (power <= 0) { try { power = sim.Catalog.Weapon(pool.Ammo)?.Power ?? 0; } catch { } }
        if (power <= 0) power = 300;
        var sunk = new List<string>();
        var damaged = new HashSet<string>();
        for (int i = 0; i < hits && tf.Ships.Count > 0; i++)
        {
            var hull = tf.Ships[rng.Next(tf.Ships.Count)];
            hull.Damage += Math.Min(1, power / 300 * 0.6);
            points += 2;
            if (hull.Damage >= 1)
            {
                tf.Ships.Remove(hull);
                sunk.Add(hull.Name);
                points += 8;
            }
            else damaged.Add(hull.Name);
        }
        var state = sim.State;
        if (tf.Ships.Count == 0) state.TaskForces.Remove(tf);
        else tf.SpeedKnots = Logistics.SpeedOf(tf, sim.Catalog);
        damaged.ExceptWith(sunk);
        var parts = new List<string>();
        if (sunk.Count > 0) parts.Add("sunk " + string.Join(", ", sunk));
        if (damaged.Count > 0) parts.Add("damaged " + string.Join(", ", damaged));
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    /// <summary>One message per strike to each side involved. Below the threshold it is routine (never pauses).</summary>
    internal static void Report(CampaignSim sim, AddonState addon, MissileSalvo s, InterceptResult ir, int hits, int points, string done, bool paper = false)
    {
        var state = sim.State;
        var data = MissileData.For(state.Definition.FilePath);
        var pool = data.Pools[s.Missile];
        string defender = DefendingSide(sim, s);
        string interceptors = string.Join("; ", ir.Shots.GroupBy(x => x.Ammo)
            .Select(g => $"{AmmoName(sim, g.Key)} ×{g.Sum(x => x.Fired)} from {string.Join(", ", g.Select(x => x.By.Name).Distinct().Take(3))}"));
        string text = $"{pool.Label} strike on {s.TargetName}: {s.Count} fired, {ir.Killed} intercepted"
                      + (interceptors.Length > 0 ? $" ({interceptors})" : "")
                      + $", {hits} hit" + (string.IsNullOrEmpty(done) ? "." : $": {done}.");

        // Our ships hit always count: the strike pauses the game and opens a window, whatever the damage threshold.
        bool shipsHit = s.TargetKind == "group" && hits > 0 && defender != null && state.IsPlayerSide(defender) && Settings.AlertOnShipHits.Value;
        bool alert = shipsHit || points >= Settings.AlertDamagePoints.Value && points > 0;
        addon.Reports.Add(new StrikeReport
        {
            StrikeId = s.StrikeId, Side = s.Side, TargetName = s.TargetName, Hour = Hour(state), Fired = s.Count,
            Intercepted = ir.Killed, Leaked = hits, DamagePoints = points, Summary = text, Alerted = alert, Launchers = s.TargetKind == "brigade",
        });
        if (addon.Reports.Count > 200) addon.Reports.RemoveRange(0, addon.Reports.Count - 200);

        var where = new GeoPoint(s.ToLat, s.ToLon);
        if (defender != null)
        {
            var level = alert ? MessageLevel.Alert : MessageLevel.Routine;
            var msg = state.Tell(defender, text, MessageKind.Air, level, where);
            if (alert && (Settings.PauseOnAlert.Value || shipsHit)) msg.Stops(FastForwardStop.BaseAttacked);
            if (shipsHit) ShipHitPopup.Show($"{pool.Label} strike hit {s.TargetName}", text, s.TargetKind == "group" ? s.TargetId : null, where);
        }
        if (s.Side != defender) state.Tell(s.Side, text, MessageKind.Air, s.Ordered ? MessageLevel.Notice : MessageLevel.Routine, where);
        // The campaign's own paper report of a strike says it all: our small window is only for strikes without one.
        if (s.Ordered && Settings.StrikeResults.Value && state.IsPlayerSide(s.Side) && !paper)
            ShipHitPopup.Show(s.TargetKind == "brigade" ? "Strike on launchers" : "Strike result", text, null, where, results: true);
    }

    internal static string AmmoName(CampaignSim sim, string ammo)
    {
        try { var n = sim.Catalog.AmmoName(ammo); if (!string.IsNullOrEmpty(n)) return n; } catch { }
        return ammo;
    }
}
