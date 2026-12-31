using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.BattleAI;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Game.Battle;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// An enemy fighter in a battle went after any aircraft it knew of, however far: MiGs from Pyongyang followed our F-16s down to the
/// south of Korea. A fighter that is nearer to an airfield of ours than to one of theirs now lets go of an air target that is, too,
/// unless something of theirs worth guarding (a ship, submarine, ground unit or strike aircraft) is within 60 nm of it. It still
/// fights whoever attacks it or comes close. The commander sends no interceptors at such targets either.
/// </summary>
internal static class ChaseLimit
{
    private const double GuardNm = 60.0, CloseNm = 15.0;
    private const double LookSeconds = 5.0;

    private sealed class Look { public double At; public bool Far; }
    private static readonly Dictionary<ObjectBase, Look> Looks = new Dictionary<ObjectBase, Look>();
    private static readonly HashSet<int> Told = new HashSet<int>();
    private static readonly AccessTools.FieldRef<AI, ObjectBase> BaseObject = AccessTools.FieldRefAccess<AI, ObjectBase>("_baseObject");
    private static object _battle;
    private static bool _failed;

    private static bool On => !_failed && Settings.EnemyChaseLimit.Value && BattleSession.Active && CampaignSession.Sim?.State != null &&
                              Staff.CommanderEffects.IsOurs(CampaignSession.Sim.State.Definition?.id);

    private static void Fail(Exception e) { _failed = true; Plugin.Log.LogWarning("Chase limit: " + e.GetBaseException().Message); }

    private static GeoPoint At(ObjectBase u) => new GeoPoint(u._geoPosition._latitude, u._geoPosition._longitude);

    internal static bool TooFar(double ownFieldNm, double ourFieldNm, double guardedNm) => ourFieldNm < ownFieldNm && guardedNm > GuardNm && ownFieldNm > GuardNm;

    /// <summary>In the waters or over the land of the player's side: nearer to a field of ours, nothing of theirs near.</summary>
    private static bool OnOurSide(ObjectBase fighter, ObjectBase at)
    {
        double now = GameTime.missionElapsedTime;
        if (!ReferenceEquals(_battle, BattleSession.Plan)) { _battle = BattleSession.Plan; Looks.Clear(); Told.Clear(); }
        if (Looks.TryGetValue(at, out var look) && now - look.At < LookSeconds && now >= look.At) return look.Far;
        var p = At(at);
        var state = CampaignSession.Sim.State;
        string side = BattleSession.Plan.Units.Select(u => u.SideId).FirstOrDefault(s => s != null && !state.IsPlayerSide(s) && s == SideOf(fighter)) ??
                      BattleSession.Plan.Units.Select(u => u.SideId).FirstOrDefault(s => s != null && !state.IsPlayerSide(s));
        var (own, his) = EnemyShipsAirSense.FieldsFrom(state, side, p);
        double guarded = double.MaxValue;
        if (his < own)
            foreach (var u in Singleton<ObjectsManager>.Instance._listOfAllUnits)
            {
                if (u == null || u.IsDestroyed || u._taskforce != fighter._taskforce || u is WeaponBase || u.IsAirUnit && BattleSession.AirToAir(u)) continue;
                guarded = Math.Min(guarded, GeoPoint.DistanceNm(At(u), p));
            }
        bool far = TooFar(own, his, guarded);
        Looks[at] = new Look { At = now, Far = far };
        return far;
    }

    private static string SideOf(ObjectBase u) => string.IsNullOrEmpty(u._campaignTag) ? null : BattleSession.Plan.Units.FirstOrDefault(x => x.Tag == u._campaignTag)?.SideId;

    private static bool Bound(ObjectBase u) => u is Aircraft && !u.IsDestroyed && !u.IsPlayerObject && u._taskforce != null && Globals._playerTaskforce != null &&
                                               Globals._playerTaskforce.RelationshipTo(u._taskforce) == RelationsState.Hostile && BattleSession.AirToAir(u);

    private static bool LetGo(ObjectBase fighter, ObjectBase target)
    {
        if (target == null || target.IsDestroyed || !target.IsAirUnit) return false;
        if (target._ai?._objectToDestroy == fighter) return false;
        var threat = fighter.ThreateningMissile;
        if (threat != null && !threat.IsDestroyed && threat._launchPlatform == target) return false;
        return GeoPoint.DistanceNm(At(fighter), At(target)) > CloseNm && OnOurSide(fighter, target);
    }

    [HarmonyPatch(typeof(AI), "GetPossibleTargetsList")]
    internal static class PossiblePatch
    {
        static void Postfix(AI __instance)
        {
            if (__instance._possibleTargetsWithPriorities.Count == 0 || !On) return;
            try
            {
                var unit = BaseObject(__instance);
                if (!Bound(unit) || !OnOurSide(unit, unit)) return;
                foreach (var t in __instance._possibleTargetsWithPriorities.Keys.Where(t => LetGo(unit, t)).ToList()) __instance._possibleTargetsWithPriorities.Remove(t);
            }
            catch (Exception e) { Fail(e); }
        }
    }

    [HarmonyPatch(typeof(AI), "ProcessContacts")]
    internal static class AttackPatch
    {
        static void Postfix(AI __instance)
        {
            if (__instance._objectToDestroy == null && __instance._objectsToDestroyList.Count == 0 || !On) return;
            try
            {
                var unit = BaseObject(__instance);
                if (!Bound(unit) || !OnOurSide(unit, unit)) return;
                __instance._objectsToDestroyList.RemoveAll(t => LetGo(unit, t));
                var target = __instance._objectToDestroy;
                if (unit.HasGuidingAlignment() || BattleSession.Evading(unit) || !LetGo(unit, target)) return;
                __instance._objectToDestroy = null;
                unit.CeaseFire(report: false, clearOrder: true, formationCheck: false);
                if (Told.Add(unit.GetInstanceID())) Plugin.Log.LogInfo($"Chase limit: {unit.getUIDAndName()} lets {target.getUIDAndName()} go: it is nearer to our airfields than to theirs.");
            }
            catch (Exception e) { Fail(e); }
        }
    }

    /// <summary>The enemy commander's own interceptors.</summary>
    [HarmonyPatch(typeof(CapEngagement), nameof(CapEngagement.Refusal))]
    internal static class CommanderPatch
    {
        static void Postfix(BattlePicture picture, ContactPicture c, ref string __result)
        {
            if (__result != null || !On) return;
            try
            {
                var state = CampaignSession.Sim.State;
                if (picture.SideId == null || state.IsPlayerSide(picture.SideId)) return;
                var (own, his) = EnemyShipsAirSense.FieldsFrom(state, picture.SideId, c.Position);
                double guarded = picture.Decks.Select(d => d.Position).Concat(picture.Groups.SelectMany(g => g.Units.Select(u => u.Position))).Concat(picture.Submarines.Select(u => u.Position))
                    .Concat(picture.Aircraft.Where(a => !a.Fighter).Select(a => a.Position)).Select(p => GeoPoint.DistanceNm(p, c.Position)).DefaultIfEmpty(double.MaxValue).Min();
                if (TooFar(own, his, guarded)) __result = "nearer to its own airfields than to ours, with nothing of ours near it";
            }
            catch (Exception e) { Fail(e); }
        }
    }
}
