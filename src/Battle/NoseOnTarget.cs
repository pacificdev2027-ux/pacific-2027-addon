using System;
using System.Collections.Generic;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// The game steers an aircraft firing a missile at another aircraft toward the point where missile and target would meet,
/// but lets the missile go only when the target itself is inside the launcher's firing arc. With a narrow arc (an F-22's
/// main bay: 10 degrees either side) and a target crossing ahead, the lead alone puts the target outside the arc, and the
/// aircraft flies on in range, never firing. In range, the lead is now cut back to what keeps the target inside the arc.
/// Both sides' aircraft get it.
/// </summary>
[HarmonyPatch(typeof(AlignUnitToTarget), "ComputeAimingPosition")]
internal static class NoseOnTarget
{
    private const float Margin = 4f; // degrees kept inside the edge of the arc
    private static bool _failedLogged;

    static void Postfix(AlignUnitToTarget __instance, ObjectBase ____baseObject, ref Vector3 __result)
    {
        var target = __instance._targetObject;
        if (!(____baseObject is Aircraft) || target == null || __instance._ap?._type != Ammunition.Type.Missile || !target.isAirTarget()
            || __instance._isGuidingWeapon || !Settings.NoseOnTarget.Value) return;
        try
        {
            var me = ____baseObject.transform.position;
            var toTarget = target.transform.position - me;
            if (toTarget.magnitude > __instance._ammunitionRanges.y) return; // still closing in: full lead gets it there soonest
            var aim = __result - me;
            var flatAim = new Vector3(aim.x, 0f, aim.z);
            toTarget.y = 0f;
            if (flatAim.sqrMagnitude < 0.01f || toTarget.sqrMagnitude < 0.01f) return;
            float off = Vector3.SignedAngle(flatAim, toTarget, Vector3.up); // where the target would be, right of the nose
            if (!Allowed(__instance._firingArcs, off, out float allowed)) return;
            var turned = Quaternion.AngleAxis(off - allowed, Vector3.up) * flatAim;
            __result = new Vector3(me.x + turned.x, __result.y, me.z + turned.z);
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning("Nose on target: " + e.GetBaseException().Message);
            _failedLogged = true;
        }
    }

    /// <summary>The bearing nearest to this one that a forward arc allows; false if it needs no change or no arc faces forward.</summary>
    private static bool Allowed(List<Vector2> arcs, float off, out float allowed)
    {
        allowed = off;
        if (arcs == null) return false;
        float best = float.MaxValue;
        foreach (var arc in arcs)
        {
            if (arc == Vector2.zero) return false;       // fires all round
            if (arc.x >= 0f || arc.y <= 0f) continue;    // not a forward arc
            float margin = Mathf.Min(Margin, (arc.y - arc.x) / 3f);
            float near = Mathf.Clamp(off, arc.x + margin, arc.y - margin);
            if (Mathf.Abs(near - off) >= best) continue;
            best = Mathf.Abs(near - off);
            allowed = near;
        }
        return best > 0.01f && best < float.MaxValue;
    }
}
