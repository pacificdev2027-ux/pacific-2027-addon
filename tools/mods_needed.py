"""Which mods must be switched ON in the game's Mods menu for the campaign's units to exist.

Usage: python -I mods_needed.py <game StreamingAssets\\original> <workshop dir> <campaign.json> <usersettings.ini>

The game only loads units from mods that are switched on; the unit inventory counts every installed mod. This lists the
campaign's units that no switched-on source provides, grouped by the switched-off mods that would provide them.
"""
import json
import os
import re
import sys
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from unit_inventory import scan, used_units, mod_name  # noqa: E402


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    original, workshop, campaign, settings = sys.argv[1:5]
    enabled = {}
    for line in open(settings, encoding="utf-8", errors="replace"):
        m = re.match(r"\s*Mod\d+Directory=([^,]+),(True|False),", line)
        if m:
            enabled[m.group(1).strip()] = m.group(2) == "True"

    inv = defaultdict(list)
    scan(original, "base", inv)
    names = {}
    for item in os.listdir(workshop):
        folder = os.path.join(workshop, item)
        if os.path.isdir(folder):
            names[item] = mod_name(folder)
            scan(folder, item, inv)

    used = used_units(json.load(open(campaign, encoding="utf-8-sig")))
    missing_by_mod = defaultdict(list)
    nowhere = []
    for u in sorted(used):
        sources = {s for _, s in inv.get(u, [])}
        if "base" in sources or any(enabled.get(s) for s in sources):
            continue
        if not sources:
            nowhere.append(u)
            continue
        # Prefer the mod that provides the most of the missing units (fewest switches).
        for s in sources:
            missing_by_mod[s].append(u)

    # Greedy cover: fewest mods that provide every missing unit.
    need = {u for us in missing_by_mod.values() for u in us}
    chosen = []
    while need:
        best = max(missing_by_mod, key=lambda s: len(need & set(missing_by_mod[s])))
        got = need & set(missing_by_mod[best])
        if not got:
            break
        chosen.append((best, sorted(got)))
        need -= got

    print(f"Campaign units: {len(used)}. Missing because their mod is switched off: {sum(len(g) for _, g in chosen)}.")
    print("\nSWITCH THESE ON in the Mods menu:")
    for mod, units in chosen:
        print(f"  {names.get(mod, mod)}  (Workshop {mod})  -> {', '.join(units)}")
    if nowhere:
        # The core refuses to start if a ship, aircraft or buildable (non-ground) catalogue unit is unknown.
        c = json.load(open(campaign, encoding="utf-8-sig"))
        checked = set()
        for f in c.get("forces", []):
            for u in f.get("units", []):
                checked.add(re.sub(r"\s+x\d+$", "", u.split(" named ")[0].strip()).lower())
        for e in c.get("catalogue", []):
            if not e.get("ground"):
                checked.add((e.get("unit") or "").lower())
        for carrier, wing in (c.get("airWings") or {}).items():
            checked.update(a.lower() for a in wing)
        blocking = [u for u in nowhere if u in checked]
        harmless = [u for u in nowhere if u not in checked]
        if blocking:
            print("\nBLOCKS THE START (no mod provides them, and the core checks them):", ", ".join(blocking))
        if harmless:
            print("\nNot installed anywhere, but not checked by the core (abstract missile stocks, add-on batteries):", ", ".join(harmless))


if __name__ == "__main__":
    main()
