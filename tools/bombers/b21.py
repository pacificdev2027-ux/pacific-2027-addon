"""B-21 Raider: 46 m span, 18.6 m long (satellite measurement, TWZ 2026), all edges at 33.5 degrees; heights from the US Air Force's own flight photographs."""
import math
import numpy as np
from planes import *
UNIT_NAME, ZERO, T, SPAN = "usaf_b-21_raider", 10.0, .662, 23.0
le = lambda x: abs(x) * T
def te(x):
    x = abs(x); return 18.55 - x * T if x <= 10 else 11.93 + (x - 10) * T if x <= 19 else 17.888 - (x - 19) * T
step = lambda v: 0.0 if v <= 0 else 1.0 if v >= 1 else v * v * (3 - 2 * v)
HUMP = [(0, 0), (.7, 0), (1.5, .10), (2.2, .32), (3.0, .72), (3.8, 1.04), (4.8, 1.22), (6.2, 1.27), (8, 1.17), (10.5, .92), (13, .60), (16, .24), (18.6, 0)]
SHOULDER = [(0, 0), (2, .16), (5, .42), (9, .46), (13, .28), (18.6, 0)]
BELLY = [(0, 0), (.6, .05), (1.6, .34), (3, .82), (4.6, 1.16), (6, 1.27), (12.6, 1.27), (15, .74), (17.2, .2), (18.6, 0)]
def lens(t): return max(0.0, 2.6 * (.95 * math.sqrt(max(t, 0)) - .62 * t - .33 * t ** 2.2)) if t < 1 else 0.0
def thick(x): x = abs(x); return .30 if x < 10 else .30 + (x - 10) / 13 * (.10 - .30)
def ytop(x, s):
    c = max(1e-6, te(x) - le(x)); t = min(1, max(0, (s - le(x)) / c)); a = abs(x)
    h = through(HUMP, s) * max(0, 1 - (a / 2.95) ** 2) ** 1.35; sh = through(SHOULDER, s) * max(0, 1 - (a / 9.0) ** 2) ** 1.4 * step((s - le(x)) / 2.6) * step((te(x) - s) / 4)
    return thick(x) * lens(t) + h + sh
def ylow(x, s):
    c = max(1e-6, te(x) - le(x)); t = min(1, max(0, (s - le(x)) / c)); a = abs(x); q = 1.0 if a < 2.6 else 1 - step((a - 2.6) / 6.6)
    return -.55 * thick(x) * lens(t) - through(BELLY, s) * q * step((s - le(x)) / 3.2 + (.0 if a > 1.3 else (1.3 - a))) * step((te(x) - s) / 2.4)
BAY = (1.2, 5.9, 12.3)
XS = [0, .4, .8, 1.2, 1.5, 1.8, 2.1, 2.4, 2.7, 3.0, 3.4, 3.9, 4.5, 5.2, 6, 7, 8, 9, 10, 10.6, 12, 14, 16, 18, 19, 20, 21, 22, 22.6, 23]
CH = [0, .012, .035, .07, .115, .165, .22, .28, .34, .40, .46, .52, .58, .64, .70, .76, .82, .88, .94, 1]; I0, I1 = 8, 13        # these two rows run along the ends of the bay
def rows(x):
    a = abs(x); c = te(a) - le(a); w = 1 - step((a - 1.2) / 5.5); f0 = CH[I0] + w * ((BAY[1] - le(a)) / max(c, 1e-6) - CH[I0]); f1 = CH[I1] + w * ((BAY[2] - le(a)) / max(c, 1e-6) - CH[I1])
    return [le(a) + c * v for v in np.interp(CH, [0, CH[I0], CH[I1], 1], [0, f0, f1, 1])]
PLAN = Plan({"top": (12, 12, 105, lambda x, y, s: (s, abs(x))), "low": (2020, 12, 105, lambda x, y, s: (s, abs(x))), "topname": (12, 2560, 105, lambda x, y, s: (s, 3 + x))},
            dict(dark=(15, 16, 17), glass=(20, 25, 29), bay=(150, 152, 150), rib=(118, 120, 120), white=(186, 188, 188), tyre=(26, 26, 27), rim=(120, 122, 122), grey=(150, 153, 155), soot=(74, 75, 76), lip=(138, 138, 137)), (2100, 2700))


def hull(lo=-SPAN, hi=SPAN):
    p = Part(PLAN, ZERO); X = sorted({-x for x in XS} | set(XS)); X = [x for x in X if lo - 1e-6 <= x <= hi + 1e-6]; G = [[(x, s) for s in rows(x)] for x in X]
    p.sheet([[(x, ytop(x, s), s) for x, s in g] for g in G], (0, 1, 0), "top", pick=lambda nn, q: "topname" if abs(q[0]) < 2.4 and 9.5 < q[2] < 13 else "top")
    p.sheet([[(x, ylow(x, s), s) for x, s in g] for g in G], (0, -1, 0), "low", keep=lambda i, j: not (max(abs(X[i]), abs(X[i + 1])) <= BAY[0] + 1e-6 and I0 <= j < I1))
    for e, o in ((lo, -1), (hi, 1)):                            # a torn-off wing leaves an open, sooty end
        if abs(e) < SPAN: R = rows(e); [p.add([(e, ytop(e, R[j]), R[j]), (e, ytop(e, R[j + 1]), R[j + 1]), (e, ylow(e, R[j + 1]), R[j + 1]), (e, ylow(e, R[j]), R[j])], (o, 0, 0), "soot") for j in range(len(R) - 1)]
    bay(p, BAY[0], BAY[1], BAY[2], ylow(BAY[0], BAY[1]) + .03, ylow(BAY[0], BAY[2]) + .03, .42); launcher(p, -.36, 6.3, 11.9)
    # the two intakes: flat cowls let into the back, mouth as raked as the wing
    for k in (1, -1):
        U = np.linspace(0, 1, 11); lip = lambda x: 4.55 + (x - 2.35) * T * 1.1; W = [0, .05, .12, .22, .35, .5, .68, .85, 1]
        up = lambda u, w: .46 * math.sin(math.pi * u) ** .55 * (1 - step(w ** .8)); P = []
        for u in U: x = 2.5 + 2.5 * u; P.append([(k * x, ytop(x, s) + up(u, w) - .012, s) for w in W for s in [lip(x) + w * (13.2 - lip(x))]])
        p.sheet(P, (0, 1, 0), "top")
        for i in range(10):
            a, b = P[i][0], P[i + 1][0]; fl = lambda q, d: (q[0], q[1] - d, q[2] + .02); low = lambda q: (q[0], ytop(q[0], q[2]) - .03, q[2]); mid = lambda q, d=.07: (q[0], max(q[1] - d, low(q)[1]), q[2]); deep = lambda q: (q[0], (q[1] + low(q)[1]) / 2, q[2] + .5)
            p.add([a, b, mid(b), mid(a)], (0, .1, -1), "lip"); p.add([mid(a), mid(b), low(b), low(a)], (0, .1, -1), "dark")
    return p


def build():
    parts = {"hull": hull(), "hull_d1": hull(hi=9), "hull_d2": hull(lo=-9)}
    for n, k in (("bay_door_r", 1), ("bay_door_l", -1)):
        d = Part(PLAN, ZERO, (k * BAY[0], ylow(BAY[0], 9), 9)); S0 = np.linspace(BAY[1], BAY[2], 9); xs = (k * BAY[0], k * .8, k * .4, k * .02); G = [[(x, ylow(x, s), s) for s in S0] for x in xs]; d.sheet(G, (0, -1, 0), "low"); d.sheet([[(x, y + .05, s) for x, y, s in r] for r in G], (0, 1, 0), "bay"); parts[n] = d
    g = parts["nose_gear"] = Part(PLAN, ZERO, (0, -.55, 5.2)); g.leg(2.45, .42, .13, [0], .24, .10)
    for n, k in (("main_gear_r", 1), ("main_gear_l", -1)): g = parts[n] = Part(PLAN, ZERO, (k * 4.4, -.4, 10.9)); g.leg(2.6, .56, .2, [0], .36, .14)
    return parts


def paint(parts):
    """one pale warm grey above and below, as in the Air Force's photos: a darker line along the leading edge, panels that shine a little differently, small dark diamonds"""
    body, belly = (142, 142, 141), (174, 174, 172); p = Paint(PLAN, body); x0, y0 = PLAN.px("low", (0, 0, 0)); p.d.rectangle((x0 - 12, y0 - 12, x0 + 1965, y0 + 2430), fill=belly); mix = lambda c, k: tuple(v + k for v in c); n = np.random.default_rng(5)
    for v, c in (("top", body), ("low", belly)):                 # patches of slightly different metal, edges raked like the plane's own
        for _ in range(70):
            x, w, l = n.uniform(.3, 21), n.uniform(.6, 2.6), n.uniform(.5, 2.4); s = n.uniform(le(x) + .7, max(le(x) + .8, te(x) - 1.5)); k = int(n.integers(-4, 5)); p.poly(v, [(x, 0, s), (x + w, 0, s + w * .66), (x + w, 0, s + w * .66 + l), (x, 0, s + l)], mix(c, k))
        seam, f = mix(c, -26), mix(c, -12); E = lambda d, a, b: [(x, 0, le(x) + d) for x in (a, b)]
        p.poly(v, [(0, 0, 0), (23, 0, le(23)), (22.7, 0, le(22.7) + .3), (0, 0, .26)], mix(c, -34)); p.line(v, E(.34, .2, 22.4), mix(c, 14), 3)      # the edge: a dark strip, a bright seam behind it
        p.line(v, E(.95, .6, 21.8), f, 2); p.line(v, E(2.2, 7, 21), f, 2); p.line(v, [(10, 0, te(10)), (10, 0, le(10) + .4)], f, 2); p.line(v, [(15, 0, te(15) - .1), (15, 0, le(15) + .8)], f, 2)
        for a, b in ((10.4, 14.4), (14.7, 18.6)): p.outline(v, [(a, 0, te(a)), (a, 0, te(a) - 1.25), (b, 0, te(b) - 1.25), (b, 0, te(b))], seam, 3)       # elevons
        p.outline(v, [(19, 0, te(19) - .1), (17.9, 0, te(17.9) - 1.5), (20.9, 0, te(20.9) - 1.7), (22.3, 0, te(22.3) - .2)], seam, 3); p.outline(v, [(3.2, 0, te(3.2)), (3.2, 0, te(3.2) - 1.3), (9.2, 0, te(9.2) - 1.3), (9.2, 0, te(9.2))], seam, 3)
    gem = lambda v, x, s, r=.13, c=(74, 73, 70): p.poly(v, [(x - r, 0, s - r * .2), (x + r * .4, 0, s - r), (x + r, 0, s + r * .2), (x - r * .4, 0, s + r)], c)
    for x, s in ((.35, 1.05), (.85, 1.35), (4.2, 3.9), (4.7, 4.2), (5.2, 4.5), (5.7, 4.8), (2.2, 6.2), (2.5, 6.6), (2.1, 6.9), (6.6, 9.5), (8.4, 9.4)): gem("low", x, s)
    for x, s in ((6.6, 7.2), (8.6, 8.6), (12.5, 10.6), (17.5, 14.2), (4.2, 11.0)): gem("top", x, s, .12)
    p.line("top", [(.35, 0, 2.05), (.95, 0, 2.3)], (100, 99, 95), 9)       # the lamp slot under the windscreen
    # cockpit: two front panes and a side pane each side
    pane = (21, 26, 30)
    for q in ([(.09, 2.62), (.92, 2.92), (1.22, 3.58), (.09, 3.42)], [(1.42, 3.30), (1.66, 3.72), (1.84, 4.62), (1.60, 4.42)]): r = [(x, 0, s) for x, s in q]; p.poly("top", r, pane); p.outline("top", r, (128, 131, 133), 4)
    p.line("top", [(.3, 0, 2.85), (.85, 0, 3.05)], (66, 80, 88), 5)
    # receptacle behind the cockpit, doors on the back, exhausts far aft over the trailing edge
    p.poly("top", [(0, 0, 5.8), (.42, 0, 5.8), (.42, 0, 7.1), (0, 0, 7.1)], (176, 178, 178)); [p.line("top", [(0, 0, 6.0 + k * .26), (.4, 0, 5.9 + k * .26)], (70, 72, 74), 7) for k in range(4)]; p.outline("top", [(0, 0, 5.8), (.42, 0, 5.8), (.42, 0, 7.1), (0, 0, 7.1)], (90, 92, 94), 3)
    p.poly("top", [(2.9, 0, 8.3), (3.7, 0, 8.55), (3.75, 0, 9.9), (2.95, 0, 9.6)], (122, 116, 104)); p.outline("top", [(2.9, 0, 8.3), (3.7, 0, 8.55), (3.75, 0, 9.9), (2.95, 0, 9.6)], (92, 94, 95), 3)
    p.poly("top", [(2.5, 0, 13.1), (5.0, 0, 12.0), (5.2, 0, 13.7), (2.6, 0, 15.3)], (100, 100, 99)); p.poly("top", [(2.6, 0, 13.1), (4.9, 0, 12.1), (4.95, 0, 12.7), (2.62, 0, 13.8)], (34, 34, 34))
    for x, s in ((6.2, 8.6), (6.2, 9.4), (7.1, 9.0), (5.9, 7.4)): p.outline("top", [(x, 0, s), (x + .45, 0, s + .1), (x + .45, 0, s + .55), (x, 0, s + .45)], seam, 2)
    p.star("top", (19.2, 0, 15.1), 44, (98, 98, 97), (142, 142, 141)); p.star("low", (19.2, 0, 15.1), 44, (122, 122, 120), (174, 174, 172))
    # below: bay doors, wheel doors with toothed ends, light grey antennas
    dk = (104, 107, 110); p.outline("low", [(0, 0, 5.9), (1.2, 0, 5.9), (1.2, 0, 12.3), (0, 0, 12.3)], dk, 4)
    for x, s0, s1 in ((3.5, 7.6, 11.7),): p.outline("low", [(x, 0, s0), (x + .9, 0, s0 - .5), (x + 1.8, 0, s0), (x + 1.8, 0, s1), (x + .9, 0, s1 + .5), (x, 0, s1)], dk, 3)
    p.outline("low", [(0, 0, 1.9), (.55, 0, 2.3), (.55, 0, 5.4), (0, 0, 5.7)], dk, 3); p.poly("low", [(2.2, 0, 3.6), (2.9, 0, 3.9), (2.9, 0, 4.5), (2.2, 0, 4.2)], (116, 119, 122))
    # her number on both sides of the back: this part of the skin is not mirrored
    k, (x0, y0) = 105, PLAN.px("top", (0, 0, 0)); half = p.im.crop((int(x0), int(y0), int(x0) + 1990, int(y0) + 3 * k)); tx, ty = PLAN.px("topname", (0, 0, 0)); p.im.paste(half, (int(tx), int(ty))); p.im.paste(half.transpose(Image.FLIP_TOP_BOTTOM), (int(tx), int(ty) - 3 * k))
    p.word("topname", (1.75, 0, 11.4), "AF 0003", 40, (92, 92, 90), 0, True); p.word("topname", (-1.75, 0, 11.4), "AF 0003", 40, (92, 92, 90), 180, True)
    return p.finish(parts["hull"], 4, depth=.5)
