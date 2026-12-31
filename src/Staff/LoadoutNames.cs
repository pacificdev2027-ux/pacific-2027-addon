using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DynamicCampaignMod.Core.Data;

namespace Pacific2027.Staff;

/// <summary>
/// One readable name for every loadout: what it is for, its main weapon with the number carried, and "extra fuel" when it flies farther than the
/// aircraft's other loadouts for the same job: "Strike · 4× JASSM-ER · extra fuel". The mods' own names mean different things from one aircraft to
/// the next ("Long Range" is drop tanks on one and longer-ranged missiles on another), so the name is made from what the aircraft really carries.
/// Only the shown text: the loadout's key, which missions, saves and orders use, never changes. No game code here, so the tests can run it.
/// </summary>
internal static class LoadoutNames
{
    private static readonly Dictionary<string, string> Plain = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AEW"] = "Early Warning", ["EW"] = "Electronic Warfare", ["Recon"] = "Reconnaissance", ["SAR"] = "Search and Rescue", ["CSAR"] = "Combat Search and Rescue",
        ["Gun"] = "Guns Only", ["Empty"] = "Unarmed", ["PlaneGuard"] = "Plane Guard", ["Chaff"] = "Chaff", ["Ferry"] = "Ferry", ["Tanker"] = "Tanker", ["Transport"] = "Transport",
    };

    private static readonly (string Start, string Role)[] Roles =
    {
        ("AirToAir", "Air to Air"), ("AAMT", "Air to Air"), ("AntiShip", "Anti-Ship"), ("Anti-ship", "Anti-Ship"), ("AntiArmor", "Anti-Tank"), ("ASW", "Anti-Submarine"), ("CAS", "Close Support"),
        ("SEAD", "SEAD"), ("DEAD", "SEAD"), ("Strike", "Strike"), ("LandAttack", "Strike"), ("JASSM", "Strike"), ("JSOW", "Strike"), ("Stealth", "Stealth Strike"), ("Decoy", "Decoys"), ("Default", "Standard"), ("AirPatrol", "Air Patrol"),
    };

    internal static string Role(string key) => Plain.TryGetValue(key, out var p) ? p : Roles.FirstOrDefault(r => key.StartsWith(r.Start, StringComparison.OrdinalIgnoreCase)).Role;

    /// <summary>A key as words, for where the aircraft isn't known: "StrikeLongRange" -> "Strike, long range".</summary>
    internal static string Words(string key)
    {
        if (string.IsNullOrEmpty(key)) return key ?? "";
        if (Plain.TryGetValue(key, out var plain)) return plain;
        var role = Roles.FirstOrDefault(r => key.StartsWith(r.Start, StringComparison.OrdinalIgnoreCase));
        string rest = role.Start == null ? key : Regex.IsMatch(role.Start, "^(JASSM|JSOW|AAMT)$") ? key : key.Substring(role.Start.Length);
        rest = Regex.Replace(rest, @"V?Long[Rr]ange", " LongRange ");
        rest = Regex.Replace(rest, @"[_()]+", " ");
        rest = Regex.Replace(rest, @"(?<=[a-z])(?=[A-Z0-9])|(?<=[A-Z])(?=[A-Z][a-z])", " ").Replace("Long Range", "long range").Trim();
        rest = Regex.Replace(rest, @"\s+", " ");
        rest = Regex.Replace(rest, @"\b[A-Z][a-z]+\b", m => m.Value.ToLowerInvariant());
        if (role.Role == null) return char.ToUpperInvariant(rest[0]) + rest.Substring(1);
        return rest.Length == 0 ? role.Role : role.Role + ", " + rest;
    }

    /// <summary>A weapon's name short enough for a title. The game's names read "AGM-158B-2,JASSM-ER,Land Attack,long text".</summary>
    internal static string Weapon(string name, bool full = false)
    {
        // the core puts the second part in brackets: "GBU-53 (SDB_II)"
        var core = Regex.Match(name ?? "", @"^([^,]+?) \(([^()]*)\)$");
        if (core.Success && !Regex.IsMatch(core.Groups[2].Value, @"^(\d+ ?kg|ER)$")) name = core.Groups[1].Value + "," + core.Groups[2].Value;
        var parts = (name ?? "").Split(',').Select(p => p.Trim()).ToArray();
        string code = parts[0], nick = parts.Length > 1 ? parts[1].Replace('_', ' ') : "";
        var bomb = Regex.Match(code, @"^Type-(\d+)-\d$");
        if (bomb.Success) return bomb.Groups[1].Value + " kg bombs";
        code = code.Replace("Ⅱ", "II").Replace("Ⅲ", "III").Replace("Ⅰ", "I");
        nick = nick.Replace("Ⅱ", "II");
        code = Regex.Replace(code, @"\(V\)\d(/B)?|/B$", "");
        code = Regex.Replace(code, @"\s*\((\d+)\s*kg\)", " $1 kg");
        code = Regex.Replace(code, @"(\d)kg\b", "$1 kg");
        // the mods spell the same weapon in several ways
        code = Regex.Replace(code, @"^MK[ -](?=\d)", "Mk ", RegexOptions.IgnoreCase);
        code = Regex.Replace(code, @"^KH-", "Kh-");
        code = Regex.Replace(code, @"^(AIM-120[A-D])(\d)$", "$1-$2");
        code = Regex.Replace(code, @"^JSM LAND$", "JSM");
        if (Regex.IsMatch(code, @"^\d+-I+$")) code += " bombs";
        nick = Regex.Replace(nick, @"^(Block \w+) (\S+)$", "$2 $1");
        if (nick.Length == 0 || nick.Length > 20 || Regex.IsMatch(nick, @"^(L\d+|AGM|HE|HEAT|Torpedo|Glide Bomb|Anti Ship|Land Attack|LHT|ALWT|ASROC|AMRAAM|Sidewinder|Sparrow|.*lbs)$") && !full) return code.Trim();
        if (nick.Length > 20 || nick == "Land Attack" || nick == "Anti Ship") return code.Trim();
        if (full) return code + " " + nick;
        return Regex.IsMatch(code, @"^(AGM|AHM|ADM)-") ? nick : Regex.IsMatch(code, @"^(GBU|CBU|X|AIM)-") && code.Length + nick.Length < 20 ? code + " " + nick : code;
    }

    private static bool Fires(WeaponSpec w) => w != null && (w.Category == AmmoCategory.Missile || w.Category == AmmoCategory.Bomb || w.Category == AmmoCategory.Rocket || w.Category == AmmoCategory.Torpedo || w.Category == AmmoCategory.AntiSubmarine);

    /// <summary>The loadout's weapons that belong to its job, the most telling first.</summary>
    private static List<(string Ammo, int Count, WeaponSpec Spec)> MainOf(string role, LoadoutSpec l, Func<string, WeaponSpec> weapon)
    {
        var all = l.Weapons.Where(w => w.Value > 0).Select(w => (Ammo: w.Key, Count: w.Value, Spec: weapon(w.Key))).Where(w => Fires(w.Spec)).ToList();
        double Weight((string Ammo, int Count, WeaponSpec Spec) w) => w.Count * Math.Max(1, w.Spec.WeightKg > 0 ? w.Spec.WeightKg : w.Spec.Power);
        bool Air(WeaponSpec w) => w.Aaw && !w.Land && !w.Asuw;
        var air = all.Where(w => Air(w.Spec)).OrderByDescending(w => w.Spec.RangeNm).ThenByDescending(w => w.Count).ToList();
        var ground = all.Where(w => !w.Spec.Aaw && (w.Spec.Land || w.Spec.Asuw)).OrderByDescending(Weight).ToList();
        switch (role)
        {
            case "Air to Air": case "Air Patrol": return air;
            case "Anti-Ship": return (ground.Count > 0 ? ground : all.Except(air).ToList()).OrderByDescending(w => w.Spec.Asuw && w.Spec.Missile && !w.Spec.AntiRadiation).ThenByDescending(w => w.Spec.PrimaryAsuw).ThenByDescending(Weight).ToList();
            case "Anti-Submarine": return all.Where(w => w.Spec.AswWeapon).OrderByDescending(Weight).ToList();
            case "SEAD": return ground.OrderByDescending(w => w.Spec.AntiRadiation).ThenByDescending(Weight).ToList();
            case "Decoys": return all.Except(air).OrderByDescending(w => w.Count).ToList();
            case "Standard": return air.Count > 0 && (air[0].Spec.RangeNm >= 15 || ground.Count == 0) ? air : ground.Count > 0 ? ground : all;
            default: return ground.Count > 0 ? ground : all.Except(air).ToList();
        }
    }

    /// <summary>Every loadout of one aircraft, by key. No two get the same name.</summary>
    internal static Dictionary<string, string> Of(IEnumerable<LoadoutSpec> loadouts, Func<string, WeaponSpec> weapon, Func<string, string> ammoName)
    {
        var rows = new List<(LoadoutSpec L, string Role, List<(string Ammo, int Count, WeaponSpec Spec)> Main, bool Fuel)>();
        var list = loadouts.Where(l => !string.IsNullOrEmpty(l?.Name)).GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        foreach (var l in list)
        {
            string role = Role(l.Name);
            var alike = list.Where(o => Role(o.Name) == role).ToList();
            bool fuel = !Plain.ContainsKey(l.Name) && l.FuelKg > alike.Min(o => o.FuelKg) * 1.01;
            rows.Add((l, role, role == null || Plain.ContainsKey(l.Name) ? new() : MainOf(role, l, weapon), fuel));
        }
        string Name(int i, int level)
        {
            var (l, role, main, fuel) = rows[i];
            if (role == null) return Words(l.Name);
            string text = role;
            if (main.Count > 0) text += " · " + string.Join(" + ", main.Select(w => (w.Count, Name: Weapon(ammoName(w.Ammo), level >= 2))).GroupBy(w => w.Name).Take(level >= 1 ? 2 : 1).Select(g => $"{g.Sum(w => w.Count)}× {g.Key}"));
            else if (role == "Anti-Submarine" && l.Weapons.Any(w => w.Value > 0 && weapon(w.Key)?.Category == AmmoCategory.Sonobuoy)) text += " · sonobuoys only";
            else if (level == 0 && !Plain.ContainsKey(l.Name)) text = Words(l.Name).Replace(", long range", "");
            if (level >= 3) { var w = Words(l.Name); int comma = w.IndexOf(", ", StringComparison.Ordinal); string own = comma < 0 ? "" : w.Substring(comma + 2).Replace("long range", "").Trim(); if (own.Length > 0) text += " · " + own; }
            return fuel ? text + " · extra fuel" : text;
        }
        var names = rows.Select((_, i) => Name(i, 0)).ToArray();
        for (int level = 1; level <= 3; level++)
            foreach (var same in names.Select((n, i) => (n, i)).GroupBy(x => x.n).Where(g => g.Count() > 1).ToList())
                foreach (var (_, i) in same) names[i] = Name(i, level);
        foreach (var same in names.Select((n, i) => (n, i)).GroupBy(x => x.n).Where(g => g.Count() > 1).ToList())
        {
            int k = 0;
            foreach (var (n, i) in same) names[i] = ++k == 1 ? n : $"{n} · option {k}";
        }
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < rows.Count; i++) result[rows[i].L.Name] = names[i];
        return result;
    }
}
