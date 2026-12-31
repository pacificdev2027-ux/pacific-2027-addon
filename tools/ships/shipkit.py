"""Small modelling kit for our own ships: polygons in metres, one painted skin, the OBJ / material / picture files Sea Power reads.

Axes: x = starboard, y = up from the waterline, z = towards the bow, all in metres from amidships. 70 m = 1 game unit.
The skin is one picture: the port and starboard side, the view from above, the front and the back, each painted at K pixels a metre, plus flat zones
for small parts. A face looks its colour up by where it is and which way it looks, so anything painted lands at its real place.
"""
import math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "c17"))
import render
MOD = os.path.normpath(os.path.join(HERE, "..", "..", "mod"))
UNIT = 70.0
SIZE, SPAN = 4096, 132.0
K = SIZE / SPAN
TOP, BOT, HALFW = 23.0, -7.0, 17.0
SIDE_H, DECK_H = int((TOP - BOT) * K), int(2 * HALFW * K)
ROW = {"R": 0, "L": SIDE_H, "T": 2 * SIDE_H, "F": 2 * SIDE_H + DECK_H, "B": 2 * SIDE_H + DECK_H}
COL = {"R": 0, "L": 0, "T": 0, "F": 0, "B": DECK_H + 6}
ZONES = ("hull", "deck", "dark", "glass", "white", "radome", "metal", "red", "black", "under", "yellow", "door")
Z0 = (2 * (DECK_H + 6) + 20, ROW["F"] + 20)


def zone_box(name):
    i = ZONES.index(name); return Z0[0] + (i % 6) * 150, Z0[1] + (i // 6) * 150, Z0[0] + (i % 6) * 150 + 130, Z0[1] + (i // 6) * 150 + 130
def px(view, a, b):
    """R, L: (z, y); T: (z, x); F, B: (x, y) -> pixel"""
    if view in "RL": return (a + SPAN / 2) * K, ROW[view] + (TOP - b) * K
    if view == "T": return (a + SPAN / 2) * K, ROW["T"] + (HALFW - b) * K
    return COL[view] + (a + HALFW) * K, ROW[view] + (TOP - b) * K
def uv_of(view, p):
    if view in ZONES:
        x0, y0, x1, y1 = zone_box(view); x, y = (x0 + x1) / 2 , (y0 + y1) / 2
    elif view in "RL": x, y = px(view, p[2], p[1])
    elif view == "T": x, y = px(view, p[2], p[0])
    else: x, y = px(view, p[0], p[1])
    return x / SIZE, 1 - y / SIZE


class Mesh:
    off = (0, 0, 0)                                                         # added to every point given: for a group of parts drawn elsewhere
    def __init__(self): self.v, self.vt, self.vn, self.f = [], [], [], []
    def add(self, pts, out, view=None, normals=None, uvs=None):
        """one flat polygon facing `out` (a direction); view None = by the way it looks"""
        P = np.array(pts, float) + self.off; n = sum(np.cross(P[i] - P[0], P[i + 1] - P[0]) for i in range(1, len(P) - 1)); size = np.linalg.norm(n)
        if size < 1e-9: return
        n = n / size; idx = list(range(len(P)))
        if n @ np.array(out, float) < 0: n = -n; idx.reverse()
        if view is None:
            if n[1] > 0.72: view = "T"
            elif n[1] < -0.80: view = "under"
            elif abs(n[0]) >= abs(n[2]) * 0.75: view = "R" if n[0] > 0 else "L"
            else: view = "F" if n[2] > 0 else "B"
        base = len(self.v)
        for i in range(len(P)):
            self.v.append(tuple(P[i])); self.vt.append(uvs[i] if uvs else uv_of(view, tuple(P[i])))
            self.vn.append(tuple(normals[i]) if normals is not None else tuple(n))
        self.f.append([base + i for i in idx])
    def both(self, pts, out, view=None):
        self.add(pts, out, view); self.add([(-x, y, z) for x, y, z in pts], (-out[0], out[1], out[2]), {"R": "L"}.get(view, view))
    def strip(self, a, b, out, view=None, mirror=True):
        """a smooth band between two lines of points running along the ship"""
        a, b = np.array(a, float), np.array(b, float); N = []
        for i in range(len(a)):
            i0, i1 = max(0, i - 1), min(len(a) - 1, i + 1); n = np.cross((a[i1] - a[i0]) + (b[i1] - b[i0]), b[i] - a[i])
            if np.linalg.norm(n) < 1e-9: n = np.array(out, float)
            n = n / np.linalg.norm(n); N.append(n if n @ np.array(out, float) >= 0 else -n)
        for i in range(len(a) - 1):
            q = [a[i], a[i + 1], b[i + 1], b[i]]; nn = [N[i], N[i + 1], N[i + 1], N[i]]
            for s in ((1, -1) if mirror else (1,)):
                m = np.array([s, 1, 1]); v = view
                if v == "R" and s < 0: v = "L"
                self._quad([p * m for p in q], np.array(out, float) * m, v, [k * m for k in nn])
    def surface(self, rows, view="R"):
        """a smooth curved side through several lines of points, top to bottom, both sides of the ship; the light runs over it without edges"""
        P = np.array(rows, float); du = np.gradient(P, axis=1); dv = np.gradient(P, axis=0); N = np.cross(du, dv); L = np.linalg.norm(N, axis=2, keepdims=True); N = N / np.maximum(L, 1e-9); N[N[..., 0] < 0] *= -1
        for s in (1, -1):
            m = np.array([s, 1, 1]); v = "L" if view == "R" and s < 0 else view
            for r in range(len(P) - 1):
                for i in range(P.shape[1] - 1):
                    ix = ((r, i), (r, i + 1), (r + 1, i + 1), (r + 1, i)); self._quad([P[a] * m for a in ix], np.array((s, 0.05, 0.1)), v, [N[a] * m for a in ix])
    def _quad(self, q, out, view, nn):
        if np.linalg.norm(q[0] - q[3]) < 1e-6: q, nn = q[:3], nn[:3]
        elif np.linalg.norm(q[1] - q[2]) < 1e-6: q, nn = [q[0], q[1], q[3]], [nn[0], nn[1], nn[3]]
        elif np.linalg.norm(q[0] - q[1]) < 1e-6: q, nn = q[1:], nn[1:]
        self.add(q, out, view, nn)
    def block(self, low, high, y0, y1, view=None, roof=None, open_faces=(), y0s=None, y1s=None):
        """a deckhouse: half outlines (x, z) from the bow end of the centreline to its stern end, at the foot and at the roof; mirrored to port"""
        n = len(low); lo = [(x, y0s[i] if y0s else y0, z) for i, (x, z) in enumerate(low)]; hi = [(x, y1s[i] if y1s else y1, z) for i, (x, z) in enumerate(high)]
        for i in range(n - 1):
            if i in open_faces: continue
            dx, dz = low[i + 1][0] - low[i][0], low[i + 1][1] - low[i][1]; out = (-dz, 0.05, dx)
            if low[i][0] == 0 and low[i + 1][0] == 0: continue
            self.both([lo[i], lo[i + 1], hi[i + 1], hi[i]], out, view)
        self.both(hi, (0, 1, 0), roof or view)
    def cone(self, x, z, y0, y1, r0, r1, view, n=14, sx=1.0, cap=True):
        ring = lambda y, r: [(x + sx * r * math.sin(2 * math.pi * k / n), y, z + r * math.cos(2 * math.pi * k / n)) for k in range(n)]
        a, b = ring(y0, r0), ring(y1, r1)
        for k in range(n):
            j = (k + 1) % n; na, nb = [np.array([math.sin(2 * math.pi * t / n), (r0 - r1) / max(0.1, abs(y1 - y0)), math.cos(2 * math.pi * t / n)]) for t in (k, k + 1)]
            q = [np.array(p) for p in (a[k], a[j], b[j], b[k])]
            if r1 < 1e-6: self.add(q[:3], na + nb, view, [na, nb, na])
            elif r0 < 1e-6: self.add([q[0], q[2], q[3]], na + nb, view, [na, nb, na])
            else: self.add(q, na + nb, view, [na, nb, nb, na])
        if cap and r1 > 0.01: self.add(b, (0, 1, 0), view)
    def dome(self, x, z, y, r, view, tall=1.0, n=14, stand=0.0):
        """a ball on a short neck"""
        if stand: self.cone(x, z, y, y + stand, r * 0.55, r * 0.55, "hull", 8, cap=False)
        c = y + stand + r * 0.8; rows = [(-0.85 + 1.85 * k / 7) for k in range(8)]
        P = [[np.array([math.sqrt(max(0, 1 - h * h)) * math.sin(2 * math.pi * j / n), h, math.sqrt(max(0, 1 - h * h)) * math.cos(2 * math.pi * j / n)]) for j in range(n)] for h in rows]
        at = lambda p: np.array([x + p[0] * r, c + p[1] * r * tall, z + p[2] * r])
        for a, b in zip(P, P[1:]):
            for j in range(n):
                q = [a[j], a[(j + 1) % n], b[(j + 1) % n], b[j]]; self._quad([at(p) for p in q], sum(q), view, q)
    def bar(self, p, q, r, view="hull", n=6, r2=None):
        """a round strut between two points"""
        p, q = np.array(p, float), np.array(q, float); d = q - p; d /= np.linalg.norm(d); u = np.cross(d, (0, 1, 0) if abs(d[1]) < 0.9 else (1, 0, 0)); u /= np.linalg.norm(u); w = np.cross(d, u); r2 = r if r2 is None else r2
        for k in range(n):
            a, b = [math.cos(2 * math.pi * t / n) * u + math.sin(2 * math.pi * t / n) * w for t in (k, k + 1)]
            self.add([p + a * r, p + b * r, q + b * r2, q + a * r2], a + b, view, [a, b, b, a])
        self.add([q + (math.cos(2 * math.pi * t / n) * u + math.sin(2 * math.pi * t / n) * w) * r2 for t in range(n)], d, view)
    def box(self, c, h, view="hull", yaw=0.0):
        s, co = math.sin(yaw), math.cos(yaw); at = lambda a, b, e: (c[0] + a * h[0] * co + e * h[2] * s, c[1] + b * h[1], c[2] - a * h[0] * s + e * h[2] * co)
        for ax in range(3):
            for sg in (1, -1):
                k = [(ax + 1) % 3, (ax + 2) % 3]; q = []
                for u, w in ((1, 1), (1, -1), (-1, -1), (-1, 1)):
                    t = [0, 0, 0]; t[ax] = sg; t[k[0]] = u; t[k[1]] = w; q.append(at(*t))
                o = [0, 0, 0]; o[ax] = sg; self.add(q, np.array(at(*o)) - np.array(c), view)
    def fence(self, line, height, lean=(0, 1, 0)):
        """railing or safety net along a line: a see-through strip, seen from both sides"""
        run = 0.0
        for a, b in zip(line, line[1:]):
            a, b, up = np.array(a, float), np.array(b, float), np.array(lean, float) * height; d = np.linalg.norm(b - a); uv = [(run / 4.5, 0.02), ((run + d) / 4.5, 0.02), ((run + d) / 4.5, 0.98), (run / 4.5, 0.98)]
            n = np.cross(b - a, up)
            for o in (n, -n): self.add([a, b, b + up, a + up], o, "hull", uvs=uv)
            run += d
    def group(self, tex, alpha=1.0):
        tri = [[(f[0],) * 3, (f[k],) * 3, (f[k + 1],) * 3] for f in self.f for k in range(1, len(f) - 1)]
        return np.array(self.v), np.array(self.vt), np.array(self.vn), np.array(tri), tex, alpha
    def moved(self, by):
        m = Mesh(); m.v = [tuple(np.array(p) + by) for p in self.v]; m.vt, m.vn, m.f = self.vt, self.vn, self.f; return m


def through(pts, s):
    """a smooth line through (s, value) points, sorted by s, never overshooting"""
    n = len(pts); s = max(pts[0][0], min(pts[-1][0], s)); k = max(i for i in range(n - 1) if pts[i][0] <= s)
    d = [(pts[i + 1][1] - pts[i][1]) / (pts[i + 1][0] - pts[i][0]) for i in range(n - 1)]
    def slope(i):
        if i == 0: return d[0]
        if i == n - 1: return d[-1]
        return 0.0 if d[i - 1] * d[i] <= 0 else 2 * d[i - 1] * d[i] / (d[i - 1] + d[i])
    h = pts[k + 1][0] - pts[k][0]; t = (s - pts[k][0]) / h
    return (2*t**3 - 3*t**2 + 1) * pts[k][1] + (t**3 - 2*t**2 + t) * h * slope(k) + (3*t**2 - 2*t**3) * pts[k+1][1] + (t**3 - t**2) * h * slope(k + 1)


# ---------------------------------------------------------------- paint
class Skin:
    def __init__(self, colours, seed=5):
        self.c = colours; self.img = Image.new("RGB", (SIZE, SIZE), colours["hull"]); self.d = ImageDraw.Draw(self.img); self.rng = np.random.default_rng(seed)
        a, b = px("T", -SPAN / 2, HALFW), px("T", SPAN / 2, -HALFW); self.d.rectangle((*a, *b), fill=colours["deck"])
        for z in ZONES: x0, y0, x1, y1 = zone_box(z); self.d.rectangle((x0 - 8, y0 - 8, x1 + 8, y1 + 8), fill=colours[z])
    def plates(self, step=2.4, rows=1.3, line=-9):
        """weld seams and a slightly different tone for every plate, on the sides, the front and the back"""
        base = np.asarray(self.img, float).copy()
        for v, x0, w in (("R", 0, SIZE), ("L", 0, SIZE), ("F", COL["F"], DECK_H), ("B", COL["B"], DECK_H)):
            y0 = ROW[v]; sx, sy = int(step * K), int(rows * K)
            for i, y in enumerate(range(y0, y0 + SIDE_H, sy)):
                off = (i % 2) * sx // 2
                for x in range(x0 - off, x0 + w, sx):
                    a, b, e, f = max(x0, x), min(x0 + w, x + sx), y, min(y0 + SIDE_H, y + sy)
                    if b <= a: continue
                    base[e:f, a:b] += self.rng.normal(0, 0.9)
                    base[e:e + 1, a:b] += line; base[e:f, a:a + 1] += line
        self.img = Image.fromarray(np.clip(base, 0, 255).astype(np.uint8)); self.d = ImageDraw.Draw(self.img)
    def side(self, pts, fill=None, outline=None, width=2, views="RL"):
        for v in views: self.d.polygon([px(v, *p) for p in pts], fill=fill, outline=outline, width=width)
    def rect(self, a0, b0, a1, b1, fill=None, outline=None, width=2, views="RL"): self.side([(a0, b0), (a1, b0), (a1, b1), (a0, b1)], fill, outline, width, views)
    def line(self, pts, fill, width=2, views="RL"):
        for v in views: self.d.line([px(v, *p) for p in pts], fill=fill, width=width)
    def louvre(self, a, b, w, h, views="RL"):
        self.rect(a, b, a + w, b + h, (62, 64, 66), tuple(int(k * 0.75) for k in self.c["hull"]), 2, views)
        for k in range(1, max(2, int(h / 0.16))): self.line([(a + 0.05, b + k * 0.16), (a + w - 0.05, b + k * 0.16)], (92, 94, 96), 1, views)
    def door(self, a, b, views="RL", w=0.85, h=1.9):
        c = self.c["hull"]; self.rect(a, b, a + w, b + h, tuple(int(k * 0.93) for k in c), tuple(int(k * 0.62) for k in c), 2, views); self.line([(a + w * 0.8, b + h * 0.35), (a + w * 0.8, b + h * 0.65)], (60, 60, 60), 2, views)
    def port(self, a, b, r=0.22, views="RL"):
        for v in views: x, y = px(v, a, b); q = r * K; self.d.ellipse((x - q - 2, y - q - 2, x + q + 2, y + q + 2), fill=tuple(int(k * 0.7) for k in self.c["hull"])); self.d.ellipse((x - q, y - q, x + q, y + q), fill=(30, 36, 42))
    def panes(self, a0, b0, a1, b1, n, views="RL"):
        for k in range(n):
            w = (a1 - a0) / n; self.rect(a0 + k * w + w * 0.08, b0, a0 + (k + 1) * w - w * 0.08, b1, (26, 40, 48), (168, 170, 170), 2, views)
            self.line([(a0 + k * w + w * 0.2, b1 - 0.12), (a0 + (k + 1) * w - w * 0.25, b1 - 0.12)], (70, 96, 108), 3, views)
    def wear(self, stains=170, strength=11, grain=2.2, cloud=3):
        a = np.asarray(self.img, float); n = self.rng
        big = np.asarray(Image.fromarray((n.random((48, 48)) * 255).astype(np.uint8)).resize((SIZE, SIZE), Image.BICUBIC), float) / 127.5 - 1
        mid = np.asarray(Image.fromarray((n.random((260, 260)) * 255).astype(np.uint8)).resize((SIZE, SIZE), Image.BICUBIC), float) / 127.5 - 1
        a += (big * cloud + mid * cloud * 0.6 + n.normal(0, grain, big.shape))[..., None]
        run = np.zeros((SIZE, SIZE), np.float32)
        for v in "RL":                                                     # rain runs down from the deck edges and the openings
            for _ in range(stains):
                x, y = int(n.uniform(40, SIZE - 40)), int(ROW[v] + n.uniform(0.25, 0.75) * SIDE_H); h, w = int(n.uniform(20, 130)), int(n.integers(1, 4))
                y1 = min(y + h, ROW[v] + SIDE_H); run[y:y1, x:x + w] -= np.linspace(1, 0, h)[:y1 - y, None] * n.uniform(0.4, 1)
        run = np.asarray(Image.fromarray((-run * 255).clip(0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(1.2)), float) / 255; a -= run[..., None] * strength
        self.img = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)); self.d = ImageDraw.Draw(self.img)
    def shade(self, groups, floor=0.45):
        """soft shadows baked in: under overhangs, in corners, behind the deckhouse"""
        n = SIZE // 4; s = render.sky_shade(groups, n, floor=floor, directions=44, width=620)
        for z in ZONES: x0, y0, x1, y1 = [int(k / 4) for k in zone_box(z)]; s[y0 - 3:y1 + 4, x0 - 3:x1 + 4] = 0.76
        big = np.asarray(Image.fromarray((s * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(1.1)).resize((SIZE, SIZE), Image.BICUBIC), float) / 255
        self.img = Image.fromarray(np.clip(np.asarray(self.img, float) * (0.10 + big[..., None]), 0, 255).astype(np.uint8)); self.d = ImageDraw.Draw(self.img)


def digits(text, height, colour=(214, 216, 216), shadow=(24, 26, 28), size=(256, 128)):
    im = Image.new("RGBA", size, colour + (0,)); d = ImageDraw.Draw(im)
    for f in ("bahnschrift.ttf", "arialbd.ttf"):
        try: font = ImageFont.truetype(f, height); break
        except OSError: font = None
    try: font.set_variation_by_name("Bold")
    except Exception: pass
    b = d.textbbox((0, 0), text, font=font); x, y = (size[0] - b[2] + b[0]) / 2 - b[0], (size[1] - b[3] + b[1]) / 2 - b[1]
    if shadow: d.text((x + 5, y + 5), text, font=font, fill=shadow + (255,))
    d.text((x, y), text, font=font, fill=colour + (255,)); return im


def write_obj(path, title, objects):
    out, base = ["# %s - our own model (tools/ships). 1 unit = 70 m" % title], 1
    for name, m in objects:
        out.append("o " + name); out += ["v %.6f %.6f %.6f" % tuple(c / UNIT for c in p) for p in m.v]; out += ["vt %.5f %.5f" % tuple(t) for t in m.vt]; out += ["vn %.4f %.4f %.4f" % tuple(np.array(n) / max(1e-9, np.linalg.norm(n))) for n in m.vn]
        out.append("s 1"); out += ["f " + " ".join("%d/%d/%d" % ((i + base,) * 3) for i in f) for f in m.f]; base += len(m.v)
    open(path, "w", newline="\n").write("\n".join(out) + "\n")


def materials(folder, rel, name, img, gloss=70, bright=20):
    os.makedirs(folder, exist_ok=True); img.save(os.path.join(folder, name + "_tx.png"), optimize=True)
    spec = Image.new("RGBA", (512, 512), (bright,) * 3 + (gloss,)); d = ImageDraw.Draw(spec)
    x0, y0, x1, y1 = [k / 8 for k in zone_box("glass")]; d.rectangle((x0, y0, x1, y1), fill=(90, 90, 90, 190)); spec.save(os.path.join(folder, name + "_spec.png"))
    h = np.asarray(img.convert("L").resize((SIZE // 2, SIZE // 2), Image.BOX), float); h = h - np.asarray(Image.fromarray(h.astype(np.uint8)).filter(ImageFilter.GaussianBlur(3)), float)
    gx, gy = np.gradient(h, axis=1) * 0.018, np.gradient(h, axis=0) * 0.018; n = np.dstack([-gx, gy, np.ones_like(h)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    Image.fromarray(((n * 0.5 + 0.5) * 255).round().astype(np.uint8)).save(os.path.join(folder, name + "_nm.png"), optimize=True)
    rail = Image.new("RGBA", (512, 128), (120, 122, 122, 0)); d = ImageDraw.Draw(rail)
    for y in (6, 46, 86): d.line((0, y, 512, y), fill=(134, 136, 136, 255), width=4)
    for x in range(16, 512, 170): d.line((x, 4, x, 128), fill=(120, 122, 122, 255), width=6)
    rail.save(os.path.join(folder, name + "_rail.png"))
    net = Image.new("RGBA", (512, 128), (90, 92, 92, 0)); d = ImageDraw.Draw(net)
    for k in range(-128, 640, 16): d.line((k, 0, k + 128, 128), fill=(96, 98, 98, 255), width=2); d.line((k + 128, 0, k, 128), fill=(96, 98, 98, 255), width=2)
    for y in (3, 124): d.line((0, y, 512, y), fill=(120, 122, 122, 255), width=6)
    for x in range(8, 512, 126): d.line((x, 0, x, 128), fill=(120, 122, 122, 255), width=6)
    net.save(os.path.join(folder, name + "_net.png"))
    Image.new("RGBA", (16, 16), (10, 10, 10, 40)).save(os.path.join(folder, name + "_flatspec.png")); Image.new("RGB", (16, 16), (128, 128, 255)).save(os.path.join(folder, name + "_flatnm.png"))
    t = "[Shader]\nPath=%s\n\n[Textures]\n_MainTex=" + rel + "%s\n_SpecTex=" + rel + "%s\n_BumpMap=" + rel + "%s\n"
    w = lambda f, *a: open(os.path.join(folder, name + f + ".ini"), "w", newline="\n").write(t % a)
    w("_mat", "Marmoset/Bumped Specular IBL", name + "_tx.png", name + "_spec.png", name + "_nm.png")
    for k in ("rail", "net"): w("_%s_mat" % k, "Marmoset/Transparent/Cutout/Diffuse IBL", name + "_%s.png" % k, name + "_flatspec.png", name + "_flatnm.png")


# ---------------------------------------------------------------- ship files
STEAM = "D:/SteamLibrary/steamapps/workshop/content/1286220/3390330875/"
class Ini:
    """a ship file as ordered sections; made from the installed Euromod LCS so sensors, weapons and effects stay the ones the game already knows"""
    def __init__(self, path):
        self.s = {}; cur = None
        for l in open(path, encoding="utf-8-sig", errors="ignore"):
            l = l.split("//")[0].split("#")[0].strip()
            if l.startswith("[") and "]" in l:
                n = l[1:l.index("]")].strip(); cur = None if n[:1] in "-=*" or not n else self.s.setdefault(n, {})
            elif cur is not None and "=" in l and l[0] != ";": k, v = l.split("=", 1); cur.setdefault(k.strip(), v.strip())
    def set(self, section, clear=False, **kv):
        if clear: self.s[section] = {}
        self.s.setdefault(section, {}).update({k: str(v) for k, v in kv.items()})
    def drop(self, *names):
        for n in names: self.s.pop(n, None)
    def write(self, path, note):
        out = ["# " + l for l in note.split("\n")] + [""]
        for n, kv in self.s.items(): out.append("[%s]" % n); out += ["%s=%s" % i for i in kv.items()]; out.append("")
        open(path, "w", newline="\r\n", encoding="utf-8").write("\n".join(out))
def at(*p): return ",".join("%.5g" % (c / UNIT) for c in p)


def foreign(path, names):
    """parts of another model, for our own pictures only"""
    V, VT, VN, objs = render.load_obj(path); return {n: (V * UNIT, VT, VN, objs[n]) for n in names if n in objs}
def placed(g, pos, yaw=0, tex=(128, 130, 130)):
    V, VT, VN, T = g; used = np.unique(T[:, :, 0]); c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw)); R = np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]])
    remap = np.zeros(len(V), int); remap[used] = np.arange(len(used)); T = T.copy(); T[:, :, 0] = remap[T[:, :, 0]]; return V[used] @ R.T + np.array(pos), VT, VN @ R.T, T, tex, 1.0
