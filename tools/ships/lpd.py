"""The San Antonio class (LPD-17): 208.5 m, sides that lean in above a long knuckle, two enclosed eight-sided masts, a boat valley amidships and a flight deck over the well dock.
Measured on public side drawings and photographs; published main dimensions. Same axes as designs.py."""
import math, os
import numpy as np
import shipkit as S, designs
from shipkit import Mesh, Skin, through
from lhd import _tower, _number
from lha import band, lines
import lha

UNIT = "usn_lpd_san_antonio"; WASP = "ships/usn_lhd_wasp/"
FD, VAL, AFT, FWD = 10.3, 14.2, 21.0, 23.4                                   # heights: flight deck, boat valley, roof of the after and of the forward block
HANGAR = -37.0; DOOR = (6.4, 18.4)                                           # z of the hangar's face; half width and top of its door
SPOTS = [(0.0, -57.0), (0.0, -87.0)]
RAMS = [(0.0, 19.05, 69.6, 0), (0.0, 24.05, -32.6, 180)]; GUNS = [(0.0, 15.55, 76.4, 0), (-10.4, 21.05, -8.0, -90)]
VLS_Z = 83.4                                                                 # the two planned eight-cell launchers in the bow
SHIPS = [(18, "New Orleans", "2007|"), (19, "Mesa Verde", "2007|"), (20, "Green Bay", "2009|"), (21, "New York", "2009|"), (22, "San Diego", "2012|"), (23, "Anchorage", "2013|"), (24, "Arlington", "2013|"), (25, "Somerset", "2014|"), (26, "John P. Murtha", "2016|"), (27, "Portland", "2017|"), (17, "San Antonio", "2006|"), (28, "Fort Lauderdale", "2022|"), (29, "Richard M. McCool Jr.", "2024|")]      # in the order of the fork's own list (Workshop 3820272150 names the first ten of this unit, and its names win)


def set_size(): lha.set_size(220.0, 50.0, -9.0, 18.0)


def octa(m, x, z, rows, view="radome", roof="metal"):
    """an eight-sided tower through (height, radius) rows, flat faces"""
    ring = lambda y, r: [(x + r / math.cos(math.pi / 8) * math.sin(math.pi / 8 + k * math.pi / 4), y, z + r / math.cos(math.pi / 8) * math.cos(math.pi / 8 + k * math.pi / 4)) for k in range(8)]
    for (y0, r0), (y1, r1) in zip(rows, rows[1:]):
        a, b = ring(y0, r0), ring(y1, r1)
        for k in range(8): j = (k + 1) % 8; m.add([a[k], a[j], b[j], b[k]], np.array(a[k]) + a[j] - 2 * np.array((x, y0, z)), view); m.bar(a[k], b[k], 0.07, "metal", 4)
        for k in range(8): m.bar(b[k], b[(k + 1) % 8], 0.07, "metal", 4)
    m.add(ring(*rows[-1]), (0, 1, 0), roof)


def san_antonio():
    hull, top, rails, nets, num, door = Mesh(), Mesh(), Mesh(), Mesh(), Mesh(), Mesh()
    zs = [104, 103, 101, 98, 94, 88, 81, 73, 64, 54, 42, 26, 8, -14, -37, -60, -82, -104]; ln = lines(zs, -104, 104)
    G = ln(104, ((-104, 15.1), (30, 15.5), (50, 14.5), (66, 12.0), (80, 8.2), (92, 4.4), (104, 0.12)), ((-104, FD), (-38, FD), (20, 10.7), (60, 11.4), (80, 12.3), (104, 14.2)))     # deck edge
    N = ln(103, ((-104, 15.9), (28, 15.95), (50, 14.8), (66, 12.1), (80, 8.1), (92, 4.1), (103, 0.2)), ((-104, 6.3), (0, 7.1), (50, 9.3), (80, 11.4), (103, 13.4)))      # knuckle
    W = ln(98.5, ((-104, 14.9), (-88, 15.7), (24, 15.9), (46, 13.6), (62, 9.9), (76, 6.0), (90, 1.9), (98.5, 0.06)), ((-104, 0), (98.5, 0)))
    B = ln(98, ((-104, 12.8), (-80, 14.4), (24, 14.6), (46, 11.4), (62, 7.4), (76, 3.8), (98, 0.8)), ((-104, -0.9), (-78, -3.6), (-52, -5.4), (98, -5.2)))
    C = ln(97.5, ((-104, 9.0), (-80, 11.0), (24, 11.4), (46, 7.4), (62, 3.9), (76, 1.7), (97.5, 0.5)), ((-104, -1.2), (-78, -4.4), (-50, -7.0), (97.5, -6.9)))
    mix = lambda A, Z, t: [tuple(np.array(a) * (1 - t) + np.array(b) * t) for a, b in zip(A, Z)]
    hull.surface([G, N]); hull.surface([mix(N, W, t) for t in (0, 0.33, 0.66, 1)]); hull.surface([W, B, C], view="under"); hull.strip([(0, y, z) for _, y, z in C], C, (0, -1, 0), view="under")
    for a, b in ((G, N), (N, W), (W, B), (B, C)): hull.add([a[0], b[0], (-b[0][0],) + b[0][1:], (-a[0][0],) + a[0][1:]], (0, 0, 1), "hull" if a in (G, N) else "red")
    hull.dome(0, 98.2, -6.6, 1.7, "red", 1.0); hull.bar((0, -5.3, 80), (0, -5.3, 98.4), 1.0, "red", 14, 1.66)
    e = lambda A: (A[-1][0], A[-1][1], -104.0); hull.both([(0, C[-1][1], -104), e(C), e(B), e(W), e(N), e(G), (0, FD, -104)], (0, 0, -1), "B")
    for x in (-8.0, 8.0): hull.box((x, 5.0, -104.3), (0.35, 4.4, 0.4), "hull")
    for y in (2.6, 5.6, 8.6): hull.box((0, y, -104.2), (7.7, 0.2, 0.22), "hull")
    for x in (-13.0, 13.0): hull.box((x, 8.9, -104.5), (1.5, 0.1, 0.6), "metal")
    hull.strip(G, [(0, y, z) for _, y, z in G], (0, 1, 0), view="T")          # weather deck from end to end
    for x in (-6.3, 6.3): hull.bar((x * 0.9, -5.4, -58), (x, -4.7, -89.5), 0.42, "metal", 8); hull.bar((x, -4.7, -87), (x * 0.75, -3.0, -87), 0.22, "red"); hull.bar((x, -4.7, -87), (x * 1.2, -2.6, -87), 0.22, "red")

    g = lambda z: through(tuple((p[2], p[0]) for p in reversed(G)), z); gy = lambda z: through(tuple((p[2], p[1]) for p in reversed(G)), z); tx = lambda z, y: g(z) - 0.2 * (y - gy(z))
    def slab(z0, z1, y, t0=None, t1=None, n=7):
        """a side that carries the hull's lean on up to height y; t0, t1 = where it ends at the roof"""
        t0, t1 = z0 if t0 is None else t0, z1 if t1 is None else t1; a = np.linspace(z0, z1, n); b = np.linspace(t0, t1, n); top.strip([(g(z), gy(z), z) for z in a], [(tx(z, y), y, z) for z in b], (1, 0.2, 0), view="R"); return b
    def roof(zz, y): top.strip([(tx(z, y), y, z) for z in zz], [(0, y, z) for z in zz], (0, 1, 0), view="T")
    # ---- after block with the hangar
    roof(slab(HANGAR, -4, AFT, HANGAR + 0.6), AFT); w, h = DOOR; H = HANGAR; wall = lambda y: tx(H, y); zw = lambda y: H + 0.6 * (y - FD) / (AFT - FD)
    top.both([(w, FD, H), (g(H), FD, H), (wall(AFT), AFT, H + 0.6), (w, AFT, H + 0.6)], (0, 0.05, -1), "B"); top.both([(0, h, zw(h)), (w, h, zw(h)), (w, AFT, H + 0.6), (0, AFT, H + 0.6)], (0, 0.05, -1), "B")
    I = H + 19; top.both([(w, FD, H), (w, h, H), (w, h, I), (w, FD, I)], (-1, 0, 0), "dark"); top.both([(0, FD, I), (w, FD, I), (w, h, I), (0, h, I)], (0, 0, -1), "dark"); top.both([(0, h, H), (w, h, H), (w, h, I), (0, h, I)], (0, -1, 0), "dark"); top.both([(0, FD + 0.03, H), (w, FD + 0.03, H), (w, FD + 0.03, I), (0, FD + 0.03, I)], (0, 1, 0), "deck")
    for x in (-w - 0.25, w + 0.25): top.box((x, (FD + h) / 2, H - 0.1), (0.25, (h - FD) / 2, 0.3), "hull")
    top.box((0, h + 0.5, H - 0.2), (w + 0.5, 0.4, 0.4), "hull"); top.box((10.6, AFT - 2.4, H - 0.6), (2.0, 0.9, 0.8), "hull"); top.box((10.6, AFT - 2.2, H - 1.42), (1.7, 0.45, 0.05), "glass")                       # flight control
    top.block([(0, -17.6), (9.8, -17.6), (10.4, -20), (10.4, -36.2), (0, -36.2)], [(0, -17.8), (9.4, -17.8), (9.9, -20), (9.9, -35.8), (0, -35.8)], AFT, 24.0, None, "T")
    top.both([(0, VAL, -4), (tx(-4, VAL), VAL, -4), (tx(-4, AFT), AFT, -4), (0, AFT, -4)], (0, 0, 1), "F")
    # ---- the boat valley
    v = slab(-4, 19, 14.75, n=5); top.strip([(tx(z, VAL) - 0.15, VAL, z) for z in v], [(tx(z, 14.75) - 0.10, 14.75, z) for z in v], (-1, 0, 0), view="hull"); top.strip([(tx(z, 14.75) - 0.10, 14.75, z) for z in v], [(tx(z, 14.75), 14.75, z) for z in v], (0, 1, 0), view="hull"); top.strip([(tx(z, VAL) - 0.1, VAL, z) for z in v], [(0, VAL, z) for z in v], (0, 1, 0), view="T")
    top.cone(1.6, 2.4, VAL, 18.4, 1.25, 1.05, "hull", 12); top.box((1.6, 19.3, 2.4), (1.3, 1.0, 1.4), "hull"); top.bar((1.6, 20.0, 2.8), (1.6, 22.4, 12.6), 0.55, "hull", 6, 0.42); top.bar((1.6, 22.4, 12.6), (1.6, 17.2, 16.4), 0.38, "hull", 6, 0.28); top.bar((1.6, 18.6, 4.0), (1.6, 21.0, 8.4), 0.20, "metal"); top.bar((1.6, 17.2, 16.4), (1.6, 15.6, 16.4), 0.06, "black", 4)
    for x, z, l, wd, c in ((-8.4, 7.4, 5.6, 1.6, "hull"), (8.6, 8.4, 4.8, 1.4, "metal"), (-3.6, 9.0, 3.6, 1.15, "black"), (5.0, 9.6, 3.4, 1.1, "black")):       # boats on their cradles
        lo = [(0, l), (wd * 0.45, l * 0.55), (wd * 0.7, -l), (0, -l)]; hi = [(0, l * 1.08), (wd * 0.8, l * 0.6), (wd, -l), (0, -l)]; b = Mesh(); b.block(lo, hi, 0, 1.5, c, "deck"); b.box((0, 2.0, -l * 0.15), (wd * 0.55, 0.65, l * 0.3), "hull"); b.box((0, 2.2, l * 0.16), (wd * 0.5, 0.3, 0.03), "glass")
        n = len(top.v); k = b.moved((x, VAL + 0.6, z)); top.v += k.v; top.vt += k.vt; top.vn += k.vn; top.f += [[i + n for i in f] for f in k.f]
        for q in (-0.5, 0.4): top.box((x, VAL + 0.3, z + q * l), (wd * 0.8, 0.32, 0.2), "metal")
    # ---- forward block: faceted front, bridge across its whole width
    fb = slab(19, 60.5, FWD, 19, 56.5, 9); roof(list(fb), FWD); top.both([(0, VAL, 19), (tx(19, VAL), VAL, 19), (tx(19, FWD), FWD, 19), (0, FWD, 19)], (0, 0, -1), "B")
    lo = [(0, gy(70) - 0.05, 70.6), (6.2, gy(69), 69.4), (g(60.5), gy(60.5), 60.5)]; hi = [(0, FWD, 65.4), (5.2, FWD, 64.4), (tx(56.5, FWD), FWD, 56.5)]
    for i in (0, 1): top.both([lo[i], lo[i + 1], hi[i + 1], hi[i]], (0.2 + i, 0.2, 1.2 - i * 0.5), "F" if i == 0 else "hull")
    top.both([hi[0], hi[1], hi[2], (0, FWD, 56.5)], (0, 1, 0), "deck"); bx = tx(57, 20.4) + 0.15
    band(top, 0, [(-bx, 49.0), (-bx, 58.8), (-5.6, 66.9), (5.6, 66.9), (bx, 58.8), (bx, 49.0)], 20.3, 1.75, 0.25, 1.5)
    # stepped houses before the bridge: launcher above, gun below
    top.block([(0, 74.2), (3.9, 73.6), (5.0, 71.6), (5.4, 65.0), (0, 65.0)], [(0, 73.2), (3.1, 72.8), (4.2, 71.0), (4.6, 65.0), (0, 65.0)], 11.6, 19.0, None, "deck"); top.block([(0, 80.6), (2.4, 80.0), (3.4, 78.4), (3.8, 72.0), (0, 72.0)], [(0, 79.6), (2.0, 79.2), (2.9, 77.8), (3.3, 72.0), (0, 72.0)], 11.8, 15.5, None, "deck")
    # ---- the enclosed masts
    octa(top, 0, 53.0, ((FWD, 3.3), (28.6, 4.5), (40.4, 2.35))); octa(top, 0, -11.6, ((AFT, 3.9), (27.0, 5.2), (41.0, 2.7)))
    for z, y, r in ((53.0, 40.4, 2.6), (-11.6, 41.0, 2.9)):
        top.cone(0, z, y, y + 0.15, r, r, "metal", 8); top.bar((0, y, z), (0, y + 6.6, z), 0.24, "metal", 8, 0.10); top.dome(0, z, y + 6.2, 0.42, "white", 1.5, 10); [top.bar((-a, y + q, z), (a, y + q, z), 0.07, "metal", 4) for q, a in ((2.4, 2.6), (4.2, 1.8))]; [top.dome(a, z + b, y + 0.1, 0.42, "white", 1.2, 10, 0.3) for a, b in ((-1.5, 0.8), (1.5, 0.8))]
    for s in (-1, 1):
        for z, y, l in ((53.0, 31.6, 7.4), (-11.6, 32.0, 8.2)): top.bar((s * 3.2, y, z), (s * l, y + 0.6, z), 0.14, "metal"); [top.bar((s * l * f, y + 0.45, z), (s * l * f, y + 2.2, z), 0.06, "metal", 4) for f in (0.7, 0.98)]
    top.box((0, 25.6, 60.6), (0.9, 0.1, 0.9), "metal"); top.bar((0, FWD, 60.6), (0, 25.5, 60.6), 0.25, "metal")                 # navigation radar
    # funnels: forward to starboard, aft to port
    for x, z0, z1, y0, y1 in ((6.6, 21.0, 30.0, FWD, 28.4), (-6.2, -28.6, -18.8, 24.0, 28.6)):
        _tower(top, x, -3.0, 3.0, z0, z1, y0, y1 - 1.0, 0.45, 0.6, None, "dark"); _tower(top, x, -2.5, 2.5, z0 + 0.65, z1 - 0.65, y1 - 1.0, y1, 0.1, 0.1, "dark", "black")
        for a in (-1.1, 1.1):
            for b in (0.32, 0.68): q = z0 + (z1 - z0) * b; top.cone(x + a, q, y1, y1 + 0.9, 0.85, 0.8, "metal", 12); top.cone(x + a, q, y1 + 0.9, y1 + 0.95, 0.66, 0.66, "black", 12)
    # satellite domes, lockers, rafts, aerials
    for x, z, y, r in ((-7.4, 34.0, FWD, 1.75), (7.6, 45.5, FWD, 1.45), (-7.6, 45.5, FWD, 1.45), (-3.6, 60.6, FWD, 0.9), (3.6, 60.6, FWD, 0.9), (7.4, -22.0, 24.0, 1.3), (6.6, -5.8, AFT, 0.8)): top.dome(x, z, y, r, "white", 1.1, 16, 0.6)
    for x, z, y in ((-6.0, 23.5, FWD), (0, 38.0, FWD), (0, 28.0, FWD), (8.0, 38.5, FWD), (6.8, -30, 24.0), (3.0, -25, 24.0), (9.5, -13, AFT), (-9.4, -14.6, AFT)): top.box((x, y + 0.7, z), (1.5, 0.7, 1.2), "hull"); top.box((x, y + 1.45, z), (1.1, 0.06, 0.8), "deck")
    for s in (-1, 1):
        for z in (48, 43, 38, 33, 27, 22): top.bar((s * (tx(z, FWD) - 0.7), FWD + 0.7, z - 1.0), (s * (tx(z, FWD) - 0.7), FWD + 0.7, z + 1.0), 0.4, "white", 8)
        for z in (-26, -30, -34, -20): top.bar((s * (tx(z, AFT) - 0.7), AFT + 0.7, z - 1.0), (s * (tx(z, AFT) - 0.7), AFT + 0.7, z + 1.0), 0.4, "white", 8)
        for z, y in ((58, FWD), (20.5, FWD), (-34, 24.0)): top.bar((s * 8.6, y, z), (s * 9.4, y + 9.0, z - 0.6), 0.06, "metal", 4, 0.02)
        for z in (30.5,): top.bar((s * (tx(z, 17) + 0.1), 17.4, z - 3.6), (s * (tx(z, 17) + 0.1), 17.4, z + 3.6), 0.10, "metal")
    # foredeck: capstans, chains, a bulwark round the bow
    for z, x, r in ((94, 0, 0.6), (90.5, 1.3, 0.45), (88.4, 0, 0.7), (87.0, 2.6, 0.4), (97, 0.8, 0.3)):
        for s in ((1, -1) if x else (1,)): hull.cone(s * x, z, gy(z), gy(z) + 0.9, r, r * 0.7, "hull", 10); hull.box((s * x, gy(z) + 0.12, z), (r * 1.6, 0.12, r * 1.6), "hull")
    kb = [i for i, z in enumerate(zs) if z >= 81]; bh = lambda z: 1.15 * min(1, max(0, (z - 81) / 7)); up = [(G[i][0] * 1.0 + 0.02, G[i][1] + bh(G[i][2]), G[i][2]) for i in kb]; low = [G[i] for i in kb]
    hull.strip(low, up, (1, 0, 0.2), view="R"); hull.strip([(max(0.02, x - 0.16), y, z) for x, y, z in low], [(max(0.02, x - 0.10), y, z) for x, y, z in up], (-1, 0, 0), view="hull"); hull.strip([(max(0.02, x - 0.1), y, z) for x, y, z in up], up, (0, 1, 0), view="hull")
    # railings and nets
    mir = lambda pts: [pts, [(-x, y, z) for x, y, z in pts]]
    for l in mir([(tx(z, FWD) - 0.12, FWD, z) for z in (56, 44, 32, 19.3)] + [(0, FWD, 19.3)]) + mir([(tx(z, AFT) - 0.12, AFT, z) for z in (-4.3, -20, -36.3)]) + mir([(0, AFT, -4.2), (tx(-4, AFT), AFT, -4.2)]) + mir([(9.8, 24, -18), (9.8, 24, -35.6), (0, 24, -35.6)]) + mir([(tx(z, 14.75) - 0.05, 14.75, z) for z in (18.6, 8, -3.6)]) + mir([(g(z) - 0.1, gy(z), z) for z in (61, 70, 80)]) + mir([(4.4, 19, 66), (4.0, 19, 71), (3.0, 19, 72.7), (0, 19, 73)]): rails.fence(l, 1.05)
    for s in (-1, 1): nets.fence([(s * g(z), FD - 0.05, z) for z in (-38, -60, -82, -103.8)], 1.5, (s, 0.12, 0))
    nets.fence([(-15, FD - 0.05, -104), (15, FD - 0.05, -104)], 1.4, (0, 0.12, -1))

    # ---- paint
    P = dict(designs.HAZE); s = Skin(P, 23); s.plates(4.0, 2.2, -6); SP = S.SPAN / 2
    s.rect(-SP, S.BOT, SP, -0.35, P["red"]); s.rect(-SP, -0.35, SP, 0.7, P["black"])
    for v_ in "FB": s.rect(-18, S.BOT, 18, -0.35, P["red"], views=v_); s.rect(-18, -0.35, 18, 0.7, P["black"], views=v_)
    dim, line, hole = (80, 83, 85), (92, 95, 97), (44, 46, 48)
    s.line([(-104, 6.3), (0, 7.1), (50, 9.3), (80, 11.4), (103, 13.4)], (104, 107, 109), 3)
    s.rect(24, 12.2, 33.5, 17.6, (56, 59, 61), line, 4); [s.line([(24, y), (33.5, y)], (74, 77, 79), 2) for y in (13.6, 15.0, 16.4)]       # boat opening, closed with roller doors
    for z in (35.0, 39.4): s.louvre(z, 15.0, 3.6, 3.0); s.louvre(z, 19.0, 3.6, 1.8)
    for z in (-28.6, -20.0): s.louvre(z, 15.4, 3.4, 2.4)
    s.rect(-31.5, 1.9, -23.0, 6.0, (112, 114, 116), dim, 4); s.rect(40, 2.6, 46, 6.6, (112, 114, 116), dim, 4)      # side ports
    for z in np.arange(-98, 74, 9.0): s.port(z, 5.0 + max(0, z) * 0.02, 0.25)
    for z in (-34.5, -15.5, -8.0, 21.0, 45.5, 52.0): s.door(z, 11.4, h=2.1)
    for z in (-24, -11, 22.0, 47, 51, 55): s.port(z, 17.4, 0.24)
    for z, y, c in ((-13.0, 12.0, (150, 60, 40)), (-12.0, 12.0, (168, 170, 168)), (49.0, 12.0, (150, 60, 40)), (48.0, 12.0, (168, 170, 168)), (19.8, 12.0, (150, 60, 40))): s.rect(z, y, z + 0.6, y + 0.9, c)
    s.rect(84.5, 9.2, 87.0, 11.2, (34, 36, 38), dim, 3)                      # anchor
    for z in np.arange(-96, 70, 24): s.line([(z, 6.2), (z, 1.0)], (106, 109, 110), 1)
    s.rect(-7.7, 0.7, 7.7, 9.4, (108, 110, 112), dim, 5, "B"); [s.line([(x, 0.8), (x, 9.3)], (92, 95, 97), 3, "B") for x in (-5.1, -2.55, 0, 2.55, 5.1)]
    for x in (-12.8, 11.0): s.rect(x, 4.6, x + 1.9, 7.4, (56, 59, 61), dim, 3, "B")
    for x in (-10.4, 8.8): s.door(x, FD + 0.2, "B", h=2.1)
    for x in (-9.0, -4.0, 3.2, 8.2): s.door(x, FWD - 8.9, "B", h=2.0) if x > 0 else s.louvre(x, FWD - 5.0, 2.4, 1.8, "B")
    # flight deck: edge, two crossed landing circles, lines to the hangar
    wh, yl, rd = (208, 210, 208), (200, 166, 62), (164, 58, 46); d = lambda pts, c=wh, w_=5: s.line(pts, c, w_, "T")
    d([(-103, -14.2), (-38.6, -14.2), (-38.6, 14.2), (-103, 14.2), (-103, -14.2)]); d([(-103, 0), (-38.6, 0)], wh, 5); d([(-102, -13), (-71.5, 13)], wh, 5); d([(-102, 13), (-71.5, -13)], wh, 5); d([(-71.5, -13), (-41, 13)], wh, 5); d([(-71.5, 13), (-41, -13)], wh, 5)
    for x, z in SPOTS:
        a, b = S.px("T", z - 4.6, x + 4.6), S.px("T", z + 4.6, x - 4.6); s.d.ellipse((*a, *b), outline=wh, width=6); a, b = S.px("T", z - 0.8, x + 0.8), S.px("T", z + 0.8, x - 0.8); s.d.ellipse((*a, *b), fill=wh)
    d([(-42.5, -6.4), (-38, -6.4)], yl, 6); d([(-42.5, 6.4), (-38, 6.4)], yl, 6); a, b = S.px("T", 73.2, 3.1), S.px("T", 79.6, -3.1); s.d.ellipse((*a, *b), outline=rd, width=4)
    for z in np.arange(-102, 100, 6.0): s.line([(z, -14.6), (z, 14.6)], (60, 64, 64), 1, "T")
    s.wear(260, 8, 1.8, 2.0); s.shade([hull.group((255,) * 3), top.group((255,) * 3)])

    # ---- hull numbers on both bows and the stern
    f = lambda L, z, i: through(tuple((p[2], p[i]) for p in reversed(L)), z)
    for sg in (1, -1):
        on = lambda z, y: (sg * (f(W, z, 0) + y / f(N, z, 1) * (f(N, z, 0) - f(W, z, 0)) + 0.14), y, z); z0, z1, y0, y1 = 71.0, 81.0, 3.6, 8.6
        for i in range(5):
            for j in range(3):
                za, zb, ya, yb = z0 + (z1 - z0) * i / 5, z0 + (z1 - z0) * (i + 1) / 5, y0 + (y1 - y0) * j / 3, y0 + (y1 - y0) * (j + 1) / 3; u = lambda z: (z - z0) / (z1 - z0) if sg > 0 else (z1 - z) / (z1 - z0); v = lambda y: (y - y0) / (y1 - y0)
                num.add([on(za, ya), on(zb, ya), on(zb, yb), on(za, yb)], (sg, -0.3, 0.3), "hull", uvs=[(u(za), v(ya)), (u(zb), v(ya)), (u(zb), v(yb)), (u(za), v(yb))])
    num.add([(14.0, 2.9, -104.12), (10.0, 2.9, -104.12), (10.0, 4.9, -104.12), (14.0, 4.9, -104.12)], (0, 0, -1), "hull", uvs=[(1, 0), (0, 0), (0, 1), (1, 1)])
    vls = Mesh(); vls.box((0, gy(VLS_Z) + 0.02, VLS_Z), (3.9, 0.28, 1.6), "hull"); vls.box((0, gy(VLS_Z) + 0.31, VLS_Z), (3.7, 0.02, 1.45), "dark")      # coaming of the planned launcher, only on the version that has it
    dh = h - FD; q = [(-w + 0.05, 0, 0), (w - 0.05, 0, 0), (w - 0.05, -dh, -0.35), (-w + 0.05, -dh, -0.35)]; door.add(q, (0, 0, -1), "hull"); door.add([(x, y, z + 0.18) for x, y, z in q], (0, 0, 1), "metal")
    for k in range(1, 6): door.box((0, -dh * k / 6, -0.07 - 0.35 * k / 6), (w - 0.1, 0.06, 0.08), "metal")
    ch = Mesh(); lo = [(0, 95), (4, 80), (10, 60), (15, 36), (15.4, -103), (0, -103)]; hi = [(0, 103.5), (8, 80), (13.8, 56), (15.4, 34), (15.1, -103.8), (0, -103.8)]; ch.block(lo, hi, -6.6, FD - 0.05, "hull"); ch.both([(x, -6.6, z) for x, z in lo], (0, -1, 0), "hull")
    cs = Mesh(); a = [(0, 70), (6, 69), (13, 58), (15, 30), (15, -37), (0, -37)]; b = [(0, 65), (5, 64), (11, 55), (12.6, 30), (12.8, -37), (0, -37)]; cs.block(a, b, FD, 22.0, "hull"); cs.both([(x, FD, z) for x, z in a], (0, -1, 0), "hull")
    return dict(hull=hull, superstructure=top, railings=rails, nets=nets, hullnumber=num, hangar_door=door, vls_deck=vls, collider_hull=ch, collider_ss=cs), s.img


# ================================================================ the ship file
def build(made, variants, picture_part, gun30, cells=False):
    """from the Euromod Wasp's file: her Rolling Airframe launchers, radars, jammer, chaff and effects; the 30 mm guns are the FF(X)'s, the flight deck is laid out like the Independence's"""
    at, Ini, MOD, EU = S.at, S.Ini, S.MOD, S.STEAM; keep = {k: getattr(S, k) for k in ("SPAN", "K", "TOP", "BOT", "HALFW", "SIDE_H", "DECK_H", "ROW", "COL", "Z0")}; set_size(); parts, img = san_antonio()
    ini = Ini(EU + "vessels/usn_lhd_wasp.ini"); s = ini.s; old = {k: dict(v) for k, v in s.items()}; lcs = Ini(os.path.join(MOD, "vessels", "usn_lcs_independence.ini")).s; rel = "assets/models/ships/%s/" % UNIT; own = dict(ResourcesMaterialFolder=rel, Material=UNIT + "_mat.ini")
    ini.set("General", DefaultCameraDistance=4.4, MinCameraDistanceForeAft=2.3, MinCameraDistanceBroadside=1.0, CameraPivotHeight=0.2, Length=208, Beam=31.9); ini.set("Physics", Displacement=25300, MaxForwardVelocity=22, RudderTurnRate=1.8); ini.set("SensorData", IRSignature="Large", RCS=6000)
    ini.set("AI", UnitCostValue=4500, UnitScoreValue=6, Role="Landing"); ini.set("MainPowerSystem", Type="Diesel", HorsePower=41600)
    for k in [k for k in s if k.startswith(("LaunchPoint", "RecoveryPoint", "Elevator", "Taxi", "elevator", "hangar", "SensorSystem", "WeaponSystem", "coll_", "MK", "CIWS", "Truss", "Barrel", "Mount_", "FLIR", "CCTV", "mk38", "Gun", "Director", "SPN", "SPS", "Flag", "Wires", "railings", "deck", "superstructure"))] + ["Measured", "Hullnumber", "WeaponMagazine_SAM", "WeaponMagazineCIWS", "WeaponMagazineGunM242"]: ini.drop(k)
    sub = []
    def add(name, **kv): ini.set(name, clear=True, **kv); sub.append(name)
    ini.set("Models", clear=True, ResourcesFolder=rel, ResourcesRoot=UNIT + ".obj", ResourcesMesh="hull", ResourcesMaterialFolder=rel, ResourcesMaterial=UNIT + "_mat.ini")
    add("Superstructure", Mesh="superstructure", **own); add("Railings", Mesh="railings", ResourcesMaterialFolder=rel, Material=UNIT + "_rail_mat.ini", CastShadows="False"); add("Nets", Mesh="nets", ResourcesMaterialFolder=rel, Material=UNIT + "_net_mat.ini", CastShadows="False"); add("Hullnumber", Mesh="hullnumber", ResourcesMaterialFolder="ships/materials/hullnumbers/", Material="hullnumber")
    add("P27_Hangar_Door_LPD", Mesh="hangar_door", Position=at(0, DOOR[1], HANGAR + 0.35), Rotation="0,0,0", **own)
    f = (0, 45.6, -13.4); add("Flag1", Mesh="animatedflag", ResourcesMeshFolder="ships/usn_lcs_freedom/", RootMesh="usn_lcs_freedom.obj", ResourcesMaterialFolder="ships/materials/", Material="flag_us", Position=at(f[0], f[1] - 0.387 * 70, f[2] - 0.063 * 70))
    for n, p in (("Rudder_Left", (-6.3, -1.5, -97.0)), ("Rudder_Right", (6.3, -1.5, -97.0)), ("Propeller_1", (-6.3, -4.7, -90.0)), ("Propeller_2", (6.3, -4.7, -90.0))): add(n, **dict(old[n], ResourcesMeshFolder=WASP, RootMesh="usn_lhd_wasp.obj", ResourcesMaterialFolder=WASP, Position=at(*p)))
    add("Nav_Radar", **dict(old["Nav_Radar"], Position=at(0, 25.8, 60.6)))
    for n in [v for v in old["Submodels"].values() if v.startswith(("RAM_", "eu_ram"))]: add(n, **old[n])
    for (x, y, z, yaw), e in zip(RAMS, ("front", "aft")): s["eu_ram_mount_" + e]["Position"] = s["eu_ram_base_" + e]["Position"] = at(x, y, z)
    # ---- sensors: the big air-search radar in the after mast, the surface one in the forward mast
    d = lambda kind, name, p, box: dict(Type=kind, SystemName=name, Mount="Dummy", MountPosition=at(*p), Collider=box); a, b = (0, 36, -11.6), (0, 35, 53)
    eyes = [d("Visual", "Optics", (0, 21.5, 67.4), "coll_bridge"), d("Radar", "SPS-48", a, "coll_mast_aft"), d("Radar", "SPS-67", b, "coll_mast_fwd"), dict(Type="Radar", SystemName="Nav_Radar", Mount="Nav_Radar", Collider="coll_navradar"), d("ESM", old["SensorSystem13"]["SystemName"], b, "coll_mast_fwd"), d("ECM", "AN/SLQ-32(V)3", (0, 30, 53), "coll_mast_fwd")]
    ini.set("SensorSystems", clear=True, NumberOfSensorSystems=len(eyes))
    for i, kv in enumerate(eyes, 1): ini.set("SensorSystem%d" % i, clear=True, **kv)
    # ---- weapons
    for i, (k, arc, rest) in enumerate(((5, "-140,140", "0"), (6, "40,-40", "180")), 1): ini.set("WeaponSystem%d" % i, clear=True, **dict(old["WeaponSystem%d" % k], AssociatedSensors="SensorSystem2,SensorSystem3,SensorSystem4", FiringArcs=arc, RestAngles=rest, Collider="coll_ram_%d" % i))
    ini.set("WeaponMagazine_RAM", Collider="coll_ram_1"); s["WeaponMagazine_MK46"] = dict(lcs["WeaponMagazine_MK46"])
    for i, ((x, y, z, yaw), arc, rest) in enumerate(zip(GUNS, ("-140,140", "-175,-5"), ("0", "-90")), 1): gun30(ini, add, i, at(x, y, z).split(",") if False else (x, y, z), yaw, arc, rest, 2 + i, "coll_gun_%d" % i)
    for i, (k, p) in enumerate(((10, (-13.0, 8.0, -100)), (11, (13.0, 8.0, -98))), 5): ini.set("WeaponSystem%d" % i, clear=True, **dict(old["WeaponSystem%d" % k], Container1_Position=at(*p)))
    for i, k in ((7, 12), (8, 13)): ini.set("WeaponSystem%d" % i, clear=True, **old["WeaponSystem%d" % k])
    ini.set("WeaponSystems", clear=True, NumberOfWeaponSystems=8)
    # ---- flight deck
    air = {"usmc_mv-22b": "Squadron2,2", "usmc_ah-1z": "Squadron7,2", "usmc_uh-1y": "Squadron7,1"}; ini.set("AirGroup", clear=True, **air); fd = dict(lcs["FlightDeck"]); fd.pop("UnsupportedAircraft", None)
    fd.update(AircraftCapacity=5, NumberOfLaunchPoints=2, NumberOfRecoveryPoints=1, NumberOfTaxiPaths=3, LaunchDelay=30, SpawnInterval=40, GroundCrewCount=3, DeckParkSlots=4, FlightDeck_AmmoCapacity="12000/12000", Collider="coll_hangar")
    for k in [k for k in fd if "Accountable" in k]: fd.pop(k)
    ini.set("FlightDeck", clear=True, **fd); up = FD + 0.02; ini.set("Elevator1", clear=True, SpawnPosition=at(0, up, -25.0), RidePosition=at(0, up, -42.0))
    for i, (x, z) in enumerate(SPOTS, 1): ini.set("LaunchPoint%d" % i, clear=True, AllowedType="Helicopter,VTOL", BlocksRecoveryPoints=1, Position=at(x, up, z))
    x, z = SPOTS[1]; ini.set("RecoveryPoint1", clear=True, AllowedType="Helicopter", AssociatedElevators=1, BlocksLaunchPoints="1,2", Position=at(x, up, z), CircuitWaypoints="0,200,-1.2|0,100,-0.4"); ini.set("HelicopterLoading", clear=True, HIFR="True", Hoist="True", AllowHelicopters="All")
    ini.set("TaxiPath1", clear=True, From="Elevator1", To="LaunchPoint1", IsBackwards="True"); ini.set("TaxiPath2", clear=True, From="Elevator1", To="LaunchPoint2", IsBackwards="True"); ini.set("TaxiPath3", clear=True, From="RecoveryPoint1", To="Elevator1")
    ini.set("Animations", clear=True, NumberOfAnimationReferences=2, AnimationFile_1="animations_" + UNIT, AnimationFile_2="eu_animations_mk49")
    # ---- effects and hit boxes
    ini.set("Particles", BowWavePosition=at(0, 0, 96), PropWashPosition=at(0, -1.7, -104)); ini.set("Foam", HullFoamPosition=at(0, 0, 45), SternFoamPosition=at(0, 0, -106), HullFoamSize=0.8, SternFoamSize=0.85); ini.set("Compartments", clear=True, Compartment1FirePosition=at(0, 12, 82), Compartment2FirePosition=at(0, 16, 8), Compartment3FirePosition=at(0, FD, -70))
    boxes = {"coll_hangar": ((0, 15, -26), (26, 9, 22)), "coll_engineroom": ((0, 0, -6), (24, 9, 60)), "coll_CIC": ((0, 17, 44), (22, 9, 26)), "coll_bridge": ((0, 21.2, 60), (24, 3.4, 13)), "coll_mast_fwd": ((0, 33, 53), (8, 16, 8)), "coll_mast_aft": ((0, 32, -11.6), (9, 20, 9)), "coll_navradar": ((0, 25.8, 60.6), (3, 1, 3)),
             "coll_propulsion_port": ((-6.3, -4.7, -78), (2, 2, 26)), "coll_propulsion_stbd": ((6.3, -4.7, -78), (2, 2, 26)), "coll_rudder_port": ((-6.3, -4.2, -97), (1.5, 5.4, 4)), "coll_rudder_stbd": ((6.3, -4.2, -97), (1.5, 5.4, 4))}
    for i, (x, y, z, _) in enumerate(RAMS, 1): boxes["coll_ram_%d" % i] = ((x, y + 1.8, z), (3.6, 3.8, 3.6))
    for i, (x, y, z, _) in enumerate(GUNS, 1): boxes["coll_gun_%d" % i] = ((x, y + 1.0, z), (2.6, 2.4, 3.0))
    ini.set("Colliders", clear=True, UseKinematicCollision="True", NumberOfMeshColliders=2, NumberOfColliders=len(boxes), MeshCollider1="coll_hull", MeshCollider2="coll_ss", **{"Collider%d" % i: n for i, n in enumerate(boxes, 1)}); ini.set("coll_hull", clear=True, Collider="collider_hull"); ini.set("coll_ss", clear=True, Collider="collider_ss")
    for n, (p, z) in boxes.items(): ini.set(n, clear=True, Collider="Box", Position=at(*p), Rotation="0,0,0", Scale=at(*z))
    ini.set("Submodels", clear=True, **{"SubModel%d" % i: n for i, n in enumerate(sub, 1)})
    # ---- files
    folder = os.path.join(MOD, "assets", "models", "ships", UNIT); S.materials(folder, rel, UNIT, img); S.write_obj(os.path.join(folder, UNIT + ".obj"), "San Antonio-class landing ship dock", list(parts.items())); ini.write(os.path.join(MOD, "vessels", UNIT + ".ini"), made + "\nSan Antonio class (LPD-17 on): our own hull. " + build.__doc__)
    out = ["# " + made, "[Animations]", "NumberOfAnimations=2", "Animation1=HangarOpenAnim", "Animation2=HangarCloseAnim", ""]
    for n, q, a_, b_ in (("HangarOpenAnim", "P27_LPD_Up", 0, -88), ("HangarCloseAnim", "P27_LPD_Down", -88, 0)): out += ["[%s]" % n, "NumberOfSequencesToPlay=1", "Sequence1=" + q, "Sequence1_Model=P27_Hangar_Door_LPD", "", "[%s]" % q, "NumberOfSteps=2", "Time1=0", "RotationX1=%d" % a_, "Smoothness1=Linear", "Time2=11", "RotationX2=%d" % b_, "Smoothness2=Linear", ""]
    open(os.path.join(MOD, "animations", "animations_%s.ini" % UNIT), "w", newline="\r\n").write("\n".join(out)); n_ = rel + "numbers/"; os.makedirs(os.path.join(MOD, n_), exist_ok=True)
    for no, _, _ in SHIPS: S.digits(str(no), 128).save(os.path.join(MOD, n_, "lpd-%d.png" % no))
    variants(UNIT, [("%s LPD-%d" % (w_, no), "lpd-%d.png" % no, dt) for no, w_, dt in SHIPS], n_)
    if cells: return finish_cells(ini, s, sub, d, made, variants, n_, parts, img, keep)
    import render
    tex = np.asarray(img); g = [parts[k].group(tex) for k in ("hull", "superstructure")] + [parts["hangar_door"].moved((0, DOOR[1], HANGAR + 0.35)).group(tex)]
    for n in sub:
        kv = s[n]; par = s.get(kv.get("Parent", ""))
        if n.startswith("RAM_") or "ResourcesMeshFolder" not in kv or n == "Flag1": continue
        p, yaw = np.zeros(3), 0.0; chain = [kv]
        while chain[-1].get("Parent") in s: chain.append(s[chain[-1]["Parent"]])
        for c in chain: p = p + np.array([float(v) for v in c.get("Position", "0,0,0").split(",")]) * 70; yaw += float(c.get("Rotation", "0,0,0").split(",")[1])
        q = picture_part(kv, p, yaw)
        if q: g.append(q)
    render.render(g, 90, 0, 1400, ss=3, exposure=1.18).save(os.path.join(MOD, "ui", "profiles", UNIT + ".png"), optimize=True); t = render.render(g, 90, 89.9, 1400, ss=2, exposure=1.05)
    if t.width > t.height: t = t.rotate(90, expand=True)
    t.resize((512, round(t.height * 512 / t.width))).save(os.path.join(MOD, "ui", "plans", UNIT + ".png"), optimize=True)
    for k, v in keep.items(): setattr(S, k, v)
    return UNIT, ["Type=LPD,Landing Ship", "Default=San Antonio-class,San Antonio", "DefaultDescription=The San Antonio class carries about 700 Marines, their vehicles and two air-cushion landing craft in a well dock behind the stern gate. Its flight deck and hangar take MV-22B Ospreys and helicopters. The sides lean inward and both masts are enclosed to make the ship harder to see on radar. For its own defence it has two Rolling Airframe launchers and two 30 mm guns; against anything more it needs escorts."] + ["Variant%d=%s LPD-%d,%s" % (i, w_, no, w_) for i, (no, w_, _) in enumerate(SHIPS, 1)]


def finish_cells(ini, s, sub, d, made, variants, numbers, parts, img, keep):
    """The version that was planned and never fitted: two eight-cell Mk 41 launchers in the bow with Evolved Sea Sparrows, four to a cell. Launchers, missile and guidance link are the Euromod's, as on its German frigate F126 (which has no Aegis either)."""
    at, unit = S.at, UNIT + "_vls"; src = S.Ini(S.STEAM + "vessels/usn_ffg_constellation.ini").s; y = 12.0
    for _, yy, z in [v for v in parts["vls_deck"].v if v[1] > 0]: y = max(y, yy)
    rel = "assets/models/ships/%s/" % UNIT; kv = dict(Mesh="vls_deck", ResourcesMaterialFolder=rel, Material=UNIT + "_mat.ini"); ini.set("VLS_deck", clear=True, **kv); sub.append("VLS_deck"); base = src["8-cell_mk41_base_1"]; n = 8
    for b, x in ((1, -1.85), (2, 1.85)):
        k = "8-cell_mk41_base_%d" % b; q = {a: v for a, v in base.items() if a != "Parent"}; q.update(Position=at(x, y - 0.12, VLS_Z), Rotation="0,0,0"); ini.set(k, clear=True, **q); sub.append(k)
        for m in ["mk41_block_1_cell_%d" % i for i in range(1, 9)] + ["mk41_block_1_exhaust_vent"]: w = m.replace("block_1", "block_%d" % b); ini.set(w, clear=True, **dict(src[m], Parent=k)); sub.append(w)
        n += 1; w = {a: v.replace("mk41_block_1_", "mk41_block_%d_" % b).replace("Mk41_Block_1_", "Mk41_Block_%d_" % b).replace("8-cell_mk41_base_1", k) for a, v in src["WeaponSystem2"].items()}
        w.pop("ExternalGuidingSystems", None); w.update(AssociatedSensors="SensorSystem7,SensorSystem2", AssociatedSearchSensors="SensorSystem2,SensorSystem3,SensorSystem4", AssociatedMagazine="WeaponMagazineVLS_%d" % b, Collider="coll_vls", SystemGroup="MK41_bow"); ini.set("WeaponSystem%d" % n, clear=True, **w); ini.set("WeaponMagazineVLS_%d" % b, clear=True, **dict(src["WeaponMagazineVLS_1"], Collider="coll_vls"))
    s["WeaponSystems"]["NumberOfWeaponSystems"] = "10"; ini.set("SensorSystem7", clear=True, **d("Radar", "eu_2T_Datalink", (0, 35, 53), "coll_mast_fwd")); s["SensorSystems"]["NumberOfSensorSystems"] = "7"; a = s["Animations"]; a.update(NumberOfAnimationReferences="3", AnimationFile_3="eu_animations_mk41_v2")
    c = s["Colliders"]; i = int(c["NumberOfColliders"]) + 1; c.update({"NumberOfColliders": str(i), "Collider%d" % i: "coll_vls"}); ini.set("coll_vls", clear=True, Collider="Box", Position=at(0, y - 2, VLS_Z), Rotation="0,0,0", Scale=at(7.4, 4.4, 3.2)); ini.set("AI", UnitCostValue=5000)
    ini.set("Submodels", clear=True, **{"SubModel%d" % i: k for i, k in enumerate(sub, 1)}); ini.write(os.path.join(S.MOD, "vessels", unit + ".ini"), made + "\nSan Antonio class with the vertical launcher she was designed for. " + finish_cells.__doc__)
    variants(unit, [("%s LPD-%d" % (w_, no), "lpd-%d.png" % no, dt) for no, w_, dt in SHIPS], numbers)
    for k, v in keep.items(): setattr(S, k, v)
    import shutil
    for f in ("profiles", "plans"): shutil.copyfile(os.path.join(S.MOD, "ui", f, UNIT + ".png"), os.path.join(S.MOD, "ui", f, unit + ".png"))
    return unit, ["Type=LPD,Landing Ship", "Default=San Antonio-class (VLS),San Antonio", "DefaultDescription=A San Antonio-class ship with the two eight-cell Mk 41 vertical launchers that were planned for her bow and never fitted in real life. They hold 64 Evolved Sea Sparrows, so she can defend herself and the ships close by. Everything else is as on her sisters: Marines, a well dock, a flight deck for MV-22B Ospreys and helicopters, two Rolling Airframe launchers and two 30 mm guns."] + ["Variant%d=%s LPD-%d (VLS),%s" % (i, w_, no, w_) for i, (no, w_, _) in enumerate(SHIPS, 1)]
