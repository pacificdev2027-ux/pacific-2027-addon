using System;
using System.Collections.Generic;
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
/// A cross on the battle map where our anti-ship and cruise missiles ended short of their target. The map shows an enemy's defensive missiles only
/// if a sensor of ours sees them, so a salvo shot down far from our ships just vanished. Resting the mouse on a cross tells how many and what they were
/// sent at, as far as we know that. The crosses go after ten minutes.
/// </summary>
internal sealed class LostMissiles : MapRenderable
{
    private const float NmPerUnit = 0.036285132f;
    private const double Together = 2.5, Arm = 0.25, Reach = 0.7, Seconds = 600;   // nm, nm, s

    private sealed class Spot { internal double Lat, Lon, At; internal int Count, Ground; internal readonly List<string> Targets = new List<string>(); }

    private static readonly LostMissiles Layer = new LostMissiles();
    private static readonly List<Spot> Spots = new List<Spot>();
    private static float _next;
    private static int _failures;

    private static void Failed(Exception e) { _failures++; Plugin.Log.LogWarning("Lost missiles: " + e); }

    private static double Nm(Spot s, double lat, double lon) => CoverageOutline.From(s.Lat, s.Lon, lat, lon).Nm;

    /// <summary>What to say about a cross here, or null.</summary>
    internal static string At(double lat, double lon, double reach)
    {
        Spot best = null;
        double least = Math.Max(reach, Reach);
        foreach (var s in Spots) { double off = Nm(s, lat, lon); if (off <= least) { least = off; best = s; } }
        if (best == null || !Settings.LostMissileMarks.Value) return null;
        return $"{best.Count} of your missiles {(best.Count == 1 ? "was" : "were")} lost here, on the way to {string.Join(", ", best.Targets)}.\n" +
            (best.Ground == best.Count ? "They flew into the ground: there was high ground in the way."
            : best.Ground > 0 ? $"{best.Ground} flew into the ground; the rest were most likely shot down."
            : "Most likely shot down. The map shows the enemy's own missiles only while one of your sensors sees them.");
    }

    protected override void Render(MapRenderContext ctx)
    {
        foreach (var s in Spots)
        {
            var stroke = ctx.Palette.Stroke(MapColor.Hostile, 1.5f, 0.9f);
            double lat = Arm / 60, lon = lat / Math.Max(0.1, Math.Cos(s.Lat * Math.PI / 180));
            foreach (int way in new[] { 1, -1 })
                ctx.Polyline(2).GizmoLayer(30).Stroke(in stroke).Pickable(false)
                    .Vertices(new List<GeoPosition> { new GeoPosition(s.Lat - lat, s.Lon - way * lon), new GeoPosition(s.Lat + lat, s.Lon + way * lon) });
        }
    }

    [HarmonyPatch(typeof(Missile), nameof(Missile.destroyObject))]
    internal static class EndPatch
    {
        static void Prefix(Missile __instance, double ____flightStartTime, ObjectBase ____initialSetTargetObject)
        {
            if (_failures > 2 || !Settings.LostMissileMarks.Value || ____flightStartTime < 0) return;
            try
            {
                var m = __instance;
                if (!m.IsPlayerObject || m._ap == null || m._geoPosition == null) return;
                var target = m.CurrentIntendedTargetObject != null ? m.CurrentIntendedTargetObject : ____initialSetTargetObject;
                if (target == null || !(target is Vessel) && !(target is LandUnit)) return;
                if ((target.transform.position - m.transform.position).magnitude * NmPerUnit < 1f) return;   // there: a hit, or close enough to see
                var known = target.GetMapVehicle(Globals._playerTaskforce);
                string name = known == null ? "its target" : known.Identified.Value ? MapHints.ClassOf(known) : "an unidentified contact";
                double lat = m._geoPosition._latitude, lon = m._geoPosition._longitude, now = GameTime.missionElapsedTime;
                var spot = Spots.Find(s => now - s.At < Seconds && Nm(s, lat, lon) < Together);
                if (spot == null) Spots.Add(spot = new Spot { Lat = lat, Lon = lon });
                if (!spot.Targets.Contains(name)) spot.Targets.Add(name);
                float ground = TerrainUtils.GetRealHeightInMetersAt(new GeoPosition(m.transform.position));
                if (ground > 0 && Utils.unityHeightToMeter(m.transform.position.y) < ground + 15) spot.Ground++;
                spot.Count++;
                spot.At = now;
                _next = 0;
            }
            catch (Exception e) { Failed(e); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), "Update")]
    internal static class TickPatch
    {
        static void Postfix(SceneMapViewModel __instance)
        {
            if (_failures > 2 || Globals._playerTaskforce == null || Globals._mainGameViewModel == null || Time.realtimeSinceStartup < _next) return;
            try
            {
                _next = Time.realtimeSinceStartup + 2f;
                if (!__instance.Sources.Contains(Layer)) __instance.Sources.Add(Layer);
                double now = GameTime.missionElapsedTime;
                if (!Settings.LostMissileMarks.Value) Spots.Clear();
                Spots.RemoveAll(s => now - s.At > Seconds || now < s.At - 1);
                Layer.MarkDirty();
            }
            catch (Exception e) { Failed(e); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), nameof(SceneMapViewModel.Dispose))]
    internal static class DisposePatch
    {
        static void Prefix(SceneMapViewModel __instance)
        {
            try { __instance.Sources.Remove(Layer); } catch (Exception e) { Failed(e); }
        }
    }
}
