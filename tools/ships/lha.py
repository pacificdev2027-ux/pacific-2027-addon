"""The America class (LHA-6): 257 m, her own hull, flight deck and island, after public photographs. The deck keeps the places the installed Euromod Wasp uses for lifts, hangar and
helicopter spots, so everything that moves on it works as it does there; weapons, radars and lifts' movements are the Wasp's. Same axes as designs.py."""
import math, os
import numpy as np
from PIL import Image
import shipkit as S, designs, deckpark
from shipkit import Mesh, Skin, through
from lhd import _tower, _number

UNIT = "usn_lha_america"; WASP = "ships/usn_lhd_wasp/"
D = 21.0                                                                     # flight deck above the water
L1, L2 = -89.04, -43.63                                                      # middle of the starboard and the port lift
NAMES = [(6, "America", "2014|"), (7, "Tripoli", "2020|"), (8, "Bougainville", "2026|"), (9, "Fallujah", "2027|"), (10, "Helmand Province", "2027|")]
SPOTS = [104.4, 70.5, 35.7, 0.2, -57.0, -93.5]
# what stands on the island and at its feet: section, hit box, place
MOVE = {"Nav_Radar": ("coll_navradar", (15.6, 39.2, 11.6)), "SPN_43": ("coll_spn43", (13.2, 45.4, -31.2)), "SPS_67": ("coll_sps67", (13.2, 43.0, 5.4)), "SPS_48": ("coll_sps48", (13.2, 47.0, 1.75)), "SPS_49": ("coll_sps49", (13.2, 34.6, -36.4)),
        "MK_23_TAS": ("coll_mk23_tas", (13.2, 52.9, -27.0)), "MK95_Mount_1": ("coll_mk95_1", (11.4, 37.6, 10.6)), "MK95_Mount_2": ("coll_mk95_2", (15.4, 33.4, -42.2)), "CIWS_1": ("coll_ciws_fwd", (13.2, 33.7, 18.6))}


def set_size(span=270.0, top=56.0, bot=-9.0, halfw=32.0):
    S.SPAN = span; S.K = S.SIZE / S.SPAN; S.TOP, S.BOT, S.HALFW = top, bot, halfw; S.SIDE_H, S.DECK_H = int((S.TOP - S.BOT) * S.K), int(2 * S.HALFW * S.K)
    S.ROW = {"R": 0, "L": S.SIDE_H, "T": 2 * S.SIDE_H, "F": 2 * S.SIDE_H + S.DECK_H, "B": 2 * S.SIDE_H + S.DECK_H}; S.COL = {"R": 0, "L": 0, "T": 0, "F": 0, "B": S.DECK_H + 6}; S.Z0 = (2 * (S.DECK_H + 6) + 20, S.ROW["F"] + 20)


def lines(zs, back, front):
    """hull lines from (z, half width) and (z, y) points; forward of `front` the stations close up to each line's own bow end"""
    def ln(zb, hw, y):
        z1 = zb - 30; return [(through(hw, q), through(y, q), q) for z in zs for q in ((z if z < z1 else z1 + (z - z1) * 30 / (front - z1)),)]
    return ln


def band(m, cx, pts, y, h, out, step=1.3):
    """a row of leaning windows round a closed outline of (x, z) points"""
    n = len(pts); mx, mz = sum(p[0] for p in pts) / n, sum(p[1] for p in pts) / n; b = [(x + out * np.sign(x - mx), z + out * np.sign(z - mz)) for x, z in pts]
    for i in range(n):
        j = (i + 1) % n; q = [(pts[i][0], y, pts[i][1]), (pts[j][0], y, pts[j][1]), (b[j][0], y + h, b[j][1]), (b[i][0], y + h, b[i][1])]; dx, dz = pts[j][0] - pts[i][0], pts[j][1] - pts[i][1]; o = np.array((-dz, 0, dx)); o = o if o @ np.array(((q[0][0] + q[1][0]) / 2 - mx, 0, (q[0][2] + q[1][2]) / 2 - mz)) > 0 else -o
        m.add(q, o, "glass"); k = max(2, int(math.hypot(dx, dz) / step))
        for t in range(k + 1): u = t / k; q0, q1 = np.array(q[0]) * (1 - u) + np.array(q[1]) * u, np.array(q[3]) * (1 - u) + np.array(q[2]) * u; m.bar(q0, q1, 0.10, "door", 4)
    c = lambda f: [(mx + (x - mx) * f, z0) for x, z0 in b]
    lid = [(x + 0.25 * np.sign(x - mx), z + 0.25 * np.sign(z - mz)) for x, z in b]
    for i in range(n):
        j = (i + 1) % n; q = [(lid[i][0], y + h, lid[i][1]), (lid[j][0], y + h, lid[j][1]), (lid[j][0], y + h + 0.35, lid[j][1]), (lid[i][0], y + h + 0.35, lid[i][1])]; o = np.array(((q[0][0] + q[1][0]) / 2 - mx, 0, (q[0][2] + q[1][2]) / 2 - mz)); m.add(q, o, "hull")
    m.add([(x, y + h + 0.35, z) for x, z in lid], (0, 1, 0), "deck"); m.add([(x, y + h, z) for x, z in lid], (0, -1, 0), "hull")


def uvbox(x0, y0, x1, y1): return [(x0 / 512, 1 - y1 / 512), (x1 / 512, 1 - y1 / 512), (x1 / 512, 1 - y0 / 512), (x0 / 512, 1 - y0 / 512)]    # corners of the number picture: lower left, lower right, upper right, upper left


def america():
    hull, top, rails, nets, num = Mesh(), Mesh(), Mesh(), Mesh(), Mesh()
    # ---- hull: sections from the bow aft; E under the flight deck's plate, U and N the edges of the lift openings, W waterline, B bilge, C keel
    zs = [131, 129, 126, 121, 114, 105, 94, 82, 68, 52, 34, 10, -14, L2 + 8.4, L2 - 8.4, -66, L1 + 8.4, L1 - 8.4, -110, -125, -131.5]; ln = lines(zs, -131.5, 131)
    E = ln(126, ((-131.5, 16.3), (56, 16.3), (80, 16.1), (100, 15.4), (114, 13.9), (122, 12.4), (126, 11.4)), ((-131.5, D - 1.4), (126, D - 1.4)))
    U = ln(124, ((-131.5, 16.3), (54, 16.3), (78, 15.3), (98, 12.6), (112, 9.0), (124, 5.2)), ((-131.5, 18.0), (50, 18.0), (124, 16.6)))
    N = ln(121, ((-131.5, 16.2), (48, 16.2), (74, 13.3), (95, 7.9), (110, 3.4), (121, 0.2)), ((-131.5, 10.6), (40, 10.6), (121, 9.8)))
    W = ln(116.5, ((-131.5, 14.9), (-108, 16.0), (28, 16.15), (54, 14.2), (76, 9.8), (96, 4.9), (116.5, 0.06)), ((-131.5, 0), (116.5, 0)))
    B = ln(115.5, ((-131.5, 12.6), (-100, 14.8), (28, 15.0), (54, 12.0), (76, 7.4), (96, 3.0), (115.5, 0.7)), ((-131.5, -1.4), (-104, -4.8), (-76, -6.4), (115.5, -6.2)))
    C = ln(114.5, ((-131.5, 9.0), (-90, 11.0), (28, 11.4), (54, 7.6), (76, 3.8), (96, 1.4), (114.5, 0.5)), ((-131.5, -1.8), (-104, -5.6), (-74, -8.0), (114.5, -7.8)))
    k5 = zs.index(-125); mix = lambda A, Z, t: [tuple(np.array(a) * (1 - t) + np.array(b) * t) for a, b in zip(A, Z)]
    EU = [[r[i] for i in range(k5 + 1)] for r in (E, U)]; hull.surface([mix(*EU, k) for k in (0, 0.5, 1)])
    hull.surface([mix(N, W, t) for t in (0, 0.33, 0.66, 1)]); hull.surface([W, B, C], view="under"); hull.strip([(0, y, z) for _, y, z in C], C, (0, -1, 0), view="under")
    for s, c in ((1, L1), (-1, L2)):                                         # the band with the hangar's openings: one to starboard aft, one to port
        m = np.array([s, 1, 1]); runs = [[i for i in range(k5 + 1) if zs[i] >= c + 8.4], [i for i in range(k5 + 1) if zs[i] <= c - 8.4]]
        for r in runs: hull.strip([U[i] * m for i in r], [N[i] * m for i in r], (s, 0, 0.1), view="R" if s > 0 else "L", mirror=False)
        for z, o in ((c + 8.4, -1), (c - 8.4, 1)): hull.add([(s * 15.0, 10.6, z), (s * 16.25, 10.6, z), (s * 16.3, 18, z), (s * 15.0, 18, z)], (0, 0, o), "dark")
        hull.add([(s * 15.0, 18, c + 8.4), (s * 16.3, 18, c + 8.4), (s * 16.3, 18, c - 8.4), (s * 15.0, 18, c - 8.4)], (0, -1, 0), "dark"); hull.add([(s * 15.0, 10.6, c + 8.4), (s * 16.25, 10.6, c + 8.4), (s * 16.25, 10.6, c - 8.4), (s * 15.0, 10.6, c - 8.4)], (0, 1, 0), "deck")
    for a, b in ((E, U), (U, N), (N, W), (W, B), (B, C)): hull.add([a[0], b[0], (-b[0][0],) + b[0][1:], (-a[0][0],) + a[0][1:]], (0, 0, 1), "hull" if a in (E, U, N) else "red")
    # stern: closed, with a ledge for the after weapons under the end of the flight deck
    F_ = 14.05; w5, w6 = 16.28, 16.24; hull.both([(w5, F_, -125), (w6, F_, -131.5), (16.2, 10.6, -131.5), (16.2, 10.6, -125)], (1, 0, 0), None); hull.both([(0, F_, -125), (w5, F_, -125), (w6, F_, -131.5), (0, F_, -131.5)], (0, 1, 0), "deck")
    hull.both([(0, F_, -125), (w5, F_, -125), (16.3, D - 1.4, -125), (0, D - 1.4, -125)], (0, 0, -1), "dark"); e = lambda A: (A[-1][0], A[-1][1], -131.5)
    hull.both([(0, C[-1][1], -131.5), e(C), e(B), e(W), e(N), (w6, F_, -131.5), (0, F_, -131.5)], (0, 0, -1), "B")
    top.cone(0, -128.4, F_, 18.2, 1.9, 1.7, "hull", 12); top.box((0, 18.12, -128.4), (2.3, 0.12, 2.2), "metal")                          # the after Sea Sparrow stands on a pedestal
    for x in (-14.4, 14.4): top.cone(x, -127.6, F_, 14.75, 1.6, 1.5, "hull", 12)
    # bulbous bow
    hull.dome(0, 115.2, -7.9, 2.0, "red", 1.0); hull.bar((0, -6.3, 92), (0, -6.3, 115.4), 1.2, "red", 14, 1.95)

    # ---- flight deck: one plate, wider than the hull, cut back where the lifts hang at its edge
    P = ((-125, 16.4), (-122.6, 17.9), (118, 17.9), (125, 17.5), (128.8, 16.3)); g = 0.02
    def outline(c): return [(z, w) for z, w in P if z < c] + [(c - 9.05 - g, 17.9), (c - 9.05, 16.42), (c + 9.05, 16.42), (c + 9.05 + g, 17.9)] + [(z, w) for z, w in P if z > c]
    R, Lp = outline(L1), outline(L2); R.sort(); Lp.sort(); eR = lambda z: float(np.interp(z, *zip(*R))); eL = lambda z: float(np.interp(z, *zip(*Lp)))
    cuts = sorted({z for z, _ in R} | {z for z, _ in Lp} | set(range(-120, 120, 24)))
    for a, b in zip(cuts, cuts[1:]):
        if b - a > 1e-6: hull.add([(-eL(a), D, a), (eR(a), D, a), (eR(b), D, b), (-eL(b), D, b)], (0, 1, 0), "T"); hull.add([(-eL(a), D - 1.4, a), (eR(a), D - 1.4, a), (eR(b), D - 1.4, b), (-eL(b), D - 1.4, b)], (0, -1, 0), "dark")
    for s, Q in ((1, R), (-1, Lp)):
        for (z0, w0), (z1, w1) in zip(Q, Q[1:]):
            o = (s * (z1 - z0), 0, w0 - w1); hull.add([(s * w0, D, z0), (s * w1, D, z1), (s * w1, D - 1.4, z1), (s * w0, D - 1.4, z0)], o, None if z1 - z0 > 1 else "hull")
    for z, s in ((128.8, 1), (-125, -1)): hull.add([(-eL(z), D, z), (eR(z), D, z), (eR(z), D - (1.4 if s < 0 else 2.6), z), (-eL(z), D - (1.4 if s < 0 else 2.6), z)], (0, 0, s), None)
    # the overhang's slanting underside
    hw = lambda z: through(tuple((p[2], p[0]) for p in reversed(E)), min(126, max(-131.5, z)))
    for s, f, c in ((1, eR, L1), (-1, eL, L2)):
        for z0, z1 in ((-124.9, c - 9.2), (c + 9.2, 96), (96, 126)):
            zz = np.linspace(z0, z1, 6); hull.strip([(s * f(z), D - 1.4, z) for z in zz], [(s * (hw(z) - 0.03), D - 3.6, z) for z in zz], (s, -0.8, 0), view="hull", mirror=False)
    for s in (1, -1):                                                        # the broad curved front under the deck
        f = eR if s > 0 else eL; a, b, c_, d_ = (s * f(126), D - 1.4, 126), (s * f(128.8), D - 2.6, 128.8), (s * f(128.8), D - 1.4, 128.8), (s * hw(126), D - 3.9, 126); hull.add([a, c_, b], (s, 0, 0.6), None); hull.add([a, b, d_], (s, -0.8, 0.4), "hull"); hull.add([(0, D - 2.6, 128.8), b, d_, (0, D - 3.9, 126)], (0, -0.7, 0.7), "hull")
    # weapon and boat platforms on the sides
    def ledge(s, z, x1, y, l, w=1.0):
        """a sponson: flat top, a low rim, the underside running back into the hull"""
        q = lambda x, yy, zz: (s * x, yy, zz); e, i = 0.55, 16.0; z0, z1 = z - l, z + l
        hull.add([q(i, y, z0), q(x1, y, z0), q(x1, y, z1), q(i, y, z1)], (0, 1, 0), "deck"); hull.add([q(x1, y, z0), q(x1, y, z1), q(x1, y - e, z1), q(x1, y - e, z0)], (s, 0, 0), "hull")
        zz = lambda k: (z0 + 0.22 * l * k, z1 - 0.22 * l * k); a, b = zz(1); lo = y - e - (x1 - i) * 0.62; hull.add([q(x1, y - e, z0), q(x1, y - e, z1), q(i, lo, b), q(i, lo, a)], (s * 0.6, -0.8, 0), "hull")
        for zo, zi, o in ((z0, a, -1), (z1, b, 1)): hull.add([q(i, y, zo), q(x1, y, zo), q(x1, y - e, zo), q(i, lo, zi)], (0, -0.2, o), "hull")
        rails.fence([q(16.4, y, z1), q(x1, y, z1), q(x1, y, z0), q(16.4, y, z0)], 1.1)
    SPON = [(-1, -2.9, 23.0, 17.36, 2.8), (1, -21.8, 23.4, 17.78, 2.8), (1, 50, 21.6, 16.4, 4.2), (-1, 62, 21.4, 16.4, 4.6), (-1, -100, 21.0, 16.2, 6.0), (1, 4.0, 21.2, 16.4, 3.6), (-1, -23.0, 21.4, 16.4, 3.4)]
    for a in SPON: ledge(*a)
    for s, z in ((1, 50), (1, 4.0), (-1, 62), (-1, -23.0), (-1, -100)):      # what stands on them: a radome or a winch, lockers
        top.dome(s * 19.6, z + 1.8, 16.4, 0.95, "white", 1.1, 12, 0.5) if z in (50, -23.0, 62) else top.box((s * 19.3, 17.1, z + 1.2), (0.9, 0.7, 1.2), "hull"); top.box((s * 18.4, 16.9, z - 1.6), (0.7, 0.55, 0.9), "metal"); top.box((s * 20.2, 16.85, z - 0.6), (0.35, 0.45, 0.5), "white")
    # the catwalks under both deck edges, with the life rafts in their racks
    CW = D - 2.1
    for s, c, stop in ((1, L1, 104), (-1, L2, 104)):
        for z0, z1 in ((-121, c - 10.2), (c + 10.2, stop)):
            xo, xi = 19.55, 17.2; Q = lambda x, y, z: (s * x, y, z); hull.add([Q(xi, CW, z0), Q(xo, CW, z0), Q(xo, CW, z1), Q(xi, CW, z1)], (0, 1, 0), "deck"); hull.add([Q(xi, CW - 0.16, z0), Q(xo, CW - 0.16, z0), Q(xo, CW - 0.16, z1), Q(xi, CW - 0.16, z1)], (0, -1, 0), "dark"); hull.add([Q(xo, CW, z0), Q(xo, CW, z1), Q(xo, CW - 0.16, z1), Q(xo, CW - 0.16, z0)], (s, 0, 0), "hull")
            rails.fence([Q(17.9, CW, z0), Q(xo, CW, z0), Q(xo, CW, z1), Q(17.9, CW, z1)], 1.1)
            for k, z in enumerate(np.arange(z0 + 1.2, z1 - 0.6, 3.05)):
                gap = any(a[0] == s and abs(z - a[1]) < a[4] + 1.0 and a[3] > 17 for a in SPON)
                top.bar(Q(16.6, CW - 2.0, z), Q(xo - 0.1, CW - 0.12, z), 0.09, "hull", 4)
                if gap or k % 9 == 8: top.box(Q(18.6, CW + 0.62, z), (0.45, 0.6, 0.55), "hull"); continue
                top.box(Q(19.75, CW + 0.55, z + 1.5), (0.40, 0.05, 1.25), "metal")
                for dz in (0.88, 2.12): top.bar(Q(19.75, CW + 1.0, z + dz - 0.55), Q(19.75, CW + 1.0, z + dz + 0.55), 0.40, "white", 8)
    for s, z in ((1, 34), (1, 14), (-1, 26)):                                # boats in recesses under the deck
        hull.box((s * 16.9, 13.1, z), (0.8, 0.12, 5.0), "metal"); top.bar((s * 16.95, 13.95, z - 3.6), (s * 16.95, 13.95, z + 2.6), 0.62, "black", 8); top.bar((s * 16.95, 13.95, z + 2.6), (s * 16.95, 14.3, z + 4.0), 0.60, "black", 8, 0.2)
        for q in (-3.4, 3.4): top.bar((s * 16.4, 17.8, z + q), (s * 17.7, 17.2, z + q), 0.16, "metal"); top.bar((s * 17.7, 17.2, z + q), (s * 17.1, 14.5, z + q), 0.05, "metal", 4)

    fz = lambda L, z, i: through(tuple((p[2], p[i]) for p in reversed(L)), z)
    for s in (1, -1):                                                        # anchors in their bolsters under the flare, painted yellow as on the ship
        x = fz(N, 108, 0) + 0.7; y = fz(N, 108, 1); top.bar((s * (x - 1.6), y + 0.6, 108), (s * (x + 0.5), y + 0.3, 108.4), 0.95, "hull", 10, 0.8); top.bar((s * (x + 0.7), y + 0.7, 108.4), (s * (x + 0.8), y - 1.5, 108.4), 0.22, "yellow"); top.box((s * (x + 0.8), y - 1.5, 108.4), (0.28, 0.4, 1.25), "yellow")
    # stern: lockers, winches and a screen on the ledge under the overhang
    for x, z, a, b, c in ((-9.0, -127.0, 1.6, 1.3, 1.2), (8.2, -126.6, 2.2, 1.5, 1.0), (-5.2, -126.2, 1.2, 0.9, 0.8), (4.6, -130.0, 0.8, 0.5, 0.8), (-11.0, -130.2, 0.6, 0.5, 0.8)): top.box((x, F_ + b, z), (a, b, c), "hull")
    for s in (1, -1): hull.box((s * 14.2, 7.4, -131.9), (1.1, 1.6, 0.35), "hull"); top.bar((s * 12.2, 10.0, -132.0), (s * 12.2, 3.0, -132.0), 0.14, "metal")

    # ---- the island
    X = 13.2; T = lambda x0, x1, z0, z1, y0, y1, dx=0.25, dz=0.35, view=None, roof="deck": _tower(top, X, x0, x1, z0, z1, y0, y1, dx, dz, view, roof)
    T(-4.9, 4.9, -45.5, 27.5, D, 27.6, 0.25, 0.5)                             # long base
    T(-4.4, 4.4, 27.0, 47.5, D, 24.38, 0.2, 0.6)                              # low block ahead of it, with the forward launchers
    T(-4.6, 4.6, -0.5, 25.4, 27.6, 31.4, 0.15, 0.5); T(-4.3, 4.3, 6.0, 22.8, 31.2, 33.65, 0.1, 0.2)        # bridge
    band(top, X, [(X - 4.6, 14.0), (X - 4.6, 22.6), (X - 3.2, 24.9), (X + 3.2, 24.9), (X + 4.6, 22.6), (X + 4.6, 14.0)], 31.5, 1.75, 0.35)
    band(top, X, [(X - 4.75, 17.0), (X - 4.75, 24.2), (X - 3.6, 25.3), (X + 3.6, 25.3), (X + 4.75, 24.2), (X + 4.75, 17.0)], 28.6, 1.2, 0.18)
    T(-3.4, 3.4, -2.6, 13.6, 31.4, 37.5, 0.3, 0.5)
    for s in (-1, 1): top.box((X + s * 6.1, 31.0, 20.5), (1.7, 0.12, 2.0), "hull"); top.box((X + s * 7.75, 31.6, 20.5), (0.08, 0.6, 2.0), "hull"); top.box((X + s * 6.1, 31.6, 22.5), (1.7, 0.6, 0.08), "hull"); top.bar((X + s * 4.7, 29.2, 20.5), (X + s * 7.2, 30.9, 20.5), 0.12, "hull")      # bridge wings
    # forward mast: a tapered tower, the big flat radar on top of it
    def plat(x, y, z, a, b, clutter=1):
        """a mast platform: grating, rim, braces to the column, railing, small aerials"""
        top.box((x, y, z), (a, 0.09, b), "metal"); rails.fence([(x - a, y, z - b), (x + a, y, z - b), (x + a, y, z + b), (x - a, y, z + b), (x - a, y, z - b)], 1.0)
        for i, j in ((-1, -1), (1, -1), (1, 1), (-1, 1)): top.bar((x + i * 0.5, y - 1.5, z + j * 0.5), (x + i * a * 0.9, y - 0.1, z + j * b * 0.9), 0.08, "hull", 4); top.bar((x + i * a, y, z + j * b), (x + i * a, y + 1.05, z + j * b), 0.05, "metal", 4)
        for i, j in ((-1, -1), (1, -1), (1, 1), (-1, 1)): p, q = (x + i * a, y + 1.05, z + j * b), (x - j * a, y + 1.05, z + i * b); top.bar(p, q, 0.045, "metal", 4)
        if clutter: top.box((x - a * 0.7, y + 0.55, z + b * 0.6), (0.3, 0.45, 0.3), "white"); top.box((x + a * 0.72, y + 0.45, z - b * 0.6), (0.25, 0.35, 0.35), "hull"); top.cone(x + a * 0.7, z + b * 0.7, y, y + 1.3, 0.22, 0.16, "white", 8)
    def yard(x, y, z, w):
        top.bar((x - w, y, z), (x + w, y, z), 0.13, "metal")
        for k in (-1, -0.82, -0.62, -0.42, 0.42, 0.62, 0.82, 1): top.bar((x + k * w, y, z), (x + k * w, y + (1.9 if abs(k) in (1, 0.62) else 0.9), z), 0.06, "metal", 4); top.bar((x + k * w, y, z), (x + k * w, y - 0.6, z), 0.09, "white" if abs(k) == 0.82 else "metal", 5)
        for k in (-1, 1): top.bar((x + k * w * 0.75, y, z), (x + k * 0.7, y - 2.0, z), 0.08, "metal", 4)
    top.cone(X, 1.75, 37.5, 45.9, 1.25, 0.95, "hull", 14); top.cone(X, 1.75, 37.5, 38.6, 1.9, 1.3, "hull", 14); [top.bar((X + a * 2.3, 37.5, 1.75 + b * 2.2), (X + a * 0.7, 43.0, 1.75 + b * 0.6), 0.2, "hull") for a in (-1, 1) for b in (-1, 1)]
    plat(X, 46.0, 1.75, 2.4, 2.2, 0); plat(X, 42.4, 3.2, 2.6, 3.4); plat(X, 39.9, 1.0, 2.9, 2.6)
    yard(X, 41.4, 1.6, 6.4); yard(X, 44.4, 1.6, 5.2); top.bar((X + 1.9, 46.0, 0.2), (X + 1.9, 50.8, 0.2), 0.09, "metal", 5, 0.04)
    # uptakes: two broad boxes leaning outboard, black tops
    for z0, z1 in ((-14.6, -3.4), (-24.6, -16.0)):
        a = [(X - 3.6, z0), (X + 4.6, z0), (X + 4.6, z1), (X - 3.6, z1)]; b = [(X - 2.3, z0 + 0.7), (X + 5.6, z0 + 0.7), (X + 5.6, z1 - 0.7), (X - 2.3, z1 - 0.7)]
        for y0, y1, p, q, v in ((27.6, 37.4, a, b, None), (37.4, 38.6, b, b, "black")):
            for i, o in enumerate(((0, 0, -1), (1, -0.1, 0), (0, 0, 1), (-1, 0.1, 0))): j = (i + 1) % 4; top.add([(p[i][0], y0, p[i][1]), (p[j][0], y0, p[j][1]), (q[j][0], y1, q[j][1]), (q[i][0], y1, q[i][1])], o, v)
        top.add([(x, 38.6, z) for x, z in b], (0, 1, 0), "black"); n = 3 if z1 - z0 > 10 else 2
        for k in range(n): zc = z0 + 0.7 + (z1 - z0 - 1.4) * (k + 0.5) / n; top.cone(X + 0.1, zc, 38.5, 39.2, 0.85, 0.8, "metal", 12); top.cone(X + 0.1, zc, 39.2, 39.25, 0.68, 0.68, "black", 12); top.cone(X + 3.3, zc, 38.5, 39.2, 0.85, 0.8, "metal", 12); top.cone(X + 3.3, zc, 39.2, 39.25, 0.68, 0.68, "black", 12)
    # after mast on its block, taller, with crossed yards; flight control aft
    T(-3.0, 3.0, -32.6, -24.8, 27.6, 38.2, 0.4, 0.5); top.cone(X, -27.0, 38.2, 52.2, 1.3, 0.8, "hull", 14); top.cone(X, -27.0, 38.2, 39.6, 2.0, 1.35, "hull", 14); [top.bar((X + a * 2.4, 38.2, -27.0 + b * 2.6), (X + a * 0.6, 45.5, -27.0 + b * 0.6), 0.22, "hull") for a in (-1, 1) for b in (-1, 1)]
    plat(X, 52.4, -27.0, 2.3, 2.3, 0); plat(X, 48.8, -27.4, 2.6, 2.8); plat(X, 44.6, -28.6, 2.7, 4.2); plat(X, 41.2, -27.0, 3.2, 2.8)
    yard(X, 42.8, -27.0, 7.0); yard(X, 46.8, -27.0, 7.6); yard(X, 50.6, -27.0, 5.0); yard(X + 1.2, 58.0, -28.3, 2.2)
    top.bar((X + 1.2, 52.4, -28.2), (X + 1.2, 61.8, -28.4), 0.26, "metal", 8, 0.12); top.dome(X + 1.2, -28.4, 61.4, 0.5, "white", 1.4, 10); top.cone(X + 1.2, -28.3, 54.4, 55.8, 0.55, 0.55, "white", 10); top.cone(X + 1.2, -28.3, 59.4, 60.2, 0.42, 0.42, "white", 10)
    for s in (-1, 1): top.dome(X + s * 3.7, -27.0, 44.7, 0.75, "white", 1.1, 12, 0.2); top.box((X + s * 3.4, 44.6, -27.0), (1.0, 0.1, 0.9), "metal"); top.dome(X + s * 3.6, -30.8, 38.2, 1.05, "white", 1.1, 12, 0.4); top.box((X + s * 3.4, 38.1, -30.8), (1.2, 0.1, 1.2), "hull")
    T(-4.6, 4.4, -45.0, -32.8, 27.6, 33.4, 0.15, 0.3); band(top, X, [(X - 5.3, -44.0), (X - 5.3, -34.0), (X - 3.0, -34.0), (X - 3.0, -44.0)], 30.0, 1.7, 0.4); top.box((X - 4.6, 29.9, -39), (0.9, 0.12, 5.2), "hull"); top.cone(X, -36.4, 33.4, 34.6, 1.0, 0.9, "hull", 12)
    # galleries round the island at two heights, with posts, ladders, lamps and fire stations
    for y, z0, z1, w in ((24.5, -44.6, 26.4, 5.0), (27.62, -44.8, 26.6, 4.9), (31.42, -0.4, 14.0, 4.75)):
        for s in (-1, 1):
            xo = X + s * (w + 1.0); top.box((X + s * (w + 0.35), y - 0.07, (z0 + z1) / 2), (0.68, 0.07, (z1 - z0) / 2), "metal"); rails.fence([(X + s * (w - 0.2), y, z0), (xo, y, z0), (xo, y, z1), (X + s * (w - 0.2), y, z1)], 1.05); n = int((z1 - z0) / 2.4)
            top.bar((xo, y + 1.05, z0), (xo, y + 1.05, z1), 0.045, "metal", 4); top.bar((xo, y + 0.55, z0), (xo, y + 0.55, z1), 0.03, "metal", 4)
            for k in range(n + 1):
                z = z0 + (z1 - z0) * k / n; top.bar((xo, y - 0.1, z), (xo, y + 1.05, z), 0.045, "metal", 4)
                if k % 2 == 0: top.bar((xo - s * 0.05, y - 0.1, z), (X + s * (w - 0.1), y - 1.0, z), 0.06, "hull", 4)
    for z, y0, y1 in ((21.0, D, 24.5), (-6.0, D, 24.5), (-34.0, D, 24.5), (12.0, 24.5, 27.6), (-20.0, 24.5, 27.6), (8.0, 27.6, 31.4)):
        for s in (-1, 1):
            for d in (0, 0.7): top.bar((X + s * 5.75, y0, z + d), (X + s * 5.75, y1, z + d + (y1 - y0) * 0.75), 0.06, "metal", 4)
            for k in range(1, 9): u = k / 9; top.bar((X + s * 5.75, y0 + (y1 - y0) * u, z + (y1 - y0) * 0.75 * u), (X + s * 5.75, y0 + (y1 - y0) * u, z + 0.7 + (y1 - y0) * 0.75 * u), 0.05, "metal", 4)
    for z in (-41, -36, -11, -2, 10, 18): top.box((X - 5.1, 28.6, z), (0.3, 0.75, 0.55), "hull"); top.box((X + 5.1, 28.5, z + 1.5), (0.3, 0.6, 0.8), "hull")
    for x, z, y in ((-3.4, 21.5, 33.65), (3.4, 21.5, 33.65), (-3.4, 8.0, 33.7), (3.2, 12.0, 37.5), (-3.0, 12.6, 37.5)): top.cone(X + x, z, y, y + 0.9, 0.12, 0.12, "metal", 6); top.bar((X + x, y + 1.15, z - 0.35), (X + x, y + 1.15, z + 0.35), 0.36, "white", 10)      # searchlights
    top.dome(X - 1.6, 15.2, 33.6, 1.15, "white", 1.1, 14, 0.4); top.dome(X + 3.0, 9.2, 37.5, 0.9, "white", 1.1, 12, 0.3)
    for z in (30.5, 45.6): top.box((X - 3.3, 25.2, z), (0.5, 0.75, 0.8), "hull")
    # satellite radomes at both ends, smaller ones between
    for x, z, y, r in ((2.6, 28.6, 27.6, 0.0), (2.2, -42.0, 33.4, 0.0), (0, 31.0, 24.4, 1.9), (-2.4, 4.4, 37.5, 0.75), (2.4, 4.4, 37.5, 0.75), (-2.4, -36.6, 33.4, 1.25), (-3.2, 1.4, 31.4, 0.8), (3.4, 26.6, 27.6, 0.7), (0.0, -47.6, D, 0.0)):
        if r: top.dome(X + x, z, y, r, "white", 1.1, 16, 0.5)
    top.cone(X, -48.8, D, 24.4, 2.0, 1.9, "hull", 14); top.dome(X, -48.8, 24.4, 1.9, "white", 1.1, 16, 0.3)
    top.cone(12.95 + 2.35, 35.2, 24.3, 24.44, 1.7, 1.7, "metal", 14); top.cone(14.27, 42.4, 24.3, 24.5, 1.6, 1.6, "metal", 14)
    for z in (-1.6, 7, 12.6): top.bar((X + 3.0, 37.4, z), (X + 3.5, 45.5, z - 0.4), 0.05, "metal", 4, 0.02)
    # lockers, rafts, ladders, pipes on the walls; crane and tractors aft of the island
    for z in (24.0, 17.0, 9.0, -1.0, -12.0, -21.0, -30.0, -41.0): top.box((X - 5.05, 22.0, z), (0.35, 0.9, 1.3), "hull"); top.box((X + 5.05, 22.6, z + 2), (0.3, 1.2, 0.9), "hull")
    for z in (20, 13, 3, -8, -18, -29, -37): top.bar((X + 5.2, 26.0, z - 0.8), (X + 5.2, 26.0, z + 0.8), 0.36, "white", 8); top.bar((X - 5.1, 26.2, z - 0.8), (X - 5.1, 26.2, z + 0.8), 0.32, "white", 8)
    for z in (5.0, -14.8, -32.7): [top.bar((X - 4.75, 21.2, z + d), (X - 4.65, 31, z + d), 0.05, "metal", 4) for d in (0, 0.6)]
    for x, z, y in ((7.3, 24.6, 0.05), (7.3, 20.8, 0), (7.4, -14.0, -0.1), (7.4, -18.2, 0.1), (7.3, -38.0, 0)): top.box((x, D + 0.75, z), (0.8, 0.35, 1.5), "yellow", y); top.box((x, D + 1.25, z - 0.4), (0.7, 0.2, 0.5), "white", y); [top.box((x + a * 0.75, D + 0.3, z + b * 0.95), (0.15, 0.3, 0.32), "black") for a in (-1, 1) for b in (-1, 1)]
    top.box((7.6, D + 1.0, -43.4), (1.1, 0.75, 2.7), "white"); top.box((7.6, D + 2.0, -42.8), (1.0, 0.35, 1.2), "red"); [top.box((7.6 + a * 1.0, D + 0.4, -43.4 + b * 1.6), (0.2, 0.4, 0.45), "black") for a in (-1, 1) for b in (-1, 1)]    # the fire truck behind the island
    # railings and nets
    ring = lambda x0, x1, z0, z1, y: rails.fence([(X + x0, y, z1), (X + x1, y, z1), (X + x1, y, z0), (X + x0, y, z0), (X + x0, y, z1)], 1.05)
    for a in ((-4.6, 4.6, -45, 27, 27.6), (-4.1, 4.1, 27.4, 46.8, 24.4), (-3.0, 3.0, -2.0, 13.0, 37.5), (-4.3, 4.1, -44.6, -33.2, 33.4), (-1.9, 1.9, -0.2, 3.7, 46.1), (-1.6, 1.6, -28.6, -25.4, 52.5)): ring(*a)
    for s, f, c in ((1, eR, L1), (-1, eL, L2)):
        for zz in ((c - 10.1, c - 9.4), (c + 9.4, c + 10.1), (104.5, 118, 125, 128.7)): nets.fence([(s * f(z), D - 0.05, z) for z in zz], 1.5, (s, 0.12, 0))
    nets.fence([(-16.3, D - 0.05, 128.8), (16.3, D - 0.05, 128.8)], 1.2, (0, 0.12, 1)); nets.fence([(-16.4, D - 0.05, -125), (16.4, D - 0.05, -125)], 1.4, (0, 0.12, -1)); rails.fence([(-16.1, F_, -125.5), (-16.1, F_, -131.4), (16.1, F_, -131.4), (16.1, F_, -125.5)], 1.05)

    # ---- paint
    H = dict(designs.HAZE); H.update(hull=(130, 132, 134), metal=(110, 113, 115)); s = Skin(H, 17); s.plates(4.4, 2.3, -6); SP = S.SPAN / 2
    s.rect(-SP, S.BOT, SP, -0.35, H["red"]); s.rect(-SP, -0.35, SP, 0.75, H["black"])
    for v in "FB": s.rect(-22, S.BOT, 22, -0.35, H["red"], views=v); s.rect(-22, -0.35, 22, 0.75, H["black"], views=v)
    dim, line, hole = (80, 83, 85), (92, 95, 97), (44, 46, 48)
    s.line([(-131, 10.6), (40, 10.6), (121, 9.8)], (106, 109, 111), 2)
    for z in (34, 14): s.rect(z - 5.4, 12.6, z + 5.4, 17.6, hole, line, 3, "R")
    s.rect(20.6, 12.6, 31.4, 17.6, hole, line, 3, "L")
    for z, y, w, h in ((-119, 12.6, 5, 2.6), (-68, 12.4, 4.4, 3.2), (-58, 12.4, 2.4, 3.2), (-12, 12.8, 3.0, 2.4), (42, 12.6, 3.4, 2.6), (70, 12.8, 2.6, 2.2), (78, 12.8, 2.6, 2.2)): s.rect(z, y, z + w, y + h, (52, 55, 57), line, 2); s.line([(z, y + 1.0), (z + w, y + 1.0)], (96, 99, 101), 1)
    for z in (-60, 40): s.rect(z, 3.6, z + 6.0, 8.0, (115, 117, 119), (98, 101, 103), 2)       # side ports
    for z in (-112, -30, 58): s.louvre(z + 4, 11.8, 2.4, 1.2)
    for z in (-104, -76, -52, -20, 9, 30, 55, 74): s.rect(z, 9.0, z + 0.5, 9.5, (58, 61, 63), None, 1); s.line([(z + 0.25, 9.0), (z + 0.25, 1.4)], (108, 110, 111), 3)      # overboard discharges and what runs from them
    for z in np.arange(-118, 100, 13.0): s.line([(z, 17.4), (z, 10.8)], (110, 112, 114), 1)
    for z in np.arange(-126, 100, 21): s.line([(z, 10.4), (z, 1.0)], (126, 128, 129), 2)
    # island walls
    for z in (-42, -33.6, -20, -9, 1.5, 11.5, 20.5): s.door(z, D + 0.2, h=2.1)
    for z in (-38, -26, -15, -4, 6, 15.4): s.rect(z, D + 0.8, z + 3.8, D + 3.4, (110, 112, 114), dim, 3)
    for z in np.arange(-44, 26, 4.2): s.port(z, D + 4.6, 0.24)
    for z in (-13.6, -10.0, -6.4, -23.8, -20.2): s.louvre(z, 28.6, 3.0, 2.4); s.louvre(z, 32.4, 3.0, 2.0)
    for z in (-43, -36.5): s.door(z, 27.8, h=2.0)
    for z in (2.0, 9.5): s.door(z, 31.6, h=2.0); s.louvre(z + 1.6, 34.2, 1.8, 1.5)
    for z, y, c in ((26, 22, (150, 60, 40)), (4, 22, (150, 60, 40)), (-24, 22, (150, 60, 40)), (-31, 22, (168, 170, 168))): s.rect(z, y, z + 0.7, y + 1.0, c)
    s.rect(-10.5, 2.0, 10.5, 9.4, (112, 114, 116), dim, 4, "B"); s.line([(0, 2.0), (0, 9.4)], dim, 3, "B")
    for x in (-13.6, 11.6): s.rect(x, 5.2, x + 2.0, 8.2, (56, 59, 61), dim, 3, "B")
    # deck markings: edge lines, the yellow line planes roll along, seven spots, a red box round the island
    wh, yl, rd = (208, 210, 208), (200, 166, 62), (164, 58, 46); d = lambda pts, c=wh, w=5: s.line(pts, c, w, "T")
    def dash(a, b, x, c, on=3.0, off=3.0, w=5):
        for z in np.arange(a, b, on + off): d([(z, x), (min(b, z + on), x)], c, w)
    s.rect(-124, -10.2, 124, -21.0, None) if False else None
    rg = np.random.default_rng(4)                                            # a used deck: patches of newer coating, scorched landing spots, tyre marks, tie-down points
    for _ in range(46): z, x, a, b = rg.uniform(-122, 118), rg.uniform(-17, 12), rg.uniform(3, 11), rg.uniform(2, 6); k = int(rg.integers(-5, 6)); s.rect(z, x, z + a, x + b, tuple(int(v + k) for v in H["deck"]), views="T")
    for z in SPOTS: s.rect(z - 6.5, -14.5, z + 6.5, -4.5, tuple(int(v - 9) for v in H["deck"]), views="T")
    for _ in range(90): z, x, l = rg.uniform(-118, 90), rg.normal(-10, 2.2), rg.uniform(6, 30); d([(z, x), (z + l, x + rg.normal(0, 0.5))], tuple(int(v - rg.uniform(4, 11)) for v in H["deck"]), 2)
    for z in np.arange(-122, 124, 2.6):
        for x in np.arange(-16.4, 17, 2.6): a, b = S.px("T", z, x); s.d.ellipse((a - 1.5, b - 1.5, a + 1.5, b + 1.5), fill=(46, 49, 49))
    d([(-122, -17.1), (118, -17.1)], wh, 4); dash(-122, 124, 6.2, wh, 2.4, 1.4, 4); dash(-122, 124, 4.7, yl, 2.0, 1.6, 3)
    d([(-124, -10.95), (128, -10.95)], (30, 32, 32), 15); d([(-124, -10.95), (128, -10.95)], yl, 9); dash(-124, 128, -10.45, wh, 1.2, 1.2, 2); dash(-124, 128, -11.45, wh, 1.2, 1.2, 2)
    for z in (127.4, 50.0, -124.0): d([(z, -16.8), (z, 6.4)], yl, 9)
    for k, z in enumerate(SPOTS, 2):                                         # a spot: the line the nose wheel stops at, its slanting lead-in, a bar each side
        d([(z, -15.6), (z, -3.0)], wh, 6); d([(z + 3.6, -3.4), (z + 9.2, 2.6)], wh, 6); d([(z - 9, -14.6), (z - 1.4, -14.6)], wh, 6); d([(z + 6, -14.6), (z + 13, -14.6)], wh, 6); _number(s, str(k), z - 4.6, -8.6, 2.2)
    d([(-51.5, 6.2), (-51.5, 17.4), (52.5, 17.4), (52.5, 6.2)], rd, 5)
    for c, x0, x1 in ((L1, 16.4, 31.2), (L2, -31.2, -16.4)):
        q = [(c - 8.6, x0), (c + 8.6, x0), (c + 8.6, x1), (c - 8.6, x1), (c - 8.6, x0)]
        for (za, xa), (zb, xb) in zip(q, q[1:]):
            n = int(math.hypot(zb - za, xb - xa) / 1.2)
            for i in range(0, n, 2): d([(za + (zb - za) * i / n, xa + (xb - xa) * i / n), (za + (zb - za) * (i + 1) / n, xa + (xb - xa) * (i + 1) / n)], yl, 6)
    for z in np.arange(-120, 124, 6.0): s.line([(z, -17.4), (z, 17.4)], (60, 64, 64), 1, "T")
    s.wear(420, 13, 2.2, 3.4); s.shade([hull.group((255,) * 3), top.group((255,) * 3)])

    # ---- numbers, on the picture the Wasp's numbers use: both bows, both ends of the deck, the island, the name at the stern
    f = lambda L, z, i: through(tuple((p[2], p[i]) for p in reversed(L)), z)
    big, flat, name = uvbox(332, 4, 508, 216), uvbox(134, 288, 308, 440), uvbox(14, 224, 316, 249)
    for sg in (1, -1):
        def on(z, y): t = y / f(N, z, 1); return (sg * (f(W, z, 0) + t * (f(N, z, 0) - f(W, z, 0)) + 0.14), y, z)
        z0, z1, y0, y1 = 88.0, 93.4, 3.2, 9.4
        for i in range(4):
            for j in range(3):
                za, zb, ya, yb = z0 + (z1 - z0) * i / 4, z0 + (z1 - z0) * (i + 1) / 4, y0 + (y1 - y0) * j / 3, y0 + (y1 - y0) * (j + 1) / 3
                u = lambda z: (lambda k: big[0][0] + (big[1][0] - big[0][0]) * k)((z - z0) / (z1 - z0) if sg > 0 else (z1 - z) / (z1 - z0)); v = lambda y: big[0][1] + (big[2][1] - big[0][1]) * (y - y0) / (y1 - y0)
                num.add([on(za, ya), on(zb, ya), on(zb, yb), on(za, yb)], (sg, -0.3, 0.3), "hull", uvs=[(u(za), v(ya)), (u(zb), v(ya)), (u(zb), v(yb)), (u(za), v(yb))])
    for z, x, h, turn in ((118.5, -5.4, 6.4, -1), (-117.0, -2.0, 6.4, 1)):   # read from ahead at the bow, from astern at the stern
        w = h * 0.72; num.add([(x - turn * w, D + 0.05, z - turn * h / 2), (x + turn * w, D + 0.05, z - turn * h / 2), (x + turn * w, D + 0.05, z + turn * h / 2), (x - turn * w, D + 0.05, z + turn * h / 2)], (0, 1, 0), "hull", uvs=flat)
    for x, sg, z in ((X - 4.86, -1, 1.0), (X + 4.86, 1, 1.0)): num.add([(x + sg * 0.12, 21.5, z - sg * 1.35), (x + sg * 0.12, 21.5, z + sg * 1.35), (x + sg * 0.08, 24.2, z + sg * 1.35), (x + sg * 0.08, 24.2, z - sg * 1.35)], (sg, 0, 0), "hull", uvs=big)
    num.add([(10.66, 11.0, -131.62), (-10.66, 11.0, -131.62), (-10.66, 12.76, -131.62), (10.66, 12.76, -131.62)], (0, 0, -1), "hull", uvs=[name[1], name[0], name[3], name[2]])

    lifts = {}
    for n, c, sg in (("elevator_1", L1, 1), ("elevator_2", L2, -1)):          # built from the hinge line at the ship's side outwards
        m = Mesh(); y1 = D - 19.96; q = [(0, -8.86), (0, 8.86), (13.2, 8.86), (14.7, 7.2), (14.7, -7.2), (13.2, -8.86)]
        m.add([(sg * x, y1, z) for x, z in q], (0, 1, 0), "deck", uvs=[S.uv_of("T", (sg * (16.5 + x), D, c + z)) for x, z in q]); m.add([(sg * x, y1 - 1.1, z) for x, z in q], (0, -1, 0), "dark")
        for (a, za), (b, zb) in zip(q, q[1:] + q[:1]): o = ((zb - za) * -1, 0, b - a); m.add([(sg * a, y1, za), (sg * b, y1, zb), (sg * b, y1 - 1.1, zb), (sg * a, y1 - 1.1, za)], (sg * ((a + b) / 2 - 7), 0, (za + zb) / 2 * 1.6), "hull")
        for z in (-6.4, 0, 6.4): m.bar((sg * 0.4, -4.4, z), (sg * 12.4, y1 - 1.0, z), 0.32, "hull"); m.bar((sg * 0.4, -4.4, z), (sg * 0.4, y1 - 1.0, z), 0.3, "hull")
        m.bar((sg * 0.4, -4.4, -6.4), (sg * 0.4, -4.4, 6.4), 0.25, "hull"); lifts[n] = m
    ch = Mesh(); lo = [(0, 113), (5, 94), (12, 62), (15.6, 28), (15.6, -131), (0, -131)]; hi = [(0, 127), (10, 114), (15.6, 84), (16.3, 56), (16.3, -125), (0, -125)]; ch.block(lo, hi, -7.6, D - 0.1, "hull"); ch.both([(x, -7.6, z) for x, z in lo], (0, -1, 0), "hull")
    cs = Mesh(); _tower(cs, X, -4.8, 4.8, -45.4, 27.4, D, 38, 0.6, 1.0, "hull", "hull"); cs.add([(X - 4.8, D, -45.4), (X + 4.8, D, -45.4), (X + 4.8, D, 27.4), (X - 4.8, D, 27.4)], (0, -1, 0), "hull")
    return dict(hull=hull, superstructure=top, railings=rails, nets=nets, hullnumber=num, **lifts, collider_hull=ch, collider_ss=cs), s.img


# ================================================================ the ship file
def build(made, variants, picture_part):
    at, Ini, MOD, EU = S.at, S.Ini, S.MOD, S.STEAM; keep = {k: getattr(S, k) for k in ("SPAN", "K", "TOP", "BOT", "HALFW", "SIDE_H", "DECK_H", "ROW", "COL", "Z0")}; set_size(); parts, img = america()
    ini = Ini(EU + "vessels/usn_lhd_wasp.ini"); s = ini.s; rel = "assets/models/ships/%s/" % UNIT; own = dict(ResourcesMaterialFolder=rel, Material=UNIT + "_mat.ini")
    ini.set("General", Length=257, Beam=32.3); ini.set("SensorData", RCS=40000); ini.set("FlightDeck", FlightDeck_AmmoCapacity="180000/180000"); s["SensorSystem14"]["SystemName"] = "AN/SLQ-32(V)3"; ini.drop("Measured", "Hullnumber")
    air = {"usmc_ah-1z": "Squadron7,4", "usmc_uh-1y": "Squadron7,2", "usmc_mv-22b": "Squadron2,10", "usmc_ch-53k": "Squadron2,4", "usmc_f-35b": "Squadron1,12", "usn_mh-60s": "Squadron13,2"}; ini.set("AirGroup", clear=True, **air)
    subs = [v for k, v in s["Submodels"].items()]; gone = ("deck", "deck2", "superstructure", "railings", "railings2", "Wires", "Flag1", "Flag2")
    for n in subs:                                                            # parts that stay but came from the Wasp's own model now name it
        if n in gone: continue
        if n in s and "ResourcesMeshFolder" not in s[n]:
            s[n].update(ResourcesMeshFolder=WASP, RootMesh="usn_lhd_wasp.obj"); s[n].setdefault("ResourcesMaterialFolder", WASP)
    ini.drop(*[g for g in gone if g != "Flag1"]); subs = [n for n in subs if n not in gone and n != "Hullnumber"]; new = []
    def add(name, **kv): ini.set(name, clear=True, **kv); new.append(name)
    ini.set("Models", clear=True, ResourcesFolder=rel, ResourcesRoot=UNIT + ".obj", ResourcesMesh="hull", ResourcesMaterialFolder=rel, ResourcesMaterial=UNIT + "_mat.ini")
    add("Superstructure", Mesh="superstructure", **own); add("Railings", Mesh="railings", ResourcesMaterialFolder=rel, Material=UNIT + "_rail_mat.ini", CastShadows="False"); add("Nets", Mesh="nets", ResourcesMaterialFolder=rel, Material=UNIT + "_net_mat.ini", CastShadows="False")
    add("Hullnumber", Mesh="hullnumber", ResourcesMaterialFolder="ships/materials/hullnumbers/", Material="hullnumber")
    for n in ("1", "2"): s["elevator" + n] = dict(Mesh="elevator_" + n, Position=s["elevator" + n]["Position"], **own)
    # the flag is part of the Freedom's model here: that one can be put anywhere
    f = (13.2, 41.0, -29.4); add("Flag1", Mesh="animatedflag", ResourcesMeshFolder="ships/usn_lcs_freedom/", RootMesh="usn_lcs_freedom.obj", ResourcesMaterialFolder="ships/materials/", Material="flag_us", Position=at(f[0], f[1] - 0.387 * 70, f[2] - 0.063 * 70))
    for n, (box, p) in MOVE.items(): s[n]["Position"] = at(*p); s[box]["Position"] = at(*p)
    s["SensorSystem1"]["MountPosition"] = at(13.2, 32.4, 25.6); s["SensorSystem13"]["MountPosition"] = at(13.2, 57, -28); s["SensorSystem14"]["MountPosition"] = at(13.2, 34, 12); s["coll_esm"]["Position"] = at(13.2, 57, -28); s["coll_ecm"]["Position"] = at(13.2, 34, 12)
    ini.set("Colliders", clear=False); c = s["Colliders"]; mesh = [k for k in c if k.startswith("MeshCollider")]; [c.pop(k) for k in mesh]; c.update(NumberOfMeshColliders="2", MeshCollider1="coll_hull", MeshCollider2="coll_ss"); s["coll_hull"] = dict(Collider="collider_hull"); s["coll_ss"] = dict(Collider="collider_ss"); ini.drop("coll_collider", "coll_deck")
    ini.set("Particles", FunnelSmokePosition=at(14.8, 40, -9)) if "FunnelSmokePosition" in s["Particles"] else None
    # the detailed aircraft of the Wasp's own deck, in our places: F-35Bs in a row ahead of the island and at the stern, folded Ospreys behind it
    subs = deckpark.arrange(s, subs, [("F-35_%d_Main" % (1 + i % 2), 12.4, z, -50) for i, z in enumerate((55.5, 67.0, 78.5, 90.0, 101.5, -104.5, -116.0))] + [("V-22_%d_Main" % i, 14.2, z, -90) for i, z in ((1, -55.8), (2, -64.4), (3, -73.0))] + [("AH-1_Main_1", 12.6, 112.5, -50), ("AH-1_Main_2", 12.6, 119.5, -50), ("MH-60_1_Main", 5.6, 37.5, 0)])
    ini.set("Submodels", clear=True, **{"SubModel%d" % i: n for i, n in enumerate(new + subs, 1)})
    folder = os.path.join(MOD, "assets", "models", "ships", UNIT); S.materials(folder, rel, UNIT, img); S.write_obj(os.path.join(folder, UNIT + ".obj"), "America-class assault ship", list(parts.items()))
    ini.write(os.path.join(MOD, "vessels", UNIT + ".ini"), made + "\nAmerica class (LHA-6 on): our own hull, flight deck and island. Lifts, hangar, helicopter spots, weapons, sensors and effects are those of the Euromod Wasp, at our places where they stand on the island.\nThe first two ships have no well deck but a larger hangar and more aviation fuel and ordnance.")
    # pictures
    import render
    tex = np.asarray(img); g = [parts[k].group(tex) for k in ("hull", "superstructure")] + deckpark.groups(s, subs) + [parts["elevator_%d" % n].moved((x, 19.96, z)).group(tex) for n, x, z in ((1, 16.5, L1), (2, -16.5, L2))]
    for n in subs:
        kv = s.get(n, {}); par = s.get(kv.get("Parent", ""), None)
        if "Position" not in kv or n.startswith(("Park", "RAM_", "elev", "Truss", "FLIR", "CCTV", "Mount_")): continue
        p = np.array([float(v) for v in kv["Position"].split(",")]) * 70; yaw = float(kv.get("Rotation", "0,0,0").split(",")[1])
        if par and "Position" in par: p = p + np.array([float(v) for v in par["Position"].split(",")]) * 70; yaw += float(par.get("Rotation", "0,0,0").split(",")[1])
        q = picture_part(kv, p, yaw)
        if q: g.append(q)
    side = render.render(g, 90, 0, 1400, ss=3, exposure=1.18); side.save(os.path.join(MOD, "ui", "profiles", UNIT + ".png"), optimize=True); t = render.render(g, 90, 89.9, 1400, ss=2, exposure=1.05)
    if t.width > t.height: t = t.rotate(90, expand=True)
    t.resize((512, round(t.height * 512 / t.width))).save(os.path.join(MOD, "ui", "plans", UNIT + ".png"), optimize=True)
    for k, v in keep.items(): setattr(S, k, v)
    return air
