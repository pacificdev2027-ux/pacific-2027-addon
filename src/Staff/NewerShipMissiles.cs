using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Units;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Staff;

/// <summary>
/// The newer version of a missile in ships' magazines ("loadouts\newer_ship_missiles.txt"), laid over the game's own copy of the ship as the campaign reads it;
/// the battle reads the same copy. A campaign set before the year gets the old missile back. Ships of a war already running keep their number of rounds.
/// </summary>
[HarmonyPatch(typeof(UnitCatalog), "StoresIn")]
internal static class NewerShipMissiles
{
    private static string[] _lines;
    /// <summary>What was changed: ship → the lines and what they said.</summary>
    private static readonly Dictionary<string, List<(string Section, string Key, string Was)>> Changed = new Dictionary<string, List<(string, string, string)>>();

    private static string[] Lines()
    {
        if (_lines != null) return _lines;
        string file = Path.Combine(UnityEngine.Application.streamingAssetsPath, "Pacific2027Addon", "loadouts", "newer_ship_missiles.txt");
        return _lines = File.Exists(file) ? File.ReadAllLines(file) : new string[0];
    }

    private static bool There(string ammo) => Utils.openIniFile("/ammunition", "/" + ammo + ".ini", logErrors: false) != null;

    private static UnitCatalog _of;
    private static readonly HashSet<string> Seen = new HashSet<string>();

    static void Prefix(UnitCatalog __instance, string unitIni)
    {
        try
        {
            if (unitIni == null) return;
            if (_of != __instance) { _of = __instance; Seen.Clear(); } // another campaign, maybe another year
            if (!Seen.Add(unitIni)) return;
            var data = Utils.openIniFile("/vessels", "/" + unitIni + ".ini", logErrors: false)?.Data;
            if (data == null) return;
            if (Changed.TryGetValue(unitIni, out var before))
            {
                foreach (var (s, k, was) in before) if (data.TryGetValue(s, out var sec)) sec[k] = was;
                Changed.Remove(unitIni);
            }
            var now = new List<(string, string, string)>();
            foreach (var section in data)
                foreach (var line in section.Value.Where(l => l.Key.StartsWith("Ammunition", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    if (!(NewerMissiles.InMagazine(unitIni, line.Value, __instance._year, Lines()) is string newer) || !There(newer)) continue;
                    now.Add((section.Key, line.Key, line.Value));
                    section.Value[line.Key] = newer;
                }
            if (now.Count == 0) return;
            Changed[unitIni] = now;
            Plugin.Log.LogInfo($"Newer missile: {now.Count} magazines of {unitIni}.");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Newer ship missiles ({unitIni}): {e.Message}"); }
    }

    /// <summary>The ships' own counts go by the missile's name: the old name's rounds pass to the new one.</summary>
    internal static void Carry(CampaignState state, DynamicCampaignMod.Core.Data.IUnitCatalog catalog)
    {
        foreach (var ship in state.TaskForces.SelectMany(t => t.Ships))
        {
            if (catalog.Ship(ship.UnitIni) == null || !Changed.TryGetValue(ship.UnitIni, out var lines)) continue;
            var full = Logistics.FullLoad(catalog.Ship(ship.UnitIni), ship).ToDictionary(x => x.Key, x => x.Value);
            foreach (string old in lines.Select(l => l.Was).Distinct())
            {
                if (full.ContainsKey(old) || !ship.Ammo.TryGetValue(old, out int left)) continue;
                string newer = NewerMissiles.InMagazine(ship.UnitIni, old, int.MaxValue, Lines());
                if (newer == null || !full.TryGetValue(newer, out int most)) continue;
                ship.Ammo.TryGetValue(newer, out int have);
                ship.Ammo[newer] = Math.Min(most, have + left);
                ship.Ammo.Remove(old);
            }
        }
    }
}
