"""Modelling kit of the two bombers: smooth sheets over a plan outline, a skin painted in metres, wheels, bays, files.

A plane is measured as (x, y, s): x = right, y = up, s = metres behind the nose. In the game file z = origin - s, 70 m = 1 unit.
"""
import math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [os.path.join(HERE, "..", "ships"), os.path.join(HERE, "..", "c17")]
import render, shipkit as S
from shipkit import Mesh, Ini, at, MOD, through
SIZE = 4096
FONT = lambda n: ImageFont.truetype("arialbd.ttf", n)


class Plan:
    """views: name -> (left, top, pixels a metre, function (x, y, s) -> metres right and down in the picture)"""
    def __init__(self, views, flats, corner):
        self.views, self.flat = views, {k: (corner[0] + 70 * (i % 4), corner[1] + 70 * (i // 4)) for i, k in enumerate(flats)}; self.colour = flats
    def px(self, view, p):
        if view in self.flat: return self.flat[view]
        x0, y0, k, f = self.views[view]; a, b = f(*p); return x0 + a * k, y0 + b * k
    def uv(self, view, p): x, y = self.px(view, p); return x / SIZE, 1 - y / SIZE


class Part:
    """one mesh of the plane; `pivot` (x, y, s) becomes its own zero, so the game can turn it"""
    def __init__(self, plan, zero, pivot=None): self.m, self.plan, self.zero, self.pivot = Mesh(), plan, zero, pivot or (0, 0, zero)
    def add(self, pts, out, view, normals=None):
        f = lambda v: (v[0], v[1], -v[2]); c = self.pivot
        self.m.add([(p[0] - c[0], p[1] - c[1], c[2] - p[2]) for p in pts], f(out), None, [f(n) for n in normals] if normals else None, [self.plan.uv(view, p) for p in pts])
    def sheet(self, P, out, view, keep=None, pick=None):
        """a smooth skin through a grid of points; `out` = roughly outwards, or a function of the middle point; pick(normal, middle) may choose the view"""
        P = np.array(P, float); du, dv = np.gradient(P, axis=0), np.gradient(P, axis=1); N = np.cross(du, dv); L = np.linalg.norm(N, axis=2)
        for _ in range(3):                                      # where the grid runs to a point, take the neighbour's direction
            bad = L < 1e-7
            if not bad.any(): break
            M = np.roll(N, 1, 0); M2 = np.roll(N, -1, 0); N[bad] = (M + M2)[bad]; L = np.linalg.norm(N, axis=2)
        N /= np.maximum(L, 1e-9)[..., None]
        for i in range(P.shape[0] - 1):
            for j in range(P.shape[1] - 1):
                if keep and not keep(i, j): continue
                ix = [(i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)]; q = [P[a] for a in ix]; mid = np.mean(q, 0); o = np.array(out(mid) if callable(out) else out, float); nn = [N[a] if N[a] @ o >= 0 else -N[a] for a in ix]; u = []
                for k in range(4):
                    if all(np.linalg.norm(q[k] - q[t]) > 1e-6 for t in u): u.append(k)
                if len(u) >= 3: self.add([tuple(q[k]) for k in u], tuple(o), pick(np.mean(nn, 0), mid) if pick else view, [tuple(nn[k]) for k in u])
    def loft(self, rings, view, caps=(None, None)):
        """closed rings of (x, y, s), outside"""
        R = np.array(rings, float); mid = R.mean(1); n = R.shape[1]; Q = np.concatenate([R[:, -1:], R, R[:, :2]], 1); du, dv = np.gradient(Q, axis=0), np.gradient(Q, axis=1); N = np.cross(du, dv)[:, 1:-1]; N /= np.maximum(1e-9, np.linalg.norm(N, axis=2, keepdims=True)); Q = Q[:, 1:-1]
        sg = np.sign(((Q - mid[:, None]) * N).sum()); N = N * (sg or 1)
        for i in range(len(R) - 1):
            for j in range(n):
                ix = [(i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1)]; q = [Q[a] for a in ix]; o = np.mean([N[a] for a in ix], 0); v = view(o, np.mean(q, 0)) if callable(view) else view; self.add([tuple(k) for k in q], tuple(o), v, [tuple(N[a]) for a in ix])
        for k, o in ((0, (0, 0, -1)), (-1, (0, 0, 1))):
            if caps[k]: self.add([tuple(p) for p in R[k]], o, caps[k])
    def box(self, c, h, view):
        for ax in range(3):
            for sg in (1, -1):
                u, v = [k for k in range(3) if k != ax]; pts = []
                for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1)): p = list(c); p[ax] += sg * h[ax]; p[u] += a * h[u]; p[v] += b * h[v]; pts.append(tuple(p))
                o = [0, 0, 0]; o[ax] = sg; self.add(pts, tuple(o), view)
    def wheel(self, x, y, s, r, half):
        n = 18; P = lambda t, q, w: (x + w, y + q * math.sin(t), s + q * math.cos(t))
        for k in range(n):
            a, b = [2 * math.pi * v / n for v in (k, k + 1)]; o = (0, math.sin((a + b) / 2), math.cos((a + b) / 2)); self.add([P(a, r, -half), P(b, r, -half), P(b, r, half), P(a, r, half)], o, "tyre")
            for w in (-half, half):
                self.add([P(a, r, w), P(b, r, w), P(b, r * .55, w), P(a, r * .55, w)], (w, 0, 0), "tyre"); self.add([P(a, r * .55, w), P(b, r * .55, w), (x + w, y, s)], (w, 0, 0), "rim")
    def leg(self, length, r, half, pairs, out, strut=.13):
        """a leg hanging from the pivot: wheels at +-out, one or two pairs behind each other"""
        x, y, s = self.pivot; foot = y - length + r; self.loft([[(x + q * math.cos(a), yy, s + q * math.sin(a)) for a in np.linspace(0, 2 * math.pi, 10, endpoint=False)] for yy, q in ((y, strut * 1.25), (y - length * .55, strut * 1.25), (y - length * .56, strut * .8), (foot, strut * .8))], "white")
        n = len(pairs); self.box((x, foot, s), (strut * .7, strut * .7, max(pairs) + .1 if n > 1 else strut * .7), "white"); self.box((x, y - length * .35, s - .5), (strut * .5, strut * .5, .5), "white")
        for d in pairs:
            self.box((x, foot, s + d), (out, .06, .06), "rim")
            for k in (-1, 1): self.wheel(x + k * out, foot, s + d, r, half)


def ring(s, w, y, h, e=2.0, n=28, x=0.0):
    """a rounded frame; e over 2 makes it boxier"""
    return [(x + w * math.copysign(abs(math.cos(a)) ** (2 / e), math.cos(a)), y + h * math.copysign(abs(math.sin(a)) ** (2 / e), math.sin(a)), s) for a in (2 * math.pi * (k + .5) / n for k in range(n))]


def bay(part, half, s0, s1, floor0, floor1, roof):
    """the inside of a weapon bay, seen from below"""
    a, b, h = s0 + .02, s1 - .02, half - .01
    part.add([(-h, roof, a), (h, roof, a), (h, roof, b), (-h, roof, b)], (0, -1, 0), "bay"); part.add([(-h, floor0, a), (h, floor0, a), (h, roof, a), (-h, roof, a)], (0, 0, 1), "bay"); part.add([(-h, floor1, b), (h, floor1, b), (h, roof, b), (-h, roof, b)], (0, 0, -1), "bay")
    for k in (-1, 1): part.add([(k * h, floor0, a), (k * h, floor1, b), (k * h, roof, b), (k * h, roof, a)], (-k, 0, 0), "bay")
    for q in np.arange(a + .5, b, .8): part.box((0, roof - .04, q), (h, .04, .05), "rib"); [part.box((k * (h - .04), (roof + floor0) / 2, q), (.04, (roof - floor0) / 2 - .06, .05), "rib") for k in (-1, 1)]


def launcher(part, y, s0, s1):
    """the drum eight missiles hang on; its ends show the spokes"""
    part.loft([ring(s, .27, y, .27, 2, 8) for s in (s0, s1)], "white", ("rib", "rib"))
    for q in np.linspace(s0 + .5, s1 - .5, 4): part.loft([ring(s, .36, y, .36, 2, 8) for s in (q - .06, q + .06)], "rib", ("rib", "rib"))


# ---------------------------------------------------------------- paint
class Paint:
    def __init__(self, plan, base): self.p = plan; self.im = Image.new("RGB", (SIZE, SIZE), base); self.d = ImageDraw.Draw(self.im); self.rng = np.random.default_rng(21)
    def poly(self, view, pts, c): self.d.polygon([self.p.px(view, q) for q in pts], fill=c)
    def line(self, view, pts, c, w=2): self.d.line([self.p.px(view, q) for q in pts], fill=c, width=w)
    def outline(self, view, pts, c, w=2): self.line(view, list(pts) + [pts[0]], c, w)
    def blob(self, view, q, r, c): x, y = self.p.px(view, q); self.d.ellipse((x - r, y - r, x + r, y + r), fill=c)
    def star(self, view, q, r, c, inside):
        cx, cy = self.p.px(view, q); d = self.d; d.rectangle((cx - 1.9 * r, cy - r * .3, cx + 1.9 * r, cy + r * .3), outline=c, width=max(2, int(r / 9))); d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=c); d.polygon([(cx + r * .95 * (1 if k % 2 == 0 else .4) * math.sin(k * math.pi / 5), cy - r * .95 * (1 if k % 2 == 0 else .4) * math.cos(k * math.pi / 5)) for k in range(10)], fill=inside)
    def word(self, view, q, text, size, c, turn=0, flip=False):
        f = FONT(size); w = int(self.d.textlength(text, font=f)) + 6; m = Image.new("L", (w, int(size * 1.25))); ImageDraw.Draw(m).text((3, 0), text, font=f, fill=255)
        if flip: m = m.transpose(Image.FLIP_LEFT_RIGHT)
        if turn: m = m.rotate(turn, expand=True)
        x, y = self.p.px(view, q); self.im.paste(c, (int(x - m.width / 2), int(y - m.height / 2)), m)
    def finish(self, part, cloud=5, grain=1.2, floor=.62, depth=.88):
        n = self.rng; a = np.asarray(self.im).astype(float)
        for k, s in ((40, cloud), (260, cloud * .7)): a += ((np.asarray(Image.fromarray((n.random((k, k)) * 255).astype(np.uint8)).resize((SIZE, SIZE), Image.BICUBIC), float) / 255 - .5) * 2 * s)[..., None]
        a += n.normal(0, grain, (SIZE, SIZE))[..., None]; m = part.m; g = Mesh(); g.v = [tuple(np.array(v)) for v in m.v]; g.vt, g.vn, g.f = m.vt, m.vn, m.f
        s = render.sky_shade([g.group((0, 0, 0))], 1024, floor=floor, directions=36, width=560); s = np.asarray(Image.fromarray((s * 255).astype(np.uint8)).resize((SIZE, SIZE), Image.BICUBIC), float) / 255; a *= (1.02 - depth * (1 - s))[..., None]
        self.im = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)); d = ImageDraw.Draw(self.im)
        for k, (x, y) in self.p.flat.items(): d.rectangle((x - 32, y - 32, x + 32, y + 32), fill=self.p.colour[k])
        return self.im


# ---------------------------------------------------------------- files
def model(unit, title, parts, img, gloss=70, bright=24):
    rel = "assets/models/aircraft/%s/" % unit; folder = os.path.join(MOD, *rel.strip("/").split("/")); os.makedirs(folder, exist_ok=True); img.save(os.path.join(folder, unit + "_tx.png"), optimize=True)
    Image.new("RGBA", (64, 64), (bright,) * 3 + (gloss,)).save(os.path.join(folder, unit + "_spec.png")); h = np.asarray(img.convert("L").resize((SIZE // 2, SIZE // 2), Image.BOX), float); gx, gy = np.gradient(h, axis=1) * .012, np.gradient(h, axis=0) * .012; n = np.dstack([-gx, gy, np.ones_like(h)]); n /= np.linalg.norm(n, axis=2, keepdims=True)
    Image.fromarray(((n * .5 + .5) * 255).round().astype(np.uint8)).save(os.path.join(folder, unit + "_nm.png"), optimize=True)
    open(os.path.join(folder, unit + "_mat.ini"), "w", newline="\n").write("[Shader]\nPath=Marmoset/Bumped Specular IBL\n\n[Textures]\n_MainTex=%s\n_SpecTex=%s\n_BumpMap=%s\n" % tuple(rel + unit + s for s in ("_tx.png", "_spec.png", "_nm.png")))
    S.write_obj(os.path.join(folder, unit + ".obj"), title, [(k, p.m) for k, p in parts.items()]); sq = ["# Pacific 2027 add-on. Written by tools/bombers/make_bombers.py", "[General]", "NumberOfSquadrons=1", ""]
    for k in ("Default", "Squadron1"): sq += ["[%s]" % k, "Nation=US", "ServiceDate=1986|2060", "ResourcesLiveryFolder=" + rel, "LiveryTexture=%s_tx.png" % unit, "SpecularTexture=%s_spec.png" % unit, ""]
    open(os.path.join(MOD, "aircraft", unit + "_squadrons.ini"), "w", newline="\r\n").write("\n".join(sq)); return rel


def animations(unit, doors, legs):
    """doors: (name, degrees open); legs: (name, degrees folded, position out, position folded) with positions (x, y, z) in metres"""
    out = ["# Pacific 2027 add-on. Written by tools/bombers/make_bombers.py", "[Animations]", "NumberOfAnimations=4", "Animation1=Bay_Close", "Animation2=Bay_Open", "Animation3=Gear_Extend", "Animation4=Gear_Retract", ""]
    for k, ends in (("Open", (0, 1)), ("Close", (1, 0))):
        out += ["[Bay_%s]" % k, "NumberOfSequencesToPlay=%d" % len(doors)] + [x for i, (d, _) in enumerate(doors, 1) for x in ("Sequence%d=%s_%s" % (i, d, k), "Sequence%d_Model=%s" % (i, d))] + [""]
        for d, deg in doors: out += ["[%s_%s]" % (d, k), "NumberOfSteps=2"] + [x for q, e in enumerate(ends, 1) for x in ("Time%d=%d" % (q, 4 * (q - 1)), "RotationZ%d=%d" % (q, deg * e), "Smoothness%d=EaseInOut" % q)] + [""]
    for k, ends in (("Extend", (1, 0)), ("Retract", (0, 1))):
        out += ["[Gear_%s]" % k, "NumberOfSequencesToPlay=%d" % len(legs)] + [x for i, g in enumerate(legs, 1) for x in ("Sequence%d=%s_%s" % (i, g[0], k), "Sequence%d_Model=%s" % (i, g[0]))] + [""]
        for g, deg, a, b in legs:
            out += ["[%s_%s]" % (g, k), "NumberOfSteps=2"]
            for q, up in enumerate(ends, 1): out += ["Time%d=%d" % (q, 6 * (q - 1)), "RotationX%d=%d" % (q, deg * up)] + ["Position%s%d=%.5f" % (c, q, (b if up else a)[i] / 70) for i, c in enumerate("XYZ")] + ["Smoothness%d=EaseInOut" % q]
            out += [""]
    open(os.path.join(MOD, "animations", "animations_%s.ini" % unit), "w", newline="\r\n").write("\n".join(out))


def submodels(ini, unit, rel, parts, skip):
    """every part but the hull and the damaged hulls, at its pivot"""
    names = [k for k in parts if k not in skip]; ini.set("Submodels", clear=True, **{"SubModel%d" % i: n for i, n in enumerate(names, 1)})
    for n in names: p = parts[n]; ini.set(n, clear=True, Mesh=n, ResourcesMaterialFolder=rel, Material=unit + "_mat.ini", Position=at(p.pivot[0], p.pivot[1], p.zero - p.pivot[2]), Rotation="0,0,0")


def look(parts, img, out, hide=(), turn=None, ground=.26):
    """four views on one picture"""
    tex = np.asarray(img)[..., :3]; g = []
    for k, p in parts.items():
        if k in hide: continue
        m = p.m; c = np.array((p.pivot[0], p.pivot[1], p.zero - p.pivot[2])); t = math.radians((turn or {}).get(k, 0)); q = Mesh(); q.vt, q.f = m.vt, m.f; R = np.array([[math.cos(t), 0, math.sin(t)], [0, 1, 0], [-math.sin(t), 0, math.cos(t)]]); q.v = [tuple(R @ np.array(v) + c) for v in m.v]; q.vn = [tuple(R @ np.array(v)) for v in m.vn]; g.append(q.group(tex))
    ims = [render.render(g, y, p, 900, ss=2, exposure=1.2 if ground < .3 else 1.05, background=(70, 96, 120, 255), ground=ground).convert("RGB") for y, p in ((0, 90), (90, 0), (32, 20), (205, 28), (0, 0), (40, -35))]; W = 1800; rows = [max(ims[i].height, ims[i + 1].height) for i in (0, 2, 4)]; o = Image.new("RGB", (W, sum(rows)), (70, 96, 120)); y = 0
    for r in range(3): o.paste(ims[2 * r], (0, y)); o.paste(ims[2 * r + 1], (900, y)); y += rows[r]
    o.save(out); return g
