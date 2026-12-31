using System;
using System.Collections.Generic;
using System.Linq;

namespace Pacific2027.Missiles;

/// <summary>A point on the map, kept free of core types so this logic runs in offline tests.</summary>
public readonly struct Geo
{
    public readonly double Lat, Lon;
    public Geo(double lat, double lon) { Lat = lat; Lon = lon; }

    public static double Nm(Geo a, Geo b)
    {
        const double r = 3440.065;
        double la1 = a.Lat * Math.PI / 180, la2 = b.Lat * Math.PI / 180;
        double dLa = la2 - la1, dLo = (b.Lon - a.Lon) * Math.PI / 180;
        double h = Math.Sin(dLa / 2) * Math.Sin(dLa / 2) + Math.Cos(la1) * Math.Cos(la2) * Math.Sin(dLo / 2) * Math.Sin(dLo / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>The point a share 0..1 of the way from a to b (straight line in lat/lon: fine at these ranges).</summary>
    public static Geo Along(Geo a, Geo b, double share)
    {
        double dLon = b.Lon - a.Lon;
        if (dLon > 180) dLon -= 360; else if (dLon < -180) dLon += 360;
        return new Geo(a.Lat + (b.Lat - a.Lat) * share, a.Lon + dLon * share);
    }
}

/// <summary>Anything that can shoot interceptors: a battery, or a ship (its magazine is the core's Hull.Ammo).</summary>
public sealed class Defender
{
    public string Id, Name, Side;
    public Geo At;
    /// <summary>Live magazine: ammo key -> rounds. Shots decrement it directly.</summary>
    public Dictionary<string, int> Rounds;
    public bool IsShip, AtSea;
    /// <summary>True when the defender sits at the place being struck (battery of that base, ship in that port, or the targeted group).</summary>
    public bool AtTarget;
    public Func<string, double> RangeOf = _ => 0;
    /// <summary>Kill-chance multiplier (commander effects; 1 = none).</summary>
    public double PkFactor = 1;
}

public sealed class Shot
{
    public Defender By;
    public string Ammo;
    public int Fired, Kills;
    public Geo Meet;
    public bool Midcourse;
}

public sealed class InterceptResult
{
    public int Fired, Killed, Leaked;
    public readonly List<Shot> Shots = new List<Shot>();
}

/// <summary>
/// Resolves one salvo against every defender that can reach it. Defenders always engage (no player prompt):
/// shoot-look-shoot in up to two waves, best Pk first, each round spent from the real magazine.
/// </summary>
public static class Interception
{
    public const double MidcourseCorridorNm = 150;

    public static InterceptResult Resolve(MissileData data, PoolDef pool, double knots, int count, Geo from, Geo target,
        IEnumerable<Defender> defenders, Random rng, int waves = 2)
    {
        var result = new InterceptResult { Fired = count };
        string threat = data.ThreatClass(pool, knots);
        bool ballistic = pool.Ballistic;
        double evasion = Math.Max(0, Math.Min(data.EvasionCap, pool.Evasion));
        double flightNm = Geo.Nm(from, target);

        // Warning time caps the waves: ballistic launches are seen at launch, cruise missiles at ~30 nm.
        double warningMin = ballistic ? flightNm / Math.Max(1, knots) * 60 : 30 / Math.Max(1, knots) * 60;
        if (warningMin < 2) waves = Math.Min(waves, 1);

        var options = new List<(Defender D, string Ammo, InterceptorDef Def, double Pk, bool Mid, Geo Meet)>();
        foreach (var d in defenders)
        {
            if (d.Rounds == null) continue;
            double toTarget = d.AtTarget ? 0 : Geo.Nm(d.At, target);
            foreach (var ammo in d.Rounds.Keys.ToList())
            {
                if (d.Rounds[ammo] <= 0) continue;
                var def = data.InterceptorFor(ammo);
                if (def == null) continue;
                double pk = Math.Min(0.99, def.PkAgainst(threat) * (1 - evasion) * d.PkFactor);
                if (pk <= 0) continue;
                if (def.PointDefence && !(d.AtTarget && d.IsShip)) continue;

                if (ballistic)
                {
                    if (def.MidcourseNm > 0 && d.IsShip && d.AtSea)
                    {
                        // Midcourse interceptors (SM-3) shoot from ships under the trajectory, anywhere along it past the boost phase.
                        if (pool.Kind == "rocket") continue;
                        var (offNm, share) = Nearest(from, target, d.At);
                        if (offNm <= Math.Min(def.MidcourseNm, MidcourseCorridorNm) && share > 0.1)
                            options.Add((d, ammo, def, pk, true, Geo.Along(from, target, Math.Min(share, 0.97))));
                    }
                    // Terminal / area defence around the target (THAAD, PAC-3, SM-6 close in).
                    else if (d.AtTarget || toTarget <= Math.Max(def.RadiusNm, d.IsShip && d.AtSea ? def.EngageNm : 0))
                        options.Add((d, ammo, def, pk, false, Geo.Along(target, from, Math.Min(0.9, def.EngageNm / Math.Max(1, flightNm)))));
                }
                else
                {
                    if (def.BallisticOnly) continue;
                    double reach = d.RangeOf(ammo);
                    if (data.RangeCap.TryGetValue(def.Key, out var cap)) reach = reach > 0 ? Math.Min(reach, cap) : cap;
                    if (reach <= 0) reach = def.CruiseEngageNm;
                    // Sea-skimmers are only seen over the radar horizon: a defender away from the target covers it from close by.
                    if (!d.AtTarget) reach = Math.Min(reach, data.CruiseHorizonNm);
                    if (d.AtTarget || toTarget <= reach)
                        options.Add((d, ammo, def, pk, false, Geo.Along(target, from, Math.Min(0.5, def.CruiseEngageNm / Math.Max(1, flightNm)))));
                }
            }
        }
        // Midcourse layers fire first (they meet the salvo earlier); within a layer the best Pk shoots first.
        options = options.OrderByDescending(o => o.Mid).ThenByDescending(o => o.Pk).ToList();

        int alive = count;
        var shots = new Dictionary<(Defender, string), Shot>();
        for (int wave = 0; wave < waves && alive > 0; wave++)
        {
            var channelsUsed = new Dictionary<Defender, int>();
            int killedThisWave = 0;
            for (int m = 0; m < alive; m++)
            {
                // Best available shooter for this missile in this wave.
                foreach (var o in options)
                {
                    if (o.D.Rounds[o.Ammo] <= 0) continue;
                    int cap = o.Def.Channels > 0 ? o.Def.Channels : 8;
                    channelsUsed.TryGetValue(o.D, out var used);
                    if (used >= cap) continue;
                    channelsUsed[o.D] = used + 1;
                    o.D.Rounds[o.Ammo]--;
                    if (!shots.TryGetValue((o.D, o.Ammo), out var shot))
                        shots[(o.D, o.Ammo)] = shot = new Shot { By = o.D, Ammo = o.Ammo, Meet = o.Meet, Midcourse = o.Mid };
                    shot.Fired++;
                    if (rng.NextDouble() < o.Pk) { shot.Kills++; killedThisWave++; }
                    break;
                }
            }
            alive -= killedThisWave;
        }
        result.Shots.AddRange(shots.Values);
        result.Killed = count - alive;
        result.Leaked = alive;
        return result;
    }

    /// <summary>Cross-track distance of p from the line a→b, and how far along (0..1) the nearest point is.</summary>
    public static (double OffNm, double Share) Nearest(Geo a, Geo b, Geo p)
    {
        double best = double.MaxValue, bestShare = 0;
        const int samples = 40;
        for (int i = 0; i <= samples; i++)
        {
            double s = (double)i / samples;
            double nm = Geo.Nm(Geo.Along(a, b, s), p);
            if (nm < best) { best = nm; bestShare = s; }
        }
        return (best, bestShare);
    }

    /// <summary>How many of the missiles that got through actually hit (accuracy and target size).</summary>
    public static int Hits(int through, double accuracy, double size, Random rng)
    {
        double p = 1 - Math.Pow(1 - Math.Max(0, Math.Min(1, accuracy)), size * size);
        int hits = 0;
        for (int i = 0; i < through; i++) if (rng.NextDouble() < p) hits++;
        return hits;
    }
}
