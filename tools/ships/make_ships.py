"""Builds our own ships into mod\\: python make_ships.py [independence] [ffx] [america] [san_antonio] [freedom]   (no names = all)

Independence-class LCS and the US FF(X): own hulls (designs.py) with weapons, sensors and effects of the installed Euromod LCS, so nothing there is new to the game.
America class (lha.py): own hull and island on the Euromod Wasp's deck plan and weapons. Freedom LCS: a "Laser" loadout, the HELIOS that USS Preble carries.
"""
import os, sys, math
import numpy as np
from PIL import Image, ImageDraw, ImageFont
import shipkit as S, designs, render
from shipkit import Ini, at, MOD, UNIT
WS = "D:/SteamLibrary/steamapps/workshop/content/1286220/"; EU = WS + "3390330875/"; WEAP = WS + "3629144864/assets/europack/models/weapons.obj"; LCS = EU + "ships/usn_lcs_freedom/usn_lcs_freedom.obj"
PACK = dict(ResourcesMeshFolder="assets/europack/models/", RootMesh="weapons.obj")
FREE = dict(ResourcesMeshFolder="ships/usn_lcs_freedom/", RootMesh="usn_lcs_freedom.obj", ResourcesMaterialFolder="ships/usn_lcs_freedom/")
MADE = "Pacific 2027 add-on. Written by tools/ships/make_ships.py: change it there, not here."


def common(ini, unit, title, spec):
    """what both ships share: our model, the 57 mm gun, radars, flags"""
    rel = "assets/models/ships/%s/" % unit
    keep = {k: v for k, v in ini.s.items()}
    ini.set("General", Length=spec["length"], Beam=spec["beam"])
    ini.set("Physics", Displacement=spec["tons"], MaxForwardVelocity=spec["knots"], RudderTurnRate=spec["turn"])
    ini.set("Models", clear=True, ResourcesFolder=rel, ResourcesRoot=unit + ".obj", ResourcesMesh="hull", ResourcesMaterialFolder=rel, ResourcesMaterial=unit + "_mat.ini", AssetBundleMeshes=rel, AssetBundleMeshHullCollider="collider_hull")
    own = dict(ResourcesMaterialFolder=rel, Material=unit + "_mat.ini"); sub = []
    def add(name, **kv): ini.set(name, clear=True, **kv); sub.append(name)
    for n in list(ini.s):                                                      # the old hull's parts go, the shared weapon parts stay
        if "Mesh" in ini.s[n] and not n.startswith(("SeaRAM", "NSM_")): ini.drop(n)
    add("Superstructure", Mesh="superstructure", **own); add("Railings", Mesh="railings", ResourcesMaterialFolder=rel, Material=unit + "_rail_mat.ini", CastShadows="False"); add("Nets", Mesh="nets", ResourcesMaterialFolder=rel, Material=unit + "_net_mat.ini", CastShadows="False")
    add("Hullnumber", Mesh="hullnumber", ResourcesMaterialFolder="ships/materials/hullnumbers", Material="hullnumber")
    add(spec["door"], Mesh="hangar_door", Position=at(*spec["door_at"]), Rotation="0,0,0", **own)
    g = spec["gun"]
    add("bofors57_mk3_mount", Mesh="usn_parts_bofors57_mk3_mount", Material="usn_lcs_freedom_bofors57_mat.ini", Position=at(0, g[0], g[1]), **FREE)
    add("bofors57_mk3_gunhouse", Mesh="usn_parts_bofors57_mk3_gunhouse", Material="usn_lcs_freedom_bofors57_mat.ini", Position=at(0, g[0] + 0.63, g[1]), **FREE)
    add("bofors57_mk3_barrel", Mesh="usn_parts_bofors57_mk3_barrel", Material="usn_lcs_freedom_bofors57_mat.ini", Position="0,0.02,0", Parent="bofors57_mk3_gunhouse", **FREE)
    add("radar_antenna", Mesh="usn_parts_trs3D_antenna", Material="usn_lcs_freedom_trs3d_mat.ini", Position=at(*spec["radar"]), **FREE)
    add("navradar1", Mesh="usn_lcs_freedom_navradar1", Material="usn_lcs_freedom_default_mat.ini", Position=at(*spec["nav"]), **FREE); add("navradar2", Mesh="usn_lcs_freedom_navradar2", Material="usn_lcs_freedom_default_mat.ini", Position=at(*spec["nav2"]), **FREE)
    f = spec["flag"]; add("Flag1", Mesh="animatedflag", ResourcesMeshFolder="ships/usn_lcs_freedom/", RootMesh="usn_lcs_freedom.obj", ResourcesMaterialFolder="ships/materials/", Material="flag_us", Position=at(f[0], f[1] - 0.387 * 70, f[2] - 0.063 * 70))
    # sensors: as fitted, no towed array
    for k in ("SensorSystem6",): ini.drop(k)
    ini.s["SensorSystem6"] = ini.s.pop("SensorSystem7"); ini.s["SensorSystem7"] = ini.s.pop("SensorSystem8"); ini.set("SensorSystems", clear=True, NumberOfSensorSystems=7)
    e = spec["eyes"]
    ini.set("SensorSystem1", MountPosition=at(*e)); ini.set("SensorSystem2", MountPosition=at(e[0], e[1] + 1.5, e[2])); ini.set("SensorSystem5", SystemName="eu_SeaGiraffe_AMB_3D", Mount="radar_antenna", Collider="coll_radar")
    ini.set("SensorSystem6", MountPosition=at(*spec["esm"])); ini.set("SensorSystem7", MountPosition=at(*spec["esm"]))
    # deck and hangar
    d = spec["deck"]; ini.set("Elevator1", SpawnPosition=at(*d["in"]), RidePosition=at(*d["out"])); ini.set("LaunchPoint1", Position=at(*d["spot"])); ini.set("RecoveryPoint1", Position=at(*d["spot"]))
    ini.set("Animations", clear=True, NumberOfAnimationReferences=3, AnimationFile_1=spec["ram_anim"], AnimationFile_2="eu_animations_NSM", AnimationFile_3="animations_p27_ships")
    for n in ("module_hellfire", "module_mk70", "module_sonar"):
        if n in spec["modules"]: add(n, Mesh=n, **own)
    # effects at our bow and stern
    b, s_ = spec["bow"], spec["stern"]; ini.set("Particles", BowWavePosition=at(0, 0, b), PropWashPosition=at(0, -3.0, s_)); ini.set("Foam", HullFoamPosition=at(0, 0, b - 22), SternFoamPosition=at(0, 0, s_), HullFoamSize=spec["foam"], SternFoamSize=round(spec["foam"] * 0.75, 3))
    ini.set("Compartments", clear=True, Compartment1FirePosition=at(0, 6, 45), Compartment2FirePosition=at(0, 13, 2), Compartment3FirePosition=at(0, 5, -52))
    # hit boxes
    for n in [k for k in ini.s if k.startswith("coll_")]: ini.drop(n)
    boxes = spec["boxes"]; ini.set("Colliders", clear=True, UseKinematicCollision="True", NumberOfMeshColliders=2, NumberOfColliders=len(boxes), MeshCollider1="coll_hull", MeshCollider2="coll_ss", **{"Collider%d" % (i + 1): n for i, n in enumerate(boxes)})
    ini.set("coll_hull", clear=True, Collider="collider_hull"); ini.set("coll_ss", clear=True, Collider="collider_ss")
    for n, (p, z) in boxes.items(): ini.set(n, clear=True, Collider="Box", Position=at(*p), Rotation="0,0,0", Scale=at(*z))
    ini.set("MainPowerSystem", Collider="coll_engineroom")
    for k in ("RudderSystem1", "RudderSystem2"): ini.set(k, Collider="coll_steering")
    ini.drop("Measured"); ini.s["NoisemakerMagazine"] = keep["NoisemakerMagazine"]; ini.set("WeaponSystem5", Container1_Position=at(*spec["noise"]))
    return add, sub


def quad(ini, add, k, pos, yaw, arcs, number, suffix, box, donor):
    """one box of four Naval Strike Missiles; donor = the LCS's launcher 1 as read from the file"""
    names = ["NSM_quad_launcher_%d" % k] + ["NSM_%d_hatch_%s" % (k, h) for h in ("L1", "L2", "R1", "R2")]
    for n in names:
        kv = dict(donor[n.replace("launcher_%d" % k, "launcher_1").replace("NSM_%d_" % k, "NSM_1_")])
        if "Parent" in kv: kv["Parent"] = names[0]
        else: kv.update(Position=at(*pos), Rotation="0,%g,0" % yaw)
        add(n, **kv)
    w = {a: b.replace("NSM_1_", "NSM_%d_" % k) for a, b in donor["WeaponSystem10AntiShip"].items()}
    # the opening movements exist for two launchers a ship: the third and fourth open without one
    if k > 2: w = {a: b for a, b in w.items() if "Animation" not in a}
    w.update(Mount=names[0], PreferredArcs=arcs, Collider=box, AssociatedSensors="SensorSystem3,SensorSystem4,SensorSystem5,SensorSystem6"); ini.set("WeaponSystem%d%s" % (number, suffix), clear=True, **w); return names


def hellfires(ini, number, suffix, spots, box, magazine="WeaponMagazine_Hellfire"):
    """24 Hellfires fired straight up out of the module; spots = where each missile stands, in metres"""
    kv = dict(Type="Missile", SystemName="eu_lmvls", AssociatedSensors="SensorSystem2,SensorSystem3,SensorSystem4,SensorSystem5", Mount="Dummy", IsMountRotatable="False", NumberOfContainers=len(spots), NumberOfHatchesPerContainer=0)
    for i, p in enumerate(spots, 1): kv.update({"Container%d" % i: "Dummy", "Container%d_Position" % i: at(*p), "Container%d_Rotation" % i: "-90,0,0"})
    kv.update(AreContainersRotatable="False", FiringArcs="-180,180", ElevationArc="0,90", AssociatedMagazine=magazine, PreloadAmmunition="True", DelayBetweenLaunches=2, WorksStandalone="True", Collider=box)
    mag = dict(NumberOfAmmunitionTypes=1, Ammunition1="usn_agm-114l_vls", Ammunition1_Count=len(spots), ModuleType="SmallMagazine", Collider=box)
    if ini is not None: ini.set("WeaponSystem%d%s" % (number, suffix), clear=True, **kv); ini.set(magazine, clear=True, **mag)
    return kv, mag


TYPHON = "assets/models/land_units/usa_typhon_tel/"
def mk70(ini, add, k, hinge, yaw, number, suffix, box):
    """a four-cell container launcher (Mk 70) lying across the deck: the box of the Typhon truck, raised about its end before it fires; the first holds four SM-6, the second four Tomahawks (one kind a launcher, or the campaign does not count them)"""
    kit = dict(ResourcesMeshFolder=TYPHON, RootMesh="usa_typhon_tel.obj", ResourcesMaterialFolder=TYPHON, Material="usa_typhon_tel_mat.ini"); a, b = "P27_Mk70_%d" % k, "P27_Mk70_rail_%d" % k
    add(a, Mesh="Launcher", Position=at(*hinge), Rotation="0,%g,0" % yaw, **kit); add(b, Mesh="Rail", Parent=a, Position="0,0,0", Rotation="0,0,0", **kit)
    kv = dict(Type="Missile", SystemName="Typhon_Mk41", AssociatedSensors="SensorSystem5,SensorSystem6,SensorSystem10,SensorSystem11", OpenSystemAnimation="P27_Mk70_Up_%d" % k, CloseSystemAnimation="P27_Mk70_Down_%d" % k, Mount="Dummy", IsMountRotatable="False", ContainerBase=b, AreContainersRotatable="False", NumberOfContainers=4)
    for i, (x, y) in enumerate(((0.00781, 0.02556), (-0.00781, 0.02556), (0.00781, 0.00994), (-0.00781, 0.00994)), 1): kv.update({"Container%d" % i: "Dummy", "Container%d_Position" % i: "%g,%g,0.1065" % (x, y), "Container%d_Rotation" % i: "0,0,0"})
    kv.update(Ammunition=("usn_rim-174b", "usn_rgm-109e5a")[k - 1], ElevationArc="0,0", RestAngles="0,0", FiringArcs="-180,180", DisplayWeaponsOnSystem="False", SharedLaunchInterval=5, Collider=box, VIDIncrease=20); ini.set("WeaponSystem%d%s" % (number, suffix), clear=True, **kv); return [a, b]


def towed(unit, ini, add, first, body, body_line, array_line, box):
    """the anti-submarine module as the Constellation has it: the CAPTAS-4 body on a cable and the TB-37 array, numbered from first"""
    con = Ini(EU + "vessels/usn_ffg_constellation.ini").s; a, b = dict(con["SensorSystem5"]), dict(con["SensorSystem6"]); assert a["SystemName"] == "eu_CAPTAS-4" and b["SystemName"] == "eu_TB-37A"
    for k in ("DeploySystemAnimation", "RetractSystemAnimation"): a.pop(k, None)
    a.update(AttachmentPointPosition=at(*body_line), Collider=box, Mount="P27_captas"); b.update(AttachmentPointPosition=at(*array_line), Collider=box)
    ini.s["SensorSystem%d" % first] = a; ini.s["SensorSystem%d" % (first + 1)] = b
    add("P27_captas", Mesh="sonar_fish", ResourcesMaterialFolder="assets/models/ships/%s/" % unit, Material=unit + "_mat.ini", Position=at(*body)); return ["P27_captas"]


def rhib(add, name, x, y, z):
    """a boat from the Freedom's model, whose own place on that ship is (-6.25, 6.7, 4.85)"""
    add(name, Mesh="usn_parts_rhib", Material="usn_lcs_freedom_rhib_mat.ini", Position=at(x + 6.25, y - 6.7, z - 4.85), **FREE)


def gun30(ini, add, k, pos, yaw, arcs, rest, number, box):
    m = dict(ResourcesMaterialFolder="assets/europack/materials/Mk38_Mod4/", Material="Mk38_Mod4_mat.ini", **PACK)
    add("Mk38_mount_%d" % k, Mesh="eu_Mk38_Mod4_base", Position=at(*pos), Rotation="0,%g,0" % yaw, **m); add("Mk38_turret_%d" % k, Mesh="eu_Mk38_Mod4_turret", Parent="Mk38_mount_%d" % k, **m); add("Mk38_gun_%d" % k, Mesh="eu_Mk38_Mod4_gun", Parent="Mk38_turret_%d" % k, Position="0.000144,0.022305,-0.004982", **m)
    ini.set("WeaponSystem%d" % number, clear=True, Type="CIWS", SystemName="eu_Mk38_Mod4", Sensors="eu_IRST", Mount="Mk38_turret_%d" % k, IsMountRotatable="True", ContainerBase="Mk38_gun_%d" % k, Gun="Mk38_gun_%d" % k, AreContainersRotatable="True", FiringArcs=arcs, ElevationArc="-15,60", RestAngles=rest, AssociatedMagazine="WeaponMagazine_MK46", WorksStandalone="True", VIDIncrease=4, Collider=box)


def finish(ini, sub, unit, title, parts, img, note):
    ini.set("Submodels", clear=True, **{"SubModel%d" % (i + 1): n for i, n in enumerate(sub)})
    folder = os.path.join(MOD, "assets", "models", "ships", unit); S.materials(folder, "assets/models/ships/%s/" % unit, unit, img)
    S.write_obj(os.path.join(folder, unit + ".obj"), title, list(parts.items())); ini.write(os.path.join(MOD, "vessels", unit + ".ini"), MADE + "\n" + note)


def variants(unit, ships, folder, group="", ref=True):
    out = ["# " + MADE, "[General]", "HullnumberReference=Hullnumber", "EmblemReference=Emblem", "NationFlagReference=Flag1", "NumberOfVariants=%d" % len(ships), ""]
    for i, (_, tex, date) in enumerate([ships[0]] + ships):
        out += ["[%s]" % ("Default" if i == 0 else "Variant%d" % i), "ResourcesHullnumberFolder=" + folder, "HullnumberTexture=" + tex, "ResourcesFlagFolder=ships/materials/textures/", "FlagTexture=flag_us", "Nation=US", "ServiceDate=" + date, ""] + ([group, ""] if group else [])
    open(os.path.join(MOD, "vessels", unit + "_variants.ini"), "w", newline="\r\n").write("\n".join(out))


def picture(unit, parts, img, guns):
    tex = np.asarray(img); spec = lambda *k: [parts[n].group(tex) for n in k]
    loaded = {}
    def part(obj, name, pos, yaw=0, tex=(126, 130, 132)):
        if obj not in loaded: loaded[obj] = render.load_obj(obj)
        V, VT, VN, O = loaded[obj]; return S.placed((V * UNIT, VT, VN, O[name]), pos, yaw, tex)
    g = spec("hull", "superstructure") + [part(*a) for a in guns]
    side = render.render(g, 90, 0, 1400, ss=3, exposure=1.18); side.save(os.path.join(MOD, "ui", "profiles", unit + ".png"), optimize=True)
    top = render.render(g, 90, 89.9, 1400, ss=2, exposure=1.05).rotate(0, expand=True); os.makedirs(os.path.join(MOD, "ui", "plans"), exist_ok=True)
    # the game's plan pictures are upright, bow at the top
    if top.width > top.height: top = top.rotate(90, expand=True)
    top.resize((512, round(top.height * 512 / top.width))).save(os.path.join(MOD, "ui", "plans", unit + ".png"), optimize=True)
    return g


def weapons_reset(ini, first): 
    """the donor's guns, chaff and noisemaker in the order wanted; first = numbers kept"""
    old = {k: v for k, v in ini.s.items() if k.startswith("WeaponSystem")}
    for k in list(old):
        if k != "WeaponSystems": ini.drop(k)
    for new, k in enumerate(first, 1): ini.s["WeaponSystem%d" % new] = old["WeaponSystem%d" % k]
    return old


CHAFF = (6, 7, 8, 9)
def independence():
    unit = "usn_lcs_independence"; parts, img = designs.independence(); ini = Ini(EU + "vessels/usn_lcs_freedom_suw_late.ini"); donor = {k: dict(v) for k, v in ini.s.items()}
    boxes = {"coll_engineroom": ((0, 0, -20), (10, 6, 34)), "coll_steering": ((0, -0.5, -57), (9, 3, 6)), "coll_navradar1": ((0, 18, 13.4), (2, 1, 1)), "coll_navradar2": ((0, 32.6, 4.7), (2, 1, 2)), "coll_radar": ((0, 23, 5.6), (4, 5, 4)), "coll_esm_1": ((0, 19, 3), (8, 3, 8)), "coll_gun_fwd": ((0, 9.2, 42), (4, 3, 4)),
             "coll_ciws_aft": ((0, 19, -13.2), (3.4, 3.6, 3.4)), "coll_mk46_1": ((-6.5, 17.4, -9), (2.6, 2.4, 2.6)), "coll_mk46_2": ((6.5, 17.4, -9), (2.6, 2.4, 2.6)), "coll_mk141_port": ((-1.8, 10, 32), (5, 3, 3)), "coll_mk141_starboard": ((1.8, 10, 27.6), (5, 3, 3)), "coll_hellfire": ((0, 8.4, 23), (4.6, 1.6, 3))}
    add, sub = common(ini, unit, "Independence", dict(length=127, beam=31.6, tons=3100, knots=44, turn=7.5, door="P27_Hangar_Door_LCS", door_at=(3.35, 15.0, -19), gun=(7.85, 42), radar=(0, 22.0, 5.6), nav=(0, 18.05, 13.4), nav2=(0, 32.6, 5.0), flag=(0.0, 29.3, 3.4), eyes=(0, 15.5, 16), esm=(0, 19.5, 6),
                 deck={"in": (3.35, 9.65, -10), "out": (3.35, 9.65, -27), "spot": (0, 9.65, -38.5)}, ram_anim="eu_animations_SeaRAM", bow=58, stern=-61, foam=0.42, boxes=boxes, noise=(-9, 7, -61), modules=("module_hellfire",)))
    ini.set("FlightDeck", AircraftCapacity=3); ini.set("AirGroup", **{"usn_mh-60r_p2": "Default,1", "usn_mq-8b": "Squadron1,2"})   # some ships carry one MQ-8C instead of the two MQ-8Bs: "airWings" in campaign.json
    old = weapons_reset(ini, (1, 2)); ini.set("WeaponSystem2", AssociatedSensors="SensorSystem2,SensorSystem3,SensorSystem4,SensorSystem5")
    gun30(ini, add, 1, (-6.5, 16.5, -9), -90, "-175,-5", -90, 3, "coll_mk46_1"); gun30(ini, add, 2, (6.5, 16.5, -9), 90, "5,175", 90, 4, "coll_mk46_2")
    for i, k in enumerate((5,) + CHAFF): ini.s["WeaponSystem%d" % (5 + i)] = old["WeaponSystem%d" % k]
    ini.set("WeaponSystem5", Container1_Position=at(-9, 7, -61))
    a = quad(ini, add, 1, (-1.8, 8.4, 32), 25, "180,360", 10, "AntiShip", "coll_mk141_port", donor); b = quad(ini, add, 2, (1.8, 8.4, 27.6), 155, "1,179", 11, "AntiShip", "coll_mk141_starboard", donor)
    ini.set("WeaponSystems", clear=True, NumberOfWeaponSystems=12, AvailableLoadouts="Default,AntiShip,ASW", Default_SubModelsToHide=",".join(a + b), ASW_SubModelsToHide="module_hellfire", Default_SensorsToRemove="8,9", AntiShip_SensorsToRemove="8,9", ASW_SensorsToRemove="")
    towed(unit, ini, add, 8, (3.0, 6.2, -52.0), (3.0, 4.2, -61.5), (-3.0, 4.2, -61.5), "coll_steering"); ini.set("SensorSystems", NumberOfSensorSystems=9)   # both stay in the mission bay and go out through the stern door
    for k in (10, 11): ini.s["WeaponSystem%dASW" % k] = dict(ini.s["WeaponSystem%dAntiShip" % k])
    for f in ("Default", "AntiShip"): hellfires(ini, 12, f, [((i - 2.5) * 0.70, 7.9, 23.0 + (j - 1.5) * 0.66) for j in range(4) for i in range(6)], "coll_hellfire")
    for n in [k for k in donor if k.startswith("SeaRAM")]: sub.append(n)
    ini.set("SeaRAM_mount_aft", Position=at(0, 16.9, -13.2)); ini.set("ControlSystem", ModuleType="CIC")
    finish(ini, sub, unit, "Independence-class LCS", parts, img, "Independence-class littoral combat ship, surface warfare fit: 57 mm gun, SeaRAM, two 30 mm guns, 24 Hellfires in a vertical launcher, Sea Giraffe radar, an MH-60R and two MQ-8B Fire Scouts; the AntiShip loadout adds eight Naval Strike Missiles, the ASW loadout has them and a towed sonar in place of the Hellfires.")
    names = [(6, "Jackson", "2015|"), (8, "Montgomery", "2016|"), (10, "Gabrielle Giffords", "2017|"), (12, "Omaha", "2018|"), (14, "Manchester", "2018|"), (16, "Tulsa", "2019|"), (18, "Charleston", "2019|"), (20, "Cincinnati", "2019|"), (22, "Kansas City", "2020|"), (24, "Oakland", "2021|"),
             (26, "Mobile", "2021|"), (28, "Savannah", "2022|"), (30, "Canberra", "2023|"), (32, "Santa Barbara", "2023|"), (34, "Augusta", "2023|"), (36, "Kingsville", "2024|"), (38, "Pierre", "2025|")]
    f = "assets/models/ships/%s/numbers/" % unit; os.makedirs(os.path.join(MOD, f), exist_ok=True)
    for n, _, _ in names: S.digits(str(n), 128).save(os.path.join(MOD, f, "lcs-%d.png" % n))
    variants(unit, [("LCS-%d %s,%s" % (n, w, w), "lcs-%d.png" % n, d) for n, w, d in names], f)
    g = picture(unit, parts, img, [(LCS, "usn_parts_bofors57_mk3_gunhouse", (0, 8.48, 42)), (LCS, "usn_parts_bofors57_mk3_barrel", (0, 9.88, 42)), (WEAP, "eu_CIWS_mount_high", (0, 16.9, -13.2)), (WEAP, "eu_CIWS_base", (0, 18.23, -13.2)), (WEAP, "eu_searam", (0, 19.84, -13.2), 180, (205, 205, 202)),
                                   (WEAP, "eu_Mk38_Mod4_base", (6.5, 16.5, -9), 90), (WEAP, "eu_Mk38_Mod4_turret", (6.5, 16.5, -9), 90), (WEAP, "eu_Mk38_Mod4_base", (-6.5, 16.5, -9), -90), (WEAP, "eu_Mk38_Mod4_turret", (-6.5, 16.5, -9), -90), (WEAP, "eu_NSM_quad_launcher_v2", (-1.8, 8.4, 32), 25), (WEAP, "eu_NSM_quad_launcher_v2", (1.8, 8.4, 27.6), 155)])
    return unit, ["Type=LCS,Littoral Combat Ship", "Default=Independence-class,Independence", "DefaultDescription=The Independence class is the trimaran half of the US Navy's littoral combat ships: an aluminium hull with two outriggers, a very large flight deck and hangar, and high speed. Ships of the class work out of Singapore and San Diego. The missile module can be swapped for a towed sonar. With Naval Strike Missiles aboard it is a small but useful anti-ship ship; its air defence covers itself only."] + ["Variant%d=LCS-%d %s,%s" % (i, n, w, w) for i, (n, w, _) in enumerate(names, 1)]


def ffx():
    unit = "usn_ffx"; parts, img = designs.ffx(); ini = Ini(EU + "vessels/usn_lcs_freedom_suw_late.ini"); donor = {k: dict(v) for k, v in ini.s.items()}; wasp = Ini(EU + "vessels/usn_lhd_wasp.ini").s
    boxes = {"coll_engineroom": ((0, 0, -4), (12, 8, 32)), "coll_steering": ((0, -2, -57), (9, 3, 6)), "coll_navradar1": ((0, 19.6, 22.2), (2, 1, 1)), "coll_navradar2": ((0, 28.4, 6.8), (2, 1, 2)), "coll_radar": ((0, 32.1, 5.2), (3, 2, 3)), "coll_esm_1": ((0, 21.5, 6), (6, 4, 4)), "coll_gun_fwd": ((0, 8.8, 35.8), (4, 3, 4)),
             "coll_ram_front": ((0, 15.6, -21.8), (3.4, 3.6, 3.4)), "coll_mk46_1": ((0, 14.4, -17.2), (2.6, 2.4, 2.6)), "coll_nsm_1": ((-3.3, 6.0, -54.6), (5, 3.6, 3)), "coll_nsm_2": ((3.3, 6.0, -54.6), (5, 3.6, 3)), "coll_nsm_3": ((-3.3, 6.0, -59.6), (5, 3.6, 3)), "coll_nsm_4": ((3.3, 6.0, -59.6), (5, 3.6, 3))}
    add, sub = common(ini, unit, "FF(X)", dict(length=128, beam=16.5, tons=4750, knots=28, turn=5, door="P27_Hangar_Door_FFX", door_at=(0, 11.5, -26.5), gun=(7.35, 35.8), radar=(0, 31.5, 5.2), nav=(0, 20.25, 22.2), nav2=(0, 28.65, 6.8), flag=(0, 33.0, 3.2), eyes=(0, 16.4, 25.6), esm=(0, 22, 6.4),
                 deck={"in": (0, 6.35, -18.5), "out": (0, 6.35, -30.5), "spot": (0, 6.35, -38.8)}, ram_anim="eu_animations_mk49", bow=56.5, stern=-62, foam=0.36, boxes=boxes, noise=(-5, 5, -62), modules=("module_hellfire", "module_mk70", "module_sonar")))
    ini.set("SensorData", RCS=700, BladesCount=5, PropellerType="Skewback"); ini.set("MainPowerSystem", HorsePower=49000); ini.set("AI", UnitCostValue=7500, UnitScoreValue=8)
    old = weapons_reset(ini, ()); ini.s["WeaponSystem1"] = dict(wasp["WeaponSystem5"]); ini.set("WeaponSystem1", FiringArcs="20,340", RestAngles="180,-25", AssociatedSensors="SensorSystem2,SensorSystem3,SensorSystem4,SensorSystem5,SensorSystem6")
    for n in [k for k in donor if k.startswith("SeaRAM")]: ini.drop(n)
    for n in [k for k in wasp if k in ("eu_ram_mount_front", "eu_ram_base_front", "eu_ram_launcher_front") or k.startswith("RAM_1_hatch")]: add(n, **wasp[n])
    for n in ("eu_ram_mount_front", "eu_ram_base_front"): ini.set(n, Position=at(0, 14.38, -21.8))
    ini.s["WeaponSystem2"] = old["WeaponSystem2"]; ini.set("WeaponSystem2", AssociatedSensors="SensorSystem2,SensorSystem3,SensorSystem4,SensorSystem5"); gun30(ini, add, 1, (0, 13.4, -17.2), 180, "30,330", 180, 3, "coll_mk46_1")
    for i, k in enumerate((5,) + CHAFF): ini.s["WeaponSystem%d" % (4 + i)] = old["WeaponSystem%d" % k]
    ini.drop("WeaponSystem5_"); ini.set("WeaponSystem4", Container1_Position=at(-5, 3.6, -62))
    if "Container1_Position" in ini.s["WeaponSystem5"]: ini.s["WeaponSystem5"].pop("Container1_Position")
    nsm = []
    for k, (x, z) in enumerate(((-3.3, -54.6), (3.3, -54.6), (-3.3, -59.6), (3.3, -59.6)), 1):
        q = quad(ini, add, k, (x, 4.27, z), 0 if x < 0 else 180, "180,360" if x < 0 else "1,179", 8 + k, "Default", "coll_nsm_%d" % k, donor); nsm += [q]
        if k < 3: ini.s["WeaponSystem%dASW" % (8 + k)] = dict(ini.s["WeaponSystem%dDefault" % (8 + k)])
    for k, x in enumerate((-3.3, 3.3)): hellfires(ini, 9 + k, "Hellfire", [(x + (i - 2.5) * 0.70, 3.65, -57.1 + (j - 1.5) * 0.66) for j in range(4) for i in range(6)], "coll_nsm_%d" % (k + 1), "WeaponMagazine_Hellfire%s" % ("" if k == 0 else "2"))
    tubes = mk70(ini, add, 1, (-4.4, 4.35, -54.6), 90, 9, "Mk70", "coll_nsm_1") + mk70(ini, add, 2, (4.4, 4.35, -60.0), -90, 10, "Mk70", "coll_nsm_4")
    fish = towed(unit, ini, add, 8, (2.5, 5.0, -61.2), (2.5, 4.9, -63.9), (-3.6, 4.4, -63.9), "coll_steering")
    for i, n in ((10, "Typhon_StrikeLink"), (11, "Typhon_AirLink")): ini.set("SensorSystem%d" % i, clear=True, Type="Radar", SystemName=n, Mount="Dummy", MountPosition=at(0, 22, 6), Collider="coll_esm_1", ModuleType="Sensor")
    ini.set("SensorSystems", NumberOfSensorSystems=11); every = sum(nsm, []); mods = {"Hellfire": ["module_hellfire"], "Mk70": ["module_mk70"] + tubes, "ASW": ["module_sonar"] + fish}; fits = {}
    for f in ("Default", "Hellfire", "Mk70", "ASW"): fits[f + "_SubModelsToHide"] = ",".join({"Default": [], "ASW": nsm[2] + nsm[3]}.get(f, every) + [n for m, l in mods.items() if m != f for n in l]); fits[f + "_SensorsToRemove"] = {"ASW": "10,11", "Mk70": "8,9"}.get(f, "8,9,10,11")
    rhib(add, "rhib_port", -5.9, 8.45, -3.6); rhib(add, "rhib_starboard", 5.9, 8.45, -3.6)
    ini.set("WeaponSystems", clear=True, NumberOfWeaponSystems=12, AvailableLoadouts="Default,Hellfire,Mk70,ASW", **fits); ini.set("WeaponMagazine_RAM", clear=True, NumberOfAmmunitionTypes=1, Ammunition1="usn_rim-116c", Ammunition1_Count=42, ModuleType="SmallMagazine", Collider="coll_ram_front")
    finish(ini, sub, unit, "FF(X)", parts, img, "US Navy FF(X), Flight I as announced: Legend-class cutter hull and layout, 57 mm gun, 21-round RAM launcher, one 30 mm gun, sixteen Naval Strike Missiles aft, Sea Giraffe radar, one MH-60R; no vertical launchers and no sonar of its own. In place of the missiles aft: 48 Hellfires, two Mk 70 container launchers, or a towed sonar and eight Naval Strike Missiles. The first ship is due in 2028: here she is early.")
    f = "assets/models/ships/%s/numbers/" % unit; os.makedirs(os.path.join(MOD, f), exist_ok=True); names = [(k, "FF(X) hull %d" % k) for k in range(1, 3)]
    for n, _ in names: S.digits(str(n), 128).save(os.path.join(MOD, f, "ff-%d.png" % n))
    variants(unit, [(w, "ff-%d.png" % n, "2027|") for n, w in names], f)
    picture(unit, parts, img, [(LCS, "usn_parts_bofors57_mk3_gunhouse", (0, 7.98, 35.8)), (LCS, "usn_parts_bofors57_mk3_barrel", (0, 9.38, 35.8)), (LCS, "usn_parts_trs3D_antenna", (0, 31.5, 5.2), 90), (WEAP, "eu_ram_mount_front", (0, 14.38, -21.8)), (WEAP, "eu_ram_base_front", (0, 14.38, -21.8), 180), (WEAP, "eu_ram_launcher_front", (0, 16.62, -21.8), 180),
                               (WEAP, "eu_Mk38_Mod4_base", (0, 13.4, -17.2), 180), (WEAP, "eu_Mk38_Mod4_turret", (0, 13.4, -17.2), 180), (LCS, "usn_parts_rhib", (0.35, 1.75, -8.45)), (LCS, "usn_parts_rhib", (12.15, 1.75, -8.45))] + [(WEAP, "eu_NSM_quad_launcher_v2", (x, 4.27, z), 0 if x < 0 else 180) for x in (-3.3, 3.3) for z in (-54.6, -59.6)])
    return unit, ["Type=FF,Frigate", "Default=FF(X),FF(X)", "DefaultDescription=The FF(X) is the US Navy's next small frigate, ordered after the Constellation class was cut short and based on the Coast Guard's Legend-class cutter. Flight I carries a 57 mm gun, a RAM launcher, a 30 mm gun and up to sixteen Naval Strike Missiles aft, with no vertical launchers and no sonar. The stern is left open for modules: here 48 Hellfires, two containers with SM-6 and Tomahawk, or a towed sonar. The first ship is due in 2028; in this campaign the yard delivers early."] + ["Variant%d=%s,%s" % (i, w, w) for i, (_, w) in enumerate(names, 1)]


def installed_parts():
    GAME = "D:/SteamLibrary/steamapps/common/Sea Power/Sea Power_Data/StreamingAssets/original/"; seen = {}
    def part(kv, pos, yaw):
        """a weapon or radar as the ship file names it, for our picture; parts packed inside the game itself are left out"""
        for root in (EU, WS + "3629144864/", GAME):
            p = root + kv.get("ResourcesMeshFolder", "") + kv.get("RootMesh", "").replace(".obj", "") + ".obj"
            if os.path.exists(p):
                if p not in seen: seen[p] = render.load_obj(p)
                V, VT, VN, O = seen[p]
                return S.placed((V * UNIT, VT, VN, O[kv["Mesh"]]), tuple(pos), yaw, (124, 127, 129)) if kv.get("Mesh") in O else None
    return part


def america():
    unit = "usn_lha_america"; names = [(6, "America", "2014|"), (7, "Tripoli", "2020|"), (8, "Bougainville", "2026|"), (9, "Fallujah", "2027|"), (10, "Helmand Province", "2027|")]
    import lha
    group = lha.build(MADE, variants, installed_parts())
    f = "assets/models/ships/usn_lha_america/numbers/"; os.makedirs(os.path.join(MOD, f), exist_ok=True)
    def fit(im, text, box, colour, shadow=0):
        for name in ("bahnschrift.ttf",): font = ImageFont.truetype(name, 260)
        font.set_variation_by_name("Bold"); b = font.getbbox(text); t = Image.new("L", (b[2] - b[0], b[3] - b[1])); ImageDraw.Draw(t).text((-b[0], -b[1]), text, font=font, fill=255); t = t.resize((box[2] - box[0], box[3] - box[1]), Image.LANCZOS)
        if shadow: im.paste((12, 14, 16, 255), (box[0] + shadow, box[1] + shadow), t)
        im.paste(colour + (255,), box[:2], t)
    for n, w, _ in names:
        im = Image.new("RGBA", (512, 512), (230, 230, 230, 0)); s = str(n); W = (240, 240, 240)
        fit(im, "LHA", (14, 10, 294, 128), W, 8); fit(im, s, (344, 12, 458 if n < 10 else 496, 204), W, 9); x = 9 * len(w); fit(im, w.upper(), (165 - x, 227, 165 + x, 246), (14, 16, 18)); fit(im, s, (166, 294, 268, 434) if n < 10 else (142, 294, 300, 434), W); im.save(os.path.join(MOD, f, "lha-%d.png" % n))
    air = "\n".join(["CustomAirGroup=True"] + ["%s=%s" % k for k in group.items()])
    variants(unit, [(w, "lha-%d.png" % n, d) for n, w, d in names], f, air)
    return unit, ["Type=LHA,Landing Ship", "Default=America-class,America", "DefaultDescription=The America class are the newest US amphibious assault ships, developed from the Wasp class. The first two, America and Tripoli, gave up the well deck for a bigger hangar, more aviation fuel and more ordnance, so they carry more F-35Bs and can serve as light carriers; Bougainville and later ships have a small well deck again."] + ["Variant%d=LHA-%d %s,%s" % (i, n, w, w) for i, (n, w, _) in enumerate(names, 1)]


def san_antonio():
    import lpd; return lpd.build(MADE, variants, installed_parts(), gun30)


def san_antonio_vls():
    """after san_antonio: it uses her model and her pictures"""
    import lpd; return lpd.build(MADE, variants, installed_parts(), gun30, True)


def freedom():
    """the later Freedoms: 24 Hellfires in the module launcher the model already shows, a third loadout with the laser in that place, and the grey of the other US ships"""
    unit = "usn_lcs_freedom_suw_late"; laser = ["helios_mount", "helios_base", "helios_turret", "helios_lens"]; rel = "assets/models/ships/usn_lcs_freedom/"
    lcs = Ini(EU + "vessels/%s.ini" % unit).s; ini = Ini(EU + "vessels/usn_ddg_burke_f2a_088_laser.ini").s; nsm = lcs["WeaponSystems"]["Default_SubModelsToHide"]; flat = "Superstructure_nomissile"
    out = ["#!extend vessels/%s.ini" % unit, "", "# " + MADE, "# Hellfire: the surface warfare module's 24 AGM-114L, whose launcher the Euromod model shows but never armed. \"Laser\" loadout: the HELIOS laser that USS Preble carries (Euromod's own system, unchanged) on that spot instead.",
           "# Paint: the same shapes with the haze grey and dark deck of the Constellation and Burke models in place of brown-grey and near-black.", ""]
    def sec(n, kv): out.extend(["[%s]" % n] + ["%s=%s" % i for i in kv.items()] + [""])
    away = ",".join(laser + [flat])
    sec("WeaponSystems", {"NumberOfWeaponSystems": 12, "AvailableLoadouts": "Default,AntiShip,Laser,LaserAntiShip", "Default_SubModelsToHide": nsm + "," + away, "AntiShip_SubmodelsToHide": "tassbox," + away, "AntiShip_SubModelsToHide": "tassbox," + away, "Laser_SensorsToRemove": 6, "Laser_SubModelsToHide": nsm + ",Superstructure_missile", "LaserAntiShip_SensorsToRemove": 6, "LaserAntiShip_SubModelsToHide": "tassbox,Superstructure_missile"})
    wells = [(x0 + i * 0.42, 14.9, z0 + j * 0.55) for x0, z0 in ((0.3, -17.9), (-2.4, -16.0)) for j in range(2) for i in range(6)]
    for l in ("Default", "AntiShip"): kv, mag = hellfires(None, 12, l, wells, "coll_hellfire"); sec("WeaponSystem12" + l, kv)
    sec("WeaponMagazine_Hellfire", mag)
    w = dict(ini["WeaponSystem31"]); w.update(AssociatedSensors="SensorSystem2,SensorSystem3,SensorSystem4,SensorSystem5", FiringArcs="-160,160", RestAngles="0", Collider="coll_hellfire"); sec("WeaponSystem12Laser", w); sec("WeaponSystem12LaserAntiShip", w)
    for k in (10, 11): sec("WeaponSystem%dLaserAntiShip" % k, lcs["WeaponSystem%dAntiShip" % k])      # the laser takes the Hellfires' place, so the eight Naval Strike Missiles fit beside it
    sec("WeaponMagazine_HELIOS", dict(ini["WeaponMagazine_HELIOS"]))
    sec("Submodels", {"P27Laser%d" % i: n for i, n in enumerate([flat] + laser, 1)})
    for n in laser:
        kv = dict(ini[n])
        if n == "helios_mount": kv["Position"] = "0,0.2297,-0.235"
        if n == "helios_base": kv["Position"] = "0,0.227,-0.235"
        sec(n, kv)
    folder = os.path.join(MOD, rel); os.makedirs(folder, exist_ok=True); src = EU + "ships/usn_lcs_freedom/"
    for mat, tex in (("default", "usn_lcs_freedom"), ("bofors57", "usn_parts_bofors57_mk3"), ("mk46", "usn_parts_mk46"), ("trs3d", "usn_parts_trs3D")):
        haze(src + tex + "_tx.png", os.path.join(folder, tex + "_tx.png"), mat == "default")
        open(os.path.join(folder, "p27_%s_mat.ini" % mat), "w", newline="\n").write("[Shader]\nPath=Marmoset/Bumped Specular IBL\n\n[Textures]\n_MainTex=%s%s_tx.png\n_SpecTex=ships/usn_lcs_freedom/%s_spec.png\n_BumpMap=ships/usn_lcs_freedom/%s_nm.png\n" % (rel, tex, tex, tex))
    sec("Models", {"ResourcesMaterialFolder": rel, "ResourcesMaterial": "p27_default_mat.ini"})
    for n, kv in lcs.items():
        m = kv.get("Material", "")
        if m.startswith("usn_lcs_freedom_") and m[16:-8] in ("default", "bofors57", "mk46", "trs3d"): sec(n, {"ResourcesMaterialFolder": rel, "Material": "p27_%s_mat.ini" % m[16:-8]})
        elif "Mesh" in kv and "Material" in kv and "ResourcesMaterialFolder" not in kv: sec(n, {"ResourcesMaterialFolder": "ships/usn_lcs_freedom/"})   # they took the folder from [Models]
    open(os.path.join(MOD, "vessels", unit + ".ini"), "w", newline="\r\n").write("\n".join(out)); return None


def haze(src, dst, whole):
    """greys only: brown-grey and blue-grey become the fleet's haze grey at their own brightness, near-black purple decks the fleet's dark deck grey; red, orange, white and markings stay"""
    im = Image.open(src).convert("RGBA"); a = np.asarray(im).astype(float); c, al = a[..., :3], a[..., 3:]; L = c.mean(2); sat = c.max(2) - c.min(2); g = np.clip((34 - sat) / 14, 0, 1)
    tint = np.array([0.985, 1.000, 1.015]); lv = np.interp(L, (0, 34, 58, 92, 109, 127, 150, 255), (0, 42, 65, 80, 114, 121, 140, 255))   # hull 127 and deckhouse 109 become one paint, decks and roofs one dark grey
    edge = np.asarray(Image.fromarray(np.clip(lv, 0, 255).astype(np.uint8)), float); w = g[..., None] * (1 if whole else 0.9); c = c * (1 - w) + edge[..., None] * tint * w
    Image.fromarray(np.concatenate([np.clip(c, 0, 255), al], 2).astype(np.uint8)).save(dst, optimize=True)


def ammo():
    os.makedirs(os.path.join(MOD, "ammunition"), exist_ok=True)
    open(os.path.join(MOD, "ammunition", "usn_agm-114l_vls.ini"), "w", newline="\r\n").write("#!alias ammunition/usa_agm-114l_mm.ini\n\n# " + MADE + "\n# The Apache's AGM-114L as the littoral combat ships fire it from the deck. The only change: it may be launched at sea level.\n[Guidance]\nMinLaunchAltitude=0\n")


def type075():
    import importlib, lhd; return lhd.build(MADE, variants)


def doors():
    """hangar doors: hinged at the top, swing up under the roof"""
    out = ["# " + MADE, "[Animations]", "NumberOfAnimations=6", "Animation1=HangarOpenAnim", "Animation2=HangarCloseAnim"] + ["Animation%d=P27_Mk70_%s_%d" % (3 + 2 * i + j, w, i + 1) for i in range(2) for j, w in enumerate(("Up", "Down"))] + [""]
    for k, yaw in ((1, 90), (2, -90)):                                        # container launchers of the FF(X): raised in 20 seconds
        for w, turn in (("Up", (0, -30, -60, -90)), ("Down", (-90, -60, -30, 0))):
            out += ["[P27_Mk70_%s_%d]" % (w, k), "NumberOfSequencesToPlay=1", "Sequence1=P27_Mk70_%sSeq_%d" % (w, k), "Sequence1_Model=P27_Mk70_%d" % k, "", "[P27_Mk70_%sSeq_%d]" % (w, k), "NumberOfSteps=4"]
            for i, a in enumerate(turn, 1): out += ["Time%d=%.4g" % (i, (i - 1) * 20 / 3), "RotationX%d=%d" % (i, a), "RotationY%d=%d" % (i, yaw), "RotationZ%d=0" % i, "Smoothness%d=Linear" % i]
            out += [""]
    for a, q in (("HangarOpenAnim", "P27_Door_Up"), ("HangarCloseAnim", "P27_Door_Down")): out += ["[%s]" % a, "NumberOfSequencesToPlay=2"] + [x for i, n in enumerate(("P27_Hangar_Door_LCS", "P27_Hangar_Door_FFX"), 1) for x in ("Sequence%d=%s" % (i, q), "Sequence%d_Model=%s" % (i, n))] + [""]
    for q, a, b in (("P27_Door_Up", 0, -88), ("P27_Door_Down", -88, 0)): out += ["[%s]" % q, "NumberOfSteps=2", "Time1=0", "RotationX1=%d" % a, "Smoothness1=Linear", "Time2=11", "RotationX2=%d" % b, "Smoothness2=Linear", ""]
    open(os.path.join(MOD, "animations", "animations_p27_ships.ini"), "w", newline="\r\n").write("\n".join(out))


if __name__ == "__main__":
    want = sys.argv[1:] or ["independence", "ffx", "america", "san_antonio", "san_antonio_vls", "freedom"]; doors(); ammo(); p = os.path.join(MOD, "language_en", "vessel_names.ini"); names = Ini(p).s if os.path.exists(p) else {}
    for w in want:
        r = globals()[w]()
        if r: names[r[0]] = dict(l.split("=", 1) for l in r[1])
        print(w, "done")
    # read again: another build may have written its names meanwhile
    if os.path.exists(p):
        for k, v in Ini(p).s.items(): names.setdefault(k, v)
    out = ["#!extend language_en/vessel_names.ini", "", "# " + MADE, ""]
    for k, v in names.items(): out += ["[%s]" % k] + ["%s=%s" % i for i in v.items()] + [""]
    open(p, "w", newline="\r\n", encoding="utf-8").write("\n".join(out))
