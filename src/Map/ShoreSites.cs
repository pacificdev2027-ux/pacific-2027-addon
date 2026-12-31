using System;

namespace Pacific2027.Map;

/// <summary>
/// Where a coastal anti-ship battery can fire from: very low ground at the water's edge, with open water over a wide arc. Its missiles
/// go down to about 50 ft above the sea a few seconds after launch and do not follow the ground, so any higher ground is in their way:
/// the hill behind the beach, and just as much the far side of a bay or an island. Independent of the game. Heights in metres.
/// </summary>
internal static class ShoreSites
{
    /// <summary>Up to this cost a site is fine as it is.</summary>
    internal const double Good = 15;
    /// <summary>A site worse than this is not worth a move: most of its arc is shut.</summary>
    private const double Worst = 70;
    private const double ClearM = 10, SeaWithinNm = 3, OutNm = 45;
    private const int Arc = 50, Step = 5; // enemy ships move about: not only the way to the middle of the battle counts

    /// <summary>How bad a site is for firing about a bearing: 100 when nothing can get out. Null: not on firm land.</summary>
    internal static double? Cost(Func<double, double, double?> height, double lat, double lon, double bearing, double enough = double.MaxValue)
    {
        double here = height(lat, lon) ?? -1;
        if (here < 4) return null;
        for (int b = 0; b < 360; b += 90) if (At(height, lat, lon, b, 0.05) < 1) return null; // no spit or rock
        double all = 0;
        for (int a = -Arc; a <= Arc; a += Step) all += Weight(a);
        double cost = here / 4;
        for (int k = 0; k <= Arc; k += Step) // from the middle outwards, so that a shut one is found soon
            foreach (int a in k == 0 ? new[] { 0 } : new[] { k, -k })
            {
                double sea = Open(height, lat, lon, bearing + a, OutNm);
                cost += Weight(a) / all * (sea < 0 ? 100 : sea * 8);
                if (cost >= enough) return cost;
            }
        return cost;
    }

    private static double Weight(int off) => 1.25 - Math.Abs(off) / (double)Arc;

    private static double At(Func<double, double, double?> height, double lat, double lon, double bearing, double nm)
    {
        double b = bearing * Math.PI / 180;
        return height(lat + Math.Cos(b) * nm / 60, lon + Math.Sin(b) * nm / 60 / Math.Cos(lat * Math.PI / 180)) ?? -1;
    }

    /// <summary>How far the water is along a bearing, or -1 when higher ground stands in a sea-skimming missile's way within the distance given.</summary>
    internal static double Open(Func<double, double, double?> height, double lat, double lon, double bearing, double nm)
    {
        double sea = -1;
        for (double d = 0.1; d <= nm; d += sea < 0 ? 0.1 : 0.25)
        {
            double h = At(height, lat, lon, bearing, d);
            if (h > ClearM) return -1;
            if (h < 0 && sea < 0) sea = d;
            if (sea < 0 && d > SeaWithinNm) return -1;
        }
        return sea < 0 ? 0 : sea;
    }

    /// <summary>The best free site within a distance, or null when the present one is fine or nothing much better is near.</summary>
    internal static (double Lat, double Lon)? Better(Func<double, double, double?> height, double lat, double lon, double bearing, double nm, Func<double, double, bool> free)
    {
        double now = Cost(height, lat, lon, bearing) ?? 200;
        if (now <= Good) return null;
        double best = Math.Min(now - 5, Worst), east = Math.Cos(lat * Math.PI / 180);
        (double, double)? found = null;
        for (double n = -nm; n <= nm; n += 0.2)
            for (double e = -nm; e <= nm; e += 0.2)
            {
                double far = Math.Sqrt(n * n + e * e), la = lat + n / 60, lo = lon + e / 60 / east;
                if (far > nm || !((height(la, lo) ?? -1) is var h && h >= 4 && h < 40)) continue;
                double? c = Cost(height, la, lo, bearing, best - far * 0.3) + far * 0.3;
                if (c == null || c >= best || !free(la, lo)) continue;
                best = c.Value; found = (la, lo);
            }
        return found;
    }
}
