using System;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// An aircraft joining its formation whose place lies behind it is told by the game to slow down, the farther the more:
/// from about 3 nm on, to 0 knots. A large aircraft (P-8, tanker, bomber) then flies at its slowest, where the game's
/// flight code leaves it nothing to turn with: it flew straight on for good, still "joining formation" (three of each
/// four P-8s from Kanoya, 30 Dec 2026). Here it keeps enough speed to turn round. Both sides; no aircraft's figures change.
/// </summary>
[HarmonyPatch(typeof(AircraftStates.MovingInFormation), nameof(AircraftStates.MovingInFormation.onFixedUpdate))]
internal static class JoinFast
{
    /// <summary>The load a turn needs to get anywhere: 1 is level flight with nothing left over.</summary>
    private const float TurnG = 1.4f;
    /// <summary>The game varies an aircraft's turn rate between this and 1.</summary>
    private const float WorstEfficiency = 0.8f;
    private const float BehindDegrees = 60f;
    private static bool _failed;

    /// <summary>The slowest speed, in knots, at which an aircraft with this pitch rate (degrees a second) can still turn.</summary>
    internal static float TurningKnots(float pitchRate) =>
        pitchRate <= 0f ? 0f : TurnG * 9.81f / (pitchRate * WorstEfficiency * Mathf.Deg2Rad) * 1.94384f;

    static void Postfix(AircraftStates.MovingInFormation __instance)
    {
        if (_failed || !Settings.JoinFast.Value) return;
        try
        {
            var plane = __instance._aircraft;
            // Close in, the game steers and paces it by other rules (override); landing and helicopters are other states.
            if (plane == null || plane.IsDestroyed || !(plane.Motioncontroller is FixedWingFlightPhysics) || plane.Motioncontroller.commandPositionOverride) return;
            var leader = plane.ActiveFormationLeader;
            if (leader == null || leader == plane || leader.IsDestroyed) return;
            float least = Mathf.Min(TurningKnots(plane.Ap._maxTurnRates.x), plane.MaxForwardSpeedInKnots);
            if (plane.SpeedCommand.Value.SpeedInKnots >= least) return;
            Vector3 way = plane.ActiveFormationStationWorldPosition - plane.transform.position, nose = plane.transform.forward;
            way.y = nose.y = 0f;
            if (Vector3.Angle(nose, way) <= BehindDegrees) return;
            plane.SetSpeedCommand<ConstantSpeed>(new ConstantSpeed(least, plane));
        }
        catch (Exception e) { _failed = true; Plugin.Log.LogWarning("Joining a formation: " + e.GetBaseException().Message + "; the game's own rule applies."); }
    }
}
