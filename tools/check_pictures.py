"""Every unit the campaign names must show a picture, found the way the game and src/Map/UnitPictures.cs find it.

Usage: python -I check_pictures.py [campaign.json] [-v]
Pictures: the game's own (names in globalgamemanagers), ui/profiles of the enabled mods, and those in our mod folder.
Exit code 1 when a unit has none.
"""
import json, os, re, sys
G = r"D:\SteamLibrary\steamapps\common\Sea Power\Sea Power_Data"
W = r"D:\SteamLibrary\steamapps\workshop\content\1286220"
S = os.path.expandvars(r"%USERPROFILE%\AppData\LocalLow\Triassic Games\Sea Power\usersettings.ini")
HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# Places that only name a unit (to leave it out, or because a mod must be there), never show it.
SKIP = {"unitImages", "dependencies", "availability", "recon", "field", "values", "bandRcs", "turnarounds", "aircraftFields", "unitNames", "unitRenames"}
KINDS = {"vessels": "ship", "aircraft": "aircraft", "land_units": "land", "submarines": "ship"}


STANDINS = {"thaad_tel"}  # no model of its own: only in the missile war


def folders():
    out = [os.path.join(HERE, "mod")]
    for line in open(S, encoding="utf-8", errors="replace"):
        m = re.match(r"\s*Mod\d+Directory=([^,]+),True,", line)
        if m:
            for root in (W, os.path.join(G, "StreamingAssets")):
                p = os.path.join(root, m.group(1).strip())
                if os.path.isdir(p):
                    out.append(p); break
    return out


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    args = [a for a in sys.argv[1:] if a not in ("-v", "-p")]
    path = args[0] if args else os.path.join(HERE, "mod", "dynamic_campaigns", "pacific_2027", "campaign.json")
    c = json.load(open(path, encoding="utf-8-sig"))
    raw = open(os.path.join(G, "globalgamemanagers"), "rb").read()
    pics = {m.decode().lower(): "game" for m in re.findall(rb"ui/profiles/([\w .\-+()]+)", raw)}
    mods, units = folders(), {}
    for f in mods + [os.path.join(G, "StreamingAssets", "original")]:
        for d, _, files in os.walk(f):
            low = d.lower().replace("\\", "/")
            if low.endswith("/ui/profiles"):
                for n in files:
                    if n.lower().endswith(".png"): pics.setdefault(n[:-4].lower(), os.path.basename(f))
            for k, kind in KINDS.items():
                if "/" + k in low[len(f):] :
                    for n in files:
                        if n.lower().endswith(".ini"): units.setdefault(n[:-4].lower(), kind)
    src = open(os.path.join(HERE, "src", "Map", "UnitPictures.cs"), encoding="utf-8").read()
    prefixes = re.findall(r'"(\w+_)"', src[src.index("Prefixes ="):src.index("};")])
    mapping = {k.lower(): v.lower().replace("profile:", "") for k, v in c.get("unitImages", {}).items()}
    used = {}

    def walk(o, at):
        if isinstance(o, dict):
            for k, v in o.items():
                if k in SKIP: continue
                name(k, at); walk(v, at + "." + k if at.count(".") < 2 else at)
        elif isinstance(o, list):
            for v in o: walk(v, at)
        elif isinstance(o, str): name(o, at)

    def name(s, at):
        u = re.sub(r"\s+x\d+$", "", s.split(" named ")[0].strip()).lower().replace("/", "_")
        if u in units or u in STANDINS: used.setdefault(u, at)

    walk(c, "")

    def candidates(u):
        yield u
        if u in mapping: yield mapping[u]
        p = u.split("_")
        for n in range(len(p) - 1, 1, -1): yield "_".join(p[:n])
        if len(p) > 1:
            for n in range(len(p) - 1, 0, -1):
                for x in prefixes: yield x + "_".join(p[1:1 + n])

    if "-p" in sys.argv: print("\n".join(sorted(f"{k} [{v}]" for k, v in pics.items()))); return 0
    print(f"{len(pics)} pictures ({sum(v == 'game' for v in pics.values())} in the game); {len(used)} units in the campaign")
    lost = 0
    for u in sorted(used, key=lambda u: (units.get(u, "land"), u)):
        hit = next((x for x in candidates(u) if x in pics), None)
        if hit is None:
            lost += 1; print(f"NO PICTURE  {units.get(u, "land"):8} {u}   ({used[u].strip('.')}; mapped to {mapping.get(u)})")
        elif "-v" in sys.argv and hit != u: print(f"borrowed    {units.get(u, "land"):8} {u} -> {hit}")
    print(f"Pictures: {lost} unit(s) without one." if lost else "Pictures: every unit has one.")
    return 1 if lost else 0


sys.exit(main())
