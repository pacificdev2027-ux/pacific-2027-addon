using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Game.Mirror;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.Map;
using HarmonyLib;
using MapControl;
using Noesis;
using Pacific2027.Missiles;
using Pacific2027.State;
using SeaPower;
using SeapowerUI.ViewModels;

namespace Pacific2027.Map;

/// <summary>
/// Strategic-map overlay of the missile war: each salvo in flight (launch line and a moving marker), and the
/// interceptors fired at it (a line from each shooter to the meeting point). Labels are grouped: one label per
/// salvo, and one per interceptor type per defended place ("17 × SM-3 Blk IIA → DF-26 for Andersen AFB"),
/// with the shooters in its tooltip, stacked so they never sit on top of each other.
/// </summary>
internal sealed class InterceptLayer
{
    internal static InterceptLayer Current;

    private sealed class Item
    {
        public MapPolyline Line;
        public FrameworkElement Marker;
        public Border Label;
        public TextBlock Text;
    }

    private MapPanel _layer;
    private readonly Dictionary<string, Item> _items = new Dictionary<string, Item>();
    private SolidColorBrush _hostileFaint, _friendlyFaint;
    private SolidColorBrush _friendly, _hostile, _friendlyLine, _hostileLine, _friendlyText, _hostileText;
    private static readonly SolidColorBrush Outline = new SolidColorBrush(Color.FromArgb(230, 15, 15, 15));
    private static readonly SolidColorBrush LabelBack = new SolidColorBrush(Color.FromArgb(185, 20, 20, 20));

    internal void Attach()
    {
        Color f = GameMapColors.Friendly.A > 0 ? GameMapColors.Friendly : Color.FromArgb(255, 60, 120, 255);
        Color h = GameMapColors.Hostile.A > 0 ? GameMapColors.Hostile : Color.FromArgb(255, 255, 60, 60);
        _friendly = new SolidColorBrush(f);
        _hostile = new SolidColorBrush(h);
        _friendlyLine = new SolidColorBrush(Color.FromArgb(150, f.R, f.G, f.B));
        _hostileLine = new SolidColorBrush(Color.FromArgb(150, h.R, h.G, h.B));
        _friendlyText = new SolidColorBrush(Lighten(f, 0.5f));
        _hostileText = new SolidColorBrush(Lighten(h, 0.5f));
        _friendlyFaint = new SolidColorBrush(Color.FromArgb(110, f.R, f.G, f.B));
        _hostileFaint = new SolidColorBrush(Color.FromArgb(80, h.R, h.G, h.B));
        _layer = MapBinding.Bind(new MapPanel());
        Singleton<CampaignViewModel>.Instance.Map.Map.ForegroundElements.Add(_layer);
    }

    internal void Detach()
    {
        if (_layer != null && Singleton<CampaignViewModel>.InstanceExists())
            Singleton<CampaignViewModel>.Instance.Map?.Map?.ForegroundElements.Remove(_layer);
        _layer = null;
        _items.Clear();
    }

    /// <summary>Rebuilds what is shown from the add-on state (called a few times a second).</summary>
    internal void Refresh()
    {
        if (_layer == null) return;
        var sim = CampaignSession.Sim;
        var wanted = new Dictionary<string, Action<Item>>();
        if (sim != null && Settings.ShowInterceptOverlay.Value && AddonState.TryGet(sim.State, out var addon))
        {
            var data = MissileData.For(sim.State.Definition?.FilePath);
            if (data != null) Describe(sim, addon, data, wanted);
        }

        foreach (var key in _items.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
        {
            var it = _items[key];
            _layer.Children.Remove(it.Line);
            if (it.Marker != null) _layer.Children.Remove(it.Marker);
            if (it.Label != null) _layer.Children.Remove(it.Label);
            _items.Remove(key);
        }
        foreach (var kv in wanted)
        {
            if (!_items.TryGetValue(kv.Key, out var it)) _items[kv.Key] = it = Create();
            if (it.Line.ParentMap == null && _layer.ParentMap != null) it.Line.ParentMap = _layer.ParentMap;
            kv.Value(it);
        }
    }

    private void Describe(CampaignSim sim, AddonState addon, MissileData data, Dictionary<string, Action<Item>> wanted)
    {
        var state = sim.State;
        double now = MissileWar.Hour(state);
        bool labels = Settings.ShowInterceptLabels.Value;

        foreach (var s in addon.Salvos)
        {
            // The enemy's salvos show once launched (ballistic launches are seen at once); cruise ones only near the target.
            bool mine = state.IsPlayerSide(s.Side);
            data.Pools.TryGetValue(s.Missile, out var pool);
            double share = Math.Max(0, Math.Min(1, (now - s.LaunchHour) / Math.Max(1e-6, s.ArriveHour - s.LaunchHour)));
            var from = new GeoPoint(s.FromLat, s.FromLon);
            var to = new GeoPoint(s.ToLat, s.ToLon);
            if (!mine && pool != null && !pool.Ballistic && (1 - share) * GeoPoint.DistanceNm(from, to) > 60) continue;
            var at = MissileWar.P(Geo.Along(new Geo(s.FromLat, s.FromLon), new Geo(s.ToLat, s.ToLon), share));
            string text = $"{s.Alive} × {pool?.Label ?? s.Missile} → {s.TargetName}";
            string tip = $"{pool?.Label ?? s.Missile} from {s.FromName}\n{s.Count} fired, {s.Alive} still flying\n"
                         + $"Impact in {Math.Max(0, (s.ArriveHour - now) * 60):0} min";
            wanted["s" + s.Id] = it => Show(it, from, to, at, mine, labels ? text : null, tip, 0, line: true);
        }

        if (Settings.ShowMissileUnits.Value)
        {
            foreach (var b in addon.Brigades.Where(x => !x.Destroyed))
            {
                bool mine = state.IsPlayerSide(b.Side);
                bool located = mine || b.RevealedHour.HasValue;
                // An enemy brigade no longer located still shows where it was last seen (dimmed), until we see it again.
                if (!located && !b.SeenHour.HasValue) continue;
                var stock = string.Join(", ", b.Stock.Where(kv => kv.Value > 0).Select(kv => $"{kv.Value} × {(data.Pools.TryGetValue(kv.Key, out var p) ? p.Label : kv.Key)}"));
                string tip = located
                    ? $"{b.Name} ({b.Nation})\n{b.Launchers} launchers" + (stock.Length > 0 ? $"\nReady: {stock}" : "\nReloading")
                      + (b.RevealedHour.HasValue ? (mine ? "\nLOCATED by the enemy" : "\nLOCATED") + (b.MoveAtHour.HasValue ? $": moving in {Math.Max(0, (b.MoveAtHour.Value - now) * 60):0} min" : "") : "")
                      + (now < b.MovingUntilHour ? "\nOn the road" : "")
                    : $"{b.Name} ({b.Nation})\nLast seen here {Math.Max(0, now - b.SeenHour.Value):0} h ago: it has moved on within its launch area since.";
                var at = located ? new GeoPoint(b.Lat, b.Lon) : new GeoPoint(b.SeenLat.Value, b.SeenLon.Value);
                bool dim = !located;
                wanted["b" + b.Id] = it => { ShowUnit(it, at, mine, tip, "M 0,8 L 4,0 L 8,8 Z"); it.Marker.Opacity = dim ? 0.4f : 0.85f; };
                if (!mine && !dim && Settings.ShowLauncherRanges.Value)
                {
                    // The farthest reach of what it still holds (or of what it fires, while reloading).
                    var held = b.Stock.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToList();
                    double reach = Reach(data, held.Count > 0 ? held : b.Stock.Keys);
                    if (reach > 0)
                    {
                        var ring = Circle(at, reach);
                        wanted["r" + b.Id] = it => ShowRing(it, ring, dim ? _hostileFaint : _hostileLine);
                    }
                }
            }
            // Enemy launch areas: where their brigades disperse, ringed out to how far their missiles reach from its edge.
            if (Settings.ShowLaunchAreas.Value)
            {
                foreach (var home in addon.Brigades.Where(x => !x.Destroyed && !state.IsPlayerSide(x.Side) && x.Home != null).GroupBy(x => x.Home))
                {
                    // A launch area, or a base the brigade works from (dispersing within 20 nm of it).
                    string aname; double alat, alon, aradius;
                    if (data.Areas.TryGetValue(home.Key, out var ar)) { aname = ar.Name; alat = ar.Lat; alon = ar.Lon; aradius = ar.RadiusNm; }
                    else
                    {
                        var hb = state.Base(home.Key);
                        if (hb == null) continue;
                        var hp = state.Position(hb);
                        aname = hb.name; alat = hp.Lat; alon = hp.Lon; aradius = 20;
                    }
                    var area = home;
                    var homed = home.ToList();
                    var types = homed.SelectMany(x => x.Stock.Keys).Distinct().Select(k => data.Pools.TryGetValue(k, out var p) ? p : null)
                        .Where(p => p != null).OrderByDescending(p => p.RangeNm).ToList();
                    if (types.Count == 0) continue;
                    var centre = new GeoPoint(alat, alon);
                    var edge = Circle(centre, aradius);
                    var reachRing = Circle(centre, aradius + types[0].RangeNm);
                    string tip = $"{aname}: {homed.Count} enemy missile brigade(s) operate here\n"
                                 + string.Join("\n", types.Select(p => $"{p.Label}: {p.RangeNm:0} nm"))
                                 + $"\nOuter ring: {types[0].Label} fired from anywhere in the area.";
                    wanted["ae" + area.Key] = it => ShowRing(it, edge, _hostileLine);
                    wanted["ar" + area.Key] = it => ShowRing(it, reachRing, _hostileFaint);
                    wanted["al" + area.Key] = it => ShowIntentLabel(it, centre, $"{aname} · {types[0].Label} {types[0].RangeNm:0} nm", tip, _hostileText);
                }
            }
            foreach (var g in addon.Batteries.GroupBy(x => x.BaseId))
            {
                var first = g.First();
                if (Missiles.Supply.Captured(state, first)) continue; // its base changed hands
                bool mine = state.IsPlayerSide(first.Side);
                if (!mine)
                {
                    var b = state.Base(g.Key);
                    if (b == null || !Satellites.Known(state, addon, state.PlayerSideId, b, now)) continue;
                }
                string tip = string.Join("\n", g.Select(x => $"{x.Name}: " + (x.Destroyed
                    ? $"out of action, back in {Math.Max(0, (x.RepairedAtHour - now) / 24):0.#} days"
                    : string.Join(", ", x.Rounds.Select(kv => $"{kv.Value} × {MissileWar.AmmoName(sim, kv.Key)}")))));
                var at = new GeoPoint(first.Lat, first.Lon);
                wanted["y" + g.Key] = it => ShowUnit(it, at, mine, tip, "M 0,0 L 8,0 L 8,8 L 0,8 Z");
            }
        }

        if (Settings.ShowSensorRings.Value) DescribeSensors(sim, wanted);
        if (Settings.ShowIntentsOnMap.Value) DescribeIntents(sim, addon, wanted, now);
        if (Settings.ShowBaseCounts.Value) DescribeBases(sim, wanted);

        // One label per (defended place, interceptor type); every shooter still gets its own line.
        int stack = 0;
        foreach (var place in addon.Tracks.Where(t => now <= t.MeetHour + 0.1).GroupBy(t => t.DefendedName))
        {
            var byType = place.GroupBy(t => t.Interceptor).OrderByDescending(g => g.Sum(t => t.Fired)).ToList();
            for (int i = 0; i < byType.Count; i++)
            {
                var g = byType[i];
                var first = g.First();
                bool mine = state.IsPlayerSide(first.Side);
                var meet = new GeoPoint(g.Average(t => t.MeetLat), g.Average(t => t.MeetLon));
                // Interceptors fly out: the line grows from the shooter to the meeting point, then shows the result.
                GeoPoint Along(InterceptTrack t)
                {
                    double f = Math.Max(0.05, Math.Min(1, (now - t.FiredHour) / Math.Max(0.005, t.MeetHour - t.FiredHour)));
                    return new GeoPoint(t.FromLat + (t.MeetLat - t.FromLat) * f, t.FromLon + (t.MeetLon - t.FromLon) * f);
                }
                bool met = g.All(t => now >= t.MeetHour);
                var head = met ? meet : new GeoPoint(g.Average(t => Along(t).Lat), g.Average(t => Along(t).Lon));
                var threats = string.Join("/", g.Select(t => addon.Salvos.FirstOrDefault(x => x.Id == t.SalvoId))
                    .Where(x => x != null).Select(x => data.Pools.TryGetValue(x.Missile, out var p) ? p.Label : x.Missile).Distinct());
                string text = $"{g.Sum(t => t.Fired)} × {MissileWar.AmmoName(sim, g.Key)} → {(threats.Length > 0 ? threats + " for " : "")}{place.Key}"
                              + (met ? $"  ·  {g.Sum(t => t.Kills)} down" : $"  ·  meets in {Math.Max(0, g.Max(t => t.MeetHour) - now) * 60:0} min");
                string tip = string.Join("\n", g.GroupBy(t => t.ShooterName)
                    .Select(x => $"{x.Key}: {x.Sum(t => t.Fired)} fired, {x.Sum(t => t.Kills)} kills"));
                int row = i + stack;
                foreach (var t in g)
                {
                    var tt = t;
                    wanted[$"t{t.SalvoId}:{t.ShooterId}:{t.Interceptor}"] = it =>
                        Show(it, new GeoPoint(tt.FromLat, tt.FromLon), Along(tt), null, mine, null, null, 0, line: true);
                }
                wanted[$"l{place.Key}:{g.Key}"] = it => Show(it, head, head, head, mine, labels ? text : null, tip, row, line: false);
            }
            stack += byType.Count;
        }
    }

    private Item Create()
    {
        var it = new Item
        {
            Line = MapBinding.Bind(new MapPolyline { StrokeThickness = 1f, IsHitTestVisible = false }),
        };
        _layer.Children.Add(it.Line);
        return it;
    }

    private void Show(Item it, GeoPoint from, GeoPoint to, GeoPoint? marker, bool mine, string label, string tip, int row, bool line)
    {
        it.Line.Stroke = mine ? _friendlyLine : _hostileLine;
        it.Line.Visibility = line ? Visibility.Visible : Visibility.Collapsed;
        if (line)
            it.Line.Locations = new GeoPosition[2] { GameGeo.PositionAlong(from, from), GameGeo.PositionAlong(from, to) };

        if (marker.HasValue && line)
        {
            if (it.Marker == null)
            {
                it.Marker = new Path
                {
                    Data = Geometry.Parse("M 4,0 L 8,4 L 4,8 L 0,4 Z"), Stretch = Stretch.Uniform, Width = 9f, Height = 9f,
                    Stroke = Outline, StrokeThickness = 1f,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                };
                _layer.Children.Add(it.Marker);
            }
            ((Path)it.Marker).Fill = mine ? _friendly : _hostile;
            MapPanel.SetLocation(it.Marker, GameGeo.Location(marker.Value));
        }

        if (label != null && marker.HasValue)
        {
            if (it.Label == null)
            {
                it.Text = MapLabels.Sized(new TextBlock(), 11f);
                it.Label = new Border
                {
                    Child = it.Text, Background = LabelBack, Padding = new Thickness(3f, 0f, 3f, 1f),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
                };
                _layer.Children.Add(it.Label);
            }
            it.Text.Foreground = mine ? _friendlyText : _hostileText;
            if (it.Text.Text != label) it.Text.Text = label;
            it.Label.ToolTip = tip;
            // Stacked rows: 17 px apart, so grouped labels at one place never overlap.
            it.Label.Margin = new Thickness(10f, row * 2 * 17f * MapLabels.Factor, 0f, 0f);
            MapPanel.SetLocation(it.Label, GameGeo.Location(marker.Value));
        }
        else if (it.Label != null)
        {
            _layer.Children.Remove(it.Label);
            it.Label = null;
        }
    }

    private static readonly SolidColorBrush IntentBrush = new SolidColorBrush(Color.FromArgb(230, 255, 190, 60));
    private static readonly SolidColorBrush IntentLine = new SolidColorBrush(Color.FromArgb(150, 255, 190, 60));
    private static readonly SolidColorBrush DoneBrush = new SolidColorBrush(Color.FromArgb(200, 150, 150, 150));

    /// <summary>Active intents: the area outlined, each target marked (amber to go, grey silenced), the objective labelled.</summary>
    private void DescribeIntents(CampaignSim sim, AddonState addon, Dictionary<string, Action<Item>> wanted, double now)
    {
        var state = sim.State;
        foreach (var i in addon.Intents.Where(x => x.Status == "Active" && x.SideId == state.PlayerSideId))
        {
            string head = $"{i.CommanderName}: {Intent.Intents.Describe(i)}" + (i.Members.Count > 0 ? $"\nWith: {string.Join(", ", i.Members.Select(m => Intent.Intents.WhoIs(state, m)))}" : "");
            string tip = head + $"\n{Math.Max(0, i.DeadlineHour - now):0} h left" + (i.Log.Count > 0 ? "\nLatest: " + i.Log.Last() : "");
            var area = Intent.Areas.ById(i.AreaId);
            if (area != null)
            {
                var poly = area.Polygon;
                wanted[$"ia{i.Id}"] = it => ShowPolygon(it, poly);
                var c = area.Centre;
                wanted[$"il{i.Id}"] = it => ShowIntentLabel(it, c, Short(i), tip, IntentBrush);
            }
            if (i.IsArea)
            {
                foreach (var id in i.Targets.Concat(i.Silenced))
                {
                    var b = state.Base(id);
                    GeoPoint? at = b != null ? state.Position(b) : addon.Brigades.Where(x => x.Id == id).Select(x => (GeoPoint?)new GeoPoint(x.Lat, x.Lon)).FirstOrDefault();
                    if (!at.HasValue) continue;
                    bool silenced = i.Silenced.Contains(id);
                    string name = Intent.AreaIntents.TargetName(sim, addon, id);
                    string t = $"{name}: " + (silenced ? "silenced" : i.LastStruck.TryGetValue(id, out var h) ? $"struck {now - h:0} h ago" : "to be struck") + "\n" + head;
                    var p = at.Value;
                    wanted[$"it{i.Id}:{id}"] = it => ShowIntentMark(it, p, t, silenced ? DoneBrush : IntentBrush);
                }
            }
            else if (i.ObjectiveId != null && (!i.IsStaff || area == null))
            {
                var p = new GeoPoint(i.ObjectiveLat, i.ObjectiveLon);
                wanted[$"io{i.Id}"] = it => ShowIntentLabel(it, p, Short(i), tip, IntentBrush);
            }
        }
    }

    /// <summary>A map label: the aim in a few words and who carries it out, e.g. "Defend Taiwan · 16th ROC Army (+2)".</summary>
    private static readonly SolidColorBrush BadgeText = new SolidColorBrush(Color.FromArgb(240, 225, 232, 240));

    /// <summary>What each of our bases holds, under its symbol: "24 ac (20 ready) · 3 ships".</summary>
    private void DescribeBases(CampaignSim sim, Dictionary<string, Action<Item>> wanted)
    {
        var state = sim.State;
        foreach (var b in state.Definition.bases.Where(x => state.IsPlayerSide(state.OwnerOf(x.id))))
        {
            var squadrons = state.Squadrons.Where(q => q.BaseId == b.id && q.AirliftOf == null).ToList();
            int aircraft = squadrons.Sum(q => q.Airframes.Count);
            int ready = squadrons.Sum(q => q.Airframes.Count(a => a.Status == DynamicCampaignMod.Core.State.AirframeStatus.Ready));
            var groups = state.TaskForces.Where(t => t.PortId == b.id && t.SideId == state.PlayerSideId && t.Convoy == null).ToList();
            int ships = groups.Sum(t => t.Ships.Count);
            if (aircraft == 0 && ships == 0) continue;
            var parts = new List<string>();
            if (aircraft > 0) parts.Add(ready == aircraft ? $"{aircraft} ac" : $"{aircraft} ac ({ready} ready)");
            if (ships > 0) parts.Add($"{ships} ship{(ships == 1 ? "" : "s")}");
            string text = string.Join(" · ", parts);
            var types = squadrons.SelectMany(q => q.Airframes.Select(a => a.UnitIni)).Concat(groups.SelectMany(t => t.Ships.Select(h => h.UnitIni)));
            string tip = $"{b.name}: {text}\n" + (BattleClasses.Classes(types) ?? "");
            var at = state.Position(b);
            // An airfield beside its port sits a line lower so the two badges don't overlap.
            double drop = b.kind == DynamicCampaignMod.Core.Data.BaseKind.AirBase && !string.IsNullOrEmpty(b.port) ? 40 : 26;
            wanted["bb" + b.id] = it =>
            {
                ShowIntentLabel(it, at, text, tip, BadgeText);
                it.Label.Margin = new Thickness(0f, (float)drop, 0f, 0f);
                it.Text.FontSize = 10f;
            };
        }
    }

    private static string Short(Pacific2027.State.CommanderIntent i)
    {
        string area = Intent.Areas.ById(i.AreaId)?.Name;
        string aim;
        if (i.IsArea)
        {
            string cls = i.TargetClass switch { "ShoreBatteries" => "shore batteries", "AirDefences" => "air defences", "Airfields" => "airfields", "Shipping" => "shipping", "Launchers" => "launchers", _ => "targets" };
            aim = i.IsHunt ? $"Fire on {i.LauncherType ?? "missile"} brigades" : "Strike " + cls + " · " + i.ObjectiveName;
        }
        else if (i.IsStaff)
            aim = i.Aim switch
            {
                "HuntSubs" => "Hunt subs: " + area,
                "Intercept" => "Intercept: " + area,
                "CloseArea" => "Close " + area,
                "Protect" => "Defend " + (area ?? "area"),
                "ProtectBase" => "Defend " + i.ObjectiveName,
                "AirPatrols" => "Air patrols: " + i.ObjectiveName,
                "AirPatrolsAll" => "Air patrols: all bases",
                "Supply" => "Supply " + (area ?? "everywhere"),
                "Production" => "Production",
                _ => i.Aim,
            };
        else
            aim = (i.Aim switch { "Suppress" => "Suppress ", "Shipping" => "Hit shipping at ", "Missiles" => "Missiles on ", _ => "Strike " }) + i.ObjectiveName;
        return aim + " · " + i.CommanderName + (i.Members.Count > 0 ? $" (+{i.Members.Count})" : "");
    }

    private void ShowPolygon(Item it, List<GeoPoint> corners)
    {
        it.Line.Stroke = IntentLine;
        it.Line.StrokeThickness = 1.5f;
        it.Line.Visibility = Visibility.Visible;
        var first = corners[0];
        it.Line.Locations = corners.Concat(new[] { first }).Select(p => GameGeo.PositionAlong(first, p)).ToArray();
    }

    /// <summary>
    /// Our airborne early-warning, patrol and recon flights: a ring for how far the campaign's own detection model has
    /// them seeing (aircraft for AEW; ships for patrol and recon), with the figure labelled at the top of the ring.
    /// </summary>
    private void DescribeSensors(CampaignSim sim, Dictionary<string, Action<Item>> wanted)
    {
        var state = sim.State;
        foreach (var f in state.Movers.OfType<DynamicCampaignMod.Core.State.Flight>().Where(x => state.IsPlayerSide(x.SideId)))
        {
            var spec = sim.Catalog.Aircraft(f.UnitIni);
            if (spec == null) continue;
            // Only dedicated sensor aircraft (E-2, E-3, P-8, P-3, EP-3, RC-135...): by the aircraft's own role, not
            // its loadout, so a fighter or helicopter flying a recon loadout gets no ring.
            bool aew = spec.HasRole("AEW");
            bool patrol = !aew && (spec.HasRole("MPA") || spec.HasRole("Recon") || spec.HasRole("ESM"));
            if (!aew && !patrol) continue;
            var profile = DynamicCampaignMod.Core.Intel.Detection.FlightSensors(spec, f.LoadoutName, tanker: false);
            double nm = aew ? profile.AirNm : profile.SurfaceNm;
            if (nm <= 0) continue;
            var at = f.Position;
            var ring = Circle(at, nm);
            var top = GeoPoint.Offset(at, 0, nm);
            string what = aew ? "sees aircraft" : "sees ships";
            string tip = $"{f.Name}: {what} out to about {nm:0} nm on the campaign map"
                         + (aew ? (profile.SurfaceNm > 0 ? $"\nShips: about {profile.SurfaceNm:0} nm" : "") : (profile.AirNm > 0 ? $"\nAircraft: about {profile.AirNm:0} nm" : ""))
                         + "\nShorter against stealthy or low-flying targets, and in bad weather.";
            wanted["sr" + f.Id] = it => ShowRing(it, ring, aew ? _friendlyLine : _friendlyFaint);
            wanted["sl" + f.Id] = it => ShowIntentLabel(it, top, $"{(aew ? "air" : "surface")} {nm:0} nm", tip, _friendlyText);
        }
    }

    private static List<GeoPoint> Circle(GeoPoint at, double nm) => Enumerable.Range(0, 73).Select(n => GeoPoint.Offset(at, n * 5.0, nm)).ToList();

    private static double Reach(MissileData data, IEnumerable<string> keys) =>
        keys.Select(k => data.Pools.TryGetValue(k, out var p) ? p.RangeNm : 0).DefaultIfEmpty(0).Max();

    private void ShowRing(Item it, List<GeoPoint> ring, SolidColorBrush brush)
    {
        it.Line.Stroke = brush;
        it.Line.StrokeThickness = 1f;
        it.Line.Visibility = Visibility.Visible;
        var first = ring[0];
        it.Line.Locations = ring.Select(p => GameGeo.PositionAlong(first, p)).ToArray();
    }

    private void ShowIntentMark(Item it, GeoPoint at, string tip, SolidColorBrush fill)
    {
        it.Line.Visibility = Visibility.Collapsed;
        if (it.Marker == null)
        {
            it.Marker = new Path
            {
                Data = Geometry.Parse("M 5,0 A 5,5 0 1 1 4.99,0 Z"), Stretch = Stretch.Uniform, Width = 10f, Height = 10f,
                Stroke = Outline, StrokeThickness = 1f, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            _layer.Children.Add(it.Marker);
        }
        ((Path)it.Marker).Fill = fill;
        it.Marker.ToolTip = tip;
        MapPanel.SetLocation(it.Marker, GameGeo.Location(at));
    }

    private void ShowIntentLabel(Item it, GeoPoint at, string text, string tip, SolidColorBrush color)
    {
        it.Line.Visibility = Visibility.Collapsed;
        if (it.Label == null)
        {
            it.Text = MapLabels.Sized(new TextBlock(), 11f);
            it.Label = new Border { Child = it.Text, Background = LabelBack, Padding = new Thickness(3f, 0f, 3f, 1f),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _layer.Children.Add(it.Label);
        }
        it.Text.Foreground = color;
        if (it.Text.Text != text) it.Text.Text = text;
        it.Label.ToolTip = tip;
        MapPanel.SetLocation(it.Label, GameGeo.Location(at));
    }

    /// <summary>A small symbol for a brigade (triangle) or a place's batteries (square), with its details in the tooltip.</summary>
    private void ShowUnit(Item it, GeoPoint at, bool mine, string tip, string shape)
    {
        it.Line.Visibility = Visibility.Collapsed;
        if (it.Marker == null)
        {
            it.Marker = new Path
            {
                Data = Geometry.Parse(shape), Stretch = Stretch.Uniform, Width = 8f, Height = 8f, Stroke = Outline, StrokeThickness = 1f,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.85f,
            };
            _layer.Children.Add(it.Marker);
        }
        ((Path)it.Marker).Fill = mine ? _friendly : _hostile;
        it.Marker.ToolTip = tip;
        MapPanel.SetLocation(it.Marker, GameGeo.Location(at));
    }

    private static Color Lighten(Color c, float share) => Color.FromArgb(c.A,
        (byte)(c.R + (255 - c.R) * share), (byte)(c.G + (255 - c.G) * share), (byte)(c.B + (255 - c.B) * share));
}

/// <summary>Ties the overlay to the core's campaign screen lifecycle.</summary>
internal static class InterceptLayerPatches
{
    [HarmonyPatch(typeof(CampaignUI), nameof(CampaignUI.Attach))]
    internal static class AttachPatch
    {
        internal static void Postfix()
        {
            try { InterceptLayer.Current?.Detach(); InterceptLayer.Current = new InterceptLayer(); InterceptLayer.Current.Attach(); }
            catch (Exception ex) { Plugin.Log.LogWarning("Intercept overlay could not attach: " + ex.Message); InterceptLayer.Current = null; }
            try { WarningLayer.Current?.Detach(); WarningLayer.Current = new WarningLayer(); WarningLayer.Current.Attach(); }
            catch (Exception ex) { Plugin.Log.LogWarning("Weather/satellite overlay could not attach: " + ex.Message); WarningLayer.Current = null; }
        }
    }

    [HarmonyPatch(typeof(CampaignUI), nameof(CampaignUI.Detach))]
    internal static class DetachPatch
    {
        static void Prefix()
        {
            try { InterceptLayer.Current?.Detach(); } catch { }
            InterceptLayer.Current = null;
            try { WarningLayer.Current?.Detach(); } catch { }
            WarningLayer.Current = null;
        }
    }

    [HarmonyPatch(typeof(CampaignUI), nameof(CampaignUI.Tick))]
    internal static class TickPatch
    {
        private static int _failures, _warningFailures;
        static void Postfix()
        {
            try { WarningLayer.Current?.Refresh(); _warningFailures = 0; }
            catch (Exception ex) { if (_warningFailures++ < 3) Plugin.Log.LogWarning("Weather/satellite overlay: " + ex.Message); }
            try { InterceptLayer.Current?.Refresh(); Intent.IntentViewModel.RefreshAll(); Staff.CommandWindow.Tick(); Opening.ForcesReport.Tick(); _failures = 0; }
            catch (Exception ex) { if (_failures++ < 3) Plugin.Log.LogWarning("Intercept overlay: " + ex.Message); }
        }
    }
}
