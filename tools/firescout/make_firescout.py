"""Builds the US Navy's MQ-8B and MQ-8C Fire Scout uncrewed helicopters: python make_firescout.py [folder for pictures]

Our own models after the Navy's B/C comparison sheet, the Wikipedia drawing of the C and photographs. MQ-8B: 7.0 m body, 8.4 m rotor. MQ-8C: a Bell 407 without cabin windows, 10.7 m rotor.
Effects, systems and layout come from the installed MH-60S file (3390330875), the flying numbers from the game's own MD 500, radars and rockets from installed mods: no new figures.
Weapons: the B carried two three-tube launchers of guided 70 mm rockets (APKWS); the C can lift two seven-tube ones but never went to sea with them.
Axes: x = right, y = up, z = nose, metres from a point under the rotor mast, 1.4 m (B) or 1.6 m (C) above the ground.
"""
import math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [os.path.join(HERE, "..", "ships"), os.path.join(HERE, "..", "c17")]
import render, shipkit as S
from shipkit import Mesh, Ini, at, MOD
WS = "D:/SteamLibrary/steamapps/workshop/content/1286220/3390330875/"; GAME = "D:/SteamLibrary/steamapps/common/Sea Power/Sea Power_Data/StreamingAssets/original/"
MADE = "Pacific 2027 add-on. Written by tools/firescout/make_firescout.py: change it there, not here."
W, H, K = 2048, 2560, 170.0
ROW = {"left": 330, "right": 930, "top": 1240, "low": 1560}                      # the line y = 0 (sides) or x = 0 (from above and below)
FLAT = {k: (60 + 110 * i, 2450) for i, k in enumerate(("dark", "metal", "white", "grey", "red", "glass", "coal"))}
TOPZ = 3.4
def uv(view, p):
    if view in FLAT: x, y = FLAT[view]
    else: x, y = (TOPZ - p[2]) * K + 20, ROW[view] + (-p[1] if view in ("left", "right") else abs(p[0])) * K
    return x / W, 1 - y / H
def face(m, pts, out, view=None, normals=None):
    o = np.array(out, float); a = np.abs(o); view = view or (("right" if o[0] > 0 else "left") if a[0] > a[1] * .8 else "top" if o[1] > 0 else "low")
    m.add(pts, out, None, normals, [uv(view, p) for p in pts])
def loft(m, rings, view=None, ends=False):
    R = np.array(rings, float); mid = R.mean(1, keepdims=True); N = np.cross(np.roll(R, -1, 1) - np.roll(R, 1, 1), np.gradient(R, axis=0)); N *= np.sign((N * (R - mid)).sum(2, keepdims=True)); N /= np.maximum(1e-9, np.linalg.norm(N, axis=2, keepdims=True)); n = R.shape[1]
    for i in range(len(R) - 1):
        for j in range(n):
            q = [(i, j), (i, (j + 1) % n), (i + 1, (j + 1) % n), (i + 1, j)]; nn = [tuple(N[a]) for a in q]; face(m, [tuple(R[a]) for a in q], tuple(np.mean(nn, 0)), view, nn)
    if ends:
        for i, j in ((0, 1), (-1, -2)): o = R[i].mean(0) - R[j].mean(0); face(m, [tuple(p) for p in R[i]], tuple(o), view)
def ring(z, w, low, top, e=2.4, n=36, x=0):
    """a section across the body"""
    y, h = (low + top) / 2, (top - low) / 2; return [(x + w * math.copysign(abs(c) ** (2 / e), c), y + h * math.copysign(abs(s) ** (2 / e), s), z) for c, s in ((math.cos(a), math.sin(a)) for a in (2 * math.pi * (k + .5) / n for k in range(n)))]
def flat(y, w, back, front, e=2.4, n=36):
    """a section level with the ground"""
    z, h = (back + front) / 2, (front - back) / 2; return [(p, y, z + h * math.copysign(abs(s) ** (2 / e), s)) for p, s in ((w * math.copysign(abs(math.cos(a)) ** (2 / e), math.cos(a)), math.sin(a)) for a in (2 * math.pi * (k + .5) / n for k in range(n)))]
def tube(m, p, q, r, view="grey", n=10, r2=None):
    p, q = np.array(p, float), np.array(q, float); d = q - p; d /= np.linalg.norm(d); u = np.cross(d, (0, 1, 0) if abs(d[1]) < .9 else (1, 0, 0)); u /= np.linalg.norm(u); v = np.cross(d, u); r2 = r if r2 is None else r2
    loft(m, [[tuple(c + rr * (math.cos(a) * u + math.sin(a) * v)) for a in (2 * math.pi * k / n for k in range(n))] for c, rr in ((p, r), (q, r2))], view, True)
def ball(m, c, r, view="grey", n=16):
    loft(m, [[(c[0] + r * math.sin(t) * math.cos(a), c[1] + r * math.cos(t), c[2] + r * math.sin(t) * math.sin(a)) for a in (2 * math.pi * k / n for k in range(n))] for t in (math.pi * (i + .02) / 10.04 * 1.0 for i in range(11))], view)
def plate(m, pts, t, view=None):
    """a thin flat piece: pts all round, t = half thickness as a vector"""
    P, t = [np.array(p, float) for p in pts], np.array(t, float)
    for s in (1, -1): face(m, [tuple(p + s * t) for p in P], tuple(s * t), view)
    c = sum(P) / len(P)
    for a, b in zip(P, P[1:] + P[:1]): face(m, [tuple(a + t), tuple(b + t), tuple(b - t), tuple(a - t)], tuple((a + b) / 2 - c), view or "grey")
def disc(r, upright=False):
    m = Mesh(); q = [(-1, -1), (1, -1), (1, 1), (-1, 1)]; p = [(a * r, b * r, 0) if upright else (a * r, 0, b * r) for a, b in q]
    for s in (1, -1): m.add([tuple(c + (s * .004 if i == (2 if upright else 1) else 0) for i, c in enumerate(v)) for v in p], (0, 0, s) if upright else (0, s, 0), None, None, [((a + 1) / 2, (b + 1) / 2) for a, b in q])
    return m
def rotor(r, chord, blades=4, tips="red", first=45, hub=.16):
    m = Mesh(); tube(m, (0, -.09, 0), (0, .06, 0), hub, "metal", 14); tube(m, (0, .05, 0), (0, .12, 0), hub * .55, "coal", 12)
    for k in range(blades):
        a = math.radians(first + 360 * k / blades); d, s = np.array((math.cos(a), 0, math.sin(a))), np.array((-math.sin(a), 0, math.cos(a))); P = lambda l, w, y=0: tuple(d * l + s * w + np.array((0, y, 0)))
        tube(m, P(hub * .6, 0), P(r * .13, 0), .045, "metal", 8)
        for l0, l1, v in ((r * .12, r * .93, "dark"), (r * .93, r, tips)):
            y = lambda l: .02 - .035 * r * ((l / r) ** 2) * .6
            for up in (1, -1): face(m, [P(l0, -chord / 2, y(l0) + up * .008), P(l1, -chord / 2, y(l1) + up * .008), P(l1, chord / 2, y(l1) + up * .012), P(l0, chord / 2, y(l0) + up * .012)], (0, up, 0), v)
            for w in (-1, 1): face(m, [P(l0, w * chord / 2, y(l0) - .012), P(l1, w * chord / 2, y(l1) - .012), P(l1, w * chord / 2, y(l1) + .012), P(l0, w * chord / 2, y(l0) + .012)], tuple(w * s), v)
    return m
def tail_rotor(r, chord, blades=2):
    m = Mesh(); tube(m, (0, 0, -.07), (0, 0, .07), .06, "metal")
    for k in range(blades):
        a = 2 * math.pi * k / blades + .6; d, s = np.array((math.cos(a), math.sin(a), 0)), np.array((-math.sin(a), math.cos(a), 0))
        for l0, l1, v in ((.05, r * .55, "dark"), (r * .55, r * .78, "white"), (r * .78, r, "red")): plate(m, [tuple(d * l0 - s * chord / 2), tuple(d * l1 - s * chord / 2), tuple(d * l1 + s * chord / 2), tuple(d * l0 + s * chord / 2)], (0, 0, .01), v)
    return m
def pod(tubes):
    """a launcher of 70 mm rockets, 1.65 m long, middle at 0"""
    m = Mesh(); r = .045; spots = [(0, .05), (-.048, -.035), (.048, -.035)] if tubes == 3 else [(.09 * math.cos(math.pi * k / 3), .09 * math.sin(math.pi * k / 3)) for k in range(6)] + [(0, 0)]
    if tubes == 7: tube(m, (0, 0, -.75), (0, 0, .75), .137, "white", 20)
    for x, y in spots:
        if tubes == 3: tube(m, (x, y, -.82), (x, y, .82), r, "white", 12)
        tube(m, (x, y, .74), (x, y, .83 if tubes == 3 else .758), .036, "dark", 12)
    for z in (-.35, .35): tube(m, (0, .05, z), (0, .16, z), .035, "grey", 8)
    return m, spots


def model_b():
    b = Mesh(); G = 1.4; h = lambda v: v - G
    loft(b, [ring(z, w, h(lo), h(hi), e) for z, w, lo, hi, e in ((2.17, .02, 1.03, 1.07, 2), (2.12, .12, .93, 1.17, 2), (2.02, .22, .83, 1.29, 2.1), (1.85, .33, .73, 1.42, 2.2), (1.6, .45, .65, 1.53, 2.3), (1.25, .56, .585, 1.62, 2.4), (.8, .64, .55, 1.69, 2.4), (.2, .67, .53, 1.72, 2.4), (-.4, .665, .55, 1.75, 2.4),
        (-.9, .61, .62, 1.79, 2.3), (-1.5, .48, .8, 1.82, 2.2), (-2.1, .345, 1.05, 1.84, 2.1), (-2.7, .23, 1.31, 1.855, 2), (-3.3, .15, 1.53, 1.855, 2), (-3.9, .11, 1.62, 1.84, 2))], ends=True)
    loft(b, [ring(-3.88, .075, h(1.65), h(1.80), 2), ring(-4.9, .065, h(1.70), h(1.83), 2)], "coal", True)                        # the bare tail boom
    loft(b, [flat(h(y), w, z0, z1, 2.8) for y, w, z0, z1 in ((1.45, .56, -1.15, 1.02), (1.62, .47, -1.05, .92), (1.8, .42, -.99, .84), (2.1, .39, -.93, .72), (2.35, .375, -.88, .62), (2.47, .35, -.85, .56), (2.51, .3, -.78, .48))], ends=True)     # the tower round the mast
    tube(b, (0, h(2.45), 0), (0, h(2.82), 0), .07, "metal")
    for a in (0, 2.1, 4.2): tube(b, (.13 * math.cos(a), h(2.45), .13 * math.sin(a)), (.12 * math.cos(a), h(2.78), .12 * math.sin(a)), .015, "metal", 6)
    # tail: a swept fin above and below the boom with a stub on its top, small canted fins under the body
    plate(b, [(0, h(1.72), -4.45), (0, h(3.0), -4.72), (0, h(3.0), -4.98), (0, h(1.9), -4.86), (0, h(1.18), -4.98), (0, h(1.2), -4.76)], (.018, 0, 0)); plate(b, [(.05, h(3.0), -4.68), (-1.0, h(3.0), -4.74), (-1.0, h(3.0), -5.05), (.05, h(3.0), -5.02)], (0, .014, 0)); plate(b, [(-1.0, h(2.9), -4.7), (-1.0, h(3.1), -4.7), (-1.0, h(3.1), -5.08), (-1.0, h(2.9), -5.08)], (.01, 0, 0))
    tube(b, (0, h(1.76), -4.75), (.24, h(1.76), -4.75), .05, "metal")
    for s in (1, -1): plate(b, [(s * .14, h(1.52), -3.0), (s * .3, h(1.12), -3.2), (s * .3, h(1.12), -3.45), (s * .14, h(1.56), -3.35)], (.014, .006, 0))
    # skids, stub wings
    for s in (1, -1):
        tube(b, (s * .93, h(.05), -.95), (s * .93, h(.05), 1.1), .035, "coal"); tube(b, (s * .93, h(.05), 1.1), (s * .93, h(.17), 1.3), .035, "coal")
        for z in (-.6, .65): tube(b, (s * .4, h(.66), z), (s * .93, h(.05), z), .032, "coal")
        plate(b, [(s * .5, h(.86), .34), (s * 1.2, h(.86), .3), (s * 1.2, h(.86), -.42), (s * .5, h(.86), -.5)], (0, .03, 0)); plate(b, [(s * 1.2, h(.8), .34), (s * 1.2, h(.92), .34), (s * 1.2, h(.92), -.46), (s * 1.2, h(.8), -.46)], (.016, 0, 0))
    # sensors: the ball under the nose, the radar's dome under the belly, aerials
    tube(b, (0, h(.82), 1.72), (0, h(.62), 1.72), .13, "grey", 14); ball(b, (0, h(.56), 1.72), .175); tube(b, (0, h(.54), 1.86), (0, h(.53), 1.9), .07, "glass", 12)
    loft(b, [flat(h(y), r, -.1 - r, -.1 + r, 2) for y, r in ((.56, .3), (.45, .3), (.38, .26), (.35, .15))], "white", True)
    for z, y, s in ((1.2, 1.6, 1), (-1.55, 1.8, 1), (-1.9, .97, -1), (1.05, .6, -1)): plate(b, [(0, h(y), z + .1), (0, h(y + s * .3), z + .03), (0, h(y + s * .3), z - .1), (0, h(y), z - .13)], (.012, 0, 0), "white")
    for s in (1, -1): tube(b, (s * .3, h(1.66), -1.35), (s * .42, h(1.8), -1.6), .07, "dark", 10)
    return b, dict(ground=-G, mast=(0, h(2.85), 0), tail=(.28, h(1.76), -4.75), r=4.2, tail_r=.72, chord=.24, pods=[(s * 1.17, h(.67), .1) for s in (-1, 1)])


def model_c():
    b = Mesh(); G = 1.6; Y = lambda py: (742 - py) / 56 - G; Z = lambda px: (306 - px) / 56
    loft(b, [ring(Z(px), w, Y(lo), Y(hi), e) for px, w, lo, hi, e in ((143, .03, 684.5, 682.5, 2), (147, .16, 688, 676, 2.2), (158, .29, 692, 670, 2.4), (172, .4, 696, 663, 2.6), (188, .5, 699, 648, 2.8), (204, .59, 701.5, 634, 3), (222, .66, 703, 625.5, 3.1), (245, .7, 704, 620, 3.2), (285, .71, 704, 617, 3.2), (330, .71, 703, 615, 3.2), (370, .69, 700, 614, 3),
        (400, .6, 695, 613, 2.8), (425, .47, 688, 612, 2.6), (445, .35, 674, 612, 2.4), (460, .25, 657, 613, 2.2), (470, .19, 647, 615, 2), (580, .145, 634, 609.5, 2), (690, .105, 621.5, 602.5, 2), (712, .03, 612, 604, 2))], ends=True)
    loft(b, [ring(Z(px), w, Y(628), Y(hi), 3) for px, w, hi in ((237, .2, 622), (247, .3, 612), (262, .35, 604), (285, .4, 600), (310, .43, 594), (335, .44, 591.5), (365, .44, 594), (400, .41, 597), (435, .33, 602), (455, .24, 607), (464, .16, 612))], ends=True)
    loft(b, [flat(Y(y), w, Z(p1), Z(p0), 2.6) for y, w, p0, p1 in ((602, .33, 282, 334), (594, .3, 286, 328), (590, .28, 290, 324))], ends=True)
    tube(b, (0, Y(592), 0), (0, Y(552), 0), .07, "metal")
    for a in (.5, 2.6, 4.7): tube(b, (.2 * math.cos(a), Y(592), .2 * math.sin(a)), (.16 * math.cos(a), Y(554), .16 * math.sin(a)), .02, "metal", 6)
    # fin, tail plane with end plates, tail skid
    plate(b, [(0, Y(605), Z(690)), (0, Y(543), Z(715)), (0, Y(541.5), Z(736)), (0, Y(600), Z(722)), (0, Y(612), Z(722)), (0, Y(659), Z(729)), (0, Y(662), Z(710)), (0, Y(619), Z(687))], (.03, 0, 0))
    plate(b, [(-1.2, Y(618), Z(566)), (1.2, Y(618), Z(566)), (1.2, Y(618), Z(594)), (-1.2, Y(618), Z(594))], (0, .025, 0)); tube(b, (0, Y(660), Z(722)), (0, Y(664), Z(742)), .015, "coal", 6)
    for s in (1, -1): plate(b, [(s * 1.2, Y(618), Z(562)), (s * 1.2, Y(595), Z(580)), (s * 1.2, Y(595), Z(595)), (s * 1.2, Y(616), Z(586)), (s * 1.2, Y(645), Z(601)), (s * 1.2, Y(646), Z(583))], (.016, 0, 0))
    tube(b, (0, Y(607), Z(700)), (-.3, Y(607), Z(700)), .06, "metal")
    for s in (1, -1):
        tube(b, (s * 1.15, Y(739), Z(381)), (s * 1.15, Y(739), Z(226)), .045, "grey"); tube(b, (s * 1.15, Y(739), Z(226)), (s * 1.15, Y(731), Z(212)), .045, "grey")
        for px in (255, 368): tube(b, (s * .45, Y(702), Z(px)), (s * .95, Y(712), Z(px)), .04, "grey"); tube(b, (s * .95, Y(712), Z(px)), (s * 1.15, Y(738), Z(px)), .04, "grey")
        # engine: louvres and the hot pipe
        for k in range(5): plate(b, [(s * .445, Y(603), Z(372 + 11 * k)), (s * .445, Y(611), Z(372 + 11 * k)), (s * .445, Y(611), Z(380 + 11 * k)), (s * .445, Y(603), Z(380 + 11 * k))], (.006, 0, 0), "coal")
    tube(b, (0, Y(598), Z(368)), (0, Y(585), Z(374)), .1, "metal", 12); tube(b, (0, Y(585), Z(374)), (0, Y(580), Z(383)), .1, "dark", 12)
    # sensors: ball under the nose and the small box on it, aerials; the ZPY-8 radar's flat panels lie in the skin
    tube(b, (0, Y(688), Z(154)), (0, Y(697), Z(154)), .17, "grey", 14); ball(b, (0, Y(703), Z(154)), .2); tube(b, (0, Y(703), Z(144)), (0, Y(703), Z(141.5)), .085, "glass", 12)
    tube(b, (0, Y(672), Z(158)), (0, Y(660), Z(158)), .13, "white", 12); ball(b, (0, Y(659), Z(158)), .1, "white", 12)
    for px, y0, y1 in ((266, 604, 581), (200, 700, 720), (398, 694, 712)): plate(b, [(0, Y(y0), Z(px - 4)), (0, Y(y1), Z(px - 4)), (0, Y(y1), Z(px + 5)), (0, Y(y0), Z(px + 5))], (.015, 0, 0), "white")
    tube(b, (0, Y(684), Z(432)), (0, Y(704), Z(432)), .09, "white", 12)
    for s in (1, -1): tube(b, (s * .6, Y(698), Z(312)), (s * 1.0, Y(698), Z(312)), .035, "grey")                                 # pylons for the rocket launchers
    return b, dict(ground=-G, mast=(0, Y(548), 0), tail=(-.34, Y(607), Z(700)), r=5.35, tail_r=.84, chord=.27, pods=[(s * 1.0, Y(698) - .17, Z(312)) for s in (-1, 1)])


def paint(kind):
    rng = np.random.default_rng(8 + kind); body, seam, word = (147, 153, 157), (120, 126, 130), (92, 98, 103); im = Image.new("RGB", (W, H), body); d = ImageDraw.Draw(im); f = lambda n: ImageFont.truetype("arialbd.ttf", n)
    d.rectangle((0, ROW["low"] - 5, W, ROW["low"] + 300), fill=(138, 144, 148)); X = lambda z: (TOPZ - z) * K + 20
    def text(v, t, z, y, size, c=word):
        w = int(d.textlength(t, font=f(size))) + 4; m = Image.new("L", (w, size + 10)); ImageDraw.Draw(m).text((2, 0), t, font=f(size), fill=255)
        if v == "right": m = m.transpose(Image.FLIP_LEFT_RIGHT)
        im.paste(c, (int(X(z) - w / 2), int(ROW[v] - y * K - size / 2)), m)
    def star(v, z, y, r):
        x, q = X(z), ROW[v] - y * K; d.rectangle((x - 1.9 * r, q - r * .3, x + 1.9 * r, q + r * .3), outline=word, width=3); d.ellipse((x - r, q - r, x + r, q + r), fill=word); d.polygon([(x + r * .95 * (1 if k % 2 == 0 else .4) * math.sin(k * math.pi / 5), q - r * .95 * (1 if k % 2 == 0 else .4) * math.cos(k * math.pi / 5)) for k in range(10)], fill=body)
    for v in ("left", "right"):
        P = lambda *p, w=2: d.line([(X(z), ROW[v] - y * K) for z, y in p], fill=seam, width=w)
        if kind == 0:
            for z in (1.6, 1.0, .35, -.4, -.95, -1.6, -2.4, -3.2): P((z, .45), (z, -.9))
            P((1.9, -.35), (-1.2, -.3)); P((1.0, .1), (-3.0, .2)); d.rectangle((X(.25), ROW[v] - .05 * K, X(-.3), ROW[v] + .28 * K), outline=seam, width=2)
            for z in np.arange(-1.08, -1.4, -.06): P((z, .2), (z, -.12), w=4)
            text(v, "NAVY", -.12, .78, 48); star(v, .62, -.02, 34); text(v, "168", -2.2, .13, 26)
        else:
            P((2.3, -.35), (1.6, -.7), (1.0, -.88)); P((1.75, .48), (1.35, -.75), (.8, -.78), (.92, .5), (1.75, .48)); P((.55, .5), (.75, -.78), (-.75, -.72), (-1.05, -.5), (-1.05, .5), (.55, .5)); P((2.6, .62), (-1.5, .62))
            for z, y in ((1.0, -.1), (-.75, -.1)): d.rectangle((X(z), ROW[v] - y * K, X(z - .1), ROW[v] - (y - .05) * K), fill=(70, 74, 78))
            star(v, -1.75, -.15, 34); text(v, "NAVY", -4.0, .62, 36); text(v, "8455", .45, .83, 24)
            for z in (-3.2, -5.4): P((z, .8), (z, .3))
    for v in ("top", "low"):
        for z in ((1.6, .9, .3, -.5, -1.4, -2.3) if kind == 0 else (2.2, 1.6, .7, -.4, -1.4, -2.3)): d.line((X(z), ROW[v] - 4, X(z), ROW[v] + .75 * K), fill=seam, width=2)
    if kind == 1:
        for v, z in (("left", 2.2), ("right", 2.2)): d.rectangle((X(z), ROW[v] + .45 * K, X(z - .35), ROW[v] + .68 * K), fill=(160, 165, 168), outline=seam, width=2)
    a = np.asarray(im).astype(float); blot = np.asarray(Image.fromarray((rng.random((60, 48)) * 255).astype(np.uint8)).resize((W, H), Image.BICUBIC), float) / 255 - .5; a += (blot * 8 + rng.normal(0, 1.5, (H, W)))[..., None]
    im = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8)); d = ImageDraw.Draw(im); colours = dict(dark=(28, 29, 30), metal=(88, 90, 91), white=(186, 189, 190), grey=(128, 134, 138), red=(142, 38, 34), glass=(22, 28, 36), coal=(62, 65, 68))
    for k, (x, y) in FLAT.items(): d.rectangle((x - 40, y - 40, x + 40, y + 40), fill=colours[k])
    return im.convert("RGBA")


UNITS = [("usn_mq-8b", model_b, "MQ-8B Fire Scout", 3, "RDR-1300"), ("usn_mq-8c", model_c, "MQ-8C Fire Scout", 7, "eu_Seaspray")]
def make(kind, pictures=None):
    n, model, name, tubes, radar = UNITS[kind]; body, g = model(); img = paint(kind); rel = "assets/models/aircraft/%s/" % n; folder = os.path.join(MOD, *rel.strip("/").split("/")); os.makedirs(folder, exist_ok=True); launcher, spots = pod(tubes)
    parts = dict(Fuselage=body, Rotor_Hub=rotor(g["r"], g["chord"]), Rotor_Disc=disc(g["r"] * 1.02), Tail_Prop=tail_rotor(g["tail_r"], .13), Tail_Disc=disc(g["tail_r"] * 1.05, True), Launcher=launcher)
    img.save(os.path.join(folder, n + "_tx.png"), optimize=True); Image.new("RGBA", (64, 64), (24, 24, 24, 70)).save(os.path.join(folder, n + "_spec.png")); Image.new("RGB", (16, 16), (128, 128, 255)).save(os.path.join(folder, n + "_nm.png"))
    open(os.path.join(folder, n + "_mat.ini"), "w", newline="\n").write("[Shader]\nPath=Marmoset/Bumped Specular IBL\n\n[Textures]\n_MainTex=%s\n_SpecTex=%s\n_BumpMap=%s\n" % tuple(rel + n + s for s in ("_tx.png", "_spec.png", "_nm.png"))); S.write_obj(os.path.join(folder, n + ".obj"), name, list(parts.items()))
    ini = Ini(WS + "aircraft/usn_mh-60s.ini"); own = dict(ResourcesMaterialFolder=rel, Material=n + "_mat.ini")
    keep = ("General", "OpticalView", "AI", "Physics", "SensorData", "FlightControls", "RudderSystem", "SensorSystems", "SensorSystem2", "SensorSystem3", "SensorSystem4", "SensorSystem5", "WeaponSystem2", "WeaponMagazineChaff", "Particles", "Hover", "Foam", "Sounds")
    ini.drop(*[k for k in ini.s if k not in keep]); md = Ini(GAME + "aircraft/iaf_md500.ini"); ini.s["Physics"] = dict(md.s["Physics"], TransportCapacity="0"); ini.s["SensorData"] = dict(md.s["SensorData"]); ini.s["Sounds"] = dict(md.s["Sounds"])
    ini.set("General", GroundPivot=at(0, g["ground"], 0), DefaultCameraDistance=.7, MinCameraDistanceForeAft=.2, MinCameraDistanceBroadside=.2, Length=7 if kind == 0 else 10.6); ini.set("AI", clear=True, Role="Recon,Targeting", UnitScoreValue=3)
    fc = {k: v for k, v in ini.s["FlightControls"].items() if not k.startswith("Rotor3") and "Blade" not in k}; ini.s["FlightControls"] = fc; ini.set("FlightControls", NumberOfRotors=2, Rotor1_NumberOfBlades=0, Rotor2_DiscModel="Tail_Rotor_Disc", Rotor1_RPM=413); ini.set("RudderSystem", YawRudder="Tail_Rotor_Disc")
    ini.s["SensorSystem1"] = dict(ini.s.pop("SensorSystem2"), MountPosition=at(0, g["ground"] + .6, 1.8 if kind == 0 else 2.7)); ini.s["SensorSystem2"] = ini.s.pop("SensorSystem3"); ini.s["SensorSystem3"] = ini.s.pop("SensorSystem4"); ini.s["SensorSystem4"] = ini.s.pop("SensorSystem5")
    ini.set("SensorSystem5", clear=True, Type="Radar", SystemName=radar, Mount="Dummy", MountPosition=at(0, g["ground"] + .4, 0), ModuleType="Sensor"); ini.set("SensorSystems", clear=True, NumberOfSensorSystems=5)
    ini.set("WeaponSystems", clear=True, NumberOfWeaponSystems=2, AvailableLoadouts="Default,AntiShip"); ammo = "usn_apkws_%d" % tubes
    ini.set("WeaponSystem1", clear=True, Type="Hardpoint", SystemName="Hardpoint", AssociatedSensors="SensorSystem1,SensorSystem3", NumberOfStations=2, FiringArcs="-15,15", ModuleType="Weapon", **{"Station%d" % i: at(*p) for i, p in enumerate(g["pods"], 1)})
    ini.set("WeaponSystem1Empty", clear=True, ReadyUpTime=15, CoolDownTime=30); ini.set("WeaponSystem1Default", clear=True, ReadyUpTime=15, CoolDownTime=30); ini.set("WeaponSystem1AntiShip", clear=True, ReadyUpTime=15, CoolDownTime=30, Station1=ammo, Station2=ammo)
    ini.set("Models", clear=True, ResourcesFolder=rel, ResourcesRoot=n + ".obj", ResourcesMesh="Fuselage", ResourcesMaterialFolder=rel, ResourcesMaterial=n + "_mat.ini", NumberOfDamageModels=0); blur = dict(ResourcesMaterialFolder="assets/models/aircraft/usn_mh-60s/", Material="mh-60s_rotor_blur_mat.ini")
    subs = dict(Swashplate=dict(Position=at(*g["mast"]), Rotation="0,0,0"), Rotor_Hub=dict(own, Mesh="Rotor_Hub", Parent="Swashplate", Position="0,0,0", Rotation="0,0,0"), Rotor_Disc=dict(blur, Mesh="Rotor_Disc", Parent="Swashplate", Position="0,0.0003,0", Rotation="0,0,0"),
                Tail_Prop=dict(own, Mesh="Tail_Prop", Position=at(*g["tail"]), Rotation="0,90,0"), Tail_Rotor_Disc=dict(blur, Mesh="Tail_Disc", Position=at(*g["tail"]), Rotation="0,90,0"))
    ini.set("Submodels", clear=True, **{"SubModel%d" % i: k for i, k in enumerate(subs, 1)}); [ini.set(k, clear=True, **v) for k, v in subs.items()]
    L = 3.6 if kind == 0 else 5.0; ini.set("Colliders", clear=True, NumberOfMeshColliders=0, NumberOfColliders=2, Collider1="coll_body", Collider2="coll_tail"); ini.set("coll_body", clear=True, Collider="Box", Position=at(0, -.1, .3), Rotation="0,0,0", Scale=at(1.3, 1.5, L)); ini.set("coll_tail", clear=True, Collider="Box", Position=at(0, .35, -3.6), Rotation="0,0,0", Scale=at(.3, .5, 4))
    ini.write(os.path.join(MOD, "aircraft", n + ".ini"), MADE + "\n%s, the US Navy's uncrewed scout helicopter: our own model. Systems of the installed MH-60S, flying as the game's MD 500, radar %s. AntiShip: two %d-tube launchers of guided 70 mm rockets." % (name, radar, tubes))
    sq = ["# " + MADE, "[General]", "NumberOfSquadrons=1", ""]
    for k in ("Default", "Squadron1"): sq += ["[%s]" % k, "Nation=US", "ServiceDate=2009|2060" if kind == 0 else "ServiceDate=2019|2060", "ResourcesLiveryFolder=" + rel, "LiveryTexture=%s_tx.png" % n, "SpecularTexture=%s_spec.png" % n, ""]
    open(os.path.join(MOD, "aircraft", n + "_squadrons.ini"), "w", newline="\r\n").write("\n".join(sq))
    al = ["#!alias ammunition/usn_lau-68_apkws.ini", "", "# %s The installed seven-tube launcher of guided 70 mm rockets with our own model%s." % (MADE, " and three tubes, as the MQ-8B carried it" if tubes == 3 else ""), "[Ammunition]", "NumberOfAttachments=%d" % tubes] + ["AttachmentPosition%d=%s" % (i, at(x, y, 0)) for i, (x, y) in enumerate(spots, 1)]
    al += ["", "[Models]", "ResourcesFolder=" + rel, "ResourcesRoot=%s.obj" % n, "ResourcesMesh=Launcher", "ResourcesMaterialFolder=" + rel, "ResourcesMaterial=%s_mat.ini" % n, ""]; open(os.path.join(MOD, "ammunition", ammo + ".ini"), "w", newline="\r\n").write("\n".join(al))
    tex = np.asarray(img)[..., :3]; G = lambda armed: [body.group(tex), parts["Rotor_Hub"].moved(np.array(g["mast"])).group(tex)] + ([launcher.moved(np.array(p)).group(tex) for p in g["pods"]] if armed else [])
    tp = tail_rotor(g["tail_r"], .13); tp.v = [(z, y, -x) for x, y, z in tp.v]; tp.vn = [(z, y, -x) for x, y, z in tp.vn]; tail = tp.moved(np.array(g["tail"])).group(tex)
    render.render(G(False) + [tail], 90, 0, 1000, ss=3, exposure=1.18).save(os.path.join(MOD, "ui", "profiles", n + ".png"), optimize=True); print(n, len(body.f), "faces")
    if pictures:
        ims = [render.render(G(True) + [tail], y, p, 900, ss=2, exposure=1.15, background=(70, 96, 120, 255)).convert("RGB") for y, p in ((-90, 0), (35, 12), (0, 2), (215, 25))]; w = [max(ims[i].height for i in r) for r in ((0, 1), (2, 3))]; o = Image.new("RGB", (1800, sum(w)), (70, 96, 120))
        for i, p in zip(ims, ((0, 0), (900, 0), (0, w[0]), (900, w[0]))): o.paste(i, p)
        o.save(os.path.join(pictures, n + ".jpg"), quality=90)


if __name__ == "__main__":
    from multiprocessing import Pool
    with Pool(2) as p: p.starmap(make, [(k, sys.argv[1] if len(sys.argv) > 1 else None) for k in (0, 1)])
