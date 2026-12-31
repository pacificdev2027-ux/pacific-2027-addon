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
/// "Sonar coverage" on the battle map, beside "Radar coverage": how far our ships, submarines, dipping helicopters and sonobuoys together
/// hear a submarine now (<see cref="SonarReach"/>), and in orange what identified enemy warships could. Full line = a noisy
/// submarine, dashed = a quiet one; the enemy's off by up to 15% (<see cref="RangeGuess"/>). As with the radars, nothing hidden is given away: an enemy's speed, and whether it pings or has its towed
/// sonar out, are not looked at, and its submarines and buoys are left out.
/// </summary>
internal sealed class BattleSonarLayer : MapRenderable
{
    private const int Number = 29;                 // free in the game's list of map layers
    private const float SecondsBetween = 1f, SecondsKept = 5f; // of real time
    private const int NewPerLook = 12;             // sums done in one look; the rest wait for the next

    private static readonly BattleSonarLayer Layer = new BattleSonarLayer();
    private static readonly BattleLayerSwitch Switch = new BattleLayerSwitch(Number, "P2027_SONAR", "Sonar coverage",
        "How far sonars together hear a submarine just below the thermal layer (330 ft down where there is none).\nGreen: your ships, submarines, dipping helicopters and sonobuoys. Orange: enemy warships whose type is identified.\nFull line: a noisy submarine. Dashed: a quiet one.\nA gap in a circle is where that ship can't hear, mostly astern; a towed sonar hears all round.\nThe enemy's are estimates, up to 15% too long or too short. Rest the mouse on a circle to see whose it is.",
        () => Settings.ShowBattleSonar, () => _next = 0);
    private static float _next;
    private static int _failures;

    private readonly List<(List<GeoPosition> Points, bool Own, bool Dashed)> _lines = new List<(List<GeoPosition>, bool, bool)>();
    private readonly Dictionary<SensorSystemSonar, (float Noisy, float Quiet, float At)> _known = new Dictionary<SensorSystemSonar, (float, float, float)>();
    private readonly List<MapHints.Edge> _edges = new List<MapHints.Edge>();
    private int _left;

    internal static IReadOnlyList<MapHints.Edge> Edges => Layer._edges;

    protected override void Render(MapRenderContext ctx)
    {
        foreach (var (points, own, dashed) in _lines)
        {
            float opacity = dashed ? 0.6f : 0.9f;
            var stroke = ctx.Palette.Stroke(MapColor.Hostile, 1.5f, opacity);
            // green for ours and orange for theirs, to tell them from the blue and red of the radars
            var (r, g, b) = own ? (0.25f, 0.85f, 0.5f) : (1f, 0.6f, 0.1f);
            stroke.R = stroke.NightR = r; stroke.G = stroke.NightG = g; stroke.B = stroke.NightB = b; stroke.A = stroke.NightA = opacity;
            if (dashed) { stroke.DashLength = 6f; stroke.GapLength = 6f; }
            ctx.Polyline(64).GizmoLayer(Number).Stroke(in stroke).Pickable(false).Vertices(points);
        }
    }

    private void Refresh()
    {
        bool show = Settings.ShowBattleSonar.Value;
        if (!show && _lines.Count == 0) return;
        _lines.Clear();
        _edges.Clear();
        if (show)
        {
            _left = NewPerLook;
            var tf = Globals._playerTaskforce;
            var ours = tf._taskforceVessels.Concat(tf._taskforceSubmarines).Concat(tf._taskforceHelicopters).Distinct()
                .Where(u => u != null && !u.IsDestroyed && !u.Disabled && u.gameObject.activeInHierarchy && u._obp?._sensorSystems != null)
                .Select(u => (u, MapHints.NameOf(u), (IEnumerable<SensorSystem>)u._obp._sensorSystems));
            var buoys = Singleton<ObjectsManager>.Instance._listOfAllObjects.OfType<Bomb>()
                .Where(b => b != null && !b.IsDestroyed && b._taskforce == tf && b._ap != null && b._ap._subType == Ammunition.Type.Sonobuoy && b.Deployed.Value)
                .Select(b => ((ObjectBase)b, MapHints.NameOf(b), (IEnumerable<SensorSystem>)b._sensors));
            Outline(ours.Concat(buoys).Select(u => (u.Item1, u.Item2, u.Item1._geoPosition, BlindSector.Yaw(u.Item1), u.Item3)), own: true);
            var theirs = tf.PlottingTable.Vehicles
                .Where(v => v?.BaseObject is Vessel s && !s.IsDestroyed && s._obp?._sensorSystems != null && v.Identified.Value && v.CurrentRelationship() == RelationsState.Hostile)
                .Select(v => (v.BaseObject, MapHints.ClassOf(v), v.Position.Value, BlindSector.Yaw(v), (IEnumerable<SensorSystem>)v.BaseObject._obp._sensorSystems));
            Outline(theirs, own: false);
            foreach (var gone in _known.Where(k => Time.realtimeSinceStartup - k.Value.At > 60f).Select(k => k.Key).ToList()) _known.Remove(gone);
        }
        MarkDirty();
    }

    private void Outline(IEnumerable<(ObjectBase Unit, string Name, GeoPosition At, float? Yaw, IEnumerable<SensorSystem> Sensors)> units, bool own)
    {
        var noisy = new List<CoverageOutline.Disc>();
        var quiet = new List<CoverageOutline.Disc>();
        foreach (var (unit, name, at, yaw, sensors) in units)
        {
            float guess = own ? 1f : RangeGuess.Sonar(unit);
            var loud = new List<(double, double, double)>();
            var soft = new List<(double, double, double)>();
            foreach (var s in sensors.OfType<SensorSystemSonar>())
            {
                var sp = s._sonar?._sp;
                // an intercept set hears pings only; ours count while they work in the water, as in the game
                if (sp == null || sp._isActiveIntercept || own && (!s.CanProduceContacts || s.SensorPosition.y > 0f)) continue;
                if (!_known.TryGetValue(s, out var k) || Time.realtimeSinceStartup - k.At > Mathf.Max(SecondsKept, 2f + _known.Count / (float)NewPerLook)) // with many buoys each waits its turn
                {
                    if (_left > 0)
                    {
                        _left--;
                        var (n, q) = SonarReach.Of(s, unit, at, own);
                        _known[s] = k = (n, q, Time.realtimeSinceStartup);
                    }
                }
                float far = k.Noisy * guess, near = k.Quiet * guess;
                var arc = BlindSector.Of(s, yaw, at);
                // each line tells only what it stands for itself, unless the two lie on each other
                bool same = far - near < 0.05f;
                if (far > 0f) { loud.Add((far, arc.From, arc.To)); _edges.Add(new MapHints.Edge(at._latitude, at._longitude, far, arc, "sonar noisy " + own, Tell(unit, name, same ? "any submarine, noisy or quiet," : "a noisy submarine", far, own))); }
                if (near > 0f) { soft.Add((near, arc.From, arc.To)); _edges.Add(new MapHints.Edge(at._latitude, at._longitude, near, arc, "sonar quiet " + own, Tell(unit, name, same ? "any submarine, noisy or quiet," : "a quiet submarine", near, own))); }
            }
            if (loud.Count > 0) noisy.Add(new CoverageOutline.Disc(at._latitude, at._longitude, loud));
            if (soft.Count > 0) quiet.Add(new CoverageOutline.Disc(at._latitude, at._longitude, soft));
        }
        Add(CoverageOutline.Of(quiet), own, true);
        Add(CoverageOutline.Of(noisy), own, false);
    }

    private static string Tell(ObjectBase unit, string name, string what, float nm, bool own)
    {
        string text = $"{(own ? "" : "Enemy ")}{name}, sonar\nHears {what} out to about {nm:0.0} nm.";
        if (own)
        {
            const float feetPerUnit = 220.47266f;
            float feet = -TerrainUtils.GetHeightAt(unit._geoPosition) * feetPerUnit, layer = -SonarReach.Layer(unit._geoPosition) * feetPerUnit;
            string side = unit is Bomb buoy ? buoy.SonoDeployState.Value.ToString() : unit is Submarine ? -unit.transform.position.y * feetPerUnit > layer ? "BelowLayer" : "AboveLayer" : "";
            string who = unit is Submarine ? "she is" : "it hangs";
            text += $"\nWater {feet:N0} ft deep; " + (layer <= 0f ? "too shallow for a layer." : $"layer at {layer:N0} ft" + (side == "AboveLayer" ? $", {who} above it." : side == "BelowLayer" ? $", {who} below it." : "."));
        }
        return text + (own ? "" : MapHints.Estimate);
    }

    private void Add(List<List<(double Lat, double Lon)>> lines, bool own, bool dashed)
    {
        foreach (var l in lines)
            if (l.Count > 1) _lines.Add((l.Select(p => new GeoPosition(p.Lat, p.Lon)).ToList(), own, dashed));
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
            catch (Exception ex) { _failures++; Plugin.Log.LogWarning("Battle sonar coverage: " + ex); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), nameof(SceneMapViewModel.Dispose))]
    internal static class DisposePatch
    {
        static void Prefix(SceneMapViewModel __instance)
        {
            try { __instance.Sources.Remove(Layer); Layer._lines.Clear(); Layer._edges.Clear(); Layer._known.Clear(); RangeGuess.Forget(); } catch (Exception ex) { Plugin.Log.LogWarning("Battle sonar coverage, end: " + ex.Message); }
        }
    }
}
