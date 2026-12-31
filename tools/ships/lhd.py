"""The Type 075 assault ship (Hainan class): 237 m, a straight-sided flight deck, the island to starboard, a well deck behind a great stern gate.
Measured from public photographs; published main dimensions. Same axes as designs.py. The skin is spread over a longer ship, so set_size() comes first."""
import math
import numpy as np
import shipkit as S
from shipkit import Mesh, Skin, through


def set_size():
    S.SPAN = 244.0; S.K = S.SIZE / S.SPAN; S.TOP, S.BOT, S.HALFW = 44.0, -8.0, 22.0
    S.SIDE_H, S.DECK_H = int((S.TOP - S.BOT) * S.K), int(2 * S.HALFW * S.K)
    S.ROW = {"R": 0, "L": S.SIDE_H, "T": 2 * S.SIDE_H, "F": 2 * S.SIDE_H + S.DECK_H, "B": 2 * S.SIDE_H + S.DECK_H}
    S.COL = {"R": 0, "L": 0, "T": 0, "F": 0, "B": S.DECK_H + 6}; S.Z0 = (2 * (S.DECK_H + 6) + 20, S.ROW["F"] + 20)


# the grey of the Chinese ships in the game, a brown-grey deck
PLAN = dict(hull=(150, 156, 160), deck=(84, 88, 90), dark=(58, 61, 63), glass=(48, 66, 78), white=(206, 206, 202), radome=(168, 173, 176), metal=(112, 117, 120), red=(140, 48, 42), black=(26, 27, 28), under=(134, 46, 40), yellow=(196, 160, 60), door=(140, 146, 150))
DECK = 19.4                                                                  # flight deck above the water
LIFTS = {"elevator_1": (11.0, 38.0, 5.3, 7.4), "elevator_2": (-3.0, -100.5, 6.4, 7.6)}   # x, z, half width, half length
SPOTS = [(-9.2, z) for z in (88, 55, 22, -11, -44, -77)] + [(9.0, -62)]
HQ10 = [(19.4, 16.2, 105.5, 25), (-20.6, 16.2, -110.5, 180)]                 # x, y, z of the foot, bearing at rest
CIWS = [(-20.2, 16.2, 101.0, -30), (20.8, 16.2, -110.5, 150)]


def type075():
    hull, top, rails, nets, num = Mesh(), Mesh(), Mesh(), Mesh(), Mesh(); D = DECK
    # ---- hull: sections from the bow aft; deck edge E (under the plate), knuckle N, waterline W, bilge B, keel C
    zs = [112, 110, 107, 103, 98, 92, 85, 77, 68, 58, 46, 32, 16, -4, -30, -56, -80, -100, -114]
    def ln(zb, hw, y): return [(through(hw, z2), through(y, z2), z2) for z in zs for z2 in ((z if z < zb - 30 else zb - 30 + (z - (zb - 30)) * 30 / (112 - zb + 30)),)]
    E = ln(112, ((-114, 16.6), (40, 16.6), (70, 16.2), (90, 13.8), (103, 9.6), (112, 4.6)), ((-114, D - 1.3), (112, D - 1.3)))
    N = ln(109, ((-114, 16.6), (40, 16.6), (66, 14.6), (84, 9.6), (98, 4.0), (109, 0.25)), ((-114, 10.0), (50, 10.0), (109, 11.4)))
    W = ln(101.5, ((-114, 15.6), (-90, 16.2), (20, 16.2), (46, 13.6), (66, 8.8), (84, 4.0), (101.5, 0.06)), ((-114, 0), (101.5, 0)))
    B = ln(100, ((-114, 14.6), (-90, 15.0), (20, 15.0), (46, 11.4), (66, 6.6), (84, 2.6), (100, 0.7)), ((-114, -2.4), (-84, -5.6), (-60, -6.4), (100, -5.4)))
    C = ln(99, ((-114, 11.5), (-90, 12.0), (20, 12.0), (46, 7.5), (66, 3.6), (84, 1.3), (99, 0.5)), ((-114, -2.8), (-84, -6.4), (-60, -7.4), (99, -6.8)))
    hull.surface([[tuple(np.array(a) * (1 - t) + np.array(b) * t) for a, b in zip(E, N)] for t in (0, 0.5, 1)]); hull.surface([[tuple(np.array(a) * (1 - t) + np.array(b) * t) for a, b in zip(N, W)] for t in (0, 0.33, 0.66, 1)])
    hull.surface([W, B, C], view="under"); hull.strip([(0, y, z) for _, y, z in C], C, (0, -1, 0), view="under")
    for a, b in ((E, N), (N, W), (W, B), (B, C)): hull.add([a[0], b[0], (-b[0][0],) + b[0][1:], (-a[0][0],) + a[0][1:]], (0, 0, 1), "hull" if a in (E, N) else "red")
    hull.dome(0, 100.5, -7.4, 1.88, "red", 1.0); hull.bar((0, -5.9, 76), (0, -5.9, 100.6), 1.2, "red", 14, 1.85)      # bulb
    # stern: gate of the well deck, the opening above it
    e = lambda A: (A[-1][0], A[-1][1], -114.0)
    hull.both([(0, C[-1][1], -114), e(C), e(B), e(W), (9.4, 0, -114), (0, 0, -114)], (0, 0, -1), "B"); hull.both([(9.4, 0, -114), e(W), e(N), e(E), (9.4, D - 1.3, -114)], (0, 0, -1), "B")
    gate = [(0.4, -114.35), (9.6, -114.0)]
    hull.both([(0, 0.2, -114.5), (9.4, 0.2, -114.5), (9.4, 9.6, -114.5), (0, 9.6, -114.5)], (0, 0, -1), "B"); hull.both([(9.4, 0.2, -114.5), (9.4, 9.6, -114.5), (9.4, 9.6, -114), (9.4, 0.2, -114)], (1, 0, 0), "hull"); hull.both([(0, 9.6, -114.5), (9.4, 9.6, -114.5), (9.4, 9.6, -112), (0, 9.6, -112)], (0, 1, 0), "deck")
    for y in (3.1, 6.4): hull.box((0, y, -114.7), (9.5, 0.28, 0.25), "hull")                                   # the gate's two beams
    for x in (-9.9, 9.9): hull.box((x, 5.5, -114.5), (0.5, 5.4, 0.7), "hull")
    hull.both([(0, 9.6, -112), (9.4, 9.6, -112), (9.4, D - 1.3, -112), (0, D - 1.3, -112)], (0, 0, -1), "dark"); hull.both([(9.4, 9.6, -114), (9.4, D - 1.3, -114), (9.4, D - 1.3, -112), (9.4, 9.6, -112)], (-1, 0, 0), "dark")
    # rudders, shafts, propellers
    for x in (-6.2, 6.2):
        hull.bar((x * 0.9, -5.4, -76), (x, -5.4, -101), 0.42, "metal", 8); hull.bar((x, -5.4, -101), (x, -5.4, -103), 0.8, "yellow", 10, 0.4); hull.box((x, -4.0, -100), (0.14, 1.6, 0.5), "red"); hull.box((x, -4.6, -107), (0.28, 2.4, 1.9), "red")
        for k in range(5): c, s = math.cos(k * 2 * math.pi / 5), math.sin(k * 2 * math.pi / 5); q = [(x + c * r - s * w, -5.4 + s * r + c * w, -102 + dz) for r, w, dz in ((0.6, -0.4, 0.25), (1.9, -0.9, 0.45), (2.5, 0, 0), (1.9, 0.9, -0.45), (0.6, 0.4, -0.25))]; hull.add(q, (0, 0, 1), "yellow"); hull.add(q, (0, 0, -1), "yellow")
    # ---- the flight deck: one plate from end to end, wider than the hull on sponsons, with holes for the lifts
    P = [(-118.5, 17.6), (-116.5, 18.6), (-110, 19.0), (92, 19.0), (104, 17.4), (113, 14.6), (117.6, 11.0), (118.5, 8.0)]; edge = lambda z: through(tuple(P), z)
    cuts = sorted({z for z, _ in P} | {c + s * h for _, c, _, h in LIFTS.values() for s in (1, -1)} | set(range(-100, 100, 20))); slabs = []
    for a, b in zip(cuts, cuts[1:]):
        holes = sorted((x - w, x + w) for x, c, w, h in LIFTS.values() if c - h <= a and b <= c + h); lo = [(-edge(a), -edge(b))]; spans = []
        for h0, h1 in holes: spans.append((lo[-1], (h0, h0))); lo.append((h1, h1))
        spans.append((lo[-1], (edge(a), edge(b))))
        for (la, lb), (ra, rb) in spans: hull.add([(la, D, a), (ra, D, a), (rb, D, b), (lb, D, b)], (0, 1, 0), "T")
    rim = [(x, z) for z, x in reversed(P)]
    for (x0, z0), (x1, z1) in zip(rim, rim[1:]): hull.both([(x0, D, z0), (x1, D, z1), (x1, D - 1.3, z1), (x0, D - 1.3, z0)], (abs(z1 - z0), 0, abs(x1 - x0) * (1 if z0 > 0 else -1)), None)
    for z, s in ((118.5, 1), (-118.5, -1)): w = edge(z); hull.add([(-w, D, z), (w, D, z), (w, D - 1.3, z), (-w, D - 1.3, z)], (0, 0, s), None)
    hull.strip([(x, D - 1.3, z) for x, z in rim], [(0, D - 1.3, z) for x, z in rim], (0, -1, 0), view="dark")
    for z0, z1, s in ((-112, 40, 1), (-112, 40, -1), (40, 100, 1), (40, 100, -1)):                             # the plate's slanting underside
        zz = np.linspace(z0, z1, 7); hull.strip([(edge(z), D - 1.3, z) for z in zz], [(through(tuple((p[2], p[0]) for p in reversed(E)), z) - 0.02, D - 4.2, z) for z in zz], (1, -0.7, 0), view="hull", mirror=False) if s > 0 else hull.strip([(-edge(z), D - 1.3, z) for z in zz], [(-through(tuple((p[2], p[0]) for p in reversed(E)), z) + 0.02, D - 4.2, z) for z in zz], (-1, -0.7, 0), view="hull", mirror=False)
    # lift wells
    for x, z, w, h in LIFTS.values():
        for q, o in (([(x - w, z - h), (x - w, z + h)], (1, 0, 0)), ([(x + w, z - h), (x + w, z + h)], (-1, 0, 0)), ([(x - w, z - h), (x + w, z - h)], (0, 0, 1)), ([(x - w, z + h), (x + w, z + h)], (0, 0, -1))):
            (a, za), (b, zb) = q; hull.add([(a, D, za), (b, D, zb), (b, D - 8.2, zb), (a, D - 8.2, za)], o, "dark")
        hull.add([(x - w, D - 8.2, z - h), (x + w, D - 8.2, z - h), (x + w, D - 8.2, z + h), (x - w, D - 8.2, z + h)], (0, 1, 0), "deck")
    # boat bays and openings are painted; platforms of the weapons at the corners
    for (x, y, z, _), (w, l) in zip(HQ10 + CIWS, ((1.7, 3.0), (1.7, 3.0), (1.9, 3.0), (1.9, 3.0))):
        s = 1 if x > 0 else -1; inner = through(tuple((p[2], p[0]) for p in reversed(E)), max(-114, min(112, z))) - 1.0; c = (inner + abs(x) + w) / 2; hull.box((s * c, y - 0.25, z), (abs(abs(x) + w - c), 0.25, l), "deck" if False else "hull"); hull.box((s * (c - 0.6), y - 1.3, z), (abs(abs(x) + w - c) - 0.7, 0.8, l - 0.9), "hull")
        rails.fence([(s * (abs(x) + w), y, z - l), (s * (abs(x) + w), y, z + l)], 1.1)

    # ---- the island: forward tower with the bridge, long low middle with the funnels, after tower
    X = 13.9; T = lambda m, x0, x1, z0, z1, y0, y1, dx=0.35, dz=0.5, view=None, roof="T": _tower(m, X, x0, x1, z0, z1, y0, y1, dx, dz, view, roof)
    T(top, -4.4, 4.7, -34.5, 28.0, D, D + 6.6, 0.3, 0.6)                      # base through the whole length
    T(top, -4.0, 4.3, 5.5, 25.6, D + 6.6, D + 13.2, 0.45, 0.7)                # bridge tower
    T(top, -3.0, 3.2, 7.0, 20.0, D + 13.2, D + 15.6, 0.4, 0.6)
    T(top, -3.6, 3.9, -21.0, 3.0, D + 6.6, D + 10.2, 0.6, 1.2)                # funnel block
    T(top, -3.9, 4.2, -33.5, -23.5, D + 6.6, D + 11.6, 0.5, 0.7)              # after tower, flight control
    for z in (-3.6, -14.0):
        T(top, -2.5, 2.7, z - 3.6, z + 3.6, D + 10.2, D + 12.8, 0.3, 0.7, "hull", "dark")
        for x in (-1.2, 1.2):
            for dz in (-1.8, 0, 1.8): top.cone(X + x, z + dz, D + 12.7, D + 13.7, 0.62, 0.58, "black", 10)
    # bridge windows lean out: two bands forward, one for flight control aft
    def band(x0, x1, z0, z1, y, h, out, n):
        a = [(X + x0, z0), (X + x0, z1), (X + x1, z1), (X + x1, z0)]; b = [(X + x0 - out, z0 - out), (X + x0 - out, z1 + out), (X + x1 + out, z1 + out), (X + x1 + out, z0 - out)]
        for i in range(4):
            j = (i + 1) % 4; p = [(a[i][0], y, a[i][1]), (a[j][0], y, a[j][1]), (b[j][0], y + h, b[j][1]), (b[i][0], y + h, b[i][1])]; m = np.array(p).mean(0); o = m - np.array((X + (x0 + x1) / 2, m[1], (z0 + z1) / 2)); o[2] = o[2] if i in (1, 3) else 0; o[0] = 0 if i in (1, 3) else o[0]; o[1] = 0; top.add(p, o, "glass")
            k = max(2, int(np.hypot(a[j][0] - a[i][0], a[j][1] - a[i][1]) / 1.3))
            for t in range(k + 1): u = t / k; q0, q1 = np.array(p[0]) * (1 - u) + np.array(p[1]) * u, np.array(p[3]) * (1 - u) + np.array(p[2]) * u; top.bar(q0, q1, 0.10, "door", 4)
        top.box((X + (x0 + x1) / 2, y + h + 0.15, (z0 + z1) / 2), ((x1 - x0) / 2 + out + 0.25, 0.15, (z1 - z0) / 2 + out + 0.25), "hull"); top.box((X + (x0 + x1) / 2, y - 0.1, (z0 + z1) / 2), ((x1 - x0) / 2 + 0.15, 0.1, (z1 - z0) / 2 + 0.15), "hull")
    band(-3.75, 4.05, 12.0, 25.1, D + 10.2, 1.7, 0.30, 9); band(-3.9, 3.9, 13.5, 24.6, D + 6.9, 1.5, 0.35, 9); band(-4.3, 3.8, -32.6, -25.5, D + 8.9, 1.7, 0.55, 6)
    for s in (-1, 1): top.box((X + s * 5.7, D + 9.9, 20.5), (1.7, 0.12, 2.2), "hull"); top.box((X + s * 7.3, D + 10.5, 20.5), (0.08, 0.55, 2.2), "hull")                # bridge wings
    # main mast: a four-sided enclosed tower with flat radar faces, a pole above
    T(top, -2.6, 2.8, 8.2, 14.6, D + 15.6, D + 21.6, 0.85, 1.0, "radome")
    for s in (-1, 1): top.box((X + 0.1 + s * 2.35, D + 18.4, 11.4), (0.08, 1.7, 1.7), "metal")
    for z, s in ((14.35, 1), (8.45, -1)): top.box((X + 0.1, D + 18.4, z), (1.5, 1.7, 0.08), "metal")
    top.box((X + 0.1, D + 21.75, 11.4), (3.0, 0.15, 2.8), "metal"); top.bar((X + 0.1, D + 21.7, 11.4), (X + 0.1, D + 24.4 - 0.4, 11.4), 0.42, "metal", 8, 0.16)
    for y, w in ((22.6, 2.6), (23.3, 1.8)): top.bar((X - w, D + y, 11.4), (X + w, D + y, 11.4), 0.08, "metal", 4)
    for x, z in ((-2.4, 13.6), (2.6, 13.6), (-2.4, 9.2), (2.6, 9.2)): top.dome(X + x, z, D + 21.8, 0.4, "white", 1.2, 10, 0.25)
    # after mast: lattice legs and a platform
    for x in (-1.5, 1.7):
        for z in (-30.4, -26.6): top.bar((X + x, D + 11.6, z), (X + 0.1 + (x - 0.1) * 0.4, D + 19.0, -28.5 + (z + 28.5) * 0.4), 0.16, "metal", 6)
    for y, f in ((14.0, 0.8), (16.6, 0.58)): top.box((X + 0.1, D + y, -28.5), (1.6 * f + 0.2, 0.1, 1.9 * f + 0.2), "metal")
    top.box((X + 0.1, D + 19.1, -28.5), (1.6, 0.12, 1.6), "metal"); top.dome(X + 0.1, -28.5, D + 19.2, 0.9, "white", 1.15, 14, 0.3); top.bar((X - 2.6, D + 18.0, -28.5), (X + 2.8, D + 18.0, -28.5), 0.08, "metal", 4)
    for x, z, r in ((-2.2, 23.2, 0.95), (2.6, 23.2, 0.95), (2.4, 3.6, 1.1), (-2.2, -31.8, 0.7), (2.4, -24.8, 0.7), (0.2, 16.8, 0.8)): top.dome(X + x, z, D + (13.2 if z > 5 and z < 26 and r != 0.8 else 15.6 if r == 0.8 else 10.2 if z > 0 else 11.6), r, "white", 1.12, 14, 0.35)
    for z in (27.0, 1.5, -22.3, -34.0): top.box((X + 1.5, D + 7.2, z), (0.9, 0.6, 0.6), "hull")
    for z in (-18.5, -9, 0.5): top.bar((X + 3.6, D + 10.2, z), (X + 3.8, D + 18.5, z - 0.3), 0.05, "metal", 4, 0.02)
    for x in (-12, 12): top.bar((x * 0.0 + X + 4.4, D + 6.6, -20 + x), (X + 4.4, D + 7.4, -20 + x), 0.1, "metal")
    # rafts along the island and the deck edge, deck tractors by the island
    for z in list(range(-30, 26, 4)): top.bar((X + 4.95, D + 4.9, z - 0.75), (X + 4.95, D + 4.9, z + 0.75), 0.36, "white", 8); top.box((X + 4.8, D + 4.5, z), (0.3, 0.06, 0.8), "metal")
    for x, z, y in ((8.0, 24.5, 0.1), (8.0, 20.4, 0), (8.0, -27.0, 0), (7.6, -31.5, 0.1), (15.6, -40, 0.4)): top.box((x, D + 0.75, z), (0.8, 0.35, 1.5), "red", y); top.box((x, D + 1.3, z - 0.4), (0.7, 0.25, 0.5), "red", y); [top.box((x + a * 0.75, D + 0.3, z + b * 0.95), (0.15, 0.3, 0.32), "black") for a in (-1, 1) for b in (-1, 1)]
    for z in (-6, -2, 2, 6): top.box((17.6, D + 0.5, z - 46), (0.7, 0.5, 1.2), "hull")

    # nets round the deck
    for s in (-1, 1):
        l = [(s * edge(z), D - 0.05, z) for z in (-116.5, -90, -60, -30, 0, 30, 60, 92, 104, 113)]; nets.fence(l, 1.5, (s, 0.12, 0))
    nets.fence([(-11, D - 0.05, 118.5), (11, D - 0.05, 118.5)], 1.2, (0, 0.12, 1)); nets.fence([(-17.6, D - 0.05, -118.5), (17.6, D - 0.05, -118.5)], 1.4, (0, 0.12, -1))
    q = lambda x0, x1, z0, z1, y: [(X + x0, y, z1), (X + x1, y, z1), (X + x1, y, z0), (X + x0, y, z0), (X + x0, y, z1)]
    for l in (q(-3.9, 4.2, 5.8, 25.0, D + 13.2), q(-4.2, 4.5, -34.2, 27.6, D + 6.6), q(-3.6, 3.9, -33.2, -23.8, D + 11.6), q(-2.9, 3.1, 8.7, 14.1, D + 21.9)): rails.fence(l, 1.05)

    # ---- paint
    s = Skin(dict(PLAN), 11); s.plates(4.2, 2.2, -6); SP = S.SPAN / 2
    s.rect(-SP, S.BOT, SP, -0.35, PLAN["red"]); s.rect(-SP, -0.35, SP, 0.7, PLAN["black"])
    for v in "FB": s.rect(-22, S.BOT, 22, -0.35, PLAN["red"], views=v); s.rect(-22, -0.35, 22, 0.7, PLAN["black"], views=v)
    dim = (96, 100, 103); line = (110, 115, 118)
    for z in (-96, -70, -20, 6, 32): s.rect(z, 11.2, z + 13, 15.6, (52, 55, 57), line, 3); s.rect(z + 1, 11.5, z + 12, 12.3, (120, 125, 128)); s.line([(z + 4.4, 11.4), (z + 4.4, 15.4)], (92, 96, 98), 3); s.line([(z + 8.8, 11.4), (z + 8.8, 15.4)], (92, 96, 98), 3)   # openings below the deck: boats, rafts, winches
    s.rect(-46, 3.2, -38, 7.6, (138, 144, 148), dim, 4); s.rect(56, 11.4, 60.5, 14.4, (58, 61, 63), line, 3)
    for z in np.arange(-88, 80, 7.5):
        for y in (8.4, 13.4): s.port(z + (y > 9) * 2.5, y, 0.28)
    for z in (-60, -28, 0, 44, 66): s.door(z, 7.2, h=2.1); s.louvre(z + 3, 8.0, 2.6, 1.5)
    s.rect(95.5, 8.2, 98.2, 10.6, (44, 46, 48), dim, 3)                      # anchor
    # island walls
    for z in (-31, -24, -10, 4, 14, 24): s.door(z, D + 0.2, h=2.1)
    for z in np.arange(-33, 27, 3.4): s.port(z, D + 4.2, 0.26)
    for z in (-19, -14.5, -10, -5.5, -1): s.louvre(z, D + 7.1, 3.2, 2.2)
    for z in (-28, -6, 10): s.rect(z, D + 1.0, z + 4.2, D + 3.6, (140, 146, 150), dim, 3)
    # stern gate and the numbers of the draught marks
    s.rect(-9.4, 0.2, 9.4, 9.6, (134, 140, 144), dim, 4, "B"); [s.line([(x, 0.3), (x, 9.5)], (118, 124, 128), 3, "B") for x in (-6.2, -3.1, 0, 3.1, 6.2)]
    for x in (-14.4, 12.2): s.rect(x, 10.6, x + 2.2, 14.0, (56, 59, 61), dim, 3, "B")
    # deck markings
    wh, yl, rd = (212, 214, 212), (198, 162, 66), (170, 60, 48); d = lambda pts, c=wh, w=5: s.line(pts, c, w, "T")
    def dash(a, b, x, c, on=3.0, off=3.0, w=5):
        for z in np.arange(a, b, on + off): d([(z, x), (min(b, z + on), x)], c, w)
    d([(-116, -17.6), (112, -17.6)]); dash(-116, 112, 7.2, wh, 4, 4, 6); dash(-112, 112, 7.2, rd, 4, 4, 6); d([(-116, -0.9), (112, -0.9)], wh, 3)
    for k, (x, z) in enumerate(SPOTS, 1):
        a = S.px("T", z - 6.4, x + 6.4); b = S.px("T", z + 6.4, x - 6.4); s.d.ellipse((*a, *b), outline=wh, width=5); a = S.px("T", z - 1.3, x + 1.3); b = S.px("T", z + 1.3, x - 1.3); s.d.ellipse((*a, *b), outline=wh, width=5)
        d([(z - 9.5, x), (z + 9.5, x)], wh, 4); d([(z, x - 7.6), (z, x + 7.6)], wh, 4); _number(s, str(k), z + 9.2, x + 4.4, 3.4)
    for x, z, w, h in LIFTS.values():
        c = [(z - h, x - w), (z + h, x - w), (z + h, x + w), (z - h, x + w), (z - h, x - w)]
        for p, q in zip(c, c[1:]):
            L = math.dist(p, q); n = int(L / 1.6)
            for i in range(0, n, 2): u, v = i / n, (i + 1) / n; d([(p[0] + (q[0] - p[0]) * u, p[1] + (q[1] - p[1]) * u), (p[0] + (q[0] - p[0]) * v, p[1] + (q[1] - p[1]) * v)], (208, 118, 40), 6)
    for z in (-36.5, 29.6): d([(z, 8.4), (z, 18.2)], rd, 5)
    d([(-36.5, 8.4), (29.6, 8.4)], rd, 5)
    for z in np.arange(-114, 114, 6.0): s.line([(z, -18.6), (z, 18.6)], (79, 83, 85), 1, "T")
    s.wear(260, 8, 1.6, 1.6); s.shade([hull.group((255,) * 3), top.group((255,) * 3)])

    # ---- hull numbers: both bows, the bow end of the deck, the stern
    for sg in (1, -1):
        f = lambda L, z, i: through(tuple((p[2], p[i]) for p in reversed(L)), z)
        on = lambda z, y: (sg * (f(W, z, 0) + (y - 0) / (f(N, z, 1)) * (f(N, z, 0) - f(W, z, 0)) + 0.12), y, z)
        z0, z1 = 78.0, 87.0; cols = [z0 + (z1 - z0) * k / 8 for k in range(9)]; u = lambda z: (z - z0) / (z1 - z0) if sg > 0 else 1 - (z - z0) / (z1 - z0); ys = [3.6, 5.2, 6.8, 8.1]
        for a, b in zip(cols, cols[1:]):
            for y0, y1 in zip(ys, ys[1:]): v = lambda y: (y - 3.6) / 4.5; num.add([on(a, y0), on(b, y0), on(b, y1), on(a, y1)], (sg, -0.3, 0.3), "hull", uvs=[(u(a), v(y0)), (u(b), v(y0)), (u(b), v(y1)), (u(a), v(y1))])
    num.add([(5.4, D + 0.04, 102.5), (-5.4, D + 0.04, 102.5), (-5.4, D + 0.04, 107.9), (5.4, D + 0.04, 107.9)], (0, 1, 0), "hull", uvs=[(1, 0), (0, 0), (0, 1), (1, 1)])
    num.add([(15.2, 5.2, -114.2), (11.6, 5.2, -114.2), (11.6, 7.0, -114.2), (15.2, 7.0, -114.2)], (0, 0, -1), "hull", uvs=[(1, 0), (0, 0), (0, 1), (1, 1)])

    lifts = {}
    for n, (x, z, w, h) in LIFTS.items():                                     # lifts are built at their own middle, top at 0
        m = Mesh(); w, h = w - 0.06, h - 0.06; uv = [S.uv_of("T", p) for p in ((x - w, D, z - h), (x + w, D, z - h), (x + w, D, z + h), (x - w, D, z + h))]
        m.add([(-w, 0, -h), (w, 0, -h), (w, 0, h), (-w, 0, h)], (0, 1, 0), "deck", uvs=uv)
        for q, o in (([(-w, -h), (-w, h)], (-1, 0, 0)), ([(w, -h), (w, h)], (1, 0, 0)), ([(-w, -h), (w, -h)], (0, 0, -1)), ([(-w, h), (w, h)], (0, 0, 1))): (a, za), (b, zb) = q; m.add([(a, 0, za), (b, 0, zb), (b, -0.8, zb), (a, -0.8, za)], o, "metal")
        lifts[n] = m
    # simple bodies for hits
    ch = Mesh(); lo = [(0, 100), (4.5, 84), (13, 46), (15.6, 16), (15.6, -114), (0, -114)]; hi = [(0, 117), (11, 112), (17, 100), (18.6, 60), (18.6, -117), (0, -117)]; ch.block(lo, hi, -7.0, D - 0.2, "hull"); ch.both([(x, -7.0, z) for x, z in lo], (0, -1, 0), "hull")
    cs = Mesh(); bx = [(X - 4.3, -34), (X + 4.5, -34), (X + 4.5, 27.5), (X - 4.3, 27.5)]
    for (a, za), (b, zb) in zip(bx, bx[1:] + bx[:1]): cs.add([(a, D, za), (b, D, zb), (b, D + 13, zb), (a, D + 13, za)], ((a + b) / 2 - X, 0, (za + zb) / 2 + 3.2), "hull")
    for y, o in ((D, -1), (D + 13, 1)): cs.add([(a, y, z) for a, z in bx], (0, o, 0), "hull")
    return dict(hull=hull, superstructure=top, railings=rails, nets=nets, hullnumber=num, **lifts, collider_hull=ch, collider_ss=cs), s.img


def _tower(m, X, x0, x1, z0, z1, y0, y1, dx, dz, view, roof):
    """a deckhouse with walls leaning in, standing off the centreline"""
    a = [(X + x0, z0), (X + x1, z0), (X + x1, z1), (X + x0, z1)]; b = [(X + x0 + dx, z0 + dz), (X + x1 - dx, z0 + dz), (X + x1 - dx, z1 - dz), (X + x0 + dx, z1 - dz)]
    for i, o in enumerate(((0, 0.1, -1), (1, 0.1, 0), (0, 0.1, 1), (-1, 0.1, 0))): j = (i + 1) % 4; m.add([(a[i][0], y0, a[i][1]), (a[j][0], y0, a[j][1]), (b[j][0], y1, b[j][1]), (b[i][0], y1, b[i][1])], o, view)
    m.add([(p[0], y1, p[1]) for p in b], (0, 1, 0), roof)


def _number(s, text, z, x, size):
    """a figure on the deck, read from the stern"""
    from PIL import Image, ImageDraw, ImageFont
    h = int(size * S.K); f = ImageFont.truetype("arialbd.ttf", h); t = Image.new("L", (h * 2, h + 8)); ImageDraw.Draw(t).text((0, 0), text, font=f, fill=255); t = t.crop(t.getbbox()).transpose(Image.TRANSVERSE); a = S.px("T", z, x); s.img.paste((212, 214, 212), (int(a[0]) - t.width // 2, int(a[1]) - t.height // 2), t); 


# ================================================================ the ship file
WS = "D:/SteamLibrary/steamapps/workshop/content/1286220/"; CN = WS + "3775128499/"; UNIT = "plan_lhd_type_075"
MATS = "assets/models/ships/materials/"
HELOS = "plan_z-20f,planaf_z-20j,plan_z-8j,plan_z-18ja,plan_z-18fa,plan_z-18y,plan_z-9c,plan_z-9d,plan_z-9f,plan_ka-28,plan_ka-31"
SHIPS = [(31, "Hainan", "2021|"), (32, "Guangxi", "2021|"), (33, "Anhui", "2022|"), (34, "Hubei", "2025|")]


def build(made, variants):
    """from the Type 003 carrier's file: her sensors, HQ-10, 1130 guns, chaff and effects, fewer of each; the flight deck is laid out anew"""
    import os
    from PIL import Image
    at, Ini, MOD = S.at, S.Ini, S.MOD; set_size(); parts, img = type075(); ini = Ini(CN + "vessels/plan_cv_type_003.ini"); old = {k: dict(v) for k, v in ini.s.items()}; D = DECK
    rel = "assets/models/ships/%s/" % UNIT; own = dict(ResourcesMaterialFolder=rel, Material=UNIT + "_mat.ini"); X = 14.0
    ini.set("General", DefaultCameraDistance=4.0, MinCameraDistanceForeAft=2.0, MinCameraDistanceBroadside=0.95, CameraPivotHeight=0.27, Length=237, Beam=38, ArmorType="Minor")
    ini.set("Physics", Displacement=36000, MaxForwardVelocity=23, RudderTurnRate=1.6); ini.set("AI", UnitCostValue=9000, UnitScoreValue=12, Role="Carrier"); ini.set("MainPowerSystem", Type="Diesel", HorsePower=64000, ArmorType="Minor", Collider="coll_engineroom")
    ini.set("ControlSystem", Collider="coll_bridge")
    for k in [k for k in ini.s if k.startswith(("PropulsionSystem", "RudderSystem", "Elevator", "LaunchPoint", "RecoveryPoint", "Taxi", "SensorSystem", "WeaponSystem", "WeaponMagazine", "coll_", "Hangr", "Radar_", "Launch_", "WP_", "Ciws_", "Torpedo", "Air_", "Z18_", "Hull", "Baffle", "Propeller", "Rudder", "Landing", "CombatSystem"))] + ["Measured", "Flag1"]: ini.drop(k)
    sub = []
    def add(name, **kv): ini.set(name, clear=True, **kv); sub.append(name)
    ini.set("Models", clear=True, ResourcesFolder=rel, ResourcesRoot=UNIT + ".obj", ResourcesMesh="hull", ResourcesMaterialFolder=rel, ResourcesMaterial=UNIT + "_mat.ini")
    add("Superstructure", Mesh="superstructure", **own); add("Railings", Mesh="railings", ResourcesMaterialFolder=rel, Material=UNIT + "_rail_mat.ini", CastShadows="False"); add("Nets", Mesh="nets", ResourcesMaterialFolder=rel, Material=UNIT + "_net_mat.ini", CastShadows="False")
    add("Hullnumber", Mesh="hullnumber", ResourcesMaterialFolder="ships/materials/hullnumbers/", Material="hullnumber")
    for n, (x, z, _, _) in LIFTS.items(): add("P27_Lift_" + n[-1], Mesh=n, Position=at(x, D, z), Rotation="0,0,0", **own)
    for n, x in (("P27_Prop_L", -6.2), ("P27_Prop_R", 6.2)): pass
    ini.set("PropulsionSystems", clear=True, NumberOfPropulsionSystems=2); ini.set("RudderSystems", clear=True, NumberOfRudderSystems=2)
    add("Flag1", **dict(old["Flag1"], Position=at(X - 0.2, D + 15.2, -29.5)))
    for i, (n, d) in enumerate((("port", "Right"), ("starboard", "Left")), 1):
        x = -6.2 if i == 1 else 6.2; prop = "Propeller_" + n
        add(prop, **dict(old["Propeller_L1" if i == 1 else "Propeller_R1"], Position=at(x, -5.4, -102.9), Scale="1.0,1.0,1.0"))
        ini.set("PropulsionSystem%d" % i, clear=True, Mount=prop, RotationDirection=d, Collider="coll_screw_" + n); ini.set("RudderSystem%d" % i, clear=True, Mount=prop, Collider="coll_rudder_" + n); ini.s["RudderSystem%d" % i].pop("Mount")
    # ---- flight deck: six spots to port, one aft of the island, two lifts
    keep = dict(old["FlightDeck"]); up = D + 0.02; low = D - 7.5; air = {"planaf_z-20j": 8, "plan_z-8j": 10, "plan_z-20f": 4, "plan_z-18ja": 2}
    ini.set("AirGroup", clear=True, **{k: "Squadron1,%d" % v for k, v in air.items()})
    keep.update(AircraftCapacity=28, AircraftSupported=HELOS, NumberOfElevators=2, NumberOfLaunchPoints=7, NumberOfRecoveryPoints=4, NumberOfTaxiPoints=2, NumberOfTaxiPaths=13, LaunchDelay=10, GroundCrewCount=6, DeckParkSlots=10, SlowTaxiVelocity=6, HelicopterInitialWaypoint="-0.3,300,-0.5",
                HelicopterHoldWaypoints="-1,400,-1.46|-1,400,0", HelicopterHoldStackSeparation=100, FlightDeck_AmmoCapacity="60000/60000", Collider="coll_hangar", ArmorType="Minor"); ini.set("FlightDeck", clear=True, **keep)
    lift = list(LIFTS.values()); near = {1: (1, 2, 3), 2: (4, 5, 6, 7)}
    for n in (1, 2):
        x, z = lift[n - 1][:2]
        ini.set("Elevator%d" % n, clear=True, AssociatedLaunchPoints=",".join(map(str, near[n])), Mesh="P27_Lift_%d" % n, MoveUpAnimation="P27_Lift%d_Up" % n, MoveDownAnimation="P27_Lift%d_Down" % n, SpawnPosition=at(x, low, z - 0.1), RidePosition=at(x, low, z), RequiresFreeLaunchpoint="True")
    for i, (x, z) in enumerate(SPOTS, 1):
        rec = {1: "", 2: "1", 3: "2", 4: "2,3", 5: "3", 6: "4", 7: "4"}[i]; kv = dict(AllowedType="Helicopter")
        if rec: kv["BlocksRecoveryPoints"] = rec
        ini.set("LaunchPoint%d" % i, clear=True, Position=at(x, up, z), Rotation=0, **kv)
    for i, (spot, el, bl, br) in enumerate(((2, 1, "1,2,3", "2"), (3, 1, "2,3,4", "1,3"), (5, 2, "4,5", "2,4"), (6, 2, "5,6,7", "3")), 1):
        x, z = SPOTS[spot - 1]; h = 100 * i; ini.set("RecoveryPoint%d" % i, clear=True, AllowedType="Helicopter", AssociatedElevators=el, BlocksLaunchPoints=bl, BlocksRecoveryPoints=br, Position=at(x, up, z), Rotation=0, LandingInterval=70,
                CircuitWaypoints="-0.03,%d,-1.5|-0.02,%d,-0.3|-0.015,%d,-0.2|-0.015,150,-0.15|-0.015,100,-0.01" % (400 + h, 200 + h // 2, 170 + h // 3))
    lane = 2.4; ini.set("TaxiPoint1", clear=True, Position=at(lane, up, 38.0)); ini.set("TaxiPoint2", clear=True, Position=at(lane, up, -88.0)); paths = [("Elevator1", "TaxiPoint1", ()), ("Elevator2", "TaxiPoint2", ())]
    for i, (x, z) in enumerate(SPOTS, 1): paths.append(("TaxiPoint%d" % (1 if i < 4 else 2), "LaunchPoint%d" % i, ((lane, z - 12),) if i in (1, 2, 4, 5) else ()))
    for i, (spot, el) in enumerate(((2, 1), (3, 1), (5, 2), (6, 2)), 1): paths.append(("RecoveryPoint%d" % i, "Elevator%d" % el, ((lane, SPOTS[spot - 1][1] + (-10 if el == 2 or spot == 2 else 8)),)))
    for i, (a, b, way) in enumerate(paths, 1):
        kv = dict(From=a, To=b); 
        if way: kv["Waypoints"] = "|".join(at(x, up, z) for x, z in way)
        if a[0] == "R": kv["IsBackwards"] = "False"
        ini.set("TaxiPath%d" % i, clear=True, **kv)
    # ---- sensors
    P = dict(ResourcesMeshFolder=MATS, RootMesh="plan_radar.obj", ResourcesMaterialFolder=MATS, Material="plan_parts_mat.ini")
    add("Radar_nav_A", Mesh="plan_radar_6501", Position=at(X + 0.1, D + 16.7, 17.6), Rotation="0,0,0", **P); add("Radar_nav_B", Mesh="plan_radar_6501", Position=at(X + 0.1, D + 12.4, -25.2), Rotation="0,0,0", **P)
    hk = {k: v for k, v in old["Radar_HK_rack_R1"].items() if k not in ("Mesh", "Position", "Rotation", "Parent")}
    for n, z, yaw in (("A", 22.0, 0), ("B", -31.8, 180)):
        add("Radar_HK_rack_" + n, Mesh="radar_hk_rack", Position=at(X + 0.1, D + (13.5 if n == "A" else 11.9), z), Rotation="0,%d,0" % yaw, **hk); add("Radar_HK_radar_" + n, Mesh="radar_hk_radar", Parent="Radar_HK_rack_" + n, Position="0,0.0075,0", **hk)
        for k in ("Radar_HK_rack_", "Radar_HK_radar_"): ini.set(k + n, ResourcesMeshFolder="assets/models/ships/type_003_cv18/", RootMesh="Type_003_cv18.obj")
    d = lambda kind, name, p, box, **kv: dict(Type=kind, SystemName=name, Mount="Dummy", MountPosition=at(*p), Collider=box, **kv); mast = (X + 0.1, D + 18.4, 11.4)
    eyes = [d("Visual", "Optics", (X, D + 11.5, 26.2), "coll_bridge"), d("Visual", "IR-XX_IRS", (X, D + 14.8, 20.5), "coll_bridge"), d("Visual", "IR-XX_IRS", (X, D + 12.6, -33.0), "coll_aft"),
            d("Radar", "LJQ-382", mast, "coll_mast"), d("Radar", "LJQ-364", (X, D + 20.3, -28.5), "coll_aft"), dict(Type="Radar", SystemName="Navigation_radar", Mount="Radar_nav_A", Collider="coll_nav_1"), dict(Type="Radar", SystemName="Navigation_radar", Mount="Radar_nav_B", Collider="coll_aft"),
            dict(Type="Radar", SystemName="LJG-316", Mount="Radar_HK_rack_A", Radar="Radar_HK_radar_A", Collider="coll_bridge"), dict(Type="Radar", SystemName="LJG-316", Mount="Radar_HK_rack_B", Radar="Radar_HK_radar_B", Collider="coll_aft"),
            d("ESM", "RJZ-751_ESM", (X, D + 22, 11.4), "coll_mast"), d("ESM", "RJZ-751_RWR", (X, D + 22, 11.4), "coll_mast"), d("ECM", "RJZ-751_ECM", (X, D + 14.4, 13.0), "coll_mast")]
    ini.set("SensorSystems", clear=True, NumberOfSensorSystems=len(eyes))
    for i, kv in enumerate(eyes, 1): ini.set("SensorSystem%d" % i, clear=True, **kv)
    # ---- weapons
    see = ",".join("SensorSystem%d" % i for i in range(1, 8)); n = 0; arcs = [("-20,160", "20"), ("-200,-20", "-180")]
    for i, ((x, y, z, yaw), (arc, rest)) in enumerate(zip(HQ10, arcs), 1):
        n += 1; b, l = "Launch_Hq10_base_%d" % i, "Launch_Hq10_La_%d" % i; add(b, **dict(old["Launch_Hq10_base_R1"], Position=at(x, y + 1.9, z), Rotation="0,%d,0" % yaw)); add(l, **dict(old["Launch_Hq10_La_R1"], Parent=b))
        ini.set("WeaponSystem%d" % n, clear=True, **dict(old["WeaponSystem1"], Mount=b, ContainerBase=l, Container1=l, FiringArcs=arc, LoadAngles="0," + rest, RestAngles=rest, AssociatedMagazine="WeaponMagazine_hhq10_%d" % i, Collider="coll_hq10_%d" % i)); ini.set("WeaponMagazine_hhq10_%d" % i, clear=True, **dict(old["WeaponMagazine_hhq10_A"], Collider="coll_hq10_%d" % i))
    for i, ((x, y, z, yaw), (arc, rest)) in enumerate(zip(CIWS, (("-170,20", "-30"), ("20,190", "150"))), 1):
        n += 1; names = {}
        for part in ("Case", "Gun_Base1", "Gun_Base2", "Gun"):
            src = dict(old["Ciws_1130_%s_L1" % part]); nm = "Ciws_1130_%s_%d" % (part, i); names[part] = nm
            if "Parent" in src: src["Parent"] = names["Case"] if part != "Gun" else names["Gun_Base1"]
            else: src.update(Position=at(x, y + 1.0, z), Rotation="0,%d,0" % yaw)
            add(nm, **src)
        ini.set("WeaponSystem%d" % n, clear=True, **dict(old["WeaponSystem9"], AssociatedSensors="SensorSystem%d" % (7 + i), AssociatedSearchSensors=see, Mount=names["Case"], ContainerBase=names["Gun_Base1"], Gun=names["Gun"], FiringArcs=arc, RestAngles=rest, AssociatedMagazine="WeaponMagazineCIWS%d" % i, Collider="coll_ciws_%d" % i)); ini.set("WeaponMagazineCIWS%d" % i, clear=True, **dict(old["WeaponMagazineCIWS1"], Collider="coll_ciws_%d" % i))
    for k in range(11, 15):
        n += 1; ini.set("WeaponSystem%d" % n, clear=True, **old["WeaponSystem%d" % k])
    ini.set("WeaponSystems", clear=True, NumberOfWeaponSystems=n)
    # ---- effects and hit boxes
    ini.set("Animations", clear=True, NumberOfAnimationReferences=1, AnimationFile_1="animations_" + UNIT)
    ini.set("Particles", BowWavePosition=at(0, 0, 100), PropWashPosition=at(0, -1, -115), CavitationPosition=at(0, -5, -102), FunnelSmokePosition=at(X, D + 13.9, -9)); ini.set("Foam", HullFoamPosition=at(0, 0, 60), SternFoamPosition=at(0, 0, -116), HullFoamSize=0.13, SternFoamSize=0.45)
    ini.set("Compartments", clear=True, Compartment1FirePosition=at(0, D, 56), Compartment2FirePosition=at(X, D + 11, -9), Compartment3FirePosition=at(0, D, -84))
    boxes = {"coll_hangar": ((0, 12.5, -20), (28, 9, 150)), "coll_engineroom": ((0, -2, -20), (22, 8, 60)), "coll_bridge": ((X, D + 10, 15.5), (9, 7, 21)), "coll_mast": ((X, D + 19, 11.4), (6, 8, 7)), "coll_aft": ((X, D + 13, -28.5), (8, 13, 10)), "coll_nav_1": ((X, D + 16.7, 17.6), (3, 1, 1)),
             "coll_screw_port": ((-6.2, -5.4, -102), (5, 5, 4)), "coll_screw_starboard": ((6.2, -5.4, -102), (5, 5, 4)), "coll_rudder_port": ((-6.2, -4.6, -107), (2, 5, 4)), "coll_rudder_starboard": ((6.2, -4.6, -107), (2, 5, 4))}
    for i, (x, y, z, _) in enumerate(HQ10, 1): boxes["coll_hq10_%d" % i] = ((x, y + 1.9, z), (3, 3.6, 3.6))
    for i, (x, y, z, _) in enumerate(CIWS, 1): boxes["coll_ciws_%d" % i] = ((x, y + 1.6, z), (3.4, 3.6, 3.6))
    ini.set("Colliders", clear=True, UseKinematicCollision="True", NumberOfMeshColliders=2, NumberOfColliders=len(boxes), MeshCollider1="coll_hull", MeshCollider2="coll_ss", **{"Collider%d" % i: b for i, b in enumerate(boxes, 1)})
    ini.set("coll_hull", clear=True, Collider="collider_hull"); ini.set("coll_ss", clear=True, Collider="collider_ss")
    for b, (p, z) in boxes.items(): ini.set(b, clear=True, Collider="Box", Position=at(*p), Rotation="0,0,0", Scale=at(*z))
    ini.set("Submodels", clear=True, **{"SubModel%d" % (i + 1): s for i, s in enumerate(sub)})
    # ---- files
    folder = os.path.join(MOD, "assets", "models", "ships", UNIT); S.materials(folder, rel, UNIT, img); S.write_obj(os.path.join(folder, UNIT + ".obj"), "Type 075 assault ship", list(parts.items()))
    ini.write(os.path.join(MOD, "vessels", UNIT + ".ini"), made + "\nType 075 assault ship (Hainan class): our own hull; sensors, HQ-10, 1130 guns, chaff and effects are those of the Chinese ship mods' Type 003 and Type 054A. 24 helicopters of up to 28, two lifts, seven spots.")
    out = ["# " + made, "[Animations]", "NumberOfAnimations=4"] + ["Animation%d=P27_Lift%d_%s" % (i, k, w) for i, (k, w) in enumerate(((1, "Down"), (1, "Up"), (2, "Down"), (2, "Up")), 1)] + [""]
    for k in (1, 2):
        x, z = lift[k - 1][:2]
        for w, a, b in (("Down", D, D - 7.5), ("Up", D - 7.5, D)):
            out += ["[P27_Lift%d_%s]" % (k, w), "NumberOfSequencesToPlay=1", "Sequence1=P27_Lift%d_%sSeq" % (k, w), "Sequence1_Model=P27_Lift_%d" % k, "", "[P27_Lift%d_%sSeq]" % (k, w), "NumberOfSteps=2"]
            for i, (t, y) in enumerate(((0, a), (7, b)), 1): out += ["Time%d=%d" % (i, t), "PositionX%d=%.5g" % (i, x / 70), "PositionY%d=%.5g" % (i, y / 70), "PositionZ%d=%.5g" % (i, z / 70), "Smoothness%d=EaseInOut" % i]
            out += [""]
    open(os.path.join(MOD, "animations", "animations_%s.ini" % UNIT), "w", newline="\r\n").write("\n".join(out))
    f = rel + "numbers/"; os.makedirs(os.path.join(MOD, f), exist_ok=True)
    for no, _, _ in SHIPS: S.digits(str(no), 128, (232, 234, 234)).save(os.path.join(MOD, f, "lhd-%d.png" % no))
    variants(UNIT, [("%s (%d)" % (w, no), "lhd-%d.png" % no, date) for no, w, date in SHIPS], f); p = os.path.join(MOD, "vessels", UNIT + "_variants.ini"); t = open(p).read(); open(p, "w", newline="\r\n").write(t.replace("FlagTexture=flag_us", "FlagTexture=flag_china").replace("Nation=US", "Nation=China"))
    # ---- pictures
    import render
    tex = np.asarray(img); g = [parts[k].group(tex) for k in ("hull", "superstructure")] + [parts[n].moved(np.array((x, D, z))).group(tex) for n, (x, z, _, _) in LIFTS.items()]; load = {}
    def other(file, name, p, yaw):
        if file not in load: load[file] = render.load_obj(CN + MATS + file)
        V, VT, VN, O = load[file]; g.append(S.placed((V * 70, VT, VN, O[name]), p, yaw, (150, 156, 160)))
    for x, y, z, yaw in HQ10: other("hhq10_launcher.obj", "hhq10_base1", (x, y + 1.9, z), yaw); other("hhq10_launcher.obj", "hhq10_launcher_24x", (x, y + 1.9, z), yaw)
    for x, y, z, yaw in CIWS: other("plan_ciws_1130.obj", "plan_ciws_1130_case2", (x, y + 1.0, z), yaw); other("plan_ciws_1130.obj", "plan_ciws_1130_gun_base1", (x, y + 1.0, z), yaw)
    render.render(g, 90, 0, 1400, ss=3, exposure=1.15).save(os.path.join(MOD, "ui", "profiles", UNIT + ".png"), optimize=True); top = render.render(g, 90, 89.9, 1400, ss=2, exposure=1.0); top = top.crop(top.getbbox())
    if top.width > top.height: top = top.rotate(90, expand=True)
    top.resize((512, round(top.height * 512 / top.width))).save(os.path.join(MOD, "ui", "plans", UNIT + ".png"), optimize=True)
    return UNIT, ["Type=LHD,Landing Ship", "Default=Type 075 Hainan-class,Hainan", "DefaultDescription=The Type 075 is China's first big-deck assault ship: 237 metres, a full-length flight deck with seven helicopter spots, and a well deck for landing craft behind the stern gate. It carries up to about thirty helicopters, which land troops, hunt submarines and watch the air. It defends itself with two HQ-10 launchers and two 30 mm guns and otherwise depends on its escorts."] + ["Variant%d=%s (%d),%s" % (i, w, no, w) for i, (no, w, _) in enumerate(SHIPS, 1)]
