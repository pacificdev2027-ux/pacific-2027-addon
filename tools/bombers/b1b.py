"""B-1B Lancer after the US Air Force's three-view drawing in TO 00-105E-9: 44.4 m long, span 41.96 m forward and 23.8 m swept, 10.2 m high. Heights: y = 0 is 4 m above the ground."""
import math
import numpy as np
from planes import *
UNIT_NAME, ZERO = "usaf_b-1b", 22.2
PIVOT = (3.15, -.38, 22.5); BAYS = [(11.0, 15.6), (15.9, 20.5), (28.5, 33.1)]; BH = 1.05; DRUM = -.36
step = lambda v: 0.0 if v <= 0 else 1.0 if v >= 1 else v * v * (3 - 2 * v)
HALF = [(0, .03), (.4, .24), (1.2, .52), (2.6, .84), (4.9, 1.14), (7, 1.32), (9.1, 1.40), (13, 1.48), (20, 1.52), (30, 1.52), (34, 1.44), (37, 1.24), (40.4, .92), (42.6, .60), (43.9, .30), (44.4, .04)]
ROOF = [(0, -.52), (.4, -.33), (1.2, .02), (2.6, .55), (4.4, 1.05), (5.1, 1.32), (6.2, 1.86), (7.2, 2.02), (9, 2.02), (13, 1.78), (20, 1.62), (28, 1.62), (32, 1.75), (36, 1.95), (39, 1.90), (41, 1.72), (43, 1.25), (44.4, .32)]
FLOOR = [(0, -.60), (.4, -.80), (1.2, -1.05), (2.6, -1.25), (4.9, -1.36), (9, -1.40), (30, -1.40), (34, -1.33), (37, -1.18), (40, -.98), (42.5, -.60), (44.4, .20)]
EDGE = [(9, .0), (9.1, 1.38), (13.1, 1.82), (16.4, 2.62), (19.5, 3.66), (21.6, 4.55), (22.6, 4.78), (27.6, 4.70), (28.9, 4.35), (30.6, 3.55), (32.5, 2.95), (34, 2.55), (36.3, 1.75), (38.5, 1.25), (40.4, .95), (44.4, .03)]
SLAB = [(9, .0), (12, .28), (16, .44), (20, .50), (29, .50), (33, .46), (38, .3), (44.4, .02)]
BODY = lambda s: (through(HALF, s), through(ROOF, s), through(FLOOR, s))
def soft(a, b, k=5.0): m = max(a, b); return m + math.log(math.exp(k * (a - m)) + math.exp(k * (b - m))) / k - .0
def edge(s): return max(through(HALF, s), through(EDGE, s) if s > 9 else 0)
def surf(x, s, up):
    a, r, f = BODY(s); x = abs(x); c = f + .44 * (r - f); w = edge(s); core = lambda h, e: h * max(0, 1 - (x / a) ** e) ** (1 / e) if x < a else -(x - a) * 4
    top, low = core(r - c, 2.0), core(c - f, 2.7)
    if w <= a * 1.001 or s < 9: return c + (top if up else -low) if x < a else c
    t = through(SLAB, s) * max(0, 1 - (x / w) ** 5) ** .5; yw = -.40 + max(0, s - 33) * .05; blend = step((s - 9) / 4)
    if up: return (1 - blend) * (c + max(top, 0)) + blend * soft(c + top, yw + t)
    return (1 - blend) * (c - max(low, 0)) + blend * -soft(-(c - low), -(yw - t))
def columns(s):
    a, w = through(HALF, s), edge(s); k = min(1.0, a / 1.40); base = [0, .35 * k, .7 * k, BH * k, 1.2 * k, 1.32 * k]; tail = [base[-1] + (a - base[-1]) * v for v in (.6, 1)]; return base + tail + [a + (w - a) * v for v in (.12, .28, .5, .72, .88, .96, 1)]
SK = 90
PLAN = Plan({"right": (20, 10, SK, lambda x, y, s: (s, 6.9 - y)), "left": (20, 1010, SK, lambda x, y, s: (s, 6.9 - y)), "top": (20, 2010, SK, lambda x, y, s: (s, abs(x))), "low": (20, 2670, SK, lambda x, y, s: (s, abs(x))), "wtop": (20, 3330, SK, lambda x, y, s: (abs(x) - 2.4, s - 20)), "wlow": (1720, 3330, SK, lambda x, y, s: (abs(x) - 2.4, s - 20))},
            dict(dark=(14, 15, 16), bay=(168, 170, 168), rib=(120, 122, 122), white=(188, 190, 190), tyre=(26, 26, 27), rim=(126, 128, 128), grey=(88, 92, 96), soot=(52, 53, 54), metal=(92, 88, 82), hot=(60, 57, 53), lip=(70, 73, 77)), (3480, 3400))
side = lambda n, mid: ("right" if mid[0] > 0 else "left") if abs(n[0]) > .72 else "top" if n[1] > 0 else "low"


def lifting(p, le, te, xs, thick, y, tag, k, rows=(0, .01, .035, .08, .15, .25, .38, .52, .68, .84, 1)):
    """a wing half: le(x), te(x), thickness and height by the distance from the middle; k = side"""
    f = lambda t: 2.6 * (.95 * math.sqrt(t) - .62 * t - .33 * t ** 2.2) if t < 1 else 0
    for up in (1, -1): p.sheet([[(k * x, y(x) + up * thick(x) * f(t) * (1 if up > 0 else .75), le(x) + (te(x) - le(x)) * t) for t in rows] for x in xs], (0, up, 0), tag[0] if up > 0 else tag[1])


def nacelle(p, k):
    X = 3.72 * k; st = [(22.9, 1.30, -1.78, .86), (24.2, 1.44, -1.82, .98), (27, 1.46, -1.84, 1.02), (30, 1.44, -1.82, .98), (31.7, 1.38, -1.80, .82)]; R = [ring(s, w, y, h, 4.6, 36, X) for s, w, y, h in st]
    rake = lambda P: [(x, y, s + (-1.0 - y) * .42 + max(0, (abs(x) - 3.72)) * .12) for x, y, s in P]; R[0] = rake(R[0]); p.loft(R, lambda n, m: "grey" if n[1] > .7 else ("right" if n[0] > 0 else "left") if abs(n[0]) > .7 else "low")
    I = [(X + (x - X) * .92, -1.78 + (y + 1.78) * .88, s + .02) for x, y, s in R[0]]; J = [(X + (x - X) * .84, -1.75 + (y + 1.78) * .8, s + 1.3) for x, y, s in I]; p.loft([R[0], I], "lip"); q = Part(p.plan, p.zero); inner(p, I, J); p.add(J, (0, 0, -1), "dark"); p.box((X, -1.78, 24.0), (.07, .82, .85), "lip"); p.add(ring(31.7, 1.38, -1.80, .82, 4.6, 36, X), (0, 0, 1), "soot")
    for x in (2.98 * k, 4.46 * k):
        p.loft([ring(s, r, -1.80, r, 2, 24, x) for s, r in ((31.5, .74), (32.1, .73), (32.15, .70))], "soot"); p.loft([ring(s, r, -1.80, r, 2, 24, x) for s, r in ((32.1, .69), (32.7, .66), (33.3, .56))], "metal")
        a, b = ring(33.3, .56, -1.80, .56, 2, 24, x), ring(32.2, .46, -1.80, .46, 2, 24, x); inner(p, a, b, "hot"); p.add(b, (0, 0, 1), "dark")
def inner(p, A, B, view="dark"):
    """the inside of a duct: the walls look at the middle"""
    c = np.mean(A, 0)
    for i in range(len(A)): q = [A[i], A[(i + 1) % len(A)], B[(i + 1) % len(A)], B[i]]; m = np.mean(q, 0); p.add(q, (c[0] - m[0], c[1] - m[1], 0), view)


def fuselage():
    p = Part(PLAN, ZERO); st = sorted({0, .15, .4, .8, 1.3, 1.9, 2.6, 3.4, 4.2, 4.7, 5.2, 5.7, 6.2, 6.8, 7.5, 8.3, 9.1, 10, 12, 13.1, 14.3, 17, 18.2, 19.4, 21.2, 22, 22.8, 24, 25.5, 27, 27.8, 29.3, 30.2, 31.2, 32.2, 34, 35, 36, 37, 38, 39, 40, 41, 41.8, 42.6, 43.3, 43.9, 44.25, 44.4} | {v for b in BAYS for v in b})
    n = len(columns(10)); inbay = lambda i, j: any(st[i] >= a - 1e-6 and st[i + 1] <= b + 1e-6 for a, b in BAYS) and j < 3
    for k in (1, -1):
        for up in (True, False):
            G = [[(k * x, surf(x, s, up), s) for x in columns(s)] for s in st]
            p.sheet(G, lambda m: (m[0] * .35, 1 if up else -1, 0), None, keep=(None if up else (lambda i, j: not inbay(i, j))), pick=lambda nn, m: side(nn, m))
    for a, b in BAYS: bay(p, BH, a, b, surf(BH, a, False) + .03, surf(BH, b, False) + .03, .62); launcher(p, DRUM, a + .2, b - .2)
    [nacelle(p, k) for k in (1, -1)]
    # spine into the fin, the fin, the bullet where the stabilators turn, the small vanes at the nose
    p.loft([[(x, y, s) for x, y in ((w, y0), (w * .8, y1 - .1), (0, y1), (-w * .8, y1 - .1), (-w, y0), (0, y0 - .2))] for s, w, y0, y1 in ((25, .04, 1.45, 1.63), (29, .20, 1.45, 1.86), (33, .26, 1.6, 2.2), (36, .27, 1.7, 2.6), (39, .26, 1.7, 2.7), (41.5, .2, 1.6, 2.5))], lambda n, m: side(n, m))
    fin = lambda h: (35.5 + (h - 2.0) * 1.23, 41.5 + (h - 2.0) * .37); F = lambda t: 2.6 * (.95 * math.sqrt(t) - .62 * t - .33 * t ** 2.2) if t < 1 else 0; T = (0, .01, .035, .08, .15, .25, .38, .52, .68, .84, 1)
    for k in (1, -1): p.sheet([[(k * (.26 - (h - 1.8) * .034) * F(t), h, fin(h)[0] + (fin(h)[1] - fin(h)[0]) * t) for t in T] for h in (1.8, 2.6, 3.4, 4.2, 5.0, 5.6, 6.0, 6.18, 6.24)], (k, 0, 0), "right" if k > 0 else "left")
    p.loft([ring(s, r, 2.45, r * .9, 2, 16) for s, r in ((37.6, .05), (38.4, .3), (39.6, .42), (41.5, .42), (43.2, .3), (44.5, .04))], lambda n, m: side(n, m))
    for k in (1, -1): lifting(p, lambda x: 4.35 + (x - .9) * .55, lambda x: 5.25 + (x - .9) * .28, (.95, 1.3, 1.75), lambda x: .035, lambda x: -.55 - (x - .95) * .42, ("grey", "grey"), k)
    return p


def wing(k, short=False):
    p = Part(PLAN, ZERO, (k * PIVOT[0], PIVOT[1], PIVOT[2])); end = 9.5 if short else 20.98
    le = lambda x: 20.72 + (x - 2.6) * .268 + (0 if x < 20 else (x - 20) ** 2 * .9); te = lambda x: 26.55 + (min(x, 6) - 2.6) * .16 + max(0, x - 6) * .052 - (0 if x < 20.4 else (x - 20.4) * .5)
    xs = [x for x in (2.6, 3.4, 4.4, 5.6, 7, 8.5, 9.5, 11, 13, 15, 17, 18.6, 19.8, 20.4, 20.75, 20.98) if x <= end]; lifting(p, le, te, xs, lambda x: .32 - (x - 2.6) * .0118, lambda x: PIVOT[1] - (x - 3.15) * .052, ("wtop", "wlow"), k)
    x = xs[-1]; p.box((k * x, PIVOT[1] - (x - 3.15) * .052, (le(x) + te(x)) / 2), (.03, .06, (te(x) - le(x)) / 2 - .1), "soot" if short else "grey"); return p


def build():
    P = {"hull": fuselage(), "hull_d1": fuselage(), "hull_d2": fuselage()}
    def join(name, k): w = wing(k, True); m = P[name].m; base = len(m.v); c = np.array((w.pivot[0], w.pivot[1], ZERO - w.pivot[2])); m.v += [tuple(np.array(v) + c) for v in w.m.v]; m.vt += w.m.vt; m.vn += w.m.vn; m.f += [[i + base for i in f] for f in w.m.f]
    join("hull_d1", 1); join("hull_d2", -1)
    for n, k in (("Right_Wing", 1), ("Left_Wing", -1)): P[n] = wing(k)
    for n, k in (("Right_Stabilator", 1), ("Left_Stabilator", -1)): p = P[n] = Part(PLAN, ZERO, (0, 2.45, 40.4)); lifting(p, lambda x: 37.9 + (x - .3) * .80, lambda x: 42.0 + (x - .3) * .335, (.3, .8, 1.6, 2.8, 4.2, 5.6, 6.4, 6.7, 6.83), lambda x: .19 - x * .015, lambda x: 2.45, ("top", "low"), k)
    for i, (a, b) in enumerate(BAYS, 1):
        for n, k in (("r", 1), ("l", -1)):
            d = P["Bay_Door_%d%s" % (i, n)] = Part(PLAN, ZERO, (k * BH, surf(BH, (a + b) / 2, False), (a + b) / 2)); ss = np.linspace(a, b, 6); G = [[(k * x, surf(x, s, False), s) for s in ss] for x in (BH, .7, .35, .015)]; d.sheet(G, (0, -1, 0), "low"); d.sheet([[(x, y + .05, s) for x, y, s in r] for r in G], (0, 1, 0), "bay")
    g = P["Nose_Gear"] = Part(PLAN, ZERO, (0, -1.0, 8.7)); g.leg(3.0, .44, .15, [0], .27, .11)
    for n, k in (("Right_Gear", 1), ("Left_Gear", -1)): g = P[n] = Part(PLAN, ZERO, (k * 2.05, -.9, 25.7)); g.leg(3.1, .58, .21, [-.68, .68], .40, .16)
    return P
LEGS = [("Nose_Gear", -90, (0, -1.0, ZERO - 8.7), (0, -.55, ZERO - 8.9)), ("Right_Gear", 90, (2.05, -.9, ZERO - 25.7), (1.0, -.1, ZERO - 24.6)), ("Left_Gear", 90, (-2.05, -.9, ZERO - 25.7), (-1.0, -.1, ZERO - 24.6))]


def paint(P):
    base, seam, dim = (92, 96, 101), (76, 80, 84), (84, 88, 93); p = Paint(PLAN, base); dark = (78, 82, 87)
    for v in ("right", "left"):
        k = 1 if v == "right" else -1; q = lambda *a: [(k, y, s) for s, y in a]
        for s in (2.62, 9.2, 13.1, 16.6, 20.8, 24, 28.2, 33.4, 36.4, 40.2): p.line(v, q((s, 2.1), (s, -1.5)), seam)
        for y in (.45, -.75): p.line(v, q((2.7, y), (43, y)), dim)
        p.poly(v, q((0, 1), (2.6, 1), (2.6, -1.6), (0, -1.6)), (80, 84, 88))                                  # the radome a shade darker
        p.poly(v, q((5.35, 1.18), (6.3, 1.30), (6.45, 1.74), (6.2, 1.80)), (18, 22, 25)); p.poly(v, q((6.62, 1.30), (7.35, 1.30), (7.35, 1.78), (6.68, 1.78)), (18, 22, 25)); p.outline(v, q((8.1, .95), (8.65, .95), (8.65, 1.4), (8.1, 1.4)), dark, 4)
        # tail: a light band at the top with the base letters, rudder lines, serial
        f = lambda h, t: 35.5 + (h - 2) * 1.23 + t * (6 - (h - 2) * .86); p.poly(v, q((f(5.75, 0), 5.75), (f(5.75, 1), 5.75), (f(6.24, 1), 6.24), (f(6.24, 0), 6.24)), (58, 62, 70)); [p.line(v, q((f(a, .7), a), (f(b, .7), b)), seam, 3) for a, b in ((2.9, 4.2), (4.25, 5.6))]; p.line(v, q((f(4.22, .7), 4.22), (f(4.22, 1), 4.22)), seam, 3); p.line(v, q((f(3, .12), 3), (f(6, .12), 6)), dim, 2)
        fl = v == "right"; g = (56, 59, 63); p.word(v, (k, 4.75, f(4.75, .42)), "EL", 82, g, 0, fl); p.word(v, (k, 3.95, f(3.95, .42)), "AF 85 060", 26, g, 0, fl); p.star(v, (k, .85, 23.4), 34, (64, 67, 71), base); p.word(v, (k, .62, 11.2), "U.S. AIR FORCE", 34, g, 0, fl)
        p.line(v, q((3.2, .5), (4.6, .95)), (120, 122, 122), 3)
    for v in ("top", "low"):
        c = dark; [p.line(v, [(0, 0, s), (4.8, 0, s)], seam if s > 13 else dim) for s in (9.2, 13.1, 16.6, 20.8, 24, 28.2, 33.4)]; p.line(v, [(1.5, 0, 13), (1.5, 0, 34)], seam, 2); p.line(v, [(3.0, 0, 18.4), (3.0, 0, 30)], dim, 2)
        p.line(v, [(.6, 0, 40.55), (6.3, 0, 43.2)], seam, 3)
        p.poly(v, [(0, 0, 0), (2, 0, 0), (2, 0, 2.6), (0, 0, 2.6)], (80, 84, 88))
    p.poly("top", [(2.2, 0, 20.9), (4.6, 0, 21.6), (4.6, 0, 27.4), (2.2, 0, 27.6)], (86, 90, 95)); p.outline("top", [(2.2, 0, 20.9), (4.6, 0, 21.6), (4.6, 0, 27.4), (2.2, 0, 27.6)], seam, 3)
    p.poly("top", [(.06, 0, 5.15), (.72, 0, 5.25), (.98, 0, 6.15), (.06, 0, 6.05)], (18, 22, 25)); p.outline("top", [(.06, 0, 5.15), (.72, 0, 5.25), (.98, 0, 6.15), (.06, 0, 6.05)], (110, 113, 115), 3)                              # windscreen
    p.poly("top", [(.80, 0, 5.4), (1.25, 0, 5.8), (1.25, 0, 7.35), (1.04, 0, 7.3), (1.06, 0, 6.2)], (18, 22, 25))
    for s in (7.2, 8.4): p.outline("top", [(.25, 0, s), (.75, 0, s), (.75, 0, s + .7), (.25, 0, s + .7)], (66, 70, 74), 4)                                              # escape hatches
    p.poly("top", [(0, 0, 3.7), (.17, 0, 3.7), (.17, 0, 4.7), (0, 0, 4.7)], (150, 152, 150)); p.outline("top", [(0, 0, 3.7), (.17, 0, 3.7), (.17, 0, 4.7), (0, 0, 4.7)], (60, 62, 64), 2)                                          # refuelling door ahead of the windscreen
    for a, b in BAYS: p.outline("low", [(0, 0, a), (BH, 0, a), (BH, 0, b), (0, 0, b)], (66, 70, 74), 4); p.outline("low", [(0, 0, a), (BH, 0, a), (BH, 0, b), (0, 0, b)], (66, 70, 74), 4)
    p.outline("low", [(0, 0, 6.0), (.5, 0, 6.0), (.5, 0, 9.0), (0, 0, 9.0)], (66, 70, 74), 3); p.outline("low", [(.3, 0, 23.3), (2.4, 0, 23.3), (2.4, 0, 27.4), (.3, 0, 27.4)], (66, 70, 74), 3)
    for v in ("wtop", "wlow"):
        LE = lambda x: 20.72 + (x - 2.6) * .268; TE = lambda x: 27.09 + max(0, x - 6) * .052; F = lambda x, t: (x, 0, LE(x) + (TE(x) - LE(x)) * t); p.line(v, [F(6, .13), F(20.6, .16)], seam, 3); [p.line(v, [F(x, 0), F(x, .14)], seam, 2) for x in (8.2, 10.6, 13, 15.4, 17.8)]
        p.line(v, [F(6.6, .74), F(17.6, .72)], seam, 3); [p.line(v, [F(x, .73), F(x, 1)], seam, 3) for x in (6.6, 10.2, 13.9, 17.6)]
        if v == "wtop": p.outline(v, [F(7.2, .58), F(13.2, .57), F(13.2, .72), F(7.2, .73)], seam, 2); p.line(v, [F(9.2, .58), F(9.2, .73)], seam, 2); p.line(v, [F(11.2, .57), F(11.2, .72)], seam, 2)
        p.line(v, [F(6, .45), F(20.4, .45)], dim, 2); p.star(v, F(17, .42), 32, (66, 69, 73), base)
    return p.finish(P["hull"], 4)
