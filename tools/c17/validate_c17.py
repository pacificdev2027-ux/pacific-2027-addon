"""Offline checks for the C-17A mod files (stdlib only; `python -I validate_c17.py [base_c141_ini] [a400m_ini]`).

* OBJ: counts, index ranges, faces vs normals, object list
* unit ini: every Mesh/Model/animation target exists, materials and textures resolve inside mod/
* assembled bounding box (submodels placed with Position/Rotation) vs 53.0 x 51.75 x 16.8 m
* key lists diffed against the base-game C-141B ini and the A400M mod ini
"""
import math
import os
import struct
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
MOD = os.path.normpath(os.path.join(HERE, "..", "..", "mod"))
UNIT = os.path.join(MOD, "aircraft", "usaf_c-17a.ini")
SQN = os.path.join(MOD, "aircraft", "usaf_c-17a_squadrons.ini")
ANIM = os.path.join(MOD, "animations", "animations_usaf_c-17a.ini")
LANG = os.path.join(MOD, "language_en", "aircraft_names.ini")
C141 = sys.argv[1] if len(sys.argv) > 1 else r"D:\SteamLibrary\steamapps\common\Sea Power\Sea Power_Data\StreamingAssets\original\aircraft\usaf_c-141b.ini"
A400 = sys.argv[2] if len(sys.argv) > 2 else r"D:\SteamLibrary\steamapps\workshop\content\1286220\3758943352\aircraft\fr_a400m_tankers.ini"
M_PER_UNIT = 70.0

errors, warnings = [], []
def err(m): errors.append(m)
def warn(m): warnings.append(m)


def read_ini(path):
    """-> ordered list of (section, key, value); keeps duplicates; strips // comments and inline text"""
    out, sec = [], None
    with open(path, encoding="utf-8-sig", errors="replace") as fh:
        for line in fh:
            s = line.strip()
            if not s or s.startswith("#") or s.startswith(";"):
                continue
            if s.startswith("["):
                sec = s[1:s.index("]")] if "]" in s else s[1:]
                continue
            if "=" in s:
                k, v = s.split("=", 1)
                v = v.split("//")[0].strip()
                out.append((sec, k.strip(), v))
    return out


def sections(entries):
    d = {}
    for sec, k, v in entries:
        d.setdefault(sec, {})[k] = v
    return d


def parse_obj(path):
    objs, order, cur = {}, [], None
    V, VT, VN = [], [], []
    faces = []
    with open(path) as fh:
        for ln, line in enumerate(fh, 1):
            t = line.split()
            if not t or t[0].startswith("#"):
                continue
            if t[0] == "v": V.append(tuple(map(float, t[1:4])))
            elif t[0] == "vt": VT.append(tuple(map(float, t[1:3])))
            elif t[0] == "vn": VN.append(tuple(map(float, t[1:4])))
            elif t[0] in ("o", "g"):
                cur = " ".join(t[1:])
                if cur in objs:
                    err("OBJ: duplicate object name %s" % cur)
                objs[cur] = {"v": set(), "f": 0}; order.append(cur)
            elif t[0] == "f":
                idx = []
                for c in t[1:]:
                    p = c.split("/")
                    idx.append(tuple(int(x) if x else 0 for x in p))
                faces.append((cur, idx, ln))
                if cur is None:
                    err("OBJ: face before any object (line %d)" % ln)
                else:
                    objs[cur]["f"] += 1
    agree = disagree = 0
    for cur, idx, ln in faces:
        if len(idx) < 3:
            err("OBJ line %d: face with <3 vertices" % ln)
        for tri in idx:
            vi, ti, ni = (tri + (0, 0))[:3]
            if not (1 <= vi <= len(V)): err("OBJ line %d: v index %d out of range" % (ln, vi))
            if not (1 <= ti <= len(VT)): err("OBJ line %d: vt index %d out of range" % (ln, ti))
            if not (1 <= ni <= len(VN)): err("OBJ line %d: vn index %d out of range" % (ln, ni))
            if cur: objs[cur]["v"].add(vi - 1)
        a, b, c = (V[idx[k][0] - 1] for k in range(3))
        u = [b[i] - a[i] for i in range(3)]; w = [c[i] - a[i] for i in range(3)]
        g = (u[1] * w[2] - u[2] * w[1], u[2] * w[0] - u[0] * w[2], u[0] * w[1] - u[1] * w[0])
        n = [sum(VN[idx[k][2] - 1][i] for k in range(len(idx))) for i in range(3)]
        d = sum(g[i] * n[i] for i in range(3))
        if d > 0: agree += 1
        elif d < 0: disagree += 1
    for n_ in VN:
        l = math.sqrt(sum(x * x for x in n_))
        if abs(l - 1) > 0.01:
            err("OBJ: non-unit normal %r" % (n_,)); break
    for t in VT:
        if not (0 <= t[0] <= 1 and 0 <= t[1] <= 1):
            err("OBJ: vt outside 0..1 %r" % (t,)); break
    return V, VT, VN, faces, objs, order, agree, disagree


def rot(p, e):
    """Unity Euler (degrees) Z, X, Y order"""
    x, y, z = p
    a = math.radians(e[2]); x, y = x * math.cos(a) - y * math.sin(a), x * math.sin(a) + y * math.cos(a)
    a = math.radians(e[0]); y, z = y * math.cos(a) - z * math.sin(a), y * math.sin(a) + z * math.cos(a)
    a = math.radians(e[1]); x, z = x * math.cos(a) + z * math.sin(a), -x * math.sin(a) + z * math.cos(a)
    return (x, y, z)


def vec(s, default=(0.0, 0.0, 0.0)):
    if not s:
        return default
    return tuple(float(x) for x in s.split(","))


def check_png(path):
    d = open(path, "rb").read()
    if d[:8] != b"\x89PNG\r\n\x1a\n":
        err("PNG signature bad: %s" % path); return None
    pos, idat, hdr = 8, b"", None
    while pos < len(d):
        l, = struct.unpack(">I", d[pos:pos + 4]); t = d[pos + 4:pos + 8]; c = d[pos + 8:pos + 8 + l]
        crc, = struct.unpack(">I", d[pos + 8 + l:pos + 12 + l])
        if zlib.crc32(t + c) & 0xFFFFFFFF != crc:
            err("PNG CRC error in %s chunk %s" % (path, t))
        if t == b"IHDR": hdr = struct.unpack(">IIBBBBB", c)
        if t == b"IDAT": idat += c
        pos += 12 + l
    w, h, bd, ct = hdr[:4]
    ch = {2: 3, 6: 4}[ct]
    raw = zlib.decompress(idat)
    if len(raw) != h * (1 + w * ch):
        err("PNG data size mismatch %s" % path)
    return w, h, ch


def main():
    unit = read_ini(UNIT); us = sections(unit)
    models = us["Models"]
    obj_path = os.path.join(MOD, *models["ResourcesFolder"].strip("/").split("/"), models["ResourcesRoot"])
    V, VT, VN, faces, objs, order, agree, disagree = parse_obj(obj_path)
    print("OBJ %s" % os.path.relpath(obj_path, MOD))
    print("  v %d  vt %d  vn %d  f %d  objects %d" % (len(V), len(VT), len(VN), len(faces), len(objs)))
    print("  winding: %d faces CCW w.r.t. their normals, %d opposite" % (agree, disagree))
    if disagree > len(faces) * 0.01:
        err("OBJ: more than 1%% of faces wound against their normals")
    for o in order:
        vs = objs[o]["v"]
        mn = [min(V[i][k] for i in vs) for k in range(3)]; mx = [max(V[i][k] for i in vs) for k in range(3)]
        print("  o %-18s faces %5d  bbox x %.4f..%.4f y %.4f..%.4f z %.4f..%.4f" % (
            o, objs[o]["f"], mn[0], mx[0], mn[1], mx[1], mn[2], mx[2]))

    # --- names referenced by the unit ini
    def need(name, what):
        if name not in objs:
            err("%s '%s' is not an object in the OBJ" % (what, name))
    need(models["ResourcesMesh"], "[Models] ResourcesMesh")
    nd = int(models.get("NumberOfDamageModels", "0"))
    for i in range(1, nd + 1):
        need(models["DamageModel%d" % i], "DamageModel%d" % i)
    subs = us["Submodels"]
    n_sub = int(subs.get("NumberOfSubModels", "0"))
    sub_names = [subs["SubModel%d" % i] for i in range(1, n_sub + 1)]
    if len([k for k in subs if k.startswith("SubModel")]) != n_sub:
        err("NumberOfSubModels does not match the SubModelN entries")
    for s in sub_names:
        if s not in us:
            err("submodel section [%s] missing" % s); continue
        need(us[s]["Mesh"], "[%s] Mesh" % s)
        mat = us[s].get("Material", "")
        if "ResourcesMaterialFolder" not in us[s]:
            mp = os.path.join(MOD, *models["ResourcesFolder"].strip("/").split("/"), mat)
            if not os.path.isfile(mp):
                err("[%s] material file %s not found" % (s, mat))
    fc = us["FlightControls"]
    for k, v in fc.items():
        if k.endswith("_Model") and v not in sub_names:
            err("FlightControls %s=%s is not a submodel" % (k, v))
    # animation targets
    an = sections(read_ini(ANIM))
    if us["Animations"]["AnimationFile_1"] != os.path.splitext(os.path.basename(ANIM))[0]:
        err("AnimationFile_1 does not name %s" % os.path.basename(ANIM))
    anims = [v for k, v in an["Animations"].items() if k.startswith("Animation") and k != "NumberOfAnimations"]
    for a in anims:
        sec = an.get(a)
        if not sec: err("animation [%s] missing" % a); continue
        n = int(sec["NumberOfSequencesToPlay"])
        for i in range(1, n + 1):
            sq, mdl = sec["Sequence%d" % i], sec["Sequence%d_Model" % i]
            if mdl not in sub_names: err("animation %s targets %s which is not a submodel" % (a, mdl))
            if sq not in an: err("animation %s: sequence [%s] missing" % (a, sq))
            else:
                st = an[sq]; ns = int(st["NumberOfSteps"])
                for j in range(1, ns + 1):
                    if "Time%d" % j not in st: err("sequence %s step %d has no Time" % (sq, j))
    print("  ini names: ResourcesMesh, %d damage model(s), %d submodels, flight controls, %d animations checked" % (nd, n_sub, len(anims)))

    # --- materials / textures
    matfiles = {models["ResourcesMaterial"]} | {us[s]["Material"] for s in sub_names if "ResourcesMaterialFolder" not in us[s]}
    for m in sorted(matfiles):
        mp = os.path.join(MOD, *models["ResourcesFolder"].strip("/").split("/"), m)
        ms = sections(read_ini(mp))
        for k, v in ms.get("Textures", {}).items():
            tp = os.path.join(MOD, *v.split("/"))
            if not os.path.isfile(tp): err("material %s: %s -> %s missing" % (m, k, v))
            else:
                w, h, ch = check_png(tp)
                print("  %s %s -> %s (%dx%d, %d ch)" % (m, k, v, w, h, ch))
    sq = sections(read_ini(SQN))
    for name, sec in sq.items():
        if "LiveryTexture" in sec:
            tp = os.path.join(MOD, *sec["ResourcesLiveryFolder"].strip("/").split("/"), sec["LiveryTexture"])
            if not os.path.isfile(tp): err("[%s] livery %s missing" % (name, tp))
    n_sq = int(sq["General"]["NumberOfSquadrons"])
    for i in range(1, n_sq + 1):
        if "Squadron%d" % i not in sq: err("squadron %d missing" % i)
    prof = os.path.join(MOD, "ui", "profiles", "usaf_c-17a.png")
    if os.path.isfile(prof):
        w, h, ch = check_png(prof); print("  ui/profiles/usaf_c-17a.png %dx%d, %d ch" % (w, h, ch))
    else:
        err("profile picture missing")
    lang = sections(read_ini(LANG))
    blk = lang.get("usaf_c-17a")
    if not blk: err("language block [usaf_c-17a] missing")
    else:
        for i in range(1, n_sq + 1):
            if "Squadron%d" % i not in blk: err("language: Squadron%d name missing" % i)
    with open(LANG, encoding="utf-8") as fh:
        if not fh.readline().startswith("#!extend language_en/aircraft_names.ini"):
            err("language file is not a #!extend of language_en/aircraft_names.ini")

    # --- assembled bounding box in metres
    mn = [1e9] * 3; mx = [-1e9] * 3
    placed = {models["ResourcesMesh"]: ((0, 0, 0), (0, 0, 0))}
    for s in sub_names:
        placed[us[s]["Mesh"]] = (vec(us[s].get("Position")), vec(us[s].get("Rotation")))
    for o, (pos, e) in placed.items():
        for i in objs[o]["v"]:
            p = rot(V[i], e); p = (p[0] + pos[0], p[1] + pos[1], p[2] + pos[2])
            for k in range(3):
                mn[k] = min(mn[k], p[k]); mx[k] = max(mx[k], p[k])
    dims = [(mx[k] - mn[k]) * M_PER_UNIT for k in range(3)]
    print("assembled model (submodels placed by the ini), metres at 1 unit = %g m:" % M_PER_UNIT)
    print("  span %.2f (target 51.75)  height %.2f (target 16.8 incl. wheels)  length %.2f (target 53.0)" % tuple(dims))
    print("  units: x %.4f..%.4f  y %.4f..%.4f  z %.4f..%.4f" % (mn[0], mx[0], mn[1], mx[1], mn[2], mx[2]))
    gp = vec(us["General"]["GroundPivot"])
    print("  GroundPivot y %.4f vs lowest wheel point %.4f" % (gp[1], mn[1]))
    for got, want, nm in ((dims[0], 51.75, "span"), (dims[1], 16.8, "height"), (dims[2], 53.0, "length")):
        if abs(got - want) > 0.25:
            err("assembled %s %.2f m differs from %.2f m" % (nm, got, want))
    if float(us["Performance"]["WingSpan"]) != 51.75:
        err("WingSpan key is not 51.75")

    # --- key diff vs references
    def keyset(entries, generic=True):
        ks = set()
        for sec, k, v in entries:
            if sec in ("Models", "Submodels") or sec is None:
                continue
            ks.add((sec, k))
        return ks
    own_secs = set(us)
    for ref_path, label in ((C141, "C-141B (base game)"), (A400, "A400M (workshop mod)")):
        if not os.path.isfile(ref_path):
            warn("reference %s not found: %s" % (label, ref_path)); continue
        ref = read_ini(ref_path); rs = sections(ref)
        common = [s for s in rs if s in us]
        missing = sorted("[%s] %s" % (s, k) for s in common for k in rs[s] if k not in us[s])
        extra = sorted("[%s] %s" % (s, k) for s in common for k in us[s] if k not in rs[s])
        only_ref_secs = sorted(s for s in rs if s not in us)
        print("\nkey diff vs %s" % label)
        print("  sections only in reference (%d): %s" % (len(only_ref_secs), ", ".join(only_ref_secs)))
        print("  keys in reference but not in C-17A (%d):" % len(missing))
        for m in missing: print("    - " + m)
        print("  keys in C-17A but not in reference (%d):" % len(extra))
        for m in extra: print("    + " + m)

    print("\nwarnings:" if warnings else "\nwarnings: none")
    for w in warnings: print("  " + w)
    print("errors:" if errors else "errors: none")
    for e in errors: print("  " + e)
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
