using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.State;
using Newtonsoft.Json.Linq;

namespace Pacific2027.Coop;

/// <summary>
/// Who commands what in co-op. The campaign's "coop" block names the commands and their nations, and how they are shared out among two, three
/// or four players. A ship belongs to her nation, a field and its squadrons to the field's; a ship lent to another command is written down by itself.
/// </summary>
internal sealed class Commands
{
    internal sealed class Command { internal string Id, Name; internal List<string> Nations = new List<string>(); }

    internal readonly List<Command> All = new List<Command>();
    private readonly Dictionary<int, List<List<string>>> _splits = new Dictionary<int, List<List<string>>>();
    private readonly List<(string Start, string Nation)> _units = new List<(string, string)>(), _groups = new List<(string, string)>();
    private readonly Dictionary<string, string> _byShip = new Dictionary<string, string>(), _byUnit = new Dictionary<string, string>();
    private readonly CampaignDefinition _def;

    private Commands(CampaignDefinition def) { _def = def; }

    /// <summary>Null when the campaign has no "coop" block: then everyone may command everything.</summary>
    internal static Commands Read(CampaignDefinition def, string json)
    {
        if (!(JObject.Parse(json)["coop"] is JObject coop)) return null;
        var c = new Commands(def);
        foreach (var x in coop["commands"]) c.All.Add(new Command { Id = (string)x["id"], Name = (string)x["name"], Nations = x["nations"].Select(n => (string)n).ToList() });
        foreach (var x in ((JObject)coop["shares"]).Properties()) c._splits[int.Parse(x.Name)] = x.Value.Select(p => p.Select(n => (string)n).ToList()).ToList();
        foreach (var x in ((JObject)coop["unitNations"]).Properties()) c._units.Add((x.Name, (string)x.Value));
        foreach (var x in ((JObject)coop["groupNations"]).Properties()) c._groups.Add((x.Name, (string)x.Value));
        var blue = def.PlayerSide(null).id;
        // A class that only one of our nations has says whose it is. Some stand in for another nation's: those are told apart by the ship's name.
        foreach (var g in def.catalogue.Where(e => e.side == blue && e.nation != null).GroupBy(e => e.unit)) if (g.Select(e => e.nation).Distinct().Count() == 1) c._byUnit[g.Key] = g.First().nation;
        foreach (var f in def.forces.Where(f => f.side == blue && f.units != null))
        {
            string nation = f.nation ?? c._groups.FirstOrDefault(p => f.name != null && f.name.StartsWith(p.Start, StringComparison.Ordinal)).Nation; if (nation == null) continue;
            foreach (var u in f.units) { int at = u.IndexOf(" named ", StringComparison.Ordinal); if (at > 0) foreach (var name in u.Substring(at + 7).Split(';')) c._byShip[name.Trim()] = nation; }
        }
        return c;
    }

    /// <summary>What is wrong with the block, or null.</summary>
    internal string Wrong()
    {
        var nations = _def.PlayerSide(null).nations;
        foreach (var n in nations) if (All.Count(c => c.Nations.Contains(n)) != 1) return "nation " + n + " must be in exactly one command";
        foreach (var n in All.SelectMany(c => c.Nations).Concat(_units.Select(u => u.Nation)).Concat(_groups.Select(g => g.Nation))) if (!nations.Contains(n)) return "unknown nation " + n;
        for (int players = 2; players <= 4; players++)
        {
            if (!_splits.TryGetValue(players, out var s) || s.Count != players) return "shares for " + players + " players missing";
            if (!s.SelectMany(x => x).OrderBy(x => x).SequenceEqual(All.Select(c => c.Id).OrderBy(x => x))) return "shares for " + players + " players must hold each command once";
        }
        return null;
    }

    /// <summary>The commands of each player when so many play.</summary>
    internal List<List<string>> Shares(int players) => _splits.TryGetValue(players, out var s) ? s : null;

    internal string NationOf(Hull ship, TaskForce group)
    {
        if (ship.Nation != null) return ship.Nation;
        if (ship.Name != null && _byShip.TryGetValue(ship.Name, out var named)) return named;
        if (group?.Name != null) foreach (var (start, nation) in _groups) if (group.Name.StartsWith(start, StringComparison.Ordinal)) return nation;
        if (ship.UnitIni != null) { foreach (var (start, nation) in _units) if (ship.UnitIni.StartsWith(start, StringComparison.Ordinal)) return nation; if (_byUnit.TryGetValue(ship.UnitIni, out var made)) return made; }
        return _def.PlayerSide(null).nations[0];
    }

    internal string OfNation(string nation) => All.FirstOrDefault(c => c.Nations.Contains(nation))?.Id ?? All[0].Id;

    internal string Of(Hull ship, TaskForce group, IReadOnlyDictionary<int, string> lent) => lent != null && lent.TryGetValue(ship.Id, out var to) ? to : OfNation(NationOf(ship, group));

    /// <summary>A mixed group belongs to the command with the most ships in it; with as many, to that of its first ship.</summary>
    internal string Of(TaskForce group, IReadOnlyDictionary<int, string> lent)
    {
        if (group.Ships.Count == 0) return All[0].Id;
        var owners = group.Ships.Select(s => Of(s, group, lent)).ToList();
        return owners.GroupBy(o => o).OrderByDescending(g => g.Count()).ThenBy(g => owners.IndexOf(g.Key)).First().Key;
    }

    internal string OfBase(CampaignState state, string baseId)
    {
        var b = state.Base(baseId);
        return OfNation(b == null ? null : state.NationOf(state.PlayerSideId, b.nation));
    }

    internal string Name(string id) => All.FirstOrDefault(c => c.Id == id)?.Name ?? id;
}
