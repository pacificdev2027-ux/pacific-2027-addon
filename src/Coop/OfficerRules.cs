using System;
using System.Collections.Generic;
using System.Linq;

namespace Pacific2027.Coop;

/// <summary>A co-op guest's commander: one strength and one flaw. They count for the whole side, as the host's do.</summary>
internal static class OfficerRules
{
    internal static string Write(string strength, string flaw) => strength + "|" + flaw;
    internal static IEnumerable<string> Traits(string officer) => string.IsNullOrEmpty(officer) ? Enumerable.Empty<string>() : officer.Split('|').Where(t => t.Length > 0);

    /// <summary>What may still be picked: nothing another player has (it would count only once), and nothing that goes against the strength.</summary>
    internal static List<string> Free(IEnumerable<string> all, ICollection<string> taken, string strength, Func<string, string, bool> excludes) =>
        all.Where(t => !taken.Contains(t) && (strength == null || !excludes(strength, t))).ToList();

    /// <summary>A guest who comes back has a new number: officers whose player is gone pass, in order, to players without one.</summary>
    internal static void Reseat(Dictionary<int, string> officers, IEnumerable<int> slots)
    {
        var here = slots.Where(s => s != 0).OrderBy(s => s).ToList();
        foreach (int slot in here.Where(s => !officers.ContainsKey(s)))
        {
            var left = officers.Keys.Where(k => !here.Contains(k)).OrderBy(k => k).ToList(); if (left.Count == 0) return;
            officers[slot] = officers[left[0]]; officers.Remove(left[0]);
        }
    }
}
