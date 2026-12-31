"""Orthographic renderer for the C-17 picture and for looking at OBJ models as the game shows them (numpy + Pillow).

The game uses OBJ axes as they are in Unity's left-handed space (+X right wing, +Y up, +Z nose): seen from the right side (+X) the nose
points right. Texture row 0 is v = 1. Both checked on the Il-76 workshop model, whose lettering reads correctly this way.
"""
import math
import numpy as np
from PIL import Image


def view_axes(yaw, pitch):
    """yaw 90 = from the right side, 0 = from ahead, 180 = from astern, 270 = left; pitch = degrees above. -> right, up, towards the viewer"""
    y, p = math.radians(yaw), math.radians(pitch)
    to = np.array([math.sin(y) * math.cos(p), math.sin(p), math.cos(y) * math.cos(p)])
    f = -to
    up0 = np.array([0.0, 1.0, 0.0]) if abs(pitch) < 89 else np.array([0.0, 0.0, 1.0])
    right = np.cross(up0, f); right /= np.linalg.norm(right)      # left-handed: right = up x forward
    return right, np.cross(f, right), to


def render(groups, yaw, pitch, width, ss=3, margin=0.012, light=(0.35, 0.75, 0.55), exposure=1.0, background=None, ground=0.26):
    """groups: list of (V, VT, VN, triangles as index array Nx3x3 (v, vt, vn), texture array HxWx3 or colour, alpha). Returns an RGBA image."""
    right, up, to = view_axes(yaw, pitch)
    allv = np.concatenate([g[0] for g in groups])
    x, y = allv @ right, allv @ up
    m = (x.max() - x.min()) * margin
    x0, y1 = x.min() - m, y.max() + m
    scale = width * ss / (x.max() - x.min() + 2 * m)
    W, H = width * ss, int(math.ceil((y1 - y.min() + m) * scale / ss)) * ss
    zb = np.full((H, W), -1e18); img = np.zeros((H, W, 3)); mask = np.zeros((H, W), bool)
    L = light[0] * right + light[1] * np.array([0, 1.0, 0]) + light[2] * to
    L = L / np.linalg.norm(L); half = L + to; half /= np.linalg.norm(half)
    for V, VT, VN, T, tex, alpha in groups:
        sx, sy, sz = (V @ right - x0) * scale, (y1 - V @ up) * scale, V @ to
        for tri in T:
            a, b, c = tri[:, 0]
            ax, ay, bx, by, cx, cy = sx[a], sy[a], sx[b], sy[b], sx[c], sy[c]
            den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
            if abs(den) < 1e-9: continue
            lox, hix = max(0, int(min(ax, bx, cx))), min(W - 1, int(max(ax, bx, cx)) + 1)
            loy, hiy = max(0, int(min(ay, by, cy))), min(H - 1, int(max(ay, by, cy)) + 1)
            if lox > hix or loy > hiy: continue
            px, py = np.meshgrid(np.arange(lox, hix + 1) + 0.5, np.arange(loy, hiy + 1) + 0.5)
            l1 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / den
            l2 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / den
            l3 = 1 - l1 - l2
            z = l1 * sz[a] + l2 * sz[b] + l3 * sz[c]
            win = (l1 >= -1e-6) & (l2 >= -1e-6) & (l3 >= -1e-6) & (z > zb[loy:hiy + 1, lox:hix + 1])
            if not win.any(): continue
            l = np.stack([l1[win], l2[win], l3[win]], 1)
            n = l @ VN[tri[:, 2]]; n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9)
            n[(n @ to) < 0] *= -1
            if isinstance(tex, np.ndarray):
                uv = l @ VT[tri[:, 1]]; h, w = tex.shape[:2]
                col = tex[np.clip(((1 - uv[:, 1]) * h).astype(int), 0, h - 1), np.clip((uv[:, 0] * w).astype(int), 0, w - 1)].astype(float)
            else: col = np.tile(np.array(tex, float), (len(l), 1))
            sky = 0.5 + 0.5 * n[:, 1]
            lit = ground + (0.66 - ground) * sky + 0.50 * np.clip(n @ L, 0, 1)
            spec = 9 * np.clip(n @ half, 0, 1) ** 9
            col = np.clip(col * lit[:, None] * exposure + spec[:, None], 0, 255)
            sub = np.zeros_like(win); sub[win] = True
            yy, xx = np.nonzero(sub); yy += loy; xx += lox
            img[yy, xx] = img[yy, xx] * (1 - alpha) + col * alpha
            zb[yy, xx] = z[win]; mask[yy, xx] = True
    a = mask.reshape(H // ss, ss, width, ss).mean((1, 3))
    rgb = (img * mask[..., None]).reshape(H // ss, ss, width, ss, 3).sum((1, 3)) / np.maximum(mask.reshape(H // ss, ss, width, ss).sum((1, 3)), 1)[..., None]
    out = np.dstack([rgb, a * 255]).round().astype(np.uint8)
    im = Image.fromarray(out, "RGBA")
    if background is not None:
        bg = Image.new("RGBA", im.size, background); bg.alpha_composite(im); im = bg
    return im


def sky_shade(groups, size, floor=0.42, directions=70, width=900):
    """How open each texel is to the sky and to the light from below, as an array size x size (1 = open): shadows under the wing, at the roots, on the belly."""
    P = np.zeros((size, size, 3), np.float32); N = np.zeros_like(P); have = np.zeros((size, size), bool)
    for V, VT, VN, T, _, _ in groups:
        for tri in T:
            uv = VT[tri[:, 1]] * size; x, y = uv[:, 0], size - uv[:, 1]
            den = (y[1] - y[2]) * (x[0] - x[2]) + (x[2] - x[1]) * (y[0] - y[2])
            if abs(den) < 1e-6: continue
            lox, hix, loy, hiy = max(0, int(x.min()) - 1), min(size - 1, int(x.max()) + 1), max(0, int(y.min()) - 1), min(size - 1, int(y.max()) + 1)
            if lox > hix or loy > hiy: continue
            px, py = np.meshgrid(np.arange(lox, hix + 1) + 0.5, np.arange(loy, hiy + 1) + 0.5)
            a = ((y[1] - y[2]) * (px - x[2]) + (x[2] - x[1]) * (py - y[2])) / den; b = ((y[2] - y[0]) * (px - x[2]) + (x[0] - x[2]) * (py - y[2])) / den; c = 1 - a - b
            e = 0.02; w = (a >= -e) & (b >= -e) & (c >= -e)
            if not w.any(): continue
            l = np.stack([a[w], b[w], c[w]], 1); sub = np.zeros_like(w); sub[w] = True; yy, xx = np.nonzero(sub)
            P[yy + loy, xx + lox] = l @ V[tri[:, 0]]; N[yy + loy, xx + lox] = l @ VN[tri[:, 2]]; have[yy + loy, xx + lox] = True
    p, n = P[have], N[have]; n = n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-6)
    seen, total = np.zeros(len(p)), np.zeros(len(p))
    allv = np.concatenate([g[0] for g in groups])
    for k in range(directions):
        up = 1 - 2 * (k + 0.5) / directions; yaw = math.degrees(k * 2.399963)
        weight = 1.0 if up > 0 else 0.45                        # the sea throws back less light than the sky gives
        right, u, to = view_axes(yaw, math.degrees(math.asin(up)))
        X, Y = allv @ right, allv @ u; scale = width / max(np.ptp(X), np.ptp(Y)); W, H = int(np.ptp(X) * scale) + 3, int(np.ptp(Y) * scale) + 3
        z = np.full((H, W), -1e9)
        for V, _, _, T, _, _ in groups:
            t = T[:, :, 0]; sx, sy, sz = (V @ right - X.min()) * scale + 1, (V @ u - Y.min()) * scale + 1, V @ to
            for i, j, m in t:
                lox, hix, loy, hiy = int(min(sx[i], sx[j], sx[m])), int(max(sx[i], sx[j], sx[m])) + 1, int(min(sy[i], sy[j], sy[m])), int(max(sy[i], sy[j], sy[m])) + 1
                den = (sy[j] - sy[m]) * (sx[i] - sx[m]) + (sx[m] - sx[j]) * (sy[i] - sy[m])
                if abs(den) < 1e-9: continue
                px, py = np.meshgrid(np.arange(lox, hix + 1), np.arange(loy, hiy + 1))
                a = ((sy[j] - sy[m]) * (px - sx[m]) + (sx[m] - sx[j]) * (py - sy[m])) / den; b = ((sy[m] - sy[i]) * (px - sx[m]) + (sx[i] - sx[m]) * (py - sy[m])) / den; c = 1 - a - b
                w = (a >= 0) & (b >= 0) & (c >= 0); box = z[loy:hiy + 1, lox:hix + 1]
                box[w] = np.maximum(box[w], (a * sz[i] + b * sz[j] + c * sz[m])[w])
        cos = n @ to; f = cos > 0.02
        q = p[f] + n[f] * 0.12
        ix, iy = np.clip(((q @ right - X.min()) * scale + 1.5).astype(int), 0, W - 1), np.clip(((q @ u - Y.min()) * scale + 1.5).astype(int), 0, H - 1)
        free = (q @ to) > z[iy, ix] - 0.12
        seen[f] += weight * cos[f] * free; total[:] += 0; total[f] += cos[f]
    v = np.clip(seen / np.maximum(total, 1e-6), 0, 1)
    out = np.ones((size, size), np.float32); out[have] = floor + (1 - floor) * v
    return out


def load_obj(path):
    V, VT, VN, objs, cur = [], [], [], {}, None
    for line in open(path, encoding="utf-8", errors="ignore"):
        t = line.split()
        if not t: continue
        if t[0] == "v": V.append([float(c) for c in t[1:4]])
        elif t[0] == "vt": VT.append([float(c) for c in t[1:3]])
        elif t[0] == "vn": VN.append([float(c) for c in t[1:4]])
        elif t[0] in "og": cur = objs.setdefault(" ".join(t[1:]), [])
        elif t[0] == "f":
            f = [[int(k) - 1 if k else 0 for k in w.split("/")] for w in t[1:]]
            for k in range(1, len(f) - 1): (cur if cur is not None else objs.setdefault("", [])).append([f[0], f[k], f[k + 1]])
    return np.array(V), np.array(VT), np.array(VN), {k: np.array(v) for k, v in objs.items() if v}
