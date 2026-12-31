"""Builds the YFQ-44A Fury, the US Air Force's collaborative combat aircraft: python make_fury.py

Our own simple model after photographs. The published size (6.1 m long) does not fit them: in side views under way the 3.66 m AIM-120 is 37% as long as the body, so the model is drawn at the published size and enlarged by BIG: a wide nose, flat underneath, with an air data probe, swept wings, one fin, stabilators, intake under the belly, a pylon under each wing.
Flight, sensors and engine are those of the installed X-68A drone (3855294021), so nothing there is new to the game; only the size and the weapons outside differ.
Axes: x = right, y = up, z = nose, metres from the middle.
"""
import math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [os.path.join(HERE, "..", "ships"), os.path.join(HERE, "..", "c17")]
import render, shipkit as S
from shipkit import Mesh, Ini, at, MOD
UNIT_NAME = "usaf_yfq-44a"; REL = "assets/models/aircraft/%s/" % UNIT_NAME; WS = "D:/SteamLibrary/steamapps/workshop/content/1286220/3855294021/"
BIG = 1.6
W, H, K = 2048, 4096, 300.0                                       # pixels a metre; the skin: top view, view from below, left side, right side, fin, flat colours
TOP0, LOW0, SIDE0 = (20, 20), (20, 830), {"left": (20, 1640), "right": (20, 2060)}; FLAT = {k: (1950, 2500 + 80 * i) for i, k in enumerate(("dark", "metal", "tyre", "white", "grey", "coal", "yellow", "pale", "brown"))}
def px(view, p):
    z = (3.1 - p[2]) * K
    if view == "top": return TOP0[0] + z, TOP0[1] + (2.65 - abs(p[0])) * K                                # both halves share one half
    if view == "low": return LOW0[0] + z, LOW0[1] + (2.65 - abs(p[0])) * K
    if view in SIDE0: return SIDE0[view][0] + z, SIDE0[view][1] + (0.65 - p[1]) * K
    if view == "fin": return 60 + (-1.7 - p[2]) * 500, 2560 + (1.4 - p[1]) * 500
    if view == "fin2": return 860 + (-1.7 - p[2]) * 500, 2560 + (1.4 - p[1]) * 500
    return FLAT[view]
def uv(view, p): x, y = px(view, p); return x / W, 1 - y / H
def face(m, pts, out, view=None, normals=None):
    o = np.array(out, float); a = np.abs(o); view = view or (("right" if o[0] > 0 else "left") if a[0] > a[1] * 0.9 else "top" if o[1] > 0 else "low"); m.add(pts, out, view if view in S.ZONES else None, normals=normals, uvs=[uv(view, p) for p in pts])


def loft(m, rings, view=None):
    """a smooth skin through closed rings of equal length"""
    R = np.array(rings, float); mid = R.mean(1, keepdims=True); du = np.roll(R, -1, 1) - np.roll(R, 1, 1); dz = np.gradient(R, axis=0); N = np.cross(du, dz); N *= np.sign((N * (R - mid)).sum(2, keepdims=True)); N /= np.maximum(1e-9, np.linalg.norm(N, axis=2, keepdims=True)); n = R.shape[1]
    for i in range(len(R) - 1):
        for j in range(n):
            q = [(i, j), (i, (j + 1) % n), (i + 1, (j + 1) % n), (i + 1, j)]; nn = [tuple(N[a]) for a in q]; face(m, [tuple(R[a]) for a in q], tuple(np.mean(nn, 0)), view, nn)


def ring(z, w, y, h, e=2.4, n=32, low=1.0):
    out = []
    for k in range(n):
        a = 2 * math.pi * (k + 0.5) / n; c, s = math.cos(a), math.sin(a); out.append((w * math.copysign(abs(c) ** (2 / e), c), y + h * (low if s < 0 else 1) * math.copysign(abs(s) ** (2 / e), s), z))
    return out


def hull(z, w, y, up, down, e, n=40):
    """a body section: width at height y, more above than below; e under 2 gives the sharp side edge of the nose"""
    return [(w * math.copysign(abs(c) ** (2 / e), c), y + (up if s > 0 else down) * math.copysign(abs(s) ** (2 / e), s), z) for c, s in ((math.cos(a), math.sin(a)) for a in (2 * math.pi * (k + .5) / n for k in range(n)))]


def wing(m, root, tip, thick, upright=False, view=None):
    """root, tip: (distance out, front z, back z, height); a thin lens-shaped section, both sides when it is not the fin"""
    prof = [(0, 0.12), (0.06, 0.6), (0.2, 0.95), (0.42, 1.0), (0.7, 0.62), (1, 0.06)]
    def sec(s, up): d, f, b, y = s; t = thick * (f - b) / 2; return [((d, y + up * t * h, f + (b - f) * c) if not upright else (up * t * h, d, f + (b - f) * c)) for c, h in prof]
    for side in ((1, -1) if not upright else (1,)):
        fl = lambda P: [(side * x, y, z) for x, y, z in P]
        for up in (1, -1):
            a, b = fl(sec(root, up)), fl(sec(tip, up)); o = (0, up, 0) if not upright else (up, 0, 0)
            for i in range(len(prof) - 1): face(m, [a[i], a[i + 1], b[i + 1], b[i]], o, ("fin2" if up > 0 else "fin") if view == "fin" else view or ("top" if up > 0 else "low"))
        A, B = fl(sec(root, 1)), fl(sec(root, -1)); a, b = fl(sec(tip, 1)), fl(sec(tip, -1)); v = "coal" if upright else "grey"
        face(m, [A[0], B[0], b[0], a[0]], (0, 0, 1), v); face(m, [A[-1], B[-1], b[-1], a[-1]], (0, 0, -1), v)
        for i in range(len(prof) - 1): face(m, [a[i], a[i + 1], b[i + 1], b[i]], (side, 0, 0) if not upright else (0, 1, 0), v)


def box(m, c, h, view):
    for ax in range(3):
        for s in (1, -1):
            u, v = [k for k in range(3) if k != ax]; pts = []
            for a, b in ((-1, -1), (1, -1), (1, 1), (-1, 1)): p = list(c); p[ax] += s * h[ax]; p[u] += a * h[u]; p[v] += b * h[v]; pts.append(tuple(p))
            o = [0, 0, 0]; o[ax] = s; face(m, pts, tuple(o), view)


def leg(length, r, wide):
    m = Mesh(); box(m, (0, -(length - r) / 2, 0), (0.032, (length - r) / 2, 0.032), "white"); box(m, (0, -0.33, -0.07), (0.018, 0.018, 0.14), "white"); y = -(length - r)
    for k in range(16):
        a, b = [2 * math.pi * v / 16 for v in (k, k + 1)]; P = lambda t, x: (x, y + r * math.sin(t), r * math.cos(t)); face(m, [P(a, -wide), P(b, -wide), P(b, wide), P(a, wide)], (0, math.sin(a), math.cos(a)), "tyre")
        for x in (-wide, wide): face(m, [(x, y, 0), P(a, x), P(b, x)], (math.copysign(1, x), 0, 0), "tyre" if k % 2 else "metal")
    return m


def amraam():
    """the AIM-120 at its true size (3.66 m by 17.8 cm); the one the other aircraft carry is a fifth thicker, which looks wrong on so small an aircraft. Same middle as that one"""
    m = Mesh(); R = .085; st = [(2.42, .004), (2.36, .02), (2.2, .046), (2.0, .068), (1.8, .081), (1.62, R)]; rings = [ring(z, r, 0, r, 2, 20) for z, r in st]; loft(m, rings, "white")
    for z0, z1, v in ((1.62, .98, "pale"), (.98, .93, "yellow"), (.93, -.18, "pale"), (-.18, -.23, "brown"), (-.23, -1.2, "pale")): loft(m, [ring(z, R, 0, R, 2, 20) for z in (z0, z1)], v)
    face(m, ring(-1.2, R, 0, R, 2, 20), (0, 0, -1), "dark")
    for k in range(4):
        c, s = math.cos(k * math.pi / 2), math.sin(k * math.pi / 2)
        for pts in ([(R - .01, .42), (.235, .1), (.235, .06), (R - .01, .06)], [(R - .01, -.86), (.225, -1.02), (.225, -1.16), (R - .01, -1.12)]):
            for o in (1, -1): face(m, [(c * r - s * o * .004, s * r + c * o * .004, z) for r, z in pts], (-s * o, c * o, 0), "coal")
    return m


def build():
    b = Mesh()
    # the nose is a wide wedge: flat below, with a sharp edge low on the side, and rounded above and in plan; its tip sits almost at the level of the belly
    st = [(0, .012, -.115, .014, .008, 1.8), (.06, .042, -.114, .042, .011, 1.75), (.15, .085, -.112, .085, .015, 1.7), (.3, .145, -.11, .15, .02, 1.65), (.5, .215, -.107, .222, .025, 1.65), (.75, .29, -.1, .297, .03, 1.7), (1.0, .35, -.09, .355, .037, 1.75), (1.3, .402, -.074, .392, .05, 1.85), (1.65, .44, -.05, .408, .08, 2.0), (2.1, .46, -.015, .392, .135, 2.3), (2.8, .465, .02, .36, .2, 2.6), (4.0, .455, .03, .35, .2, 2.7), (4.7, .405, .05, .3, .2, 2.6), (5.3, .325, .08, .22, .17, 2.4), (5.75, .245, .09, .15, .145, 2.2)]
    loft(b, [hull(3.05 - d, *q) for d, *q in st]); N = [(-2.7, .245, .09, .148), (-2.92, .19, .09, .125), (-2.92, .165, .09, .105), (-2.5, .14, .09, .09)]; N = [ring(z, w, y, h, 2.2) for z, w, y, h in N]
    loft(b, N[:2], "metal"); loft(b, N[1:3], "dark"); loft(b, N[2:], "dark"); face(b, N[3], (0, 0, -1), "dark")
    for q in ([(2.98, .026), (3.42, .021), (3.44, .013), (3.95, .008), (3.97, .002)],): loft(b, [ring(z, w, -.1, w, 2, 12) for z, w in q], "metal")
    box(b, (0, -.1, 3.6), (.06, .003, .012), "metal"); box(b, (0, -.07, 3.68), (.003, .05, .012), "metal")
    # intake: a flat shovel almost as wide as the body, its mouth raked back
    duct = [(z, w, y, h) for z, w, y, h in ((1.2, .34, -.2, .115), (.8, .37, -.19, .135), (.2, .385, -.175, .15), (-.7, .375, -.15, .15), (-1.5, .32, -.1, .13), (-2.3, .22, -.02, .09))]
    R = [ring(z, w, y, h, 4.2) for z, w, y, h in duct]; R[0] = [(x, y, z + max((y + .22) * 1.5, (-.22 - y) * 1.6)) for x, y, z in R[0]]; loft(b, R)
    I = [(x * .93, -.2 + (y + .2) * .84, z - .005) for x, y, z in R[0]]; J = [(x * .8, y * .9 - .02, z - .55) for x, y, z in I]; loft(b, [R[0], I], "grey"); loft(b, [I, J], "dark"); face(b, J, (0, 0, 1), "dark")
    wing(b, (.36, .5, -1.12, -.07), (2.6, -.68, -1.03, -.05), .062); wing(b, (.16, -1.95, -2.86, .04), (1.18, -2.62, -2.93, .04), .06); wing(b, (.28, -1.92, -2.7, 0), (1.08, -2.56, -2.88, 0), .07, True, "fin")
    for s in (1, -1): box(b, (s * 1.0, -.165, -.42), (.028, .07, .36), "grey"); box(b, (s * 1.0, -.245, -.42), (.028, .018, .5), "metal"); box(b, (s * 1.75, -.11, -.72), (.03, .025, .2), "grey"); box(b, (s * 2.35, -.036, -.6), (.012, .004, .09), "yellow")
    # sensor hump behind the nose, aerials on the back and under the tail, tip of the fin
    loft(b, [ring(z, w, y, h, 2) for z, w, y, h in ((2.0, .01, .24, .01), (1.93, .06, .27, .035), (1.8, .075, .30, .045), (1.65, .05, .315, .03), (1.5, .01, .33, .005))]); box(b, (0, .42, -.95), (.006, .06, .035), "coal"); box(b, (0, -.2, -1.75), (.006, .05, .035), "coal")
    for z in (1.0, .5, .15, -.35): box(b, (0, .375, z), (.05, .012, .09), "coal")
    box(b, (0, 1.085, -2.72), (.006, .005, .14), "yellow")
    col = Mesh(); box(col, (0, 0, 0), (.42, .42, 3.0), "grey"); return dict(Fuselage=b, Nose_Gear=leg(.62, .10, .04), Main_Gear=leg(.62, .125, .05), AMRAAM=amraam())


def paint():
    """after the photographs: one mid grey all over, the fin a shade darker, and a dark stepped panel along the back"""
    rng = np.random.default_rng(44); body, coal, fin = (136, 140, 145), (76, 80, 85), (120, 124, 129); im = Image.new("RGB", (W, H), body); d = ImageDraw.Draw(im); f = lambda n: ImageFont.truetype("arialbd.ttf", n)
    P = lambda v, *p, c: d.polygon([px(v, q) for q in p], fill=c); L = lambda v, *p, w=2, c=None: d.line([px(v, q) for q in p], fill=c, width=w); seam = (108, 112, 116)
    d.rectangle((0, LOW0[1] - 10, W, 1635), fill=(118, 122, 127))
    # the dark panel along the back, stepped, with a tab on each side for the name; a dark patch inside each wing
    P("top", (0, 1, 1.5), (.1, 1, 1.48), (.12, 1, 1.2), (.24, 1, 1.12), (.3, 1, .95), (.3, 1, .5), (.38, 1, .4), (.38, 1, .1), (.3, 1, 0), (.3, 1, -.25), (.5, 1, -.35), (.5, 1, -1.2), (.28, 1, -1.35), (.2, 1, -1.75), (0, 1, -1.85), c=coal)
    P("top", (.62, 1, .1), (1.5, 1, -.36), (1.42, 1, -.52), (1.95, 1, -.66), (1.85, 1, -.86), (.95, 1, -.86), (.85, 1, -.7), (.62, 1, -.7), c=(92, 96, 101))
    for v, s in (("left", -1), ("right", 1)):
        P(v, (s, .65, -.22), (s, .28, -.25), (s, .12, -.36), (s, .12, -1.16), (s, .28, -1.3), (s, .65, -1.32), c=coal)
        for z in (1.2, .5, -.2, -1.4, -2.05): L(v, (s, .26, z), (s, -.4, z), c=seam)
        L(v, (s, -.02, 1.2), (s, -.02, -1.9), c=seam)
        for z, y, r in ((1.05, .1, .05), (-2.35, .12, .03)): a, b = px(v, (s, y + r, z)), px(v, (s, y - r, z - 2 * r)); d.rectangle((*a, *b), fill=(48, 50, 51))
        L(v, (s, .02, 1.42), (s, .02, 1.2), c=(170, 152, 66), w=6)
        def word(text, at_, size, colour):
            # the left side is painted as seen (nose at the left of the picture), the right side mirrored
            x, y = px(v, at_); w = int(d.textlength(text, font=f(size))) + 4; m = Image.new("L", (w, size + 10)); ImageDraw.Draw(m).text((2, 0), text, font=f(size), fill=255)
            if v == "right": m = m.transpose(Image.FLIP_LEFT_RIGHT)
            im.paste(colour, (int(x - w / 2), int(y - size / 2)), m)
        word("YFQ-44A", (s, .2, -.76), 38, (208, 211, 213))
    for y0, y1, e in ((1, "top", 1), (-1, "low", -1)):
        v = y1; c = (108, 112, 116) if v == "top" else (96, 99, 103)
        L(v, (.45, y0, -.92), (2.55, y0, -.97), c=c); L(v, (1.45, y0, -.95), (1.45, y0, -1.1), c=c); L(v, (1.0, y0, .15), (1.0, y0, -1.1), c=c); L(v, (1.95, y0, -.37), (1.95, y0, -1.05), c=c)
        for z in (1.2, .5, -.2, -1.4, -2.05): L(v, (0, y0, z), (.44, y0, z), c=(92, 96, 100) if v == "top" else c)
        for a, b in (((.1, 1.7), (.22, 1.45)), ((.08, .3), (.26, -.05)), ((.1, -1.1), (.26, -1.5))): q, w = px(v, (b[0], y0, a[1])), px(v, (a[0], y0, b[1])); d.rectangle((min(q[0], w[0]), min(q[1], w[1]), max(q[0], w[0]), max(q[1], w[1])), outline=(92, 96, 100) if v == "top" else c, width=2)
    def star(cx, cy, r, c, inside):
        d.rectangle((cx - 1.9 * r, cy - r * .3, cx + 1.9 * r, cy + r * .3), outline=c, width=3); d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=c); d.polygon([(cx + r * .95 * (1 if k % 2 == 0 else .4) * math.sin(k * math.pi / 5), cy - r * .95 * (1 if k % 2 == 0 else .4) * math.cos(k * math.pi / 5)) for k in range(10)], fill=inside)
    star(*px("top", (1.95, 1, -.75)), 24, (96, 100, 105), body); star(*px("low", (1.95, -1, -.75)), 24, (92, 95, 99), (118, 122, 127))
    for v, s in (("fin", -1), ("fin2", 1)):
        a, b = px(v, (0, 1.45, -1.65)), px(v, (0, .1, -3.0)); d.rectangle((*a, *b), fill=fin); L(v, (0, .35, -2.52), (0, 1.05, -2.72), c=(150, 154, 158), w=2)
        m = Image.new("L", (150, 170)); q = ImageDraw.Draw(m); q.text((40, 40), "AI", font=f(66), fill=255); q.text((38, 112), "1001", font=f(22), fill=255); q.ellipse((52, 2, 84, 34), outline=255, width=4); x, y = px(v, (0, .84, -2.32)); im.paste((205, 208, 211), (int(x), int(y)), m if s < 0 else m.transpose(Image.FLIP_LEFT_RIGHT))
    colours = dict(dark=(16, 17, 18), metal=(70, 70, 69), tyre=(26, 26, 27), white=(190, 192, 192), grey=(120, 124, 129), coal=(66, 69, 73), yellow=(178, 160, 70), pale=(158, 162, 166), brown=(112, 78, 52))
    a = np.asarray(im).astype(float); blot = np.asarray(Image.fromarray((rng.random((96, 48)) * 255).astype(np.uint8)).resize((W, H), Image.BICUBIC), float) / 255 - .5; a += (blot * 7 + rng.normal(0, 1.4, (H, W)))[..., None]
    im = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)); d = ImageDraw.Draw(im)
    for k, (x, y) in FLAT.items(): d.rectangle((x - 36, y - 36, x + 36, y + 36), fill=colours[k])
    return im.convert("RGBA")


def files(parts, img):
    big = lambda *p: at(*(BIG * c for c in p)); folder = os.path.join(MOD, *REL.strip("/").split("/")); os.makedirs(folder, exist_ok=True); n = UNIT_NAME; img.save(os.path.join(folder, n + "_tx.png"), optimize=True)
    spec = Image.new("RGBA", (256, 256), (26, 26, 26, 80)); spec.save(os.path.join(folder, n + "_spec.png")); Image.new("RGB", (16, 16), (128, 128, 255)).save(os.path.join(folder, n + "_nm.png"))
    open(os.path.join(folder, n + "_mat.ini"), "w", newline="\n").write("[Shader]\nPath=Marmoset/Bumped Specular IBL\n\n[Textures]\n_MainTex=%s\n_SpecTex=%s\n_BumpMap=%s\n" % tuple(REL + n + s for s in ("_tx.png", "_spec.png", "_nm.png")))
    S.write_obj(os.path.join(folder, n + ".obj"), "YFQ-44A Fury", list(parts.items()))
    ini = Ini(WS + "aircraft/usaf_x-68a_uav.ini"); [ini.drop(k) for k in ("Bay_Door_L", "Bay_Door_R", "WeaponSystem2", "WeaponSystem2Default", "WeaponSystem1Default", "X68BodyCollider")]
    ini.set("General", Length=9.8, DefaultCameraDistance=0.5, GroundPivot=big(0, -.77, -.85), LandingPivot=big(0, -.77, -.85), MinTakeoffDistance=700); [ini.s["General"].pop(k, None) for k in ("AircraftCosts", "CurrentYearCost")]
    ini.set("AI", UnitScoreValue=5); ini.set("Performance", WingSpan=8.3)
    stations = [(-1.6, -.52, -.37), (1.6, -.52, -.37)]                            # one missile a side, as the YFQ-44A flies: its body close under the rail, its middle under the wing
    ini.set("WeaponSystems", clear=True, NumberOfWeaponSystems=1, AvailableLoadouts="AirToAir")
    ini.set("WeaponSystem1", clear=True, Type="Hardpoint", SystemName="Hardpoint", AssociatedSensors="SensorSystem2,SensorSystem4,SensorSystem5", FiringArcs="-15,15", ElevationArc="-15,15", NumberOfStations=2, ModuleType="Weapon", **{"Station%d" % (i + 1): at(*p) for i, p in enumerate(stations)})
    for k, of in (("Default", (1, 2)), ("AirToAir", (1, 2))): ini.set("WeaponSystem1" + k, clear=True, ReadyUpTime=15, CoolDownTime=40, **{"Station%d" % i: "usn_aim-120d3_cca" for i in of})
    ini.set("Models", clear=True, ResourcesFolder=REL, ResourcesRoot=n + ".obj", ResourcesMesh="Fuselage", ResourcesMaterialFolder=REL, ResourcesMaterial=n + "_mat.ini", NumberOfDamageModels=0); ini.set("Animations", AnimationFile_1="animations_" + n)
    ini.set("Submodels", clear=True, SubModel1="Nose_Gear", SubModel2="Left_Main_Gear", SubModel3="Right_Main_Gear")
    for k, m, p in (("Nose_Gear", "Nose_Gear", (0, -.15, .68)), ("Left_Main_Gear", "Main_Gear", (-.38, -.15, -.85)), ("Right_Main_Gear", "Main_Gear", (.38, -.15, -.85))): ini.set(k, clear=True, Mesh=m, ResourcesMaterialFolder=REL, Material=n + "_mat.ini", Position=big(*p))
    ini.set("Colliders", clear=True, NumberOfColliders=2, Collider1="col_body", Collider2="col_wing"); ini.set("col_body", clear=True, Collider="Box", Position="0,0,0", Rotation="0,0,0", Scale=big(.9, .9, 6)); ini.set("col_wing", clear=True, Collider="Box", Position=big(0, 0, -.4), Rotation="0,0,0", Scale=big(5, .2, 1.3))
    ini.write(os.path.join(MOD, "aircraft", n + ".ini"), "Pacific 2027 add-on. Written by tools/fury/make_fury.py: change it there, not here.\nYFQ-44A Fury, the US Air Force's uncrewed wingman: our own model on the flight, engine and sensors of the X-68A drone (3855294021), passive sensors only, one AIM-120D under each wing.")
    open(os.path.join(MOD, "ammunition", "usn_aim-120d3_cca.ini"), "w", newline="\r\n").write("#!alias ammunition/usn_aim-120d3.ini\n\n# Pacific 2027 add-on. Written by tools/fury/make_fury.py: the same AIM-120D-3 with our own model of true size, for the YFQ-44A. Nothing else differs.\n[Models]\nResourcesFolder=%s\nResourcesRoot=%s.obj\nResourcesMesh=AMRAAM\nResourcesMeshForLaunch=AMRAAM\nResourcesMaterialFolder=%s\nResourcesMaterial=%s_mat.ini\n" % (REL, n, REL, n))
    sq = ["# Pacific 2027 add-on. Written by tools/fury/make_fury.py", "[General]", "NumberOfSquadrons=1", ""]
    for k in ("Default", "Squadron1"): sq += ["[%s]" % k, "Nation=US", "ServiceDate=2026|2060", "ResourcesLiveryFolder=" + REL, "LiveryTexture=%s_tx.png" % n, "SpecularTexture=%s_spec.png" % n, ""]
    open(os.path.join(MOD, "aircraft", n + "_squadrons.ini"), "w", newline="\r\n").write("\n".join(sq))
    # folded, the legs also move up and inwards into the body, or the wheels show
    an = ["# Pacific 2027 add-on. Written by tools/fury/make_fury.py: all three legs fold backwards into the body", "[Animations]", "NumberOfAnimations=2", "Animation1=Gear_Extend", "Animation2=Gear_Retract", ""]
    legs = (("Nose_Gear", 0, 0), ("Left_Main_Gear", -.38, -.2), ("Right_Main_Gear", .38, .2))
    for k, ends in (("Extend", (1, 0)), ("Retract", (0, 1))):
        an += ["[Gear_%s]" % k, "NumberOfSequencesToPlay=3"] + [x for i, (g, _, _) in enumerate(legs, 1) for x in ("Sequence%d=%s_%s" % (i, g, k), "Sequence%d_Model=%s" % (i, g))] + [""]
        for g, out, folded in legs:
            an += ["[%s_%s]" % (g, k), "NumberOfSteps=2"]
            for q, up in enumerate(ends, 1): an += ["Time%d=%d" % (q, 4 * (q - 1)), "RotationX%d=%d" % (q, 90 * up), "PositionX%d=%.5f" % (q, BIG * (folded if up else out) / 70), "PositionY%d=%.5f" % (q, BIG * (.06 if up else -.15) / 70), "Smoothness%d=EaseInOut" % q]
            an += [""]
    open(os.path.join(MOD, "animations", "animations_%s.ini" % n), "w", newline="\r\n").write("\n".join(an))


if __name__ == "__main__":
    parts, img = build(), paint()
    for k, m in parts.items(): m.v = m.v if k == "AMRAAM" else [tuple(BIG * c for c in p) for p in m.v]
    files(parts, img); tex = np.asarray(img)[..., :3]; g = [parts["Fuselage"].group(tex)]
    render.render(g, 90, 0, 1000, ss=3, exposure=1.18).save(os.path.join(MOD, "ui", "profiles", UNIT_NAME + ".png"), optimize=True); print(len(parts["Fuselage"].f), "faces")
    if len(sys.argv) > 1:
        g = g + [parts["AMRAAM"].moved(np.array((x, -.52, -.37))).group(tex) for x in (-1.6, 1.6)]; gear = g + [parts["Nose_Gear"].moved(BIG * np.array((0, -.15, .68))).group(tex)] + [parts["Main_Gear"].moved(BIG * np.array((x, -.15, -.85))).group(tex) for x in (-.38, .38)]; ims = [render.render(q, y, p, 800, ss=2, exposure=1.2, background=(70, 96, 120, 255)).convert("RGB") for q, y, p in ((gear, 30, 14), (g, 215, 35), (gear, 90, 0), (g, 60, -50))]
        o = Image.new("RGB", (1600, max(ims[0].height, ims[1].height) + max(ims[2].height, ims[3].height)), (70, 96, 120)); h = max(ims[0].height, ims[1].height); [o.paste(i, p) for i, p in zip(ims, ((0, 0), (800, 0), (0, h), (800, h)))]; o.save(sys.argv[1])
