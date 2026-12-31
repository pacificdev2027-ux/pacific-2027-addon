using System;

namespace Pacific2027.Battle;

/// <summary>
/// Which way a ship can turn without running ashore. No game types here, so the tests can run it. Angles are degrees from the bow, right
/// positive; "deep" says whether there is enough water at an angle and a distance in nm (0 = where the ship is).
/// </summary>
internal static class WaterAhead
{
    internal const double LookNm = 1.5;
    private const int Samples = 10, Step = 15;
    private const double HardRudder = 25, HardTurn = 75, OtherSide = 150; // full rudder stands for a turn of about this much more

    /// <summary>The turn the rudder set stands for.</summary>
    internal static double Wanted(double rudder) => Math.Abs(rudder) < HardRudder ? rudder : Math.Sign(rudder) * HardTurn;

    private static int Clear(Func<double, double, bool> deep, double angle, bool aground)
    {
        int n = 0;
        for (int i = 1; i <= Samples; i++)
        {
            if (deep(angle, LookNm * i / Samples)) n++;
            else if (!aground) break; // what lies behind the shallows is of no use, unless she sits in them now
        }
        return n;
    }

    /// <summary>
    /// Null: the wanted turn has water, leave the rudder alone. Otherwise the turn nearest to it that has. "side" is the side she is
    /// turning to already (-1, 0, 1), so that she doesn't swing to and fro in front of a straight coast.
    /// </summary>
    internal static double? Turn(Func<double, double, bool> deep, double rudder, int side)
    {
        double wanted = Wanted(rudder);
        bool aground = !deep(0, 0);
        // a little to either side must be clear too, or she would creep ever closer along a coast
        if (!aground && Clear(deep, wanted, false) == Samples && Clear(deep, wanted - Step, false) == Samples && Clear(deep, wanted + Step, false) == Samples) return null;
        const int courses = 360 / Step;
        var water = new int[courses];
        for (int i = 0; i < courses; i++) water[i] = Clear(deep, i * Step, aground);
        double best = 0, bestCost = double.MaxValue;
        int bestClear = -1;
        for (int a = -180 + Step; a <= 180; a += Step)
        {
            int i = (a + 360) / Step % courses;
            int clear = Math.Min(water[i], Math.Min(water[(i + 1) % courses], water[(i + courses - 1) % courses]));
            double off = Math.Abs(a - wanted) % 360;
            double cost = Math.Min(off, 360 - off) + 0.1 * Math.Abs(a) + (side != 0 && a != 0 && Math.Sign(a) != side ? OtherSide : 0);
            if (clear < bestClear || clear == bestClear && cost >= bestCost) continue;
            (best, bestClear, bestCost) = (a, clear, cost);
        }
        return best;
    }
}
