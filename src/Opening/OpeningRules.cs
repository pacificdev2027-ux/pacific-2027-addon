using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace Pacific2027.Opening;

/// <summary>What a campaign says about its opening days ("openingDays" in its campaign.json).</summary>
internal sealed class OpeningRules
{
    /// <summary>What the opening report says once the days are over, and the sentence it takes the place of.</summary>
    internal string Situation, Instead;
    internal double Days, Ships = 0.1, Aircraft = 0.15, Damage = 0.4, AircraftLeast = 0;

    internal static OpeningRules Parse(JObject root)
    {
        if (!(root["openingDays"] is JObject o)) return null;
        var r = new OpeningRules { Days = (double?)o["days"] ?? 2 };
        r.Ships = (double?)o["shipLosses"] ?? r.Ships; r.Aircraft = (double?)o["aircraftLosses"] ?? r.Aircraft; r.Damage = (double?)o["returnedDamage"] ?? r.Damage;
        r.AircraftLeast = Math.Min(r.Aircraft, (double?)o["aircraftLossesLeast"] ?? 0);
        r.Situation = (string)o["situation"]; r.Instead = (string)o["instead"];
        return r.Days > 0 ? r : null;
    }

    /// <summary>
    /// Which of the lost come back so that a side is not left with fewer than it should have: the most valuable first.
    /// </summary>
    internal static List<T> Return<T>(IEnumerable<T> lost, int had, double share, Func<T, double> value)
    {
        var all = lost.OrderByDescending(value).ToList();
        return all.Take(Math.Max(0, all.Count - (int)Math.Floor(had * share))).ToList();
    }

    /// <summary>Spreads aircraft lost on the ground over the squadrons: more where the weight is greater, never more than half of one.</summary>
    internal static int[] Spread(IReadOnlyList<(int Count, double Weight)> squadrons, int lose, Random dice)
    {
        var taken = new int[squadrons.Count];
        for (; lose > 0; lose--)
        {
            double all = 0; for (int i = 0; i < taken.Length; i++) if (taken[i] < squadrons[i].Count / 2) all += squadrons[i].Weight * squadrons[i].Count;
            if (all <= 0) break;
            double at = dice.NextDouble() * all; int hit = -1;
            for (int i = 0; i < taken.Length; i++) if (taken[i] < squadrons[i].Count / 2) { hit = i; at -= squadrons[i].Weight * squadrons[i].Count; if (at <= 0) break; }
            taken[hit]++;
        }
        return taken;
    }
}
