using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Pacific2027.Map;
using MapControl;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;

namespace Pacific2027.Battle;

/// <summary>
/// Hints on the battle map. Resting the mouse on a radar or sonar circle says whose it is and what that line means; our two switches in the
/// layer list have a tooltip; and a "?" at the end of the map's row of drawing tools lists the mouse and key shortcuts the add-on brings.
/// Of an enemy only what the map already shows is told: its class and the estimate drawn.
/// </summary>
internal static class MapHints
{
    /// <summary>One sensor's circle of a layer, or the part of it between two bearings. Those of one <see cref="Set"/> are drawn as one outline.</summary>
    internal readonly struct Edge
    {
        internal readonly double Lat, Lon, Nm, From, To;
        internal readonly string Set, Text;
        internal Edge(double lat, double lon, double nm, (double From, double To) arc, string set, string text)
        { Lat = lat; Lon = lon; Nm = nm; From = arc.From; To = arc.To; Set = set; Text = text + Blind(arc); }

        private static string Blind((double From, double To) arc)
        {
            if (arc.To - arc.From >= 360) return "";
            double Round(double b) => Math.Round(CoverageOutline.Turn(b)) % 360;
            return $"\nThis one is blind between bearings {Round(arc.To):000}° and {Round(arc.From):000}°.";
        }
    }

    internal const string Estimate = "\nAn estimate: up to 15% too long or too short.";
    private const float NmPerUnit = 0.036285132f, LongestDrawnRange = 280000f; // the game draws no fuel circle beyond this
    private const float NearPixels = 6f, RestSeconds = 0.4f, StillPixels = 3f;
    private const string Mark = "p2027-keys";

    private static InteractionStateBroker _broker;
    private static MapBase _map;
    private static Point _at;
    private static float _since, _nextLook;
    private static bool _looked;
    private static Border _tip;
    private static TextBlock _words;
    private static ItemsControl _list;
    private static readonly List<ToolBar> Tools = new List<ToolBar>(); // the map in its own window has one, the full-screen map another
    private static int _searches, _failures;

    internal static string NameOf(ObjectBase unit) => unit is WeaponBase || string.IsNullOrWhiteSpace(unit.DisplayNameFull) ? unit.DisplayNameShort : unit.DisplayNameFull;

    // ----- the circles -------------------------------------------------------------------------------------------

    /// <summary>An identified enemy's class as the map names it.</summary>
    internal static string ClassOf(Vehicle v)
    {
        string ini = v.Class.Value.Value;
        var all = Singleton<UnitMetadataProvider>.Instance?.UnitData;
        return all != null && ini != null && all.TryGetValue((v.BaseObject._obp._objectIniFolder, ini), out var known) && known.Item2._variants.TryGetValue("Default", out var kind)
            && !string.IsNullOrWhiteSpace(kind.ClassName) ? kind.ClassName : v.BaseObject.ClassNameShort;
    }

    private static double Nm(double lat1, double lon1, double lat2, double lon2) => CoverageOutline.From(lat1, lon1, lat2, lon2).Nm;

    /// <summary>What to say at this place: the circle whose drawn edge is nearest, within <paramref name="reach"/> nm; else null.</summary>
    internal static string At(IReadOnlyList<Edge> edges, double lat, double lon, double reach)
    {
        string best = null;
        double least = reach;
        foreach (var set in edges.GroupBy(e => e.Set))
        {
            var far = set.Select(e => (Edge: e, Off: CoverageOutline.Off(e.Lat, e.Lon, e.Nm, e.From, e.To, lat, lon))).ToList();
            if (far.Any(f => f.Off < -reach)) continue; // well inside another circle of the same outline: no line is drawn here
            foreach (var f in far)
                if (Math.Abs(f.Off) <= least) { least = Math.Abs(f.Off); best = f.Edge.Text; }
        }
        return best;
    }

    private static void Hide()
    {
        _looked = false;
        if (_tip != null) _tip.Visibility = Visibility.Collapsed;
    }

    private static void Hover(float now)
    {
        if (_map == null || !_map.IsMouseOver || UnityEngine.Input.GetMouseButton(0) || UnityEngine.Input.GetMouseButton(1) || UnityEngine.Input.GetMouseButton(2)) { Hide(); _since = now; return; }
        var at = Mouse.GetPosition(_map);
        if (Math.Abs(at.X - _at.X) > StillPixels || Math.Abs(at.Y - _at.Y) > StillPixels) { _at = at; _since = now; Hide(); return; }
        if (_looked || now - _since < RestSeconds) return;
        _looked = true;
        string text = Look(at);
        if (text != null) Show(at, text);
    }

    internal static string Look(Point at)
    {
        var here = _map.ViewToGeoPositionClamped(at, out bool off);
        if (off) return null;
        var beside = _map.ViewToGeoPositionClamped(new Point(at.X + NearPixels, at.Y), out off);
        if (off) return null;
        double reach = Nm(here._latitude, here._longitude, beside._latitude, beside._longitude);
        var edges = new List<Edge>();
        if (Settings.ShowNoEscape.Value) edges.AddRange(TorpedoNoEscape.Edges);
        if (Settings.ShowBattleSonar.Value) edges.AddRange(BattleSonarLayer.Edges);
        if (Settings.ShowBattleRadar.Value) edges.AddRange(BattleRadarLayer.Edges);
        edges.AddRange(ContactAreas.Edges);
        return LostMissiles.At(here._latitude, here._longitude, reach) ?? At(edges, here._latitude, here._longitude, reach) ?? JamHints.At(here._latitude, here._longitude, reach) ?? Fuel(here._latitude, here._longitude, reach) ?? IslandMarks.At(here._latitude, here._longitude, reach);
    }

    /// <summary>The game's own thin circle round a selected aircraft (or a submarine on batteries): how far it can still go.</summary>
    private static string Fuel(double lat, double lon, double reach)
    {
        var unit = Singleton<RenderPosition>.Instance?.getSelectedObject();
        if (unit == null || unit.IsDestroyed || unit._taskforce != Globals._playerTaskforce || unit.RangeOnMap == null) return null;
        float range = unit.RangeOnMap.Value;
        if (range <= 0f || range >= LongestDrawnRange || Math.Abs(Nm(unit._geoPosition._latitude, unit._geoPosition._longitude, lat, lon) - range * NmPerUnit) > reach) return null;
        string nm = $"{range * NmPerUnit:0} nm";
        if (unit is Submarine) return $"{NameOf(unit)}: distance left on batteries, {nm}\nHow far the submarine can still go submerged at the speed it has now. Slower takes it farther.";
        return $"{NameOf(unit)}: fuel range, {nm}\n" + (unit.VirtualRecovery != null && unit.VirtualRecovery.HasDestination
            ? "How far the aircraft can still fly out from here and have fuel to get back to its base."
            : "How far the aircraft can still fly from here on its fuel. It has no base to return to.") + "\nIt changes with height and speed. This is not a radar or weapon range.";
    }

    /// <summary>Drawn on the map itself: a tooltip opened by hand is not shown by the game's interface.</summary>
    private static void Show(Point at, string text)
    {
        if (!(VisualTreeHelper.GetParent(_map) is Panel over)) return;
        if (_tip == null)
        {
            _words = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 420f, Foreground = new SolidColorBrush(Color.FromArgb(255, 215, 218, 222)) };
            _tip = new Border
            {
                Child = _words, Padding = new Thickness(8f, 5f, 8f, 6f), BorderThickness = new Thickness(1f), IsHitTestVisible = false,
                Background = new SolidColorBrush(Color.FromArgb(240, 38, 40, 43)), BorderBrush = new SolidColorBrush(Color.FromArgb(255, 78, 85, 94)),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            Panel.SetZIndex(_tip, 1000);
        }
        if (VisualTreeHelper.GetParent(_tip) != over)
        {
            (VisualTreeHelper.GetParent(_tip) as Panel)?.Children.Remove(_tip);
            over.Children.Add(_tip);
        }
        _words.Text = text;
        // beside the pointer, on the side where there is room
        _tip.Margin = new Thickness(0f);
        _tip.Measure(new Size(450f, 1000f));
        float w = _tip.DesiredSize.Width, h = _tip.DesiredSize.Height;
        float x = at.X + 16f + w > _map.ActualWidth ? at.X - 10f - w : at.X + 16f, y = at.Y + 16f + h > _map.ActualHeight ? at.Y - 10f - h : at.Y + 16f;
        _tip.Margin = new Thickness(Math.Max(0f, x), Math.Max(0f, y), 0f, 0f);
        _tip.Visibility = Visibility.Visible;
    }

    // ----- the shortcuts -----------------------------------------------------------------------------------------

    /// <summary>The add-on's shortcuts on the battle map that are switched on, with the keys as they are bound now.</summary>
    internal static string Shortcuts()
    {
        var l = new List<string>();
        string home = MenuHotkeys.KeyOf(KeyAction.AircraftReturnToBase), cease = MenuHotkeys.KeyOf(KeyAction.CeaseFire);
        if (Settings.DragSelect.Value)
        {
            l.Add("Shift + drag: select your units in a box (or your missiles in flight, if no units are in it)");
            l.Add("Shift + click: add or remove a unit, also in the formation manager");
            l.Add("Right-click with a group: map = move, enemy = attack, own unit = more orders");
            if (home != null) l.Add($"{home}: aircraft return to base, the whole group");
            if (cease != null) l.Add($"{cease}: cease fire, the whole group");
            l.Add("Esc: call off the attack you just gave the group");
        }
        if (Settings.SonobuoyPatterns.Value)
            l.Add("Ctrl + Alt + drag: lay a sonobuoy pattern in a box. Right-click cancels.\n    Shift as you pick the pattern: after the aircraft's present orders");
        if (Settings.ClickSelectsLeader.Value) l.Add("Click: select the formation's leader. Ctrl + click: the unit itself");
        else if (Settings.DoubleClickLeader.Value) l.Add("Double-click: select the formation's leader");
        if (Settings.RightClickOwnUnit.Value) l.Add("Right-click your own unit: its menu");
        if (Settings.ShowBattleRadar.Value || Settings.ShowBattleSonar.Value || Settings.ShowNoEscape.Value) l.Add("Rest the mouse on a radar, sonar or torpedo circle: whose it is");
        l.Add("Rest the mouse on the edge of a purple jamming wedge: what it does to the enemy, and which of your jammers does it best");
        return l.Count == 0 ? null : "Pacific 2027 shortcuts\n\n" + string.Join("\n", l);
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject root, int most)
    {
        var next = new Queue<DependencyObject>();
        next.Enqueue(root);
        while (next.Count > 0 && most-- > 0)
        {
            var at = next.Dequeue();
            yield return at;
            int n = at is Visual ? VisualTreeHelper.GetChildrenCount(at) : 0;
            for (int i = 0; i < n; i++) if (VisualTreeHelper.GetChild(at, i) is DependencyObject c) next.Enqueue(c);
            if (at is Popup { Child: { } inside }) next.Enqueue(inside);
            if (at is FrameworkElement { ContextMenu: { } menu }) next.Enqueue(menu);
            // a closed menu's own entries are not in the visual tree yet
            if (at is ItemsControl items && !(at is TreeView)) foreach (var o in items.Items) if (o is FrameworkElement f && VisualTreeHelper.GetParent(f) == null) next.Enqueue(f);
        }
    }

    private static void Dress(SceneMapViewModel model)
    {
        if (_map == null) return;
        if ((_list == null || Tools.Count == 0) && _searches < 10)
        {
            _searches++;
            DependencyObject top = _map;
            for (var p = top; p != null; p = VisualTreeHelper.GetParent(p)) { top = p; if (p is MapScreenView) break; }
            foreach (var o in Below(top, 6000))
            {
                if (o is ToolBar bar && !Tools.Contains(bar) && Within(bar)) Tools.Add(bar);
                if (_list == null && o is ItemsControl list && ReferenceEquals(list.ItemsSource, model.Layers)) _list = list;
            }
        }
        if (_list != null)
            foreach (var (layer, tip) in BattleLayerSwitch.Tips())
                if (_list.ItemContainerGenerator.ContainerFromItem(layer) is FrameworkElement row && !(row.ToolTip is string)) row.ToolTip = tip;
        foreach (var bar in Tools) Button(bar);
    }

    private static bool Within(DependencyObject at)
    {
        for (int i = 0; at != null && i < 6; i++, at = VisualTreeHelper.GetParent(at)) if (at is MapDrawToolbarView) return true;
        return false;
    }

    private static void Button(ToolBar bar)
    {
        string text = Shortcuts();
        Button mine = null;
        foreach (var o in bar.Items) if (o is Button { Tag: string t } b && t == Mark) mine = b;
        if (mine == null)
        {
            mine = new Button { Tag = Mark, Focusable = false, Width = 30f, Height = 30f, Content = new TextBlock { Text = "?", FontSize = 18f } };
            ToolTipService.SetInitialShowDelay(mine, 100);
            ToolTipService.SetShowDuration(mine, 60000);
            ToolTipService.SetPlacement(mine, PlacementMode.Top);
            bar.Items.Add(mine);
        }
        if (!Equals(mine.ToolTip as string, text)) mine.ToolTip = text;
        mine.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ----- patches -----------------------------------------------------------------------------------------------

    /// <summary>Remembers which element is the battle map.</summary>
    [HarmonyPatch(typeof(InteractionStateBroker), "MouseEvent")]
    internal static class MapPatch
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix(InteractionStateBroker __instance)
        {
            if (_failures > 2 || !Settings.MapHints.Value || ReferenceEquals(__instance, _broker)) return;
            try
            {
                if (!SonobuoyPatternTool.IsTacticalMap(__instance)) return;
                var map = SonobuoyPatternTool.MapOf(__instance);
                if (map == null) return;
                Hide();
                _broker = __instance; _map = map; _list = null; Tools.Clear(); _searches = 0; _nextLook = 0;
            }
            catch (Exception ex) { Failed(ex); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), "Update")]
    internal static class TickPatch
    {
        static void Postfix(SceneMapViewModel __instance)
        {
            if (_failures > 2 || _map == null || Globals._mainGameViewModel == null) return;
            try
            {
                if (!Settings.MapHints.Value) { Hide(); return; }
                float now = UnityEngine.Time.realtimeSinceStartup;
                Hover(now);
                if (now < _nextLook) return;
                _nextLook = now + (_list is MenuItem { IsSubmenuOpen: true } ? 0.2f : 1f);
                Dress(__instance);
            }
            catch (Exception ex) { Failed(ex); }
        }
    }

    [HarmonyPatch(typeof(SceneMapViewModel), nameof(SceneMapViewModel.Dispose))]
    internal static class DisposePatch
    {
        static void Prefix()
        {
            try { Hide(); if (_tip != null) (VisualTreeHelper.GetParent(_tip) as Panel)?.Children.Remove(_tip); } catch (Exception) { }
            _tip = null; _words = null; _broker = null; _map = null; _list = null; Tools.Clear(); _searches = 0;
        }
    }

    private static void Failed(Exception ex)
    {
        _failures++;
        Plugin.Log.LogWarning("Map hints: " + ex);
    }
}
