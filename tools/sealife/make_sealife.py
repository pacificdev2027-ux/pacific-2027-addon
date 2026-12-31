"""Sea life, our own models: python make_sealife.py [folder for pictures]

Sperm whale, orca, dolphin, shark, fish (a part of a school), gull and frigatebird, drawn after their published lengths and shapes. Each is a set of
poses of one beat of the tail or the wings ("pose_00"...), which src/Battle/SeaLife.cs shows in turn; birds have a "glide" too.
Units the game knows (biologic/*.ini) come from its own humpback whale file. Axes: x = right, y = up, z = nose, metres.
"""
import json, math, os, sys
import numpy as np
from PIL import Image, ImageFilter
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [os.path.join(HERE, "..", "ships"), os.path.join(HERE, "..", "c17")]
import render
from shipkit import Ini, at, MOD, UNIT
GAME = "D:/SteamLibrary/steamapps/common/Sea Power/Sea Power_Data/StreamingAssets/original/"
MADE = "Pacific 2027 add-on. Written by tools/sealife/make_sealife.py: change it there, not here."
FRAMES, TW, TH, FIN = 12, 1024, 512, 0.8          # the skin: body = the upper 80 % (along x: nose to tail, down: back to belly), fins below it


class Shape:
    def __init__(self): self.v, self.n, self.t, self.f = [], [], [], []
    def grid(self, P, T, close=True):
        """P: rows x columns x 3; a closed skin when close"""
        P, T = np.array(P, float), np.array(T, float); r, c = P.shape[:2]; base = sum(len(x) for x in self.v)
        du = np.roll(P, -1, 1) - np.roll(P, 1, 1) if close else np.gradient(P, axis=1); dv = np.gradient(P, axis=0); N = np.cross(du, dv)
        mid = P.mean(1, keepdims=True); s = np.sign(((P - mid) * N).sum(2).sum()) or 1; N *= s; N /= np.maximum(1e-9, np.linalg.norm(N, axis=2, keepdims=True))
        self.v.append(P.reshape(-1, 3)); self.n.append(N.reshape(-1, 3)); self.t.append(T.reshape(-1, 2)); q = []
        for i in range(r - 1):
            for j in range(c if close else c - 1):
                a, b = i * c + j, i * c + (j + 1) % c; k = [a, b, b + c, a + c]; g = np.cross(P.reshape(-1, 3)[k[2]] - P.reshape(-1, 3)[k[0]], P.reshape(-1, 3)[k[3]] - P.reshape(-1, 3)[k[1]])
                if (g * N.reshape(-1, 3)[k].sum(0)).sum() < 0: k.reverse()                 # wound as in the other models: seen from outside
                q += [(k[0], k[1], k[2]), (k[0], k[2], k[3])]
        self.f.append(np.array(q) + base)
    def done(self): return np.concatenate(self.v), np.concatenate(self.n), np.concatenate(self.t), np.concatenate(self.f)


def curve(pts, s):
    """a smooth line through (place, value) points"""
    x, y = np.array(pts, float).T; m = np.gradient(y, x); i = np.clip(np.searchsorted(x, s) - 1, 0, len(x) - 2); h = x[i + 1] - x[i]; t = (s - x[i]) / h
    return (2 * t**3 - 3 * t**2 + 1) * y[i] + (t**3 - 2 * t**2 + t) * h * m[i] + (3 * t**2 - 2 * t**3) * y[i + 1] + (t**3 - t**2) * h * m[i + 1]
def body(sh, L, table, rows=34, cols=20, e=2.0, nose=.5):
    """table: (place from the nose 0..1, half width, top, bottom) in parts of the length"""
    s = np.concatenate(([0], (1 - np.cos(np.linspace(0.12, math.pi, rows - 1))) / 2)); T = np.array(table); w, top, low = (curve(T[:, [0, k]], s) for k in (1, 2, 3)); w = np.maximum(w, .0008)
    P, U = [], []
    for i, q in enumerate(s):
        mid, h = (top[i] + low[i]) / 2, max(.0008, (top[i] - low[i]) / 2); row, uu = [], []
        for k in range(cols):
            a = 2 * math.pi * k / cols; c, d = math.sin(a), math.cos(a)
            row.append((L * w[i] * math.copysign(abs(c) ** (2 / e), c), L * (mid + h * math.copysign(abs(d) ** (2 / e), d)), L * (nose - q))); uu.append((q, 1 - FIN * (min(a, 2 * math.pi - a) / math.pi * .96 + .02)))
        P.append(row); U.append(uu)
    m = np.mean(P[0], 0); P.insert(0, [tuple(m + (np.array(q) - m) * .02 + (0, 0, L * .004)) for q in P[0]]); U.insert(0, U[0])          # a closed nose
    sh.grid(P, U)
def fin(sh, root, out, back, chord, tip, sweep, thick, colour, rows=7, curl=0.0, droop=(0, 0, 0), end=.55):
    """root: the front of the foot; out: the way and length it stands out; back: unit vector to the tail; chords at foot and tip, sweep = how far the tip lies behind"""
    root, out, back, droop = (np.array(q, float) for q in (root, out, back, droop)); flat = np.cross(out / np.linalg.norm(out), back); P, U = [], []
    for i in range(rows):
        q = i / (rows - 1); c = chord + (tip - chord) * q ** (1 + curl); c *= 1 if i < rows - 1 else end; front = root + out * q + back * (sweep * q ** (1.25 + curl)) + droop * q * q; row = []
        for x, y in ((0, 0), (.12, .7), (.35, 1), (.7, .6), (1, 0), (.7, -.6), (.35, -1), (.12, -.7)): row.append(front + back * c * x + flat * thick * y * (1 - .75 * q))
        P.append(row); U.append([(colour, .02 + .15 * (1 - q))] * 8)
    sh.grid(P, U)
FINS = {"a": .06, "b": .19, "c": .31, "d": .44, "e": .56, "f": .69}


def noise(seed, blur, amount):
    r = np.random.default_rng(seed); n = np.asarray(Image.fromarray((r.random((TH, TW)) * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(blur)), float); n -= n.mean(); return n / max(1e-6, n.std()) * amount
def skin(paint, fins, seed, rough=3.0):
    """paint(s, a) -> colour; s = nose 0 .. tail 1, a = back 0 .. belly 1"""
    y, x = np.mgrid[0:TH, 0:TW]; s, a = (x + .5) / TW, np.clip(((y + .5) / TH / FIN - .02) / .96, 0, 1); img = np.zeros((TH, TW, 3)); img[:] = paint(s, a); row = int(TH * (FIN + .005))
    for i, c in enumerate(fins): img[row:, int(TW * i / 8):int(TW * (i + 1) / 8)] = c
    img += noise(seed, 2.2, rough)[..., None] + noise(seed + 1, 14, rough)[..., None]; return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8))
def mix(a, b, t): t = np.clip(t, 0, 1)[..., None]; return np.array(a, float) * (1 - t) + np.array(b, float) * t
def spot(img, s, a, x, y, rx, ry, colour, soft=.25): return img + (np.array(colour, float) - img) * np.clip((1 - np.hypot((s - x) / rx, (a - y) / ry)) / soft, 0, 1)[..., None]


def dolphin():
    sh, L = Shape(), 2.7
    body(sh, L, [(0, .003, .002, -.012), (.03, .015, .012, -.018), (.075, .019, .017, -.022), (.10, .034, .042, -.035), (.16, .056, .068, -.055), (.28, .078, .086, -.080), (.42, .082, .086, -.084), (.58, .062, .068, -.066), (.74, .032, .046, -.042), (.88, .012, .026, -.022), (.955, .008, .010, -.012), (1, .001, .002, -.004)])
    fin(sh, (0, .205, .16), (0, .27, 0), (0, 0, -1), .36, .06, .30, .02, FINS["a"], curl=.4)
    for x in (1, -1): fin(sh, (x * .17, -.10, .62), (x * .30, -.16, 0), (0, 0, -1), .17, .05, .20, .014, FINS["a"]); fin(sh, (x * .005, .005, -1.17), (x * .33, 0, 0), (0, 0, -1), .17, .03, .17, .016, FINS["a"], curl=.3)
    def paint(s, a):
        i = mix((74, 86, 98), (126, 138, 148), (a - .30) * 5); i = i + (np.array((222, 224, 224)) - i) * np.clip((a - .64 - .06 * np.sin(s * 7)) * 9, 0, 1)[..., None]; i = spot(i, s, a, .13, .52, .012, .028, (16, 18, 20))
        return i + (np.array((52, 60, 70)) - i) * (np.exp(-((a - .60 + (s - .05) * .5) / .012) ** 2) * (s < .115) * .8)[..., None]
    return sh, L, skin(paint, [(66, 77, 88)] * 8, 3, 2)
def orca():
    sh, L = Shape(), 7.4
    body(sh, L, [(0, .005, -.002, -.022), (.03, .038, .026, -.046), (.09, .066, .052, -.066), (.18, .090, .082, -.085), (.32, .108, .104, -.106), (.46, .104, .102, -.108), (.62, .076, .080, -.082), (.78, .037, .050, -.048), (.90, .015, .028, -.026), (.96, .010, .012, -.014), (1, .001, .002, -.004)])
    fin(sh, (0, .70, .72), (0, 1.35, 0), (0, 0, -1), 1.05, .16, .72, .05, FINS["a"], 9, .1)
    for x in (1, -1): fin(sh, (x * .60, -.36, 1.95), (x * .95, -.38, 0), (0, 0, -1), .62, .45, .28, .05, FINS["a"]); fin(sh, (x * .02, .01, -3.18), (x * 1.0, 0, 0), (0, 0, -1), .55, .08, .46, .05, FINS["a"], curl=.3)
    def paint(s, a):
        i = mix((17, 18, 21), (22, 23, 26), a); w = (236, 236, 232); edge = np.clip(.66 + (s - .33) * 1.4, .66, .80) - .34 * np.exp(-((s - .63) / .06) ** 2); edge = np.asarray(edge) + np.clip((s - .72) * 5, 0, 1)
        i = i + (np.array(w) - i) * np.clip((a - edge) * 40, 0, 1)[..., None]; i = spot(i, s, a, .135, .43, .042, .055, w, .2); i = i + (np.array((112, 116, 120)) - i) * (np.exp(-((s - .50) / .045) ** 2) * np.clip((.34 - a) * 6, 0, 1) * .8)[..., None]; return spot(i, s, a, .088, .53, .006, .014, (60, 60, 64))
    return sh, L, skin(paint, [(20, 21, 24)] * 8, 5, 1.5)
def sperm():
    sh, L = Shape(), 15.5
    body(sh, L, [(0, .040, .040, -.030), (.012, .058, .066, -.045), (.06, .070, .083, -.055), (.16, .076, .088, -.064), (.27, .082, .086, -.078), (.40, .086, .084, -.088), (.55, .072, .072, -.078), (.70, .046, .058, -.054), (.84, .022, .034, -.032), (.94, .012, .014, -.016), (1, .001, .003, -.005)], 38, 22, 2.35)
    fin(sh, (0, .92, -1.8), (0, .45, 0), (0, 0, -1), 1.5, .5, .7, .16, FINS["a"])
    for k in range(4): fin(sh, (0, .80 - .17 * k, -3.5 - .75 * k), (0, .22, 0), (0, 0, -1), .55, .2, .2, .08, FINS["a"], 4)
    for x in (1, -1): fin(sh, (x * 1.12, -.62, 3.2), (x * .95, -.55, 0), (0, 0, -1), 1.0, .6, .35, .1, FINS["a"]); fin(sh, (x * .05, 0, -6.6), (x * 2.05, 0, 0), (0, 0, -1), 1.35, .25, .75, .1, FINS["a"])
    fold = noise(21, 5, 1.0)
    def paint(s, a):
        i = mix((74, 72, 72), (92, 89, 88), a); wr = np.sin(a * 85 + fold * 1.5 + s * 9) * np.clip((s - .30) * 8, 0, 1) * np.clip((.92 - s) * 8, 0, 1); i = i + (wr * 7)[..., None]
        i = i + (np.array((176, 172, 168)) - i) * (np.exp(-((a - .80) / .035) ** 2) * (s > .05) * (s < .27) * .75)[..., None]; i = i + (np.array((34, 33, 34)) - i) * (np.exp(-((a - .84) / .010) ** 2) * (s > .05) * (s < .27))[..., None]; return spot(i, s, a, .275, .72, .006, .014, (18, 18, 20))
    return sh, L, skin(paint, [(78, 75, 75)] * 8, 7, 3)
def shark():
    sh, L = Shape(), 2.4
    body(sh, L, [(0, .010, .006, -.006), (.04, .036, .020, -.018), (.11, .058, .042, -.042), (.22, .070, .066, -.060), (.36, .070, .072, -.064), (.52, .054, .056, -.054), (.68, .032, .034, -.036), (.82, .016, .020, -.020), (.90, .010, .016, -.014), (1, .003, .012, -.002)])
    fin(sh, (0, .155, .34), (0, .27, 0), (0, 0, -1), .30, .05, .22, .018, FINS["a"], curl=.2); fin(sh, (0, .07, -.62), (0, .08, 0), (0, 0, -1), .12, .04, .08, .01, FINS["a"], 4)
    fin(sh, (0, .02, -.98), (0, .36, -.02), (0, 0, -1), .16, .05, .33, .013, FINS["b"], curl=.2); fin(sh, (0, .0, -.98), (0, -.19, 0), (0, 0, -1), .14, .04, .10, .012, FINS["b"], 5)
    for x in (1, -1): fin(sh, (x * .15, -.08, .58), (x * .42, -.10, 0), (0, 0, -1), .24, .06, .28, .018, FINS["a"], curl=.2); fin(sh, (x * .08, -.11, -.32), (x * .12, -.05, 0), (0, 0, -1), .12, .04, .09, .01, FINS["a"], 4)
    def paint(s, a):
        i = mix((98, 102, 102), (112, 116, 115), a * 2); i = i + (np.array((224, 224, 218)) - i) * np.clip((a - .60 - .03 * np.sin(s * 22)) * 16, 0, 1)[..., None]; i = spot(i, s, a, .075, .46, .008, .024, (12, 12, 14))
        for k in range(5): i = i + (np.array((52, 55, 56)) - i) * (np.exp(-((s - .195 - .013 * k) / .0022) ** 2) * (a > .40) * (a < .68) * .8)[..., None]
        return i
    return sh, L, skin(paint, [(96, 100, 100), (58, 60, 62)] + [(96, 100, 100)] * 6, 9, 2)
def fish():
    sh, L = Shape(), .85
    body(sh, L, [(0, .004, .004, -.006), (.08, .034, .046, -.046), (.22, .060, .092, -.090), (.42, .064, .108, -.108), (.62, .044, .074, -.076), (.80, .016, .028, -.030), (.90, .008, .012, -.012), (1, .003, .008, -.008)], 10, 8)
    for y in (1, -1): fin(sh, (0, y * .004, -.375), (0, y * .15, 0), (0, 0, -1), .06, .02, .11, .004, FINS["b"], 3); fin(sh, (0, y * .078, -.01), (0, y * .06, 0), (0, 0, -1), .14, .03, .09, .004, FINS["b"], 3)
    def paint(s, a):
        i = mix((40, 66, 88), (150, 166, 176), (a - .22) * 6); i = i + (np.array((226, 230, 230)) - i) * np.clip((a - .5) * 6, 0, 1)[..., None]; i = i + (np.array((206, 190, 96)) - i) * (np.exp(-((a - .34) / .03) ** 2) * .55)[..., None]; return spot(i, s, a, .10, .40, .022, .05, (12, 14, 16))
    return sh, L, skin(paint, [(150, 160, 160), (184, 170, 92)] + [(150, 160, 160)] * 6, 11, 2)


def swim(P, N, L, phase, amount, upright, stiff=.30):
    """bends a body: whales beat the tail up and down (upright), fish from side to side"""
    k = 1 if upright else 0; s = np.clip(.5 - P[:, 2] / L, 0, 1.05); w = lambda s: amount * L * (.12 * (s - .3) ** 2 + np.clip(s - stiff, 0, 2) ** 2 / (1 - stiff) ** 2) * np.sin(phase - s * 3.6)
    P, N = P.copy(), N.copy(); slope = -(w(s + .01) - w(s - .01)) / (.02 * L); P[:, k] += w(s); N[:, 2] -= slope * N[:, k]; return P, N / np.linalg.norm(N, axis=1, keepdims=True)
def animal(make, amount, upright):
    sh, L, img = make(); v, n, t, f = sh.done(); return [swim(v, n, L, 2 * math.pi * k / FRAMES, amount, upright) for k in range(FRAMES)], t, f, img, L
def shoal(make, count, box, seed, amount):
    """a part of a school: each fish has its own size, place, slant and beat"""
    sh, L, img = make(); v, n, t, f = sh.done(); r = np.random.default_rng(seed); put, poses = [], []
    while len(put) < count:
        q = r.uniform(-1, 1, 3)
        if (q ** 2).sum() < 1 and all(np.abs((q - p[0]) * box).max() > L * .55 for p in put): put.append((q, r.uniform(.8, 1.2), r.normal(0, .13), r.normal(0, .07), r.uniform(0, 6.28)))
    for k in range(FRAMES):
        A, B = [], []
        for q, size, yaw, tilt, ph in put:
            p, m = swim(v, n, L, 2 * math.pi * k / FRAMES + ph, amount, False); c, s = math.cos(yaw), math.sin(yaw); c2, s2 = math.cos(tilt), math.sin(tilt); R = np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]]) @ np.array([[1, 0, 0], [0, c2, -s2], [0, s2, c2]]); A.append(p * size @ R.T + q * box); B.append(m @ R.T)
        poses.append((np.concatenate(A), np.concatenate(B)))
    return poses, np.tile(t, (count, 1)), np.concatenate([f + i * len(v) for i in range(count)]), img, 2 * box[2]


def bird(kind, up, tip):
    """one pose: up, tip = angles of the inner and the outer wing in degrees"""
    sh, gull = Shape(), kind == "gull"; L = .62 if gull else .98
    table = [(0, .004, -.004, -.014), (.06, .012, .012, -.020), (.10, .034, .038, -.036), (.17, .046, .050, -.044), (.24, .046, .046, -.050), (.38, .078, .072, -.086), (.55, .070, .062, -.072), (.72, .038, .036, -.034), (.86, .018, .018, -.010), (1, .010, .008, -.002)] if gull else \
            [(0, .003, -.012, -.020), (.09, .007, .004, -.014), (.13, .022, .024, -.024), (.18, .028, .030, -.028), (.24, .026, .026, -.032), (.36, .052, .048, -.054), (.50, .046, .042, -.046), (.64, .022, .022, -.018), (.80, .012, .012, -.006), (1, .006, .006, -.001)]
    body(sh, L, table, 16, 10)
    arm, hand, c0, c1, c2, back = (.26, .42, .17, .15, .025, .20) if gull else (.42, .72, .23, .20, .02, .36)
    for x in (1, -1):
        a, b = math.radians(up), math.radians(tip); r = np.array((x * .03, .02, L * .20)); o = np.array((x * math.cos(a) * arm, math.sin(a) * arm, 0)); w = r + o + np.array((0, 0, .07 if gull else .13)); fin(sh, r, o, (0, 0, -1), c0, c1, -(.07 if gull else .13), .009, FINS["a"], 4, end=1)
        fin(sh, w, (x * math.cos(b) * hand, math.sin(b) * hand, 0), (0, 0, -1), c1, c2, back, .006, FINS["b"], 7, .15)
        fin(sh, (x * .008, .006, -L * .32), (x * (.07 if gull else .05), 0, -(.10 if gull else .30)), (0, 0, -1), .12 if gull else .10, .05 if gull else .02, .02 if gull else .10, .004, FINS["c"], 3)
    v, n, t, f = sh.done()
    if gull: t[:, 1] = np.where((t[:, 0] == FINS["b"]) & (np.abs(v[:, 0]) > .55), 0.0, t[:, 1]); t[:, 0] = np.where((t[:, 0] == FINS["b"]) & (np.abs(v[:, 0]) > .55), FINS["d"], t[:, 0])
    return v, n, t, f, L
def flyer(kind):
    poses = []
    for k in range(FRAMES + 1):
        q = 2 * math.pi * k / FRAMES; up, tip = (12, -4) if k == FRAMES else (10 + 32 * math.cos(q), 2 + 40 * math.cos(q - .75)); v, n, t, f, L = bird(kind, up, tip); drop = 0 if k == FRAMES else -.035 * math.cos(q); poses.append((v + (0, drop, 0), n)); T = t if k == 0 else T
    if kind == "gull": paint = lambda s, a: spot(mix((238, 239, 238), (246, 246, 244), a), s, a, .135, .42, .012, .06, (20, 20, 22)) * np.where(s < .085, 0, 1)[..., None] + np.array((222, 170, 40)) * np.where(s < .085, 1, 0)[..., None]; fins = [(168, 176, 182), (174, 181, 186), (242, 242, 240), (28, 28, 32)] + [(170, 176, 182)] * 4
    else: paint = lambda s, a: mix((24, 23, 26), (34, 32, 34), a) * np.where(s < .12, 0, 1)[..., None] + np.array((120, 124, 128)) * np.where(s < .12, 1, 0)[..., None]; fins = [(30, 28, 31), (22, 21, 24), (24, 23, 26)] + [(24, 23, 26)] * 5
    return poses, T, f, skin(paint, fins, 13, 2), L


def write(name, title, poses, t, f, img, folder):
    os.makedirs(folder, exist_ok=True); rel = "assets/models/sealife/%s/" % name; out, base = ["# %s - our own model (tools/sealife). 1 unit = %g m" % (title, UNIT)], 1
    for k, (v, n) in enumerate(poses):
        out.append("o " + ("glide" if k == FRAMES else "pose_%02d" % k)); out += ["v %.6f %.6f %.6f" % tuple(p) for p in v / UNIT]; out += ["vt %.4f %.4f" % tuple(p) for p in t]; out += ["vn %.3f %.3f %.3f" % tuple(p) for p in n]; out.append("s 1"); out += ["f %d/%d/%d %d/%d/%d %d/%d/%d" % tuple(np.repeat(q + base, 3)) for q in f]; base += len(v)
    open(os.path.join(folder, name + ".obj"), "w", newline="\n").write("\n".join(out) + "\n"); img.save(os.path.join(folder, name + "_tx.png"), optimize=True)
    wet = name not in ("gull", "frigatebird"); Image.new("RGBA", (16, 16), (46, 48, 50, 150) if wet else (10, 10, 10, 40)).save(os.path.join(folder, name + "_spec.png")); Image.new("RGB", (16, 16), (128, 128, 255)).save(os.path.join(folder, name + "_nm.png"))
    open(os.path.join(folder, name + "_mat.ini"), "w", newline="\n").write("[Shader]\nPath=Marmoset/Bumped Specular IBL\n\n[Textures]\n_MainTex=%s\n_SpecTex=%s\n_BumpMap=%s\n" % tuple(rel + name + s for s in ("_tx.png", "_spec.png", "_nm.png")))
def unit(ini_name, model, length, beam, speeds, feed, crush, under, noise_db, flow, echo, weight, blow, song, boxes, note):
    """a unit of the game: its own humpback whale file with our model"""
    i = Ini(GAME + "biologic/bio_humpback_whale.ini"); keep = ("General", "Physics", "SensorData", "SensorSystems", "SensorSystem1", "AI", "Particles", "Foam", "Sounds"); i.drop(*[k for k in i.s if k not in keep]); rel = "assets/models/sealife/%s/" % model
    i.set("General", Length=length, Beam=beam, DefaultCameraDistance=round(max(.35, length / 9), 2), MinCameraDistanceForeAft=round(max(.12, length / 22), 2), MinCameraDistanceBroadside=round(max(.08, length / 40), 2))
    k = (length / 25.0); area = k * k; i.set("General", FrontalArea=round(10.7 * area, 2), SideArea=round(23.5 * area, 2), BottomArea=round(27.2 * area, 2), Volume=round(42.3 * area * k, 2))
    i.set("Physics", Displacement=weight, HorsePower=round(weight * 3.4, 1), MaxForwardVelocity=speeds[-1], TelegraphVelocities=",".join("%g" % s for s in speeds), UnderwaterTime=under, FeedDepth=feed, CrushDepth=crush, RudderForce=1.0)
    i.set("SensorData", BaseNoise=noise_db, FlowNoise=flow, TargetReflectionStrength=echo, VisualIdentificationRange=round(min(5, 1 + length / 5), 1)); i.set("SensorSystem1", MountPosition="0,0.01,0")
    if not blow: i.s["Particles"].pop("BreathEffect", None)
    if not song: i.s["Sounds"] = dict(SoundMode="1")
    for p in ("BowWave", "PropWash", "SailWave", "MastWave", "Cavitation", "EmergencyBlow", "Bubbles", "DiveVents"): i.s["Particles"].pop(p, None)
    i.s["Particles"] = {a: b for a, b in i.s["Particles"].items() if "Wave" not in a and "Wash" not in a or a.startswith("Kill")}; i.s.pop("Foam", None)
    i.set("Models", clear=True, ResourcesFolder=rel, ResourcesRoot=model + ".obj", ResourcesMesh="pose_00", ResourcesMaterialFolder=rel, ResourcesMaterial=model + "_mat.ini", NumberOfDamageModels=0); i.set("Submodels", clear=True, SubModel1="Rudder_1"); i.set("Rudder_1", clear=True, Mesh="Dummy", Position="0,0,0")
    i.set("Colliders", clear=True, UseKinematicCollision="False", NumberOfMeshColliders=0, NumberOfColliders=1, Collider1="coll_cic"); i.set("coll_cic", clear=True, Collider="Box", Position="0,0,0", Rotation="0,0,0", Scale=at(*boxes))
    os.makedirs(os.path.join(MOD, "biologic"), exist_ok=True); i.write(os.path.join(MOD, "biologic", ini_name + ".ini"), MADE + "\n" + note)
    open(os.path.join(MOD, "biologic", ini_name + "_variants.ini"), "w", newline="\r\n").write("# %s\n[General]\nAllVariantsAreOfSameNation=True\nNumberOfVariants=1\n\n[Default]\nNation=Unknown\n" % MADE)


MODELS = {  # name: title, poses
    "sperm_whale": ("Sperm whale", lambda: animal(sperm, .085, True)), "orca": ("Orca", lambda: animal(orca, .085, True)), "dolphin": ("Dolphin", lambda: animal(dolphin, .09, True)), "shark": ("Grey reef shark", lambda: animal(shark, .10, False)),
    "fish": ("Fish, part of a school", lambda: shoal(fish, 42, np.array((4.5, 2.4, 7.5)), 4, .085)), "gull": ("Gull", lambda: flyer("gull")), "frigatebird": ("Frigatebird", lambda: flyer("frigatebird"))}
def make(name, pictures=None):
    title, build = MODELS[name]; poses, t, f, img, L = build(); write(name, title, poses, t, f, img, os.path.join(MOD, "assets", "models", "sealife", name)); print(name, len(t), "points", len(f), "faces")
    if pictures:
        tex = np.asarray(img); g = lambda k: [(poses[k][0], np.c_[t[:, 0], t[:, 1]], poses[k][1], np.repeat(f[:, :, None], 3, 2), tex, 1.0)]; ims = [render.render(g(k), y, p, 640, ss=2, exposure=1.2, background=(60, 96, 122, 255)).convert("RGB") for k, y, p in ((0, 90, 0), (3, 50, 18), (6, 90, 0), (8, 20, 60))]
        o = Image.new("RGB", (1280, max(ims[0].height, ims[1].height) + max(ims[2].height, ims[3].height)), (60, 96, 122)); h = max(ims[0].height, ims[1].height)
        for i, q in zip(ims, ((0, 0), (640, 0), (0, h), (640, h))): o.paste(i, q)
        o.save(os.path.join(pictures, "sea-%s.jpg" % name), quality=88)


def units():
    unit("bio_sperm_whale", "sperm_whale", 15.5, 2.7, (-3, 0, 3, 5, 9, 14, 14), 600, 3000, 1500, 130, 1.2, 15, 45, True, False, (2.4, 2.4, 14), "Sperm whale: deep water, dives deep. Sound and echo as the game's humpback.")
    unit("bio_orca", "orca", 7.4, 1.6, (-3, 0, 4, 6, 12, 22, 25), 30, 500, 300, 124, 1.2, 9, 5, True, False, (1.4, 1.4, 6.6), "Orca, the leader of a pod.")
    unit("bio_dolphin", "dolphin", 2.7, .5, (-3, 0, 5, 7, 12, 18, 20), 5, 80, 120, 120, 1.2, 6, .3, False, False, (.5, .5, 2.4), "Dolphin, the leader of a pod: keeps near the surface.")
    unit("bio_fish_school", "fish", 40, 25, (-1, 0, 1, 2, 3, 4, 4), 110, 400, 10000000, 104, .8, 15, 20, False, False, (12, 6, 20), "A school of large fish: hardly to be heard, but it sends an echo back like a submarine.")
    names = ["#!extend language_en/biologic_names.ini", "", "# " + MADE, ""]
    for n, a, b in (("bio_sperm_whale", "Sperm whale", "Whale"), ("bio_orca", "Orca pod", "Orca"), ("bio_dolphin", "Dolphin pod", "Dolphins"), ("bio_fish_school", "School of fish", "Fish")): names += ["[%s]" % n, "Type=BIO," + b, "Default=%s,%s" % (a, b), "Variant1=%s,%s" % (a, b), ""]
    open(os.path.join(MOD, "language_en", "biologic_names.ini"), "w", newline="\r\n").write("\n".join(names))


if __name__ == "__main__":
    from multiprocessing import Pool
    units()
    with Pool(4) as p: p.starmap(make, [(k, sys.argv[1] if len(sys.argv) > 1 else None) for k in MODELS])
