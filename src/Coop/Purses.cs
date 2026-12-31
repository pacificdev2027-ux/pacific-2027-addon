using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.State;

namespace Pacific2027.Coop;

/// <summary>
/// The side's points, split between its commands. The purses always add up to the side's points: what a player spends or gets back is theirs,
/// everything else (the daily income, rewards, escorts) is shared out by the income of the bases each command holds.
/// </summary>
internal static class Purses
{
    internal static int Total(Dictionary<string, int> purses) => purses.Values.Sum();
    internal static int Of(Dictionary<string, int> purses, IEnumerable<string> commands) => commands.Sum(c => purses.TryGetValue(c, out int n) ? n : 0);

    /// <summary>What each command's bases bring in a day.</summary>
    internal static List<double> Weights(CampaignState state, Commands c)
    {
        var sums = c.All.ToDictionary(x => x.Id, x => 0.0);
        foreach (var b in state.Definition.bases) if (b.income > 0 && state.IsPlayerSide(state.OwnerOf(b.id))) sums[c.OfBase(state, b.id)] += b.income;
        var list = c.All.Select(x => sums[x.Id]).ToList();
        return list.Sum() > 0 ? list : c.All.Select(x => 1.0).ToList();
    }

    /// <summary>Makes the purses add up to the side's points again. Comes out the same on every PC.</summary>
    internal static void Settle(CampaignState state, Commands c, Dictionary<string, int> purses)
    {
        foreach (var x in c.All) if (!purses.ContainsKey(x.Id)) purses[x.Id] = 0;
        int delta = state.PointsOf(state.PlayerSideId) - Total(purses); if (delta == 0) return;
        var w = Weights(state, c); double sum = w.Sum(); int left = delta;
        for (int i = 0; i < w.Count; i++)
        {
            int part = (int)Math.Truncate(delta * (w[i] / sum)); string id = c.All[i].Id;
            if (purses[id] >= 0 && part < -purses[id]) part = -purses[id];
            purses[id] += part; left -= part;
        }
        if (left == 0) return;
        // What rounding or an empty purse left over: a gain to the largest earner, a loss to the fullest purses.
        if (left > 0) purses[c.All[w.IndexOf(w.Max())].Id] += left; else Take(purses, c.All.Select(x => x.Id).ToList(), -left);
    }

    /// <summary>From these commands' purses, the fullest first; the last debt stays with the first of them.</summary>
    internal static void Take(Dictionary<string, int> purses, IReadOnlyList<string> commands, int amount)
    {
        foreach (var id in commands.OrderByDescending(x => purses.TryGetValue(x, out int n) ? n : 0).ToList())
        {
            int part = Math.Min(amount, Math.Max(0, purses.TryGetValue(id, out int n) ? n : 0));
            purses[id] = n - part; amount -= part;
        }
        if (amount > 0) purses[commands[0]] -= amount;
    }

    internal static void Give(Dictionary<string, int> purses, IReadOnlyList<string> commands, int amount)
    {
        if (amount < 0) { Take(purses, commands, -amount); return; }
        purses[commands[0]] = (purses.TryGetValue(commands[0], out int n) ? n : 0) + amount;
    }

    /// <summary>One player sends points to another. Returns why not, or null.</summary>
    internal static string Send(Dictionary<string, int> purses, IReadOnlyList<string> from, string to, int amount)
    {
        if (amount <= 0 || from.Contains(to)) return "Nothing to send.";
        if (Of(purses, from) < amount) return "You have only " + Of(purses, from) + " points.";
        Take(purses, from, amount); Give(purses, new[] { to }, amount); return null;
    }
}
