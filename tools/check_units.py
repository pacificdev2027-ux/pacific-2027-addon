"""Every ship and aircraft the campaigns can buy or start with must be in the game: in the base game, an enabled mod or our own folder.

The core refuses to load a campaign, a running one too, when a single catalogue unit is missing or its mod is switched off.
Usage: python -I check_units.py    Exit code 1 when one is missing.
"""
import glob, json, os, re, sys
G = r"D:\SteamLibrary\steamapps\common\Sea Power\Sea Power_Data"
W = r"D:\SteamLibrary\steamapps\workshop\content\1286220"
S = os.path.expandvars(r"%USERPROFILE%\AppData\LocalLow\Triassic Games\Sea Power\usersettings.ini")
HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))


def folders():
    out = [os.path.join(HERE, "mod")]
    for m in re.finditer(r"^\s*Mod\d+Directory=([^,\n]+),True", open(S, encoding="utf-8", errors="replace").read(), re.M):
        out += [p for p in (os.path.join(r, m.group(1).strip()) for r in (W, os.path.join(G, "StreamingAssets"))) if os.path.isdir(p)][:1]
    return out


roots = folders() + [os.path.join(G, "StreamingAssets", "original")]
have = {os.path.splitext(f)[0].lower() for r in roots for k in ("vessels", "aircraft", "submarines", "land_units") if os.path.isdir(os.path.join(r, k)) for f in os.listdir(os.path.join(r, k)) if f.lower().endswith(".ini")}
bad = 0; twice = []
def once(pairs):
    """a name written twice in one list: only the last counts, so the first is lost without a word"""
    d = {}
    for k, v in pairs:
        if k in d: twice.append(k)
        d[k] = v
    return d
for p in sorted(glob.glob(os.path.join(HERE, "mod", "dynamic_campaigns", "*", "campaign.json"))):
    c = json.load(open(p, encoding="utf-8-sig"), object_pairs_hook=once); cat = c.get("catalogue", []); ground = {e["unit"] for e in cat if e.get("ground")}
    standins = c.get("dependencies", {}).get("standInUnits", {})  # in the missile war only, never in a battle
    want = {e["unit"]: "catalogue" for e in cat if not e.get("ground")}
    for f in c.get("forces", []):
        if f.get("type") != "Ground":
            for u in f.get("units", []):
                want.setdefault(u.split()[0], "force " + f.get("name", "?"))
    for kind in ("garrisons", "airDefence", "troops"):
        for nation, units in (c.get("ground", {}).get(kind) or {}).items():
            for u in units if isinstance(units, list) else []: want.setdefault(u, f"ground {kind} {nation}")
    for nation, sold in (c.get("ground", {}).get("defences") or {}).items():
        for d in sold if isinstance(sold, list) else []:
            if isinstance(d, dict) and d.get("unit"): want.setdefault(d["unit"], "ground defences " + nation)
    for side, o in (c.get("p2027Oilers") or {}).items(): want.setdefault(o["unit"], "oiler " + side)
    for u, where in sorted(want.items()):
        if u.lower() not in have and u not in ground and u not in standins:
            bad += 1; print(f"NOT IN THE GAME: {u} ({where}, {os.path.basename(os.path.dirname(p))})")
print("Units: every one is in the game or an enabled mod." if not bad else f"Units: {bad} missing. The campaign would not load.")
for k in twice: print(f"WRITTEN TWICE in one list of a campaign.json: {k}")
sys.exit(1 if bad or twice else 0)
