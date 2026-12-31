"""Draws the side-view picture (ui/profiles/<unit>.png) of mod units that ship none, from the unit's own 3D model.

Usage: python -I render_profiles.py <out dir> <unit ini>[=<picture name>][,jgsdf] ...   (needs numpy and Pillow)
",jgsdf" paints the green parts in the Japanese army's green and brown and darkens tracks and tyres: for models that come without paint.
Model axes as the game's: +Z = nose (drawn to the right), +Y = up. Only .obj models can be read.
"""
import os, re, sys
import numpy as np
from PIL import Image

W, H, SS = 1024, 340, 3


def ini(path):
    out, sec = {}, None
    for line in open(path, encoding="utf-8-sig", errors="replace"):
        s = line.split("//")[0].strip()
        m = re.match(r"\[(.+?)\]", s)
        if m: sec = out.setdefault(m.group(1).lower(), {})
        elif "=" in s and sec is not None and s[0] not in "#;":
            k, v = s.split("=", 1); sec[k.strip().lower()] = v.strip()
    return out


def find(root, rel):
    """The file inside the mod, whatever its capitals."""
    p = root
    for part in filter(None, rel.replace("\\", "/").split("/")):
        hit = next((n for n in os.listdir(p) if n.lower() == part.lower()), None) if os.path.isdir(p) else None
        if hit is None: return None
        p = os.path.join(p, hit)
    return p


def obj(path, cache={}):
    if path in cache: return cache[path]
    v, vt, vn, groups, cur = [], [], [], {}, None
    for line in open(path, errors="replace"):
        t = line.split()
        if not t: continue
        if t[0] == "v": v.append([float(x) for x in t[1:4]])
        elif t[0] == "vt": vt.append([float(x) for x in t[1:3]])
        elif t[0] == "vn": vn.append([float(x) for x in t[1:4]])
        elif t[0] in "og" and len(t) > 1: cur = groups.setdefault(" ".join(t[1:]).lower(), [])
        elif t[0] == "f":
            if cur is None: cur = groups.setdefault("", [])
            c = [(int(a[0]), int(a[1]) if len(a) > 1 and a[1] else 0, int(a[2]) if len(a) > 2 and a[2] else 0) for a in (x.split("/") for x in t[1:])]
            c = [(a - 1 if a > 0 else len(v) + a, b - 1 if b > 0 else (len(vt) + b if b < 0 else -1), n - 1 if n > 0 else (len(vn) + n if n < 0 else -1)) for a, b, n in c]
            cur += [(c[0], c[i], c[i + 1]) for i in range(1, len(c) - 1)]
    cache[path] = np.array(v), np.array(vt or [[0, 0]]), np.array(vn or [[0, 0, 0]]), groups
    return cache[path]


def euler(deg):
    x, y, z = np.radians(deg)
    rx = np.array([[1, 0, 0], [0, np.cos(x), -np.sin(x)], [0, np.sin(x), np.cos(x)]])
    ry = np.array([[np.cos(y), 0, np.sin(y)], [0, 1, 0], [-np.sin(y), 0, np.cos(y)]])
    rz = np.array([[np.cos(z), -np.sin(z), 0], [np.sin(z), np.cos(z), 0], [0, 0, 1]])
    return ry @ rx @ rz


def nums(s): return [float(x) for x in (re.findall(r"-?\d*\.?\d+", s or "") + ["0"] * 3)[:3]]


def pick(groups, name):
    name = (name or "").lower().replace(".obj", "")
    return groups.get(name) or next((g for k, g in groups.items() if k.split("_mesh")[0] == name or k.startswith(name + "_")), None) or (next(iter(groups.values())) if len(groups) == 1 else None)


def texture(root, folder, material):
    f = material and (find(root, folder + "/" + material) or find(root, material))
    if not f: return None
    t = ini(f).get("textures", {}).get("_maintex")
    p = t and (find(root, t) or find(root, folder + "/" + t) or find(root, t + ".png"))
    return np.asarray(Image.open(p).convert("RGB"), float) / 255 if p else None


def blur(a, s):
    """Gaussian blur, by three box blurs along each axis."""
    r = max(1, int(round(s)))
    for ax in (0, 1):
        for _ in range(3):
            c = np.cumsum(np.pad(a, [(r + 1, r) if i == ax else (0, 0) for i in range(a.ndim)], mode="edge"), axis=ax)
            hi, lo = np.take(c, range(2 * r + 1, c.shape[ax]), axis=ax), np.take(c, range(0, c.shape[ax] - 2 * r - 1), axis=ax)
            a = (hi - lo) / (2 * r + 1)
    return a


def noise(shape, size, seed):
    n = blur(np.random.default_rng(seed).normal(size=shape), size); return (n - n.mean()) / n.std()


def wheels(v, low, tall):
    """For a model without paint: which triangles belong to a wheel, a loose part as high as it is long that stands on the ground."""
    up = {}
    def top(a):
        while up.setdefault(a, a) != a: up[a] = up[up[a]]; a = up[a]
        return a
    key = [[tuple(p) for p in tri] for tri in np.round(v, 5)]
    for a, b, c in key: up[top(a)] = top(b); up[top(b)] = top(c)
    part = {}
    for i, tri in enumerate(key): part.setdefault(top(tri[0]), []).append(i)
    out = np.zeros(len(v), bool)
    for ids in part.values():
        p = v[ids].reshape(-1, 3); h, l = np.ptp(p[:, 1]), np.ptp(p[:, 2])
        if h > .12 * tall and abs(h - l) < .12 * h and p[:, 1].min() < low + .08 * tall: out[ids] = True
    return out


def render(path, out, camo=False):
    root = path
    while os.path.basename(root).lower() not in ("land_units", "aircraft", "vessels"): root = os.path.dirname(root)
    root = os.path.dirname(root)
    d = ini(path); m = d["models"]
    folder = m.get("resourcesfolder", "")
    file = m.get("resourcesroot", "")
    parts = [(m.get("resourcesmesh"), file, m.get("resourcesmaterial"), np.eye(3), np.zeros(3))]
    for k, v in d.get("submodels", {}).items():
        s = d.get(v.lower())
        if not s or k.startswith("number"): continue
        r, p = euler(nums(s.get("rotation"))), np.array(nums(s.get("position")))
        up = d.get((s.get("parent") or "").lower())
        while up:
            q = euler(nums(up.get("rotation"))); p = q @ p + np.array(nums(up.get("position"))); r = q @ r
            up = d.get((up.get("parent") or "").lower())
        parts.append((s.get("mesh") or v, s.get("model") or file, s.get("material") or m.get("resourcesmaterial"), r, p))
    tris = []
    for mesh, f, mat, r, p in parts:
        fp = find(root, folder + "/" + f) if f.lower().endswith(".obj") else None
        if not fp: print("   no .obj for", mesh, f); continue
        v, vt, vn, groups = obj(fp)
        g = pick(groups, mesh)
        if not g: print("   no mesh", mesh, "in", list(groups)[:12]); continue
        idx = np.array(g)
        tris.append(((v[idx[:, :, 0]] @ r.T) + p, vt[idx[:, :, 1]], texture(root, folder, mat), (vn[idx[:, :, 2]] @ r.T) * (idx[:, :, 2] >= 0)[..., None]))
    allv = np.concatenate([t[0].reshape(-1, 3) for t in tris])
    lo, hi = allv.min(0), allv.max(0)
    # The top of the body, not of a whip antenna: the height below which 99.5% of the side view's area lies.
    v = np.concatenate([t[0] for t in tris]); e1, e2 = v[:, 1] - v[:, 0], v[:, 2] - v[:, 0]
    size, top = np.abs(e1[:, 2] * e2[:, 1] - e1[:, 1] * e2[:, 2]), v[:, :, 1].max(1)
    order = np.argsort(top); share = np.cumsum(size[order]) / size.sum()
    hi[1] = min(hi[1], lo[1] + 1.12 * (top[order][min(len(order) - 1, np.searchsorted(share, .995))] - lo[1]))
    k = min((W - 12) * SS / (hi[2] - lo[2]), (H - 8) * SS / (hi[1] - lo[1]))
    alb, nor, zb = np.zeros((H * SS, W * SS, 3)), np.zeros((H * SS, W * SS, 3)), np.full((H * SS, W * SS), -1e9)
    ox, oy = (W * SS - k * (hi[2] - lo[2])) / 2, (H * SS + k * (hi[1] - lo[1])) / 2
    plain = [.40, .42, .31] if "land_units" in path else [.35, .36, .38]  # its paint is inside the game: olive or grey
    light = np.array([0.55, 0.75, 0.25]); light /= np.linalg.norm(light)
    for v, uv, tex, vn in tris:
        n = np.cross(v[:, 1] - v[:, 0], v[:, 2] - v[:, 0]); ln = np.linalg.norm(n, axis=1); ln[ln == 0] = 1; n /= ln[:, None]
        n[n[:, 0] < 0] *= -1  # seen from its right side
        rubber = wheels(v, lo[1], hi[1] - lo[1]) if tex is None and "land_units" in path else np.zeros(len(v), bool)
        size = np.linalg.norm(vn, axis=2); smooth = np.where((size > .1).all(1)[:, None, None], vn / np.maximum(size, 1e-6)[..., None], n[:, None])
        smooth = np.where((np.einsum("ijk,ik->i", smooth, n) < 0)[:, None, None], -smooth, smooth)
        sx, sy = ox + k * (v[:, :, 2] - lo[2]), oy - k * (v[:, :, 1] - lo[1])
        for i in range(len(v)):
            x, y = sx[i], sy[i]
            x0, x1, y0, y1 = int(max(0, x.min())), int(min(W * SS - 1, x.max())) + 1, int(max(0, y.min())), int(min(H * SS - 1, y.max())) + 1
            area = (x[1] - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (y[1] - y[0])
            if abs(area) < 1e-9 or x1 <= x0 or y1 <= y0: continue
            gx, gy = np.meshgrid(np.arange(x0, x1) + .5, np.arange(y0, y1) + .5)
            b = ((x[2] - x[1]) * (gy - y[1]) - (y[2] - y[1]) * (gx - x[1])) / area
            c = ((x[0] - x[2]) * (gy - y[2]) - (y[0] - y[2]) * (gx - x[2])) / area
            e = 1 - b - c
            z = b * v[i, 0, 0] + c * v[i, 1, 0] + e * v[i, 2, 0]
            hit = (b >= -1e-6) & (c >= -1e-6) & (e >= -1e-6) & (z > zb[y0:y1, x0:x1])
            if not hit.any(): continue
            if tex is not None:
                u = b * uv[i, 0, 0] + c * uv[i, 1, 0] + e * uv[i, 2, 0]; w = b * uv[i, 0, 1] + c * uv[i, 1, 1] + e * uv[i, 2, 1]
                col = tex[((1 - w[hit]) % 1 * (tex.shape[0] - 1)).astype(int), (u[hit] % 1 * (tex.shape[1] - 1)).astype(int)]
            else: col = np.tile([.14, .14, .13] if rubber[i] else plain, (int(hit.sum()), 1))
            zb[y0:y1, x0:x1][hit] = z[hit]
            alb[y0:y1, x0:x1][hit] = col
            nor[y0:y1, x0:x1][hit] = b[hit][:, None] * smooth[i, 0] + c[hit][:, None] * smooth[i, 1] + e[hit][:, None] * smooth[i, 2]
    on = zb > -1e8; nor /= np.maximum(np.linalg.norm(nor, axis=2), 1e-6)[..., None]
    if camo:
        spread = alb.max(2) - alb.min(2); green = on & (alb[..., 1] > np.maximum(alb[..., 0], alb[..., 2]) + .004) & (spread < .1); lamp = (spread > .2) | (alb.min(2) > .7)
        yy = (np.arange(H * SS) - oy)[:, None] / -k; high = yy / (hi[1] - lo[1])
        wave = noise(on.shape, 22 * SS, 11) + .3 * noise(on.shape, 6 * SS, 5)
        brown = np.clip((wave - .15) * 14, 0, 1)[..., None]
        paint = np.array([.255, .29, .215]) * (1 - brown) + np.array([.33, .275, .215]) * brown
        steel = np.where((high < .52)[..., None], np.array([.13, .125, .12]), np.array([.21, .22, .21])) * np.ones_like(alb)
        alb = np.where(green[..., None], paint, np.where(lamp[..., None], alb * .8, steel))
        dust = np.clip(.42 - high, 0, 1)[..., None] * .55 * np.clip(.7 + .3 * noise(on.shape, 5 * SS, 3), 0, 1.3)[..., None]  # road dust below
        alb = alb * (1 - dust) + np.array([.42, .37, .29]) * dust
        alb *= 1 + .05 * noise(on.shape, 2 * SS, 7)[..., None]
    # Light from above ahead, sky from above, and shadow in every place that lies deeper than what is around it.
    sun = np.clip(nor @ light, 0, 1); sky = .5 + .5 * nor[..., 1]
    far = lo[0]; depth = np.where(on, zb, far); deep = np.zeros(on.shape)
    for s, w in ((2, .9), (6, .8), (16, .6)): deep += w * np.clip((blur(depth, s * SS) - depth) * k / (s * SS * 2.2), 0, 1)
    ao = np.exp(-1.25 * deep)
    lit = (.46 + .40 * sky) * ao + .46 * sun * (.35 + .65 * ao)
    shine = np.clip(nor @ ((light + [1, 0, 0]) / np.linalg.norm(light + [1, 0, 0])), 0, 1) ** 28 * .10 * ao
    gy_, gx_ = np.gradient(depth * k); edge = np.clip((np.hypot(gx_, gy_) - 2.5) / 8, 0, 1); edge = np.maximum(edge, np.clip((np.abs(np.gradient(nor[..., 1])[0]) + np.abs(np.gradient(nor[..., 2])[1])) * 1.2 - .12, 0, .5))
    rgb = np.clip(alb * lit[..., None] * 1.55 * (1 - .38 * edge[..., None]) + shine[..., None], 0, 1)
    img = np.dstack([rgb, on.astype(float)])
    small = img.reshape(H, SS, W, SS, 4)
    a = small[..., 3].mean((1, 3)); rgb = (small[..., :3] * small[..., 3:]).sum((1, 3)) / np.maximum(small[..., 3].sum((1, 3)), 1)[..., None]
    grey = rgb.mean(2)[a > .5].mean()
    least = .27 if camo else .36
    if grey < least: rgb = np.clip(rgb * min(3, least / max(grey, .02)), 0, 1)  # dark camouflage on a dark panel
    Image.fromarray((np.dstack([rgb, a]) * 255).round().astype("uint8"), "RGBA").save(out, optimize=True)
    print("  ", os.path.basename(out), sum(len(t[0]) for t in tris), "triangles")


for arg in sys.argv[2:]:
    arg, _, how = arg.partition(","); src, _, name = arg.partition("=")
    print(os.path.basename(src))
    render(src, os.path.join(sys.argv[1], (name or os.path.splitext(os.path.basename(src))[0]) + ".png"), how == "jgsdf")
