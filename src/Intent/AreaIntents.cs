using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Intent;

/// <summary>
/// Area intents: one order for a whole class of targets in a region, e.g. "strike the shore batteries in mainland
/// China". The staff builds the target list from what our side knows (the core's own sightings of each base:
/// shore batteries, SAM sites, aircraft, ships in port; located launchers), spreads missile salvos over it within
/// the loss tolerance, hands the targets to the bases and carriers under the commander for air raids, and strikes
/// each place off the list once it is silenced. The list is refreshed as new sightings come in.
/// </summary>
internal static class AreaIntents
{
    internal static readonly string[] Classes = { "ShoreBatteries", "AirDefences", "Airfields", "Shipping", "Launchers" };
    internal static readonly string[] ClassNames = { "Shore (anti-ship) batteries", "Air defences (SAM sites, batteries)", "Airfields", "Ports and shipping", "Missile launchers (located)" };
    internal static string[] Regions => Areas.Places.Regions.Select(r => r.Id).ToArray();
    internal static string[] RegionNames => Areas.Places.Regions.Select(r => r.Name).ToArray();
    internal static readonly string[] MeansChoices = { "Both", "Missiles", "Air" };
    internal static readonly string[] MeansNames = { "Missiles and air strikes", "Missiles only", "Air strikes only" };

    internal static string Describe(CommanderIntent i) => i.IsHunt
        ? $"fire {Salvo(i)} missiles at every {i.LauncherType ?? "missile"} brigade we spot" + (i.Region == "AnyInReach" ? "" : $" in {Name(RegionNames, Regions, i.Region)}")
        : (i.LauncherType == null ? "" : i.LauncherType + ": ") + $"{Name(ClassNames, Classes, i.TargetClass).ToLowerInvariant()} in {Name(RegionNames, Regions, i.Region)}, "
        + $"{Name(MeansNames, MeansChoices, i.Means).ToLowerInvariant()}, {i.LossTolerance.ToLowerInvariant()} losses acceptable";

    private static string Salvo(CommanderIntent i) => i.SalvoMin == i.SalvoMax ? $"{i.SalvoMin}" : $"{i.SalvoMin} to {i.SalvoMax}";

    private static string Name(string[] names, string[] keys, string key) => names[Math.Max(0, Array.IndexOf(keys, key))];

    internal static bool InRegion(CampaignState state, BaseDefinition b, string region)
    {
        var r = Areas.Places.Region(region);
        if (r == null) return true;
        return (r.Nations == null || r.Nations.Contains(b.nation))
               && (r.Bases == null || r.Bases.Contains(b.id))
               && (r.NotBases == null || !r.NotBases.Contains(b.id))
               && (r.Near == null || r.Near.Length != 2 || Geo.Nm(new Geo(b.lat, b.lon), new Geo(r.Near[0], r.Near[1])) <= r.WithinNm);
    }

    /// <summary>Targets of the class in the region, as our side knows them now (most valuable first).</summary>
    internal static List<string> Find(CampaignSim sim, AddonState addon, CommanderIntent i)
    {
        var state = sim.State;
        string side = i.SideId;
        if (i.TargetClass == "Launchers")
            return addon.Brigades.Where(b => !b.Destroyed && b.Side != side && b.RevealedHour.HasValue)
                .Where(b => Wanted(state, MissileData.For(state.Definition.FilePath), i, b))
                .Select(b => b.Id).ToList();

        var list = new List<(string Id, double Score)>();
        foreach (var b in state.Definition.bases)
        {
            var owner = state.OwnerOf(b.id);
            if (owner == null || owner == side || !InRegion(state, b, i.Region)) continue;
            var seen = sim.Invasions.Known(side, b);
            int ours = addon.Batteries.Count(x => !x.Destroyed && x.BaseId == b.id);
            double score = 0;
            switch (i.TargetClass)
            {
                case "ShoreBatteries": score = seen?.Batteries ?? 0; break;
                case "AirDefences": score = (seen?.SamSites ?? 0) + (Satellites.Known(state, addon, side, b, MissileWar.Hour(state)) ? ours : 0); break;
                case "Airfields": score = b.kind == BaseKind.AirBase ? 1 + (seen?.Aircraft ?? 0) : 0; break;
                case "Shipping": score = seen?.ShipsInPort ?? 0; break;
            }
            if (score > 0) list.Add((b.id, score));
        }
        return list.OrderByDescending(x => x.Score).Select(x => x.Id).ToList();
    }

    /// <summary>Whether a brigade is of the missile type and in the region the order names.</summary>
    private static bool Wanted(CampaignState state, MissileData data, CommanderIntent i, MissileBrigade b) =>
        (i.LauncherType == null || data != null && b.Stock.Keys.Any(k => data.Pools.TryGetValue(k, out var p) && IntentParser.OfType(p.Label, i.LauncherType)))
        && RegionOfPoint(state, new Geo(b.Lat, b.Lon), i.Region);

    // ---- standing orders to fire at launchers as they are spotted (run with the counter-battery fire, not the half-hour pass) ----

    /// <summary>The standing order that covers this enemy brigade, if any: it takes the place of the staff's own counter-battery fire.</summary>
    internal static CommanderIntent HuntFor(CampaignState state, AddonState addon, MissileData data, string side, MissileBrigade target, double now) =>
        addon.Intents.LastOrDefault(i => i.IsHunt && i.Status == "Active" && i.SideId == side && now <= i.DeadlineHour && Wanted(state, data, i, target));

    /// <summary>One salvo at the brigade's present site, of the size ordered; none while too few missiles can arrive before it leaves.</summary>
    internal static void HuntFire(CampaignSim sim, AddonState addon, MissileData data, CommanderIntent i, MissileBrigade target, double leaves, double now)
    {
        string site = $"{target.Id}#{target.SiteVersion}";
        if (i.LastStruck.ContainsKey(site)) return; // had its salvo; it gets another when found at a new site
        var at = new Geo(target.Lat, target.Lon);
        var ready = new List<(PoolDef Pool, int Count)>();
        foreach (var p in data.Pools.Values.Where(p => p.Side == i.SideId && (p.Ballistic || !p.AntiShip)).OrderByDescending(p => MissileWar.KnotsOf(sim, p)))
        {
            double knots = MissileWar.KnotsOf(sim, p);
            int n = addon.Brigades.Where(b => !b.Destroyed && b.Side == i.SideId && now >= b.ReadyAtHour && now >= b.MovingUntilHour && b.Stock.ContainsKey(p.Id))
                .Where(b => Geo.Nm(new Geo(b.Lat, b.Lon), at) is var nm && nm <= p.RangeNm && now + nm / Math.Max(1, knots) + 0.1 <= leaves)
                .Sum(b => b.Stock[p.Id]);
            if (n > 0) ready.Add((p, n));
        }
        int total = ready.Sum(x => x.Count), want = i.SalvoFor(target.Launchers, total);
        if (want <= 0)
        {
            if (i.LastStruck.ContainsKey("held:" + site)) return;
            i.LastStruck["held:" + site] = now;
            i.Log.Add($"{target.Name}: held fire, {total} missiles could arrive in time.");
            Intents.TellFromStaff(sim, i, $"{target.Name} located, but only {total} missiles can reach it before it moves: holding fire (you ordered at least {i.SalvoMin}).", MessageLevel.Notice);
            return;
        }
        int strike = addon.NewId(), fired = 0;
        foreach (var (p, n) in ready)
            if (fired < want) fired += MissileWar.Launch(sim, addon, data, p, Math.Min(n, want - fired), "brigade", target.Id, target.Name, at, strike, target.SiteVersion);
        if (fired == 0) return;
        i.LastStruck[site] = i.LastStruck[target.Id] = i.LastActionHour = now;
        i.MissilesFired += fired;
        Seen(i, target.Id);
        i.Log.Add($"{fired} missiles fired at {target.Name}.");
        Intents.TellFromStaff(sim, i, $"firing {fired} missiles at {target.Name}.", MessageLevel.Notice);
    }

    private static void Seen(CommanderIntent i, string id)
    {
        if (!i.Targets.Contains(id)) i.Targets.Add(id);
        if (i.LastStruck.ContainsKey("seen:" + id)) return;
        i.LastStruck["seen:" + id] = 0;
        i.TargetsFound++;
    }

    internal static string HuntProgress(CommanderIntent i) =>
        $"{i.TargetsFound} brigade(s) spotted, {i.Silenced.Count} destroyed, {i.MissilesFired} missiles fired";

    private static bool RegionOfPoint(CampaignState state, Geo at, string region)
    {
        if (region == "AnyInReach") return true;
        // A launcher belongs to the region of the nearest base.
        var nearest = state.Definition.bases.OrderBy(b => Geo.Nm(new Geo(b.lat, b.lon), at)).FirstOrDefault();
        return nearest != null && InRegion(state, nearest, region);
    }

    /// <summary>Whether the target has been dealt with (the truth, not our picture of it).</summary>
    internal static bool Silenced(CampaignSim sim, AddonState addon, CommanderIntent i, string id)
    {
        var state = sim.State;
        if (i.TargetClass == "Launchers")
        {
            var bde = addon.Brigades.FirstOrDefault(b => b.Id == id);
            return bde == null || bde.Destroyed || !bde.RevealedHour.HasValue; // gone, or slipped away (re-listed if found again)
        }
        var b = state.Base(id);
        if (b == null || state.OwnerOf(id) == i.SideId) return true;
        var truth = sim.Invasions.Survey(b);
        switch (i.TargetClass)
        {
            case "ShoreBatteries": return truth.Batteries == 0;
            case "AirDefences": return truth.SamSites == 0 && !addon.Batteries.Any(x => !x.Destroyed && x.BaseId == id);
            case "Airfields": return state.RunwayDamagedUntil.TryGetValue(id, out var u) && (u - state.Now).TotalHours >= 24;
            case "Shipping": return !state.TaskForces.Any(t => t.PortId == id && t.Ships.Count > 0);
            default: return false;
        }
    }

    internal static double Gap(CommanderIntent i) => i.LossTolerance == "High" ? 6 : i.LossTolerance == "Moderate" ? 12 : 24;

    /// <summary>One staff pass: refresh the list, strike off what is silenced, and fire missiles within the budget.</summary>
    internal static void Pass(CampaignSim sim, AddonState addon, MissileData data, CommanderIntent i, double now)
    {
        // Refresh: add newly seen targets, drop silenced ones.
        foreach (var id in Find(sim, addon, i))
            if (!i.Targets.Contains(id) && !i.Silenced.Contains(id)) { if (i.IsHunt) Seen(i, id); else { i.Targets.Add(id); i.TargetsFound++; } }
        foreach (var id in i.Targets.ToList())
            if (Silenced(sim, addon, i, id))
            {
                i.Targets.Remove(id);
                bool gone = i.TargetClass != "Launchers" || addon.Brigades.FirstOrDefault(b => b.Id == id)?.Destroyed != false;
                if (gone) i.Silenced.Add(id);
                i.Log.Add($"{TargetName(sim, addon, id)}: {(gone ? "silenced" : "moved on, no longer located")}.");
            }

        if (data == null || i.Means == "Air" || i.IsHunt) return; // a standing order fires from HuntFire
        int budget = i.LossTolerance == "High" ? 96 : i.LossTolerance == "Moderate" ? 48 : 24;
        foreach (var id in i.Targets)
        {
            if (budget <= 0) break;
            if (i.LastStruck.TryGetValue(id, out var last) && now - last < Gap(i)) continue;
            if (addon.Salvos.Any(s => s.TargetId == id && s.Side == i.SideId)) continue;
            int fired = FireAt(sim, addon, data, i, id, Math.Min(budget, Want(sim, i, id)));
            if (fired > 0)
            {
                budget -= fired;
                i.MissilesFired += fired;
                i.LastStruck[id] = now;
                i.LastActionHour = now;
            }
        }
    }

    private static int Want(CampaignSim sim, CommanderIntent i, string id)
    {
        if (i.TargetClass == "Launchers") return 8;
        var b = sim.State.Base(id);
        var seen = b == null ? null : sim.Invasions.Known(i.SideId, b);
        switch (i.TargetClass)
        {
            case "ShoreBatteries": return Math.Min(16, 4 * Math.Max(1, seen?.Batteries ?? 1));
            case "AirDefences": return Math.Min(16, 4 * Math.Max(1, seen?.SamSites ?? 1));
            case "Shipping": return Math.Min(24, 4 * Math.Max(1, seen?.ShipsInPort ?? 1));
            default: return 12;
        }
    }

    private static int FireAt(CampaignSim sim, AddonState addon, MissileData data, CommanderIntent i, string id, int want)
    {
        if (i.TargetClass == "Launchers")
        {
            var bde = addon.Brigades.FirstOrDefault(b => b.Id == id);
            if (bde == null) return 0;
            var at = new Geo(bde.Lat, bde.Lon);
            int fired = 0;
            foreach (var p in data.Pools.Values.Where(p => p.Side == i.SideId && p.Ballistic).OrderByDescending(p => MissileWar.KnotsOf(sim, p)))
            {
                if (fired >= want) break;
                fired += MissileWar.Launch(sim, addon, data, p, want - fired, "brigade", bde.Id, bde.Name, at, addon.NewId(), bde.SiteVersion);
            }
            return fired;
        }
        var b = sim.State.Base(id);
        if (b == null) return 0;
        return StrikeAi.Fire(sim, addon, data, i.SideId, "base", b.id, b.name, MissileWar.G(sim.State.Position(b)), want,
            preferAntiShip: i.TargetClass == "Shipping", keepReserve: i.LossTolerance != "High");
    }

    /// <summary>The next target for an air raid from <paramref name="from"/>: nearest one in reach not raided within the gap.</summary>
    internal static BaseDefinition NextAirTarget(CampaignSim sim, CommanderIntent i, GeoPoint? from, double now)
    {
        if (i.Means == "Missiles" || i.TargetClass == "Launchers") return null;
        return i.Targets.Select(id => sim.State.Base(id)).Where(b => b != null)
            .Where(b => !(i.LastStruck.TryGetValue(b.id, out var last) && now - last < Gap(i)))
            .Where(b => !from.HasValue || GeoPoint.DistanceNm(from.Value, sim.State.Position(b)) <= 700)
            .OrderBy(b => from.HasValue ? GeoPoint.DistanceNm(from.Value, sim.State.Position(b)) : 0)
            .FirstOrDefault();
    }

    internal static string TargetName(CampaignSim sim, AddonState addon, string id) =>
        sim.State.Base(id)?.name ?? addon.Brigades.FirstOrDefault(b => b.Id == id)?.Name ?? id;

    internal static IEnumerable<string> PlanFor(CampaignSim sim, AddonState addon, CommanderIntent i)
    {
        int n = i.Targets.Count;
        if (i.IsHunt)
        {
            yield return n == 0 ? "1. None located now: I fire when satellites find one or one gives itself away by firing."
                : $"1. {n} located now: " + string.Join(", ", i.Targets.Take(6).Select(id => TargetName(sim, addon, id))) + (n > 6 ? ", ..." : "") + ".";
            yield return $"2. One salvo of {Salvo(i)} missiles at each, about four per launcher, and again when it is found at a new site.";
            yield return $"3. I hold fire when fewer than {i.SalvoMin} can arrive before it moves. National reserves are not spared.";
            yield break;
        }
        yield return n == 0
            ? "1. No such targets known yet: I'll add them as satellites and patrols find them."
            : $"1. {n} target(s) known: " + string.Join(", ", i.Targets.Take(6).Select(id => TargetName(sim, addon, id))) + (n > 6 ? ", ..." : "") + ".";
        if (i.Means != "Air") yield return $"2. Missile salvos spread across them, up to {(i.LossTolerance == "High" ? 96 : i.LossTolerance == "Moderate" ? 48 : 24)} missiles per half hour, each place again every {Gap(i):0} h until silenced.";
        if (i.Means != "Missiles" && i.TargetClass != "Launchers") yield return $"{(i.Means == "Air" ? 2 : 3)}. Air raids from the bases and carriers under my command on the nearest targets in reach.";
        yield return "Last. Each place comes off the list once it is silenced; I report when the list is clear.";
    }
}
