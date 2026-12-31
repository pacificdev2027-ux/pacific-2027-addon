"""The Columbia class as the Euromod has her (python columbia.py). Two installed mods have a usn_ssbn_columbia, and the game reads the other one: a Los Angeles hull with 1980s sonars, 16 older torpedoes
and MOSS decoys. So ours has a name of its own. No Tridents: this war is conventional, and one ordered or fired by the computer would end it. Instead the 16 missile tubes, which are as wide as the
Ohio's, hold the seven-round canisters of the Ohio SSGN: 112 Tomahawks, 28 of them the anti-ship kind."""
import os
from shipkit import Ini, MOD, STEAM
UNIT = "usn_ssbn_columbia_2027"; ini = Ini(STEAM + "vessels/usn_ssbn_columbia.ini"); ohio = Ini(STEAM + "vessels/usn_ssgn_ohio.ini").s; s = ini.s
s["SensorSystem7"]["SystemName"] = "eu_TB-29C (P2027)"                        # the thin-line array as the Virginias here have it
for k, side in ((5, "L"), (6, "R")):                                         # flank arrays as on the Virginia Block V: wide-aperture and large vertical
    assert "LCCA" in s["SensorSystem%d" % k]["SystemName"], s["SensorSystem%d" % k]; s["SensorSystem%d" % k].update(SystemName="eu_LWWAA_" + side, SystemGroup="LWWAA")
n = int(s["SensorSystems"]["NumberOfSensorSystems"])
for i, side in enumerate("LR", 1): s["SensorSystem%d" % (n + i)] = dict(s["SensorSystem5"], SystemName="eu_LVA_" + side, SystemGroup="LVA")
s["SensorSystems"]["NumberOfSensorSystems"] = str(n + 2)
s["TorpedoRoom"].update(NumberOfAmmunitionTypes="2", Ammunition1="DateBased_MK48s", Ammunition1_Count="30", Ammunition2="usn_ugm-84g", Ammunition2_Count="8")
tubes = s.pop("WeaponSystem5"); s["WeaponSystem5"] = s.pop("WeaponSystem6"); s["WeaponSystem6"] = s.pop("WeaponSystem7"); s.pop("WeaponMagazineVLS", None)
for k in range(1, 17):
    w = dict(ohio["WeaponSystem5"]); w.update(OpenSystemAnimation=tubes["Container%d_OpenHatchAnimation" % k], CloseSystemAnimation=tubes["Container%d_CloseHatchAnimation" % k], MountPosition=tubes["Container%d_Position" % k], Collider=tubes["Collider"])
    w.pop("AssociatedMagazine", None); w["Ammunition"] = "usn_ugm-109e5b" if k <= 12 else "usn_ugm-109e5a"; s["WeaponSystem%d" % (6 + k)] = w
s["WeaponSystems"].update(NumberOfWeaponSystems="22", AvailableLoadouts="Default")
ini.write(os.path.join(MOD, "vessels", UNIT + ".ini"), "Pacific 2027 add-on. Written by tools/ships/columbia.py: change it there, not here.\n" + __doc__.strip())
t = open(STEAM + "vessels/usn_ssbn_columbia_variants.ini", encoding="utf-8-sig").read(); open(os.path.join(MOD, "vessels", UNIT + "_variants.ini"), "w", newline="\r\n").write(t.replace("\r\n", "\n"))
from PIL import Image
for d in ("profiles", "plans"):
    p = STEAM + "ui/%s/usn_ssbn_columbia.png" % d
    if os.path.exists(p): Image.open(p).save(os.path.join(MOD, "ui", d, UNIT + ".png"), optimize=True)
