using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using MapControl;
using Pacific2027.Map;
using SeaPower;
using SeaPower.LiveMap;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// "Radar coverage" on the battle map, a layer in the map's own layer list: the outer edge of what our radars that are
/// switched on see together, and in the enemy's colour what the identified enemy units could see from where the map
/// shows them. Full line = a fighter-sized aircraft flying high, dashed = a large ship. The ranges are the game's own
/// (radar data and radar horizon), the enemy's off by up to 15% (<see cref="RangeGuess"/>); jamming, weather and stealth are left out. Nothing hidden is given away: whether an
/// enemy radar is on or damaged is not looked at.
/// </summary>
internal sealed class BattleRadarLayer : MapRenderable
{
    private const int Number = 30;                 // free in the game's list of map layers
    private const float NmPerUnit = 0.036285132f, UnitsPerMetre = 0.0148809375f;
    private const float FighterRcs = 5f, ShipRcs = 10000f;                     // as in the game's Encyclopedia
    private const float HighMetres = 9000f, ShipMetres = 20f;
    private const float SecondsBetween = 1f;       // of real time

    private static readonly BattleRadarLayer Layer = new BattleRadarLayer();
    private static readonly BattleLayerSwitch Switch = new BattleLayerSwitch(Number, "P2027_RADAR", "Radar coverage",
        "How far radars see together.\nBlue: yours that are switched on. Red: enemy units whose type is identified, whether their radar is on or not.\nFull line: a fighter at 30,000 ft. Dashed: a large ship.\nA gap in a circle is where that radar can't look.\nLess against stealthy or low-flying aircraft. The enemy's are estimates, up to 15% too long or too short. Rest the mouse on a circle to see whose it is.",
        () => Settings.ShowBattleRadar, () => _next = 0);
    private static float _next;
    private static int _failures;

    private readonly List<(List<GeoPosition> Points, MapColor Color, bool Dashed)> _lines = new List<(List<GeoPosition>, MapColor, bool)>();

    private readonly List<MapHints.Edge> _edges = new List<MapHints.Edge>();

    internal static IReadOnlyList<MapHints.Edge> Edges => Layer._edges;

    protected override void Render(MapRenderContext ctx)
    {
        foreach (var (points, color, dashed) in _lines)
        {
            var stroke = ctx.Palette.Stroke(color, 1.5f, dashed ? 0.55f : 0.9f);
            if (dashed) { stroke.DashLength = 6f; stroke.GapLength = 6f; }
            ctx.Polyline(64).GizmoLayer(Number).Stroke(in stroke).Pickable(false).Vertices(points);
        }
    }

    private void Refresh()
    {
        bool show = Settings.ShowBattleRadar.Value;
        if (!show && _lines.Count == 0) return;
        _lines.Clear();
        _edges.Clear();
        if (show)
        {
            var tf = Globals._playerTaskforce;
            var ours = tf._taskforceVessels.Concat(tf._taskforceSubmarines).Concat(tf._taskforceAircraft).Concat(tf._taskforceHelicopters).Concat(tf._taskforceLandUnits)
                .Distinct().Where(u => u != null && !u.IsDestroyed && !u.Disabled && u.gameObject.activeInHierarchy);
            Outline(ours.Select(u => (u, MapHints.NameOf(u), u._geoPosition, BlindSector.Yaw(u))), MapColor.Friendly, own: true);
            var theirs = tf.PlottingTable.Vehicles
                .Where(v => v?.BaseObject != null && !v.BaseObject.IsDestroyed && !(v.BaseObject is WeaponBase) && !(v.BaseObject is Submarine)
                            && v.Identified.Value && v.CurrentRelationship() == RelationsState.Hostile)
                .Select(v => (v.BaseObject, MapHints.ClassOf(v), v.Position.Value, BlindSector.Yaw(v)));
            Outline(theirs, MapColor.Hostile, own: false);
        }
        MarkDirty();
    }

    private void Outline(IEnumerable<(ObjectBase Unit, string Name, GeoPosition At, float? Yaw)> units, MapColor color, bool own)
    {
        var air = new List<CoverageOutline.Disc>();
        var sea = new List<CoverageOutline.Disc>();
        foreach (var (unit, name, at, yaw) in units)
        {
            float guess = own ? 1f : RangeGuess.Radar(unit);
            // each line tells only what it stands for itself
            string Tell(string what, float nm) => $"{(own ? "" : "Enemy ")}{name}, radar\nSees {what} out to about {nm:0} nm." + (own ? "" : "\nWhether its radar is on is not known." + MapHints.Estimate);
            var high = new List<(double, double, double)>();
            var low = new List<(double, double, double)>();
            foreach (var (radar, airFull, seaFull) in Ranges(unit, own))
            {
                float airNm = airFull * guess, seaNm = seaFull * guess;
                var arc = BlindSector.Of(radar, unit, yaw, at);
                if (airNm > 0) { high.Add((airNm, arc.From, arc.To)); _edges.Add(new MapHints.Edge(at._latitude, at._longitude, airNm, arc, "radar air " + own, Tell("a fighter at 30,000 ft", airNm))); }
                if (seaNm > 0) { low.Add((seaNm, arc.From, arc.To)); _edges.Add(new MapHints.Edge(at._latitude, at._longitude, seaNm, arc, "radar sea " + own, Tell("a large ship", seaNm))); }
            }
            if (high.Count > 0) air.Add(new CoverageOutline.Disc(at._latitude, at._longitude, high));
            if (low.Count > 0) sea.Add(new CoverageOutline.Disc(at._latitude, at._longitude, low));
        }
        Add(CoverageOutline.Of(sea), color, true);
        Add(CoverageOutline.Of(air), color, false);
    }

    private void Add(List<List<(double Lat, double Lon)>> lines, MapColor color, bool dashed)
    {
        foreach (var l in lines)
            if (l.Count > 1) _lines.Add((l.Select(p => new GeoPosition(p.Lat, p.Lon)).ToList(), color, dashed));
    }

    /// <summary>How far each of the unit's search radars sees (nm): a fighter flying high, a large ship.</summary>
    private static IEnumerable<(SensorSystemRadar Radar, float Air, float Sea)> Ranges(ObjectBase unit, bool own)
    {
        var radars = unit._obp?._searchRadarSystems;
        if (radars == null) yield break;
        foreach (var r in radars)
        {
            var rp = r?._radar?._rp;
            if (rp == null || own && !r.CanProduceContacts) continue;
            // An enemy aircraft's height is not always known to us: take a usual one.
            float height = !own && unit.IsAirUnit ? HighMetres * UnitsPerMetre : r.SensorPosition.y;
            float To(float rcs, float metres) => Mathf.Min(rp._maxRange, Mathf.Min(RadarCalculator.getRadarHorizon(height, metres * UnitsPerMetre),
                RadarCalculator.GetFCRDetectionRange(r.SensorPosition, rcs, rp._waveLength, rp._gainFactor, rp._peakPower, new List<SensorSystemECM>(), rp._frequency, unit._crew, rp._jamResistance)));
            float air = 0, sea = 0;
            if (rp._role != RadarParameters.Role.Surface) air = To(FighterRcs, HighMetres);
            if (rp._role != RadarParameters.Role.Air) sea = To(ShipRcs, ShipMetres);
            yield return (r, air * NmPerUnit, sea * NmPerUnit);
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), "Update")]
    internal static class TickPatch
    {
        static void Postfix(SceneMapViewModel __instance)
        {
            if (_failures > 2 || Globals._playerTaskforce == null || Globals._mainGameViewModel == null) return;
            try
            {
                if (!__instance.Sources.Contains(Layer)) { Switch.Add(); __instance.Sources.Add(Layer); _next = 0; }
                if (Time.realtimeSinceStartup < _next) return;
                _next = Time.realtimeSinceStartup + SecondsBetween;
                Switch.Add();
                Layer.Refresh();
            }
            catch (Exception ex) { _failures++; Plugin.Log.LogWarning("Battle radar coverage: " + ex); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), nameof(SceneMapViewModel.Dispose))]
    internal static class DisposePatch
    {
        static void Prefix(SceneMapViewModel __instance)
        {
            try { __instance.Sources.Remove(Layer); Layer._lines.Clear(); Layer._edges.Clear(); RangeGuess.Forget(); } catch (Exception ex) { Plugin.Log.LogWarning("Battle radar coverage, end: " + ex.Message); }
        }
    }
}
