using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Strategy;
using HarmonyLib;
using Noesis;

namespace Pacific2027.Map;

/// <summary>
/// Logistics, Bases: the little chart of a base's sea lane shows the land around it, with the names of the countries, from the campaign's own
/// height map. The core draws only the lane and its two ends.
/// </summary>
[HarmonyPatch(typeof(ConvoysViewModel), "DrawChart")]
internal static class LaneChartLand
{
    private const double Width = 422, Height = 106, Margin = 16; // the core's
    private const double Step = 2, LabelHeight = 15;
    private static readonly Brush Land = new SolidColorBrush(Color.FromArgb(255, 74, 82, 80)), Shore = new SolidColorBrush(Color.FromArgb(255, 126, 138, 134));
    private static bool _failed;

    static void Postfix(ConvoysViewModel __instance, LogisticsReadout.LaneLine line)
    {
        if (_failed || !Settings.LaneChartLand.Value) return;
        try { Draw(__instance, line); }
        catch (Exception ex) { _failed = true; Plugin.Log.LogWarning("Land on the sea lane chart: " + ex); }
    }

    private static void Draw(ConvoysViewModel page, LogisticsReadout.LaneLine line)
    {
        var sim = CampaignSession.Sim;
        var definition = sim?.State?.Definition;
        if (definition == null || page.Base.Chart.Count == 0 || !CampaignSession.HeightsReady(definition)) return;
        var heights = CampaignSession.HeightsFor(definition);
        // the core's own frame, made the same way
        var lane = line.Lane;
        var points = lane.Segments.Select(s => (IReadOnlyList<GeoPoint>)s.Points).ToList();
        bool routed = lane.Route != null && lane.Route.Count > 0;
        if (routed) points.Add(lane.Route);
        var whole = LogisticsList.Frame(points, Width, Height, Margin);
        if (!whole.Valid) return;
        double from = ConvoysViewModel.NameWidth(line.From), to = ConvoysViewModel.NameWidth(line.To);
        bool leftToRight = !routed || whole.Map(lane.Route[0]).X <= whole.Map(lane.Route[lane.Route.Count - 1]).X;
        var frame = LogisticsList.Frame(points, Math.Max(120.0, Width - from - to), Height, Margin).Moved(leftToRight ? from : to);
        (double Lat, double Lon) Place(double x, double y)
        {
            double lon = frame._lon0 + (frame._minX + (x - frame._offsetX) / frame._scale) / frame._cos;
            return (Math.Max(-89, Math.Min(89, frame._maxY - (y - frame._offsetY) / frame._scale)), lon > 180 ? lon - 360 : lon < -180 ? lon + 360 : lon);
        }
        double At(double x, double y) { var (lat, lon) = Place(x, y); return heights.At(lat, lon); }

        var shores = Coast.Of(At, Width, Height, Step);
        if (shores.Count == 0) return;
        page.Base.Chart.Insert(0, new ChartPart { Data = Geometry.Parse(Coast.Data(shores)), Fill = Land, Stroke = Shore, Thickness = 0.8 });

        // countries: where there is room beside the names of the two ends
        if (sim.Land == null) return;
        var taken = page.Base.Labels.Select(l => (X: (double)l.Margin.Left, Y: (double)l.Margin.Top, W: (double)l.Width)).ToList();
        var named = new HashSet<string>();
        foreach (var (x, y, room) in Coast.Middles(At, Width, Height, 3))
        {
            if (room < 9 || named.Count == 4) break;
            var (lat, lon) = Place(x, y);
            string country = sim.Land.NearestCell(lat, lon, 60)?.Country;
            if (string.IsNullOrEmpty(country) || named.Contains(country)) continue;
            string text = country.ToUpperInvariant();
            double w = 8.0 * text.Length + 6, left = Math.Max(2, Math.Min(Width - w - 2, x - w / 2)), top = Math.Max(1, Math.Min(Height - LabelHeight - 1, y - LabelHeight / 2));
            if (taken.Any(t => left < t.X + t.W && t.X < left + w && top < t.Y + LabelHeight && t.Y < top + LabelHeight)) continue;
            named.Add(country); taken.Add((left, top, w));
            page.Base.Labels.Add(new ChartLabel { Text = text, Width = w, Align = TextAlignment.Center, Margin = new Thickness((float)left, (float)top, 0f, 0f) });
        }
    }
}
