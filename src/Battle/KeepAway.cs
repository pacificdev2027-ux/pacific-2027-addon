using System;
using System.Collections.Generic;

namespace Pacific2027.Battle;

/// <summary>
/// The heading that keeps an aircraft out of circles it should not enter. No game types here, so the tests can run it. Distances in nm,
/// headings in degrees clockwise from north.
/// </summary>
internal static class KeepAway
{
    internal const double LookNm = 40;
    private const int Step = 10;
    private const double OtherSide = 150, OpeningCos = -0.5; // at least 120 degrees off the middle of a circle it is in

    internal struct Circle
    {
        internal double East, North, Nm; // its middle, seen from the aircraft
        internal bool Around;            // fly round it; otherwise it only counts once the aircraft is inside
        internal double Away => Math.Sqrt(East * East + North * North);
    }

    private static bool Ok(IReadOnlyList<Circle> circles, double heading, double lookNm)
    {
        double e = Math.Sin(heading * Math.PI / 180), n = Math.Cos(heading * Math.PI / 180);
        foreach (var c in circles)
        {
            double away = c.Away, along = c.East * e + c.North * n;
            if (away < c.Nm)
            {
                if (along > OpeningCos * away) return false;
            }
            else if (c.Around)
            {
                double t = Math.Max(0, Math.Min(lookNm, along)), de = c.East - t * e, dn = c.North - t * n;
                if (de * de + dn * dn < c.Nm * c.Nm) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Null: the wanted heading is fine. Otherwise the nearest one that is; if there is none, straight away from the circle it is deepest in.
    /// "side" is the way it is turning already (-1, 0, 1), so that it doesn't waver in front of a circle.
    /// </summary>
    internal static double? Heading(IReadOnlyList<Circle> circles, double wanted, double wayNm, int side, out int turned)
    {
        turned = 0;
        double look = Math.Min(LookNm, Math.Max(0, wayNm));
        if (circles.Count == 0 || Ok(circles, wanted, look)) return null;
        double best = double.NaN, bestCost = double.MaxValue;
        for (int a = -180 + Step; a <= 180; a += Step)
        {
            if (a == 0) continue;
            double cost = Math.Abs(a) + (side != 0 && Math.Sign(a) != side ? OtherSide : 0);
            if (cost >= bestCost || !Ok(circles, wanted + a, LookNm)) continue;
            (best, bestCost, turned) = (wanted + a, cost, Math.Sign(a));
        }
        if (double.IsNaN(best))
        {
            Circle worst = circles[0];
            foreach (var c in circles) if (c.Nm - c.Away > worst.Nm - worst.Away) worst = c;
            best = Math.Atan2(-worst.East, -worst.North) * 180 / Math.PI;
        }
        return (best % 360 + 360) % 360;
    }
}
