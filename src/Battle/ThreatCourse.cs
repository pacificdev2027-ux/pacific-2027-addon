using System;

namespace Pacific2027.Battle;

/// <summary>Whether something flying straight on comes close to a ship. No game types here, so the tests can run it.</summary>
internal static class ThreatCourse
{
    internal const double ReachNm = 25, PassNm = 5, AheadCos = 0.86603; // within 30 degrees of its nose, as the game's own check

    /// <summary>East and north from the missile to the ship in nm, and the missile's heading as a vector of any length.</summary>
    internal static bool ComesClose(double east, double north, double headEast, double headNorth)
    {
        double away = Math.Sqrt(east * east + north * north), length = Math.Sqrt(headEast * headEast + headNorth * headNorth);
        if (away > ReachNm || length < 1e-9) return false;
        if (away < 0.5) return true;
        double ahead = (east * headEast + north * headNorth) / length;
        return ahead > AheadCos * away && Math.Sqrt(Math.Max(0, away * away - ahead * ahead)) <= PassNm;
    }
}
