"""Unit pictures the campaign lacks, and the best substitute for each.

Usage:
  python -I find_pictures.py <game StreamingAssets\\original> <workshop dir> <campaign.json> <usersettings.ini> [out.json]

The core shows "ui/profiles/<unit>.png", which the game looks up in the enabled mods' folders (base-game units have
theirs inside the asset bundles, so they are fine). This lists every unit the campaign uses (forces, catalogue,
airWings, groupTemplates) that no enabled mod gives a picture, picks the closest picture that does exist (same
airframe / hull family first, then the same kind of ship or aircraft), and writes
{"unitImages": {"<unit>": "profile:<picture key>"}} to out.json (default: data/pictures_2027.json beside this script).
convert_campaign.py merges that into campaign.json "unitImages", which the add-on's UnitPictures patch reads.
"""
import json
import os
import re
import sys
from collections import defaultdict

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from unit_inventory import scan, mod_name  # noqa: E402

NATION_PREFIXES = {
    "usn", "usaf", "usa", "usmc", "uscg", "us", "dts", "jmsdf", "jasdf", "jgsdf", "jp", "js", "roc", "rocn", "tw", "pn", "phl",
    "ran", "raaf", "aus", "adf", "ko", "rok", "rokn", "kr", "plan", "pla", "plaaf", "planaf", "cn", "rfn", "wp", "su", "ru",
    "kpn", "nk", "fr", "ger", "rn", "raf", "it", "mm", "am", "fork", "exp", "civ",
}
# Hull types that look alike in a profile picture.
HULL_GROUPS = [
    ({"cv", "cvn", "cvl", "cva", "cvh"}, "carrier"),
    ({"lhd", "lha", "lph", "lpd", "lst", "lsd", "lka", "ddh"}, "amphib"),
    ({"ssn", "ssgn", "ssbn"}, "nuclear sub"),
    ({"ss", "ssk", "ssg", "ssi"}, "sub"),
    ({"cg", "cgn", "ddg", "dd", "cgh"}, "destroyer"),
    ({"ffg", "ff", "ffh", "ffl", "fs", "fsg", "de", "corvette", "frigate", "pf"}, "frigate"),
    ({"pt", "ptg", "pkg", "pg", "pgg", "pb", "pc", "pcc", "phm"}, "patrol"),
    ({"ao", "aoe", "ae", "aor", "oa", "vt", "ms"}, "auxiliary"),
]
# Picture families for airframes: keyed on the letters+number of the type designator (F-15K -> f15).
AIR_FAMILY_ALIASES = {"fa18": "f18", "ea18": "f18", "kf16": "f16", "kf21": "kf21", "f50": "fa50", "t50": "fa50",
                      "kc30": "a330", "p8a": "p8", "mq9a": "mq9"}
# Where name matching cannot tell: hand-picked lookalikes (still checked to exist).
OVERRIDES = {
    "rok_f15k": ["usaf_f-15e_se", "usaf_f-15c"],
    "aus_a330_mrtt": ["fr_a330_mrtt", "usaf_kc-10"],
    "tw_m2k-5ei": ["tw_m2k-5di", "fr_m2k-5f"],
    "rok_f-50_ph": ["rok_fa50"],
    "fork_ss_kilo_636m": ["wp_ss_improved_kilo", "wp_ss_kilo"],
    "fork_rkr_nakhimov": ["wp_rkr_admiral_nakhimov_refit", "wp_rkr_kirov"],
    "ger_ssk_type_212a_batch1": ["ger_ssk_type_212a_batch1_upgraded"],
    "rok_kf16": ["usaf_f-16cm-bl52d", "usaf_f-16c"],           # KF-16 is a Block 52
    "rok_kf21": ["usaf_f-22_s6", "usaf_f-22", "raaf_f-35a"],    # twin-engine stealth-shaped fighter
    "rok_p-3c": ["usn_p-3c"],
    "usaf_b-2_spirit": ["b-2_spirit"],                          # the B-2 mod names its picture without the prefix
    "fr_mq-9a": ["usaf_mq-9a"],
    "usn_cvn_ford": ["usn_cvn_gerald_r_ford", "usn_cvn_nimitz_2025"],
}


def norm(key):
    """rok_f-15k -> 'f15k': nation prefix, hyphens and underscores dropped."""
    parts = key.lower().split("_")
    if len(parts) > 1 and parts[0] in NATION_PREFIXES:
        parts = parts[1:]
    return re.sub(r"[-_ ]", "", "_".join(parts))


def air_family(key, display=""):
    for text in (display, key.split("_", 1)[-1] if "_" in key else key):
        m = re.search(r"\b([A-Za-z]{1,3})[- ]?(\d{1,4})", text or "")
        if m:
            f = (m.group(1) + m.group(2)).lower()
            return AIR_FAMILY_ALIASES.get(f, f)
    return None


def hull_group(key, vtype=""):
    tokens = [t for t in key.lower().replace("-", "_").split("_") if t]
    if tokens and tokens[0] in NATION_PREFIXES:
        tokens = tokens[1:]
    cand = [vtype.split(",")[0].strip().lower()] if vtype else []
    cand += tokens[:2]
    for c in cand:
        for group, name in HULL_GROUPS:
            if c in group:
                return name
    return None


def common_prefix(a, b):
    n = 0
    for x, y in zip(a, b):
        if x != y:
            break
        n += 1
    return n


def enabled_mods(settings):
    enabled = {}
    for line in open(settings, encoding="utf-8", errors="replace"):
        m = re.match(r"\s*Mod\d+Directory=([^,]+),(True|False),", line)
        if m:
            enabled[m.group(1).strip()] = m.group(2) == "True"
    return enabled


def names_in(folder, out_names, out_types):
    for dirpath, _, files in os.walk(folder):
        for f in files:
            if f.lower() not in ("vessel_names.ini", "aircraft_names.ini"):
                continue
            cur = None
            for line in open(os.path.join(dirpath, f), encoding="utf-8-sig", errors="replace"):
                m = re.match(r"\s*\[(.+?)\]", line)
                if m:
                    cur = m.group(1).strip().lower()
                elif cur and line.startswith("Default="):
                    out_names.setdefault(cur, line[8:].strip())
                elif cur and line.startswith("Type="):
                    out_types.setdefault(cur, line[5:].strip())


def campaign_units(c):
    """Units the core shows a picture for: forces, catalogue, air wings, group templates."""
    used = set()

    def add(u):
        if isinstance(u, str) and u and ":" not in u:
            used.add(re.sub(r"\s+x\d+$", "", u.split(" named ")[0].strip()).lower())

    for f in c.get("forces", []):
        for u in f.get("units", []):
            add(u)
        if isinstance(f.get("airborne"), dict):
            add(f["airborne"].get("unit"))
    for e in c.get("catalogue", []):
        if not e.get("ground"):
            add(e.get("unit"))
    for carrier, wing in (c.get("airWings") or {}).items():
        add(carrier)
        for a in wing:
            add(a)
    for t in c.get("groupTemplates", []):
        for s in t.get("slots", []):
            for k in s.get("classes", {}):
                add(k)
    return used


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    if len(sys.argv) not in (5, 6):
        raise SystemExit(__doc__)
    original, workshop, campaign, settings = sys.argv[1:5]
    out_path = sys.argv[5] if len(sys.argv) == 6 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "data", "pictures_2027.json")
    enabled = enabled_mods(settings)

    # Enabled mod folders: Workshop items, and local mods beside the game's "original" folder.
    folders = {}
    for mod, on in enabled.items():
        if not on:
            continue
        for root in (workshop, os.path.dirname(original)):
            p = os.path.join(root, mod)
            if os.path.isdir(p):
                folders[mod] = p
                break

    inv = defaultdict(list)
    scan(original, "base", inv)
    for mod, folder in folders.items():
        scan(folder, mod, inv)
    kind = {u: {k for k, _ in v} for u, v in inv.items()}
    base_units = {u for u, v in inv.items() if any(s == "base" for _, s in v)}

    pictures = {}  # lower-case key -> mod
    for mod, folder in folders.items():
        prof = None
        for name in os.listdir(folder):
            if name.lower() == "ui" and os.path.isdir(os.path.join(folder, name)):
                for sub in os.listdir(os.path.join(folder, name)):
                    if sub.lower() == "profiles":
                        prof = os.path.join(folder, name, sub)
        if prof:
            for f in os.listdir(prof):
                if f.lower().endswith(".png"):
                    pictures.setdefault(f[:-4].lower(), mod)

    names, types = {}, {}
    names_in(original, names, types)
    for folder in folders.values():
        names_in(folder, names, types)

    c = json.load(open(campaign, encoding="utf-8-sig"))
    used = campaign_units(c)
    lacking = sorted(u for u in used if u not in base_units and u not in pictures)

    # Substitute pool: any enabled mod picture, and every base-game ship or aircraft (pictures in the bundles).
    pool = {}
    for k in pictures:
        pool[k] = "mod " + names.get(k, k)
    for k in base_units:
        if kind.get(k, set()) & {"vessel", "aircraft"}:
            pool.setdefault(k, "base")

    def kind_of(k):
        ks = kind.get(k, set())
        return "aircraft" if "aircraft" in ks else "vessel" if "vessel" in ks else None

    def best(u):
        for o in OVERRIDES.get(u, []):
            if o in pool:
                return o, "override"
        k = kind_of(u)
        nu = norm(u)
        scored = []
        if k == "aircraft":
            fam = air_family(u, names.get(u, ""))
            for p in pool:
                if p == u or kind_of(p) != "aircraft":
                    continue
                pf = air_family(p, names.get(p, ""))
                if fam and pf == fam:
                    scored.append((100 + common_prefix(nu, norm(p)), p))
        else:
            hg = hull_group(u, types.get(u, ""))
            nation = u.split("_")[0]
            for p in pool:
                if p == u or kind_of(p) != "vessel":
                    continue
                cp = common_prefix(nu, norm(p))
                score = cp * 3
                if hg and hull_group(p, types.get(p, "")) == hg:
                    score += 50
                    if p.split("_")[0] == nation:
                        score += 20
                elif cp < 6:
                    continue
                scored.append((score, p))
        if not scored:
            return None, "none"
        scored.sort(key=lambda s: (-s[0], s[1]))
        return scored[0][1], f"score {scored[0][0]}"

    mapping, unmatched = {}, []
    print(f"Campaign units with a picture to show: {len(used)}; base game: {len(used & base_units)}; "
          f"with an enabled mod's ui/profiles picture: {len([u for u in used if u in pictures])}; lacking: {len(lacking)}")
    for u in lacking:
        sub, why = best(u)
        label = names.get(u, "?")
        if sub:
            mapping[u] = "profile:" + sub
            print(f"  {u:40s} {label[:34]:34s} -> {sub}  ({names.get(sub, '?')[:30]}; {pool[sub][:4]}; {why})")
        else:
            unmatched.append(u)
            print(f"  {u:40s} {label[:34]:34s} -> NO SUBSTITUTE")
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    with open(out_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"_about": "Written by tools/find_pictures.py: picture substitutes for units no enabled mod gives a "
                             "ui/profiles picture; merged into campaign.json unitImages by convert_campaign.py.",
                   "unitImages": dict(sorted(mapping.items()))}, f, ensure_ascii=False, indent=2)
        f.write("\n")
    print(f"\nWrote {len(mapping)} mappings to {out_path}" + (f"; no substitute for: {', '.join(unmatched)}" if unmatched else ""))


if __name__ == "__main__":
    main()
