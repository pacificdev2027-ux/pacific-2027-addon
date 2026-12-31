"""Writes mod/terrain/data/editHeights_*.dat: ground for the campaign's island bases that the game's height data (900 m samples) lacks.

The game reads terrain edits from mods in this format (SeaPower.TerrainEditFiles, version 1). Each island is a flat, low platform along its
runway, somewhat larger than in life where that is needed for the airfield and the batteries round it, with a rim of shallows.
"""
import glob, json, math, os, sys
sys.path.insert(0, os.path.dirname(__file__)); import dem
D = 0.20000000298023224; OFF = 0.008333333767950535; N = 48
TOP, RIM = 4.0, -2.0
# id: lat, lon, heading of the long side (the runway, about as in life), half length and half width in metres
ISLANDS = {
    "fiery_cross":     (9.550, 112.890, 55, 1900, 1150),
    "subi_reef":       (10.920, 114.080, 45, 1900, 1250),
    "mischief_reef":   (9.900, 115.530, 145, 1900, 1250),
    "taiping":         (10.380, 114.360, 75, 1700, 1150),
    "pratas":          (20.700, 116.720, 80, 1800, 1150),
    "woody_island":    (16.830, 112.340, 45, 1900, 1250),
    "tern":            (23.8697, 193.7157, 80, 1700, 1150),
    "kwajalein":       (8.7203, 167.7317, 62, 1900, 1150),
    "minamitorishima": (24.290, 153.980, 70, 1700, 1250),
}
def node_geo(c, r): return 90 - OFF - r / N * D, c / N * D - 180 + OFF
out = os.path.join(os.path.dirname(__file__), "..", "..", "mod", "terrain", "data"); os.makedirs(out, exist_ok=True)
tiles = {}
for name, (lat, lon, hdg, hl, hw) in ISLANDS.items():
    lon = (lon + 180) % 360 - 180
    c0, r0 = round((lon + 180 - OFF) / D * N), round((90 - lat - OFF) / D * N)
    land = 0
    for r in range(r0 - 12, r0 + 13):
        for c in range(c0 - 14, c0 + 15):
            la, lo = node_geo(c, r)
            n, e = (la - lat) * 111120, (lo - lon) * 111120 * math.cos(math.radians(lat))
            h = math.radians(hdg); along, across = n * math.cos(h) + e * math.sin(h), e * math.cos(h) - n * math.sin(h)
            q = (abs(along) / hl) ** 4 + (abs(across) / hw) ** 4
            q2 = (abs(along) / (hl + 480)) ** 4 + (abs(across) / (hw + 480)) ** 4
            now = dem.at(la, lo)
            if q <= 1: v = TOP; land += 1
            elif q2 <= 1 and now < RIM: v = RIM
            else: continue
            tiles.setdefault((c // N, r // N), {})[c, r] = (la, lo, v)
    print(f"{name}: {land} points of land, {land * .463 * .463 * math.cos(math.radians(lat)):.1f} km2")
for f in glob.glob(os.path.join(out, "editHeights_*.dat")): os.remove(f)
for (tx, ty), pts in sorted(tiles.items()):
    with open(os.path.join(out, f"editHeights_{tx}_{ty}.dat"), "w", newline="\n") as f:
        f.write(f"[TerrainEdit]\nFormatVersion=1\nChannel=Heights\nProjection=Equirectangular\nSourceTile={tx},{ty}\nWritten=2026-12-29T00:00:00Z\n\n[Entries]\nNumberOfEntries={len(pts)}\n")
        for i, k in enumerate(sorted(pts, key=lambda k: (k[1], k[0])), 1):
            la, lo, v = pts[k]; f.write(f"Entry{i}={la!r},{lo!r},{v:g}\n")
print(len(tiles), "files")

# The battle map's marks: the shorelines, and Midway, which the game has but too small to see when zoomed out.
NAMES = {"fiery_cross": "Fiery Cross Reef", "subi_reef": "Subi Reef", "mischief_reef": "Mischief Reef", "taiping": "Taiping Island", "pratas": "Pratas Island",
         "woody_island": "Woody Island", "tern": "Tern Island", "kwajalein": "Kwajalein", "minamitorishima": "Minamitorishima", "midway": "Midway"}
marks = []
for name, (lat, lon, hdg, hl, hw) in {**ISLANDS, "midway": (28.2017, 182.6192, 65, 1500, 1000)}.items():
    lon = (lon + 180) % 360 - 180; h = math.radians(hdg); shore = []
    for k in range(25):
        t = math.radians(15 * (k % 24)); c, s = math.cos(t), math.sin(t)
        x, y = hl * math.copysign(abs(c) ** .5, c), hw * math.copysign(abs(s) ** .5, s)
        n, e = x * math.cos(h) - y * math.sin(h), x * math.sin(h) + y * math.cos(h)
        shore.append([round(lat + n / 111120, 5), round(lon + e / 111120 / math.cos(math.radians(lat)), 5)])
    marks.append({"name": NAMES[name], "lat": lat, "lon": round(lon, 5), "shore": shore})
with open(os.path.join(out, "..", "islands.json"), "w", newline="\n") as f: f.write("[\n" + ",\n".join(json.dumps(m) for m in marks) + "\n]\n")
