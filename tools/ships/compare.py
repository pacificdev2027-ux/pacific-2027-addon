"""Our ships beside the Euromod Burke and Constellation, same light and angle: python compare.py <out.jpg>"""
import sys, re, os, numpy as np
from multiprocessing import Pool
from PIL import Image, ImageDraw
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "c17"))
import render
def load(path):
    """render.load_obj, but forgiving: faces without picture coordinates or normals get the first one"""
    V, VT, VN, O, cur = [], [], [], {}, []
    for l in open(path, errors="ignore"):
        p = l.split()
        if not p: continue
        if p[0] == "v": V.append([float(x) for x in p[1:4]])
        elif p[0] == "vt": VT.append([float(x) for x in p[1:3]])
        elif p[0] == "vn": VN.append([float(x) for x in p[1:4]])
        elif p[0] == "o": cur = O.setdefault(p[1], [])
        elif p[0] == "f":
            f = [[int(k) - 1 if k else 0 for k in (q.split("/") + ["", ""])[:3]] for q in p[1:]]
            for k in range(1, len(f) - 1): cur.append((f[0], f[k], f[k + 1]))
    return np.array(V), np.array(VT), np.array(VN), {k: np.array(v) for k, v in O.items() if v}
EU = "D:/SteamLibrary/steamapps/workshop/content/1286220/3390330875/"; MOD = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "mod") + "/"
def one(a):
    unit, yaw, pitch, w, loadout = (*a, "")[:5]; root = MOD if os.path.exists(MOD + "vessels/%s.ini" % unit) else EU
    from shipkit import Ini
    s = Ini(EU + "vessels/%s.ini" % unit).s if os.path.exists(EU + "vessels/%s.ini" % unit) else {}
    if root == MOD:
        for n, kv in Ini(MOD + "vessels/%s.ini" % unit).s.items(): s.setdefault(n, {}).update(kv)
    M = s["Models"]; find = lambda p: next((r + p for r in (MOD, EU) if os.path.exists(r + p)), None); objs, texs, G = {}, {}, []
    hide = set(s.get("WeaponSystems", {}).get("Default_SubModelsToHide", "").split(","))
    def tex(folder, mat):
        p = find(folder.rstrip("/") + "/" + mat)
        if not p or not mat.endswith(".ini"): return None
        m = re.search(r"_MainTex=(\S+)", open(p).read()); q = m and find(m[1])
        if q and q not in texs:
            try: texs[q] = np.asarray(Image.open(q).convert("RGB"))
            except OSError: texs[q] = np.full((8, 8, 3), 125, np.uint8)      # another picture format under a .png name
        return texs.get(q)
    def add(kv, name):
        o = find(kv.get("ResourcesMeshFolder", M["ResourcesFolder"]).rstrip("/") + "/" + kv.get("RootMesh", M["ResourcesRoot"])); t = tex(kv.get("ResourcesMaterialFolder", M.get("ResourcesMaterialFolder", "")), kv.get("Material", M.get("ResourcesMaterial", "")))
        if not o or t is None or "rail" in name.lower() or "net" in name.lower(): return
        if o not in objs: objs[o] = load(o)
        V, VT, VN, O = objs[o]
        if name in O and "Parent" not in kv: G.append((V * 70 + np.array([float(x) for x in kv.get("Position", "0,0,0").split(",")]) * 70, VT, VN, O[name], t, 1.0))
    add(dict(Material=M["ResourcesMaterial"]), M["ResourcesMesh"])
    for n in s.get("Submodels", {}).values():
        if n in s and n not in hide and "Mesh" in s[n]: add(s[n], s[n]["Mesh"])
    if any(n.startswith("Park") for n in s): import deckpark; G += deckpark.groups(s, list(s))
    if loadout == "laser":
        for n, p in (("helios_mount", (0, 16.08, -16.45)), ("helios_base", (0, 15.89, -16.45)), ("helios_turret", (0, 17.78, -16.45))): kv = dict(s[n], Position=",".join(str(c / 70) for c in p)); kv.pop("Parent", None); add(kv, kv["Mesh"])
    im = render.render(G, yaw, pitch, w, ss=2, exposure=1.2, background=(70, 96, 120, 255)).convert("RGB"); ImageDraw.Draw(im).text((8, 8), unit, fill="white"); return im
if __name__ == "__main__":
    u = ("usn_ddg_burke_f3_125", "usn_ffg_constellation", "usn_lcs_freedom_suw_late", "usn_lcs_independence", "usn_ffx")
    with Pool(5) as p: r = p.map(one, [(k, 60, 14, 1200) for k in u])
    s = Image.new("RGB", (1200, sum(i.height for i in r))); y = 0
    for i in r: s.paste(i, (0, y)); y += i.height
    s.save(sys.argv[1], quality=90); print(s.size)
