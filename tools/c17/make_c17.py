"""Procedural C-17A Globemaster III for Sea Power (numpy + Pillow; run with `python make_c17.py`; paint.py paints, render.py draws).

Writes into ../../mod:
  assets/models/aircraft/usaf_c-17a/usaf_c-17a.obj        (model, all objects)
  assets/models/aircraft/usaf_c-17a/c17a_mat.ini           (material)
  assets/models/aircraft/usaf_c-17a/textures/*.png         (four liveries, spec, flat normal)
  ui/profiles/usaf_c-17a.png                               (side-view profile picture)
and prints the submodel pivots/rotations and projected areas used in aircraft/usaf_c-17a.ini.

Conventions (inferred from the A400M workshop OBJ fr_a400m_tankers.ini / A400M.obj and the A-4G OBJ):
  * OBJ axes are used as-is by the game: +Z = nose (forward), +Y = up, +X = right wing,
    so left-side parts sit at -X (the A400M's *_g parts and their ini Position x are negative).
  * Scale: 1 OBJ unit = 70 m (A400M: 42.4 m span -> 0.604 u, 45.1 m length -> 0.645 u).
  * Origin: fuselage centreline at the wing MAC quarter-chord; ground is below the origin.
  * Faces are counter-clockwise seen from outside, vn point outward (same as the A400M file).
  * Animated parts are separate objects modelled around their own pivot (local coordinates);
    the unit ini places them with Position (OBJ units) and Rotation (Unity Euler degrees, Z->X->Y).
    Control surfaces: hinge along local +X (pointing to the aircraft's right), chord along local -Z.
    Rudder: hinge along local -Z (pointing up after the ini X rotation), chord along local -Y.
"""
import math
import os
import struct
import sys
import zlib

import numpy as np

import paint
import render

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
MOD = os.path.join(ROOT, "mod")
MODEL_REL = "assets/models/aircraft/usaf_c-17a/"
MODEL_DIR = os.path.join(MOD, *MODEL_REL.strip("/").split("/"))
TEX_DIR = os.path.join(MODEL_DIR, "textures")
PROFILE_DIR = os.path.join(MOD, "ui", "profiles")

M_PER_UNIT = 70.0
S = 1.0 / M_PER_UNIT

# Target real dimensions (m)
LENGTH, SPAN, HEIGHT = 53.0, 51.75, 16.8
S_ORIGIN = 26.5          # fuselage station (m from nose) of the origin
MAIN_GEAR_S = 23.4       # station of the main gear pivot (m from nose)
GROUND_Y = -4.6          # ground plane below fuselage centreline (m), gear down

# ----------------------------------------------------------------------------------------------
# small vector helpers
# ----------------------------------------------------------------------------------------------

def add(a, b): return (a[0] + b[0], a[1] + b[1], a[2] + b[2])
def sub(a, b): return (a[0] - b[0], a[1] - b[1], a[2] - b[2])
def mul(a, k): return (a[0] * k, a[1] * k, a[2] * k)
def dot(a, b): return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]
def cross(a, b): return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])
def length(a): return math.sqrt(dot(a, a))
def norm(a):
    l = length(a)
    return (a[0] / l, a[1] / l, a[2] / l) if l > 1e-12 else (0.0, 1.0, 0.0)
def lerp(a, b, t): return a + (b - a) * t
def smooth(t):
    t = max(0.0, min(1.0, t))
    return t * t * (3 - 2 * t)

def zpos(s):
    """fuselage station (m from nose, aft positive) -> world z (forward positive)"""
    return S_ORIGIN - s

# Unity rotations (degrees).  Matrices act on column vectors; Euler order Z, then X, then Y.
def rot_x(p, a):
    a = math.radians(a); c, s_ = math.cos(a), math.sin(a)
    return (p[0], p[1] * c - p[2] * s_, p[1] * s_ + p[2] * c)
def rot_y(p, a):
    a = math.radians(a); c, s_ = math.cos(a), math.sin(a)
    return (p[0] * c + p[2] * s_, p[1], -p[0] * s_ + p[2] * c)
def rot_z(p, a):
    a = math.radians(a); c, s_ = math.cos(a), math.sin(a)
    return (p[0] * c - p[1] * s_, p[0] * s_ + p[1] * c, p[2])
def euler_apply(p, e):
    return rot_y(rot_x(rot_z(p, e[2]), e[0]), e[1])
def euler_inverse(p, e):
    return rot_z(rot_x(rot_y(p, -e[1]), -e[0]), -e[2])

# ----------------------------------------------------------------------------------------------
# mesh containers
# ----------------------------------------------------------------------------------------------

class Part:
    def __init__(self, name):
        self.name = name
        self.v = []      # world positions (m)
        self.vt = []
        self.vn = []
        self.f = []      # list of index tuples (into this part's arrays, v/vt/vn share the index)

    def extend(self, other):
        base = len(self.v)
        self.v += other.v; self.vt += other.vt; self.vn += other.vn
        self.f += [tuple(i + base for i in face) for face in other.f]


def patch_from_faces(verts, uvs, faces, interior=None, outward=None, smooth_normals=True):
    """Build a Part-like patch: orient faces outward, compute smooth normals keyed by position.

    interior(face_centre) -> a point inside the solid, used to orient each face (optional).
    """
    p = Part("patch")
    p.v = list(verts); p.vt = list(uvs)
    oriented = []
    for face in faces:
        if len(set(face)) < 3:
            continue
        a, b, c = verts[face[0]], verts[face[1]], verts[face[2]]
        n = cross(sub(b, a), sub(c, a))
        if length(n) < 1e-12 and len(face) == 4:
            a, b, c = verts[face[0]], verts[face[2]], verts[face[3]]
            n = cross(sub(b, a), sub(c, a))
        if length(n) < 1e-12:
            continue
        ctr = mul((sum(verts[i][0] for i in face), sum(verts[i][1] for i in face),
                   sum(verts[i][2] for i in face)), 1.0 / len(face))
        if interior is not None:
            if dot(n, sub(ctr, interior(ctr))) < 0:
                face = tuple(reversed(face))
        elif outward is not None:
            if dot(n, outward) < 0:
                face = tuple(reversed(face))
        oriented.append(tuple(face))
    # normals
    acc = {}
    def key(pt): return (round(pt[0], 4), round(pt[1], 4), round(pt[2], 4))
    fnorm = []
    for face in oriented:
        n = (0.0, 0.0, 0.0)
        for k in range(1, len(face) - 1):
            n = add(n, cross(sub(verts[face[k]], verts[face[0]]), sub(verts[face[k + 1]], verts[face[0]])))
        fnorm.append(n)
        for i in face:
            kk = key(verts[i]) if smooth_normals else i
            acc[kk] = add(acc.get(kk, (0.0, 0.0, 0.0)), n)
    p.vn = []
    for i, pt in enumerate(verts):
        kk = key(pt) if smooth_normals else i
        p.vn.append(norm(acc.get(kk, (0.0, 1.0, 0.0))))
    if not smooth_normals:
        # flat: duplicate vertices per face
        q = Part("patch")
        for face, n in zip(oriented, fnorm):
            base = len(q.v)
            for i in face:
                q.v.append(verts[i]); q.vt.append(uvs[i]); q.vn.append(norm(n))
            q.f.append(tuple(range(base, base + len(face))))
        return q
    p.f = oriented
    return p


def loft(rings, zone, closed=True, centres=None, cap_start=False, cap_end=False, cap_zone=None,
         interior=None):
    """Loft through rings (each a list of points). Returns a Part (smooth sides, flat caps)."""
    nr = len(rings); nm = len(rings[0])
    verts, uvs, faces = [], [], []
    cols = nm + 1 if closed else nm
    for i, ring in enumerate(rings):
        for j in range(cols):
            verts.append(ring[j % nm])
            uvs.append(paint.zone(zone, i / max(1, nr - 1), j / max(1, cols - 1)))
    for i in range(nr - 1):
        for j in range(cols - 1):
            a = i * cols + j; b = a + 1; c = a + cols + 1; d = a + cols
            faces.append((a, b, c, d))
    if centres is None:
        centres = [mul(tuple(map(sum, zip(*r))), 1.0 / nm) for r in rings]
    if interior is None:
        # inside point = centre of nearest ring (by index along the loft) - good for convex sections
        ring_c = centres
        def interior(ctr, _rc=ring_c, _rings=rings):
            best = min(range(len(_rc)), key=lambda k: length(sub(_rc[k], ctr)))
            return _rc[best]
    part = patch_from_faces(verts, uvs, faces, interior=interior)
    cz = cap_zone or zone
    for flag, idx, sign in ((cap_start, 0, -1), (cap_end, nr - 1, 1)):
        if not flag:
            continue
        ring = rings[idx]
        c = centres[idx]
        other = centres[1] if idx == 0 else centres[-2]
        outward = sub(c, other)
        cv = [c] + list(ring)
        cuv = [paint.zone(cz, 0.5, 0.5)] + [paint.zone(cz, 0.5 + 0.5 * math.cos(2 * math.pi * j / nm),
                                                       0.5 + 0.5 * math.sin(2 * math.pi * j / nm)) for j in range(nm)]
        cf = [(0, 1 + j, 1 + (j + 1) % nm) for j in range(nm)]
        part.extend(patch_from_faces(cv, cuv, cf, outward=outward, smooth_normals=False))
    return part

def skin(part, place):
    """Lay the painted skin on a part: place(position, outward side of the face as a normal) -> (which sheet, (u, v)); vertices on a seam are doubled."""
    q = Part(part.name)
    known = {}
    for face in part.f:
        a, b, c = (part.v[i] for i in face[:3])
        n = cross(sub(b, a), sub(c, a))
        if len(face) == 4: n = add(n, cross(sub(c, a), sub(part.v[face[3]], a)))
        out = []
        for i in face:
            sheet, uv = place(part.v[i], n)
            if (i, sheet) not in known:
                known[i, sheet] = len(q.v)
                q.v.append(part.v[i]); q.vn.append(part.vn[i]); q.vt.append(uv)
            out.append(known[i, sheet])
        q.f.append(tuple(out))
    return q


def wing_skin(p, n): return n[1] >= 0, paint.uv(*paint.wing(n[1] >= 0, p[0], S_ORIGIN - p[2]))
def fin_skin(p, n): return n[0] >= 0, paint.uv(*paint.fin(1 if n[0] >= 0 else -1, S_ORIGIN - p[2], p[1]))
def stab_skin(p, n): return 0, paint.uv(*paint.stab(p[0], S_ORIGIN - p[2]))

# ----------------------------------------------------------------------------------------------
# fuselage
# ----------------------------------------------------------------------------------------------

# outlines read off a side view of the real aircraft: station (m from the nose) and height, or half width
TOP = ((0, -0.30), (0.12, 0.10), (0.45, 0.58), (1.35, 1.36), (2.6, 2.30), (3.9, 2.82), (5.2, 3.10), (6.5, 3.27), (8.0, 3.34), (10.0, 3.35), (43.0, 3.35), (45.0, 3.24), (46.6, 2.92), (48.2, 2.15))
BELLY = ((0, -0.50), (0.12, -0.90), (0.45, -1.34), (1.35, -1.98), (2.6, -2.62), (5.2, -3.12), (7.75, -3.38), (9.5, -3.45), (30.0, -3.45), (31.5, -3.28), (34.0, -2.35), (37.2, -0.95), (40.0, -0.15),
         (43.0, 0.50), (46.0, 1.25), (48.2, 1.90))
HALF = ((0, 0.10), (0.12, 0.55), (0.45, 1.08), (1.35, 1.92), (2.6, 2.62), (3.9, 3.02), (5.2, 3.25), (7.0, 3.40), (8.5, 3.43), (31.0, 3.43), (35.0, 3.00), (38.0, 2.35), (42.0, 1.40), (46.0, 0.62), (48.2, 0.13))
TAIL_END = 48.2


def through(pts, s):
    """a smooth line through the points that never overshoots them (monotone cubic)"""
    n = len(pts); s = max(pts[0][0], min(pts[-1][0], s))
    k = max(i for i in range(n - 1) if pts[i][0] <= s)
    d = [(pts[i + 1][1] - pts[i][1]) / (pts[i + 1][0] - pts[i][0]) for i in range(n - 1)]
    def slope(i):
        if i == 0: return d[0]
        if i == n - 1: return d[-1]
        return 0.0 if d[i - 1] * d[i] <= 0 else 2 * d[i - 1] * d[i] / (d[i - 1] + d[i])
    h = pts[k + 1][0] - pts[k][0]; t = (s - pts[k][0]) / h
    return (2 * t**3 - 3 * t**2 + 1) * pts[k][1] + (t**3 - 2 * t**2 + t) * h * slope(k) + (3 * t**2 - 2 * t**3) * pts[k + 1][1] + (t**3 - t**2) * h * slope(k + 1)


def fus_profile(s):
    """half width W, top T, bottom B (y), exponent of upper half and of lower half"""
    W, T, B = through(HALF, s), through(TOP, s), through(BELLY, s)
    yc = 0.5 * (T + B)
    k_fair = smooth((s - 12.5) / 5.0) * (1 - smooth((s - 21.0) / 9.0))       # the low hump over the wing
    return W, T + 0.55 * k_fair, B, 2.05 + 0.9 * k_fair, lerp(2.05, 2.5, smooth((s - 31.0) / 15.0)), yc


def fus_point(s, phi):
    """phi = 0 at top, +90 deg right side (+x), 180 bottom."""
    W, T, B, n_up, n_lo, yc = fus_profile(s)
    sp, cp = math.sin(phi), math.cos(phi)
    n = n_up if cp >= 0 else n_lo
    x = W * math.copysign(abs(sp) ** (2.0 / n), sp)
    if cp >= 0:
        y = yc + (T - yc) * abs(cp) ** (2.0 / n)
    else:
        y = yc - (yc - B) * abs(cp) ** (2.0 / n)
    return (x, y, zpos(s))


def fus_centre(s):
    return (0.0, fus_profile(s)[5], zpos(s))


def make_fuselage(nhalf=26):
    """Two halves, right and left, so each side has its own sheet of the painted skin."""
    stations = [0.0, 0.03, 0.07, 0.12, 0.2, 0.3, 0.45, 0.7, 1.0, 1.35, 1.75, 2.2, 2.7, 3.2, 3.8, 4.5, 5.3, 6.2, 7.2, 8.4, 9.6, 11.5, 13.5,
                14.7, 16.0, 17.5, 19.5, 22.0, 24.5, 27.0, 29.5, 31.0, 32.5, 34.0, 35.5, 37.0, 38.5, 40.0, 41.5, 43.0, 44.3, 45.5, 46.5, 47.2, 47.7, TAIL_END]
    out = Part("fuselage")
    for side in (1, -1):
        phis = [side * math.pi * j / nhalf for j in range(nhalf + 1)]
        rings = [[fus_point(s, a) for a in phis] for s in stations]
        half = loft(rings, "grey", closed=False, centres=[fus_centre(s) for s in stations])
        k = 0
        for s, ring in zip(stations, rings):
            # metres round the skin from the widest line, down
            way = [0.0]
            for a, b in zip(ring, ring[1:]): way.append(way[-1] + length(sub(b, a)))
            for j in range(nhalf + 1):
                half.vt[k] = paint.uv(*paint.fus(side, s, way[j] - way[nhalf // 2]))
                if j in (0, nhalf): half.vn[k] = norm((0.0, half.vn[k][1], half.vn[k][2]))   # the halves meet without a crease
                k += 1
        out.extend(half)
    ring = [fus_point(TAIL_END, 2 * math.pi * j / 24) for j in range(24)]
    c = fus_centre(TAIL_END)
    out.extend(patch_from_faces([c] + ring, [paint.zone("dark", 0.5, 0.5)] * 25, [(0, 1 + j, 1 + (j + 1) % 24) for j in range(24)], outward=(0, 0, -1), smooth_normals=False))
    return out


def fus_normal(s, phi):
    e = 1e-3
    p = fus_point(s, phi)
    ds = sub(fus_point(s + e, phi), fus_point(s - e, phi))
    dp = sub(fus_point(s, phi + e), fus_point(s, phi - e))
    n = norm(cross(dp, ds))
    if dot(n, sub(p, fus_centre(s))) < 0:
        n = mul(n, -1)
    return n


def surface_decal(s0, s1, phi0, phi1, zone, offset, ns=3, nphi=4):
    verts, uvs, faces = [], [], []
    for i in range(ns + 1):
        s = lerp(s0, s1, i / ns)
        for j in range(nphi + 1):
            ph = lerp(phi0, phi1, j / nphi)
            p = fus_point(s, ph)
            verts.append(add(p, mul(fus_normal(s, ph), offset)))
            uvs.append(paint.zone(zone, i / ns, j / nphi))
    for i in range(ns):
        for j in range(nphi):
            a = i * (nphi + 1) + j
            faces.append((a, a + 1, a + nphi + 2, a + nphi + 1))
    # outward = away from the fuselage centreline at that station
    return patch_from_faces(verts, uvs, faces,
                            interior=lambda c: (0.0, fus_centre(S_ORIGIN - c[2])[1], c[2]))


# right side; each pane: lower fore, lower aft, upper fore, upper aft corner as (station, degrees off the top); the left is its mirror image
PANES = (((1.38, 1.5), (1.55, 30.0), (2.28, 1.5), (2.44, 27.0)),            # windscreen
         ((1.60, 32.0), (2.08, 52.5), (2.48, 29.0), (2.78, 41.5)),          # quarter pane
         ((2.18, 53.8), (2.86, 60.0), (2.88, 42.8), (3.32, 47.0)),          # side panes
         ((2.97, 60.6), (3.78, 63.0), (3.43, 47.6), (3.98, 50.0)),
         ((2.72, 24.0), (3.10, 26.0), (2.90, 14.0), (3.28, 15.5)),          # eyebrow
         ((1.48, 79.0), (2.08, 83.0), (1.48, 60.0), (2.08, 67.5)))          # low window


def pane(corners, sgn, zone, offset, grow=0.0, n=5):
    (a, b, c, d) = corners; verts, uvs, faces = [], [], []
    for i in range(n + 1):
        for j in range(n + 1):
            u, v = lerp(-grow, 1 + grow, i / n), lerp(-grow, 1 + grow, j / n)
            s, ph = (lerp(lerp(a[k], b[k], u), lerp(c[k], d[k], u), v) for k in (0, 1))
            ph = sgn * math.radians(max(0.6, ph)); p = fus_point(s, ph)
            verts.append(add(p, mul(fus_normal(s, ph), offset))); uvs.append(paint.zone(zone, i / n, j / n))
    for i in range(n):
        for j in range(n):
            k = i * (n + 1) + j; faces.append((k, k + 1, k + n + 2, k + n + 1))
    return patch_from_faces(verts, uvs, faces, interior=lambda q: (0.0, fus_centre(S_ORIGIN - q[2])[1], q[2]))


def window_panes(zone, offset, frames=False):
    part = Part("w")
    for corners in PANES:
        for sgn in (1, -1):
            if frames: part.extend(pane(corners, sgn, "dark", offset * 0.5, 0.06))
            part.extend(pane(corners, sgn, zone, offset))
    return part

# ----------------------------------------------------------------------------------------------
# airfoil surfaces
# ----------------------------------------------------------------------------------------------

def naca_t(c, t):
    c = max(0.0, min(1.0, c))
    return 5 * t * (0.2969 * math.sqrt(c) - 0.1260 * c - 0.3516 * c ** 2 + 0.2843 * c ** 3 - 0.1036 * c ** 4)


def airfoil_ring(c0, c1, t, camber=0.0, n=10):
    """Closed section between chord fractions c0..c1 (0 = LE): list of (chordwise c, normal offset).
    Returns list of (c, y) going along the upper surface LE->TE then lower TE->LE."""
    cs = [c0 + (c1 - c0) * (1 - math.cos(math.pi * k / n)) / 2 for k in range(n + 1)]
    if c0 > 0:  # truncated front (control surface): linear spacing is fine
        cs = [c0 + (c1 - c0) * (k / n) ** 1.2 for k in range(n + 1)]
    up = [(c, camber * 4 * c * (1 - c) + naca_t(c, t)) for c in cs]
    lo = [(c, camber * 4 * c * (1 - c) - naca_t(c, t)) for c in reversed(cs)]
    full_te = c1 >= 0.999        # sharp trailing edge: upper and lower meet in one point
    sharp_le = c0 <= 1e-6        # leading edge: upper and lower meet in one point
    lo = lo[1:] if full_te else lo
    lo = lo[:-1] if sharp_le else lo
    return up + lo


class Planform:
    """A lifting surface; station(x) gives leading edge point, chord, thickness ratio.
    x is the spanwise coordinate along `span_dir` (unit), chord direction is -Z (aft),
    thickness direction is `thick_dir`."""
    def __init__(self, station_fn, span_dir, thick_dir, camber=0.0):
        self.station = station_fn
        self.span_dir = span_dir
        self.thick_dir = thick_dir
        self.camber = camber

    def point(self, x, c, y):
        le, chord, tc = self.station(x)
        return add(le, add((0.0, 0.0, -chord * c), mul(self.thick_dir, y * chord)))

    def section(self, x, c0, c1, n=10):
        le, chord, tc = self.station(x)
        return [self.point(x, c, y) for (c, y) in airfoil_ring(c0, c1, tc, self.camber, n)]


def surface_segment(pf, xs, c0, c1, zone="grey", n=10, caps=True):
    rings = [pf.section(x, c0, c1, n) for x in xs]
    centres = [pf.point(x, (c0 + c1) / 2, 0.0) for x in xs]
    # interior = point on the mean line at the same chordwise position -> robust for thin sections
    lo_x, hi_x = min(xs), max(xs)
    def interior(ctr, _pf=pf):
        x = max(lo_x, min(hi_x, dot(ctr, _pf.span_dir)))
        le, chord, tc = _pf.station(x)
        cc = max(c0, min(c1, (le[2] - ctr[2]) / chord))
        return _pf.point(x, cc, _pf.camber * 4 * cc * (1 - cc))
    return loft(rings, zone, centres=centres, cap_start=caps, cap_end=caps, interior=interior)

# --- wing -------------------------------------------------------------------------------------
TAN_QC = math.tan(math.radians(25.0))
WING_TIP_X = 25.55
ANHEDRAL = math.radians(3.0)

def wing_station_right(x):
    chord = 11.5 + (3.4 - 11.5) * x / WING_TIP_X
    s_qc = 18.9 + x * TAN_QC
    s_le = s_qc - 0.25 * chord
    y = 3.05 - x * math.tan(ANHEDRAL)
    tc = 0.135 + (0.105 - 0.135) * x / WING_TIP_X
    return (x, y, zpos(s_le)), chord, tc

def mirror_station(fn):
    def g(x):
        le, chord, tc = fn(x)
        return (-le[0], le[1], le[2]), chord, tc
    return g

WING_R = Planform(wing_station_right, (1, 0, 0), (0, 1, 0), camber=0.02)
WING_L = Planform(mirror_station(wing_station_right), (-1, 0, 0), (0, 1, 0), camber=0.02)

FLAP_IN = (3.7, 9.4)
FLAP_OUT = (9.6, 16.9)
AILERON = (17.1, 23.6)
FLAP_HINGE = 0.72
AIL_HINGE = 0.76
GAP = 0.06

# --- tail -------------------------------------------------------------------------------------
FIN_ROOT_Y, FIN_TIP_Y = 2.6, 11.4
FIN_TAN = math.tan(math.radians(40.0))

def fin_station(h):
    """h = height y. Leading edge, chord, t/c ; chord along -z, thickness along x."""
    t = (h - FIN_ROOT_Y) / (FIN_TIP_Y - FIN_ROOT_Y)
    chord = 9.8 + (6.6 - 9.8) * t
    s_le = 37.8 + (h - FIN_ROOT_Y) * FIN_TAN
    return (0.0, h, zpos(s_le)), chord, 0.11

FIN = Planform(fin_station, (0, 1, 0), (1, 0, 0))
RUDDER_Y = (3.6, 10.4)
RUDDER_HINGE = 0.70

STAB_Y = 11.0
STAB_TIP = 9.9
STAB_TAN = math.tan(math.radians(29.0))

def stab_station_right(x):
    chord = 7.0 + (2.9 - 7.0) * x / STAB_TIP
    s_le = 44.6 + x * STAB_TAN
    return (x, STAB_Y, zpos(s_le)), chord, 0.10 - 0.02 * x / STAB_TIP

STAB_R = Planform(stab_station_right, (1, 0, 0), (0, 1, 0), camber=0.0)
STAB_L = Planform(mirror_station(stab_station_right), (-1, 0, 0), (0, 1, 0), camber=0.0)
ELEV = (0.7, 9.5)
ELEV_HINGE = 0.70

# --- winglet ----------------------------------------------------------------------------------
def winglet_station_factory(side):
    tip_le, tip_chord, _ = wing_station_right(WING_TIP_X)
    def st(yw):  # parameter = world y; h = height above the wing tip chord plane (0..2.9)
        h = yw - tip_le[1]
        t = h / 2.9
        chord = 2.7 + (1.0 - 2.7) * t
        x = tip_le[0] - 0.1 + h * math.tan(math.radians(6.4))
        s_le = (S_ORIGIN - tip_le[2]) + 0.45 + h * math.tan(math.radians(36.0))
        le = (side * x, tip_le[1] + h, zpos(s_le))
        return le, chord, 0.08
    return st

# --- engines ----------------------------------------------------------------------------------
def nacelle(xc, yc, s_front, length_=7.0, n=32):
    prof = [(0.00, 1.07), (0.008, 1.13), (0.03, 1.19), (0.07, 1.25), (0.14, 1.30), (0.26, 1.33), (0.40, 1.32), (0.55, 1.27), (0.68, 1.18),
            (0.79, 1.07), (0.88, 0.96), (0.885, 0.82), (0.94, 0.75), (1.00, 0.66)]
    rings, centres = [], []
    for t, r in prof:
        z = zpos(s_front + t * length_)
        r *= 1.13
        rings.append([(xc + r * math.sin(2 * math.pi * j / n), yc + r * math.cos(2 * math.pi * j / n), z)
                      for j in range(n)])
        centres.append((xc, yc, z))
    part = loft(rings, "grey", centres=centres, cap_start=False, cap_end=False)
    for i, (t, r) in enumerate(prof):
        for j in range(n + 1): part.vt[i * (n + 1) + j] = paint.uv(*paint.nac(t, j / n))
    def ring_at(r, z, m=n):
        return [(xc + r * math.sin(2 * math.pi * j / m), yc + r * math.cos(2 * math.pi * j / m), z) for j in range(m)]
    def radial_out(c):      # inside-facing walls: the "solid" is outside the tube
        return (xc + 3 * (c[0] - xc), yc + 3 * (c[1] - yc), c[2])
    def disc(ring, z, facing, zone):
        cv = [(xc, yc, z)] + ring
        cuv = [paint.zone(zone, 0.5, 0.5)] * len(cv)
        cf = [(0, 1 + j, 1 + (j + 1) % len(ring)) for j in range(len(ring))]
        return patch_from_faces(cv, cuv, cf, outward=facing, smooth_normals=False)
    # intake: inner wall (faces the axis) and dark fan face looking forward
    zf = zpos(s_front + 0.45)
    fan = ring_at(1.18, zf)
    part.extend(loft([rings[0], fan], "intake", centres=[centres[0], (xc, yc, zf)], interior=radial_out))
    part.extend(disc(fan, zf, (0, 0, 1), "intake"))
    sp = [ring_at(r, zf + t, 10) for t, r in ((0.0, 0.45), (0.25, 0.38), (0.55, 0.2), (0.75, 0.02))]
    part.extend(loft(sp, "dark", centres=[(xc, yc, zf + t) for t in (0.0, 0.25, 0.55, 0.75)]))
    # exhaust: recessed dark nozzle face looking aft, plus the core plug
    ze = zpos(s_front + length_ - 0.3)
    inner = ring_at(0.6, ze)
    part.extend(loft([rings[-1], inner], "intake", centres=[centres[-1], (xc, yc, ze)], interior=radial_out))
    part.extend(disc(inner, ze, (0, 0, -1), "intake"))
    plug = [ring_at(r, ze - t, 10) for t, r in ((0.0, 0.42), (0.6, 0.30), (1.3, 0.05))]
    part.extend(loft(plug, "dark", centres=[(xc, yc, ze - t) for t in (0.0, 0.6, 1.3)]))
    return part


def pylon(xc, y_bot, y_top, s0, s1, s0_top, s1_top):
    def st(h):
        t = (h - y_bot) / (y_top - y_bot)
        a = lerp(s0, s0_top, t); b = lerp(s1, s1_top, t)
        return (xc, h, zpos(a)), b - a, 0.09
    pf = Planform(st, (0, 1, 0), (1, 0, 0))
    return surface_segment(pf, [y_bot, (y_bot + y_top) / 2, y_top], 0.0, 1.0, "grey", n=6)

# ----------------------------------------------------------------------------------------------
# simple solids for gear
# ----------------------------------------------------------------------------------------------

def cylinder(p0, p1, r, zone, n=12, caps=True):
    axis = norm(sub(p1, p0))
    tmp = (1, 0, 0) if abs(axis[0]) < 0.9 else (0, 1, 0)
    u = norm(cross(axis, tmp)); v = cross(axis, u)
    rings = []
    for p in (p0, p1):
        rings.append([add(p, add(mul(u, r * math.cos(2 * math.pi * j / n)), mul(v, r * math.sin(2 * math.pi * j / n))))
                      for j in range(n)])
    return loft(rings, zone, centres=[p0, p1], cap_start=caps, cap_end=caps)


def wheel(centre, axis, r, w, n=14):
    a = norm(axis)
    return cylinder(sub(centre, mul(a, w / 2)), add(centre, mul(a, w / 2)), r, "tyre", n=n)


def box(c, hx, hy, hz, zone):
    xs = (-hx, hx); ys = (-hy, hy); zs = (-hz, hz)
    verts = [(c[0] + x, c[1] + y, c[2] + z) for x in xs for y in ys for z in zs]
    faces = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    uvs = [paint.zone(zone, i % 2, (i // 2) % 2) for i in range(8)]
    return patch_from_faces(verts, uvs, faces, interior=lambda ctr: c, smooth_normals=False)

# ----------------------------------------------------------------------------------------------
# build the aircraft (world coordinates, metres)
# ----------------------------------------------------------------------------------------------

def build():
    parts = {}        # name -> Part (world coords)
    pivots = {}       # name -> (pivot world, euler)

    body = Part("Fuselage")
    body.extend(make_fuselage())
    body.extend(window_panes("window", 0.024, frames=True))

    # main-gear sponsons
    for sgn in (1, -1):
        rings, centres = [], []
        for s, k in ((13.6, 0.03), (14.2, 0.20), (15.2, 0.42), (16.4, 0.63), (17.8, 0.82), (19.2, 0.95), (20.4, 1.0), (23.4, 1.0), (25.6, 1.0), (26.6, 0.94),
                     (27.6, 0.80), (28.4, 0.60), (29.1, 0.36), (29.5, 0.14), (29.7, 0.02)):
            cx, cy = sgn * 2.72, -2.52 - 0.55 * (1 - k)
            rx, ry = 1.36 * k + 0.02, 1.16 * k + 0.02
            z = zpos(s)
            def round_(a): return math.copysign(abs(a) ** 0.82, a)
            rings.append([(cx + rx * round_(math.sin(2 * math.pi * j / 28)), cy + ry * round_(math.cos(2 * math.pi * j / 28)), z) for j in range(28)])
            centres.append((cx, cy, z))
        body.extend(loft(rings, "grey", centres=centres, cap_start=True, cap_end=True))

    # wings: fixed parts (segments between control surfaces)
    for pf in (WING_R, WING_L):
        def seg(x0, x1, c1, nx=2):
            xs = [lerp(x0, x1, k / nx) for k in range(nx + 1)]
            return skin(surface_segment(pf, xs, 0.0, c1, "grey", n=16), wing_skin)
        body.extend(seg(0.0, FLAP_IN[0], 1.0))
        body.extend(seg(FLAP_IN[0], FLAP_IN[1] + GAP, FLAP_HINGE - 0.005))
        body.extend(seg(FLAP_IN[1], FLAP_OUT[0], 1.0, 1))
        body.extend(seg(FLAP_OUT[0], FLAP_OUT[1] + GAP, FLAP_HINGE - 0.005))
        body.extend(seg(FLAP_OUT[1], AILERON[0], 1.0, 1))
        body.extend(seg(AILERON[0], AILERON[1] + GAP, AIL_HINGE - 0.005))
        body.extend(seg(AILERON[1], WING_TIP_X, 1.0))

    # winglets
    for sgn in (1, -1):
        st = winglet_station_factory(sgn)
        pf = Planform(st, (0, 1, 0), (1, 0, 0))
        ty = wing_station_right(WING_TIP_X)[0][1]
        body.extend(surface_segment(pf, [ty - 0.25, ty + 1.0, ty + 2.0, ty + 2.9], 0.0, 1.0, "grey", n=8))

    # flap track fairings under the wing
    for x_abs in (5.2, 9.5, 12.0, 14.9, 17.0):
        for sgn in (1, -1):
            le, chord, tc = wing_station_right(x_abs)
            s0 = S_ORIGIN - le[2]
            rings, centres = [], []
            for t, k in ((0.0, 0.03), (0.08, 0.45), (0.22, 0.8), (0.42, 1.0), (0.62, 0.92), (0.82, 0.6), (0.95, 0.25), (1.0, 0.03)):
                s = s0 + chord * (0.50 + 0.62 * t)
                y = le[1] - 0.050 * chord * (1 - 0.55 * t) - 0.12
                c = (sgn * x_abs, y, zpos(s))
                rings.append([(c[0] + 0.20 * k * math.sin(2 * math.pi * j / 12), y + 0.36 * k * math.cos(2 * math.pi * j / 12), c[2]) for j in range(12)])
                centres.append(c)
            body.extend(loft(rings, "grey", centres=centres, cap_start=True, cap_end=True))

    # engines + pylons
    for x_abs in (7.9, 14.6):
        for sgn in (1, -1):
            le, chord, tc = wing_station_right(x_abs)
            s_le = S_ORIGIN - le[2]
            y_low = le[1] - 0.5 * tc * chord * 0.9
            yc = y_low - 0.62 - 1.48
            s_front = s_le - 4.7
            body.extend(nacelle(sgn * x_abs, yc, s_front))
            body.extend(pylon(sgn * x_abs, yc + 0.9, le[1], s_front + 1.6, s_front + 8.0, s_le - 1.2, s_le + 3.5))

    # vertical fin (fixed)
    def fin_seg(h0, h1, c1, nh=1):
        return skin(surface_segment(FIN, [lerp(h0, h1, k / nh) for k in range(nh + 1)], 0.0, c1, "grey", n=14), fin_skin)
    body.extend(fin_seg(FIN_ROOT_Y, RUDDER_Y[0], 1.0))
    body.extend(fin_seg(RUDDER_Y[0], RUDDER_Y[1], RUDDER_HINGE - 0.005, 2))
    body.extend(fin_seg(RUDDER_Y[1], FIN_TIP_Y + 0.3, 1.0))

    # horizontal stabiliser (fixed)
    for pf in (STAB_R, STAB_L):
        body.extend(skin(surface_segment(pf, [0.0, ELEV[0]], 0.0, 1.0, "grey", n=12), stab_skin))
        body.extend(skin(surface_segment(pf, [ELEV[0], (ELEV[0] + ELEV[1]) / 2, ELEV[1] + GAP], 0.0,
                                         ELEV_HINGE - 0.005, "grey", n=12), stab_skin))
        body.extend(skin(surface_segment(pf, [ELEV[1], STAB_TIP], 0.0, 1.0, "grey", n=12), stab_skin))
    # T-tail junction fairing ("acorn")
    rings, centres = [], []
    for s in ((43.8, 11.35, 11.2, 0.03), (44.3, 11.85, 11.0, 0.20), (45.1, 12.18, 10.8, 0.33), (46.2, 12.35, 10.6, 0.42), (48.0, 12.24, 10.5, 0.42), (50.0, 11.95, 10.55, 0.36),
              (51.8, 11.50, 10.65, 0.22), (52.9, 11.10, 10.8, 0.08), (53.2, 10.98, 10.92, 0.02)):
        s, up, low, r = s; z = zpos(s); mid, half = (up + low) / 2, (up - low) / 2
        rings.append([(r * math.sin(2 * math.pi * j / 20), mid + half * math.cos(2 * math.pi * j / 20), z) for j in range(20)])
        centres.append((0.0, mid, z))
    body.extend(loft(rings, "grey", centres=centres, cap_start=True, cap_end=True))
    parts["Fuselage"] = body

    # glass overlay (game material cockpit_glass)
    glass = Part("Canopyglass")
    glass.extend(window_panes("window", 0.06))
    parts["Canopyglass"] = glass

    # ---- control surfaces ----
    def control(name, pf, x0, x1, hinge, side_sign, nx=2):
        xs = [lerp(x0, x1, k / nx) for k in range(nx + 1)]
        part = skin(surface_segment(pf, xs, hinge, 1.0, "grey", n=6), stab_skin if "Elevator" in name else wing_skin)
        # hinge line (on the mean line at the hinge chord fraction)
        pa = pf.point(x0, hinge, 0.0)
        pb = pf.point(x1, hinge, 0.0)
        d = sub(pb, pa) if side_sign > 0 else sub(pa, pb)    # local +X points to the aircraft's right
        d = norm(d)
        yaw = math.degrees(math.atan2(-d[2], d[0]))
        roll = math.degrees(math.asin(max(-1.0, min(1.0, d[1]))))
        pivot = mul(add(pa, pb), 0.5)
        part.name = name
        parts[name] = part
        pivots[name] = (pivot, (0.0, yaw, roll))

    control("Right_Inner_Flap", WING_R, FLAP_IN[0] + GAP, FLAP_IN[1], FLAP_HINGE, 1)
    control("Right_Outer_Flap", WING_R, FLAP_OUT[0] + GAP, FLAP_OUT[1], FLAP_HINGE, 1)
    control("Right_Aileron", WING_R, AILERON[0] + GAP, AILERON[1], AIL_HINGE, 1)
    control("Left_Inner_Flap", WING_L, FLAP_IN[0] + GAP, FLAP_IN[1], FLAP_HINGE, -1)
    control("Left_Outer_Flap", WING_L, FLAP_OUT[0] + GAP, FLAP_OUT[1], FLAP_HINGE, -1)
    control("Left_Aileron", WING_L, AILERON[0] + GAP, AILERON[1], AIL_HINGE, -1)
    control("Right_Elevator", STAB_R, ELEV[0] + GAP, ELEV[1], ELEV_HINGE, 1)
    control("Left_Elevator", STAB_L, ELEV[0] + GAP, ELEV[1], ELEV_HINGE, -1)

    # rudder: hinge up the fin; Rotation = (a, 0, 0) with a = 90 - hinge sweep
    rud = surface_segment(FIN, [RUDDER_Y[0] + GAP, (RUDDER_Y[0] + RUDDER_Y[1]) / 2, RUDDER_Y[1]],
                          RUDDER_HINGE, 1.0, "grey", n=6)
    rud = skin(rud, fin_skin)
    pa = FIN.point(RUDDER_Y[0] + GAP, RUDDER_HINGE, 0.0)
    pb = FIN.point(RUDDER_Y[1], RUDDER_HINGE, 0.0)
    up = norm(sub(pb, pa))                        # (0, cos l, -sin l)
    sweep = math.degrees(math.atan2(-up[2], up[1]))
    rud.name = "Rudder"
    parts["Rudder"] = rud
    pivots["Rudder"] = (mul(add(pa, pb), 0.5), (90.0 - sweep, 0.0, 0.0))

    # ---- landing gear (modelled extended; animations retract them) ----
    wheel_r = 0.62
    ng = Part("Nose_Gear")
    s_ng = 4.3
    piv_ng = (0.0, -1.55, zpos(s_ng))
    axle_y = GROUND_Y + wheel_r
    ng.extend(cylinder(piv_ng, (0.0, axle_y, piv_ng[2]), 0.14, "metal"))
    ng.extend(cylinder((-0.45, axle_y, piv_ng[2]), (0.45, axle_y, piv_ng[2]), 0.07, "metal"))
    for sgn in (1, -1):
        ng.extend(wheel((sgn * 0.42, axle_y, piv_ng[2]), (1, 0, 0), wheel_r * 0.9, 0.36))
    parts["Nose_Gear"] = ng
    pivots["Nose_Gear"] = (piv_ng, (0.0, 0.0, 0.0))

    for name, sgn in (("Left_Main_Gear", -1), ("Right_Main_Gear", 1)):
        g = Part(name)
        piv = (sgn * 3.05, -1.6, zpos(MAIN_GEAR_S))
        for ds in (-1.3, 1.9):                   # two tandem struts, each with a row of 3 wheels
            top = (piv[0], piv[1], zpos(MAIN_GEAR_S + ds))
            bot = (piv[0], GROUND_Y + wheel_r, top[2])
            g.extend(cylinder(top, bot, 0.17, "metal"))
            g.extend(cylinder((piv[0] - 0.8, bot[1], bot[2]), (piv[0] + 0.8, bot[1], bot[2]), 0.09, "metal"))
            for k in (-1, 0, 1):
                g.extend(wheel((piv[0] + k * 0.55, bot[1], bot[2]), (1, 0, 0), wheel_r, 0.42))
        g.extend(box((piv[0], piv[1], zpos(MAIN_GEAR_S + 0.3)), 0.12, 0.12, 1.75, "metal"))
        parts[name] = g
        pivots[name] = (piv, (0.0, 0.0, 0.0))

    return parts, pivots


def make_damaged(parts):
    """Fuselage_d: static copy of everything except the gear and the left outer wing panel."""
    d = Part("Fuselage_d")
    cut_x = -(AILERON[0] - 0.2)
    for name, p in parts.items():
        if name in ("Nose_Gear", "Left_Main_Gear", "Right_Main_Gear", "Canopyglass", "Left_Aileron"):
            continue
        q = Part(name)
        keep = [f for f in p.f if not all(p.v[i][0] < cut_x and p.v[i][1] > 0.0 for i in f)]
        q.v, q.vt, q.vn, q.f = p.v, p.vt, p.vn, keep
        d.extend(q)
    # stub cap: dark scorched rib at the break
    le, chord, tc = wing_station_right(-cut_x)
    rib = WING_L.section(-cut_x, 0.0, AIL_HINGE - 0.005, 12)
    c = WING_L.point(-cut_x, 0.35, 0.0)
    cv = [c] + rib
    cuv = [paint.zone("intake", 0.5, 0.5)] * len(cv)
    cf = [(0, 1 + j, 1 + (j + 1) % len(rib)) for j in range(len(rib))]
    d.extend(patch_from_faces(cv, cuv, cf, outward=(-1, 0, 0), smooth_normals=False))
    return d

# ----------------------------------------------------------------------------------------------
# scaling to exact dimensions, local frames, OBJ writer
# ----------------------------------------------------------------------------------------------

def world_bbox(parts, names=None):
    mn = [1e9] * 3; mx = [-1e9] * 3
    for n, p in parts.items():
        if names and n not in names:
            continue
        for v in p.v:
            for k in range(3):
                mn[k] = min(mn[k], v[k]); mx[k] = max(mx[k], v[k])
    return mn, mx


def apply_scale(parts, pivots, fx, fy, fz, y_anchor):
    def sc(p): return (p[0] * fx, y_anchor + (p[1] - y_anchor) * fy, p[2] * fz)
    for p in parts.values():
        p.v = [sc(v) for v in p.v]
        p.vn = [norm((n[0] / fx, n[1] / fy, n[2] / fz)) for n in p.vn]
    for k, (pv, e) in list(pivots.items()):
        pivots[k] = (sc(pv), e)


def to_local(part, pivot, euler):
    part.v = [euler_inverse(sub(v, pivot), euler) for v in part.v]
    part.vn = [euler_inverse(n, euler) for n in part.vn]


def write_obj(path, objects):
    lines = ["# C-17A Globemaster III - procedural model for Sea Power (tools/c17/make_c17.py)",
             "# units: 1 = %g m; +Z forward, +Y up, +X right wing" % M_PER_UNIT]
    base = 1
    for p in objects:
        lines.append("o " + p.name)
        for v in p.v:
            lines.append("v %.6f %.6f %.6f" % (v[0] * S, v[1] * S, v[2] * S))
        for t in p.vt:
            lines.append("vt %.5f %.5f" % t)
        for n in p.vn:
            lines.append("vn %.4f %.4f %.4f" % n)
        lines.append("s 1")
        for f in p.f:
            lines.append("f " + " ".join("%d/%d/%d" % (i + base, i + base, i + base) for i in f))
        base += len(p.v)
    with open(path, "w", newline="\n") as fh:
        fh.write("\n".join(lines) + "\n")

# ----------------------------------------------------------------------------------------------
# textures
# ----------------------------------------------------------------------------------------------

def make_textures(parts):
    os.makedirs(TEX_DIR, exist_ok=True)
    this = sys.modules[__name__]
    small = render.sky_shade(groups(parts, (255, 255, 255)), paint.SIZE // 2)
    from PIL import Image, ImageFilter
    shade = np.asarray(Image.fromarray((small * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(1.5)).resize((paint.SIZE, paint.SIZE), Image.BICUBIC), float) / 255
    for name in paint.LIVERIES:
        if "--one" in sys.argv and name != "c17a_tx": continue      # quicker while shaping
        paint.paint(name, this, shade).save(os.path.join(TEX_DIR, name + ".png"), optimize=True)
    paint.specular().save(os.path.join(TEX_DIR, "c17a_spec.png"), optimize=True)
    paint.bump(paint.paint("c17a_tx", this)).save(os.path.join(TEX_DIR, "c17a_bump.png"), optimize=True)


def write_material():
    txt = """[Shader]
Path=Marmoset/Bumped Specular IBL

[Textures]
_MainTex=%(p)stextures/c17a_tx.png
_SpecTex=%(p)stextures/c17a_spec.png
_BumpMap=%(p)stextures/c17a_bump.png
""" % {"p": MODEL_REL}
    with open(os.path.join(MODEL_DIR, "c17a_mat.ini"), "w", newline="\n") as fh:
        fh.write(txt)

# ----------------------------------------------------------------------------------------------
# picture and projected areas
# ----------------------------------------------------------------------------------------------
GEAR = ("Nose_Gear", "Left_Main_Gear", "Right_Main_Gear")


def groups(parts, texture, gear=False):
    out = []
    for name, p in parts.items():
        if name == "Canopyglass" or name in GEAR and not gear: continue
        t = [[(i, i, i) for i in (f[0], f[k], f[k + 1])] for f in p.f for k in range(1, len(f) - 1)]
        out.append((np.array(p.v), np.array(p.vt), np.array(p.vn), np.array(t), texture, 1.0))
    return out


def projected_area(parts, yaw, pitch):
    """area (m^2) of the silhouette from this side"""
    g = groups(parts, (255, 255, 255), gear=True)
    right = render.view_axes(yaw, pitch)[0]
    x = np.concatenate([a[0] for a in g]) @ right
    im = np.asarray(render.render(g, yaw, pitch, 600, ss=1, margin=0.0))
    return (im[..., 3] > 0).sum() * ((x.max() - x.min()) / 600) ** 2

# ----------------------------------------------------------------------------------------------

def main():
    parts, pivots = build()
    # exact real dimensions (gear down, everything in place)
    mn, mx = world_bbox(parts)
    fx = (SPAN / 2) / max(abs(mn[0]), abs(mx[0]))
    fz = LENGTH / (mx[2] - mn[2])
    fy = HEIGHT / (mx[1] - GROUND_Y)          # keep the ground at GROUND_Y
    apply_scale(parts, pivots, fx, fy, fz, GROUND_Y)
    mn, mx = world_bbox(parts)
    # centre the length about the origin station so nose/tail are symmetric to rounding
    dz = -(mn[2] + mx[2]) / 2
    for p in parts.values():
        p.v = [(v[0], v[1], v[2] + dz) for v in p.v]
    for k, (pv, e) in list(pivots.items()):
        pivots[k] = ((pv[0], pv[1], pv[2] + dz), e)
    mn, mx = world_bbox(parts)
    print("scale factors applied: x %.4f y %.4f z %.4f" % (fx, fy, fz))
    print("assembled bbox (m): x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f" % (mn[0], mx[0], mn[1], mx[1], mn[2], mx[2]))
    print("  span %.3f  height %.3f  length %.3f" % (mx[0] - mn[0], mx[1] - mn[1], mx[2] - mn[2]))

    # areas & profile from the assembled world model
    areas = {"FrontalArea": projected_area(parts, 0, 0), "SideArea": projected_area(parts, 90, 0), "BottomArea": projected_area(parts, 90, 89.9)}
    os.makedirs(MODEL_DIR, exist_ok=True)
    make_textures(parts)
    from PIL import Image
    skin_ = np.asarray(Image.open(os.path.join(TEX_DIR, "c17a_tx.png")).convert("RGB"))
    picture = render.render(groups(parts, skin_), 90, 0, 1400, exposure=1.22)
    picture.save(os.path.join(PROFILE_DIR, "usaf_c-17a.png"), optimize=True)
    print("profile png %dx%d" % picture.size)
    if "--views" in sys.argv:        # a look at it from other sides, for checking
        folder = sys.argv[sys.argv.index("--views") + 1]
        for n, yaw, pitch in (("right", 90, 0), ("left", 270, 0), ("front", 35, 14), ("back", 215, 22), ("top", 90, 89.9), ("nose", 50, 12)):
            render.render(groups(parts, skin_, gear=n == "front"), yaw, pitch, 1500, ss=2, exposure=1.2, background=(52, 66, 84, 255)).save(os.path.join(folder, n + ".png"))
    for k, v in areas.items():
        print("%s=%.0f" % (k, v))

    damaged = make_damaged(parts)

    # local frames for animated parts
    for name, (pv, e) in pivots.items():
        to_local(parts[name], pv, e)

    order = ["Fuselage", "Canopyglass", "Left_Inner_Flap", "Left_Outer_Flap", "Left_Aileron",
             "Right_Inner_Flap", "Right_Outer_Flap", "Right_Aileron", "Left_Elevator", "Right_Elevator",
             "Rudder", "Nose_Gear", "Left_Main_Gear", "Right_Main_Gear"]
    objs = [parts[n] for n in order] + [damaged]
    for o, n in zip(objs, order + ["Fuselage_d"]):
        o.name = n
    write_obj(os.path.join(MODEL_DIR, "usaf_c-17a.obj"), objs)
    write_material()

    print("\n# submodel placement (OBJ units) for aircraft/usaf_c-17a.ini")
    for name in order[2:]:
        pv, e = pivots[name]
        print("[%s] Position=%.5f,%.5f,%.5f Rotation=%.1f,%.1f,%.1f" % (
            name, pv[0] * S, pv[1] * S, pv[2] * S, e[0], e[1], e[2]))
    print("GroundPivot y = %.4f ; main gear z = %.4f" % (GROUND_Y * S, pivots["Left_Main_Gear"][0][2] * S))
    nf = sum(len(o.f) for o in objs); nv = sum(len(o.v) for o in objs)
    print("objects %d, vertices %d, faces %d (Fuselage %d faces)" % (len(objs), nv, nf, len(parts["Fuselage"].f)))


if __name__ == "__main__":
    main()
