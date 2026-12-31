"""Aircraft standing on a deck, light enough to be part of the ship: an F-35B and an MV-22B with its wing and rotors folded.
Local axes: x to the right wing, y up from the wheels, z to the nose, metres."""
import math
import numpy as np
from shipkit import Mesh


def body(m, rows, view):
    """a smooth fuselage through (z, half width, height of the widest point, top, bottom), flattened a little above and below"""
    L = [[], [], [], [], [], [], []]
    for z, w, c, t, b in rows:
        for l, (fx, y) in zip(L, ((0, t), (0.45, c + (t - c) * 0.90), (0.84, c + (t - c) * 0.52), (1, c), (0.88, c + (b - c) * 0.6), (0.55, c + (b - c) * 0.95), (0, b))): l.append((w * fx, y, z))
    m.surface(L, view=view)


def slab(m, pts, t, view, up=(0, 1, 0)):
    """a thin wing from its corners, both faces and both sides of the aircraft; seen from the edge it has thickness"""
    u = np.array(up, float) * t / 2; a = [tuple(np.array(p) + u) for p in pts]; b = [tuple(np.array(p) - u) for p in pts]; m.both(a, up, view); m.both(b, tuple(-np.array(up, float)), view); c = np.mean(pts, 0)
    for i in range(len(pts)): j = (i + 1) % len(pts); m.both([b[i], b[j], a[j], a[i]], tuple((np.array(pts[i]) + pts[j]) / 2 - c), view)


def wheel(m, x, z, r, top):
    for s in ((1, -1) if x else (1,)): m.bar((s * x - 0.13, r, z), (s * x + 0.13, r, z), r, "black", 10); m.bar((s * x, r, z), (s * x * 0.85, top, z), 0.09, "white", 6)


def f35b():
    m = Mesh(); g = "metal"
    body(m, [(7.8, 0.02, 1.75, 1.77, 1.73), (7.2, 0.42, 1.8, 2.05, 1.5), (6.0, 0.85, 1.9, 2.45, 1.25), (4.6, 1.15, 2.0, 2.75, 1.15), (3.4, 1.65, 2.05, 2.95, 1.1), (1.5, 1.85, 2.05, 3.05, 1.1), (-1.5, 1.8, 2.05, 2.95, 1.1), (-4.2, 1.35, 2.05, 2.7, 1.25), (-5.9, 0.85, 2.05, 2.6, 1.5), (-6.9, 0.62, 2.05, 2.55, 1.6)], g)
    m.cone(0, 0, 0, 0.001, 0.01, 0.01, g, 3); m.bar((0, 2.05, -6.8), (0, 2.02, -7.7), 0.60, "black", 14, 0.48)
    body(m, [(6.1, 0.04, 2.45, 2.47, 2.4), (5.5, 0.40, 2.62, 2.95, 2.4), (4.6, 0.52, 2.72, 3.22, 2.4), (3.7, 0.48, 2.8, 3.2, 2.5), (3.1, 0.28, 2.9, 3.08, 2.6)], "glass")
    m.both([(1.0, 1.4, 4.35), (1.74, 1.5, 3.62), (1.74, 2.3, 3.55), (1.0, 2.42, 4.25)], (0.5, 0, 1), "black")                                     # intakes
    slab(m, [(1.5, 2.15, 2.4), (5.35, 2.10, -1.7), (5.35, 2.10, -2.9), (1.5, 2.15, -3.6)], 0.16, g); slab(m, [(1.0, 2.05, -4.3), (3.25, 2.0, -6.1), (3.25, 2.0, -7.0), (1.0, 2.05, -7.4)], 0.12, g)
    slab(m, [(1.10, 2.5, -2.9), (1.95, 4.35, -5.1), (1.95, 4.35, -6.2), (1.10, 2.5, -5.7)], 0.10, g, (0.91, 0.42, 0))
    m.add([(-0.62, 3.09, 3.0), (0.62, 3.09, 3.0), (0.62, 3.10, 1.3), (-0.62, 3.10, 1.3)], (0, 1, 0), "dark"); slab(m, [(2.2, 2.26, -1.2), (3.4, 2.24, -1.6), (3.4, 2.24, -1.9), (2.2, 2.26, -1.5)], 0.02, "dark")
    wheel(m, 0, 5.0, 0.32, 1.4); wheel(m, 1.75, -1.0, 0.42, 1.6); m.box((0.5, 1.0, 5.0), (0.02, 0.32, 0.6), g); m.box((-0.5, 1.0, 5.0), (0.02, 0.32, 0.6), g)
    return m


def mv22():
    m = Mesh(); g = "hull"
    body(m, [(8.7, 0.05, 1.6, 1.65, 1.5), (8.2, 0.60, 1.7, 2.15, 1.0), (7.2, 1.0, 1.75, 2.85, 0.65), (6.0, 1.2, 1.8, 3.1, 0.5), (2.0, 1.25, 1.8, 3.15, 0.5), (-2.5, 1.25, 1.8, 3.15, 0.55), (-5.0, 1.05, 2.1, 3.1, 1.2), (-7.4, 0.55, 2.5, 3.0, 2.0), (-8.6, 0.2, 2.7, 2.95, 2.4)], g)
    body(m, [(8.0, 0.55, 2.0, 2.2, 1.85), (7.2, 0.95, 2.2, 2.82, 1.9), (6.2, 1.12, 2.35, 3.06, 2.0)], "glass")
    for z in (3.4, 0.4): m.both([(1.27, 1.7, z), (1.27, 1.7, z + 0.6), (1.18, 2.3, z + 0.6), (1.18, 2.3, z)], (1, 0.1, 0), "dark")
    m.both([(0.8, 0.75, -0.6), (1.75, 0.85, -0.6), (1.75, 1.45, -0.6), (0.9, 1.8, -0.6)], (0, 0, 1), g); m.both([(1.75, 0.85, -0.6), (1.6, 0.85, -4.4), (1.6, 1.4, -4.4), (1.75, 1.45, -0.6)], (1, 0, 0), g); m.both([(0.9, 1.8, -0.6), (1.75, 1.45, -0.6), (1.6, 1.4, -4.4), (0.9, 1.7, -4.4)], (0.3, 1, 0), g)       # sponsons
    slab(m, [(0, 2.95, -6.6), (2.7, 3.0, -6.8), (2.7, 3.0, -8.3), (0, 2.95, -8.5)], 0.2, g); slab(m, [(2.75, 1.9, -6.7), (2.75, 4.6, -7.4), (2.75, 4.6, -8.5), (2.75, 1.9, -8.5)], 0.14, g, (1, 0, 0))
    # the wing turned to lie along the back, nacelles level with it, the blades folded alongside
    lo = [(1.15, 6.2), (1.15, -6.2)]; m.both([(0, 3.95, 6.2), (1.15, 3.9, 6.2), (1.15, 3.9, -6.2), (0, 3.95, -6.2)], (0, 1, 0), g); m.both([(0, 3.4, 6.2), (1.15, 3.55, 6.2), (1.15, 3.55, -6.2), (0, 3.4, -6.2)], (0, -1, 0), g); m.both([(1.15, 3.55, 6.2), (1.15, 3.9, 6.2), (1.15, 3.9, -6.2), (1.15, 3.55, -6.2)], (1, 0, 0), g); m.cone(0, 0, 3.0, 3.5, 1.05, 1.05, "dark", 14)
    for s in (1, -1):
        z = s * 6.7; m.bar((-2.3, 3.65, z), (1.3, 3.75, z), 0.62, g, 12, 0.72); m.bar((1.3, 3.75, z), (2.5, 3.75, z), 0.72, g, 12, 0.12); m.bar((-2.9, 3.6, z), (-2.3, 3.65, z), 0.45, "black", 12, 0.6)
        for k, y in ((0, 4.0), (1, 3.55), (2, 3.15)):
            q = [(1.75 + 0.28 * k, y, z - s * 0.2), (2.25 + 0.28 * k, y + 0.12, z - s * 0.2), (2.05 + 0.24 * k, y + 0.1, z - s * 5.7), (1.75 + 0.24 * k, y, z - s * 5.7)]; m.add(q, (-0.2, 1, 0), "dark"); m.add([(x, v - 0.06, w) for x, v, w in q], (0.2, -1, 0), "dark")
    wheel(m, 0, 6.3, 0.32, 0.9); wheel(m, 1.4, -1.8, 0.42, 1.0); m.bar((0, 2.0, 8.4), (0.0, 2.05, 9.6), 0.07, g, 6)
    return m


def place(ship, plane, x, y, z, yaw):
    """add a plane to the ship's mesh, nose turned yaw degrees to starboard"""
    c, s, n = math.cos(math.radians(yaw)), math.sin(math.radians(yaw)), len(ship.v); t = lambda p: (p[0] * c + p[2] * s, p[1], -p[0] * s + p[2] * c)
    ship.v += [tuple(a + b for a, b in zip(t(p), (x, y, z))) for p in plane.v]; ship.vn += [t(p) for p in plane.vn]; ship.vt += plane.vt; ship.f += [[i + n for i in f] for f in plane.f]


def test():
    """both side by side on a patch of deck, for a look at them"""
    import shipkit as S, designs; m = Mesh(); place(m, f35b(), -8, 0, 0, 0); place(m, mv22(), 4, 0, 0, 0); m.add([(-15, 0, -12), (10, 0, -12), (10, 0, 12), (-15, 0, 12)], (0, 1, 0), "deck"); s = S.Skin(dict(designs.HAZE)); return dict(hull=m), s.img
