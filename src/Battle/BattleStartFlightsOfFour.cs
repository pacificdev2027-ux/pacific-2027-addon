using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.Game.Battle;
using HarmonyLib;

namespace Pacific2027.Battle;

/// <summary>
/// Aircraft already in the air when a battle starts are written into the mission by the core, one formation per
/// campaign flight: a squadron's whole patrol (22 F-35As over Misawa) comes in as a single group. For our side a
/// formation of more than four aircraft, with no strike escorts in it, is split into balanced formations of four at
/// most (22 -> 4, 4, 4, 4, 3, 3); each keeps the flight's name and orders. The enemy's formations are left as they are.
/// </summary>
[HarmonyPatch]
internal static class BattleStartFlightsOfFour
{
    private static bool _failedLogged;

    static MethodBase TargetMethod() => AccessTools.Method(typeof(MissionWriter), "AircraftFormations");

    static void Postfix(List<BattleUnit> aircraft, ref List<List<int>> __result)
    {
        if (!Settings.FlightsOfFour.Value || __result == null || aircraft == null) return;
        try
        {
            var state = CampaignSession.Sim?.State;
            if (state == null) return;
            var result = new List<List<int>>();
            foreach (var group in __result)
            {
                var first = aircraft[group[0]];
                bool plain = group.All(i => aircraft[i].GroupId == first.GroupId && !aircraft[i].EscortOf.HasValue);
                if (group.Count <= Staff.FlightsOfFour.Most || !plain || !state.IsPlayerSide(first.SideId))
                {
                    result.Add(group);
                    continue;
                }
                int flights = (group.Count + Staff.FlightsOfFour.Most - 1) / Staff.FlightsOfFour.Most;
                int at = 0;
                for (int k = 0; k < flights; k++)
                {
                    int size = group.Count / flights + (k < group.Count % flights ? 1 : 0);
                    var part = group.Skip(at).Take(size).ToList();
                    at += size;
                    if (part.Count > 1) result.Add(part); // a lone aircraft flies without a formation
                }
                Plugin.Log.LogInfo($"Flights of four: {first.GroupName} ({group.Count} aircraft in the air at the battle's start) comes in as {flights} flights.");
            }
            __result = result;
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning($"Battle-start flights of four: {e.GetBaseException().Message}; groups left as the core wrote them.");
            _failedLogged = true;
        }
    }
}
