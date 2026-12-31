using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// A ship or submarine run by the AI that dodges a torpedo steers by the torpedo's bearing alone, and so ran straight onto a coast. Now she
/// looks at the water ahead once a second, and where her dodge would end in the shallows she takes the nearest course that has water.
/// </summary>
internal static class DodgeKeepsOffLand
{
    private const float FeetPerUnit = 220.47266f, ShipFeet = 80f, SubmarineFeet = 165f; // as the map shows depths
    private const double EverySeconds = 1, ForgetSeconds = 30;

    private sealed class Helm
    {
        internal double Looked = double.MinValue, Turned = double.MinValue;
        internal float? Yaw;
        internal int Side;
    }

    private static readonly ConditionalWeakTable<ObjectBase, Helm> Helms = new ConditionalWeakTable<ObjectBase, Helm>();
    private static bool _failed;

    private static void Steer(ObjectBase ship, float rudder, float feet)
    {
        if (!Settings.DodgeKeepsOffLand.Value || ship == null) return;
        try
        {
            var helm = Helms.GetOrCreateValue(ship);
            double now = GameTime.missionElapsedTime;
            float yaw = ship.transform.eulerAngles.y;
            if (now < helm.Looked || now - helm.Looked >= EverySeconds)
            {
                helm.Looked = now;
                if (Math.Abs(now - helm.Turned) > ForgetSeconds) helm.Side = 0;
                var at = ship._geoPosition;
                float bow = Utils.UnityYawToTrueHeading(yaw, at), need = -feet / FeetPerUnit;
                bool Deep(double angle, double nm) =>
                    TerrainUtils.GetHeightAt(nm <= 0 ? at : at.GeoOffsetByDistanceOnHeading((float)nm, bow + (float)angle)) <= need;
                double? turn = WaterAhead.Turn(Deep, rudder, helm.Side);
                if (turn != null)
                {
                    if (helm.Yaw == null && Math.Abs(now - helm.Turned) > ForgetSeconds) Plugin.Log.LogInfo($"{ship.name} dodges a torpedo and turns {turn:+0;-0;0} degrees to keep off the land.");
                    helm.Turned = now;
                    if (turn != 0) helm.Side = Math.Sign(turn.Value);
                }
                helm.Yaw = turn == null ? (float?)null : yaw + (float)turn.Value;
            }
            if (helm.Yaw != null) ship.setRudderAngle(Mathf.Clamp(Mathf.DeltaAngle(yaw, helm.Yaw.Value), -25f, 25f));
        }
        catch (Exception e)
        {
            if (!_failed) Plugin.Log.LogWarning("Dodge keeps off land: " + e);
            _failed = true;
        }
    }

    [HarmonyPatch(typeof(VesselStates.TorpedoEvasion), nameof(VesselStates.TorpedoEvasion.onFixedUpdate))]
    internal static class ShipPatch
    {
        static void Postfix(Vessel ____vessel) => Steer(____vessel, ____vessel.getSetRudderAngle(), ShipFeet);
    }

    [HarmonyPatch(typeof(SubmarineStates.TorpedoEvasion), nameof(SubmarineStates.TorpedoEvasion.onFixedUpdate))]
    internal static class SubmarinePatch
    {
        static void Postfix(Submarine ____submarine) => Steer(____submarine, ____submarine.getSetRudderAngle(), SubmarineFeet);
    }
}
