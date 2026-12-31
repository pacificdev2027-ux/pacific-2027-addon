using System;
using System.Collections.Generic;

namespace Pacific2027.Battle;

/// <summary>
/// How near a target has to be for a torpedo to run it down although it turns straight away at its best speed. A torpedo that runs R at speed v
/// closes only by the difference in speed, so it catches from R * (1 - target / v). The best of its speed settings counts. 0: the target outruns it.
/// </summary>
internal static class NoEscape
{
    /// <param name="settings">Each speed the torpedo can run at, with how far it runs at that speed on a full tank.</param>
    /// <param name="left">The share of its fuel that is left, 1 = full.</param>
    internal static float Reach(IEnumerable<(float Knots, float Range)> settings, float left, float targetKnots)
    {
        float best = 0f;
        foreach (var (knots, range) in settings)
            if (knots > targetKnots) best = Math.Max(best, range * (1f - Math.Max(0f, targetKnots) / knots));
        return best * Math.Max(0f, Math.Min(1f, left));
    }
}
