using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DynamicCampaignMod.Core.BattleAI;
using DynamicCampaignMod.Game.Battle;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Stealth fighters fight from far off. They fired only once the target could hardly escape, then flew on toward it, over its ships too.
/// Now they fire from near their missile's full reach, turn away rather than close in once it needs no more guiding, and keep clear of
/// warships with area air defence that their side knows of. It uses what the side knows, not where things are. The player's own follow it only
/// while they attack by themselves with no waypoint set, the enemy's unless its commander orders them in (<see cref="CommanderPatch"/>). A fighter dodging a missile, or already in a close fight, is left alone.
/// </summary>
internal static class StealthStandOff
{
    private const float NmPerUnit = 0.036285132f;
    private const double ShipNm = 60, ShipMarginNm = 10, AreaDefenceNm = 20, FighterNm = 30, CloseFightNm = 12, HomeNm = 25;
    private const double FireShare = 0.9, BackOffShare = 0.6; // of its missile's reach
    private const double EverySeconds = 1, RangeSeconds = 4, ForgetSeconds = 30;

    private sealed class Mind
    {
        internal double Looked = double.MinValue, Turned = double.MinValue, RangeAt = double.MinValue;
        internal double RangeNm;
        internal double? Heading;
        internal int Side;
        internal bool Told;
    }

    private static readonly ConditionalWeakTable<ObjectBase, Mind> Minds = new ConditionalWeakTable<ObjectBase, Mind>();
    private static readonly Dictionary<string, bool> Stealth = new Dictionary<string, bool>();
    private static readonly Dictionary<string, double> Reach = new Dictionary<string, double>();
    private static bool _failed;

    private static void Fail(Exception e)
    {
        if (!_failed) Plugin.Log.LogWarning("Stealth fighters stand off: " + e);
        _failed = true;
    }

    /// <summary>A stealth aircraft that carries air-to-air missiles now.</summary>
    internal static bool Applies(ObjectBase unit)
    {
        return !_failed && Settings.StealthStandOff.Value && unit is Aircraft && !unit.IsDestroyed && unit._taskforce != null && IsStealth(unit) && BattleSession.AirToAir(unit);
    }

    internal static bool IsStealth(ObjectBase unit)
    {
        if (!(unit is Aircraft)) return false;
        string ini = unit.getObjectIniName();
        if (string.IsNullOrEmpty(ini)) return false;
        if (!Stealth.TryGetValue(ini, out bool stealthy))
        {
            try { stealthy = Staff.ExternalLoads.Stealthy(ini); } catch (Exception) { stealthy = false; }
            Stealth[ini] = stealthy;
        }
        return stealthy;
    }

    /// <summary>Its own attack fires from here; an attack the player ordered is not held.</summary>
    internal static float FireRange(float max) => max * (float)FireShare;

    private static double ReachOf(ObjectBase ship)
    {
        string ini = ship.getObjectIniName() ?? "";
        if (Reach.TryGetValue(ini, out double nm)) return nm;
        try { nm = BattlePictures.AawReachOf(CampaignSession.Sim.Catalog, ini); } catch (Exception) { nm = 0; }
        return Reach[ini] = nm;
    }

    private static EngageTask AirTask(Aircraft a)
    {
        foreach (var t in a._currentEngageTasks) if (t?._targetObject is Aircraft target && !target.IsDestroyed) return t;
        return null;
    }

    private static List<KeepAway.Circle> Circles(Aircraft a, Mind mind, double now, bool guiding)
    {
        var circles = new List<KeepAway.Circle>();
        var at = a.transform.position;
        void Add(ObjectBase u, double nm, bool around)
        {
            var known = u.GetMapVehicle(a._taskforce)?.KnownUnityPosition;
            if (!known.HasValue) return;
            var c = new KeepAway.Circle { East = (known.Value.x - at.x) * NmPerUnit, North = (known.Value.z - at.z) * NmPerUnit, Nm = nm, Around = around };
            if (c.Away < nm + KeepAway.LookNm) circles.Add(c);
        }
        bool Hostile(ObjectBase u) => u != null && !u.IsDestroyed && u._taskforce != null && a._taskforce.RelationshipTo(u._taskforce) == RelationsState.Hostile;

        foreach (var ship in Singleton<ObjectsManager>.Instance._listOfAllVesselObjects)
        {
            if (!Hostile(ship)) continue;
            double reach = ReachOf(ship);
            if (reach >= AreaDefenceNm) Add(ship, Math.Min(ShipNm, reach + ShipMarginNm), true);
        }
        if (guiding) return circles; // the game's own turn after a shot keeps the target in the radar's view

        var task = AirTask(a);
        if (task?._ammunition?._ap != null && task._ammunition._ap._type == Ammunition.Type.Missile && (now < mind.RangeAt || now - mind.RangeAt > RangeSeconds))
        {
            mind.RangeAt = now;
            mind.RangeNm = a.GetMaxRangeForAmmo(task._ammunition, task._targetObject) * NmPerUnit;
        }
        foreach (var other in Singleton<ObjectsManager>.Instance._listOfAllAircraftObjects)
        {
            if (!Hostile(other)) continue;
            bool target = task != null && other == task._targetObject;
            if (!target && !BattleSession.AirToAir(other)) continue;
            if ((other.transform.position - at).magnitude * NmPerUnit < CloseFightNm) return circles.FindAll(c => c.Around); // too near to run
            Add(other, target ? Math.Max(FighterNm, mind.RangeNm * BackOffShare) : FighterNm, false);
        }
        return circles;
    }

    private const double UrgentNm = 40;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>> Pressing = new System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>>();

    /// <summary>
    /// The commander's order goes before the rule. He gives his fighters their targets anew at every look; the ones he sends at an aircraft that can
    /// strike, at any that is within 40 nm of his ships, or to protect a strike they escort, close in and fight.
    /// </summary>
    [HarmonyPatch(typeof(AirCommander), nameof(AirCommander.Plan))]
    internal static class CommanderPatch
    {
        static void Postfix(BattlePicture picture, IReadOnlyList<CommandOrder> __result)
        {
            if (_failed || !Settings.StealthStandOff.Value || picture?.SideId == null || __result == null) return;
            try
            {
                var press = new HashSet<string>();
                foreach (var order in __result)
                {
                    if (!(order is InterceptOrder o)) continue;
                    bool urgent = o.Escort || o.Nm <= UrgentNm;
                    if (!urgent) foreach (var c in AirCommander.AirContacts(picture)) if (c.Key == o.TargetKey && c.AirStriker) { urgent = true; break; }
                    if (urgent) press.UnionWith(o.FighterKeys);
                }
                Pressing[picture.SideId] = press;
            }
            catch (Exception e) { Fail(e); }
        }
    }

    private static bool Ordered(Aircraft a)
    {
        foreach (var side in Pressing.Values)
            foreach (string key in side)
                if (BattleSession.AirObjects.TryGetValue(key, out var unit) && (object)unit == a) return true;
        return false;
    }

    /// <summary>Whether it holds to the rule now: not while its commander has ordered it to press on.</summary>
    internal static bool Holds(ObjectBase unit) => Applies(unit) && !Ordered((Aircraft)unit);

    /// <summary>The player's own only while they attack by themselves.</summary>
    private static bool Free(Aircraft a)
    {
        foreach (var t in a._currentEngageTasks) if (t != null && !t._isAutoAttack) return false;
        return !a.IsPlayerObject || a._currentEngageTasks.Count > 0 && !a.HasWaypoints();
    }

    /// <summary>Just before the game flies toward the place the aircraft was told: another place in the direction it should take.</summary>
    [HarmonyPatch(typeof(FixedWingFlightPhysics), "AdjustCommandPositionForTurnRadius")]
    internal static class SteerPatch
    {
        static void Prefix(FixedWingFlightPhysics __instance)
        {
            var a = __instance._aircraft;
            if ((object)a == null || !Applies(a)) return;
            try
            {
                if (a.isLanding || !BattleSession.Active || BattleSession.Evading(a)) return;
                var mind = Minds.GetOrCreateValue(a);
                double now = GameTime.missionElapsedTime;
                var at = a.transform.position;
                if (now < mind.Looked || now - mind.Looked >= EverySeconds)
                {
                    mind.Looked = now;
                    if (Math.Abs(now - mind.Turned) > ForgetSeconds) mind.Side = 0;
                    var home = a.getHomeBase();
                    bool nearHome = home != null && (home.transform.position - at).magnitude * NmPerUnit < HomeNm;
                    mind.Heading = null;
                    if (!nearHome && Free(a) && !Ordered(a))
                    {
                        var way = __instance.CommandPosition - at;
                        double wanted = Math.Atan2(way.x, way.z) * 180 / Math.PI, wayNm = Math.Sqrt(way.x * way.x + way.z * way.z) * NmPerUnit;
                        mind.Heading = KeepAway.Heading(Circles(a, mind, now, a.HasGuidingAlignment()), wanted, wayNm, mind.Side, out int side);
                        if (mind.Heading != null)
                        {
                            mind.Turned = now;
                            if (side != 0) mind.Side = side;
                            if (!mind.Told) Plugin.Log.LogInfo($"Stands off: {a.getUIDAndName()} keeps its distance.");
                            mind.Told = true;
                        }
                    }
                }
                if (mind.Heading == null) return;
                double r = mind.Heading.Value * Math.PI / 180, far = 40 / NmPerUnit;
                __instance.CommandPosition = new Vector3(at.x + (float)(far * Math.Sin(r)), at.y, at.z + (float)(far * Math.Cos(r)));
            }
            catch (Exception e) { Fail(e); }
        }
    }
}
