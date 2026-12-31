using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Pacific2027.Map;

/// <summary>The land in a small picture as closed outlines, from a height at each place (0 and up = land): marching squares.</summary>
internal static class Coast
{
    /// <summary>Outlines in the picture's own units; fill them even-odd. Land goes on to the picture's edge.</summary>
    internal static List<List<(double X, double Y)>> Of(Func<double, double, double> height, double width, double depth, double step)
    {
        // one ring of sea around the picture, so every outline closes
        int cols = (int)Math.Ceiling(width / step) + 3, rows = (int)Math.Ceiling(depth / step) + 3;
        double X(int c) => (c - 1) * step;
        double Y(int r) => (r - 1) * step;
        var h = new double[rows, cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                h[r, c] = r == 0 || c == 0 || r == rows - 1 || c == cols - 1 ? -1e9 : height(X(c), Y(r));

        // Going round a square clockwise the land begins on one side and ends on another: the shore leads from its end back to its beginning.
        // The square next door goes along the shared side the other way, so there the shore goes on.
        var next = new Dictionary<int, int>();
        var at = new Dictionary<int, (double, double)>();
        int Side(int r1, int c1, int r2, int c2)
        {
            bool flat = r1 == r2;
            int id = (Math.Min(r1, r2) * cols + Math.Min(c1, c2)) * 2 + (flat ? 0 : 1);
            if (!at.ContainsKey(id))
            {
                double a = h[r1, c1], b = h[r2, c2], t = a < -1e8 || b < -1e8 ? (a < b ? 0.99 : 0.01) : Math.Max(0.02, Math.Min(0.98, a / (a - b)));
                at[id] = (X(c1) + (X(c2) - X(c1)) * t, Y(r1) + (Y(r2) - Y(r1)) * t);
            }
            return id;
        }
        var ring = new (int R, int C)[4];
        for (int r = 0; r + 1 < rows; r++)
            for (int c = 0; c + 1 < cols; c++)
            {
                ring[0] = (r, c); ring[1] = (r, c + 1); ring[2] = (r + 1, c + 1); ring[3] = (r + 1, c);
                for (int k = 0; k < 4; k++)
                {
                    var p = ring[k]; var q = ring[(k + 1) % 4];
                    if (h[p.R, p.C] >= 0 || h[q.R, q.C] < 0) continue; // land begins on this side
                    for (int m = k + 1; m < k + 4; m++)
                    {
                        var s = ring[m % 4]; var t = ring[(m + 1) % 4];
                        if (h[s.R, s.C] < 0 || h[t.R, t.C] >= 0) continue;
                        next[Side(s.R, s.C, t.R, t.C)] = Side(p.R, p.C, q.R, q.C);
                        break;
                    }
                }
            }

        var lines = new List<List<(double, double)>>();
        while (next.Count > 0)
        {
            int first = -1;
            foreach (var k in next.Keys) { first = k; break; }
            var line = new List<(double, double)>();
            for (int k = first; next.TryGetValue(k, out int to); k = to) { line.Add(at[k]); next.Remove(k); }
            if (line.Count > 2) lines.Add(line);
        }
        return lines;
    }

    /// <summary>The outlines as path data.</summary>
    internal static string Data(List<List<(double X, double Y)>> lines)
    {
        var text = new StringBuilder("F0");
        foreach (var l in lines)
        {
            for (int i = 0; i < l.Count; i++)
                text.Append(i == 0 ? " M" : " L").Append(l[i].X.ToString("0.##", CultureInfo.InvariantCulture)).Append(',').Append(l[i].Y.ToString("0.##", CultureInfo.InvariantCulture));
            text.Append(" Z");
        }
        return text.ToString();
    }

    /// <summary>For each separate stretch of land the place farthest from any shore or edge, with that distance; the widest first.</summary>
    internal static List<(double X, double Y, double Room)> Middles(Func<double, double, double> height, double width, double depth, double step)
    {
        int cols = (int)(width / step) + 1, rows = (int)(depth / step) + 1;
        var room = new int[rows, cols];
        var queue = new Queue<(int R, int C)>();
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                if (height(c * step, r * step) < 0) queue.Enqueue((r, c));
                else if (r == 0 || c == 0 || r == rows - 1 || c == cols - 1) { room[r, c] = 1; }
                else room[r, c] = int.MaxValue;
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) if (room[r, c] == 1) queue.Enqueue((r, c)); // after the sea: nearer first
        while (queue.Count > 0)
        {
            var (r, c) = queue.Dequeue();
            foreach (var (dr, dc) in new[] { (0, 1), (1, 0), (0, -1), (-1, 0) })
            {
                int y = r + dr, x = c + dc;
                if (y < 0 || x < 0 || y >= rows || x >= cols || room[y, x] <= room[r, c] + 1) continue;
                room[y, x] = room[r, c] + 1; queue.Enqueue((y, x));
            }
        }
        var seen = new bool[rows, cols];
        var found = new List<(double X, double Y, double Room)>();
        for (int r0 = 0; r0 < rows; r0++)
            for (int c0 = 0; c0 < cols; c0++)
            {
                if (seen[r0, c0] || room[r0, c0] == 0) continue;
                var best = (R: r0, C: c0);
                seen[r0, c0] = true; queue.Enqueue((r0, c0));
                while (queue.Count > 0)
                {
                    var (r, c) = queue.Dequeue();
                    if (room[r, c] > room[best.R, best.C]) best = (r, c);
                    foreach (var (dr, dc) in new[] { (0, 1), (1, 0), (0, -1), (-1, 0) })
                    {
                        int y = r + dr, x = c + dc;
                        if (y < 0 || x < 0 || y >= rows || x >= cols || seen[y, x] || room[y, x] == 0) continue;
                        seen[y, x] = true; queue.Enqueue((y, x));
                    }
                }
                found.Add((best.C * step, best.R * step, room[best.R, best.C] * step));
            }
        found.Sort((a, b) => b.Room.CompareTo(a.Room));
        return found;
    }
}
