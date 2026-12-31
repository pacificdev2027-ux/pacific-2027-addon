using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Game.Units;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Staff;

/// <summary>
/// Loadouts of our own on other mods' aircraft. When several mods change the same line of an aircraft's file the game keeps the first mod's, and we come
/// last, so a loadout cannot be added by file where another mod already gave the list. Instead "loadouts\(aircraft).txt" in the add-on's folder is laid over the
/// game's own copy as the campaign reads the aircraft: "Add=" names the new loadouts, the sections are written as in an aircraft file. The battle reads the same copy.
/// Also: every station that still has US Naval Aviation's extended-range LRASM (or a copy of it), which flies into the sea, gets the ordinary AGM-158C-1.
/// </summary>
[HarmonyPatch(typeof(UnitCatalog), "LoadAircraft")]
internal static class OwnLoadouts
{
    private const string Ordinary = "fork_agm-158c-1";
    private static readonly string[] Old = { "usn_agm-158c-3", "dts_agm-158c-3", "f16_agm-158c-3" };

    /// <summary>A station's line with the ordinary missile, or null if it has none of the old ones. The part after "|" (rail or year) stays.</summary>
    internal static string Swap(string value)
    {
        if (string.IsNullOrEmpty(value) || value.IndexOf("agm-158c-3", StringComparison.OrdinalIgnoreCase) < 0) return null;
        var now = value;
        foreach (var o in Old) now = now.Replace(o, Ordinary);
        return now == value ? null : now;
    }

    /// <summary>The added loadouts' names, and the sections with their lines.</summary>
    internal static (List<string> Add, Dictionary<string, Dictionary<string, string>> Sections) Parse(IEnumerable<string> lines)
    {
        var add = new List<string>();
        var sections = new Dictionary<string, Dictionary<string, string>>();
        Dictionary<string, string> now = null;
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l != "" && l[0] != '#'))
        {
            if (line[0] == '[') { sections[line.Trim('[', ']')] = now = new Dictionary<string, string>(); continue; }
            int at = line.IndexOf('=');
            if (at < 1) continue;
            string key = line.Substring(0, at).Trim(), value = line.Substring(at + 1).Trim();
            if (now != null) now[key] = value;
            else if (key == "Add") add.AddRange(value.Split(',').Select(v => v.Trim()).Where(v => v != ""));
        }
        return (add, sections);
    }

    private static bool Lay(string unitIni, Dictionary<string, Dictionary<string, string>> data)
    {
        string file = Path.Combine(UnityEngine.Application.streamingAssetsPath, "Pacific2027Addon", "loadouts", unitIni + ".txt");
        if (!File.Exists(file) || !data.TryGetValue("WeaponSystems", out var systems) || !systems.TryGetValue("AvailableLoadouts", out var offered)) return false;
        var (add, sections) = Parse(File.ReadAllLines(file));
        var have = offered.Split(',').Select(l => l.Trim()).Where(l => l != "").ToList();
        var fresh = add.Except(have, StringComparer.OrdinalIgnoreCase).ToList();
        if (fresh.Count == 0) return false;
        foreach (var s in sections)
        {
            if (!data.TryGetValue(s.Key, out var into)) data[s.Key] = into = new Dictionary<string, string>();
            foreach (var line in s.Value) into[line.Key] = line.Value;
        }
        systems["AvailableLoadouts"] = string.Join(",", have.Concat(fresh));
        Plugin.Log.LogInfo($"Own loadouts: {unitIni} gets {string.Join(", ", fresh)}.");
        return true;
    }

    private static bool OrdinaryLrasm(string unitIni, Dictionary<string, Dictionary<string, string>> data)
    {
        int changed = 0;
        foreach (var section in data.Where(s => s.Key.StartsWith("WeaponSystem", StringComparison.OrdinalIgnoreCase)).Select(s => s.Value).ToList())
            foreach (var line in section.Where(l => l.Key.StartsWith("Station", StringComparison.OrdinalIgnoreCase) || l.Key.StartsWith("DateBased_", StringComparison.OrdinalIgnoreCase)).ToList())
                if (Swap(line.Value) is string now) { section[line.Key] = now; changed++; }
        if (changed > 0) Plugin.Log.LogInfo($"Ordinary LRASM: {changed} stations of {unitIni}.");
        return changed > 0;
    }

    /// <summary>The newer version of a missile ("loadouts\newer_missiles.txt"); returns the old one's name if any station changed.</summary>
    private static string Newer(string unitIni, Dictionary<string, Dictionary<string, string>> data)
    {
        string file = Path.Combine(UnityEngine.Application.streamingAssetsPath, "Pacific2027Addon", "loadouts", "newer_missiles.txt");
        if (!File.Exists(file) || NewerMissiles.For(unitIni, File.ReadAllLines(file)) is not NewerMissiles.Rule rule) return null;
        if (Utils.openIniFile("/ammunition", "/" + rule.New + ".ini", logErrors: false) == null) return null; // its mod is not there: the old one stays
        int changed = NewerMissiles.Apply(data, rule);
        if (changed == 0) return null;
        Plugin.Log.LogInfo($"Newer missile: {rule.New} for {rule.Old} on {changed} lines of {unitIni}.");
        return rule.Old;
    }

    static void Prefix(string unitIni)
    {
        try
        {
            var data = Utils.openIniFile("/aircraft", "/" + unitIni + ".ini", logErrors: false)?.Data;
            if (data == null) return;
            bool laid = Lay(unitIni, data), swapped = OrdinaryLrasm(unitIni, data);
            string older = Newer(unitIni, data); // after Lay: our own loadouts name the old one too
            var known = laid || swapped || older != null ? UnitCatalog.Find(unitIni).Parameters : null;
            if (known?._loadouts == null) return;
            // The game counted what each loadout carries when it started, and the decks' stocks go by that: count the changed ones again. It skips those it has.
            foreach (var l in known._loadouts.Where(l => l.Value?.AmmunitionAmounts != null && l.Value.AmmunitionAmounts.Keys.Any(k => k == older || Old.Contains(k))).Select(l => l.Key).ToList()) known._loadouts.Remove(l);
            AccessTools.Method(typeof(SimpleObjectParameters), "LoadLoadouts").Invoke(null, new object[] { known });
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Own loadouts ({unitIni}): {e}"); }
    }
}
