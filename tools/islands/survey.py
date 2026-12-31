"""Bases of the campaign with little or no land in the game's terrain: how many 30-arc-second samples of 1 m and more within 2 nm."""
import json, math, sys, dem
c = json.load(open("../../mod/dynamic_campaigns/pacific_2027/campaign.json", encoding="utf-8-sig"))
low = open(dem.DATA + r"\lowres.raw", "rb").read()
def lowres(lat, lon):
    i = 2 * (int((90 - lat) / .05) * 7200 + int((lon + 180) / .05)); return int.from_bytes(low[i:i + 2], "little", signed=True)
for b in c["bases"]:
    f = b.get("field") or {}
    lat, lon = f.get("lat", b["lat"]), f.get("lon", b["lon"])
    r0, c0 = (90 - lat) * 120, (lon + 180) * 120
    n = 0; top = -9999
    for r in range(int(r0) - 5, int(r0) + 6):
        for k in range(int(c0) - 5, int(c0) + 6):
            la, lo = 90 - r / 120 - 1 / 120, k / 120 - 180 + 1 / 120
            if math.hypot((la - lat) * 60, (lo - lon) * 60 * math.cos(math.radians(lat))) <= 2:
                h = dem.height(r, k); n += h >= 1; top = max(top, h)
    if n < 12: print(f"{b['id']:18} {b['kind']:10} {b['side']:5} {lat:.3f} {lon:.3f} land {n:2} top {top:5} lowres {lowres(lat, lon)} {b.get('field')}")
