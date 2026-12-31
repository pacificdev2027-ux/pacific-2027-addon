using System;
using System.Collections.Generic;

namespace Pacific2027.Battle;

internal static partial class UnitLimit
{
    internal readonly struct Group
    {
        internal readonly int Id, Count, Home; internal readonly bool Must;
        /// <summary>Home: the group whose ship these aircraft fly from (0: none); they come only with it.</summary>
        internal Group(int id, int count, int home = 0, bool must = false) { Id = id; Count = count; Home = home; Must = must; }
    }

    /// <summary>Who fights: those that must, then in the order given whoever still fits.</summary>
    internal static HashSet<int> Choose(IReadOnlyList<Group> groups, int room)
    {
        var chosen = new HashSet<int>(); var by = new Dictionary<int, Group>(); foreach (var g in groups) by[g.Id] = g;
        void Take(Group g, bool must)
        {
            if (chosen.Contains(g.Id)) return;
            bool home = g.Home != 0 && by.ContainsKey(g.Home) && !chosen.Contains(g.Home);
            int cost = g.Count + (home ? by[g.Home].Count : 0);
            if (!must && cost > room) return;
            room -= cost; chosen.Add(g.Id); if (home) chosen.Add(g.Home);
        }
        foreach (var g in groups) if (g.Must) Take(g, true);
        foreach (var g in groups) Take(g, false);
        return chosen;
    }

    /// <summary>
    /// What one side may bring: neutral ships and airliners keep a tenth and a twentieth, what is ashore is counted first, and each side gets half of the
    /// rest, or more where the other side does not need its half.
    /// </summary>
    internal static int Share(int most, int ashore, int others) { int rest = most - most / 10 - most / 20 - ashore; return Math.Max(most / 5, Math.Max(rest / 2, rest - others)); }
}
