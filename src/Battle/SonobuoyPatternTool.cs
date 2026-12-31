using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MapControl;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Sonobuoy patterns in a tactical battle. Hold Ctrl+Alt and drag a box on the map (or Ctrl+Alt-click one corner,
/// then click the other). On release a menu offers Field (grid), Barrier line, Circle and Zig-zag sweep: the selected
/// aircraft (all of a Shift-selected group, else the one selected with its flight), or else every airborne aircraft of ours carrying passive sonobuoys and not attacking,
/// spread over the box and drop their passive buoys. Right- or middle-click cancels the box.
/// Orders are given exactly as the game's own "Sonobuoy line" tool gives them (SonobuoyLineState): one
/// AttackAtWaypoint per buoy (salvo 1, the buoy's ammunition name), chained one after the other on the unit's
/// route, after ceasing fire, clearing the order, leaving the formation and clearing the route - or, with Shift
/// held when the pattern is picked, appended to the route like a Shift-click line.
/// </summary>
internal static class SonobuoyPatternTool
{
    private enum Phase { Idle, Dragging, SecondCorner }

    private sealed class Corner : ISnapPoint { public GeoPosition SnapPosition { get; set; } }

    internal sealed class Flier
    {
        public ObjectBase Unit;
        public List<KeyValuePair<string, int>> Stock = new List<KeyValuePair<string, int>>();   // passive buoy ammo -> how many it may drop
        public int Buoys => Stock.Sum(s => s.Value);
        public double RangeNm;
    }

    private static Phase _phase;
    private static GeoPosition _a, _b;
    private static Point _aScreen;
    private static PolygonDrawing _box;
    private static readonly Corner[] _corners = { new Corner(), new Corner(), new Corner(), new Corner() };
    private static bool _failedLogged;
    private static object _armedIn; // the battle it was armed in
    private static bool _armed => _armedIn != null && ReferenceEquals(_armedIn, Globals._mainGameViewModel); // "Lay sonobuoy pattern" was picked from the group's menu: the next box needs no Ctrl+Alt

    private static bool Active =>
        Settings.SonobuoyPatterns == null || Settings.SonobuoyPatterns.Value;

    private static bool CtrlAlt =>
        (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
        (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) || Input.GetKey(KeyCode.AltGr));

    private static bool Shift => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

    // ----- map input -------------------------------------------------------------------------------------------

    /// <summary>All mouse presses, moves and wheel turns on a game map pass through the broker's private MouseEvent.</summary>
    [HarmonyPatch]
    internal static class DownPatch
    {
        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(InteractionStateBroker), "MouseEvent")
            ?? throw new MissingMethodException("InteractionStateBroker", "MouseEvent");

        [HarmonyPriority(Priority.First)]
        static bool Prefix(InteractionStateBroker __instance, MouseEventArgs args)
        {
            try { return OnMouse(__instance, args); }
            catch (Exception ex)
            {
                if (!_failedLogged) Plugin.Log.LogError("Sonobuoy patterns: " + ex);
                _failedLogged = true;
                try { Cancel(); } catch (Exception) { }
                return true;
            }
        }
    }

    /// <summary>A left button release (not routed to the interaction state) ends a drag.</summary>
    [HarmonyPatch]
    internal static class UpPatch
    {
        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(InteractionStateBroker), "MouseUp")
            ?? throw new MissingMethodException("InteractionStateBroker", "MouseUp");

        /// <summary>Ends a drag on the left release, and keeps that release (or the one after the second-corner click)
        /// from reaching the map as an ordinary click.</summary>
        static bool Prefix(InteractionStateBroker __instance, MouseButtonEventArgs args)
        {
            try
            {
                if (args == null || args.ChangedButton != MouseButton.Left) return true;
                if (_swallowUp && _phase != Phase.Dragging) { _swallowUp = false; args.Handled = true; return false; }
                if (_phase != Phase.Dragging) return true;
                var map = MapOf(__instance);
                if (map == null) return true;
                var pos = args.GetPosition(map);
                var geo = map.ViewToGeoPositionClamped(pos, out _);
                Released(pos, geo);
                args.Handled = true;
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning("Sonobuoy patterns: " + ex.Message);
                try { Cancel(); } catch (Exception) { }
                return true;
            }
        }
    }

    private static bool OnMouse(InteractionStateBroker broker, MouseEventArgs args)
    {
        if (!Active || args == null) { if (_phase != Phase.Idle) Cancel(); return true; }
        if (args is MouseWheelEventArgs) return true;
        if (_phase == Phase.Idle && !(args is MouseButtonEventArgs)) return true;
        if (!IsTacticalMap(broker)) return true;
        var map = MapOf(broker);
        if (map == null) return true;
        var pos = args.GetPosition(map);
        var geo = map.ViewToGeoPositionClamped(pos, out bool offDisc);

        if (args is MouseButtonEventArgs mb)
        {
            if ((_phase != Phase.Idle || _armed && mb.ButtonState == MouseButtonState.Pressed) && (mb.ChangedButton == MouseButton.Right || mb.ChangedButton == MouseButton.Middle))
            {
                Cancel();
                args.Handled = true;
                return false;
            }
            if (mb.ChangedButton != MouseButton.Left || mb.ButtonState != MouseButtonState.Pressed) return _phase == Phase.Idle;
            if (_phase == Phase.Idle)
            {
                if (!CtrlAlt && !_armed || offDisc) return true;
                _armedIn = null;
                _pending = null;     // a new box replaces a menu still waiting to open
                _swallowUp = false;
                _a = _b = geo;
                _aScreen = pos;
                _phase = Phase.Dragging;
                ShowBox();
                args.Handled = true;
                return false;
            }
            if (_phase == Phase.SecondCorner)
            {
                if (offDisc) { args.Handled = true; return false; }
                _b = geo;
                _swallowUp = true;   // this click's release must not reach the map
                Finish();
                args.Handled = true;
                return false;
            }
            args.Handled = true;
            return false;
        }

        // Mouse move with a box under way.
        if (!offDisc) { _b = geo; UpdateBox(); }
        if (_phase == Phase.Dragging)
        {
            if (!Input.GetMouseButton(0)) { Released(pos, _b); return true; }
            args.Handled = true;    // keep the map from panning while the box is dragged
            return false;
        }
        return true;                // second-corner mode: hover and tooltips still work
    }

    private static void Released(Point pos, GeoPosition geo)
    {
        if (_phase != Phase.Dragging) return;
        _b = geo;
        float dx = pos.X - _aScreen.X, dy = pos.Y - _aScreen.Y;
        if (dx * dx + dy * dy < 64f)
        {
            // A click rather than a drag: the next click sets the opposite corner.
            _phase = Phase.SecondCorner;
            Globals._mainGameViewModel?.RaiseAlert("Sonobuoy pattern: click the opposite corner of the box (right-click cancels).");
            return;
        }
        Finish();
    }

    internal static bool IsTacticalMap(InteractionStateBroker broker)
    {
        var vm = Globals._mainGameViewModel;
        if (vm == null || !vm.gameObject.activeSelf || vm.StateManager == null) return false;
        // Only the battle map's broker shows the battle's interaction state (the campaign map and the mission editor
        // have their own state managers). CurrentState is a UniRx property, read without referencing UniRx.
        var current = ValueOf(CurrentStateProp?.GetValue(vm.StateManager));
        return current != null && ReferenceEquals(current, broker.InteractionState);
    }

    private static readonly PropertyInfo CurrentStateProp = AccessTools.Property(typeof(InteractionStateManager), "CurrentState");

    internal static MapBase MapOf(InteractionStateBroker broker) =>
        broker.AssociatedObject as MapBase ?? broker.Target as MapBase;

    private static object ValueOf(object reactive) =>
        reactive?.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(p => p.Name == "Value" && p.GetIndexParameters().Length == 0)?.GetValue(reactive);

    // ----- the box on the map ----------------------------------------------------------------------------------

    private static readonly MethodInfo AttachPreview = AccessTools.Method(typeof(MapDrawingLayer), "AttachPreview");
    private static readonly MethodInfo DetachPreview = AccessTools.Method(typeof(MapDrawingLayer), "DetachPreview");

    /// <summary>Puts a drawing on the battle map without adding it to the player's own (saved) drawings.</summary>
    internal static void Attach(IDrawing drawing)
    {
        var layer = Globals._mainGameViewModel?.Drawings;
        if (layer != null) AttachPreview?.Invoke(layer, new object[] { drawing });
    }

    internal static void Detach(IDrawing drawing)
    {
        var layer = Globals._mainGameViewModel?.Drawings;
        if (layer != null) DetachPreview?.Invoke(layer, new object[] { drawing });
    }

    private static void ShowBox()
    {
        HideBox();
        var layer = Globals._mainGameViewModel?.Drawings;
        if (layer == null || AttachPreview == null) return;
        _box = new PolygonDrawing { ColorPreset = DrawingColorPreset.Cyan };
        _box.Points.AddRange(_corners);
        UpdateBox();
        AttachPreview.Invoke(layer, new object[] { _box });
    }

    private static void UpdateBox()
    {
        if (_box == null) return;
        _corners[0].SnapPosition = new GeoPosition(_a._latitude, _a._longitude);
        _corners[1].SnapPosition = new GeoPosition(_a._latitude, _b._longitude);
        _corners[2].SnapPosition = new GeoPosition(_b._latitude, _b._longitude);
        _corners[3].SnapPosition = new GeoPosition(_b._latitude, _a._longitude);
        _box.Update();
    }

    private static void HideBox()
    {
        var layer = Globals._mainGameViewModel?.Drawings;
        if (_box != null && layer != null && DetachPreview != null)
        {
            try { DetachPreview.Invoke(layer, new object[] { _box }); }
            catch (Exception ex) { Plugin.Log.LogWarning("Sonobuoy patterns: removing the box: " + ex.Message); }
        }
        _box = null;
    }

    private static void Cancel()
    {
        _phase = Phase.Idle;
        _pending = null;
        _armedIn = null;
        HideBox();
    }

    /// <summary>The next drag on the map draws the box, as with Ctrl+Alt held.</summary>
    internal static void Arm()
    {
        _armedIn = Globals._mainGameViewModel;
        Globals._mainGameViewModel?.RaiseAlert("Sonobuoy pattern: drag a box on the map (or click two corners). Right-click cancels.");
    }

    /// <summary>How many of these units could lay passive sonobuoys now; 0 with the tool switched off.</summary>
    internal static int Layers(IEnumerable<ObjectBase> units) => Active ? units.Count(u => u.IsAirUnit && Airborne(u) && FlierOf(u, false) != null) : 0;

    // ----- the menu --------------------------------------------------------------------------------------------

    private static readonly (BuoyPattern Pattern, string Name)[] Choices =
    {
        (BuoyPattern.Field, "Field (grid)"),
        (BuoyPattern.Barrier, "Barrier line"),
        (BuoyPattern.Circle, "Circle around the centre"),
        (BuoyPattern.Sweep, "Zig-zag sweep"),
    };

    private static void Finish()
    {
        _phase = Phase.Idle;
        UpdateBox();
        var vm = Globals._mainGameViewModel;
        // Box in a flat frame (nm) from its south-west corner.
        var b = SonobuoyGeometry.ToLocal(_b._latitude, _b._longitude, _a._latitude, _a._longitude);
        double w = Math.Abs(b.X), h = Math.Abs(b.Y);
        if (w < 0.5 && h < 0.5) { HideBox(); return; }
        SonobuoyGeometry.ToGeo(new Pt(Math.Min(0, b.X), Math.Min(0, b.Y)), _a._latitude, _a._longitude, out double lat0, out double lon0);

        var fliers = Fliers(out string who);
        if (fliers.Count == 0)
        {
            HideBox();
            vm?.RaiseAlert(who == "selected group" ? "Sonobuoy pattern: none of the selected aircraft is up with passive sonobuoys."
                : "Sonobuoy pattern: no aircraft of ours in the air with passive sonobuoys (and not attacking).");
            return;
        }
        var planes = fliers.Select(f =>
        {
            var at = f.Unit._geoPosition;
            return new BuoyPlane(SonobuoyGeometry.ToLocal(at._latitude, at._longitude, lat0, lon0), f.Buoys);
        }).ToList();

        var items = new TrulyObservableCollection<ContextMenuItem>();
        foreach (var (pattern, name) in Choices)
        {
            var plan = SonobuoyGeometry.PlanAt(pattern, w, h, SonobuoyGeometry.ToolSpacingNm, planes);
            if (plan.Total == 0) continue;
            string label = $"{name}: {plan.Total} buoys {plan.SpacingNm:0.0} nm apart, {plan.Aircraft} aircraft";
            items.Add(MenuItem(label, () => Apply(plan, fliers, lat0, lon0, name)));
        }
        items.Add(MenuItem($"Cancel ({who}: {fliers.Sum(f => f.Buoys)} passive buoys, box {w:0} x {h:0} nm)", HideBox));
        OpenWhenReleased(items);
    }

    // ----- opening the menu once the keys are let go -------------------------------------------------------------
    // The menu used to open on the left release with Ctrl+Alt still held: letting go of Alt closes a Noesis menu
    // (as Alt does in Windows), and the release itself reached the map as a click, so the menu flashed and vanished.
    // Now it waits until the mouse buttons, Ctrl and Alt are all up, then opens a frame later.

    private static TrulyObservableCollection<ContextMenuItem> _pending;
    private static bool _swallowUp;
    private static MenuOpener _opener;

    private static void OpenWhenReleased(TrulyObservableCollection<ContextMenuItem> items)
    {
        _pending = items;
        if (_opener == null)
        {
            var go = new GameObject("Pacific2027 sonobuoy menu");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _opener = go.AddComponent<MenuOpener>();
        }
        _opener.Arm();
    }

    private static bool AnyHeld =>
        Input.GetMouseButton(0) || Input.GetMouseButton(1) || Input.GetMouseButton(2) ||
        Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
        Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) || Input.GetKey(KeyCode.AltGr);

    internal sealed class MenuOpener : MonoBehaviour
    {
        private int _quietFrames;
        private float _since;

        internal void Arm() { _quietFrames = 0; _since = Time.unscaledTime; enabled = true; }

        private void Update()
        {
            if (_pending == null) { enabled = false; return; }
            try
            {
                // Wait for every key and button to be up for two frames (or give up waiting after 10 s).
                if (AnyHeld && Time.unscaledTime - _since < 10f) { _quietFrames = 0; return; }
                if (++_quietFrames < 2) return;
                var items = _pending;
                _pending = null;
                enabled = false;
                OpenMenu(items);
            }
            catch (Exception ex)
            {
                _pending = null;
                enabled = false;
                Plugin.Log.LogWarning("Sonobuoy patterns: opening the menu: " + ex.Message);
                HideBox();
            }
        }
    }

    private static readonly ConstructorInfo ItemCtor = typeof(ContextMenuItem).GetConstructors()
        .FirstOrDefault(c => c.GetParameters().Length > 2 && c.GetParameters()[0].Name == "label" && c.GetParameters()[2].ParameterType == typeof(System.Windows.Input.ICommand));

    /// <summary>A game context-menu item (built by reflection: its constructor's optional UniRx parameters stay null).</summary>
    internal static ContextMenuItem MenuItem(string label, Action onClick, TrulyObservableCollection<ContextMenuItem> children = null, string tip = null)
    {
        var ps = ItemCtor.GetParameters();
        var args = new object[ps.Length];
        for (int i = 0; i < ps.Length; i++) args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : null;
        args[0] = label;
        args[1] = children;
        int tips = Array.FindIndex(ps, p => p.Name == "tooltip");
        if (tip != null && tips >= 0) args[tips] = tip;
        if (onClick != null) args[2] = new DelegateCommand(_ =>
        {
            try { onClick(); }
            catch (Exception ex) { Plugin.Log.LogError("Sonobuoy patterns: " + ex); HideBox(); }
        });
        return (ContextMenuItem)ItemCtor.Invoke(args);
    }

    private static Noesis.ContextMenu _hooked;

    /// <summary>Opens the game's own map context menu (as InteractionState.OpenContextMenu does), at the mouse.</summary>
    private static void OpenMenu(TrulyObservableCollection<ContextMenuItem> items)
    {
        var menu = MainGameView.Instance?.ContextMenuCanvas?.ContextMenu;
        if (menu == null) { HideBox(); return; }
        if (_hooked != menu)
        {
            menu.Closed += (s, e) => HideBox();
            _hooked = menu;
        }
        menu.ItemsSource = items;
        menu.IsOpen = true;
    }

    // ----- who flies -------------------------------------------------------------------------------------------

    /// <summary>The aircraft of the Shift-selected group; else the selected aircraft and its flight if any of them carry passive buoys; else every one of ours that can.</summary>
    private static List<Flier> Fliers(out string who)
    {
        bool append = Shift;
        var selected = Singleton<RenderPosition>.Instance?.getSelectedObject();
        // Several picked by hand: exactly those, whatever flights they belong to.
        var chosen = DragSelect.GroupWith(selected).Where(u => u != null && u.IsAirUnit).ToList();
        if (chosen.Count > 0)
        {
            who = "selected group";
            return chosen.Where(u => Airborne(u) && u.AcceptsOrdersFromPlayer).Select(u => FlierOf(u, append)).Where(f => f != null).ToList();
        }
        if (selected != null && selected.IsAirUnit && selected.AcceptsOrdersFromPlayer)
        {
            var group = new List<ObjectBase> { selected };
            var formation = selected.Formation;
            if (formation != null)
                foreach (var st in formation.Stations)
                    if (st?.UnitObject != null && st.UnitObject.IsAirUnit && !group.Contains(st.UnitObject)) group.Add(st.UnitObject);
            var picked = group.Where(Airborne).Select(u => FlierOf(u, append)).Where(f => f != null).ToList();
            if (picked.Count > 0) { who = picked.Count == 1 ? "selected aircraft" : "selected flight"; return picked; }
        }
        who = "all ASW aircraft";
        var tf = Globals._playerTaskforce;
        if (tf == null) return new List<Flier>();
        return tf._taskforceAircraft.Concat(tf._taskforceHelicopters).Distinct()
            .Where(u => Airborne(u) && u.AcceptsOrdersFromPlayer && !Attacking(u))
            .Select(u => FlierOf(u, append)).Where(f => f != null).ToList();
    }

    internal static bool Airborne(ObjectBase u) =>
        u != null && u.gameObject.activeInHierarchy && !u.IsDestroyed && !u.Disabled && !u.IsLanding && u._userRoot != null;

    /// <summary>On an attack: engaging now, or an attack waypoint with anything but sonobuoys.</summary>
    internal static bool Attacking(ObjectBase u)
    {
        if (u._currentEngageTasks.Count > 0) return true;
        foreach (var t in u._userRoot.TaskViewModels)
            if (t?.Task is AttackAtWaypoint aw && aw._ammo != null && aw._ammo._ap._subType != Ammunition.Type.Sonobuoy) return true;
        return false;
    }

    private static readonly PropertyInfo AmmoDictProp = AccessTools.Property(typeof(ObjectBase), "AmmunitionNameToAmmunitionDictionary");

    internal static Flier FlierOf(ObjectBase u, bool append)
    {
        if (!(AmmoDictProp?.GetValue(u) is IEnumerable dict)) return null;
        var f = new Flier { Unit = u };
        foreach (var o in dict)
        {
            if (!(o is KeyValuePair<string, Ammunition> kv) || kv.Value?._ap == null) continue;
            var ap = kv.Value._ap;
            if (ap._subType != Ammunition.Type.Sonobuoy || IsActiveBuoy(ap)) continue;
            int n = Available(u, kv.Key, append);
            if (n <= 0) continue;
            f.Stock.Add(new KeyValuePair<string, int>(kv.Key, n));
            f.RangeNm = Math.Max(f.RangeNm, PassiveRangeNm(ap));
        }
        if (f.Buoys == 0) return null;
        f.Stock = f.Stock.OrderByDescending(s => s.Value).ToList();
        return f;
    }

    /// <summary>Buoys of this type the unit may still plan, counted as SonobuoyLineState counts them.</summary>
    internal static int Available(ObjectBase u, string ammo, bool append)
    {
        int n = u.getAmmunitionAmountByName(ammo);
        if (append && u._userRoot != null)
            foreach (var t in u._userRoot.TaskViewModels)
                if (t?.Task is AttackAtWaypoint aw && aw._ammunitionName == ammo) n -= aw._salvo;
        foreach (var e in u._currentEngageTasks)
            if (e._ammoId == ammo) n -= e._shotsToFire;
        foreach (var ws in u._obp._weaponSystems)
            if (ws._executingEngageTask && ws._ammoForEngage?._ap?._ammunitionFileName == ammo) n--;
        return n;
    }

    // ----- passive or active -----------------------------------------------------------------------------------

    private static readonly Dictionary<string, bool> _active = new Dictionary<string, bool>();
    private static readonly Dictionary<string, double> _range = new Dictionary<string, double>();

    /// <summary>
    /// The game's own test: a buoy is active when any sonar it carries has an active range in sensors.ini
    /// (SimpleObjectParameters.GetActiveSonar), which a dropped buoy also records in _isActiveSonobuoy
    /// (Bomb: a sensor that IsActiveSensor). The MPA AI drops the type with _isActiveSonobuoy false.
    /// </summary>
    private static bool IsActiveBuoy(AmmunitionParameters ap)
    {
        if (ap._isActiveSonobuoy) return true;
        string key = ap._ammunitionFileName ?? "";
        if (_active.TryGetValue(key, out bool known)) return known;
        bool active = false;
        try
        {
            var ini = Utils.openVirtualIniFile("systems", "sensors", "sensors");
            foreach (var s in Sonars(ap))
                if (ini != null && ini.doesSectionExist(s) &&
                    (ini.readValue(s, "ActiveRange", 0f, false) > 0f || ini.readValue(s, "ActiveRangeNM", 0f, false) > 0f))
                { active = true; break; }
        }
        catch (Exception ex) { Plugin.Log.LogWarning($"Sonobuoy patterns: reading {key}'s sonar: {ex.Message}"); }
        _active[key] = active;
        return active;
    }

    /// <summary>How far the buoy hears (nm): the game's own passive-range estimate (as in its encyclopedia), else sensors.ini PassiveRange.</summary>
    private static double PassiveRangeNm(AmmunitionParameters ap)
    {
        string key = ap._ammunitionFileName ?? "";
        if (_range.TryGetValue(key, out double r)) return r;
        r = 0;
        foreach (var s in Sonars(ap))
        {
            try { r = Math.Max(r, PointValueSensorScorer.EstimatePassiveSonarRanges(s, null, 0f).Weighted); }
            catch (Exception) { }
            if (r <= 0)
            {
                try
                {
                    var ini = Utils.openVirtualIniFile("systems", "sensors", "sensors");
                    if (ini != null && ini.doesSectionExist(s)) r = Math.Max(r, ini.readValue(s, "PassiveRange", 0f, false) / 1.852f);
                }
                catch (Exception) { }
            }
        }
        _range[key] = r;
        return r;
    }

    private static IEnumerable<string> Sonars(AmmunitionParameters ap) =>
        (ap._sonarList ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0);

    // ----- orders ----------------------------------------------------------------------------------------------

    private static readonly PropertyInfo CurrentOrderProp = AccessTools.Property(typeof(ObjectBase), "CurrentOrder");

    private static void Apply(BuoyPlan plan, List<Flier> fliers, double lat0, double lon0, string name)
    {
        HideBox();
        bool append = Shift;
        bool spoke = false;
        int given = 0;
        for (int k = 0; k < fliers.Count && k < plan.Routes.Count; k++)
        {
            var route = plan.Routes[k];
            var f = fliers[k];
            var u = f.Unit;
            if (route.Count == 0 || u == null || u.IsDestroyed || u._userRoot == null) continue;
            int dropped;
            // A wingman flies out with its leader and takes its own lane near the area.
            if (!append && FlyOutTogether.Wait(u, route, lat0, lon0, fliers, plan.Routes)) dropped = Math.Min(route.Count, f.Buoys);
            else
            {
                FlyOutTogether.Forget(u);
                dropped = Lane(u, route, lat0, lon0, append, f);
                if (!append && dropped > 0) FlyOutTogether.ThenRejoin(u);
            }
            if (dropped == 0) continue;
            given++;
            var vm = Globals._mainGameViewModel;
            string roger = Singleton<LanguageResourceHandler>.Instance?.getText("OrderLog", "RogerThat", false, false) ?? "Roger";
            vm?.RaiseAlert(u, $"${{Name}}: {roger} ({name.ToLowerInvariant()}, {dropped} passive buoys)");
            if (!spoke) { Singleton<VoiceMessage>.Instance?.PlayVoiceMessage("RogerThat", u); spoke = true; }
        }
        Plugin.Log.LogInfo($"Sonobuoy pattern {plan.Pattern}: {plan.Total} drops, {plan.SpacingNm:0.0} nm apart, {given} aircraft{(append ? " (appended)" : "")}.");
    }

    /// <summary>Puts the drops of a lane on the unit's route; returns how many.</summary>
    internal static int Lane(ObjectBase u, List<Pt> route, double lat0, double lon0, bool append, Flier f)
    {
        if (!append) TakeOver(u);
        var left = f.Stock.Select(s => new KeyValuePair<string, int>(s.Key, Math.Min(s.Value, Available(u, s.Key, true)))).ToList();
        VisualActionTask last = null;
        int dropped = 0;
        foreach (var p in route)
        {
            int i = left.FindIndex(s => s.Value > 0);
            if (i < 0) break;
            SonobuoyGeometry.ToGeo(p, lat0, lon0, out double lat, out double lon);
            var at = new GeoPosition(lat, lon);
            var task = u.SetAttackAtWaypointTask(left[i].Key, null, at, at, 1, last);
            if (task == null) break;
            last = task;
            left[i] = new KeyValuePair<string, int>(left[i].Key, left[i].Value - 1);
            dropped++;
        }
        return dropped;
    }

    /// <summary>What SonobuoyLineState does before a new (non-Shift) line: cease fire, clear the order, leave the formation, clear the route.</summary>
    internal static void TakeOver(ObjectBase u)
    {
        if (!u._alignmentTasks.Any(t => t._isGuidingWeapon))
            u.CeaseFire(report: false, clearOrder: true, formationCheck: true, stopJamming: false);
        var order = ValueOf(CurrentOrderProp?.GetValue(u)) as Order;
        if (order != null && order.OrderType != Order.Type.None) u.setOrder(Order.Type.None, (ObjectBase)null, displayOrderText: false);
        if (u.Formation != null && u.Formation.LeaderStation?.UnitObject != u) u.Formation.MakeUnitActIndependently(u);
        u.RemoveWaypoints();
    }
}
