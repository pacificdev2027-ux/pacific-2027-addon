using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SeaPower;
using SeapowerUI;

namespace Pacific2027.Battle;

/// <summary>The label of a submarine's or ship's waypoint also tells how deep the water is there.</summary>
[HarmonyPatch(typeof(WaypointViewModel), nameof(WaypointViewModel.ETAText), MethodType.Setter)]
internal static class WaypointDepth
{
    private const float FeetPerUnit = 220.47266f;
    private static bool _failedLogged;

    // The position's type comes from an assembly the add-on does not reference, so it is read by name.
    private static readonly PropertyInfo Position = AccessTools.Property(typeof(GeoHandleViewModel), "Position");
    private static PropertyInfo _value;

    private static GeoPosition? Where(GeoHandleViewModel handle)
    {
        object position = handle == null ? null : Position?.GetValue(handle);
        if (position == null) return null;
        if (_value == null || !_value.DeclaringType.IsInstanceOfType(position))
            _value = position.GetType().GetProperties().First(p => p.Name == "Value" && p.PropertyType == typeof(GeoPosition));
        return (GeoPosition)_value.GetValue(position);
    }

    static void Prefix(WaypointViewModel __instance, ref string value)
    {
        if (!Settings.WaypointDepth.Value) return;
        try
        {
            var unit = __instance._task?._baseObject;
            if (!(unit is Submarine || unit is Vessel)) return;
            var at = Where(__instance.WaypointHandle);
            if (at == null) return;
            float height = TerrainUtils.GetHeightAt(at.Value);
            if (height <= -9999f) return; // the seabed there is not loaded
            string line = height >= 0f ? "Land" : $"Water {-height * FeetPerUnit:#,0} ft";
            value = string.IsNullOrEmpty(value) ? line : value + "\n" + line;
        }
        catch (Exception e)
        {
            if (!_failedLogged) Plugin.Log.LogWarning("Waypoint depth: " + e.Message);
            _failedLogged = true;
        }
    }
}
