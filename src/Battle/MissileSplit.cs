using System;

namespace Pacific2027.Battle;

/// <summary>Shares a group's missiles out over several targets: as evenly over the targets and over the shooters as they allow.</summary>
internal static class MissileSplit
{
    /// <summary>Rounds for each [shooter, target]. perTarget 0 uses everything. The nearest shooter is taken among equals.</summary>
    internal static int[,] Plan(int[] rounds, int targets, int perTarget, Func<int, int, bool> can, Func<int, int, double> distance)
    {
        int shooters = rounds.Length;
        var plan = new int[shooters, targets];
        var used = new int[shooters];
        var on = new int[targets];
        var closed = new bool[targets];
        while (true)
        {
            int t = -1;
            for (int i = 0; i < targets; i++)
                if (!closed[i] && (perTarget <= 0 || on[i] < perTarget) && (t < 0 || on[i] < on[t])) t = i;
            if (t < 0) return plan;
            int s = -1;
            for (int i = 0; i < shooters; i++)
            {
                if (used[i] >= rounds[i] || !can(i, t)) continue;
                if (s < 0 || used[i] < used[s] || used[i] == used[s]
                    && (plan[i, t] < plan[s, t] || plan[i, t] == plan[s, t] && distance(i, t) < distance(s, t))) s = i;
            }
            if (s < 0) { closed[t] = true; continue; } // nobody left with a round for it
            plan[s, t]++; used[s]++; on[t]++;
        }
    }
}
