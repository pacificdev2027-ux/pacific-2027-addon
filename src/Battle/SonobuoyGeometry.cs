using System;
using System.Collections.Generic;
using System.Linq;

namespace Pacific2027.Battle;

/// <summary>The sonobuoy patterns offered after dragging a box on the tactical map.</summary>
internal enum BuoyPattern { Field, Barrier, Circle, Sweep }

/// <summary>A point in the box's flat frame: nautical miles east (X) and north (Y) of its south-west corner.</summary>
internal struct Pt
{
    public double X, Y;
    public Pt(double x, double y) { X = x; Y = y; }
    public double DistanceTo(Pt o) => Math.Sqrt((X - o.X) * (X - o.X) + (Y - o.Y) * (Y - o.Y));
    public override string ToString() => $"({X:0.0},{Y:0.0})";
}

/// <summary>One aircraft taking part: where it is now (box frame) and how many passive buoys it may drop.</summary>
internal sealed class BuoyPlane
{
    public Pt At;
    public int Buoys;
    public BuoyPlane(Pt at, int buoys) { At = at; Buoys = buoys; }
}

/// <summary>A planned pattern: per aircraft (same order as given), the drop points in the order they are flown.</summary>
internal sealed class BuoyPlan
{
    public BuoyPattern Pattern;
    public double SpacingNm;
    public List<List<Pt>> Routes = new List<List<Pt>>();
    public int Total => Routes.Sum(r => r.Count);
    public int Aircraft => Routes.Count(r => r.Count > 0);
}

/// <summary>
/// Game-independent geometry of the sonobuoy pattern tool: a box (width x height nm) and the aircraft that will
/// seed it become per-aircraft lists of drop points. Never plans more drops than an aircraft carries; when the
/// aircraft together carry too few buoys for the wanted spacing, the spacing is widened until the pattern fits.
///   Field   - a grid over the box (cells of about one spacing); the rows are split into strips, one per aircraft,
///             each flown as a lawnmower (serpentine).
///   Barrier - one line along the box's long axis through its middle; split into consecutive segments.
///   Circle  - a ring on the circle inscribed in the box, around its centre; split into arcs.
///   Sweep   - the box is cut into lanes along its long axis, one per aircraft; each flies a 45-degree zig-zag in its
///             lane, dropping every spacing along the track (sparser than a field, covers more water per buoy).
/// </summary>
internal static class SonobuoyGeometry
{
    /// <summary>What the pattern tool lays, the same as the ASW Screen.</summary>
    public const double ToolSpacingNm = 5.0;
    public const double DefaultSpacingNm = 3.0;
    public const double MinSpacingNm = 1.0;
    public const double MaxSpacingNm = 12.0;

    /// <summary>Spacing for a passive buoy that hears about <paramref name="detectionRangeNm"/>: coverage circles
    /// that just overlap (1.7 x range). Unknown range: 3 nm (a passive DIFAR on a quiet target).</summary>
    public static double SpacingFor(double detectionRangeNm) =>
        detectionRangeNm > 0 && !double.IsNaN(detectionRangeNm) && !double.IsInfinity(detectionRangeNm)
            ? Math.Max(MinSpacingNm, Math.Min(MaxSpacingNm, 1.7 * detectionRangeNm))
            : DefaultSpacingNm;

    /// <summary>Flat frame around (lat0, lon0): nm east and north. Good for the tens of miles a box spans.</summary>
    public static Pt ToLocal(double lat, double lon, double lat0, double lon0)
    {
        double dLon = lon - lon0;
        while (dLon > 180) dLon -= 360;
        while (dLon < -180) dLon += 360;
        return new Pt(dLon * 60.0 * Math.Cos(lat0 * Math.PI / 180.0), (lat - lat0) * 60.0);
    }

    public static void ToGeo(Pt p, double lat0, double lon0, out double lat, out double lon)
    {
        lat = lat0 + p.Y / 60.0;
        double c = Math.Cos(lat0 * Math.PI / 180.0);
        lon = lon0 + (c > 1e-6 ? p.X / (60.0 * c) : 0);
        if (lon > 180) lon -= 360;
        if (lon < -180) lon += 360;
    }

    /// <summary>Buoys <paramref name="s"/> nm apart, whatever the box: when the aircraft carry too few for all of it, the pattern
    /// keeps its spacing and covers the middle of the box. A field and a barrier are laid at exactly that spacing.</summary>
    public static BuoyPlan PlanAt(BuoyPattern pattern, double width, double height, double s, IList<BuoyPlane> planes)
    {
        width = Math.Max(0.1, Math.Abs(width));
        height = Math.Max(0.1, Math.Abs(height));
        int capacity = planes?.Sum(p => Math.Max(0, p.Buoys)) ?? 0;
        if (capacity == 0) return Plan(pattern, width, height, s, planes);
        double w = width, h = height;
        BuoyPlan Fit()
        {
            double x = (width - w) / 2, y = (height - h) / 2;
            var plan = Plan(pattern, w, h, s, planes.Select(p => new BuoyPlane(new Pt(p.At.X - x, p.At.Y - y), p.Buoys)).ToList());
            plan.Routes = plan.Routes.Select(r => r.Select(p => new Pt(p.X + x, p.Y + y)).ToList()).ToList();
            return plan;
        }
        int Cells(double nm) => Math.Max(1, (int)Math.Round(nm / s));
        if (pattern == BuoyPattern.Field)
        {
            int nx = Cells(width), ny = Cells(height);
            while ((long)nx * ny > capacity) { if (nx >= ny) nx--; else ny--; }
            w = nx * s; h = ny * s;
            return Fit();
        }
        if (pattern == BuoyPattern.Barrier)
        {
            double line = Math.Min(capacity, Cells(Math.Max(width, height))) * s;
            if (width >= height) { w = line; h = Math.Min(h, w); } else { h = line; w = Math.Min(w, h * 0.999); }
            return Fit();
        }
        var fit = Fit();
        for (int i = 0; i < 200 && fit.SpacingNm > s + 1e-6; i++) { w *= 0.97; h *= 0.97; fit = Fit(); }
        return fit;
    }

    public static BuoyPlan Plan(BuoyPattern pattern, double width, double height, double spacingNm, IList<BuoyPlane> planes)
    {
        var plan = new BuoyPlan { Pattern = pattern, SpacingNm = spacingNm };
        if (planes == null) return plan;
        foreach (var _ in planes) plan.Routes.Add(new List<Pt>());
        width = Math.Max(0.1, Math.Abs(width));
        height = Math.Max(0.1, Math.Abs(height));
        double s = spacingNm > 0 ? spacingNm : DefaultSpacingNm;
        int capacity = planes.Sum(p => Math.Max(0, p.Buoys));
        if (capacity == 0) return plan;

        // Work along the long axis (u) and across it (v).
        bool alongX = width >= height;
        double L = alongX ? width : height, S = alongX ? height : width;
        Pt ToBox(double u, double v) => alongX ? new Pt(u, v) : new Pt(v, u);
        double U(Pt p) => alongX ? p.X : p.Y;
        double V(Pt p) => alongX ? p.Y : p.X;
        var active = Enumerable.Range(0, planes.Count).Where(i => planes[i].Buoys > 0).ToList();

        switch (pattern)
        {
            case BuoyPattern.Field:
            {
                int nu, nv;
                while (true)
                {
                    nu = Math.Max(1, (int)Math.Ceiling(L / s - 1e-9));
                    nv = Math.Max(1, (int)Math.Ceiling(S / s - 1e-9));
                    if ((long)nu * nv <= capacity) break;
                    s *= 1.08;
                }
                plan.SpacingNm = Math.Max(L / nu, S / nv);
                var seq = new List<Pt>();
                for (int j = 0; j < nv; j++)
                    for (int k = 0; k < nu; k++)
                    {
                        int i = j % 2 == 0 ? k : nu - 1 - k;
                        seq.Add(ToBox((i + 0.5) * L / nu, (j + 0.5) * S / nv));
                    }
                var order = active.OrderBy(i => V(planes[i].At)).ToList();
                Deal(seq, order, planes, nu, plan);
                break;
            }
            case BuoyPattern.Barrier:
            {
                int n = Math.Min(capacity, Math.Max(1, (int)Math.Ceiling(L / s - 1e-9)));
                plan.SpacingNm = L / n;
                var seq = Enumerable.Range(0, n).Select(i => ToBox((i + 0.5) * L / n, S / 2)).ToList();
                var order = active.OrderBy(i => U(planes[i].At)).ToList();
                Deal(seq, order, planes, 1, plan);
                break;
            }
            case BuoyPattern.Circle:
            {
                var c = new Pt(width / 2, height / 2);
                double r = S / 2;
                int n = Math.Min(capacity, Math.Max(3, (int)Math.Ceiling(2 * Math.PI * r / s - 1e-9)));
                plan.SpacingNm = 2 * Math.PI * r / n;
                var seq = Enumerable.Range(0, n).Select(i =>
                {
                    double a = 2 * Math.PI * i / n;
                    return new Pt(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a));
                }).ToList();
                double Angle(Pt p) { double a = Math.Atan2(p.Y - c.Y, p.X - c.X); return a < 0 ? a + 2 * Math.PI : a; }
                var order = active.OrderBy(i => Angle(planes[i].At)).ToList();
                Deal(seq, order, planes, 1, plan);
                break;
            }
            case BuoyPattern.Sweep:
            {
                var order = active.OrderBy(i => V(planes[i].At)).ToList();
                double w = S / order.Count, used = s;
                for (int lane = 0; lane < order.Count; lane++)
                {
                    int who = order[lane];
                    double ls = s;
                    List<Pt> track;
                    while (true)
                    {
                        track = ZigZag(L, lane * w, w, ls).Select(p => ToBox(p.X, p.Y)).ToList();
                        if (track.Count <= planes[who].Buoys) break;
                        ls *= 1.08;
                    }
                    used = Math.Max(used, ls);
                    plan.Routes[who] = FlyFrom(planes[who].At, track);
                }
                plan.SpacingNm = used;
                break;
            }
        }
        return plan;
    }

    /// <summary>
    /// The ASW Screen: a grid ahead of a group, in a frame with the group at (0, 0), Y along its course and X to its
    /// right. The grid is a block about 1.5 times as wide as deep, its first row <paramref name="aheadNm"/> ahead. Points
    /// ashore, or with more than 2 nm of land between them and the group, are left out; the buoys saved go to the next
    /// water beside and beyond the block. Each aircraft takes a lane of its own, flown to and fro from the near end.
    /// </summary>
    public static List<List<Pt>> ScreenAhead(IList<BuoyPlane> planes, double s, double aheadNm, Func<Pt, bool> water)
    {
        const double step = 0.5, landAllowed = 2.0;
        var routes = planes.Select(_ => new List<Pt>()).ToList();
        int n = planes.Sum(p => Math.Max(0, p.Buoys));
        if (n == 0) return routes;
        int cols = Math.Max(1, (int)Math.Round(Math.Sqrt(n * 1.5)));
        int rows = (n + cols - 1) / cols;

        bool Open(Pt p)
        {
            if (!water(p)) return false;
            double d = p.DistanceTo(new Pt(0, 0)), land = 0;
            for (double at = step; at < d; at += step)
                if (!water(new Pt(p.X * at / d, p.Y * at / d)) && (land += step) > landAllowed) return false;
            return true;
        }

        var cells = new List<(int Out, int Row, int Col)>();
        for (int r = 0; r < rows + 4; r++)
            for (int c = -4; c < cols + 4; c++)
                cells.Add((Math.Max(Math.Max(0, r - rows + 1), Math.Max(-c, c - cols + 1)), r, c));
        double Across(int c) => (c - (cols - 1) / 2.0) * s;
        var taken = cells.OrderBy(c => c.Out).ThenBy(c => c.Row).ThenBy(c => Math.Abs(Across(c.Col)))
            .Where(c => Open(new Pt(Across(c.Col), aheadNm + c.Row * s))).Take(n)
            .OrderBy(c => c.Col).ThenBy(c => c.Row).ToList();

        var order = Enumerable.Range(0, planes.Count).Where(i => planes[i].Buoys > 0).OrderBy(i => planes[i].At.X).ToList();
        var shares = Shares(taken.Count, order.Select(i => planes[i].Buoys).ToArray(), 1);
        int from = 0;
        for (int k = 0; k < order.Count; k++)
        {
            bool right = true;
            foreach (var row in taken.GetRange(from, shares[k]).GroupBy(c => c.Row).OrderBy(g => g.Key))
            {
                var pts = (right ? row.OrderBy(c => c.Col) : row.OrderByDescending(c => c.Col)).Select(c => new Pt(Across(c.Col), aheadNm + c.Row * s));
                routes[order[k]].AddRange(pts);
                right = !right;
            }
            from += shares[k];
        }
        return routes;
    }

    /// <summary>
    /// How far on (nm, whole spacings, so that lanes stay in line) a screen must move so that its first row, laid out at
    /// <paramref name="rowNm"/> along the course, is still <paramref name="aheadNm"/> ahead of the front ship when the helicopter gets there.
    /// </summary>
    public static double ScreenShift(double rowNm, double frontNm, double shipKnots, Pt helo, double heloKnots, double aheadNm, double s)
    {
        for (int n = 0; n < 60; n++)
        {
            double row = rowNm + n * s, hours = helo.DistanceTo(new Pt(0, row)) / Math.Max(40, heloKnots);
            if (row + 1e-6 >= frontNm + Math.Max(0, shipKnots) * hours + aheadNm) return n * s;
        }
        return 0;
    }

    /// <summary>A zig-zag in the lane v0..v0+w along u = 0..L, as (u, v) points spaced about <paramref name="s"/> along the track.</summary>
    internal static List<Pt> ZigZag(double L, double v0, double w, double s)
    {
        var pts = new List<Pt>();
        if (w <= s)
        {
            // Too narrow to zig-zag: a line down the middle of the lane.
            int n = Math.Max(1, (int)Math.Ceiling(L / s - 1e-9));
            for (int i = 0; i < n; i++) pts.Add(new Pt((i + 0.5) * L / n, v0 + w / 2));
            return pts;
        }
        double m = s / 2, lo = v0 + m, hi = v0 + w - m;
        double dx = Math.Max(s, hi - lo);                   // 45-degree legs
        double u = Math.Min(s / 2, L / 2);
        bool up = true;
        var prev = new Pt(u, lo);
        pts.Add(prev);
        while (u + 1e-9 < L - s / 2)
        {
            double nu = Math.Min(u + dx, L - s / 2);
            var next = new Pt(nu, up ? hi : lo);
            double len = prev.DistanceTo(next);
            int segs = Math.Max(1, (int)Math.Round(len / s));
            for (int j = 1; j <= segs; j++)
            {
                double t = (double)j / segs;
                pts.Add(new Pt(prev.X + (next.X - prev.X) * t, prev.Y + (next.Y - prev.Y) * t));
            }
            prev = next; u = nu; up = !up;
        }
        return pts;
    }

    /// <summary>Deals a flight-ordered sequence out to the aircraft in <paramref name="order"/>, in consecutive
    /// pieces sized to what each carries (whole multiples of <paramref name="unit"/> when it can).</summary>
    private static void Deal(List<Pt> seq, List<int> order, IList<BuoyPlane> planes, int unit, BuoyPlan plan)
    {
        var caps = order.Select(i => planes[i].Buoys).ToArray();
        var shares = Shares(seq.Count, caps, unit);
        int at = 0;
        for (int k = 0; k < order.Count; k++)
        {
            var piece = seq.GetRange(at, shares[k]);
            at += shares[k];
            plan.Routes[order[k]] = FlyFrom(planes[order[k]].At, piece);
        }
    }

    /// <summary>Splits <paramref name="total"/> items in proportion to <paramref name="caps"/>, never above a cap,
    /// preferring whole units (rows of a field). Requires total &lt;= sum of caps.</summary>
    internal static int[] Shares(int total, int[] caps, int unit)
    {
        int n = caps.Length;
        var share = new int[n];
        if (n == 0 || total <= 0) return share;
        long sum = caps.Sum(c => (long)c);
        unit = Math.Max(1, unit);
        // Whole units first, in proportion (largest remainder), capped.
        int units = total / unit;
        var want = caps.Select(c => (double)units * c / sum).ToArray();
        var u = new int[n];
        for (int i = 0; i < n; i++) u[i] = Math.Min((int)Math.Floor(want[i]), caps[i] / unit);
        int left = units - u.Sum();
        foreach (int i in Enumerable.Range(0, n).OrderByDescending(i => want[i] - Math.Floor(want[i])))
        {
            if (left <= 0) break;
            if ((u[i] + 1) * unit <= caps[i]) { u[i]++; left--; }
        }
        for (int pass = 0; left > 0 && pass < n * units + 1; pass++)
        {
            bool placed = false;
            for (int i = 0; i < n && left > 0; i++)
                if ((u[i] + 1) * unit <= caps[i]) { u[i]++; left--; placed = true; }
            if (!placed) break;
        }
        for (int i = 0; i < n; i++) share[i] = u[i] * unit;
        // Whatever is left (a part row, or rows nobody could take whole): item by item to spare capacity.
        int rest = total - share.Sum();
        for (int i = 0; rest > 0 && i < n; i++)
        {
            int take = Math.Min(rest, caps[i] - share[i]);
            share[i] += take; rest -= take;
        }
        return share;
    }

    /// <summary>The piece flown from whichever end is nearer the aircraft.</summary>
    private static List<Pt> FlyFrom(Pt from, List<Pt> piece)
    {
        var r = new List<Pt>(piece);
        if (r.Count > 1 && from.DistanceTo(r[r.Count - 1]) < from.DistanceTo(r[0])) r.Reverse();
        return r;
    }
}
