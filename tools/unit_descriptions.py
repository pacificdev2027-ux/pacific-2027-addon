"""Units without a description: writes ours (tools/data/unit_descriptions.txt) for them, and names those that still have none.

Usage: python -I unit_descriptions.py          writes mod/language_en/unit_descriptions_*.ini
       python -I unit_descriptions.py check    only names the units of the enabled mods and the game without one (does not stop check.ps1)
"""
import collections, os, re, sys
HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
G = r"D:\SteamLibrary\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets"
W = r"D:\SteamLibrary\steamapps\workshop\content\1286220"
S = os.path.expandvars(r"%USERPROFILE%\AppData\LocalLow\Triassic Games\Sea Power\usersettings.ini")
FILES = {"vessels": "vessel_names", "aircraft": "aircraft_names", "land_units": "land_units_names", "biologic": "biologic_names"}
NOT_UNITS = {"test", "profile_", "shared_settings"}


def text(p):
    b = open(p, "rb").read()
    try: return b.decode("utf-8-sig")
    except UnicodeDecodeError: return b.decode("cp1252", "replace")


def ours():
    kind = None; said = {}; named = {}
    for n, line in enumerate(text(os.path.join(HERE, "tools", "data", "unit_descriptions.txt")).splitlines(), 1):
        line = line.strip()
        if not line or line.startswith("#"): continue
        if line.startswith("["): kind = line.strip("[]"); continue
        if line.startswith("@"):
            unit, *keys = [x.strip() for x in line[1:].split("|")]; named[(kind, unit)] = keys; continue
        ids, words = [x.strip() for x in line.split("|", 1)]
        for unit in ids.split(","):
            if (kind, unit.strip()) in said: sys.exit(f"line {n}: {unit.strip()} described twice")
            said[(kind, unit.strip())] = words
    return said, named


def write():
    said, named = ours()
    for kind, target in FILES.items():
        out = [f"#!extend language_en/{target}.ini", "", "# Pacific 2027 add-on. Written by tools/unit_descriptions.py from tools/data/unit_descriptions.txt: change it there, not here.", ""]
        for (k, unit), words in said.items():
            if k == kind: out += [f"[{unit}]", *named.get((k, unit), []), "DefaultDescription=" + words, ""]
        open(os.path.join(HERE, "mod", "language_en", f"unit_descriptions_{kind}.ini"), "w", encoding="utf-8", newline="\n").write("\n".join(out))
    print(len(said), "descriptions written")


def missing():
    roots = [os.path.join(G, "original")]
    for m in re.finditer(r"^\s*Mod\d+Directory=([^,\n]+),True", text(S), re.M):
        roots += [p for p in (os.path.join(r, m.group(1).strip()) for r in (W, G)) if os.path.isdir(p)][:1]
    roots.append(os.path.join(HERE, "mod"))
    units = set(); said = set()
    for r in roots:
        for d, _, fs in os.walk(r):
            low = d.lower(); b = os.path.basename(low)
            for f in fs:
                f = f.lower()
                if not f.endswith(".ini"): continue
                if b in FILES and not re.search(r"(_squadrons|_variants|_mat)\.ini$", f):
                    if not re.search(r"#!(extend|patch|prepend)", open(os.path.join(d, f), encoding="utf-8", errors="replace").read(400)): units.add((b, f[:-4]))
                elif "language_en" in low:
                    t = text(os.path.join(d, f))
                    if "DefaultDescription" not in t: continue
                    s = None
                    for line in t.splitlines():
                        m = re.match(r"\s*\[([^\]]+)\]", line)
                        if m: s = m[1].strip().lower()
                        elif s and re.match(r"\s*DefaultDescription\s*=\s*\S.{13,}", line): said.add(s)
    return sorted(u for u in units if u[1] not in said and u[1] not in NOT_UNITS)


if sys.argv[1:] != ["check"]: write()
left = missing()
print("Every unit has a description." if not left else f"Units without a description ({len(left)}; add them to tools/data/unit_descriptions.txt):\n  " + ", ".join(u[1] for u in left))
