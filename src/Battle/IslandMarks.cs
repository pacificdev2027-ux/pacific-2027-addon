using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using MapControl;
using Newtonsoft.Json.Linq;
using Pacific2027.Map;
using SeaPower;
using SeaPower.LiveMap;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Small islands on the battle map. Zoomed out, the game draws land from a picture with one point every 3 nm, which has none of them and takes no
/// terrain edits. Their shoreline (terrain/islands.json, from tools/islands/make_islands.py) is drawn in a line of fixed width, so that each stays
/// a dot of land at any zoom; the hint names it.
/// </summary>
internal sealed class IslandMarks : MapRenderable
{
    private static readonly IslandMarks Layer = new IslandMarks();
    private static List<(string Name, List<GeoPosition> Shore, double Lat, double Lon, double Nm)> _islands;
    private static float _next;
    private static bool _failed;

    private static void Failed(Exception e) { _failed = true; Plugin.Log.LogWarning("Island marks: " + e); }

    private static List<(string Name, List<GeoPosition> Shore, double Lat, double Lon, double Nm)> Islands
    {
        get
        {
            if (_islands != null) return _islands;
            _islands = new List<(string, List<GeoPosition>, double, double, double)>();
            string file = Path.Combine(Application.streamingAssetsPath, "Pacific2027Addon", "terrain", "islands.json");
            if (!File.Exists(file)) return _islands;
            foreach (var i in JArray.Parse(File.ReadAllText(file)))
            {
                var shore = i["shore"].Select(p => new GeoPosition((double)p[0], (double)p[1])).ToList();
                double lat = (double)i["lat"], lon = (double)i["lon"];
                _islands.Add(((string)i["name"], shore, lat, lon, shore.Max(p => CoverageOutline.From(lat, lon, p._latitude, p._longitude).Nm)));
            }
            return _islands;
        }
    }

    internal static string At(double lat, double lon, double reach)
    {
        if (_failed || !Settings.IslandMarks.Value) return null;
        foreach (var i in Islands)
            if (CoverageOutline.From(i.Lat, i.Lon, lat, lon).Nm <= Math.Max(reach, i.Nm)) return i.Name;
        return null;
    }

    protected override void Render(MapRenderContext ctx)
    {
        if (_failed || !Settings.IslandMarks.Value) return;
        foreach (var i in Islands)
        {
            var stroke = ctx.Palette.Stroke(MapColor.Neutral, 4f, 0.85f);
            stroke.R = stroke.NightR = 0.62f; stroke.G = stroke.NightG = 0.66f; stroke.B = stroke.NightB = 0.62f; stroke.A = stroke.NightA = 0.85f;
            ctx.Polyline(20).GizmoLayer(30).Stroke(in stroke).Pickable(false).Vertices(i.Shore);
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), "Update")]
    internal static class TickPatch
    {
        static void Postfix(SceneMapViewModel __instance)
        {
            if (_failed || Globals._playerTaskforce == null || Globals._mainGameViewModel == null || Time.realtimeSinceStartup < _next) return;
            try
            {
                _next = Time.realtimeSinceStartup + 2f;
                if (!__instance.Sources.Contains(Layer)) { _ = Islands; __instance.Sources.Add(Layer); }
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
