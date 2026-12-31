"""The shapes and paint of our own ships. Measurements in metres from public photographs and published main dimensions."""
import math
import numpy as np
import shipkit as S
from shipkit import Mesh, Skin, through, px, K


def line(zs, zb, hw, y):
    """a line along the hull: the station z runs from the line's own bow end zb; hw and y are (z, value) tables (z rising)"""
    z0 = zs[0]; out = []
    for z in zs:
        t = (z - zs[-1]) / (z0 - zs[-1]) if z0 != zs[-1] else 0; w = z if z < zb - 14 else zb - 14 + (z - (zb - 14)) * 14 / (z0 - zb + 14)
        out.append((through(hw, w), through(y, w), w))
    return out


# the paint the other US ships in the game wear (measured on the Euromod Constellation and Burke skins)
HAZE = dict(hull=(118, 120, 122), deck=(64, 68, 68), dark=(84, 87, 88), glass=(74, 94, 106), white=(200, 200, 196), radome=(118, 121, 123), metal=(98, 101, 103), red=(158, 56, 50), black=(24, 25, 26), under=(150, 53, 47), yellow=(196, 150, 40), door=(126, 128, 130))
def waterline(s, y0, y1):
    """red below, a black band at the water"""
    s.rect(-66, -7, 66, y0, HAZE["red"]); s.rect(-66, y0, 66, y1, HAZE["black"])
    for v in "FB": s.rect(-17, -7, 17, y0, HAZE["red"], views=v); s.rect(-17, y0, 17, y1, HAZE["black"], views=v)


def hellfire(m, x, y, z):
    """the surface warfare module's launcher: 24 Hellfires standing in a low box, four rows of six lids"""
    m.box((x, y + 0.45, z), (2.35, 0.45, 1.55), "hull"); m.box((x, y + 0.93, z), (2.15, 0.04, 1.38), "metal")
    for i in range(6):
        for j in range(4): m.box((x + (i - 2.5) * 0.70, y + 1.0, z + (j - 1.5) * 0.66), (0.29, 0.05, 0.27), "white")


def containers(m, zs, y):
    """what stays on deck under a container launcher that lies across the stern: two rails, a cradle, the hinge block and the power pack"""
    for k, z in enumerate(zs):
        s = -1 if k == 0 else 1
        for dz in (-0.95, 0.95): m.box((-s * 0.9, y + 0.14, z + dz), (5.6, 0.14, 0.16), "metal")
        for x in (-5.0, -1.6, 1.8): m.box((s * -x * 1.0, y + 0.2, z), (0.14, 0.12, 1.35), "metal")
        m.box((s * 4.75, y + 0.35, z - 1.25), (0.35, 0.35, 0.18), "hull"); m.box((s * 4.75, y + 0.35, z + 1.25), (0.35, 0.35, 0.18), "hull")
    m.box((0, y + 0.6, sum(zs) / 2), (1.3, 0.6, 0.62), "hull"); m.box((2.6, y + 0.45, sum(zs) / 2), (0.8, 0.45, 0.5), "hull")


def sonar_gear(m, y, z):
    """handling gear of the towed sonar on an open stern: winch house, drum, two rails and the gallows over the transom"""
    m.box((0.4, y + 1.05, z + 3.6), (2.6, 1.05, 1.3), "hull"); m.box((0.4, y + 2.14, z + 3.6), (2.5, 0.06, 1.2), "deck")
    for k in range(8): a, b = [math.radians(v) for v in (k * 45, k * 45 + 45)]; m.both([(-4.6, y + 1.05 + 0.85 * math.sin(a), z + 3.4 + 0.85 * math.cos(a)), (-4.6, y + 1.05 + 0.85 * math.sin(b), z + 3.4 + 0.85 * math.cos(b)), (-2.6, y + 1.05 + 0.85 * math.sin(b), z + 3.4 + 0.85 * math.cos(b)), (-2.6, y + 1.05 + 0.85 * math.sin(a), z + 3.4 + 0.85 * math.cos(a))], (0, math.sin((a + b) / 2), math.cos((a + b) / 2)), "dark")
    for x in (-4.65, -2.55): m.box((x, y + 0.95, z + 3.4), (0.07, 0.95, 0.95), "metal")
    for x in (0.9, 4.1): m.box((x, y + 0.12, z), (0.12, 0.12, 2.2), "metal"); m.bar((x, y, z + 1.5), (x, y + 3.3, z - 1.5), 0.16, "hull"); m.bar((x, y, z - 1.2), (x, y + 3.3, z - 1.5), 0.12, "hull")
    m.bar((0.9, y + 3.3, z - 1.5), (4.1, y + 3.3, z - 1.5), 0.17, "hull"); m.box((2.5, y + 3.0, z - 1.5), (0.3, 0.25, 0.25), "metal"); m.box((-3.6, y + 0.35, z - 1.4), (0.35, 0.35, 0.5), "metal")


def sonar_fish():
    """the towed body of the sonar: a plump fish with a tail"""
    m = Mesh(); m.bar((0, 0, -1.5), (0, 0, 1.5), 0.42, "metal", 12); m.bar((0, 0, 1.4), (0, 0, 1.95), 0.28, "dark", 12); m.box((0, 0.5, 0.2), (0.06, 0.25, 0.4), "metal")
    m.box((0, 0, -1.7), (0.85, 0.04, 0.3), "metal"); m.box((0, 0, -1.7), (0.04, 0.6, 0.3), "metal"); return m


def fittings(s, spots, rafts, top):
    """what gives the other ships their life close up: life rings, fire stations, lockers, vents and lamps on the walls; white raft canisters in racks along the deck edge"""
    for k, (z, y) in enumerate(spots):
        for v in "RL":
            x0, y0 = px(v, z, y); u = K * 0.32; s.d.ellipse((x0 - u, y0 - u, x0 + u, y0 + u), outline=(206, 92, 40), width=int(K * 0.15))
            s.rect(z + 0.7, y - 0.35, z + 1.15, y + 0.35, (176, 48, 40) if k % 2 else (196, 196, 190), (70, 72, 74), 1, v); s.rect(z - 1.5, y - 0.5, z - 0.8, y + 0.5, (106, 108, 110), (76, 78, 80), 2, v); s.rect(z + 1.5, y + 0.1, z + 1.8, y + 0.4, (210, 206, 180), (60, 62, 64), 1, v)
            s.line([(z - 2.0, y - 0.9), (z - 2.0, y + 1.3)], (88, 90, 92), 2, v); s.line([(z - 2.4, y - 0.9), (z - 2.4, y + 1.3)], (88, 90, 92), 2, v)
    for x, y, z in rafts:
        for g in (1, -1): top.bar((g * x, y + 0.45, z - 0.75), (g * x, y + 0.45, z + 0.75), 0.36, "white", 10); top.box((g * x, y + 0.08, z), (0.4, 0.08, 0.6), "metal"); top.box((g * x, y + 0.45, z), (0.38, 0.38, 0.05), "dark")


# ================================================================ Independence class
def independence():
    hull, top, rails, nets = Mesh(), Mesh(), Mesh(), Mesh()
    zs = [63.7, 62.6, 61, 59, 56.5, 53.5, 50, 46, 41.5, 36.5, 31, 25.5, 20.5, 16]
    D = line(zs, 63.7, ((16, 7.3), (20, 7.1), (30, 6.2), (45, 4.2), (56, 2.2), (63.7, 0.12)), ((16, 8.4), (40, 7.9), (63.7, 7.3)))
    N = line(zs, 63.3, ((16, 8.7), (30, 7.5), (45, 5.3), (56, 2.8), (63.3, 0.14)), ((16, 3.5), (30, 4.1), (45, 5.1), (56, 6.1), (63.3, 6.7)))
    W = line(zs, 58.6, ((16, 5.2), (30, 4.2), (45, 2.4), (54, 0.9), (58.6, 0.05)), ((16, 0), (58.6, 0)))
    C = line(zs, 60.2, ((16, 1.6), (30, 1.2), (50, 0.4), (60.2, 0.03)), ((16, -4.3), (54, -3.6), (58, -2.6), (60.2, -1.6)))
    side = lambda a, b, **k: hull.strip(a, b, (1, 0.1, 0.15), **k)
    side(N, D, view="R"); side(W, N, view="R"); side(C, W, view="R")
    foredeck = [(0, y, z) for _, y, z in D]; hull.strip(D, foredeck, (0, 1, 0), view="T")
    hull.strip(C, [(0, y - 0.05, z) for _, y, z in C], (0, -1, 0), view="under")
    hull.add([D[0], N[0], (-N[0][0],) + N[0][1:], (-D[0][0],) + D[0][1:]], (0, 0, 1), "hull")
    # middle hull under the wings
    za = [16, 8, 0, -10, -25, -45, -61]
    hull.strip([(1.6, -4.3 + 0.03 * max(0, 16 - z), z) for z in za], [(5.2, 0, z) for z in za], (1, -0.3, 0), view="under"); hull.strip([(5.2, 0, z) for z in za], [(6.4, 3.9, z) for z in za], (1, 0, 0), view="under")
    hull.strip([(0, -4.3 + 0.03 * max(0, 16 - z), z) for z in za], [(1.6, -4.3 + 0.03 * max(0, 16 - z), z) for z in za], (0, -1, 0), view="under")
    # the wide body: upper edge, knuckle, and the roof of the two tunnels
    zb = [16, 12, 8, 4, 0, -3, -6, -12, -20, -30, -40, -50, -58, -63.4]
    E = [(through(((-63.4, 13.6), (-8, 13.7), (0, 12.3), (8, 9.9), (16, 7.3)), z), through(((-63.4, 9.6), (4, 9.6), (16, 8.4)), z), z) for z in zb]
    M = [(through(((-63.4, 15.7), (-8, 15.8), (0, 14.3), (8, 11.4), (16, 8.7)), z), through(((-63.4, 2.7), (-6, 2.7), (4, 3.3), (16, 3.5)), z), z) for z in zb]
    hull.strip(M, E, (1, 0.2, 0.1), view="R")
    front = [k for k in range(len(zb)) if zb[k] >= -6]; hull.strip([(5.2 if zb[k] == 16 else 6.0, 0.5 if zb[k] == 16 else 3.7, zb[k]) for k in front], [M[k] for k in front], (0, -1, 0), view="under")
    # outriggers
    zo = [-1.5, -4, -8, -14, -22, -35, -50, -61.5]
    O1 = [(through(((-61.5, 15.65), (-12, 15.7), (-4, 15.15), (-1.5, 14.7)), z), 2.7 + 0.35 * max(0, (z + 8) / 6.5), z) for z in zo]
    O2 = [(through(((-61.5, 14.9), (-14, 14.9), (-1.5, 14.6)), z), 0, z - 0.6 * (z == -1.5)) for z in zo]
    O3 = [(through(((-61.5, 14.2), (-14, 14.2), (-1.5, 14.5)), z), -1.9, z - 1.6 * (z == -1.5)) for z in zo]
    I3 = [(through(((-61.5, 12.9), (-14, 12.9), (-1.5, 14.4)), z), -1.9, z - 1.6 * (z == -1.5)) for z in zo]
    I1 = [(through(((-61.5, 11.4), (-14, 11.6), (-1.5, 14.4)), z), 3.7, z) for z in zo]
    side(O2, O1, view="R"); side(O3, O2, view="R"); hull.strip(I3, O3, (0, -1, 0), view="under"); hull.strip(I1, I3, (-1, 0, 0), view="under"); hull.strip([(6.4, 3.7, z) for z in zo], I1, (0, -1, 0), view="under")
    # stern: a flat transom with the two tunnels open below it
    zt = -63.4; t = lambda *p: [(x, y, zt + (0.25 * (9.6 - y))) for x, y in p]
    for poly in (((0, 3.7), (0, 9.6), (13.6, 9.6), (15.0, 5.2), (14.2, 3.7)), ((14.2, 3.7), (15.0, 5.2), (15.7, 2.7), (14.9, 0), (14.2, -1.9), (12.9, -1.9), (11.4, 3.7)), ((0, -1.6), (0, 3.7), (6.4, 3.7), (5.2, 0), (3.5, -1.6))): hull.both(t(*poly), (0, 0, -1), "B")
    hull.strip([(15.7, 2.7, -61.5), (15.7, 2.7, -61.7)], [(15.65, 2.7, -61.5), (13.6, 9.6, -63.4)], (1, 0, 0), view="R")
    # weather deck: walkways and the flight deck
    hull.strip(E, [(0, y, z) for _, y, z in E], (0, 1, 0), view="T")

    # deckhouse with the bridge, hangar inside its after end
    lo = [(0, 20.8), (4.2, 20.2), (7.0, 15.2), (9.6, 4), (9.9, -19), (6.3, -19), (0.4, -19), (0, -19)]; hi = [(0, 16.2), (4.3, 15.5), (6.5, 10.6), (8.2, 3), (8.5, -19), (6.3, -19), (0.4, -19), (0, -19)]
    foot = [8.2, 8.2, 8.3, 9.6, 9.6, 9.6, 9.6, 9.6]
    top.block(lo, hi, 0, 16.2, y0s=foot, open_faces=(4, 5, 6), roof="T")
    q = lambda x0, x1, y0, y1: [(x0, y0, -19), (x1, y0, -19), (x1, y1, -19), (x0, y1, -19)]
    top.both([(6.3, 9.6, -19), (9.9, 9.6, -19), (8.5, 16.2, -19), (6.3, 16.2, -19)], (0, 0, -1), "B")
    for p in (q(-0.4, 0.4, 9.6, 16.2), q(0.4, 6.3, 15.0, 16.2), q(-6.3, -0.4, 9.6, 16.2)): top.add(p, (0, 0, -1), "B")
    for p, o in (([(0.4, 9.6, -19), (0.4, 9.6, -5), (0.4, 15, -5), (0.4, 15, -19)], (1, 0, 0)), ([(6.3, 9.6, -19), (6.3, 9.6, -5), (6.3, 15, -5), (6.3, 15, -19)], (-1, 0, 0)),
                 ([(0.4, 15, -19), (6.3, 15, -19), (6.3, 15, -5), (0.4, 15, -5)], (0, -1, 0)), ([(0.4, 9.6, -5), (6.3, 9.6, -5), (6.3, 15, -5), (0.4, 15, -5)], (0, 0, -1)), ([(0.4, 9.63, -19), (6.3, 9.63, -19), (6.3, 9.63, -5), (0.4, 9.63, -5)], (0, 1, 0))): top.add(p, o, "dark" if o[1] < 1 else "deck")
    # upper house, intakes
    top.block([(0, 11.6), (2.9, 11.0), (4.7, 7.5), (5.1, -3.6), (0, -3.6)], [(0, 9.8), (2.4, 9.3), (4.0, 6.2), (4.4, -2.8), (0, -2.8)], 16.2, 20.4)
    top.block([(0, -3.0), (4.2, -3.0), (4.4, -7.5), (0, -7.5)], [(0, -3.0), (3.7, -3.0), (3.9, -6.9), (0, -6.9)], 16.2, 18.5)
    for x in (-2.1, 2.1): top.box((x, 20.42, -0.6), (1.5, 0.06, 1.7), "black"); top.box((x, 18.52, -5.0), (1.3, 0.06, 1.3), "black")
    # radar cone, tripod and mast
    top.cone(0, 5.6, 20.4, 25.4, 2.35, 1.35, "radome", 18); top.cone(0, 5.6, 25.4, 25.7, 1.35, 0.9, "radome", 18)
    for x in (-1, 1): top.bar((x * 3.1, 20.4, 3.2), (x * 0.7, 31.0, 4.9), 0.30, "metal", r2=0.2); top.bar((x * 1.75, 26.3, 4.1), (0, 28.8, 7.2), 0.12, "metal")
    top.bar((0, 20.4, 9.3), (0, 30.2, 5.9), 0.26, "metal", r2=0.2); top.bar((-1.8, 26.3, 4.1), (1.8, 26.3, 4.1), 0.14, "metal")
    top.box((0, 27.4, 5.4), (1.5, 0.10, 1.5), "metal"); top.dome(0, 6.2, 27.5, 0.92, "white", 1.25); top.box((0, 30.9, 5.2), (1.1, 0.10, 1.1), "metal"); top.dome(0, 5.9, 31.0, 0.85, "white", 1.25)
    top.bar((-4.6, 30.4, 4.8), (4.6, 30.4, 4.8), 0.12, "metal"); top.bar((0, 30.9, 4.7), (0, 38.0, 4.7), 0.20, "metal", r2=0.08)
    for y, r in ((34.2, 0.75), (35.4, 0.6), (36.6, 0.5)): top.cone(0, 4.7, y, y + 0.35, r, r, "metal", 10)
    top.bar((-1.6, 35.0, 4.7), (1.6, 35.0, 4.7), 0.06, "metal")
    for x, z in ((-3.4, 1.0), (3.4, 1.0), (-3.0, 8.2), (3.0, 8.2)): top.bar((x, 20.4, z), (x * 1.12, 31.5, z - 0.5), 0.05, "metal", 4, 0.02)
    for x in (-5.9, 5.9): top.dome(x, 8.6, 16.2, 1.25, "hull", 1.05, stand=0.5)
    for x, z in ((-2.6, 13.0), (2.6, 13.0), (-6.6, 0.5), (6.6, 0.5)): top.dome(x, z, 16.2, 0.42, "white", 1.1, 10, 0.3)
    top.box((0, 17.0, 13.4), (0.2, 0.8, 0.2), "metal"); top.box((0, 17.9, 13.4), (1.3, 0.10, 0.12), "white")
    top.box((0, 16.55, -13.2), (1.7, 0.35, 1.7), "hull")                    # stand of the SeaRAM
    for x in (-6.5, 6.5): top.box((x, 16.35, -9.0), (1.0, 0.15, 1.0), "hull")
    for z, w in ((58, 0.25), (55, 0.3)): hull.box((0, through(((16, 8.4), (40, 7.9), (63.7, 7.3)), z) + 0.35, z), (w, 0.35, 0.5), "hull")
    for x in (-4.6, 4.6): hull.box((x, 8.5, 24.5), (0.5, 0.45, 0.6), "hull")
    module = Mesh(); hellfire(module, 0, 8.15, 23.0)
    fittings(None, (), [(9.9 + 0.9, 9.6, z) for z in (-2, -4, -11, -16.5)] + [(7.2, 16.2, z) for z in (-1, -3.0, -12.4, -14.4)], top)
    for x in (-11.8, 11.8): top.box((x, 10.1, 1.5), (0.5, 0.5, 0.9), "hull")
    for x in (-7.2, 7.2): top.box((x, 12.6, -19.15), (0.5, 0.5, 0.15), "glass")

    mirror = lambda pts: [pts, [(-x, y, z) for x, y, z in pts]]
    for l in mirror([(x * 0.94, y, z) for x, y, z in D[2:11]]) + mirror([(x - 0.15, y, z) for x, y, z in E[4:9]]) + mirror([(5.2, 16.2, 13.0), (6.4, 16.2, 10.3), (8.0, 16.2, 3), (8.3, 16.2, -18.8), (0.1, 16.2, -18.8)]): rails.fence(l, 1.1)
    for l in mirror([(13.7, 9.55, -20), (13.65, 9.55, -40), (13.6, 9.55, -63.2)]): nets.fence(l, 1.5, (1 if l[0][0] > 0 else -1, 0.10, 0))
    nets.fence([(-13.4, 9.55, -63.4), (13.4, 9.55, -63.4)], 1.4, (0, 0.10, -1))

    s = Skin(dict(HAZE)); s.plates(2.6, 1.35, -6); waterline(s, -0.85, 0.25)
    # bridge windows all round, side windows and doors of the house
    s.panes(-4.25, 13.75, 4.25, 15.05, 8, "F"); s.panes(10.9, 13.75, 16.6, 15.05, 5); s.panes(6.4, 13.75, 9.2, 15.0, 2)
    for z in (4.6, 6.0): s.rect(z, 13.9, z + 1.0, 15.0, (26, 40, 48), (168, 170, 170))
    for z, y in ((-1, 9.7), (-6.5, 9.7), (-15.5, 9.7)): s.door(z, y)
    for z, y, w, h in ((-3.6, 12.4, 0.8, 1.6), (-4.7, 12.4, 0.8, 1.6), (-10.4, 12.6, 0.9, 1.3), (-11.6, 12.6, 0.9, 1.3), (1.2, 11.6, 0.8, 1.2), (4.2, 17.2, 0.55, 2.4), (3.3, 17.2, 0.55, 2.4), (2.4, 17.2, 0.55, 2.4), (1.5, 17.2, 0.55, 2.4)): s.louvre(z, y, w, h)
    for z0, y0 in ((-7.2, 5.4), (-34.5, 5.2)):                                   # groups of small intakes on the outriggers
        for i in range(3 if z0 > -20 else 4):
            for j in range(2): s.louvre(z0 - i * 1.05, y0 + j * 1.45, 0.75, 1.1)
    for z in (-11.5, -12.6, -21, -25.4, -40.2): s.louvre(z, 6.7, 0.75, 1.1)
    for z in (22, 24): s.louvre(z, 6.0, 0.8, 1.0)
    for z in (31, 34.5): s.rect(z, 5.9, z + 0.9, 7.0, (70, 72, 74), (168, 168, 165))
    s.rect(-54.5, 3.1, -47.2, 7.6, (34, 35, 36), (90, 90, 88), 4); s.rect(-53.6, 3.9, -48.6, 5.0, (92, 94, 96)); s.rect(-53.0, 5.0, -52.4, 7.0, (40, 52, 84)); s.line([(-54.2, 6.9), (-47.4, 6.9)], (120, 120, 118), 4)
    s.port(-57.5, 5.4, 0.4); s.port(-60.2, 4.3, 0.4); s.port(-9.5, 4.0, 0.3)
    for z in (58.6,): s.rect(z, 5.6, z + 1.4, 6.6, (48, 49, 50), (100, 100, 98))
    # stern: name, doors, hull openings; hangar front with its two doors
    s.rect(-4.1, 4.3, 4.1, 8.9, None, (92, 97, 98), 3, "B")
    for x in (-11.5, 10.3, -8.8, 7.6): s.rect(x, 7.0, x + 1.2, 8.3, (132, 138, 140), (92, 96, 97), 2, "B")
    for x in (-12.7, 12.7): s.port(x, 5.0, 0.45, "B")
    s.rect(-6.3, 9.6, -0.4, 15.0, (196, 197, 194), (92, 92, 90), 4, "B")
    for y in np.arange(10.2, 15, 0.55): s.line([(-6.25, y), (-0.45, y)], (174, 175, 172), 1, "B")
    for k in range(20): x = -6.2 + k * 0.29; s.side([(x, 9.65), (x + 0.15, 9.65), (x + 0.29, 10.15), (x + 0.14, 10.15)], (212, 142, 34), views="B")
    s.rect(6.9, 12.9, 8.3, 14.2, (26, 40, 48), (160, 160, 156), 3, "B"); s.door(-8.2, 9.7, "B"); s.rect(-8.3, 12.9, -6.9, 14.2, (26, 40, 48), (160, 160, 156), 3, "B")
    # decks
    w = (206, 208, 208); d = lambda pts, width=6: s.line(pts, w, width, "T")
    d([(-61.8, -11.6), (-61.8, 11.6), (-22.5, 11.6), (-22.5, -11.6), (-61.8, -11.6)]); d([(-61.8, 0), (-19.5, 0)]); d([(-22.5, 6.4), (-46, 6.4)], 4); d([(-22.5, -6.4), (-46, -6.4)], 4); d([(-46, -9), (-46, 9)], 4)
    a = px("T", -42.5, 4.0); b = px("T", -34.5, -4.0); s.d.ellipse((*a, *b), outline=w, width=7); s.d.ellipse((px("T", -39.1, 0.6)[0], px("T", 0, 0.6)[1], px("T", -37.9, 0)[0], px("T", 0, -0.6)[1]), fill=w)
    for k in np.arange(-11, 11, 1.1): d([(-50.5, k), (-50.5, k + 0.6)], 7)
    s.rect(-56.6, 3.4, -53.2, 6.8, (92, 94, 92), w, 5, "T")
    s.rect(-18.9, -8.5, 16, 8.5, (76, 81, 81), None, 2, "T"); a = px("T", -21, 8.4); 
    s.rect(-3, -4.4, 9.8, 4.4, (82, 87, 87), None, 2, "T")
    a = px("T", 36.5, 5.5); b = px("T", 47.5, -5.5); s.d.ellipse((*a, *b), outline=(150, 60, 50), width=3)
    s.rect(23.0, -4.6, 34.5, 4.6, None, (150, 60, 50), 3, "T")
    for z in np.arange(18, 60, 3.0): s.line([(z, -7), (z, 7)], (60, 65, 65), 1, "T")
    fittings(s, ((-2.5, 11.2), (-13.5, 11.2), (7.5, 11.0)), (), top); s.wear(150, 9, 1.5, 0.8); s.shade([hull.group((255,) * 3), top.group((255,) * 3)])
    # hull numbers: both bows and the stern
    num = Mesh(); 
    for sg in (1, -1):
        def on(z, y):
            f = lambda L: through(tuple((p[2], p[0]) for p in reversed(L)), z); g = lambda L: through(tuple((p[2], p[1]) for p in reversed(L)), z); t = (y - g(W)) / (g(N) - g(W)); return (sg * (f(W) + t * (f(N) - f(W)) + 0.05), y, z)
        z0, z1 = 51.4, 55.6; uv = [(0, 0), (1, 0), (1, 1), (0, 1)] if sg > 0 else [(1, 0), (0, 0), (0, 1), (1, 1)]; cols = [z0 + (z1 - z0) * k / 4 for k in range(5)]
        for a, b in zip(cols, cols[1:]):
            u = lambda z: (z - z0) / (z1 - z0) if sg > 0 else 1 - (z - z0) / (z1 - z0); num.add([on(a, 2.6), on(b, 2.6), on(b, 4.7), on(a, 4.7)], (sg, -0.3, 0.3), "hull", uvs=[(u(a), 0), (u(b), 0), (u(b), 1), (u(a), 1)])
    num.add([(2.0, 6.9, -62.80), (-2.0, 6.9, -62.80), (-2.0, 8.9, -63.30), (2.0, 8.9, -63.30)], (0, 0, -1), "hull", uvs=[(1, 0), (0, 0), (0, 1), (1, 1)])
    door = Mesh()                                                           # hangs from its upper edge and swings up under the hangar roof
    door.add([(-2.95, -5.4, 0), (2.95, -5.4, 0), (2.95, 0, 0), (-2.95, 0, 0)], (0, 0, -1), "door"); door.add([(-2.95, -5.4, 0.12), (2.95, -5.4, 0.12), (2.95, 0, 0.12), (-2.95, 0, 0.12)], (0, 0, 1), "door")
    # simple bodies for hits and floating
    ch = Mesh(); ch.block([(0, 63.5), (6, 38), (8.7, 16), (15.7, -6), (15.7, -63), (0, -63)], [(0, 63.5), (6, 38), (7.4, 16), (13.7, -6), (13.7, -63), (0, -63)], -4.2, 8.8, "hull"); ch.both([(0, -4.2, 63.5), (6, -4.2, 38), (8.7, -4.2, 16), (15.7, -4.2, -6), (15.7, -4.2, -63), (0, -4.2, -63)], (0, -1, 0), "hull")
    cs = Mesh(); cs.block([lo[0], lo[1], lo[2], lo[3], lo[4], (0, -19)], [hi[0], hi[1], hi[2], hi[3], hi[4], (0, -19)], 8.8, 16.2, "hull"); cs.both([(0, 8.8, 20.8), (4.2, 8.8, 20.2), (7, 8.8, 15.2), (9.6, 8.8, 4), (9.9, 8.8, -19), (0, 8.8, -19)], (0, -1, 0), "hull")
    return dict(sonar_fish=sonar_fish(), hull=hull, superstructure=top, railings=rails, nets=nets, hullnumber=num, hangar_door=door, module_hellfire=module, collider_hull=ch, collider_ss=cs), s.img


# ================================================================ FF(X)
def ffx():
    """after the Navy's published picture, and measured on side photographs of the Legend-class cutter whose hull she takes: low stern, flight deck 6 m above the water, sides flush from the water to the deckhouse roof,
    faceted bridge front, tall raked mast on a pedestal, boxy funnel"""
    hull, top, rails, nets = Mesh(), Mesh(), Mesh(), Mesh()
    zs = [64, 63, 61.5, 59.5, 57, 54, 50, 45, 39, 32, 24, 14, 2, -12, -26, -38, -50.5]; zf = [-50.5, -52.6, -55, -58, -61.5, -63.8]; za = zs + zf[1:]
    dy = ((-63.8, 4.7), (-52.6, 4.7), (-50.5, 6.3), (-20, 6.3), (10, 6.7), (30, 7.2), (48, 7.75), (64, 8.4)); stem = lambda y: 64 - (8.4 - y) * 1.03
    def ln(zb, hw, y): return line(za, zb, hw, y)
    D = ln(64, ((-63.8, 7.3), (-50, 7.75), (-30, 8.1), (16, 8.15), (32, 7.75), (44, 6.6), (54, 4.4), (60, 2.2), (64, 0.12)), dy)
    N = ln(stem(5.0), ((-63.8, 7.25), (-50, 7.75), (-30, 8.1), (12, 8.15), (28, 7.2), (40, 5.3), (50, 2.9), (stem(5.0), 0.08)), ((-63.8, 2.6), (-50, 3.0), (0, 3.2), (30, 4.1), (stem(5.0), 5.0)))
    W = ln(stem(0), ((-63.8, 6.5), (-40, 7.5), (-20, 7.9), (8, 7.8), (26, 6.0), (38, 3.7), (47, 1.7), (stem(0), 0.05)), ((-63.8, 0), (stem(0), 0)))
    # below the water, after the line drawings of the Legend class: a level keel, the foot of the bow cut back and rounded, the bottom rising only under the flight deck
    B = ln(52.6, ((-63.8, 5.9), (-40, 7.0), (-20, 7.4), (6, 7.2), (24, 5.0), (38, 2.4), (52.6, 0.04)), ((-63.8, -0.7), (-48, -1.7), (-30, -3.0), (-15, -3.3), (52.6, -3.3)))
    M = ln(48.6, ((-63.8, 4.4), (-40, 5.2), (-20, 5.6), (6, 5.4), (24, 3.1), (38, 1.2), (48.6, 0.03)), ((-63.8, -1.1), (-48, -2.4), (-28, -4.5), (-16, -4.9), (48.6, -4.9)))
    C = ln(42.5, ((-63.8, 1.1), (30, 0.8), (42.5, 0.02)), ((-63.8, -1.3), (-48, -2.8), (-27, -5.3), (-16, -5.7), (42.5, -5.7)))
    side = lambda a, b, **k: hull.strip(a, b, (1, 0.05, 0.15), **k)
    bend = lambda t: [tuple((1 - t) * (1 - 2 * t) * np.array(d) + 4 * t * (1 - t) * np.array(n) + t * (2 * t - 1) * np.array(w)) for d, n, w in zip(D, N, W)]    # one flowing side through deck edge, flare and waterline
    hull.surface([bend(t) for t in (0, 0.17, 0.34, 0.5, 0.67, 0.84, 1)]); hull.surface([W, B, M, C]); hull.strip([(0, y, z) for _, y, z in C], C, (0, -1, 0), view="under")
    hull.both([(0.12, -5.65, -24), (0.12, -5.5, -40), (0.12, -3.4, -46), (0.12, -2.6, -46), (0.12, -4.9, -24)], (1, 0, 0), "red"); hull.strip([(0.12, -5.65, -24), (0.12, -5.5, -40), (0.12, -3.4, -46)], [(-0.12, -5.65, -24), (-0.12, -5.5, -40), (-0.12, -3.4, -46)], (0, -1, 0), view="red", mirror=False)    # skeg
    for x in (-3.4, 3.4):                                                   # shafts, brackets, propellers, rudders
        hull.bar((x * 0.85, -3.7, -31), (x, -4.0, -53.2), 0.24, "metal", 8); hull.bar((x, -4.0, -53.2), (x, -4.0, -54.4), 0.5, "yellow", 10, 0.22); hull.bar((x, -4.0, -51.6), (x - 1.0, -1.9, -51.4), 0.13, "red"); hull.bar((x, -4.0, -51.6), (x + 1.0, -1.9, -51.4), 0.13, "red")
        for k in range(5): c_, s_ = math.cos(k * 2 * math.pi / 5), math.sin(k * 2 * math.pi / 5); q = [(x + c_ * r1 - s_ * w, -4.0 + s_ * r1 + c_ * w, -53.7 + dz) for r1, w, dz in ((0.35, -0.25, 0.15), (1.5, -0.6, 0.3), (2.0, 0, 0), (1.5, 0.6, -0.3), (0.35, 0.25, -0.15))]; hull.add(q, (0, 0, 1), "yellow"); hull.add(q, (0, 0, -1), "yellow")
        for g in (1, -1): hull.add([(x + g * 0.16, -1.1, -55.9), (x + g * 0.16, -1.0, -59.2), (x + g * 0.10, -4.7, -58.6), (x + g * 0.10, -4.7, -56.5)], (g, 0, 0), "red")
        hull.add([(x - 0.16, -1.1, -55.9), (x + 0.16, -1.1, -55.9), (x + 0.10, -4.7, -56.5), (x - 0.10, -4.7, -56.5)], (0, 0, 1), "red"); hull.add([(x - 0.16, -1.0, -59.2), (x + 0.16, -1.0, -59.2), (x + 0.10, -4.7, -58.6), (x - 0.10, -4.7, -58.6)], (0, 0, -1), "red")
    k0 = zs.index(-50.5); hull.strip(D[:k0 + 1], [(0, y, z) for _, y, z in D[:k0 + 1]], (0, 1, 0), view="T")
    L = lambda A, z, i: through(tuple((p[2], p[i]) for p in reversed(A)), z)
    for a, b in ((D, N), (N, W), (W, B), (B, M), (M, C)): hull.add([a[0], b[0], (-b[0][0],) + b[0][1:], (-a[0][0],) + a[0][1:]], (0, 0, 1), "hull" if a in (D, N) else "red")
    # stern: launchers' deck a step below the flight deck, inside the ship's sides
    hull.strip([(6.9, 3.9, z) for z in zf], [(0, 3.9, z) for z in zf], (0, 1, 0), view="T"); hull.strip([(6.9, 3.9, z) for z in zf], [(L(D, z, 0) - 0.12, L(D, z, 1), z) for z in zf], (-1, 0, 0), view="hull"); hull.both([(0, 3.9, -50.5), (6.9, 3.9, -50.5), (7.6, 6.3, -50.5), (0, 6.3, -50.5)], (0, 0, -1), "B")
    e = lambda A: (A[-1][0], A[-1][1], -63.8); hull.both([(0, C[-1][1], -63.8), e(C), e(M), e(B), e(W), e(N), (7.05, 3.9, -63.8), (0, 3.9, -63.8)], (0, 0, -1), "B")
    hull.both([(7.05, 3.9, -63.8), e(N), e(D), (6.9, 4.7, -63.8)], (0, 0, -1), "B")
    # bulwark round the whole foredeck
    kb = zs.index(32) + 1; bh = lambda z: 0.95 * min(1, max(0, (z - 32) / 14)); up = [(x * 1.02 + 0.03, y + bh(z), z) for x, y, z in D[:kb]]
    hull.strip(D[:kb], up, (1, 0, 0.2), view="R"); hull.strip([(max(0.02, x - 0.16), y, z) for x, y, z in D[:kb]], [(max(0.02, x - 0.10), y, z) for x, y, z in up], (-1, 0, 0), view="hull"); hull.strip([(max(0.02, x - 0.10), y, z) for x, y, z in up], up, (0, 1, 0), view="hull")
    for z, x, s_ in ((58, 0.8, 0.3), (55.5, 0, 0.5), (53, 1.3, 0.35), (50.5, 0, 0.55), (48.5, 2.2, 0.3), (45.5, 3.4, 0.3), (43.5, 1.4, 0.4)):
        for sg in ((1, -1) if x else (1,)): hull.cone(sg * x, z, L(D, z, 1), L(D, z, 1) + 0.75, s_, s_ * 0.7, "hull", 10); hull.box((sg * x, L(D, z, 1) + 0.1, z), (s_ * 1.5, 0.1, s_ * 1.5), "hull")

    # the flush sides: from the hull's edge to the deckhouse roof, with a notch each side for the boat
    R_ = 13.0; top_x = lambda z: through(((-30, 7.72), (0, 7.75), (12, 7.65), (22, 6.7)), z)
    def slab(z0, z1, n=6):
        zz = [z0 + (z1 - z0) * k / n for k in range(n + 1)]; top.strip([(L(D, z, 0), L(D, z, 1), z) for z in zz], [(top_x(z), R_, z) for z in zz], (1, 0.1, 0), view="R"); return zz
    SH, AE = 7.4, -26.5; NF, NA = 1.4, -8.6                                # how far the bridge moved aft; the hangar's face; the boat notch
    slab(29 - SH, NF); slab(NA, AE)
    for inn in (0, 0.12): top.both([(L(D, AE, 0) - inn, 6.3, AE), (top_x(AE) - inn, R_, AE), (top_x(AE) - inn, R_, AE - 0.5), (L(D, AE - 1.9, 0) - inn, 6.3, AE - 1.9)], ((-1 if inn else 1), 0.1, 0), "hull" if inn else "R")
    nx = 4.1; nb = 7.5; cx = lambda z, y: L(D, z, 0) + (top_x(z) - L(D, z, 0)) * (y - L(D, z, 1)) / (R_ - L(D, z, 1))
    top.both([(nx, nb, NF), (nx, R_, NF), (nx, R_, NA), (nx, nb, NA)], (1, 0, 0), "metal"); top.both([(nx, nb, NF), (cx(NF, nb), nb, NF), (cx(NA, nb), nb, NA), (nx, nb, NA)], (0, 1, 0), "deck")
    sill = [NF, 0, -3.6, -7.2, NA]; top.strip([(L(D, z, 0), L(D, z, 1), z) for z in sill], [(cx(z, nb), nb, z) for z in sill], (1, 0.1, 0), view="R")
    for z, o in ((NF, -1), (NA, 1)):
        top.both([(nx, nb, z), (cx(z, nb), nb, z), (top_x(z), R_, z), (nx, R_, z)], (0, 0, o), "hull")
        top.both([(cx(z, nb), nb, z), (cx(z, nb), nb, z + o * 1.5), (cx(z, nb + 1.7), nb + 1.7, z)], (1, 0.1, 0), "R"); top.both([(cx(z, nb) - 0.1, nb, z), (cx(z, nb) - 0.1, nb, z + o * 1.5), (cx(z, nb + 1.7) - 0.1, nb + 1.7, z)], (-1, 0, 0), "hull")
    # roof of the deckhouse
    top.strip([(top_x(z), R_, z) for z in (29 - SH, 17, 11, NF)], [(0, R_, z) for z in (29 - SH, 17, 11, NF)], (0, 1, 0), view="T"); top.both([(0, R_, NF), (nx, R_, NF), (nx, R_, NA), (0, R_, NA)], (0, 1, 0), "T"); top.strip([(top_x(z), R_, z) for z in (NA, -17, AE, AE - 0.5)], [(0, R_, z) for z in (NA, -17, AE, AE - 0.5)], (0, 1, 0), view="T")
    # faceted front: a low shelf before the bridge tower, then the tower itself
    top.off = (0, 0, -SH)
    fy = lambda z: L(D, z - SH, 1); f0 = [(0, fy(37.6), 37.6), (3.0, fy(36.8), 36.8), (L(D, 31.4 - SH, 0) - 0.15, fy(31.4), 31.4), (L(D, 29 - SH, 0), fy(29), 29)]; f1 = [(0, 11.4, 35.6), (2.5, 11.4, 34.9), (6.2, 11.7, 30.4), (top_x(29 - SH), R_, 29)]
    for i in range(3): top.both([f0[i], f0[i + 1], f1[i + 1], f1[i]], (f0[i + 1][1] * 0 + (0.2, 1, 1)[i], 0.3, (1, 0.7, 0.1)[i]), ("F", "F", "R")[i])
    t0 = [(0, 11.4, 33.4), (2.7, 11.4, 32.8), (6.1, 11.6, 28.6), (6.7, R_, 25)]; t1 = [(0, 15.4, 31.4), (3.3, 15.4, 30.9), (6.5, 15.4, 27.0), (6.7, 15.4, 25)]
    top.both([f1[0], f1[1], t0[1], t0[0]], (0, 1, 0), "deck"); top.both([f1[1], f1[2], t0[2], t0[1]], (0, 1, 0), "deck"); top.both([f1[2], f1[3], t0[2]], (0.3, 1, 0), "hull"); top.both([t0[2], (top_x(29 - SH), R_, 29), (6.7, R_, 25)], (0, 1, 0), "hull")
    for i in range(3): top.both([t0[i], t0[i + 1], t1[i + 1], t1[i]], ((0.2, 1, 1)[i], 0.2, (1, 0.7, 0.1)[i]), ("F", "F", "R")[i])
    top.both([(6.7, 15.4, 25), (6.7, R_, 25), (6.7, R_, 16.5), (6.7, 15.4, 16.5)], (1, 0, 0), "R"); top.both([(0, R_, 16.5), (6.7, R_, 16.5), (6.7, 15.4, 16.5), (0, 15.4, 16.5)], (0, 0, -1), "B")
    # wheelhouse: a dark band of windows leaning outwards under a wide roof
    w0 = [(0, 15.4, 31.4), (3.3, 15.4, 30.9), (6.5, 15.4, 27.0), (6.8, 15.4, 20.5), (0, 15.4, 20.5)]; w1 = [(0, 17.1, 32.1), (3.6, 17.1, 31.5), (7.1, 17.1, 27.3), (7.4, 17.1, 20.3), (0, 17.1, 20.3)]; o_ = ((0.1, 0, 1), (1, 0, 0.8), (1, 0, 0), (0, 0, -1))
    for i in range(4): top.both([w0[i], w0[i + 1], w1[i + 1], w1[i]], o_[i], ("glass", "glass", "glass", "B")[i])
    for i, n in ((0, 3), (1, 4), (2, 6)):                                   # posts between the panes
        for k in range(n + 1): t = k / n; a, b = [np.array(w[i]) * (1 - t) + np.array(w[i + 1]) * t for w in (w0, w1)]; nrm = np.array(o_[i], float) / np.linalg.norm(o_[i]) * 0.02; [top.bar((s * (a + nrm)[0], a[1], (a + nrm)[2]), (s * (b + nrm)[0], b[1], (b + nrm)[2]), 0.13, "door", 4) for s in (1, -1)]
    r0 = [(x * 1.03 + 0.05, z + (0.25 if z > 25 else -0.2)) for x, _, z in w1]; r0[0] = (0, 32.4); r0[-1] = (0, 20.1); top.block(r0, r0, 17.1, 17.6, "hull", roof="T"); top.both([(x, 17.1, z) for x, z in r0], (0, -1, 0), "hull")
    top.block([(0, 20.6), (6.7, 20.6), (6.7, 16.5), (0, 16.5)], [(0, 20.6), (6.5, 20.6), (6.5, 16.9), (0, 16.9)], 15.4, 17.3)
    for x in (-1, 1): top.box((x * 7.3, 14.9, 19.2), (0.9, 0.10, 2.4), "hull"); top.box((x * 8.15, 15.5, 19.2), (0.06, 0.6, 2.4), "hull"); top.box((x * 7.3, 15.5, 21.6), (0.9, 0.6, 0.06), "hull"); top.dome(x * 3.6, 23.0, 17.6, 0.45, "white", 1.15, 10, 0.4)
    top.box((0, 18.1, 26.5), (1.3, 0.5, 1.5), "hull"); top.box((0, 18.9, 29.6), (0.12, 1.3, 0.12), "metal"); top.box((0, 20.1, 29.6), (1.3, 0.10, 0.12), "white")

    top.off = (0, 0, 0)

    # mast: a raked pylon with braces, two platforms, and the radar on top
    top.block([(0, 9.4), (2.9, 9.0), (3.1, 3.2), (0, 3.0)], [(0, 8.6), (2.3, 8.3), (2.5, 3.9), (0, 3.7)], 13.0, 17.4, "hull", roof="deck"); mz = lambda y: 6.4 - (y - 17.4) * 0.13
    m0, m1 = [(0, 8.2), (1.15, 7.9), (1.25, 5.0), (0, 4.7)], [(0, 5.9), (0.75, 5.7), (0.8, 3.9), (0, 3.7)]; top.block(m0, m1, 17.4, 30.6, "hull")
    def stage(y, w, d, view="metal"):                                       # a platform with brackets below and a rail round it
        z = mz(y); top.box((0, y, z), (w, 0.12, d), view)
        for x in (-1, 1): top.bar((x * 0.7, y - 1.7, z), (x * (w - 0.3), y - 0.1, z), 0.11, "hull")
        for l in mirror([(0.05, y + 0.1, z + d - 0.05), (w - 0.05, y + 0.1, z + d - 0.05), (w - 0.05, y + 0.1, z - d + 0.05), (0.05, y + 0.1, z - d + 0.05)]): rails.fence(l, 1.05)
    mirror = lambda pts: [pts, [(-x, y, z) for x, y, z in pts]]
    stage(20.3, 2.2, 1.7); stage(25.6, 3.7, 1.7); stage(30.6, 2.3, 2.4)
    for x in (-1, 1):
        top.bar((x * 2.6, 13.0, 0.6), (x * 0.6, 26.0, 4.4), 0.24, "hull"); top.bar((x * 1.6, 17.4, 2.0), (x * 1.9, 20.2, 5.0), 0.12, "hull")
        top.cone(x * 2.8, mz(25.6), 25.7, 26.5, 0.55, 0.8, "hull", 12); top.dome(x * 2.8, mz(25.6), 26.4, 0.95, "white", 1.1, 14)
        for y, w in ((18.9, 4.4), (22.4, 5.4), (23.9, 4.2), (28.4, 3.2)):
            z = mz(y) + 0.7; top.bar((x * 0.6, y, z), (x * w, y + 0.7, z), 0.13, "hull"); top.bar((x * 0.6, y - 1.5, z), (x * w * 0.6, y + 0.35, z), 0.08, "hull"); top.bar((x * w * 0.97, y + 0.6, z), (x * w * 0.97, y + 1.8, z), 0.06, "metal", 4); top.bar((x * w * 0.6, y + 0.4, z), (x * w * 0.6, y + 1.3, z), 0.05, "metal", 4)
    top.cone(0, 5.2, 30.7, 31.5, 0.8, 0.6, "hull", 12); top.bar((0, 30.7, 3.3), (0, 40.0, 3.1), 0.20, "hull", r2=0.10); top.dome(0, 3.1, 39.6, 0.40, "white", 1.9, 10); top.bar((-1.3, 37.4, 3.15), (1.3, 37.4, 3.15), 0.07, "metal"); top.bar((-0.9, 34.6, 3.2), (0.9, 34.6, 3.2), 0.07, "metal")
    top.box((0, 28.0, mz(28) + 1.7), (0.9, 0.08, 0.9), "metal"); top.box((0, 28.5, mz(28) + 1.8), (0.9, 0.12, 0.15), "white")
    for x, z in ((-5.6, 10.6), (5.6, 10.6)): top.bar((x, 13.0, z), (x * 1.05, 24.0, z - 0.4), 0.07, "metal", 4, 0.03)
    top.bar((2.4, 17.6, 14.4), (2.4, 25.6, 14.2), 0.10, "white", 6, 0.05); top.bar((1.5, 21.6, 14.3), (3.3, 21.6, 14.3), 0.05, "metal", 4); top.bar((1.8, 23.4, 14.3), (3.0, 23.4, 14.3), 0.05, "metal", 4)

    # funnel: a broad box with a sloping front, dark round the top
    a0, a1, a2 = [(0, 0.4), (4.0, 0.4), (4.1, -14.4), (0, -14.4)], [(0, 0.1), (3.7, 0.1), (3.8, -14.2), (0, -14.2)], [(0, 0.1), (3.6, 0.1), (3.7, -14.2), (0, -14.2)]
    top.block(a0, a1, 13.0, 16.4, "R" and None, open_faces=(0,)); top.block(a1, a2, 16.4, 17.7, "dark", roof="dark"); top.both([(0, 13, 0.4), (4.0, 13, 0.4), (3.7, 16.4, 0.1), (0, 16.4, 0.1)], (0, 0.3, 1), "hull")
    top.cone(0, -5.4, 17.6, 18.5, 1.35, 1.25, "metal", 16); top.cone(0, -5.4, 18.5, 18.56, 1.1, 1.05, "black", 16)
    for x, z in ((-1.5, -10.2), (1.5, -10.2), (-1.5, -11.9), (1.5, -11.9)): top.bar((x, 17.6, z), (x, 18.9, z), 0.36, "metal", 10); top.bar((x, 18.8, z), (x, 19.7, z - 0.9), 0.36, "metal", 10); top.bar((x, 19.66, z - 0.86), (x, 19.7, z - 0.92), 0.30, "black", 10)
    top.dome(0, -1.4, 17.7, 0.95, "white", 1.15, 14, 0.7); top.dome(-2.6, -2.0, 17.7, 0.5, "white", 1.15, 10, 0.5)
    for x in (-1, 1):                                                       # boats in their notches, cranes, decoy launchers, lockers
        top.box((x * 6.0, 8.35, -3.6), (1.0, 0.10, 3.4), "metal")                 # cradle, davit, ladder and lockers in the notch
        for z in (-1.0, -6.2): top.bar((x * 6.0, 7.5, z), (x * 6.0, 8.35, z), 0.14, "metal"); top.bar((x * 6.9, 7.5, z), (x * 5.3, 8.35, z), 0.10, "metal")
        for z in (0.6, -7.8): top.bar((x * 4.5, 7.5, z), (x * 4.5, 12.2, z), 0.22, "metal"); top.bar((x * 4.5, 12.2, z), (x * 6.6, 13.6, z + (-1.4 if z > 0 else 1.4)), 0.18, "metal"); top.bar((x * 4.5, 10.4, z), (x * 5.7, 13.0, z + (-0.8 if z > 0 else 0.8)), 0.10, "metal")
        top.bar((x * 6.6, 13.6, -0.8), (x * 6.6, 13.6, -6.4), 0.11, "metal"); top.box((x * 4.5, 8.1, -5.4), (0.35, 0.6, 1.2), "hull"); top.box((x * 4.5, 8.0, -1.4), (0.35, 0.5, 0.8), "hull")
        for k in range(2): top.box((x * 5.6, 13.7, 8.6 - k * 1.7), (0.6, 0.6, 0.5), "hull", 0.3 * x)
        top.box((x * 6.0, 13.5, -16.4), (0.7, 0.5, 1.1), "hull"); top.box((x * 5.2, 13.55, -24.4), (0.5, 0.55, 0.9), "hull"); top.box((x * 3.9, 13.35, 11.4), (0.9, 0.35, 0.6), "hull")
    fittings(None, (), [(6.7, 13.0, z) for z in (5.4, 3.4, -10.2, -12.2, -19.2, -21.2)], top)
    # hangar in the after end of the deckhouse
    q = lambda x0, x1, y0, y1: [(x0, y0, AE), (x1, y0, AE), (x1, y1, AE), (x0, y1, AE)]
    top.both([(3.1, 6.3, AE), (L(D, AE, 0), 6.3, AE), (top_x(AE), R_, AE), (3.1, R_, AE)], (0, 0, -1), "B"); top.add(q(-3.1, 3.1, 11.5, R_), (0, 0, -1), "B"); I = 11.5
    for p, o in (([(-3.1, 6.3, AE), (-3.1, 6.3, (AE + 15)), (-3.1, I, (AE + 15)), (-3.1, I, AE)], (1, 0, 0)), ([(3.1, 6.3, AE), (3.1, 6.3, (AE + 15)), (3.1, I, (AE + 15)), (3.1, I, AE)], (-1, 0, 0)), ([(-3.1, I, AE), (3.1, I, AE), (3.1, I, (AE + 15)), (-3.1, I, (AE + 15))], (0, -1, 0)),
                 ([(-3.1, 6.3, (AE + 15)), (3.1, 6.3, (AE + 15)), (3.1, I, (AE + 15)), (-3.1, I, (AE + 15))], (0, 0, -1)), ([(-3.1, 6.34, AE), (3.1, 6.34, AE), (3.1, 6.34, (AE + 15)), (-3.1, 6.34, (AE + 15))], (0, 1, 0))): top.add(p, o, "dark" if o[1] < 1 else "deck")
    top.box((0, 13.45, -21.8), (1.9, 0.45, 1.9), "hull"); top.box((0, 13.2, -17.2), (1.2, 0.2, 1.2), "hull"); top.box((5.0, 13.7, -25.1), (1.0, 0.7, 0.9), "hull"); top.box((5.0, 13.9, -26.02), (0.8, 0.3, 0.03), "glass")
    for x in (-3.3, 3.3):
        for z in (-54.6, -59.6): hull.box((x, 4.02, z), (2.2, 0.12, 1.6), "deck")

    for l in mirror([(top_x(z) - 0.1, R_, z) for z in (11.5, 6, NF + 0.2)]) + mirror([(top_x(z) - 0.1, R_, z) for z in (NA - 0.2, -17, AE)]) + mirror([(0.1, R_, AE - 0.4), (7.5, R_, AE - 0.4)]) + mirror([(3.4, 17.6, 31.4 - SH), (6.9, 17.6, 27.2 - SH), (7.2, 17.6, 20.4 - SH), (0.1, 17.6, 20.4 - SH)]) + mirror([(cx(z, nb) - 0.1, nb, z) for z in (-0.4, -6.8)]) + mirror([(6.95, 4.7, -53), (6.9, 4.7, -63.6), (3.4, 3.9, -63.7)]) + mirror([(3.5, 17.7, 0), (3.6, 17.7, -14.1), (0.1, 17.7, -14.1)]): rails.fence(l, 1.05)
    # the flight deck's safety nets hang as panels along the edge
    for k in range(9):
        z = -28.9 - k * 2.38
        for x in (-1, 1): top.box((x * (L(D, z, 0) + 0.10), 6.05, z), (0.05, 0.50, 1.10), "hull")
    nets.fence([(-7.5, 6.3, -50.6), (7.5, 6.3, -50.6)], 1.0, (0, 0.25, -1))

    s = Skin(dict(HAZE), 9); s.plates(2.8, 1.5, -5); waterline(s, -0.45, 0.35)
    for z, y in ((7.5, 7.7), (-11.0, 6.9), (-24.0, 6.9)): s.door(z, y)
    for z, y, w, h in ((-14.5, 10.4, 1.6, 1.4), (10.5, 10.6, 1.4, 1.3), (-4.2, 14.2, 1.5, 1.5), (-9.6, 14.2, 1.5, 1.5)): s.louvre(z, y, w, h)
    for z in (18, 15, 4.5, -17.5, -21): s.port(z, 9.2, 0.22)
    s.rect(51.6, 6.4, 53.0, 7.6, (46, 48, 50), (90, 94, 98)); s.rect(-46.8, 2.6, -44.4, 4.6, None, (92, 97, 98), 3); s.rect(-20.0, 8.0, -17.6, 9.6, None, (92, 97, 98), 3); s.line([(-63.8, 2.6), (0, 3.2), (30, 4.1), (56, 5.0)], (110, 114, 116), 1)
    s.rect(-3.2, 0.7, 3.2, 3.6, (112, 118, 120), (80, 84, 86), 4, "B"); s.door(4.2, 6.5, "B"); s.door(-5.2, 6.5, "B")
    w = (204, 207, 206); d = lambda pts, width=6: s.line(pts, w, width, "T")
    d([(-49.8, -7.0), (-49.8, 7.0), (-28.8, 7.0), (-28.8, -7.0), (-49.8, -7.0)]); d([(-49.8, 0), (-28.8, 0)]); a = px("T", -43.0, 4.0); b = px("T", -35.0, -4.0); s.d.ellipse((*a, *b), outline=w, width=6); d([(-39.0, -7), (-39.0, 7)], 4)
    a = px("T", 31.2, 4.6); b = px("T", 40.4, -4.6); s.d.ellipse((*a, *b), outline=(150, 60, 50), width=3)
    for z in (-54.6, -59.6): s.rect(z - 2.1, -6.4, z + 2.1, 6.4, None, (176, 140, 44), 3, "T")
    fittings(s, ((12.6, 8.6), (-13.0, 7.9)), (), top); s.wear(150, 9, 1.5, 0.8); s.shade([hull.group((255,) * 3), top.group((255,) * 3)])

    num = Mesh()
    for sg in (1, -1):
        def on(z, y): lo_, hi_ = (L(W, z, 1), L(N, z, 1)), (L(W, z, 0), L(N, z, 0)); t = (y - lo_[0]) / (lo_[1] - lo_[0]); return (sg * (hi_[0] + t * (hi_[1] - hi_[0]) + 0.06), y, z)
        z0, z1 = 46.0, 50.8; cols = [z0 + (z1 - z0) * k / 5 for k in range(6)]; u = lambda z: (z - z0) / (z1 - z0) if sg > 0 else 1 - (z - z0) / (z1 - z0)
        for a, b in zip(cols, cols[1:]): num.add([on(a, 2.2), on(b, 2.2), on(b, 4.3), on(a, 4.3)], (sg, -0.3, 0.3), "hull", uvs=[(u(a), 0), (u(b), 0), (u(b), 1), (u(a), 1)])
    num.add([(6.4, 1.7, -63.86), (3.8, 1.7, -63.86), (3.8, 3.0, -63.86), (6.4, 3.0, -63.86)], (0, 0, -1), "hull", uvs=[(1, 0), (0, 0), (0, 1), (1, 1)])
    door = Mesh(); door.add([(-3.1, -5.2, 0), (3.1, -5.2, 0), (3.1, 0, 0), (-3.1, 0, 0)], (0, 0, -1), "door"); door.add([(-3.1, -5.2, 0.12), (3.1, -5.2, 0.12), (3.1, 0, 0.12), (-3.1, 0, 0.12)], (0, 0, 1), "door")
    module = Mesh(); [hellfire(module, x, 3.9, -57.1) for x in (-3.3, 3.3)]
    mk70 = Mesh(); containers(mk70, (-54.6, -60.0), 3.9); gear = Mesh(); sonar_gear(gear, 3.9, -61.2)
    ho = [(0, 63.8), (5.9, 45), (8.1, 24), (8.1, -40), (7.2, -63.7), (0, -63.7)]
    ch = Mesh(); ch.block([(x * 0.7, z) for x, z in ho], ho, -6.3, 6.3, "hull"); ch.both([(x * 0.7, -6.3, z) for x, z in ho], (0, -1, 0), "hull")
    so = [(0, 26.6), (6.8, 21.6), (7.8, 9), (7.8, -26.5), (0, -26.5)]; cs = Mesh(); cs.block(so, so, 6.3, 13.0, "hull"); cs.both([(x, 6.3, z) for x, z in so], (0, -1, 0), "hull")
    return dict(sonar_fish=sonar_fish(), hull=hull, superstructure=top, railings=rails, nets=nets, hullnumber=num, hangar_door=door, module_hellfire=module, module_mk70=mk70, module_sonar=gear, collider_hull=ch, collider_ss=cs), s.img
