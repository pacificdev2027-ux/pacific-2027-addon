"""Inventory of every unit (vessel, aircraft, land unit, ammunition) in the base game and the installed mods,
checked against what the Pacific 2027 campaign uses.

Usage: python -I unit_inventory.py <game StreamingAssets\\original> <workshop content dir> <campaign.json> <out.json>

Prints:
  - units the campaign names that no installed source provides (would fail in game),
  - which mod each used unit comes from (so the add-on can list its dependencies),
  - installed units of the campaign's nations that the campaign does not use yet (candidates to add).
"""
import json
import os
import re
import sys
from collections import defaultdict

KINDS = {"vessels": "vessel", "aircraft": "aircraft", "land_units": "land", "ammunition": "ammo"}
# Data folders some mods use instead of the game's names.
ALIASES = {"ammunition_aam": "ammunition", "ammunition_strike": "ammunition", "ships": None}
SKIP = re.compile(r"(_mat|_squadrons|_variants|_names|animations_|_info)", re.I)


def mod_name(folder):
    info = os.path.join(folder, "_info.ini")
    if os.path.exists(info):
        for line in open(info, encoding="utf-8", errors="replace"):
            if line.startswith("Name="):
                return line[5:].strip()
    return os.path.basename(folder)


def is_patch(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as fh:
            for line in fh:
                s = line.strip()
                if s:
                    return s.lower().startswith("#!extend") or s.lower().startswith("#!patch")
    except OSError:
        pass
    return False


def scan(root, source, inv):
    for dirpath, dirnames, filenames in os.walk(root):
        top = os.path.relpath(dirpath, root).split(os.sep)
        folder = next((p for p in top if p in KINDS or p in ALIASES), None)
        if folder is None:
            continue
        folder = ALIASES.get(folder, folder)
        if folder is None:
            continue
        kind = KINDS[folder]
        for f in filenames:
            if not f.endswith(".ini") or SKIP.search(f):
                continue
            key = f[:-4].lower()
            if is_patch(os.path.join(dirpath, f)):
                continue  # "#!extend" files only change a unit defined elsewhere
            inv[key].append((kind, source))


def used_units(c):
    used = set()

    def add(u):
        if isinstance(u, str) and u:
            used.add(re.sub(r"\s+x\d+$", "", u.split(" named ")[0].strip()).lower())

    for f in c.get("forces", []) + c.get("p2027BatteryForces", []):
        for u in f.get("units", []):
            add(u)
        if isinstance(f.get("airborne"), dict):
            add(f["airborne"].get("unit"))
    for e in c.get("catalogue", []):
        add(e.get("unit"))
    for carrier, wing in (c.get("airWings") or {}).items():
        add(carrier)
        for a in wing:
            add(a)
    for t in c.get("groupTemplates", []):
        for s in t.get("slots", []):
            for k in s.get("classes", {}):
                add(k)
    for p in (c.get("strikes") or {}).get("pools", []):
        add(p.get("ammo"))
    return used


def nation_prefixes(c):
    """Unit-key prefixes the campaign's own units use, per side, to find relevant unused units."""
    pref = defaultdict(set)
    for f in c.get("forces", []):
        for u in f.get("units", []):
            pref[f["side"]].add(u.split("_")[0].lower())
    return pref


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    original, workshop, campaign_path, out_path = sys.argv[1:5]
    inv = defaultdict(list)
    scan(original, "base game", inv)
    names = {}
    for item in sorted(os.listdir(workshop)):
        folder = os.path.join(workshop, item)
        if os.path.isdir(folder):
            names[item] = mod_name(folder)
            scan(folder, f"{names[item]} ({item})", inv)

    c = json.load(open(campaign_path, encoding="utf-8-sig"))
    used = used_units(c)
    missing = sorted(u for u in used if u not in inv)
    by_source = defaultdict(list)
    for u in sorted(used):
        for kind, src in inv.get(u, []):
            by_source[src].append(u)

    prefixes = nation_prefixes(c)
    all_pref = set().union(*prefixes.values()) if prefixes else set()
    unused = defaultdict(list)
    for key, entries in inv.items():
        kinds = {k for k, _ in entries}
        if key in used or not ({"vessel", "aircraft", "land"} & kinds):
            continue
        if key.split("_")[0] in all_pref:
            src = [s for _, s in entries if s != "base game"]
            if src:  # only mod-provided ones: the base game's Cold War units are rarely 2027 material
                unused[src[-1]].append(f"{key} [{'/'.join(sorted(kinds))}]")

    print(f"Units the campaign uses: {len(used)}; provided by installed sources: {len(used) - len(missing)}")
    print(f"\nMISSING ({len(missing)}): named by the campaign, found in no installed source")
    for u in missing:
        print("  ", u)
    print("\nUSED, by source (dependencies):")
    for src, units in sorted(by_source.items(), key=lambda kv: -len(kv[1])):
        print(f"  {src}: {len(units)}")
    print("\nINSTALLED BUT UNUSED (mod units with the campaign's nation prefixes):")
    for src, units in sorted(unused.items()):
        print(f"  {src}:")
        for u in sorted(units):
            print("     ", u)
    json.dump({"missing": missing, "used_by_source": by_source, "unused": unused}, open(out_path, "w", encoding="utf-8"), indent=1)


if __name__ == "__main__":
    main()
