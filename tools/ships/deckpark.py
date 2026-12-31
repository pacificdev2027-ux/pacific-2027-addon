"""The detailed aircraft the Euromod Wasp keeps on her deck, rearranged for another ship, and their pictures."""
import os, re, glob
import numpy as np
from PIL import Image
WS = "D:/SteamLibrary/steamapps/workshop/content/1286220/"
UNSEEN = ("INDOOR", "FAN", "inner_bombay_left", "inner_bombay_right", "nozzel_first", "nozzel_middel", "interior")


def arrange(s, subs, places):
    """s: the ship's sections, subs: her parts in order, places: (aircraft of the Wasp's file, x, z, yaw) in metres; every other parked aircraft goes"""
    main = lambda n: s.get(n, {}).get("Parent", "") in ("Deckpark_F35", "Deckpark_Heli"); mains = [n for n in subs if main(n)]
    family = {m: [n for n in subs if belongs(s, n, m)] for m in mains}; old = {m: {n: dict(s[n]) for n in family[m]} for m in mains}; out = [n for n in subs if not any(n in f for f in family.values())]
    for f in family.values():
        for n in f: s.pop(n, None)
    for i, (m, x, z, yaw) in enumerate(places, 1):
        name = {n: "Park%d_%s" % (i, n) for n in old[m]}
        for n, kv in old[m].items():
            if n.split("_", 2)[-1] in UNSEEN: continue
            kv = dict(kv); kv["Parent"] = name.get(kv["Parent"], kv["Parent"])
            if n == m:
                y = kv["Position"].split(",")[1]; r = kv["Rotation"].split(","); kv["Position"] = "%.5g,%s,%.5g" % (x / 70, y, z / 70); kv["Rotation"] = "%s,%g,%s" % (r[0], yaw, r[2])
            s[name[n]] = kv; out.append(name[n])
    return list(dict.fromkeys(out))


def belongs(s, n, m):
    while n in s:
        if n == m: return True
        n = s[n].get("Parent")
    return False


def rot(e):
    x, y, z = np.radians(e); cx, sx, cy, sy, cz, sz = np.cos(x), np.sin(x), np.cos(y), np.sin(y), np.cos(z), np.sin(z)
    return np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]) @ np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]]) @ np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
_v = lambda t: np.array([float(q or 0) for q in (t or "0,0,0").split(",")])
def frame(s, n):
    kv = s.get(n, {}); R, p = rot(_v(kv.get("Rotation"))), _v(kv.get("Position"))
    if kv.get("Parent") in s: Q, q = frame(s, kv["Parent"]); return Q @ R, q + Q @ p
    return R, p


def groups(s, subs):
    """what render.render draws: every parked part whose model and picture lie in a mod's folder"""
    from compare import load
    roots = [WS + "3737267013/", WS + "3390330875/"] + glob.glob(WS + "*/"); find = lambda p: next((r + p for r in roots if os.path.isfile(r + p)), None); objs, texs, G = {}, {}, []
    def tex(f, m):
        if "glass" in m.lower(): return (40, 50, 58)
        if "rotor_disc" in m.lower(): return None
        p = find(f.rstrip("/") + "/" + m) if m.endswith(".ini") else None; q = p and re.search(r"_MainTex=(\S+)", open(p).read()); q = q and find(q[1])
        if not q: return (92, 95, 97)
        if q not in texs: im = Image.open(q).convert("RGB"); im.thumbnail((1024, 1024)); texs[q] = np.asarray(im)
        return texs[q]
    for n in subs:
        kv = s.get(n, {})
        if not n.startswith("Park") or "Mesh" not in kv or "disc" in kv["Mesh"].lower(): continue
        o = find(kv["ResourcesMeshFolder"].rstrip("/") + "/" + kv["RootMesh"]); t = tex(kv.get("ResourcesMaterialFolder", ""), kv.get("Material", ""))
        if not o or t is None: continue
        if o not in objs: objs[o] = load(o)
        V, VT, VN, O = objs[o]
        if kv["Mesh"] not in O: continue
        T = O[kv["Mesh"]].copy(); used, inv = np.unique(T[:, :, 0], return_inverse=True); T[:, :, 0] = inv.reshape(T[:, :, 0].shape); un, inn = np.unique(T[:, :, 2], return_inverse=True); T[:, :, 2] = inn.reshape(T[:, :, 2].shape); R, p = frame(s, n)
        G.append(((V[used] @ R.T + p) * 70, VT, VN[un] @ R.T, T, t, 1.0))
    return G
