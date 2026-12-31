"""Convert the Pacific 2027 fork campaign to the current Dynamic Campaign Mod format.

Usage:
  python -I convert_campaign.py <fork campaign.json> <core dynamic_campaigns dir> <out dynamic_campaigns dir>

Writes <out>/pacific_2027/campaign.json and hull_names.json, plus the shared Pacific files the core needs
(sea regions; the sector map baked for the same bounds). Sections the core does not know are kept as they
are: the core ignores unknown keys, and the add-on reads them for the 2027 systems.
"""
import copy
import json
import os
import shutil
import sys

CAMPAIGN_ID = "local.pacific_2027"
FOLDER = "pacific_2027"
# The core campaign with the same bounds; its map files and shared Pacific data are reused.
TWIN = "east_asia_1985"

# Unit-name prefix -> game nation, used when the campaign's catalogue does not name the unit.
PREFIX_NATION = [
    (("usn_", "usmc_", "usaf_", "usa_", "uscg_", "dts_"), "US"),
    (("jmsdf_", "jasdf_", "jgsdf_", "jp_", "js_"), "Japan"),
    (("roc_", "rocn_"), "RoC"),
    (("pn_", "phl_"), "Philippines"),
    (("ran_", "raaf_", "aus_"), "Australia"),
    (("ko_", "rokn_", "kr_"), "South_Korea"),
    (("plan_", "pla_", "plaaf_", "planaf_", "cn_"), "China"),
    (("rfn_", "wp_", "su_", "ru_"), "Soviet"),
    (("kpn_", "nk_"), "North_Korea"),
]


def load(path):
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f)


def save(path, data):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write("\n")


def base_unit(unit):
    return unit.split(" named ")[0].strip()


def nation_of(unit, catalogue_nations):
    u = base_unit(unit)
    if u in catalogue_nations:
        return catalogue_nations[u]
    for prefixes, nation in PREFIX_NATION:
        if u.startswith(prefixes):
            return nation
    return None


def convert_hull_names(fork_hulls, catalogue_nations, year, notes):
    """Fork: {unit: {side: [names]}}  ->  core HullNamesDefinition {year, classes: {unit: {nation, names}}}."""
    classes = {}
    for unit, by_side in (fork_hulls or {}).items():
        names = [n for side_names in by_side.values() for n in side_names]
        nation = nation_of(unit, catalogue_nations)
        if nation is None:
            notes.append(f"hull names for {unit}: nation unknown, left out")
            continue
        classes[unit] = {"nation": nation, "names": names}
    return {"year": year, "classes": classes, "extras": {}}


# Sections the unit substitutes leave alone: the fork's own dependency/availability records, and strikes (abstract
# pools whose weapons are stand-ins the add-on defines). Label sections drop a replaced key rather than renaming it.
UNIT_SKIP = ("dependencies", "availability", "strikes", "id", "name", "description")
UNIT_LABELS = ("unitNames", "unitRenames", "unitImages", "recon", "hullNames")
_DROP = object()


def substitute_unit(text, subs):
    """'<unit>[@Nation][ xN][ named ...]' -> same with the unit replaced; _DROP if mapped to null; text if untouched."""
    head, sep, rest = text.partition(" ")
    unit, at, nation = head.partition("@")
    key = unit.lower()
    if key not in subs:
        return text
    if subs[key] is None:
        return _DROP
    return subs[key] + at + nation + sep + rest


def merge_value(old, new):
    """A renamed key landing on an existing one: lists and dicts merge, anything else keeps the existing value."""
    if isinstance(old, list) and isinstance(new, list):
        return old + [x for x in new if x not in old]
    if isinstance(old, dict) and isinstance(new, dict):
        merged = dict(old)
        for k, v in new.items():
            merged[k] = merge_value(merged[k], v) if k in merged else v
        return merged
    return old


def substitute_all(node, subs, label=False):
    """Walks a section, replacing unit keys in strings, list items and dict keys."""
    if isinstance(node, list):
        result = []
        for item in node:
            item = substitute_all(item, subs, label)
            if item is _DROP:
                continue
            result.append(item)
        return result
    if isinstance(node, dict):
        result = {}
        for k, v in node.items():
            new_key = substitute_unit(k, subs)
            if new_key is _DROP or (label and new_key != k):
                continue
            v = substitute_all(v, subs, label)
            if v is _DROP:
                continue
            result[new_key] = merge_value(result[new_key], v) if new_key in result else v
        return result
    if isinstance(node, str):
        return substitute_unit(node, subs)
    return node


def prefix_nation(unit):
    for prefixes, nation in PREFIX_NATION:
        if unit.lower().startswith(prefixes):
            return nation
    return None


def apply_units(out, units, notes):
    """tools/data/units_2027.json: installed replacements for units no installed mod provides, then modern additions."""
    subs = {k.lower(): v for k, v in units["substitutes"].items()}
    bases = {b["id"]: b for b in out.get("bases", [])}

    wings = out.get("airWings") or {}
    dropped_wings = [k for k in wings if base_unit(k).lower() in {u.lower() for u in units.get("airWingsDrop", [])}]
    for k in dropped_wings:
        del wings[k]

    # Forces first: a replacement from another nation's mod keeps the force under the nation of its base.
    forces, emptied, renationed = [], [], 0
    for f in out["forces"]:
        kept = []
        for u in f.get("units", []):
            new = substitute_unit(u, subs)
            if new is _DROP:
                continue
            if new != u and not f.get("nation"):
                was, now = prefix_nation(u), prefix_nation(new)
                home = (bases.get(f.get("base")) or {}).get("nation")
                if was and was == home and now != was:
                    f["nation"] = was
                    renationed += 1
            kept.append(new)
        if not kept:
            emptied.append(f["name"])
            continue
        f["units"] = kept
        forces.append(f)
    out["forces"] = forces

    for key in list(out):
        if key in UNIT_SKIP or key == "forces":
            continue
        out[key] = substitute_all(out[key], subs, label=key in UNIT_LABELS)
    out["forces"] = substitute_all(out["forces"], subs)

    # Catalogue: one entry per unit, side and nation after the renames.
    seen, catalogue = set(), []
    for e in out.get("catalogue", []):
        if "unit" not in e:
            continue
        k = (e["unit"], e.get("side"), e.get("nation"))
        if k not in seen:
            seen.add(k)
            catalogue.append(e)
    # Group templates: a slot whose classes all went is dropped, and a template with no slots left.
    templates = []
    for t in out.get("groupTemplates", []):
        t["slots"] = [s for s in t.get("slots", []) if s.get("classes")]
        if t["slots"]:
            templates.append(t)
    out["groupTemplates"] = templates

    for k, wing in (units.get("airWingsAdd") or {}).items():
        out.setdefault("airWings", {}).setdefault(k, {}).update(wing)
    for e in units.get("catalogueAdd", []):
        if (e["unit"], e["side"], e["nation"]) not in seen:
            seen.add((e["unit"], e["side"], e["nation"]))
            catalogue.append(copy.deepcopy(e))
    out["catalogue"] = catalogue
    out["forces"].extend(copy.deepcopy(units.get("forcesAdd", [])))

    notes.append(f"units: {sum(v is not None for v in subs.values())} substituted, {sum(v is None for v in subs.values())} dropped "
                 f"(data/units_2027.json); {len(emptied)} forces left empty and dropped ({', '.join(emptied) or 'none'}); "
                 f"{renationed} forces kept their base's nation; {len(dropped_wings)} air wings dropped; added "
                 f"{len(units.get('forcesAdd', []))} forces, {len(units.get('catalogueAdd', []))} catalogue entries, "
                 f"{len(units.get('airWingsAdd', {}))} air wings")


def apply_catalogue(out, cat):
    """tools/data/catalogue_2027.json: entries replace the fork's entry for the same (unit, side, nation), the fork's
    other entries stay; value floors raise campaign "values" (DCM prices a ship at its value, and its empty hull at
    value + loadout cost - standard weapons, never below 1)."""
    entries = [copy.deepcopy(e) for e in cat["entries"]]
    keys = {(e["unit"], e["side"], e["nation"]) for e in entries}
    kept = [e for e in out.get("catalogue", []) if (e.get("unit"), e.get("side"), e.get("nation")) not in keys]
    seen, merged = set(), []
    for e in kept + entries:
        k = (e.get("unit"), e.get("side"), e.get("nation"))
        if k not in seen:
            seen.add(k)
            merged.append(e)
    out["catalogue"] = merged
    values = out.setdefault("values", {})
    raised = 0
    for unit, floor in cat.get("values", {}).get("floors", {}).items():
        if values.get(unit, 0) < floor:
            values[unit] = floor
            raised += 1
    return len(kept), len(entries), raised


def apply_realism(out, real, notes):
    """Open-source-consensus corrections to the strike data (tools/data/realism_2027.json)."""
    s = out.get("strikes") or {}
    pools = {x.get("id"): x for x in s.get("pools", [])}
    for pid, change in real.get("pools", {}).items():
        if pid in pools: pools[pid].update(change)
        else: notes.append(f"realism: no pool {pid}")
    ints = s.get("interceptors", {})
    for key, change in real.get("interceptors", {}).items():
        if key in ints: ints[key].update(change)
        else: notes.append(f"realism: no interceptor {key}")
    for key, change in real.get("interceptorStocks", {}).items():
        nation, _, ammo = key.rpartition(":")
        hit = [x for x in s.get("interceptorStocks", []) if x.get("ammo") == ammo and (x.get("nation") == nation if nation else x.get("perDay", 0) > 0)]
        for x in hit: x.update(change)
        if not hit: notes.append(f"realism: no interceptor stock {key}")
    s.update(real.get("strikes", {}))
    for key, table in real.get("ground", {}).items():
        out.setdefault("ground", {})[key] = table
    for nation, unit in real.get("airlifts", {}).items():
        out.setdefault("convoys", {}).setdefault("airlifts", {})[nation] = unit
    out.setdefault("airliftPayloads", {}).update(real.get("airliftPayloads", {}))
    for unit, pic in real.get("unitImages", {}).items():
        out.setdefault("unitImages", {}).setdefault(unit, pic)
    for unit, wing in real.get("airWings", {}).items():
        out.setdefault("airWings", {})[unit] = wing


def convert(fork_path, core_dir, out_dir):
    fork = load(fork_path)
    twin = load(os.path.join(core_dir, TWIN, "campaign.json"))
    notes = []
    out = copy.deepcopy(fork)

    out["id"] = CAMPAIGN_ID
    # Distinct from the fork's own "Pacific 2027" while both mods are switched on.
    out["name"] = "Pacific 2027 (DCM 1.0 add-on)"
    if fork.get("bounds") != twin.get("bounds"):
        raise SystemExit("Bounds differ from the twin campaign: the sector map cannot be reused; bake it in the Campaign Editor.")

    # Shared Pacific data from the twin campaign (same theatre and bounds).
    for key in ("seaRegions", "mapNames", "weather", "straits"):
        if key in twin and key not in out:
            out[key] = copy.deepcopy(twin[key])
            notes.append(f"{key}: taken from {TWIN}")

    # 2027 data the fork never had (the core's command tree needs fleets), authored in tools/data.
    data_dir = os.path.join(os.path.dirname(os.path.abspath(__file__)), "data")
    out["fleets"] = load(os.path.join(data_dir, "fleets_2027.json"))["fleets"]
    notes.append(f"fleets: {len(out['fleets'])} from data/fleets_2027.json")
    out["groupTemplates"] = load(os.path.join(data_dir, "groups_2027.json"))["groupTemplates"]
    notes.append(f"groupTemplates: {len(out['groupTemplates'])} from data/groups_2027.json")
    war = load(os.path.join(data_dir, "war_2027.json"))
    for key in ("stars", "seed", "warWill", "enemyLandings", "enemyDistractions"):
        out[key] = war[key]
    notes.append("warWill, landings, distractions, stars, seed: from data/war_2027.json")
    out["p2027BatteryKit"] = load(os.path.join(data_dir, "battery_kits_2027.json"))["p2027BatteryKit"]
    # Units no installed mod provides get installed replacements (or go), and modern installed units are added.
    # Runs after the data files above so group templates and battery kits are renamed too.
    apply_units(out, load(os.path.join(data_dir, "units_2027.json")), notes)
    # Catalogue entries for units no mod provides: the core refuses to start a campaign that can build them.
    # Their batteries stay in p2027BatteryForces (the add-on models them without a game unit).
    not_buildable = {"thaad_tel"}
    dropped = [e["unit"] for e in out.get("catalogue", []) if e.get("unit") in not_buildable]
    out["catalogue"] = [e for e in out.get("catalogue", []) if e.get("unit") not in not_buildable]
    if dropped:
        notes.append(f"catalogue: dropped {', '.join(dropped)} (no mod provides the unit; its batteries are modelled by the add-on)")
    # The 2027 shipyard (tools/data/catalogue_2027.json) and the point values it needs. After the unit substitutes:
    # its unit keys are already the installed ones.
    apply_catalogue(out, load(os.path.join(data_dir, "catalogue_2027.json")))
    apply_realism(out, load(os.path.join(data_dir, "realism_2027.json")), notes)
    out.setdefault("forces", []).extend(load(os.path.join(data_dir, "forces_extra_2027.json"))["forces"])
    # Picture substitutes for units no enabled mod gives a ui/profiles picture (written by tools/find_pictures.py,
    # which checks each picture exists in an enabled mod or the base game, so its choice wins over the fork's).
    pictures = os.path.join(data_dir, "pictures_2027.json")
    if os.path.exists(pictures):
        out.setdefault("unitImages", {}).update(load(pictures)["unitImages"])
    # Same coasts, same cities.
    out["keyCities"] = copy.deepcopy(twin.get("keyCities", []))

    # The land war (fronts, order of battle, rail, division templates), authored in tools/data/landwar_2027.json.
    # Merged after the unit substitutes so division and corps names are never mistaken for unit keys.
    land = load(os.path.join(data_dir, "landwar_2027.json"))
    for key in ("landNations", "landGridOrigin", "landWar", "divisionTemplates"):
        out[key] = copy.deepcopy(land[key])
    drop = set(land.get("keyCitiesDrop", []))
    out["keyCities"] = [c for c in out["keyCities"] if c.get("name") not in drop] + copy.deepcopy(land.get("keyCitiesAdd", []))
    lw = out["landWar"]
    notes.append(f"land war: {len(out['landNations'])} countries, {len(lw['corps'])} corps, {len(lw['divisions'])} divisions, "
                 f"{len(lw['regions'])} regions, {len(out['divisionTemplates'])} division templates from data/landwar_2027.json; "
                 f"key cities dropped: {', '.join(sorted(drop)) or 'none'}")

    # Base corrections (who holds what at the start), and the landings they make possible.
    fixes = load(os.path.join(data_dir, "bases_2027.json"))
    for b in out["bases"]:
        b.update(fixes["overrides"].get(b["id"], {}))
    out["enemyDistractions"] = out.get("enemyDistractions", []) + fixes.get("enemyDistractions", [])
    notes.append(f"bases: corrected {', '.join(sorted(fixes['overrides']))} from data/bases_2027.json")

    # Missile and SAM batteries are a 2027 force type the core does not have. They are kept for the add-on
    # (Phase 2 brings them back as batteries); in base battles the core uses ground.airDefence per nation meanwhile.
    batteries = [f for f in out["forces"] if f.get("type") == "Battery"]
    out["forces"] = [f for f in out["forces"] if f.get("type") != "Battery"]
    out["p2027BatteryForces"] = batteries
    notes.append(f"forces: {len(batteries)} battery forces moved to p2027BatteryForces")

    # hullNames moves to hull_names.json in the core's format (its type differs between the two).
    catalogue_nations = {e["unit"]: e["nation"] for e in fork.get("catalogue", []) if e.get("unit") and e.get("nation")}
    hulls = convert_hull_names(out.pop("hullNames", None), catalogue_nations, int(fork["start"][:4]), notes)

    dest = os.path.join(out_dir, FOLDER)
    save(os.path.join(dest, "campaign.json"), out)
    save(os.path.join(dest, "hull_names.json"), hulls)

    # Sector map: valid as-is because its inputs (bounds, straits, sectors) now equal the twin's.
    shutil.copy2(os.path.join(core_dir, TWIN, "sectors.bin"), os.path.join(dest, "sectors.bin"))
    # Sea regions are resolved beside the campaign folders.
    regions = out.get("seaRegions")
    if regions:
        shutil.copy2(os.path.join(core_dir, regions), os.path.join(out_dir, regions))

    print(f"Wrote {dest}")
    for n in notes:
        print("  note:", n)


if __name__ == "__main__":
    if len(sys.argv) != 4:
        raise SystemExit(__doc__)
    convert(*sys.argv[1:])
