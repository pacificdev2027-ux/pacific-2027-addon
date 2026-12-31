using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// The bearings a radar or sonar covers now, for the circles on the battle map: the game's own viewing arcs (radar) and blind sector astern (sonar),
/// turned to the way the unit points. An enemy's is the course the map shows for it; while that is not known its circle stays whole.
/// </summary>
internal static class BlindSector
{
    private const float LeastKnots = 1f, KnotsPerUnit = 67.200066f * 1.94384f;
    internal static readonly (double From, double To) AllRound = (0, 360);

    /// <summary>The unit's course as the game's scene has it (0 = along its z axis), or null when we don't know it.</summary>
    internal static float? Yaw(ObjectBase unit) => unit.transform.eulerAngles.y;
    internal static float? Yaw(Vehicle seen)
    {
        var v = seen.UnityVelocityVector;
        return new Vector2(v.x, v.z).magnitude * KnotsPerUnit < LeastKnots ? (float?)null : Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;
    }

    internal static (double From, double To) Of(SensorSystemRadar radar, ObjectBase unit, float? yaw, GeoPosition at)
    {
        // The game turns the arc with the antenna, so one that goes round sees all round.
        if (yaw == null || radar._type == SensorSystemRadar.RadarType.Search && radar._degreesPerSecond != 0f) return AllRound;
        var arc = radar._horizontalViewArc;
        float mount = radar._mountObject == null ? 0f : Mathf.DeltaAngle(unit.transform.eulerAngles.y, radar._mountObject.transform.eulerAngles.y);
        return Turned(arc.x, arc.y, yaw.Value + mount, at);
    }

    internal static (double From, double To) Of(SensorSystemSonar sonar, float? yaw, GeoPosition at)
    {
        var blind = sonar._sonar._sp._baffles;
        // the blind sector goes from x to y, so what is heard goes from y to x
        return yaw == null || blind == Vector2.zero ? AllRound : Turned(blind.y, blind.x, yaw.Value, at);
    }

    /// <summary>Covered clockwise from one angle off the bow to the other.</summary>
    private static (double From, double To) Turned(float from, float to, float yaw, GeoPosition at)
    {
        if (to <= from) to += 360f;
        if (to - from >= 359.5f) return AllRound;
        double ahead = Utils.UnityYawToTrueHeading(yaw, at);
        return (ahead + from, ahead + to);
    }
}
