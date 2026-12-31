using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Intel;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Mirror;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.Map;
using MapControl;
using Noesis;
using Pacific2027.Missiles;
using Pacific2027.State;
using SeaPower;
using SeapowerUI.ViewModels;
using Task = System.Threading.Tasks.Task;

namespace Pacific2027.Map;

/// <summary>
/// Hazard warnings on the strategic map, drawn without opening the weather or intel panels:
/// <list type="bullet">
/// <item>Dangerous weather from the core's own weather model: every tracked gale, storm or typhoon (34 kn and up,
/// i.e. sea state 7+) shaded out to its gale radius, plus any other stretch of sea at sea state 7+ (monsoon surges,
/// winter gales) outlined. Labelled with what it does under the core's rules (C3: decks closed at sea state 8 or in a
/// typhoon, airfields closed in a typhoon, patrol craft in port at 7+, speed caps). Gone when it passes.</item>
/// <item>Enemy satellite passes over our surface groups at sea, from the core's <see cref="SatelliteWatch"/> (the same
/// orbits and swaths whose passes fix our groups): one label per group, "Enemy KH-11 pass in 1.2 h" / "overhead now".</item>
/// </list>
/// Same wanted-dictionary pattern as <see cref="InterceptLayer"/>, refreshed from the same campaign tick.
/// </summary>
internal sealed class WarningLayer
{
    internal static WarningLayer Current;

    private static readonly CultureInfo En = CultureInfo.InvariantCulture;
    private const double RoughGridDeg = 1.0;
    private const int RoughSeaState = 7;            // StormRules.StormSeaState / WeatherZones.PatrolInPortSeaState
    private const double SeenShownHours = 1.0;      // "seen 0.4 h ago" stays this long after a pass

    private sealed class Item
    {
        public MapPolygon Area;
        public Border Label;
        public TextBlock Text;
        public object Shape;     // what Area.Locations were built from (rebuilt only when it changes)
    }

    /// <summary>One area of dangerous weather (a tracked system or a patch of rough sea).</summary>
    private sealed class Hazard
    {
        public string Key;
        public List<GeoPoint> Outline;
        public GeoPoint LabelAt;
        public string Text;
        public string Tip;
        public Rgba Colour;
    }

    private Grid _root;
    private MapPanel _layer;
    private Border _legend;
    private TextBlock _legendText;
    private readonly Dictionary<string, Item> _items = new Dictionary<string, Item>();
    private SolidColorBrush _hostileText, _warnText;
    private static readonly SolidColorBrush LabelBack = new SolidColorBrush(Color.FromArgb(185, 20, 20, 20));
    private static readonly Dictionary<uint, SolidColorBrush> Brushes = new Dictionary<uint, SolidColorBrush>();

    // Weather is worked out once per campaign hour, off the UI thread.
    private DateTime _wxHour = DateTime.MinValue;
    private Task<List<Hazard>> _wxTask;
    private List<Hazard> _hazards = new List<Hazard>();
    private int _wxFailures;

    internal void Attach()
    {
        Color h = GameMapColors.Hostile.A > 0 ? GameMapColors.Hostile : Color.FromArgb(255, 255, 60, 60);
        _hostileText = new SolidColorBrush(Color.FromArgb(255, (byte)(h.R + (255 - h.R) / 2), (byte)(h.G + (255 - h.G) / 2), (byte)(h.B + (255 - h.B) / 2)));
        _warnText = new SolidColorBrush(Color.FromArgb(255, 255, 200, 90));
        _layer = MapBinding.Bind(new MapPanel());
        _legendText = MapLabels.Sized(new TextBlock { Foreground = new SolidColorBrush(Color.FromArgb(255, 225, 225, 225)) }, 11f);
        _legend = new Border
        {
            Child = _legendText, Background = LabelBack, Padding = new Thickness(5f, 2f, 5f, 3f),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(12f, 0f, 0f, 70f), Visibility = Visibility.Collapsed,
        };
        _root = new Grid();
        _root.Children.Add(_layer);
        _root.Children.Add(_legend);
        Singleton<CampaignViewModel>.Instance.Map.Map.ForegroundElements.Add(_root);
    }

    internal void Detach()
    {
        if (_root != null && Singleton<CampaignViewModel>.InstanceExists())
            Singleton<CampaignViewModel>.Instance.Map?.Map?.ForegroundElements.Remove(_root);
        _root = null;
        _layer = null;
        _items.Clear();
    }

    /// <summary>Rebuilds what is shown (called with the intercept overlay, a few times a second).</summary>
    internal void Refresh()
    {
        if (_layer == null) return;
        var sim = CampaignSession.Sim;
        var wanted = new Dictionary<string, Action<Item>>();
        var legend = new List<string>();
        if (sim != null)
        {
            if (Settings.ShowWeatherOverlay.Value) DescribeWeather(sim, wanted, legend);
            if (Settings.ShowSatellitePasses.Value) DescribeSatellites(sim, wanted, legend);
        }

        foreach (var key in _items.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
        {
            var it = _items[key];
            if (it.Area != null) _layer.Children.Remove(it.Area);
            if (it.Label != null) _layer.Children.Remove(it.Label);
            _items.Remove(key);
        }
        foreach (var kv in wanted)
        {
            if (!_items.TryGetValue(kv.Key, out var it)) _items[kv.Key] = it = new Item();
            kv.Value(it);
        }

        string text = string.Join("\n", legend);
        _legend.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_legendText.Text != text) _legendText.Text = text;
    }

    // ---------------------------------------------------------------- weather

    private void DescribeWeather(CampaignSim sim, Dictionary<string, Action<Item>> wanted, List<string> legend)
    {
        var state = sim.State;
        DateTime hour = WeatherTimeline.HourOf(state.Now);
        if (_wxTask != null && _wxTask.IsCompleted)
        {
            if (_wxTask.Status == TaskStatus.RanToCompletion) { _hazards = _wxTask.Result; _wxFailures = 0; }
            else if (_wxFailures++ < 3) Plugin.Log.LogWarning("Weather overlay: " + _wxTask.Exception?.GetBaseException().Message);
            _wxTask = null;
        }
        if (_wxTask == null && hour != _wxHour)
        {
            _wxHour = hour;
            var definition = state.Definition;
            var model = WeatherModel.For(state);
            var nav = sim.Nav;
            _wxTask = Task.Run(() => Hazards(model, definition?.bounds ?? model.Bounds, nav, hour));
        }

        foreach (var hz in _hazards)
        {
            var h = hz;
            wanted["w" + h.Key] = it => ShowArea(it, h);
        }
        if (_hazards.Count > 0)
            legend.Add("Weather: shaded = gale or worse (sea state 7+). Patrol craft stay in port; 8+ or typhoon: carrier decks closed; typhoon: airfields closed too.");
    }

    /// <summary>The dangerous weather at <paramref name="hour"/> (runs off the UI thread).</summary>
    private static List<Hazard> Hazards(WeatherModel model, DynamicCampaignMod.Core.Data.GeoBounds bounds, NavGrid nav, DateTime hour)
    {
        var list = new List<Hazard>();
        var systems = new List<(GeoPoint Centre, double ReachNm)>();

        // 1. Tracked systems (tropical cyclones, gales) at gale force or more: shaded out to the gale radius.
        foreach (var r in model.Storms(hour, 0))
        {
            var now = r.Now;
            if (now.WindKn < WeatherModel.GaleKn || now.GaleRadiusNm <= 0) continue;
            bool tropical = r.Kind == StormKind.Tropical && !now.Category.StartsWith("Post", StringComparison.Ordinal);
            bool typhoon = tropical && now.WindKn >= WeatherModel.TyphoonKn;
            int sea = Weather.SeaState(now.WindKn);
            var card = StormCard.Of(r);
            int cut = now.Category.IndexOf(" (", StringComparison.Ordinal);
            string kind = cut > 0 ? now.Category.Substring(0, cut) : now.Category;   // "Typhoon", "Gale", "Storm"...
            string what = r.Name != null ? kind + " " + r.Name : kind;
            string effect = typhoon ? "no flying, decks closed" : sea >= WeatherZones.DecksClosedSeaState ? "decks closed" : "patrol craft in port";
            var tip = new List<string>
            {
                $"{card.Category} · {card.Figures}" + (card.Moving != null ? " · " + card.Moving : ""),
                $"Gale-force winds (34 kn, sea state 7+) out to {Math.Round(now.GaleRadiusNm / 5) * 5:0} nm from the centre; sea state {sea} near the centre.",
            };
            if (typhoon)
            {
                tip.Add("Inside the typhoon (winds 41 kn+): airfields closed (flights divert to the nearest open field), carrier decks closed.");
                tip.Add("AI groups turn away or home rather than sail into it; plan your routes round it.");
            }
            tip.AddRange(SeaEffects(sea, typhoon));
            tip.Add($"Ends about {TimeText.At(r.Dies)} at the latest.");
            systems.Add((now.Point, now.GaleRadiusNm));
            list.Add(new Hazard
            {
                Key = "s" + r.Id, Outline = Circle(now.Point, now.GaleRadiusNm), LabelAt = now.Point,
                Text = $"{what} · sea state {sea} · {effect}", Tip = string.Join("\n", tip),
                Colour = StormCard.ColourOf(now.WindKn, tropical),
            });
        }

        // 2. Other rough seas (monsoon surges, winter gales) not under a tracked system: outlined patches.
        var grid = model.Grid(bounds, RoughGridDeg, hour);
        int rows = grid.Rows, cols = grid.Cols;
        var rough = new bool[rows * cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                ref var s = ref grid.At(r, c);
                if (s.SeaState < RoughSeaState && !s.Typhoon) continue;
                if (nav != null && !nav.IsWater(s.Point)) continue;
                var p = s.Point;
                if (systems.Any(x => GeoPoint.DistanceNm(x.Centre, p) <= x.ReachNm + 60)) continue;
                rough[r * cols + c] = true;
            }
        var seen = new bool[rows * cols];
        var stack = new Stack<int>();
        for (int start = 0; start < rough.Length; start++)
        {
            if (!rough[start] || seen[start]) continue;
            var cells = new List<int>();
            seen[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                cells.Add(i);
                int r = i / cols, c = i % cols;
                for (int dr = -1; dr <= 1; dr++)
                    for (int dc = -1; dc <= 1; dc++)
                    {
                        int rr = r + dr, cc = c + dc;
                        if (rr < 0 || cc < 0 || rr >= rows || cc >= cols) continue;
                        int j = rr * cols + cc;
                        if (rough[j] && !seen[j]) { seen[j] = true; stack.Push(j); }
                    }
            }
            if (cells.Count < 3) continue;     // a lone cell is noise, not a weather system worth a warning

            var samples = cells.Select(i => grid.Samples[i]).ToList();
            var worst = samples.OrderByDescending(x => x.WindKnots).First();
            int sea = samples.Max(x => x.SeaState);
            bool typhoon = samples.Any(x => x.Typhoon);
            bool decks = typhoon || sea >= WeatherZones.DecksClosedSeaState;
            string climate = model.ClimateName(worst.Point, hour);
            bool monsoon = climate != null && climate.IndexOf("monsoon", StringComparison.OrdinalIgnoreCase) >= 0;
            string what = monsoon ? "Monsoon gale" : sea >= 9 ? "Storm" : decks ? "Heavy seas" : "Rough seas";
            var outline = StormCard.ConeOutline(samples.Select(x => (x.Point, RoughGridDeg * 60 * 0.75)).ToList(), 90);
            if (outline.Count < 3) continue;
            var tip = new List<string>
            {
                $"{WeatherReadout.Wind(in worst)} at worst ({WeatherReadout.Position(worst.Point)})" + (worst.StormLabel != null ? $" · {worst.StormLabel}" : ""),
                $"About {cells.Count * RoughGridDeg * RoughGridDeg * 3600 * Math.Cos(worst.Point.Lat * Math.PI / 180):#,0} sq nm of sea at sea state 7 or more.",
            };
            tip.AddRange(SeaEffects(sea, typhoon));
            if (!string.IsNullOrEmpty(climate)) tip.Add("Season: " + climate);
            list.Add(new Hazard
            {
                // Keyed by the worst cell, rounded, so a patch keeps its shape object while it drifts.
                Key = $"r{Math.Round(worst.Point.Lat / 3) * 3:0}:{Math.Round(worst.Point.Lon / 3) * 3:0}",
                Outline = outline, LabelAt = worst.Point,
                Text = $"{what} · sea state {sea} · " + (typhoon ? "no flying, decks closed" : decks ? "decks closed" : "patrol craft in port"),
                Tip = string.Join("\n", tip),
                Colour = decks ? WeatherZones.DecksColour : WeatherZones.PatrolColour,
            });
        }
        // Keys must be unique: two patches rounding to the same key get a suffix.
        foreach (var g in list.GroupBy(x => x.Key).Where(g => g.Count() > 1))
        {
            int n = 0;
            foreach (var hz in g) hz.Key += "#" + n++;
        }
        return list;
    }

    /// <summary>What the core's rules do to ships at this sea state (WeatherRules / WeatherZones / StormRules).</summary>
    private static IEnumerable<string> SeaEffects(int sea, bool typhoon)
    {
        if (sea >= 8 || typhoon) yield return "Carrier decks closed: no launches or recoveries; flights cross-deck or go ashore.";
        if (sea >= 7) yield return "Patrol and fast attack craft stay in port.";
        if (sea >= 8) yield return "Speed capped: patrol craft 8 kn, escorts 15 kn, carriers and big ships 18 kn.";
        else if (sea >= 7) yield return "Speed capped: patrol craft 8 kn, escorts 22 kn.";
        if (sea >= 6) yield return "Sonar ranges ×0.7; surfaced submarines hard to see on radar.";
        yield return "The campaign's weather does not damage or sink ships by itself.";
    }

    private static List<GeoPoint> Circle(GeoPoint centre, double radiusNm)
    {
        var pts = new List<GeoPoint>(49);
        for (int i = 0; i < 48; i++) pts.Add(GeoPoint.Offset(centre, i * 7.5, radiusNm));
        return pts;
    }

    private void ShowArea(Item it, Hazard h)
    {
        if (it.Area == null)
        {
            it.Area = MapBinding.Bind(new MapPolygon { IsHitTestVisible = false, StrokeThickness = 1.5f });
            _layer.Children.Insert(0, it.Area);
        }
        if (it.Area.ParentMap == null && _layer.ParentMap != null) it.Area.ParentMap = _layer.ParentMap;
        if (!ReferenceEquals(it.Shape, h))
        {
            it.Shape = h;
            var first = h.Outline[0];
            it.Area.Locations = h.Outline.Concat(new[] { first }).Select(p => GameGeo.PositionAlong(first, p)).ToArray();
            it.Area.Fill = BrushOf(h.Colour, 45);
            it.Area.Stroke = BrushOf(h.Colour, 170);
        }
        ShowLabel(it, h.LabelAt, h.Text, h.Tip, BrushOf(h.Colour, 255, lighten: 0.45f), centred: true, row: 0);
    }

    // ---------------------------------------------------------------- satellites

    private void DescribeSatellites(CampaignSim sim, Dictionary<string, Action<Item>> wanted, List<string> legend)
    {
        var state = sim.State;
        var watch = sim.Satellites;
        string me = state.PlayerSideId;
        if (watch == null || me == null || !state.Definition.fogOfWar) return;
        DateTime now = state.Now;

        // The core's passes still to come (sorted by end time); the enemy's are the ones that can fix our groups.
        var passes = new List<SatellitePass>();
        for (int i = 0; i < watch.Count; i++)
        {
            var p = watch[i];
            if (!p.Player && p.Satellite.SideId != me && p.End > now && (p.Start - now).TotalHours <= SatelliteWatch.ShowHours) passes.Add(p);
        }
        var recent = watch.Recent.Select(r => r.Pass)
            .Where(p => p != null && !p.Player && p.Satellite.SideId != me && (now - p.End).TotalHours <= SeenShownHours).ToList();

        var groups = state.TaskForces
            .Where(t => t.SideId == me && t.AtSea && t.Ships.Count > 0 && sim.Detection.KindOf(t) == ContactKind.Surface)
            .OrderBy(t => t.Id).ToList();
        var placed = new List<GeoPoint>();
        SatellitePass soonest = null;
        foreach (var g in groups)
        {
            var at = g.Position;
            var next = passes.FirstOrDefault(p => p.Covers(at));
            var after = next == null ? null : passes.FirstOrDefault(p => p != next && p.Start > next.End && p.Covers(at));
            var last = recent.Where(p => p.Covers(at)).OrderByDescending(p => p.End).FirstOrDefault();
            if (next == null && last == null) continue;
            string text, tip;
            SolidColorBrush colour;
            if (next != null && next.Start <= now)
            {
                bool sees = watch.Sees(next.Satellite, g);
                text = $"Enemy {next.Name} overhead now — " + (sees ? "you are seen" : next.Satellite.Kind == SatelliteKind.Elint ? "silent, not heard" : "cloud hides you");
                colour = _hostileText;
            }
            else if (next != null)
            {
                double inH = Math.Max(0, (next.Start - now).TotalHours);
                text = $"Enemy {next.Name} pass in {inH.ToString("0.0", En)} h";
                colour = inH <= 3 ? _hostileText : _warnText;
                if (soonest == null || next.Start < soonest.Start) soonest = next;
            }
            else
            {
                text = $"Seen by enemy {last.Name} {Math.Max(0, (now - last.End).TotalHours).ToString("0.0", En)} h ago";
                colour = _hostileText;
            }
            tip = $"{g.Name}" + (next != null ? $"\n{PassLine(next, now)}" : "") + (after != null ? $"\nThen {PassLine(after, now)}" : "")
                  + (last != null ? $"\nLast seen by {last.Name} at {last.Time.ToString("HH:mm", En)}Z" : "")
                  + "\n" + KindNote(next?.Satellite ?? last.Satellite)
                  + "\nWorked out for where the group is now: change course or speed and the pass may miss it.";

            // Stack labels of groups close together, like the intercept labels.
            int row = placed.Count(p => GeoPoint.DistanceNm(p, at) <= 40);
            placed.Add(at);
            wanted["p" + g.Id] = it => ShowLabel(it, at, text, tip, colour, centred: false, row: row);
        }

        if (passes.Count > 0 || groups.Count > 0)
        {
            string line = "Satellites: ";
            line += soonest != null
                ? $"next enemy pass over our ships {soonest.Name} {soonest.Time.ToString("HH:mm", En)}Z (in {Math.Max(0, (soonest.Start - now).TotalHours).ToString("0.0", En)} h)"
                : "no enemy pass over our ships at sea in the next 24 h";
            string bases = NextBasePass(state);
            if (bases != null) line += " · " + bases;
            legend.Add(line);
        }
    }

    private static string PassLine(SatellitePass p, DateTime now)
        => $"{p.Name} ({p.Satellite.Kind.ToString().ToLowerInvariant()}, {p.Satellite.SwathNm:0} nm swath) {p.Start.ToString("HH:mm", En)}–{p.End.ToString("HH:mm", En)}Z, in {Math.Max(0, (p.Start - now).TotalHours).ToString("0.0", En)} h";

    private static string KindNote(Satellite s) => s.Kind switch
    {
        SatelliteKind.Camera => "Camera: sees ships in daylight, not through heavy cloud. A sighting gives the enemy a fix on the group.",
        SatelliteKind.Radar => "Radar: sees surface ships day or night, through cloud.",
        SatelliteKind.Elint => "ELINT: hears only groups whose radars are on (EMCON silent groups are not heard).",
        _ => "",
    };

    /// <summary>The add-on's own six-hourly enemy pass (Satellites.Step: photographs our bases, can locate a launcher).</summary>
    private static string NextBasePass(CampaignState state)
    {
        if (!AddonState.TryGet(state, out var addon)) return null;
        var data = MissileData.For(state.Definition?.FilePath);
        if (data == null || data.SatellitePassHours <= 0) return null;
        double now = MissileWar.Hour(state);
        double period = data.SatellitePassHours;
        var sides = state.Definition.sides.Select(s => s.id).ToList();
        double best = double.MaxValue;
        for (int i = 0; i < sides.Count; i++)
        {
            if (sides[i] == state.PlayerSideId) continue;
            addon.LastSatelliteHour.TryGetValue(sides[i], out var last);
            double next;
            if (last > 0) next = last + period;
            else
            {
                double offset = i * period / Math.Max(1, sides.Count);
                double phase = now % period;
                next = phase >= offset ? now : now - phase + offset;
            }
            best = Math.Min(best, next);
        }
        if (best == double.MaxValue) return null;
        return $"enemy pass over our bases and launchers in {Math.Max(0, best - now).ToString("0.0", En)} h";
    }

    // ---------------------------------------------------------------- drawing

    private void ShowLabel(Item it, GeoPoint at, string text, string tip, SolidColorBrush colour, bool centred, int row)
    {
        if (it.Label == null)
        {
            it.Text = MapLabels.Sized(new TextBlock(), 11f);
            it.Label = new Border
            {
                Child = it.Text, Background = LabelBack, Padding = new Thickness(3f, 0f, 3f, 1f),
                HorizontalAlignment = centred ? HorizontalAlignment.Center : HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            };
            _layer.Children.Add(it.Label);
        }
        it.Text.Foreground = colour;
        if (it.Text.Text != text) it.Text.Text = text;
        it.Label.ToolTip = tip;
        // Group labels sit right of and below the group's symbol; rows 17 px apart (as InterceptLayer).
        if (!centred) it.Label.Margin = new Thickness(12f, (row + 1) * 2 * 17f * MapLabels.Factor, 0f, 0f);
        MapPanel.SetLocation(it.Label, GameGeo.Location(at));
    }

    private static SolidColorBrush BrushOf(Rgba c, byte alpha, float lighten = 0f)
    {
        byte r = (byte)(c.R + (255 - c.R) * lighten), g = (byte)(c.G + (255 - c.G) * lighten), b = (byte)(c.B + (255 - c.B) * lighten);
        uint key = ((uint)alpha << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        if (!Brushes.TryGetValue(key, out var brush)) Brushes[key] = brush = new SolidColorBrush(Color.FromArgb(alpha, r, g, b));
        return brush;
    }
}
