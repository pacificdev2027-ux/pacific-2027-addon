using System;
using System.Collections.Generic;

namespace Pacific2027.Map;

/// <summary>
/// The outer edge of a set of overlapping circles on the globe: the parts of each circle that no other one covers, as
/// lines of (latitude, longitude). Dozens of radars then draw as one coverage area, not as a tangle of rings.
/// </summary>
internal static class CoverageOutline
{
    private const int Steps = 72;
    private const double Rad = Math.PI / 180, NmToRad = Math.PI / 180 / 60;

    internal readonly struct Disc
    {
        internal readonly double Lat, Lon, Nm;
        /// <summary>For a sensor that is blind somewhere: how far it reaches in each part of the circle, going round once from north. Null: the same all round.</summary>
        internal readonly IReadOnlyList<(double From, double To, double Nm)> Parts;
        internal Disc(double lat, double lon, double nm) { Lat = lat; Lon = lon; Nm = nm; Parts = null; }

        /// <summary>Several sensors in one place, each with its range and the bearings it covers, clockwise from From to To (360 or more apart: all round).</summary>
        internal Disc(double lat, double lon, IReadOnlyList<(double Nm, double From, double To)> sensors)
        {
            Lat = lat; Lon = lon; Nm = 0; Parts = null;
            var cuts = new List<double> { 0 };
            foreach (var s in sensors)
            {
                Nm = Math.Max(Nm, s.Nm);
                if (s.Nm > 0 && s.To - s.From < 360) { cuts.Add(Turn(s.From)); cuts.Add(Turn(s.To)); }
            }
            cuts.Sort();
            cuts.Add(360);
            var parts = new List<(double From, double To, double Nm)>();
            for (int i = 1; i < cuts.Count; i++)
            {
                double from = cuts[i - 1], to = cuts[i];
                if (to - from < 1e-6) continue;
                double far = 0;
                foreach (var s in sensors) if (s.Nm > far && Covers(s.From, s.To, (from + to) / 2)) far = s.Nm;
                if (parts.Count > 0 && parts[parts.Count - 1].Nm == far) parts[parts.Count - 1] = (parts[parts.Count - 1].From, to, far);
                else parts.Add((from, to, far));
            }
            if (parts.Count > 1) Parts = parts;
        }

        internal double Reach(double bearing)
        {
            if (Parts == null) return Nm;
            foreach (var p in Parts) if (bearing <= p.To) return p.Nm;
            return Parts[Parts.Count - 1].Nm;
        }
    }

    /// <summary>A bearing from 0 to below 360.</summary>
    internal static double Turn(double bearing) { bearing %= 360; return bearing < 0 ? bearing + 360 : bearing; }

    internal static bool Covers(double from, double to, double bearing) => to - from >= 360 || Turn(bearing - from) <= to - from;

    /// <summary>Range (nm) and bearing of a place from another.</summary>
    internal static (double Nm, double Bearing) From(double lat, double lon, double toLat, double toLon)
    {
        double la = lat * Rad, lb = toLat * Rad, dl = (toLon - lon) * Rad, a = Math.Sin((lb - la) / 2), b = Math.Sin(dl / 2);
        double r = 2 * Math.Asin(Math.Min(1, Math.Sqrt(a * a + Math.Cos(la) * Math.Cos(lb) * b * b)));
        double way = Math.Atan2(Math.Sin(dl) * Math.Cos(lb), Math.Cos(la) * Math.Sin(lb) - Math.Sin(la) * Math.Cos(lb) * Math.Cos(dl));
        return (r / NmToRad, Turn(way / Rad));
    }

    /// <summary>
    /// How far (nm) a place is from the edge of what one sensor covers, below 0 inside it: the circle and, where it is blind somewhere, the two
    /// straight lines from its centre.
    /// </summary>
    internal static double Off(double lat, double lon, double nm, double from, double to, double atLat, double atLon)
    {
        var (d, bearing) = From(lat, lon, atLat, atLon);
        if (to - from >= 360) return d - nm;
        double Line(double line)
        {
            double off = Math.Abs(Turn(bearing - line + 180) - 180) * Rad, along = off < Math.PI / 2 ? Math.Min(nm, d * Math.Cos(off)) : 0;
            double x = d * Math.Cos(off) - along, y = d * Math.Sin(off);
            return Math.Sqrt(x * x + y * y);
        }
        double lines = Math.Min(Line(from), Line(to));
        return !Covers(from, to, bearing) ? lines : d > nm ? d - nm : -Math.Min(nm - d, lines);
    }

    private struct Vec
    {
        internal double X, Y, Z;
        internal double Dot(in Vec o) => X * o.X + Y * o.Y + Z * o.Z;
    }

    private static Vec At(double lat, double lon)
    {
        double c = Math.Cos(lat * Rad);
        return new Vec { X = c * Math.Cos(lon * Rad), Y = c * Math.Sin(lon * Rad), Z = Math.Sin(lat * Rad) };
    }

    private static double Angle(in Vec a, in Vec b) => Math.Acos(Math.Max(-1, Math.Min(1, a.Dot(b))));

    /// <summary>The point of a disc's edge in this direction from its centre (0 = north, 90 = east).</summary>
    internal static (double Lat, double Lon) Edge(Disc d, double bearing) => Edge(d, bearing, d.Nm);

    private static (double Lat, double Lon) Edge(Disc d, double bearing, double nm)
    {
        double r = nm * NmToRad, la = d.Lat * Rad, b = bearing * Rad;
        double lat = Math.Asin(Math.Sin(la) * Math.Cos(r) + Math.Cos(la) * Math.Sin(r) * Math.Cos(b));
        double lon = d.Lon * Rad + Math.Atan2(Math.Sin(b) * Math.Sin(r) * Math.Cos(la), Math.Cos(r) - Math.Sin(la) * Math.Sin(lat));
        return (lat / Rad, lon / Rad);
    }

    /// <summary>Is the northernmost point of disc <paramref name="i"/> on the outer edge (so a label there is not in the middle of the area)?</summary>
    internal static bool NorthIsOpen(IReadOnlyList<Disc> discs, int i)
    {
        var (lat, lon) = Edge(discs[i], 0);
        var p = At(lat, lon);
        for (int j = 0; j < discs.Count; j++)
            if (j != i && Angle(p, At(discs[j].Lat, discs[j].Lon)) < discs[j].Nm * NmToRad - 1e-7) return false;
        return true;
    }

    internal static List<List<(double Lat, double Lon)>> Of(IReadOnlyList<Disc> all)
    {
        // A circle inside another adds nothing (of two equal ones the first stays).
        var discs = new List<Disc>();
        var centres = new List<Vec>();
        for (int i = 0; i < all.Count; i++)
        {
            var c = At(all[i].Lat, all[i].Lon);
            bool inside = !(all[i].Nm > 0);
            for (int j = 0; j < all.Count && !inside; j++)
            {
                if (j == i || !(all[j].Nm > 0) || all[j].Parts != null) continue;
                double slack = (all[j].Nm - all[i].Nm) * NmToRad - Angle(c, At(all[j].Lat, all[j].Lon));
                inside = slack > 1e-7 || (slack > -1e-7 && j < i);
            }
            if (inside) continue;
            discs.Add(all[i]);
            centres.Add(c);
        }

        var lines = new List<List<(double, double)>>();
        for (int i = 0; i < discs.Count; i++)
        {
            var d = discs[i];
            var near = new List<(Vec Centre, double Cos, Disc Disc)>();
            for (int j = 0; j < discs.Count; j++)
                if (j != i && Angle(centres[i], centres[j]) < (d.Nm + discs[j].Nm) * NmToRad) near.Add((centres[j], Math.Cos(discs[j].Nm * NmToRad), discs[j]));
            // once round the edge: bearing and range from the centre
            var way = Way(d);
            int count = way.Count - 1;     // the last point is the first again
            (double Lat, double Lon) Point((double Bearing, double Nm) at) => Edge(d, at.Bearing, at.Nm);
            bool Open((double Bearing, double Nm) at)
            {
                var (lat, lon) = Point(at);
                var p = At(lat, lon);
                foreach (var n in near)
                {
                    if (p.Dot(n.Centre) <= n.Cos) continue;
                    if (n.Disc.Parts == null) return false;
                    var (off, bearing) = From(n.Disc.Lat, n.Disc.Lon, lat, lon);
                    if (off < n.Disc.Reach(bearing)) return false;
                }
                return true;
            }
            (double, double) Crossing((double Bearing, double Nm) open, (double Bearing, double Nm) shut) // where the edge goes under another circle
            {
                for (int k = 0; k < 12; k++)
                {
                    var mid = ((open.Bearing + shut.Bearing) / 2, (open.Nm + shut.Nm) / 2);
                    if (Open(mid)) open = mid; else shut = mid;
                }
                return Point(open);
            }

            var state = new bool[count];
            int start = -1;
            for (int k = 0; k < count; k++) state[k] = Open(way[k]);
            for (int k = 0; k < count && start < 0; k++) if (!state[k]) start = k;
            if (start < 0)
            {
                var ring = new List<(double, double)>(count + 1);
                foreach (var at in way) ring.Add(Point(at));
                lines.Add(ring);
                continue;
            }
            List<(double, double)> line = null;
            for (int k = start; k < start + count; k++)
            {
                // from one point to the next, both as they lie along this stretch
                var a = way[k % count];
                var b = way[k % count + 1];
                bool open = state[(k + 1) % count];
                if (open && line == null) line = new List<(double, double)> { Crossing(b, a) };
                if (open) line.Add(Point(b));
                else if (line != null)
                {
                    line.Add(Crossing(a, b));
                    lines.Add(line);
                    line = null;
                }
            }
        }
        return lines;
    }

    /// <summary>The edge of one disc, once round from north and back to it.</summary>
    private static List<(double Bearing, double Nm)> Way(Disc d)
    {
        const double step = 360.0 / Steps;
        var way = new List<(double, double)>(Steps + 1);
        if (d.Parts == null)
        {
            for (int k = 0; k <= Steps; k++) way.Add((k * step, d.Nm));
            return way;
        }
        const int along = 12; // points on a straight line in or out, for where it goes under another circle
        double last = d.Parts[0].Nm;
        foreach (var p in d.Parts)
        {
            for (int k = 1; k < along && p.Nm != last; k++) way.Add((p.From, last + (p.Nm - last) * k / along));
            last = p.Nm;
            int n = p.Nm > 0 ? Math.Max(1, (int)Math.Ceiling((p.To - p.From) / step)) : 1;
            for (int k = 0; k <= n; k++) way.Add((p.From + (p.To - p.From) * k / n, p.Nm));
        }
        double first = d.Parts[0].Nm;
        for (int k = 1; k <= along && first != last; k++) way.Add((360, last + (first - last) * k / along));
        return way;
    }
}
