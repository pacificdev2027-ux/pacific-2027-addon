"""Paints the C-17A's textures: one atlas of 2048 px for the whole aircraft (numpy + Pillow). Layout and helpers for make_c17.py."""
import math
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageFilter

SIZE = 2048
K = 36.0                        # pixels a metre
SIDE = 6.4                      # metres of girth kept for the upper quarter of the fuselage
FUS_X, FUS_ROW = 24, 446        # station 0; the row of the top seam
WING_ROW, WING_TOP_X, WING_LOW_X, WING_S0 = 896, 8, 1000, 18.0
FIN_ROW, FIN_L_X, FIN_R_X, FIN_S0, FIN_H1 = 1580, 8, 684, 36.0, 12.4
STAB_X, STAB_ROW, STAB_S0 = 1360, 1580, 43.0
NAC_X, NAC_ROW, NAC_L, NAC_H = 1752, 1580, 280, 300
# flat colours: x0, y0, x1, y1
ZONES = {"grey": (8, 1972, 600, 2040), "dark": (616, 1972, 680, 2040), "window": (696, 1972, 760, 2040), "intake": (776, 1972, 840, 2040),
         "tyre": (856, 1972, 920, 2040), "metal": (936, 1972, 1000, 2040), "lip": (1016, 1972, 1080, 2040)}
COLOURS = {"grey": (0x6D, 0x79, 0x89), "dark": (0x4B, 0x55, 0x62), "window": (0x14, 0x17, 0x1B), "intake": (0x1E, 0x1F, 0x20), "tyre": (0x1C, 0x1C, 0x1D),
           "metal": (0x92, 0x94, 0x97), "lip": (0xB2, 0xB4, 0xB6)}
# brightness and sharpness of the shine: matt paint, only glass and bare metal gleam
SPEC = {"grey": (20, 90), "dark": (16, 80), "window": (90, 220), "intake": (8, 40), "tyre": (5, 30), "metal": (50, 140), "lip": (60, 150)}
MARK = (0x2A, 0x2F, 0x38)


def uv(px, row): return (px / SIZE, 1.0 - row / SIZE)
def zone(name, a, b):
    x0, y0, x1, y1 = ZONES[name]
    a, b = max(0.0, min(1.0, a)), max(0.0, min(1.0, b))
    return uv(x0 + 4 + (x1 - x0 - 8) * a, y0 + 4 + (y1 - y0 - 8) * b)
def fus(side, s, d):            # d: metres round the skin, down from the widest line
    return FUS_X + s * K, FUS_ROW + side * (SIDE + d) * K
def wing(top, x, s): return (WING_TOP_X if top else WING_LOW_X) + abs(x) * K, WING_ROW + (s - WING_S0) * K
def fin(side, s, h): return (FIN_R_X if side > 0 else FIN_L_X) + (s - FIN_S0) * K, FIN_ROW + (FIN_H1 - h) * K
def stab(x, s): return STAB_X + abs(x) * K, STAB_ROW + (s - STAB_S0) * K
def nac(t, a): return NAC_X + t * NAC_L, NAC_ROW + a * NAC_H


def font(px):
    for f in ("arialbd.ttf", "DejaVuSans-Bold.ttf"):
        try: return ImageFont.truetype(f, px)
        except OSError: pass
    return ImageFont.load_default()


def label(text, height_m, colour, stretch=1.0):
    f = font(int(height_m * K * 4 / 0.72)); b = f.getbbox(text)
    im = Image.new("RGBA", (b[2] - b[0] + 8, b[3] - b[1] + 8), colour + (0,))
    ImageDraw.Draw(im).text((4 - b[0], 4 - b[1]), text, font=f, fill=colour + (255,))
    return im.resize((max(1, int(im.width * stretch / 4)), max(1, im.height // 4)), Image.LANCZOS)


def star(size_m, colour, ground):
    """star and bar, low visibility"""
    n = 8; r = size_m * K * n / 2; W, H = int(r * 4.2), int(r * 2.2)
    im = Image.new("RGBA", (W, H), colour + (0,)); d = ImageDraw.Draw(im); cx, cy = W / 2, H / 2; t = r * 0.11
    d.rectangle((cx - 2 * r, cy - r * 0.5, cx + 2 * r, cy), fill=colour + (255,))
    d.rectangle((cx - 2 * r + t, cy - r * 0.5 + t, cx + 2 * r - t, cy - t), fill=ground + (255,))
    d.rectangle((cx - 2 * r + t, cy - r * 0.34, cx + 2 * r - t, cy - r * 0.18), fill=colour + (255,))
    d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=colour + (255,))
    pts = [(cx + (r * 0.93 if k % 2 == 0 else r * 0.36) * math.sin(math.pi * k / 5), cy - (r * 0.93 if k % 2 == 0 else r * 0.36) * math.cos(math.pi * k / 5)) for k in range(10)]
    d.polygon(pts, fill=ground + (255,))
    return im.resize((W // n, H // n), Image.LANCZOS)


def us_flag(w_m):
    W, H = 760, 400; im = Image.new("RGBA", (W, H), (178, 34, 52, 255)); d = ImageDraw.Draw(im)
    for k in range(1, 13, 2): d.rectangle((0, k * H / 13, W, (k + 1) * H / 13), fill=(236, 236, 236, 255))
    d.rectangle((0, 0, W * 0.4, H * 7 / 13), fill=(48, 50, 98, 255))
    for r in range(9):
        for c in range(6 if r % 2 == 0 else 5):
            x, y = W * 0.4 * (2 * c + (1 if r % 2 == 0 else 2)) / 12, H * 7 / 13 * (r + 1) / 10
            d.ellipse((x - 6, y - 6, x + 6, y + 6), fill=(236, 236, 236, 255))
    return im.resize((int(w_m * K), int(w_m * K * H / W)), Image.LANCZOS)


def raaf_flash(w_m):
    im = Image.new("RGBA", (300, 200), (196, 40, 44, 255)); d = ImageDraw.Draw(im)
    d.rectangle((100, 0, 200, 200), fill=(236, 236, 236, 255)); d.rectangle((200, 0, 300, 200), fill=(34, 58, 128, 255))
    return im.resize((int(w_m * K), int(w_m * K * 2 / 3)), Image.LANCZOS)


def roundel(size_m, colour, ground):
    """the RAAF's kangaroo in a ring, low visibility"""
    n = 8; R = int(size_m * K * n / 2); im = Image.new("RGBA", (2 * R, 2 * R), colour + (0,)); d = ImageDraw.Draw(im)
    d.ellipse((0, 0, 2 * R - 1, 2 * R - 1), fill=colour + (255,)); d.ellipse((R * .22, R * .22, R * 1.78, R * 1.78), fill=ground + (255,))
    roo = [(-.62, -.10), (-.55, -.24), (-.44, -.30), (-.40, -.42), (-.35, -.29), (-.22, -.20), (.02, -.24), (.22, -.12), (.32, .06), (.50, .24), (.66, .30), (.48, .33), (.26, .20),
           (.16, .20), (.24, .36), (.04, .40), (-.10, .40), (.04, .33), (-.02, .16), (-.16, .06), (-.26, .16), (-.36, .18), (-.28, .06), (-.34, -.06), (-.48, -.10)]
    d.polygon([(R + x * R, R + y * R) for x, y in roo], fill=colour + (255,))
    return im.resize((2 * R // n, 2 * R // n), Image.LANCZOS)


def put(img, mark, at, flip_x=False, flip_y=False):
    if flip_x: mark = mark.transpose(Image.FLIP_LEFT_RIGHT)
    if flip_y: mark = mark.transpose(Image.FLIP_TOP_BOTTOM)
    img.alpha_composite(mark, (int(at[0] - mark.width / 2), int(at[1] - mark.height / 2)))


def noise(rng, cells, amount):
    small = Image.fromarray((rng.random((cells, cells)) * 255).astype(np.uint8)).resize((SIZE, SIZE), Image.BICUBIC)
    return (np.asarray(small, float) / 255 - 0.5) * 2 * amount


# name: (words on the body, fin band colour, band letters, serial)
LIVERIES = {
    "c17a_tx": ("U.S. AIR FORCE", (222, 225, 228), "TRAVIS", "66160"),
    "c17a_mcchord_tx": ("U.S. AIR FORCE", (30, 84, 56), "McCHORD", "90060"),
    "c17a_hickam_tx": ("U.S. AIR FORCE", (150, 38, 40), "HICKAM", "55146"),
    "c17a_raaf_tx": ("ROYAL AUSTRALIAN AIR FORCE", None, None, "A41-206"),
}


def paint(name, g, shade=None):
    """g: the geometry module (stations of wing, fin and stabiliser); shade: how much of the sky each point of the skin sees, 0..1"""
    words, band, letters, serial = LIVERIES[name]
    raaf = "raaf" in name
    grey = COLOURS["grey"]
    img = Image.new("RGBA", (SIZE, SIZE), grey + (255,)); d = ImageDraw.Draw(img)
    line, faint, light = (0x59, 0x65, 0x74, 255), (0x69, 0x75, 0x85, 255), (0x62, 0x6E, 0x7D, 255)

    # ----- fuselage
    for s in np.arange(5.6, 48.5, 6.2):
        for side in (1, -1): d.line([fus(side, s, -SIDE), fus(side, s, 5.6)], fill=faint, width=1)
    for dd in (-3.0, 2.2):
        for side in (1, -1): d.line([fus(side, 1.6, dd), fus(side, 47.5, dd)], fill=faint, width=1)
    def quad(side, s0, s1, d0, d1, outline=line, fill=None, width=2):
        a, b = fus(side, s0, d0), fus(side, s1, d1)
        d.rectangle((min(a[0], b[0]), min(a[1], b[1]), max(a[0], b[0]), max(a[1], b[1])), outline=outline, fill=fill, width=width)
    for side in (1, -1):
        d.line([fus(side, 1.55, -SIDE), fus(side, 1.55, 5.6)], fill=line, width=3)                    # radome
        quad(side, 27.2, 28.4, -0.9, 1.2)                                                            # paratroop door and its window
        c = fus(side, 27.8, -0.45); d.ellipse((c[0] - 5, c[1] - 5, c[0] + 5, c[1] + 5), fill=COLOURS["window"] + (255,))
        for s in (12.4,):                                                                   # port holes
            c = fus(side, s, -0.7); d.ellipse((c[0] - 5, c[1] - 5, c[0] + 5, c[1] + 5), fill=COLOURS["window"] + (255,))
        d.line([fus(side, 30.8, 3.4), fus(side, 41.0, 2.2)], fill=line, width=3)                       # cargo door and ramp
        d.line([fus(side, 36.6, 2.7), fus(side, 36.6, 5.6)], fill=line, width=3)
        quad(side, 3.0, 5.0, 3.7, 5.2)                                                               # nose wheel doors
    quad(-1, 6.0, 7.1, 0.7, 2.9); c = fus(-1, 6.55, 1.15); d.ellipse((c[0] - 5, c[1] - 5, c[0] + 5, c[1] + 5), fill=COLOURS["window"] + (255,)) # crew door
    a, b = fus(-1, 5.0, -SIDE + 1.2), fus(1, 6.6, -SIDE + 1.2); d.rectangle((a[0], a[1], b[0], b[1]), outline=light, width=2)          # refuelling receptacle
    text = label(words, 0.74 if not raaf else 0.42, MARK, 0.80)
    for side in (1, -1): 
        put(img, text, fus(side, 8.1 if not raaf else 9.2, -1.2), flip_x=side > 0, flip_y=side < 0)
        put(img, label(serial[-4:].strip("-"), 0.44, MARK), fus(side, 3.2, -0.2), flip_x=side > 0, flip_y=side < 0)
        if not raaf:
            soft = (0x50, 0x59, 0x67)
            put(img, label("60TH AMW" if "66160" in serial else "AIR MOBILITY", 0.20, soft, 1.0), fus(side, 3.35, 0.30), flip_x=side > 0, flip_y=side < 0)
            put(img, label("349TH AMW" if "66160" in serial else "WING", 0.20, soft, 1.0), fus(side, 3.35, 0.62), flip_x=side > 0, flip_y=side < 0)
            for s in (9.0, 10.3):                                                                    # the two shields aft of the door
                x, y = fus(side, s, 0.35); up = 1 if side > 0 else -1; r = 0.33 * K
                d.polygon([(x - r, y - up * r), (x + r, y - up * r), (x + r, y + up * r * 0.2), (x, y + up * r * 1.15), (x - r, y + up * r * 0.2)], outline=soft + (255,), width=2)
                d.ellipse((x - r * 0.45, y - r * 0.55, x + r * 0.45, y + r * 0.35), outline=soft + (255,), width=2)
            a, b = fus(side, 8.3, -0.72), fus(side, 10.5, -0.65); d.rectangle((a[0], min(a[1], b[1]), b[0], max(a[1], b[1])), fill=(0xB4, 0x9A, 0x58, 255))
    badge = roundel(1.7, MARK, grey) if raaf else star(1.0, (0x50, 0x59, 0x67), (0x7C, 0x89, 0x9A))
    rise = (g.fus_profile(37.6)[5] - g.fus_profile(36.2)[5]) / 1.4        # the widest line climbs here: keep the badge level
    for side in (1, -1):
        level = badge.rotate(side * math.degrees(math.atan(rise)), expand=True, resample=Image.BICUBIC)
        put(img, level, fus(side, 36.9, -0.7), flip_x=side > 0, flip_y=side < 0)

    # ----- wing: lines along the spars and ribs, a lighter leading edge, walkways
    def along(top, c, x0, x1, colour, width):
        pts = []
        for x in np.linspace(x0, x1, 12):
            le, chord, _ = g.wing_station_right(x); pts.append(wing(top, x, g.S_ORIGIN - le[2] + c * chord))
        d.line(pts, fill=colour, width=width)
    for top in (True, False):
        for c in (0.0, 0.015, 0.03): along(top, c, 0, 25.55, light, 8)
        along(top, 0.055, 0, 25.55, line, 2)
        for c in (0.18, 0.40, 0.60): along(top, c, 0, 25.55, faint, 1)
        along(top, 0.715, 3.7, 16.9, line, 3); along(top, 0.755, 17.1, 23.6, line, 3)
        for x in (3.7, 6.4, 9.5, 12.0, 14.5, 17.0, 19.6, 21.8, 23.6):
            le, chord, _ = g.wing_station_right(x); s0 = g.S_ORIGIN - le[2]
            d.line([wing(top, x, s0 + 0.055 * chord), wing(top, x, s0 + chord)], fill=line if x in (3.7, 9.5, 17.0, 23.6) else faint, width=2 if x in (3.7, 9.5, 17.0, 23.6) else 1)
    along(True, 0.14, 3.6, 16.5, faint, 1); along(True, 0.62, 3.6, 16.5, faint, 1)

    # ----- fin
    def fins(c, h): le, chord, _ = g.fin_station(h); return g.S_ORIGIN - le[2] + c * chord
    for side in (1, -1):
        for c in (0.0, 0.02): d.line([fin(side, fins(c, 2.4), 2.4), fin(side, fins(c, 11.9), 11.9)], fill=light, width=8)
        for c in (0.06, 0.25, 0.48): d.line([fin(side, fins(c, 2.4), 2.4), fin(side, fins(c, 11.9), 11.9)], fill=line if c == 0.06 else faint, width=2 if c == 0.06 else 1)
        d.line([fin(side, fins(0.695, 3.6), 3.6), fin(side, fins(0.695, 11.0), 11.0)], fill=line, width=2)
        for h in (3.6, 5.4, 7.2, 9.1, 11.0): d.line([fin(side, fins(0.06, h), h), fin(side, fins(1.0, h), h)], fill=line if h in (3.6, 11.0) else faint, width=1)
        if band:
            def strip(c0, c1, h0, h1, col): d.polygon([fin(side, fins(c, h), h) for c, h in ((c0, h0), (c1, h0), (c1, h1), (c0, h1))], fill=col + (255,))
            white = letters == "TRAVIS"
            if white: strip(0.05, 1.03, 5.88, 6.52, (0x22, 0x26, 0x2E))
            strip(0.05, 1.03, 5.93, 6.47, band)
            if white:                                                                                # chevrons ahead of the name, the golden bear's yellow behind it
                for k in range(3):
                    c = 0.10 + 0.035 * k; pts = [fin(side, fins(c + 0.028, 6.40), 6.40), fin(side, fins(c, 6.20), 6.20), fin(side, fins(c + 0.028, 6.0), 6.0)]; d.line(pts, fill=(0x22, 0x26, 0x2E, 255), width=4)
                strip(0.60, 0.655, 5.5, 6.9, (0xC4, 0xB0, 0x52)); strip(0.72, 0.84, 6.03, 6.37, (0xC2, 0xAE, 0x62))
            put(img, label(letters, 0.40, (0x1C, 0x20, 0x28) if white else (226, 220, 190), 1.1), fin(side, fins(0.40, 6.20), 6.20), flip_x=side > 0)
        put(img, raaf_flash(1.7) if raaf else us_flag(1.45), fin(side, fins(0.37, 7.95), 7.95))
        if not raaf: put(img, label("PACAF" if letters == "HICKAM" else "AMC", 0.50, MARK, 1.0), fin(side, fins(0.40, 7.08), 7.08), flip_x=side > 0)
        put(img, label(serial, 0.55, MARK, 1.0), fin(side, fins(0.40, 5.38), 5.38), flip_x=side > 0)

    # ----- stabiliser
    def stabs(c, x): le, chord, _ = g.stab_station_right(x); return g.S_ORIGIN - le[2] + c * chord
    d.line([stab(0, stabs(0.01, 0)), stab(9.9, stabs(0.01, 9.9))], fill=light, width=8)
    for c, w in ((0.06, 2), (0.35, 1), (0.695, 3)): d.line([stab(0, stabs(c, 0)), stab(9.9, stabs(c, 9.9))], fill=line if w > 1 else faint, width=w)
    for x in (0.7, 3.0, 5.2, 7.4, 9.5): d.line([stab(x, stabs(0.06, x)), stab(x, stabs(1.0, x))], fill=line if x in (0.7, 9.5) else faint, width=1)

    # ----- engines: a bare lip, cowl joints, sooty end
    def nrect(t0, t1, col):
        a, b = nac(t0, 0), nac(t1, 1); d.rectangle((a[0] - (2 if t0 == 0 else 0), a[1], b[0], b[1]), fill=col + (255,))
    nrect(0.0, 0.055, COLOURS["lip"])
    for t in (0.055, 0.30, 0.56, 0.76): d.line([nac(t, 0), nac(t, 1)], fill=line, width=2)
    nrect(0.885, 1.0, (0x78, 0x6A, 0x58))

    for z in ("dark", "window", "intake", "tyre", "metal", "lip"):
        x0, y0, x1, y1 = ZONES[z]; d.rectangle((x0 - 6, y0 - 6, x1 + 6, y1 + 6), fill=COLOURS[z] + (255,))

    # ----- wear: slow changes of tone, a little grain, dirt along the belly and behind the engines
    rng = np.random.default_rng(17)
    a = np.asarray(img.convert("RGB"), float)
    tone = noise(rng, 14, 3.0) + noise(rng, 60, 2.2) + noise(rng, 400, 1.6)
    rows = np.abs(np.arange(SIZE) - FUS_ROW) / K - SIDE
    belly = np.where(np.arange(SIZE) < 890, np.clip((rows - 2.2) / 3.0, 0, 1), 0) * 11
    a = a.mean(-1, keepdims=True) * 0.25 + a * 0.75                       # faded colours
    a += (tone - belly[:, None])[..., None] + streaks(rng)[..., None]
    if shade is not None:
        x0, y0, x1, y1 = ZONES["grey"]; shade = shade.copy(); shade[y0 - 6:y1 + 6, x0 - 6:x1 + 6] = 0.66      # shared by many small parts: one even tone
        a *= shade[..., None]
    img = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGB")
    return img


def streaks(rng):
    """dirt drawn out by the airflow: backwards along the body, along the chord on wing and tail"""
    def field(w, h, long_x):
        n = rng.random((h // 3 + 1, w // 90 + 2)) if long_x else rng.random((h // 90 + 2, w // 3 + 1))
        f = np.asarray(Image.fromarray((n * 255).astype(np.uint8)).resize((w, h), Image.BICUBIC), float) / 255
        return -np.clip(f - 0.55, 0, 1) * 7
    out = np.zeros((SIZE, SIZE))
    out[:890] = field(SIZE, 890, True); out[890:1570] = field(SIZE, 680, False); out[1570:1965] = field(SIZE, 395, True)
    return out


def bump(img):
    """panel lines as shallow grooves"""
    h = np.asarray(img.convert("L").filter(ImageFilter.GaussianBlur(0.8)), float); broad = np.asarray(img.convert("L").filter(ImageFilter.GaussianBlur(5)), float)
    h = np.clip(h - broad, -14, 4) / 14.0
    gy, gx = np.gradient(h); nx, ny = -gx * 0.22, gy * 0.22; nz = np.sqrt(np.clip(1 - nx * nx - ny * ny, 0.2, 1))
    return Image.fromarray(np.dstack([nx * 127 + 128, ny * 127 + 128, nz * 126 + 128, np.full_like(nx, 255)]).clip(0, 255).astype(np.uint8), "RGBA")


def specular():
    im = Image.new("RGBA", (SIZE // 4, SIZE // 4), (SPEC["grey"][0],) * 3 + (SPEC["grey"][1],)); d = ImageDraw.Draw(im)
    for z, (x0, y0, x1, y1) in ZONES.items(): d.rectangle((x0 // 4 - 1, y0 // 4 - 1, x1 // 4 + 1, y1 // 4 + 1), fill=(SPEC[z][0],) * 3 + (SPEC[z][1],))
    return im
