using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.AI;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.State;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// The enemy commander's air decisions on the campaign map (not the player's own automatic bases).
///
/// 1. No chasing recon into the fleet. Every air contact closing within ~250 nm drew interceptors, so fighters were
///    thrown at our AEW, patrol and recon planes circling over our ships, and died to the ships. A flight that is not
///    a strike (search, patrol, CAP, tanker, cover) is no longer intercepted when it is near one of our ship groups the
///    enemy knows of, or where the enemy has lost fighters lately (DCM's own "costly" memory).
/// 2. Escort or no raid. An anti-ship raid launched first and only then asked for 2 escort fighters; with none free it
///    went alone. The escort is now lined up first and the raid waits if there is none. A "probe" raid at a group the
///    enemy has not located sends a scout instead.
/// </summary>
internal static class EnemyAirSense
{
    private const double NearOurShipsNm = 60.0;  // "over the fleet": a plain closeness test, not a weapon's reach
    private const double CostlyNm = 100.0;

    private static readonly HashSet<MissionKind> Threats = new HashSet<MissionKind>
    {
        MissionKind.StrikeBase, MissionKind.StrikeRail, MissionKind.StrikeSite, MissionKind.Hunt,
        MissionKind.FrontSupport, MissionKind.Escort,
    };

    private enum Role { Recon, Fighter, Attacker }

    /// <summary>What a flight of ours is up there for, by what it carries (a P-8 hunting a submarine is no raid).</summary>
    private static Role RoleOf(Flight f)
    {
        string load = f.LoadoutName ?? "";
        bool Is(params string[] starts) => starts.Any(s => load.StartsWith(s, StringComparison.OrdinalIgnoreCase));
        if (f.Mission != null && (f.Mission.Kind == MissionKind.StrikeBase || f.Mission.Kind == MissionKind.StrikeRail ||
                                  f.Mission.Kind == MissionKind.StrikeSite || f.Mission.Kind == MissionKind.FrontSupport)) return Role.Attacker;
        if (Is("Strike", "LandAttack", "AntiShip", "SEAD", "DEAD", "CAS") || DynamicCampaignMod.Core.Sim.BaseStrikes.StrikeLoadout(load)) return Role.Attacker;
        if (Is("AirToAir", "Intercept", "CAP")) return f.Mission != null && Threats.Contains(f.Mission.Kind) ? Role.Attacker : Role.Fighter;
        return Role.Recon;
    }

    private const double ReconFromFieldNm = 120.0, OurFightersNm = 60.0;

    /// <summary>
    /// Why a recon, patrol, AEW or tanker aircraft of ours is not worth sending fighters after; null when it is: it has
    /// to be near a working field of theirs, nearer than to one of ours, and with no fighters of ours beside it.
    /// </summary>
    private static string NotWorthIt(CampaignState state, string side, Flight f, double slackNm)
    {
        var (own, his) = EnemyShipsAirSense.FieldsFrom(state, side, f.Position);
        if (own > ReconFromFieldNm + slackNm) return $"it is over {ReconFromFieldNm:0} nm from any airfield of theirs";
        if (his + slackNm < own) return "it is nearer to an airfield of ours than to theirs";
        if (state.Flights.Any(x => x.Id != f.Id && state.IsPlayerSide(x.SideId) && !x.Returning && RoleOf(x) == Role.Fighter &&
                                   GeoPoint.DistanceNm(x.Position, f.Position) <= OurFightersNm)) return "fighters of ours are with it";
        return null;
    }

    private sealed class Raid { public bool ProbeSkipped, EscortUp, Inner; public int Target; }

    [ThreadStatic] private static SideView _reactView;
    [ThreadStatic] private static Raid _raid;
    private static readonly HashSet<int> Told = new HashSet<int>();

    private static bool Enemy(Commander c, SideAiState ai) => !c.ForPlayer && !c._state.IsPlayerSide(ai.SideId);

    // ----- 1. intercepts -----------------------------------------------------------------------------------

    [HarmonyPatch(typeof(Commander), nameof(Commander.CommandReact))]
    internal static class React
    {
        static void Prefix(SideView view) => _reactView = view;
        static Exception Finalizer(Exception __exception) { _reactView = null; return __exception; }
    }

    /// <summary>True when an intercept of this flight should not be flown.</summary>
    private static bool PointlessIntercept(Commander c, SideView view, SideAiState ai, int targetId)
    {
        if (!Settings.EnemyInterceptSense.Value || !Enemy(c, ai)) return false;
        var flight = c._state.Flights.FirstOrDefault(f => f.Id == targetId);
        if (flight == null || flight.Returning) return false;
        var kind = flight.Mission?.Kind;
        var role = RoleOf(flight);
        if (role == Role.Attacker) return false;
        string far = role == Role.Recon ? NotWorthIt(c._state, ai.SideId, flight, 0.0) : null;
        GeoPoint at = flight.Position;
        var known = (_reactView ?? view)?.Enemies;
        bool overFleet = known != null && known.Any(e => e.Kind == ContactKind.Surface &&
                                                         (c._state.Now - e.Seen).TotalHours <= 6.0 &&
                                                         GeoPoint.DistanceNm(e.Position, at) <= NearOurShipsNm);
        bool costly = c.Costly(ai, at, CostlyNm);
        if (!overFleet && !costly && far == null) return false;
        lock (Told)
            if (Told.Add(targetId))
                Plugin.Log.LogInfo($"Enemy air sense: {ai.SideId} does not intercept {flight.Name} ({flight.LoadoutName}, {kind?.ToString() ?? "no mission"}): " +
                                   (overFleet ? "it is over a ship group of ours they know of" : far ?? "they lost fighters near there lately") + ".");
        return true;
    }

    // ----- 2. raids ----------------------------------------------------------------------------------------

    [HarmonyPatch(typeof(Commander), nameof(Commander.StrikeGroup))]
    internal static class StrikeGroupPatch
    {
        static void Prefix(Commander __instance, SideAiState ai, KnownEnemy enemy, out Raid __state)
        {
            __state = _raid;
            _raid = Settings.EnemyRaidEscorts.Value && Enemy(__instance, ai) ? new Raid { Target = enemy.MoverId } : null;
        }

        static void Postfix(Commander __instance, SideView view, SideAiState ai, Commander.AirSource source, KnownEnemy enemy)
        {
            try { if (_raid != null && _raid.ProbeSkipped) __instance.Spot(view, ai, source, enemy); }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy raids, scout: " + e.Message); }
        }

        static Exception Finalizer(Exception __exception, Raid __state) { _raid = __state; return __exception; }
    }

    [HarmonyPatch(typeof(Commander), nameof(Commander.StrikeAt))]
    internal static class StrikeAtPatch
    {
        static void Prefix(Commander __instance, SideAiState ai, KnownEnemy enemy, out Raid __state)
        {
            __state = _raid;
            _raid = Settings.EnemyRaidEscorts.Value && Enemy(__instance, ai) ? new Raid { Target = enemy.MoverId } : null;
        }

        static void Postfix(Commander __instance, SideView view, SideAiState ai, KnownEnemy enemy)
        {
            try { if (_raid != null && _raid.ProbeSkipped) __instance.SendSpotter(view, ai, enemy); }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy raids, scout: " + e.Message); }
        }

        static Exception Finalizer(Exception __exception, Raid __state) { _raid = __state; return __exception; }
    }

    /// <summary>
    /// The decision at the launch: null to let the game's launch go ahead, or its result.
    /// <paramref name="escort"/> launches a pair of escort fighters the same way and says whether it did.
    /// </summary>
    private static bool? Decide(Commander c, SideView view, SideAiState ai, AirMission mission, int targetId, bool probe, Func<bool> escort)
    {
        if (mission == AirMission.Intercept)
            return PointlessIntercept(c, view, ai, targetId) ? false : (bool?)null;

        var raid = _raid;
        if (raid == null || raid.Inner) return null;
        if (mission == AirMission.Escort && raid.EscortUp && targetId == raid.Target) return true; // already flying
        if (mission != AirMission.Strike) return null;
        if (probe)
        {
            raid.ProbeSkipped = true;
            Plugin.Log.LogInfo($"Enemy raids: {ai.SideId} sends a scout, not a blind raid, at contact {targetId}.");
            return false;
        }
        bool up;
        raid.Inner = true;
        try { up = escort(); }
        finally { raid.Inner = false; }
        if (!up)
        {
            Plugin.Log.LogInfo($"Enemy raids: {ai.SideId} holds its raid on contact {targetId}: no fighters free to escort it.");
            return false;
        }
        raid.EscortUp = true;
        return null;
    }

    [HarmonyPatch(typeof(Commander), nameof(Commander.Launch))]
    internal static class LaunchPatch
    {
        static bool Prefix(Commander __instance, SideView view, SideAiState ai, GeoPoint point, AirMission mission, int targetId, bool probe, ref bool __result)
        {
            try
            {
                var d = Decide(__instance, view, ai, mission, targetId, probe,
                    () => __instance.Launch(view, ai, AirRole.AirSuperiority, point, 2, AirMission.Escort, targetId, false, null, null, 2, null, false));
                if (d == null) return true;
                __result = d.Value;
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy air sense: " + e.Message); return true; }
        }
    }

    [HarmonyPatch(typeof(Commander), nameof(Commander.FlyDeck))]
    internal static class FlyDeckPatch
    {
        static bool Prefix(Commander __instance, SideAiState ai, Commander.AirSource source, GeoPoint point, AirMission mission, int targetId, bool probe, ref bool __result)
        {
            try
            {
                var d = Decide(__instance, null, ai, mission, targetId, probe,
                    () => __instance.FlyDeck(ai, source, AirRole.AirSuperiority, point, 2, AirMission.Escort, targetId, false, null, null, 2, null, false));
                if (d == null) return true;
                __result = d.Value;
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy air sense: " + e.Message); return true; }
        }
    }

    // ----- 3. no endless chases ----------------------------------------------------------------------------

    private const double ChaseFromHomeNm = 300.0;

    /// <summary>
    /// An intercept chased its target wherever it went: Russian Su-35s from Vladivostok followed a P-8 some 1,000 nm
    /// down the length of Japan. An enemy intercept of a flight that is not a strike is now called off once that flight
    /// turns for home, once the chase has taken the fighters more than 300 nm from their own field, or, for a recon or
    /// patrol plane, once it is no longer near a field of theirs (see NotWorthIt).
    /// </summary>
    [HarmonyPatch(typeof(AirMissionTask), nameof(AirMissionTask.Execute))]
    internal static class ChasePatch
    {
        private static readonly HashSet<int> Told = new HashSet<int>();

        static bool Prefix(AirMissionTask __instance, AiContext context, ref bool __result)
        {
            try
            {
                if (!Settings.EnemyInterceptSense.Value || __instance.Mission != AirMission.Intercept || !__instance.Launched ||
                    __instance.MoverId == 0 || context?.Ai == null || context.Air == null) return true;
                var state = context.State;
                if (state.IsPlayerSide(context.Ai.SideId)) return true;
                var flight = state.Flights.FirstOrDefault(f => f.Id == __instance.MoverId);
                var target = state.Flights.FirstOrDefault(f => f.Id == __instance.TargetId);
                if (flight == null || flight.Returning || target == null) return true;
                var role = RoleOf(target);
                if (role == Role.Attacker && !target.Returning) return true;
                string why = null;
                if (target.Returning) why = target.Name + " has turned for home";
                else if (role == Role.Recon) why = NotWorthIt(state, context.Ai.SideId, target, 20.0);
                else
                {
                    var sq = state.Squadrons.FirstOrDefault(q => q.Id == flight.SquadronId);
                    var home = sq?.BaseId == null ? null : state.Base(sq.BaseId);
                    if (home != null && GeoPoint.DistanceNm(flight.Position, state.Position(home)) > ChaseFromHomeNm)
                        why = $"the chase is over {ChaseFromHomeNm:0} nm from {home.name}";
                }
                if (why == null) return true;
                context.Air.ReturnToBase(flight, "intercept called off");
                lock (Told)
                    if (Told.Add(flight.Id))
                        Plugin.Log.LogInfo($"Enemy air sense: {flight.Name} ({flight.SideId}) calls off its intercept of {target.Name}: {why}.");
                __result = true;
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Enemy air sense, chase: " + e.Message); return true; }
        }
    }
}
