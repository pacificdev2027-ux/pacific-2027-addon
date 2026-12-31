using System;
using System.Collections.Generic;
using System.Linq;

namespace Pacific2027.Staff;

/// <summary>
/// A newer version of a missile in place of the old one on an aircraft's stations, from a year on, by the list "loadouts\newer_missiles.txt". It is written the
/// game's own way ("DateBased_x=0,old|2017,new"), so campaigns set earlier keep the old missile. No game types: tested offline.
/// </summary>
internal static class NewerMissiles
{
    internal readonly struct Rule
    {
        internal readonly string Old, New;
        internal readonly int Year;
        internal Rule(string old, int year, string newer) { Old = old; Year = year; New = newer; }
    }

    /// <summary>The line of the list for this aircraft: the first that fits.</summary>
    internal static Rule? For(string aircraft, IEnumerable<string> lines)
    {
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l != "" && l[0] != '#'))
        {
            var half = line.Split('=');
            if (half.Length != 2) continue;
            string who = half[0].Trim();
            bool fits = who.EndsWith("*") ? aircraft.StartsWith(who.TrimEnd('*'), StringComparison.OrdinalIgnoreCase) : who.Equals(aircraft, StringComparison.OrdinalIgnoreCase);
            if (!fits) continue;
            var what = half[1].Split(',').Select(w => w.Trim()).ToArray();
            return what.Length == 3 && int.TryParse(what[1], out int year) ? new Rule(what[0], year, what[2]) : null;
        }
        return null;
    }

    /// <summary>A ship's magazine in this year: the newer missile, or null if the one named stays.</summary>
    internal static string InMagazine(string ship, string missile, int year, IEnumerable<string> lines)
    {
        missile = (missile ?? "").Split(new[] { "//", "\t", " " }, StringSplitOptions.None)[0]; // some files have a remark behind it
        if (missile == "") return null;
        var rule = For(ship, lines.Where(l => l.IndexOf("=" + missile + ",", StringComparison.OrdinalIgnoreCase) >= 0));
        return rule is Rule r && year >= r.Year ? r.New : null;
    }

    /// <summary>A by-year line with the new missile added after the old one, or null if the old one is not there or already followed by something newer.</summary>
    internal static string InYears(string value, Rule rule)
    {
        var steps = new List<(int Year, string What)>();
        foreach (var part in (value ?? "").Split('|'))
        {
            int comma = part.IndexOf(',');
            if (comma < 0 || !int.TryParse(part.Substring(0, comma).Trim(), out int year)) return null;
            steps.Add((year, part.Substring(comma + 1).Trim()));
        }
        steps = steps.OrderBy(s => s.Year).ToList();
        int at = steps.FindLastIndex(s => s.What.Equals(rule.Old, StringComparison.OrdinalIgnoreCase));
        if (at < 0 || at + 1 < steps.Count && steps[at + 1].Year <= rule.Year) return null;
        if (steps[at].Year >= rule.Year) steps[at] = (steps[at].Year, rule.New);
        else steps.Insert(at + 1, (rule.Year, rule.New));
        return string.Join("|", steps.Select(s => s.Year + "," + s.What));
    }

    /// <summary>Changes the aircraft's data; returns how many lines changed.</summary>
    internal static int Apply(Dictionary<string, Dictionary<string, string>> data, Rule rule)
    {
        if (!data.TryGetValue("WeaponSystems", out var systems)) return 0;
        const string byYear = "DateBased_P27Newer";
        int changed = 0;
        foreach (var line in systems.Where(l => l.Key.StartsWith("DateBased_", StringComparison.Ordinal)).ToList())
            if (InYears(line.Value, rule) is string now) { systems[line.Key] = now; changed++; }
        foreach (var section in data.Where(s => s.Key.StartsWith("WeaponSystem", StringComparison.OrdinalIgnoreCase) && s.Key != "WeaponSystems").Select(s => s.Value).ToList())
            foreach (var line in section.Where(l => l.Key.StartsWith("Station", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                int bar = (line.Value ?? "").IndexOf('|');
                string missile = bar < 0 ? line.Value : line.Value.Substring(0, bar);
                if (missile == null || !missile.Trim().Equals(rule.Old, StringComparison.OrdinalIgnoreCase)) continue;
                section[line.Key] = byYear + (bar < 0 ? "" : line.Value.Substring(bar)); // the rail after the bar stays
                systems[byYear] = $"0,{rule.Old}|{rule.Year},{rule.New}";
                changed++;
            }
        return changed;
    }
}
