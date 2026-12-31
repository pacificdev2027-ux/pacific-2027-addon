"""Builds the US bombers we made ourselves: python make_bombers.py [b21] [b1b] [look <folder>]

usaf_b-21_raider on the flight and sensors of the installed B-2 (3480965706); usaf_b-1b on those of the base game's swing-wing Tu-22M2 with the B-2's American sensors. No new numbers: only shape, bays and loadouts are ours.
"""
import sys
from planes import *
import b21, b1b
B2 = "D:/SteamLibrary/steamapps/workshop/content/1286220/3480965706/aircraft/usaf_b-2_spirit.ini"; TU = "D:/SteamLibrary/steamapps/common/Sea Power/Sea Power_Data/StreamingAssets/original/aircraft/wp_tu-22m2.ini"
NOTE = "Pacific 2027 add-on. Written by tools/bombers/make_bombers.py: change it there, not here.\n"


def weapons(ini, stations, loads, drum=.63):
    """one bay system: every station is a drum of eight"""
    c = at(drum); d = at(drum * .711); P = ["-%s,-%s,0" % (d, d), "-%s,0,0" % c, "-%s,%s,0" % (d, d), "0,%s,0" % c, "%s,%s,0" % (d, d), "%s,0,0" % c, "%s,-%s,0" % (d, d), "0,-%s,0" % c]
    for k in [k for k in ini.s if k.startswith("WeaponSystem")]: ini.drop(k)
    ini.set("WeaponSystems", clear=True, NumberOfWeaponSystems=2, AvailableLoadouts=",".join(loads))
    ini.set("WeaponSystem1", clear=True, Type="Hardpoint", SystemName="BombBay1", HideWeaponsInsideSystem="True", OpenSystemAnimation="Bay_Open", CloseSystemAnimation="Bay_Close", NumberOfStations=len(stations), **{"Station%d" % i: at(*p) for i, p in enumerate(stations, 1)}, FiringArcs="-5,5", ModuleType="Weapon", CSRLPositions="|".join(P), CSRLRotations="0,0,-45|0,0,-90|0,0,-135|0,0,180|0,0,135|0,0,90|0,0,45|0,0,0")
    ini.set("WeaponSystem2", clear=True, Type="Chaff", SystemName="US_AIR_CHAFF_DISP", Mount="Dummy", ContainerBase="Dummy", AssociatedMagazine="WeaponMagazineChaff", NumberOfEffects=8, DelayBetweenLaunches=0.1, WorksStandalone="True", ModuleType="Weapon")
    ini.set("WeaponSystem1Empty", clear=True, ReadyUpTime=15, CoolDownTime=120)
    for name, w in dict(loads, Default=list(loads.values())[0]).items(): ini.set("WeaponSystem1" + name, clear=True, ReadyUpTime=60, CoolDownTime=240, **{"Station%d" % i: w for i in range(1, len(stations) + 1)} if "|" in w else {"Station1": w})


def common(ini, unit, rel, parts, ground, damaged, length):
    ini.set("Animations", clear=True, NumberOfAnimationReferences=1, AnimationFile_1="animations_" + unit)
    ini.set("Models", clear=True, ResourcesFolder=rel, ResourcesRoot=unit + ".obj", ResourcesMesh="hull", ResourcesMaterialFolder=rel, ResourcesMaterial=unit + "_mat.ini", NumberOfDamageModels=2, DamageModel1="hull_d1", DamageModelMaterial1=unit + "_mat.ini", DamageModelLostWingSide1="Right", DamageModel2="hull_d2", DamageModelMaterial2=unit + "_mat.ini", DamageModelLostWingSide2="Left")
    ini.set("General", GroundPivot=at(*ground), GroundedPitchAngle=0.0, Length=length); submodels(ini, unit, rel, parts, ("hull", "hull_d1", "hull_d2")); ini.set("Particles", ExhaustSmoke="aircraft/particles/usaf_f-15c_smokeemitter"); [ini.drop(k) for k in list(ini.s) if k.startswith("coll_") or k.startswith("col_")]


def make_b21(folder):
    P = b21.build(); img = b21.paint(P); u = b21.UNIT_NAME; rel = model(u, "B-21 Raider", P, img); old = Ini(B2); own = [k for k, v in old.s.items() if "Mesh" in v]; ini = Ini(B2); [ini.drop(k) for k in own]
    ini.s["FlightControls"] = {k: v for k, v in ini.s["FlightControls"].items() if k.startswith("ControlSurface")}
    weapons(ini, [(0, -.36, 10 - 9.1)], {"AntiShip": "fork_agm-158c-1|CSRL", "JASSM": "b-2_jassm|CSRL", "StrikePrecisionJDAMB": "b-2_gbu_31|CSRL", "StrikePrecisionMOP": "b-2_gbu-57"})
    common(ini, u, rel, P, (0, -3.0, -.9), None, 18.6); ini.set("Performance", WingSpan=46)
    ini.set("SensorSystem1", MountPosition=at(0, 1.1, 6.4)); ini.set("Colliders", clear=True, NumberOfColliders=3, Collider1="col_body", Collider2="col_wing_l", Collider3="col_wing_r"); ini.set("col_body", clear=True, Collider="Box", Position=at(0, 0, 0), Rotation="0,0,0", Scale=at(11, 2.4, 16))
    for n, k in (("l", -1), ("r", 1)): ini.set("col_wing_" + n, clear=True, Collider="Box", Position=at(k * 14, 0, -2.2), Rotation="0,%g,0" % (k * 33.5), Scale=at(20, .6, 4.6))
    ini.write(os.path.join(MOD, "aircraft", u + ".ini"), NOTE + "B-21 Raider: our own model on the flight, engines and sensors of the installed B-2 (3480965706). One bay with a drum of eight, half of what the B-2 carries.")
    animations(u, [("bay_door_r", 92), ("bay_door_l", -92)], [("nose_gear", -90, (0, -.55, 4.8), (0, .0, 4.9)), ("main_gear_r", -90, (4.4, -.4, -.9), (4.4, -.2, -.7)), ("main_gear_l", -90, (-4.4, -.4, -.9), (-4.4, -.2, -.7))]); picture(u, P, img, .48)
    if folder: look(P, img, folder + "/b21.png", ("hull_d1", "hull_d2"), ground=.48)


def make_b1b(folder):
    P = b1b.build(); img = b1b.paint(P); u = b1b.UNIT_NAME; Z = b1b.ZERO; rel = model(u, "B-1B Lancer", P, img); ini, us = Ini(TU), Ini(B2); [ini.drop(k) for k in [k for k, v in ini.s.items() if "Mesh" in v] + ["WeaponMagazineGSh-23L"]]
    ini.set("FlightControls", clear=True, NumberOfElevons=2, Elevon1_Model="Left_Stabilator", Elevon1_MinAngle=-20.0, Elevon1_MaxAngle=20.0, Elevon1_BaseAngle=0.0, Elevon1_RotationAxis="X", Elevon2_Model="Right_Stabilator", Elevon2_MinAngle=-20.0, Elevon2_MaxAngle=20.0, Elevon2_BaseAngle=0.0, Elevon2_RotationAxis="X")
    ini.set("WingSweep", SweepAngle1=0.0, SweepAngle2=10.0, SweepAngle3=52.5)
    for k in [k for k in ini.s if k.startswith("SensorSystem")]: ini.drop(k)
    ini.s["SensorSystems"] = dict(us.s["SensorSystems"]); [ini.s.__setitem__(k, dict(v)) for k, v in us.s.items() if k.startswith("SensorSystem") and k != "SensorSystems"]; ini.set("SensorSystem1", MountPosition=at(0, 1.6, Z - 6))
    ini.set("AerialRefueling", ReceiverSystems="Boom"); ini.set("General", Pilot="usn_pilot_a-7", PilotPositions="|".join(at(x, .8, Z - s) for x, s in ((-.45, 6.6), (.45, 6.6), (-.45, 8.2), (.45, 8.2)))); ini.s["WeaponMagazineChaff"] = dict(us.s["WeaponMagazineChaff"])
    weapons(ini, [(0, b1b.DRUM, Z - (a + b) / 2) for a, b in b1b.BAYS], {"AntiShip": "fork_agm-158c-1|CSRL", "JASSM": "b-2_jassm|CSRL", "StrikePrecisionJDAMB": "b-2_gbu_31|CSRL"})
    common(ini, u, rel, P, (0, -4.0, Z - 25.7), None, 44.4); ini.set("Performance", WingSpan=41.8); ini.set("Particles", ShotDownFireEffect=us.s["Particles"]["ShotDownFireEffect"])
    ini.set("Colliders", clear=True, NumberOfColliders=4, Collider1="coll_nose", Collider2="coll_hull", Collider3="coll_wing_l", Collider4="coll_wing_r"); ini.set("coll_nose", clear=True, Collider="Box", Position=at(0, .2, Z - 7), Rotation="0,0,0", Scale=at(2.4, 2.8, 13)); ini.set("coll_hull", clear=True, Collider="Box", Position=at(0, 0, Z - 28), Rotation="0,0,0", Scale=at(8, 3.2, 28))
    for n, k in (("l", -1), ("r", 1)): ini.set("coll_wing_" + n, clear=True, Collider="Box", Position=at(k * 12, -.6, Z - 26), Rotation="0,%g,0" % (k * 20), Scale=at(18, .7, 5))
    ini.write(os.path.join(MOD, "aircraft", u + ".ini"), NOTE + "B-1B Lancer: our own model. Flight, engines and swing wing are those of the base game's Tu-22M2, the nearest bomber the game has; the sensors are the installed B-2's. Three bays with a drum of eight each: 24 LRASM, 24 JASSM or 24 JDAM.")
    animations(u, [("Bay_Door_%d%s" % (i, n), 92 * k) for i in (1, 2, 3) for n, k in (("r", 1), ("l", -1))], b1b.LEGS); picture(u, P, img)
    if folder: hide = ("hull_d1", "hull_d2"); look(P, img, folder + "/b1b.png", hide); look(P, img, folder + "/b1b_swept.png", hide + ("Nose_Gear", "Right_Gear", "Left_Gear"), {"Right_Wing": 52.5, "Left_Wing": -52.5})


def picture(u, P, img, ground=.26):
    tex = np.asarray(img)[..., :3]; g = []
    for k, p in P.items():
        if k in ("hull_d1", "hull_d2") or "gear" in k.lower(): continue
        g.append(p.m.moved(np.array((p.pivot[0], p.pivot[1], p.zero - p.pivot[2]))).group(tex))
    render.render(g, 90, 0, 1000, ss=3, exposure=1.2 if ground < .3 else 1.05, ground=ground).save(os.path.join(MOD, "ui", "profiles", u + ".png"), optimize=True)


if __name__ == "__main__":
    a = sys.argv[1:]; folder = a[a.index("look") + 1] if "look" in a else None; want = [k for k in a if k in ("b21", "b1b")] or ["b21", "b1b"]
    for k in want: globals()["make_" + k](folder); print(k, "done")
