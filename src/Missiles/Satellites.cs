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
/// Reconnaissance satellites and the daily intelligence summary. Each side gets a pass every six hours: enemy
/// ports and airfields within 1000 nm of its missile brigades are likely to be photographed, farther ones less so;
/// a pass can also locate a hidden enemy brigade (about 2% a day). Strikes need a recent sighting of the target.
/// At 06:00 the player gets an INTSUM: missiles fired both ways, interceptions, located launchers and stocks.
/// </summary>
internal static class Satellites
{
    internal const double SightingValidHours = 72;

    internal static void OpeningIntel(CampaignState state, AddonState addon)
    {
        double now = MissileWar.Hour(state);
        foreach (var side in state.Definition.sides.Select(s => s.id))
            foreach (var b in state.Definition.bases)
            {
                var owner = state.OwnerOf(b.id);
                if (owner != null && owner != side) Mark(addon, side, b.id, now);
            }
    }

    internal static void Step(CampaignSim sim, AddonState addon, MissileData data, double now)
    {
        var state = sim.State;
        var sides = state.Definition.sides.Select(s => s.id).ToList();
        for (int i = 0; i < sides.Count; i++)
        {
            string side = sides[i];
            addon.LastSatelliteHour.TryGetValue(side, out var last);
            double offset = i * data.SatellitePassHours / Math.Max(1, sides.Count);
            if (last > 0 && now - last < data.SatellitePassHours * Staff.CommanderEffects.SatelliteFactor(side)) continue;
            if (last <= 0 && (now % data.SatellitePassHours) < offset) continue;
            addon.LastSatelliteHour[side] = now;
            Pass(sim, addon, data, side, now, new Random((int)now * 31 + i));
        }
        Intsum(sim, addon, data, now);
    }

    private static void Pass(CampaignSim sim, AddonState addon, MissileData data, string side, double now, Random rng)
    {
        var state = sim.State;
        var own = addon.Brigades.Where(b => !b.Destroyed && b.Side == side).Select(b => new Geo(b.Lat, b.Lon)).ToList();
        foreach (var b in state.Definition.bases)
        {
            var owner = state.OwnerOf(b.id);
            if (owner == null || owner == side) continue;
            var at = new Geo(b.lat, b.lon);
            bool near = own.Any(o => Geo.Nm(o, at) <= 1000);
            double tau = near ? 12 : 24;
            if (rng.NextDouble() < 1 - Math.Exp(-data.SatellitePassHours / tau)) Mark(addon, side, b.id, now);
        }
        double locate = 1 - Math.Pow(0.98, data.SatellitePassHours / 24);
        foreach (var bde in addon.Brigades.Where(b => !b.Destroyed && b.Side != side && !b.RevealedHour.HasValue))
            if (rng.NextDouble() < locate) bde.RevealedHour = now;
    }

    internal static void Mark(AddonState addon, string side, string baseId, double hour)
    {
        if (!addon.Sightings.TryGetValue(side, out var seen)) addon.Sightings[side] = seen = new Dictionary<string, double>();
        seen[baseId] = hour;
    }

    /// <summary>Whether <paramref name="side"/> has seen the base recently (a satellite pass, or its own forces within 250 nm).</summary>
    internal static bool Known(CampaignState state, AddonState addon, string side, BaseDefinition b, double now)
    {
        if (addon.Sightings.TryGetValue(side, out var seen) && seen.TryGetValue(b.id, out var at) && now - at <= SightingValidHours) return true;
        var p = new Geo(b.lat, b.lon);
        foreach (var m in state.Movers)
            if (m.SideId == side && Geo.Nm(MissileWar.G(m.Position), p) <= 250) { Mark(addon, side, b.id, now); return true; }
        return false;
    }

    private static void Intsum(CampaignSim sim, AddonState addon, MissileData data, double now)
    {
        var state = sim.State;
        // Once a day at 06:00 campaign time.
        double day = Math.Floor((now - 6) / 24);
        if (addon.LastIntsumHour > 0 && Math.Floor((addon.LastIntsumHour - 6) / 24) == day) return;
        bool first = addon.LastIntsumHour <= 0;
        addon.LastIntsumHour = now;
        if (first) return;

        string me = state.PlayerSideId;
        var recent = addon.Reports.Where(r => now - r.Hour <= 24).ToList();
        var theirs = recent.Where(r => r.Side != me).ToList();
        var ours = recent.Where(r => r.Side == me).ToList();
        var lines = new List<string>
        {
            $"INTSUM. Last 24 h: the enemy fired {theirs.Sum(r => r.Fired)} missiles in {theirs.Count} strike(s); {theirs.Sum(r => r.Intercepted)} were intercepted, {theirs.Sum(r => r.Leaked)} hit.",
            $"We fired {ours.Sum(r => r.Fired)} in {ours.Count} strike(s): {ours.Sum(r => r.Intercepted)} shot down, {ours.Sum(r => r.Leaked)} hit.",
        };
        int located = addon.Brigades.Count(b => !b.Destroyed && b.Side != me && b.RevealedHour.HasValue);
        int lost = addon.Brigades.Count(b => b.Destroyed && b.Side != me);
        lines.Add($"Enemy missile brigades located now: {located}; destroyed so far: {lost}.");
        int bty = addon.Batteries.Count(b => b.Side == me && b.Destroyed);
        if (bty > 0) lines.Add($"Our batteries out of action: {bty}.");
        lines.Add(Supply.StocksLine(addon, data, me));
        state.Tell(me, string.Join(" ", lines), MessageKind.Other, MessageLevel.Routine);
    }
}
