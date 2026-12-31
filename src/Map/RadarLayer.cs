using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Mirror;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;
using MapControl;
using Noesis;
using SeaPower;
using SeapowerUI.ViewModels;

namespace Pacific2027.Map;

/// <summary>
/// "Radar coverage" in the map's Layers menu: the outer edge of what our bases, ships and aircraft see together, from the
/// ranges the campaign itself detects with (<see cref="Detection.SensorsOf"/>, so EMCON, weather and radars knocked out
/// count). Full line = aircraft, dashed = ships. In the enemy's colour the same for what we know of: their bases, and
/// identified warships seen in the last hours, with the campaign's standard ranges; nothing hidden is given away.
/// </summary>
internal sealed class RadarLayer
{
    internal static RadarLayer Current;

    private const double SecondsBetween = 1.0;   // of real time: movers are always moving a little
    private const double ContactHours = 6;       // an older sighting says little about where a ship is
    private const double NoRadarNm = 30;         // eyes only (EMCON silent, submarines): not radar coverage

    private sealed class Source { public GeoPoint At; public double AirNm, SeaNm; public string Tip; }

    private Grid _root;
    private MapPanel _layer;
    private float _next;
    private int _signature;
    private bool _drawn;

    internal void Attach()
    {
        _layer = MapBinding.Bind(new MapPanel());
        _root = new Grid();
        _root.Children.Add(_layer);
        Singleton<CampaignViewModel>.Instance.Map.Map.ForegroundElements.Add(_root);
    }

    internal void Detach()
    {
        if (_root != null && Singleton<CampaignViewModel>.InstanceExists())
            Singleton<CampaignViewModel>.Instance.Map?.Map?.ForegroundElements.Remove(_root);
        _root = null;
        _layer = null;
    }

    internal void Refresh()
    {
        if (_layer == null) return;
        var sim = CampaignSession.Sim;
        if (sim == null || !Settings.ShowRadarCoverage.Value)
        {
            if (_drawn) { _layer.Children.Clear(); _drawn = false; }
            _next = 0;
            return;
        }
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (now < _next || _layer.ParentMap == null) return;
        _next = now + (float)SecondsBetween;

        var ours = Ours(sim.State, sim.Detection);
        var theirs = Theirs(sim.State, sim.Catalog);
        int signature = 17;
        foreach (var s in ours.Concat(theirs))
            signature = unchecked((((signature * 31 + (int)Math.Round(s.At.Lat * 20)) * 31 + (int)Math.Round(s.At.Lon * 20)) * 31 + (int)s.AirNm) * 31 + (int)s.SeaNm);
        signature = unchecked(signature * 31 + ours.Count);
        if (_drawn && signature == _signature) return;
        _signature = signature;
        _drawn = true;
        _layer.Children.Clear();
        Draw(theirs, GameMapColors.Hostile.A > 0 ? GameMapColors.Hostile : Color.FromArgb(255, 255, 60, 60));
        Draw(ours, GameMapColors.Friendly.A > 0 ? GameMapColors.Friendly : Color.FromArgb(255, 60, 120, 255));
    }

    private static List<Source> Ours(CampaignState state, Detection detection)
    {
        // Two views of the same list of sensors, in the same order: one has the ranges, the other says whose they are.
        var sensors = detection.SensorsOf(state.PlayerSideId);
        var keys = detection.LooksOf(state.PlayerSideId);
        var list = new List<Source>();
        for (int i = 0; i < sensors.Count; i++)
        {
            var (at, p) = sensors[i];
            string name = null;
            if (i < keys.Count && int.TryParse(keys[i].Key.Substring(1), out int id))
                name = keys[i].Key[0] == 'm' ? state.Mover(id)?.Name : id >= 0 && id < state.Definition.bases.Count ? state.Definition.bases[id].name : null;
            Add(list, at, p, name, null);
        }
        return list;
    }

    private static List<Source> Theirs(CampaignState state, DynamicCampaignMod.Core.Data.IUnitCatalog catalog)
    {
        var list = new List<Source>();
        string me = state.PlayerSideId;
        var enemies = new HashSet<string>(state.Definition.sides.Select(s => s.id).Where(id => !state.IsPlayerSide(id)));
        foreach (var b in state.Definition.bases)
            if (state.OwnerOf(b.id) is string owner && enemies.Contains(owner))
                Add(list, state.Position(b), SensorProfile.Base, b.name, $"An early-warning radar bought for the base would reach {SensorProfile.BaseWithRadar.AirNm:0} nm.");
        foreach (var c in state.IntelOf(me).Contacts.Values)
        {
            double age = (state.Now - c.LastSeen).TotalHours;
            if (!c.Identified || c.Kind != ContactKind.Surface || c.Convoy || c.IsDatum || age > ContactHours || c.SideId == null || !enemies.Contains(c.SideId)) continue;
            var p = c.Units.Select(u => Detection.FlatShipSensors(catalog.Ship(u), catalog.IsSubmarine(u))).DefaultIfEmpty(SensorProfile.Ship).Aggregate(SensorProfile.Max);
            Add(list, c.Position, p, c.Name, $"Where it was last seen, {age:0.0} h ago. Less if its radars are off.");
        }
        return list;
    }

    private static void Add(List<Source> list, GeoPoint at, SensorProfile p, string name, string note)
    {
        double air = p.AirNm >= NoRadarNm ? p.AirNm : 0, sea = p.SurfaceNm >= NoRadarNm ? p.SurfaceNm : 0;
        if (air <= 0) return;
        list.Add(new Source
        {
            At = at, AirNm = air, SeaNm = sea,
            Tip = $"{name ?? "Radar"}: sees aircraft out to about {air:0} nm" + (sea > 0 ? $", ships to {sea:0} nm" : "")
                  + "\nShorter against stealthy or low-flying aircraft." + (note != null ? "\n" + note : ""),
        });
    }

    private void Draw(List<Source> sources, Color c)
    {
        var air = sources.Select(s => new CoverageOutline.Disc(s.At.Lat, s.At.Lon, s.AirNm)).ToList();
        var sea = sources.Select(s => new CoverageOutline.Disc(s.At.Lat, s.At.Lon, s.SeaNm)).ToList();
        Lines(CoverageOutline.Of(sea), new SolidColorBrush(Color.FromArgb(110, c.R, c.G, c.B)), 1f, "4,4");
        Lines(CoverageOutline.Of(air), new SolidColorBrush(Color.FromArgb(200, c.R, c.G, c.B)), 1.5f, null);

        var text = new SolidColorBrush(Color.FromArgb(255, (byte)(c.R + (255 - c.R) / 2), (byte)(c.G + (255 - c.G) / 2), (byte)(c.B + (255 - c.B) / 2)));
        for (int i = 0; i < sources.Count; i++)
        {
            if (!CoverageOutline.NorthIsOpen(air, i)) continue;
            var (lat, lon) = CoverageOutline.Edge(air[i], 0);
            var label = new Border
            {
                Child = MapLabels.Sized(new TextBlock { Text = $"{sources[i].AirNm:0} nm", Foreground = text }, 10f),
                Background = new SolidColorBrush(Color.FromArgb(160, 20, 20, 20)), Padding = new Thickness(3f, 0f, 3f, 1f), ToolTip = sources[i].Tip,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            _layer.Children.Add(label);
            MapPanel.SetLocation(label, GameGeo.Location(new GeoPoint(lat, lon)));
        }
    }

    private void Lines(List<List<(double Lat, double Lon)>> lines, SolidColorBrush brush, float width, string dashes)
    {
        foreach (var points in lines)
        {
            var first = new GeoPoint(points[0].Lat, points[0].Lon);
            var line = MapBinding.Bind(new MapPolyline { Stroke = brush, StrokeThickness = width, IsHitTestVisible = false });
            if (dashes != null) line.StrokeDashArray = dashes;
            _layer.Children.Add(line);
            if (line.ParentMap == null) line.ParentMap = _layer.ParentMap;
            line.Locations = points.Select(p => GameGeo.PositionAlong(first, new GeoPoint(p.Lat, p.Lon))).ToArray();
        }
    }

    /// <summary>The switch in the LAYERS list of the map tools, second from the top: at the end it was not found.</summary>
    [HarmonyPatch(typeof(IntelLayers), nameof(IntelLayers.MakeLayers))]
    internal static class MenuPatch
    {
        static void Postfix(List<IntelToggle> __result)
        {
            try
            {
                __result.Insert(Math.Min(1, __result.Count), IntelLayers.Toggle("Radar coverage",
                    "how far our radars see together: full line aircraft, dashed ships; in red what the enemy's bases and the warships we know of see. Hover a range for whose it is. Off by default.",
                    "M 11,19 L 11,11 M 7,19 L 15,19 M 6,6 A 7,7 0 0 0 6,16 M 16,6 A 7,7 0 0 1 16,16 M 11,10 A 1,1 0 1 1 10.9,10",
                    () => Settings.ShowRadarCoverage.Value, v => Settings.ShowRadarCoverage.Value = v));
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Radar coverage switch: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(DynamicCampaignMod.UI.CampaignUI), nameof(DynamicCampaignMod.UI.CampaignUI.Attach))]
    internal static class AttachPatch
    {
        internal static void Postfix()
        {
            try { Current?.Detach(); Current = new RadarLayer(); Current.Attach(); }
            catch (Exception ex) { Plugin.Log.LogWarning("Radar coverage could not attach: " + ex.Message); Current = null; }
        }
    }

    [HarmonyPatch(typeof(DynamicCampaignMod.UI.CampaignUI), nameof(DynamicCampaignMod.UI.CampaignUI.Detach))]
    internal static class DetachPatch
    {
        static void Prefix() { try { Current?.Detach(); } catch { } Current = null; }
    }

    [HarmonyPatch(typeof(DynamicCampaignMod.UI.CampaignUI), nameof(DynamicCampaignMod.UI.CampaignUI.Tick))]
    internal static class TickPatch
    {
        private static int _failures;
        static void Postfix()
        {
            try { Current?.Refresh(); _failures = 0; }
            catch (Exception ex) { if (_failures++ < 3) Plugin.Log.LogWarning("Radar coverage: " + ex); }
        }
    }
}
