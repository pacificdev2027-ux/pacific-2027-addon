using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MapControl;
using Noesis;
using SeaPower;
using SeaPower.LiveMap;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// Battle map: Shift + left drag draws a box that selects every unit of ours in it. The game itself only knows one selected
/// unit, so the box selects one of them there (its panels show that one) and the add-on keeps the rest, ringed on the map,
/// until something else is selected. A right-click on the map or on an enemy then goes to all of them - moves through the
/// game's own right-click order, attacks through its own automatic weapon choice - and the right-click menu of any of them
/// offers the group's other orders. Its "Engage with" arms a weapon: the next box (no Shift needed) or click picks the targets,
/// and the group's missiles are shared out evenly over them. A box with none of our units in it takes our missiles, torpedoes and guided bombs in
/// flight instead: a right-click redirects those that still have their datalink or wire. A Shift-click on one of our units adds it to the
/// group or takes it out; anywhere else it reaches the map as before.
/// </summary>
internal static class DragSelect
{
    private sealed class Corner : ISnapPoint { public GeoPosition SnapPosition { get; set; } }

    private const float DragPixels = 8f, MarkPixels = 17f;
    private const double SpreadNm = 2.0; // units sent to one point take places this far apart round it
    private const double VehicleSpreadNm = 0.1;

    private static bool _pressed, _dragging, _finish, _ordering, _spoke, _failedLogged;
    private static GeoPosition _a, _b;
    private static Point _at;
    private static MapBase _map;
    private static PolygonDrawing _box;
    private static readonly Corner[] Corners = { new Corner(), new Corner(), new Corner(), new Corner() };
    private static readonly List<ObjectBase> Group = new List<ObjectBase>();
    private static readonly Dictionary<ObjectBase, Mark> Marks = new Dictionary<ObjectBase, Mark>();
    private static ObjectBase _first;
    private static ObjectBase _before; // what the game had selected when Shift + left was pressed
    private static float _selectedAt;
    private static Runner _runner;

    // "Engage with": a weapon is chosen and the next box or click picks its targets.
    private static bool _armed, _targeting;
    private static bool _cancellable; // the group has been given an attack that Esc can still call off
    private static string _weapon;   // null: each unit's own choice
    private static string _weaponName;
    private static int _perTarget;   // 0: everything

    private static bool Shift => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
    private static bool Ctrl => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
    private static bool Alt => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) || Input.GetKey(KeyCode.AltGr);

    // ----- the box ---------------------------------------------------------------------------------------------

    [HarmonyPatch]
    internal static class DownPatch
    {
        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(InteractionStateBroker), "MouseEvent") ?? throw new MissingMethodException("InteractionStateBroker", "MouseEvent");

        static bool Prefix(InteractionStateBroker __instance, MouseEventArgs args)
        {
            try { return OnMouse(__instance, args); }
            catch (Exception e) { Fail(e); return true; }
        }
    }

    [HarmonyPatch]
    internal static class UpPatch
    {
        static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(InteractionStateBroker), "MouseUp") ?? throw new MissingMethodException("InteractionStateBroker", "MouseUp");

        /// <summary>The release goes on to the map's drag handle (which holds the mouse), but not to the map as a click.</summary>
        static bool Prefix(MouseButtonEventArgs args)
        {
            if (args == null || args.ChangedButton != MouseButton.Left || !_pressed) return true;
            bool dragged = _dragging;
            _pressed = false;
            if (dragged || _targeting) { _finish = true; return false; }
            try { return !ShiftClick(); } catch (Exception e) { Fail(e); return true; }
        }
    }

    private static void Fail(Exception e)
    {
        if (!_failedLogged) Plugin.Log.LogError("Drag select: " + e);
        _failedLogged = true;
        _pressed = _dragging = _finish = _armed = _targeting = false;
        try { HideBox(); } catch (Exception) { }
    }

    private static bool OnMouse(InteractionStateBroker broker, MouseEventArgs args)
    {
        if (args == null || args is MouseWheelEventArgs) return true;
        if (_map == null && SonobuoyPatternTool.IsTacticalMap(broker)) _map = SonobuoyPatternTool.MapOf(broker); // for the rings of units picked in the Formation Manager
        if (args is MouseButtonEventArgs mb)
        {
            if (_armed && mb.ChangedButton != MouseButton.Left && mb.ButtonState == MouseButtonState.Pressed && SonobuoyPatternTool.IsTacticalMap(broker))
            {
                Disarm();
                Globals._mainGameViewModel?.RaiseAlert("Engage cancelled.");
                args.Handled = true;
                return false;
            }
            if (mb.ChangedButton != MouseButton.Left || mb.ButtonState != MouseButtonState.Pressed) return true;
            _pressed = _dragging = _targeting = false;
            if (!Settings.DragSelect.Value || !Shift && !_armed || Ctrl || Alt || !SonobuoyPatternTool.IsTacticalMap(broker)) return true;
            string state = broker.InteractionState?.GetType().Name;
            if (state != "DefaultInteractionState" && state != "UnitSelectedState") return true; // a drawing or attack tool is in hand
            var map = SonobuoyPatternTool.MapOf(broker);
            if (map == null) return true;
            _at = args.GetPosition(map);
            _a = _b = map.ViewToGeoPositionClamped(_at, out bool offDisc);
            if (offDisc) return true;
            _map = map;
            _pressed = true;
            _targeting = _armed;
            Run();
            _before = Singleton<RenderPosition>.Instance?.getSelectedObject();
            // The press picks targets or adds to the group. If it reached the game, that would select the unit under it, and the
            // release would find it selected already and take it out again.
            if (!_targeting && UnitThere() == null) return true;
            args.Handled = true;
            return false;
        }
        if (!_pressed || _map == null || SonobuoyPatternTool.MapOf(broker) != _map) return true;
        if (!Input.GetMouseButton(0)) return true; // the runner ends it
        var pos = args.GetPosition(_map);
        var geo = _map.ViewToGeoPositionClamped(pos, out bool off);
        if (!off) _b = geo;
        float dx = pos.X - _at.X, dy = pos.Y - _at.Y;
        if (!_dragging && dx * dx + dy * dy >= DragPixels * DragPixels) { _dragging = true; ShowBox(); }
        UpdateBox();
        args.Handled = true; // the map does not pan under the box
        return false;
    }

    private static void ShowBox()
    {
        HideBox();
        _box = new PolygonDrawing { ColorPreset = _targeting ? DrawingColorPreset.Red : DrawingColorPreset.Green };
        _box.Points.AddRange(Corners);
        UpdateBox();
        SonobuoyPatternTool.Attach(_box);
    }

    private static void UpdateBox()
    {
        if (_box == null) return;
        Corners[0].SnapPosition = new GeoPosition(_a._latitude, _a._longitude);
        Corners[1].SnapPosition = new GeoPosition(_a._latitude, _b._longitude);
        Corners[2].SnapPosition = new GeoPosition(_b._latitude, _b._longitude);
        Corners[3].SnapPosition = new GeoPosition(_b._latitude, _a._longitude);
        _box.Update();
    }

    private static void HideBox()
    {
        if (_box != null) SonobuoyPatternTool.Detach(_box);
        _box = null;
    }

    // ----- the group -------------------------------------------------------------------------------------------

    private static bool Usable(ObjectBase u) => u is WeaponBase w ? Flying(w) :
        u != null && !u.IsDestroyed && !u.Disabled && u.gameObject.activeInHierarchy && u.AcceptsOrdersFromPlayer && u._userRoot != null
        && (!u.IsAirUnit || !u.IsLanding) && !(u is LandUnit l && !l._isMobile);

    private static bool Flying(WeaponBase w) =>
        w != null && (w is Missile || w is Torpedo || w is Bomb) && w._ap != null && w._ap._subType != Ammunition.Type.Sonobuoy
        && w.isLaunched() && !w.IsDestroyed && !w.Disabled && w.gameObject.activeInHierarchy && w.AcceptsOrdersFromPlayer;

    private static void Finish()
    {
        bool dragged = _dragging, targets = _targeting;
        _finish = _pressed = _dragging = _targeting = false;
        HideBox();
        if (targets) { Engage(dragged); return; }
        var tf = Globals._playerTaskforce;
        if (tf == null) return;
        // South-west corner as origin, so a box over the date line is measured the short way round.
        var c = SonobuoyGeometry.ToLocal(_b._latitude, _b._longitude, _a._latitude, _a._longitude);
        bool In(ObjectBase u)
        {
            var p = SonobuoyGeometry.ToLocal(u._geoPosition._latitude, u._geoPosition._longitude, _a._latitude, _a._longitude);
            return p.X >= Math.Min(0, c.X) && p.X <= Math.Max(0, c.X) && p.Y >= Math.Min(0, c.Y) && p.Y <= Math.Max(0, c.Y);
        }
        var found = tf._taskforceVessels.Concat(tf._taskforceSubmarines).Concat(tf._taskforceAircraft).Concat(tf._taskforceHelicopters)
            .Concat(tf._taskforceLandUnits).Distinct().Where(u => Usable(u) && In(u)).ToList();
        // Ships and aircraft first: missiles only when the box holds none, so one order never goes to both.
        bool weapons = found.Count == 0;
        if (weapons) found = tf._taskforceWeapons.Distinct().Where(u => Usable(u) && In(u)).ToList();
        Clear();
        if (found.Count == 0) { Globals._mainGameViewModel?.RaiseAlert("No units or missiles of ours in the box."); return; }
        _first = found.FirstOrDefault(u => u.IsFormationLeader) ?? found[0];
        _selectedAt = Time.unscaledTime;
        Singleton<RenderPosition>.Instance?.switchToObject(_first, performSmoothMove: true, keepCamRotation: true, checkAirLeader: false);
        if (found.Count == 1) { _first = null; return; }
        Group.Add(_first);
        Group.AddRange(found.Where(u => u != _first));
        if (weapons)
        {
            int n = Group.Count(u => ((WeaponBase)u).CanRetarget());
            Globals._mainGameViewModel?.RaiseAlert($"{Group.Count} missiles selected, {n} can be redirected. Right-click an enemy or the map to redirect, one of them for more orders.");
        }
        else Globals._mainGameViewModel?.RaiseAlert($"{Group.Count} units selected. Right-click the map to move, an enemy to attack, one of them for more orders.");
        Run();
    }

    // ----- Shift-click on the map -----------------------------------------------------------------------------

    /// <summary>Our unit nearest to where the mouse was pressed, if one is there.</summary>
    private static ObjectBase UnitThere()
    {
        var tf = Globals._playerTaskforce;
        if (tf == null || _map == null) return null;
        var edge = _map.ViewToGeoPositionClamped(new Point(_at.X, _at.Y + MarkPixels), out _);
        double reach = _a.GetDistance(edge);
        return tf._taskforceVessels.Concat(tf._taskforceSubmarines).Concat(tf._taskforceAircraft).Concat(tf._taskforceHelicopters).Concat(tf._taskforceLandUnits)
            .Distinct().Where(Usable).Select(u => (Unit: u, Far: (double)_a.GetDistance(u._geoPosition))).Where(x => x.Far <= reach).OrderBy(x => x.Far).Select(x => x.Unit).FirstOrDefault();
    }

    /// <summary>Shift-click on one of our units adds it to the group or takes it out. The unit selected before starts the group. False when none of ours is there.</summary>
    private static bool ShiftClick()
    {
        var unit = UnitThere();
        if (unit == null) return false;
        if (Group.Any(u => u is WeaponBase)) Clear();
        var before = _before;
        bool starts = Group.Count == 0 && before == unit; // the unit selected already begins a group, it is not taken out of one
        if (Group.Count == 0 && before != null && !(before is WeaponBase) && Usable(before)) { Group.Add(before); _first = before; }
        if (!starts && !Group.Remove(unit)) Group.Add(unit);
        if (Group.Count == 0) { Clear(); return true; }
        if (_first == null || !Group.Contains(_first)) _first = Group[0];
        if (Singleton<RenderPosition>.Instance?.getSelectedObject() != _first)
            Singleton<RenderPosition>.Instance?.switchToObject(_first, performSmoothMove: true, keepCamRotation: true, checkAirLeader: false);
        _selectedAt = Time.unscaledTime;
        Globals._mainGameViewModel?.RaiseAlert(Group.Count == 1 ? "1 unit selected. Shift-click more units to add them."
            : $"{Group.Count} units selected. Shift-click adds or removes; right-click the map to move, an enemy to attack, one of them for more orders.");
        Run();
        return true;
    }

    // ----- Shift-click in the Formation Manager -----------------------------------------------------------------

    private static readonly Dictionary<TreeViewItem, object> Lit = new Dictionary<TreeViewItem, object>();

    private static List<ObjectBase> UnitsOf(object row)
    {
        var units = row is UnitFormation f ? f.Stations.Select(s => s?.UnitObject) : row is Station st ? new[] { st.UnitObject } : new[] { row as ObjectBase };
        return units.Where(u => u != null && !(u is WeaponBase) && Usable(u)).Distinct().ToList();
    }

    /// <summary>
    /// Adds a row's units (a whole formation, or one unit) to the selected group, or takes them out again. Without a group
    /// yet, the row already picked in the list starts it, as Shift-click does in any list.
    /// </summary>
    private static void AddRow(TreeView tree, object row)
    {
        var units = UnitsOf(row);
        if (units.Count == 0) { Globals._mainGameViewModel?.RaiseAlert("Nothing there can join a group: only units that can move."); return; }
        if (Group.Any(u => u is WeaponBase)) Clear();
        if (Group.Count == 0 && tree.SelectedItem != null && tree.SelectedItem != row) Group.AddRange(UnitsOf(tree.SelectedItem));
        if (units.All(Group.Contains)) Group.RemoveAll(units.Contains);
        else Group.AddRange(units.Where(u => !Group.Contains(u)));
        if (Group.Count == 0) { Clear(); return; }
        if (_first == null || !Group.Contains(_first))
        {
            _first = Group.FirstOrDefault(u => u.IsFormationLeader) ?? Group[0];
            Singleton<RenderPosition>.Instance?.switchToObject(_first, performSmoothMove: true, keepCamRotation: true, checkAirLeader: false);
        }
        _selectedAt = Time.unscaledTime;
        Globals._mainGameViewModel?.RaiseAlert(Group.Count == 1 ? "1 unit selected. Shift-click more rows to add them."
            : $"{Group.Count} units selected. Shift-click adds or removes; right-click one of them on the map for orders.");
        Light(tree);
        Run();
    }

    /// <summary>Tints the rows whose units are all in the group.</summary>
    private static void Light(ItemsControl tree)
    {
        Unlight();
        if (tree == null || Group.Count < 2) return;
        foreach (var row in tree.Items)
        {
            if (!(tree.ItemContainerGenerator.ContainerFromItem(row) is TreeViewItem item)) continue;
            var units = UnitsOf(row);
            if (units.Count == 0 || !units.All(Group.Contains)) continue;
            Lit[item] = null;
            item.Background = new SolidColorBrush(Noesis.Color.FromArgb(110, 70, 140, 80));
        }
    }

    private static void Unlight()
    {
        foreach (var item in Lit.Keys) try { item.ClearValue(Control.BackgroundProperty); } catch (Exception) { }
        Lit.Clear();
    }

    [HarmonyPatch(typeof(FormationManagerSelectionBehavior), "OnPreviewMouseLeftButtonDown")]
    internal static class ManagerRowPatch
    {
        static bool Prefix(object sender, MouseButtonEventArgs e)
        {
            if (!Settings.DragSelect.Value || !Shift || Ctrl || Alt || e == null || !(sender is TreeView tree)) return true;
            try
            {
                TreeViewItem item = null;
                for (var at = e.Source as DependencyObject; at != null && item == null; at = VisualTreeHelper.GetParent(at))
                {
                    if (at is Button || at is ToggleButton || at is ComboBox) return true;
                    item = at as TreeViewItem;
                }
                if (item?.DataContext == null) return true;
                AddRow(tree, item.DataContext);
                e.Handled = true; // the list's own selection stays as it is
                return false;
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Drag select, Formation Manager: " + ex); return true; }
        }
    }

    private static void Clear()
    {
        Unlight();
        foreach (var m in Marks.Values) SonobuoyPatternTool.Detach(m);
        Marks.Clear();
        Group.Clear();
        _first = null;
        _cancellable = false;
        Disarm();
    }

    private static void Disarm() => _armed = _targeting = false;

    /// <summary>A ring round a selected unit. Drawn without a pick target, so clicks go to the unit under it.</summary>
    private sealed class Mark : RingDrawing
    {
        private readonly List<GeoPosition> _points = new List<GeoPosition>();
        private float _width;
        // The game's own line style for map drawings (an internal class).
        private static readonly Type Style = AccessTools.TypeByName("SeapowerUI.ViewModels.DrawingStroke");
        private static readonly Func<float> Thickness = AccessTools.MethodDelegate<Func<float>>(AccessTools.Method(Style, "LineThickness"));
        private static readonly Func<MapPalette, DrawingColorPreset, float, bool, MapStroke> Line =
            AccessTools.MethodDelegate<Func<MapPalette, DrawingColorPreset, float, bool, MapStroke>>(AccessTools.Method(Style, "For"));

        public void Place(GeoPosition at, float radius)
        {
            at.GridCircle(radius, _points);
            MarkDirty();
        }

        public override void AttachGeometry(MapDrawingLayer layer) { _width = Thickness(); MarkDirty(); }
        public override void DetachGeometry() { }

        protected override void Render(MapRenderContext ctx)
        {
            if (_points.Count > 2)
                ctx.Polygon(128).Stroke(Line(ctx.Palette, DrawingColorPreset.Green, _width, false)).Vertices(_points);
        }
    }

    private static void DrawMarks()
    {
        if (_map == null) return;
        var a = _map.ViewToGeoPositionClamped(new Point(_map.ActualWidth / 2, _map.ActualHeight / 2), out _);
        var b = _map.ViewToGeoPositionClamped(new Point(_map.ActualWidth / 2, _map.ActualHeight / 2 + MarkPixels), out _);
        float radius = (float)a.GetDistance(b);
        if (!(radius > 0f)) return;
        foreach (var u in Marks.Keys.Where(k => !Group.Contains(k)).ToList()) { SonobuoyPatternTool.Detach(Marks[u]); Marks.Remove(u); }
        foreach (var u in Group)
        {
            bool isNew = !Marks.TryGetValue(u, out var m);
            if (isNew) Marks[u] = m = new Mark();
            m.Place(new GeoPosition(u._geoPosition._latitude, u._geoPosition._longitude), radius);
            if (isNew) SonobuoyPatternTool.Attach(m);
        }
    }

    internal sealed class Runner : MonoBehaviour
    {
        private void Update()
        {
            try
            {
                if (Globals._mainGameViewModel == null || Globals._playerTaskforce == null)
                {
                    // The battle is over: its map and drawings are gone with it.
                    _pressed = _dragging = _finish = _armed = _targeting = false; _box = null; _map = null; Marks.Clear(); Group.Clear(); Lit.Clear(); _first = null;
                    enabled = false;
                    return;
                }
                if (_pressed && !Input.GetMouseButton(0)) { if (_dragging) _finish = true; else _targeting = false; _pressed = false; } // released off the map
                if (_finish) { Finish(); return; }
                if (Group.Count == 0) { if (!_pressed) enabled = false; return; }
                Group.RemoveAll(u => !Usable(u));
                if (Group.Count == 0) { Clear(); return; }
                if (!Group.Contains(_first))
                {
                    _first = Group[0];
                    _selectedAt = Time.unscaledTime;
                    Singleton<RenderPosition>.Instance?.switchToObject(_first, performSmoothMove: true, keepCamRotation: true, checkAirLeader: false);
                }
                // Selecting anything else, or nothing, drops the group.
                if (Time.unscaledTime - _selectedAt > 1f && Singleton<RenderPosition>.Instance?.getSelectedObject() != _first) { Clear(); return; }
                DrawMarks();
            }
            catch (Exception e) { Fail(e); Group.Clear(); Marks.Clear(); _first = null; enabled = false; }
        }
    }

    private static void Run()
    {
        if (_runner == null)
        {
            var go = new GameObject("Pacific2027 drag select");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<Runner>();
        }
        _runner.enabled = true;
    }

    // ----- right-click orders ----------------------------------------------------------------------------------

    [HarmonyPatch]
    internal static class OrderPatch
    {
        private static readonly MethodInfo Method = AccessTools.Method(AccessTools.TypeByName("SeapowerUI.ViewModels.UnitSelectedState"), "HandleUnit");
        static bool Prepare() => Method != null;
        static MethodBase TargetMethod() => Method;

        [HarmonyPriority(Priority.High)]
        static bool Prefix(object __instance, ObjectBase obj, GeoPosition position, object hit, ref bool __result)
        {
            if (_ordering || Group.Count < 2 || obj != _first || hit == null) return true;
            try
            {
                Group.RemoveAll(u => !Usable(u));
                if (hit is MapUnitViewModel mvm)
                {
                    var target = mvm.Unit?.BaseObject;
                    if (Ctrl || target == null || Group.Contains(target) || mvm.Unit.CurrentRelationship() != RelationsState.Hostile) return true;
                    Attack(target);
                    __result = true;
                    return false;
                }
                if (hit.GetType().Name != "MapViewModel" && !(hit is MapViewModel) || Alt) return true;
                __result = Move(__instance, position, hit);
                return false;
            }
            catch (Exception e) { Plugin.Log.LogError("Drag select, orders: " + e); return true; }
        }

        private static bool Move(object state, GeoPosition position, object hit)
        {
            // Whoever follows a formation moves with its leader, if the leader is in the group too or orders go to the whole formation.
            var movers = Group.Select(u =>
            {
                var leader = u.FollowingFormation ? u.Formation?.LeaderStation?.UnitObject : null;
                return leader != null && (Group.Contains(leader) || Globals._passOrdersToFormationMembers) ? leader : u;
            }).Distinct().ToList();
            bool any = false;
            _ordering = true;
            _spoke = false;
            try
            {
                for (int i = 0; i < movers.Count; i++)
                {
                    var to = position;
                    if (i > 0)
                    {
                        int ring = (i - 1) / 6 + 1;
                        double angle = Math.PI / 3 * ((i - 1) % 6) + (ring % 2 == 0 ? Math.PI / 6 : 0);
                        double apart = movers[i] is LandUnit ? VehicleSpreadNm : SpreadNm;
                        SonobuoyGeometry.ToGeo(new Pt(apart * ring * Math.Sin(angle), apart * ring * Math.Cos(angle)), position._latitude, position._longitude, out double lat, out double lon);
                        to = new GeoPosition(lat, lon) { _height = position._height };
                    }
                    any |= (bool)Method.Invoke(state, new object[] { movers[i], to, hit });
                }
            }
            finally { _ordering = false; }
            return any;
        }
    }

    /// <summary>The game's right-click order for a selected missile, for all of them; each decides itself whether it can.</summary>
    [HarmonyPatch]
    internal static class WeaponOrderPatch
    {
        private static readonly Type State = AccessTools.TypeByName("SeapowerUI.ViewModels.UnitSelectedState");
        private static readonly MethodInfo Method = AccessTools.Method(State, "HandleWeapon");
        private static readonly MethodInfo OpenMenu = AccessTools.Method(State, "OpenContextMenu");
        static bool Prepare() => Method != null;
        static MethodBase TargetMethod() => Method;

        static bool Prefix(object __instance, WeaponBase weapon, GeoPosition position, object hit, ref bool __result)
        {
            if (Group.Count < 2 || weapon != _first || hit == null) return true;
            try
            {
                Group.RemoveAll(u => !Usable(u));
                var weapons = Group.OfType<WeaponBase>().ToList();
                int sent = 0;
                if (hit is MapUnitViewModel mvm)
                {
                    var target = mvm.Unit?.BaseObject;
                    if (target == null) return true;
                    __result = true;
                    if (Group.Contains(target)) { OpenMenu?.Invoke(__instance, new object[] { mvm, null }); return false; }
                    if (target.AcceptsOrdersFromPlayer || mvm.Unit.CurrentRelationship() == RelationsState.Friendly) return false; // never at our own
                    sent = weapons.Count(w => w.RetargetWeapon(target));
                }
                else if (hit is MapViewModel)
                {
                    __result = true;
                    foreach (var w in weapons.Where(w => w.CanRetarget())) { w.RetargetWeaponToGeoPosition(position); sent++; }
                }
                else return true;
                string msg = sent == 0 ? "None of the selected missiles can be redirected there."
                    : $"{sent} of {weapons.Count} missiles redirected.";
                Globals._mainGameViewModel?.RaiseAlert(msg);
                Plugin.Log.LogInfo("Drag select: " + msg);
                return false;
            }
            catch (Exception e) { Plugin.Log.LogError("Drag select, missiles: " + e); return true; }
        }
    }

    private static readonly PropertyInfo AmmoDictProp = AccessTools.Property(typeof(ObjectBase), "AmmunitionNameToAmmunitionDictionary");

    /// <summary>Whether the unit has anything left that the game would use on this target (aircraft guns only against aircraft).</summary>
    private static bool CanHit(ObjectBase u, ObjectBase target)
    {
        if (!(AmmoDictProp?.GetValue(u) is IEnumerable all)) return true;
        foreach (var o in all)
            if (o is KeyValuePair<string, Ammunition> kv && kv.Value?._ap != null && u.getAmmunitionAmountByName(kv.Key) > 0
                && !(u.IsAirUnit && kv.Value._ap._type == Ammunition.Type.Projectile && !target.isAirTarget())
                && u.DoesAmmoMatchTarget(kv.Value._ap, target, out _)) return true;
        return false;
    }

    private static void Attack(ObjectBase target)
    {
        int sent = 0, cannot = 0;
        foreach (var u in Group.ToList())
        {
            if (u._ai == null || !u.IsControllable || !CanHit(u, target)) { cannot++; continue; }
            if (u is Aircraft) u._ai.AircraftAttackByClick(target, true, Shift);
            else
            {
                if (u is Helicopter && !Shift && !u.HasGuidingAlignment()) u.CeaseFire(report: false, clearOrder: true, formationCheck: true, stopJamming: false);
                u._ai.AutoAttackByClick(target, Ammunition.Type.None, ignoreExecuting: true, attackAsFormation: false);
            }
            sent++;
        }
        string msg = sent == 0 ? "None of the selected units has a weapon for that target."
            : $"{sent} units ordered to attack{(cannot > 0 ? $"; {cannot} have no weapon for it" : "")}.";
        Globals._mainGameViewModel?.RaiseAlert(msg);
        if (sent > 0) Singleton<VoiceMessage>.Instance?.PlayVoiceMessage("RogerThat", _first);
        Plugin.Log.LogInfo($"Drag select: {msg} (target {target.getUIDAndName()})");
    }

    // ----- engage with: one weapon, several targets ------------------------------------------------------------

    private static bool Guided(Ammunition a) => a?._ap != null && a._ap._guidanceType != AmmunitionParameters.GuidanceType.None
        && (a._ap._type == Ammunition.Type.Missile || a._ap._type == Ammunition.Type.Bomb)
        && a._ap._subType != Ammunition.Type.Sonobuoy && a._ap._subType != Ammunition.Type.Fueltank && a._ap._subType != Ammunition.Type.Paratrooper;

    /// <summary>The group's guided missiles and bombs, with how many of each it has left.</summary>
    private static List<(string Id, string Name, int Count)> Weapons(IEnumerable<ObjectBase> units)
    {
        var all = new Dictionary<string, (string Name, int Count)>();
        foreach (var u in units)
            if (AmmoDictProp?.GetValue(u) is IEnumerable list)
                foreach (var o in list)
                    if (o is KeyValuePair<string, Ammunition> kv && Guided(kv.Value))
                    {
                        int n = u.getAmmunitionAmountByName(kv.Key);
                        if (n > 0) all[kv.Key] = (kv.Value._ap._displayedName, n + (all.TryGetValue(kv.Key, out var had) ? had.Count : 0));
                    }
        return all.Select(kv => (kv.Key, kv.Value.Name, kv.Value.Count)).OrderBy(w => w.Name).ToList();
    }

    private static void Arm(string id, string name, int perTarget)
    {
        _armed = true;
        _weapon = id; _weaponName = name; _perTarget = perTarget;
        Globals._mainGameViewModel?.RaiseAlert($"{name}: drag a box over the targets, or click one. Esc or right-click cancels.");
    }

    /// <summary>Makes these units the selected group, unless they are it already.</summary>
    private static void Pick(List<ObjectBase> units)
    {
        units = units.Where(Usable).ToList();
        if (units.Count == 0 || units.Count == Group.Count && units.All(Group.Contains)) return;
        Clear();
        Group.AddRange(units);
        _first = Group.FirstOrDefault(u => u.IsFormationLeader) ?? Group[0];
        _selectedAt = Time.unscaledTime;
        Singleton<RenderPosition>.Instance?.switchToObject(_first, performSmoothMove: true, keepCamRotation: true, checkAirLeader: false);
        Run();
    }

    private static ContextMenuItem EngageMenu(List<ObjectBase> units, string label = "Engage with")
    {
        void Arm(string id, string name, int perTarget) { Pick(units); DragSelect.Arm(id, name, perTarget); }
        var sub = new TrulyObservableCollection<ContextMenuItem>();
        foreach (var w in Weapons(units))
        {
            var (id, name, count) = w;
            var amounts = new TrulyObservableCollection<ContextMenuItem>();
            foreach (int n in new[] { 1, 2, 4, 8 })
                if (n <= count) { int each = n; amounts.Add(SonobuoyPatternTool.MenuItem($"{n} per target", () => Arm(id, name, each))); }
            amounts.Add(SonobuoyPatternTool.MenuItem($"All {count}, split evenly", () => Arm(id, name, 0)));
            sub.Add(SonobuoyPatternTool.MenuItem($"{name} ({count})", null, amounts));
        }
        sub.Add(SonobuoyPatternTool.MenuItem("All weapons in range (split between targets)", () => Arm(null, "All weapons in range", 0), tip: "At ships and targets on land: every missile and guided bomb in range, shared out over the targets. Air-defence missiles are kept. At aircraft and submarines: one attack each with the best weapon."));
        return SonobuoyPatternTool.MenuItem(label, null, sub);
    }

    /// <summary>The hostile contacts in the box as the map shows them, or the one clicked on.</summary>
    private static List<ObjectBase> Targets(bool box)
    {
        var hostile = Globals._playerTaskforce.PlottingTable.Vehicles
            .Where(v => v?.BaseObject != null && !v.BaseObject.IsDestroyed && !(v.BaseObject is WeaponBase) && v.CurrentRelationship() == RelationsState.Hostile)
            .Select(v => (Unit: v.BaseObject, At: SonobuoyGeometry.ToLocal(v.Position.Value._latitude, v.Position.Value._longitude, _a._latitude, _a._longitude))).ToList();
        if (box)
        {
            var c = SonobuoyGeometry.ToLocal(_b._latitude, _b._longitude, _a._latitude, _a._longitude);
            return hostile.Where(h => h.At.X >= Math.Min(0, c.X) && h.At.X <= Math.Max(0, c.X) && h.At.Y >= Math.Min(0, c.Y) && h.At.Y <= Math.Max(0, c.Y))
                .Select(h => h.Unit).Distinct().ToList();
        }
        var edge = _map.ViewToGeoPositionClamped(new Point(_at.X, _at.Y + MarkPixels), out _);
        var e = SonobuoyGeometry.ToLocal(edge._latitude, edge._longitude, _a._latitude, _a._longitude);
        double reach = e.X * e.X + e.Y * e.Y;
        return hostile.Where(h => h.At.X * h.At.X + h.At.Y * h.At.Y <= reach).OrderBy(h => h.At.X * h.At.X + h.At.Y * h.At.Y)
            .Select(h => h.Unit).Take(1).ToList();
    }

    private static void Engage(bool box)
    {
        Group.RemoveAll(u => !Usable(u));
        if (!_armed || Group.Count == 0) { Disarm(); return; }
        var targets = Targets(box);
        if (targets.Count == 0) { Globals._mainGameViewModel?.RaiseAlert("No hostile contacts there. Drag again, or press Esc to cancel."); return; } // still armed
        Disarm();
        if (_weapon == null) { EngageAll(targets); return; }

        var shooters = Group.Where(u => u._ai != null && u.IsControllable && u.getAmmunitionByName(_weapon)?._ap != null && u.getAmmunitionAmountByName(_weapon) > 0).ToList();
        var ammo = shooters.Select(u => u.getAmmunitionByName(_weapon)).ToList();
        // A new order replaces the last one, as the game's own does; Shift adds to it. Rounds already promised are not counted twice.
        foreach (var u in shooters) if (!Shift) StopFor(u);
        int[] rounds = shooters.Select(u => Math.Max(0, u.getAmmunitionAmountByName(_weapon)
            - u._currentEngageTasks.Where(t => t._ammoId == _weapon).Sum(t => Math.Max(0, t._shotsToFire)))).ToArray();
        double Far(int s, int t) => (targets[t].transform.position - shooters[s].transform.position).magnitude;
        var can = new bool[shooters.Count, targets.Count];
        bool matches = false;
        for (int s = 0; s < shooters.Count; s++)
            for (int t = 0; t < targets.Count; t++)
            {
                if (!shooters[s].DoesAmmoMatchTarget(ammo[s]._ap, targets[t], out _)) continue;
                matches = true;
                // Aircraft fly into range; ships and vehicles can only take what they reach from where they are.
                can[s, t] = shooters[s].IsAirUnit || shooters[s].IsWithinMaxRangeForAmmo(ammo[s], targets[t], (float)Far(s, t));
            }
        var plan = MissileSplit.Plan(rounds, targets.Count, _perTarget, (s, t) => can[s, t], Far);

        int fired = 0;
        var hit = new HashSet<int>();
        for (int s = 0; s < shooters.Count; s++)
            for (int t = 0; t < targets.Count; t++)
            {
                if (plan[s, t] == 0) continue;
                CeaseFireHolds.Release(shooters[s], targets[t]);
                shooters[s].InsertEngageTask(_weapon, targets[t], Vector3.zero, plan[s, t], shooters[s].GetEngagePriority(targets[t]));
                fired += plan[s, t];
                hit.Add(t);
            }
        string msg = fired > 0
            ? $"{fired} {_weaponName} at {hit.Count} target{(hit.Count == 1 ? "" : "s")}{(hit.Count < targets.Count ? $"; {targets.Count - hit.Count} not covered" : "")}."
            : matches ? $"{_weaponName}: none left, or out of range." : $"{_weaponName} can't be used on those targets.";
        Answer(msg, fired > 0);
        for (int s = 0; s < shooters.Count; s++)
            Plugin.Log.LogInfo($"Engage with: {shooters[s].getUIDAndName()} -> " + string.Join(", ", targets.Select((x, t) => (x, n: plan[s, t])).Where(p => p.n > 0).Select(p => $"{p.n} at {p.x.getUIDAndName()}")));
    }

    /// <summary>
    /// Ships and targets on land get every missile and guided bomb the group has in range, each kind shared out evenly. Air-defence missiles that could also
    /// hit a ship are kept. Aircraft and submarines, and whatever is left over, get one attack each as before.
    /// </summary>
    private static void EngageAll(List<ObjectBase> targets)
    {
        var units = Group.Where(u => u._ai != null && u.IsControllable).ToList();
        if (!Shift) foreach (var u in units) StopFor(u);
        var surface = targets.Where(t => !t.isAirTarget() && !(t is Submarine)).ToList();
        var hit = new HashSet<ObjectBase>(); var busy = new HashSet<ObjectBase>();
        int fired = 0;
        if (surface.Count > 0)
            foreach (var w in Weapons(units))
            {
                var with = units.Where(u => u.getAmmunitionByName(w.Id)?._ap is AmmunitionParameters ap && ap._targetType != Ammunition.Target.AAW && u.getAmmunitionAmountByName(w.Id) > 0).ToList();
                if (with.Count == 0) continue;
                var ammo = with.Select(u => u.getAmmunitionByName(w.Id)).ToList();
                int[] rounds = with.Select(u => Math.Max(0, u.getAmmunitionAmountByName(w.Id) - u._currentEngageTasks.Where(t => t._ammoId == w.Id).Sum(t => Math.Max(0, t._shotsToFire)))).ToArray();
                double Far(int s, int t) => (surface[t].transform.position - with[s].transform.position).magnitude;
                var plan = MissileSplit.Plan(rounds, surface.Count, 0, (s, t) => with[s].DoesAmmoMatchTarget(ammo[s]._ap, surface[t], out _)
                    && (with[s].IsAirUnit || with[s].IsWithinMaxRangeForAmmo(ammo[s], surface[t], (float)Far(s, t))), Far);
                for (int s = 0; s < with.Count; s++)
                    for (int t = 0; t < surface.Count; t++)
                    {
                        if (plan[s, t] == 0) continue;
                        CeaseFireHolds.Release(with[s], surface[t]);
                        with[s].InsertEngageTask(w.Id, surface[t], Vector3.zero, plan[s, t], with[s].GetEngagePriority(surface[t]));
                        fired += plan[s, t]; hit.Add(surface[t]); busy.Add(with[s]);
                    }
            }
        Plugin.Log.LogInfo($"Engage with all: {fired} missiles from {busy.Count} units at {hit.Count} of {targets.Count} targets.");
        var left = targets.Where(t => !hit.Contains(t)).ToList();
        // A ship that has just been told to fire everything has nothing left for a target out of its reach.
        var spare = left.Where(surface.Contains).ToList(); var other = left.Except(spare).ToList();
        if (other.Count > 0) hit.UnionWith(EngageBest(units, other));
        if (spare.Count > 0) hit.UnionWith(EngageBest(units.Where(u => !busy.Contains(u)).ToList(), spare));
        if (left.Count == 0) hit.UnionWith(EngageBest(units.Where(u => !busy.Contains(u)).ToList(), targets));
        Answer(hit.Count == 0 ? "None of the selected units has a weapon for those targets."
            : (fired > 0 ? $"{fired} missiles ordered; " : "") + $"{hit.Count} of {targets.Count} targets covered.", hit.Count > 0);
    }

    /// <summary>Each target goes to a unit able to hit it, evenly; the unit picks the weapon as it does for a right-click attack.</summary>
    private static HashSet<ObjectBase> EngageBest(List<ObjectBase> shooters, List<ObjectBase> targets)
    {
        var hit = new HashSet<ObjectBase>();
        if (shooters.Count == 0) return hit;
        // At least one shooter a target, and every shooter busy when there are more shooters than targets.
        int share = Math.Max(1, (targets.Count + shooters.Count - 1) / shooters.Count);
        var plan = MissileSplit.Plan(shooters.Select(_ => share).ToArray(), targets.Count, 0, (s, t) => CanHit(shooters[s], targets[t]),
            (s, t) => (targets[t].transform.position - shooters[s].transform.position).magnitude);
        for (int s = 0; s < shooters.Count; s++)
            for (int t = 0; t < targets.Count; t++)
            {
                if (plan[s, t] == 0) continue;
                CeaseFireHolds.Release(shooters[s], targets[t]);
                if (shooters[s] is Aircraft) shooters[s]._ai.AircraftAttackByClick(targets[t], true, append: true);
                else shooters[s]._ai.AutoAttackByClick(targets[t], Ammunition.Type.None, ignoreExecuting: true, attackAsFormation: false);
                hit.Add(targets[t]);
            }
        return hit;
    }

    /// <summary>
    /// Esc: puts down a weapon whose targets are not picked yet, or calls off the attack the group was just given (as the
    /// cease fire key does; what has been fired flies on). With neither, Esc opens the game's menu as always.
    /// </summary>
    [HarmonyPatch(typeof(InputHandler), "OnKeyAction_Cancel")]
    internal static class EscapePatch
    {
        private static readonly Func<bool> MenuOpen = Open();

        private static Func<bool> Open()
        {
            var p = AccessTools.Property(typeof(InputHandler), "menuOpen");
            var f = p == null ? AccessTools.Field(typeof(InputHandler), "menuOpen") : null;
            return () => (p?.GetValue(p.GetMethod.IsStatic ? null : (object)Singleton<InputHandler>.Instance) ?? f?.GetValue(f.IsStatic ? null : (object)Singleton<InputHandler>.Instance)) is true;
        }

        [HarmonyPriority(Priority.High)]
        static bool Prefix()
        {
            try
            {
                if (Globals._mainGameViewModel == null || MenuOpen()) return true;
                if (_armed || _targeting)
                {
                    HideBox();
                    _pressed = _dragging = _finish = false;
                    Disarm();
                    Globals._mainGameViewModel.RaiseAlert("Engage cancelled.");
                    return false;
                }
                if (!_cancellable) return true;
                _cancellable = false;
                var busy = Group.Where(u => !(u is WeaponBase) && Usable(u) && (u._currentEngageTasks.Any() || u._ai?._objectToDestroy != null)).ToList();
                if (busy.Count == 0) return true;
                Each("Engagement called off", busy, CeaseFireHolds.Order);
                Plugin.Log.LogInfo($"Engage with: called off with Esc, {busy.Count} units.");
                return false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("Engage with, Esc: " + e.Message); return true; }
        }
    }

    /// <summary>Drops the unit's present attack, unless it is guiding a missile already in the air.</summary>
    private static void StopFor(ObjectBase u)
    {
        if (u._alignmentTasks.Any(a => a._isGuidingWeapon)) return;
        u.CeaseFire(report: false, clearOrder: true, formationCheck: false, stopJamming: false, airFormationCheck: false);
    }

    private static void Answer(string msg, bool done)
    {
        _cancellable |= done;
        Globals._mainGameViewModel?.RaiseAlert(done ? msg + " Esc calls it off." : msg);
        if (done && _first != null) Singleton<VoiceMessage>.Instance?.PlayVoiceMessage("RogerThat", _first);
        Plugin.Log.LogInfo("Engage with: " + msg);
    }

    /// <summary>One unit answers by voice for the group, not each in turn.</summary>
    [HarmonyPatch(typeof(VoiceMessage), nameof(VoiceMessage.PlayVoiceSequence), typeof(string), typeof(ObjectBase), typeof(int), typeof(string))]
    internal static class OneVoicePatch
    {
        static bool Prefix()
        {
            if (!_ordering) return true;
            if (_spoke) return false;
            _spoke = true;
            return true;
        }
    }

    // ----- the menu --------------------------------------------------------------------------------------------

    private static void Each(string what, IEnumerable<ObjectBase> units, Action<ObjectBase> order)
    {
        int n = 0;
        foreach (var u in units.Where(Usable).ToList())
        {
            try { order(u); n++; }
            catch (Exception e) { Plugin.Log.LogWarning($"Drag select, {what}, {u.getUIDAndName()}: {e.Message}"); }
        }
        Globals._mainGameViewModel?.RaiseAlert($"{what}: {n} units.");
    }

    private static int Kind(ObjectBase u) => u is Aircraft ? 1 : u is Helicopter ? 2 : u is LandUnit ? 3 : 0;

    private static void Join()
    {
        int joined = 0, formations = 0;
        foreach (var kind in Group.Where(Usable).GroupBy(Kind).Select(g => g.ToList()).Where(g => g.Count > 1).ToList())
        {
            // An existing formation whose leader is selected takes the others in; otherwise a new one is made.
            var lead = kind.FirstOrDefault(u => u.IsFormationLeader) ?? kind[0];
            var others = kind.Where(u => u != lead && UnitFormation.CheckFormationJoin(lead, u) && !(lead.IsFormationLeader && u.Formation == lead.Formation)).ToList();
            if (others.Count == 0) continue;
            if (!lead.IsFormationLeader) lead.Formation = new UnitFormation(new UnitFormationParameters(lead is Aircraft) { _leaderObject = lead });
            foreach (var u in others) { lead.Formation.AddUnit(u); joined++; }
            formations++;
        }
        Globals._mainGameViewModel?.RaiseAlert(formations == 0
            ? "Nothing to join: ships and submarines, aircraft, helicopters and vehicles each need two or more units not yet together."
            : $"{joined} units joined {(formations == 1 ? "one formation" : formations + " formations (ships, aircraft and helicopters apart)")}.");
    }

    private static void ReturnToBase(IEnumerable<ObjectBase> units) => Each("Return to base",
        units.Where(u => u.IsAirUnit && (u.getHomeBase() != null || u.VirtualRecovery.Available)),
        u => u.setOrder(SeaPower.Order.Type.ReturnToBase, u.getHomeBase(), displayOrderText: true));

    /// <summary>The selected group of units (never of missiles) while it holds the unit selected in the game; empty otherwise.</summary>
    internal static List<ObjectBase> GroupWith(ObjectBase active) => active != null && GroupHas(active) ? Group.ToList() : new List<ObjectBase>();

    private static bool GroupHas(ObjectBase active) =>
        Settings.DragSelect.Value && Group.Count > 1 && !(_first is WeaponBase) && Group.Contains(active);

    /// <summary>The return to base key: the game sends the active aircraft, this the rest of the group.</summary>
    internal static void GroupReturnToBase(ObjectBase active)
    {
        if (GroupHas(active) && Group.Any(u => u != active && u != null && u.IsAirUnit)) ReturnToBase(Group.Where(u => u != active));
    }

    /// <summary>The cease fire key, likewise.</summary>
    internal static void GroupCeaseFire(ObjectBase active)
    {
        if (GroupHas(active)) Each("Cease fire", Group.Where(u => u != active), CeaseFireHolds.Order);
    }

    private static void AddMenu(ObjectBase unit, TrulyObservableCollection<ContextMenuItem> items)
    {
        if (items == null || unit == null || Group.Count < 2 || !Group.Contains(unit)) return;
        ContextMenuItem Item(string label, Action act, string tip = null) => SonobuoyPatternTool.MenuItem(label, act, tip: tip);
        if (_first is WeaponBase)
        {
            items.Insert(0, SonobuoyPatternTool.MenuItem($"Selected missiles ({Group.Count})", null, new TrulyObservableCollection<ContextMenuItem>
            {
                Item("Self-destruct", () => Each("Self-destruct", Group.Where(u => u is WeaponBase w && w.CanBeRemotelyDestructed), u => ((WeaponBase)u).CommandSelfDestruct())),
                Item("Clear selection", Clear),
            }));
            return;
        }
        var sub = new TrulyObservableCollection<ContextMenuItem>
        {
            EngageMenu(Group.ToList()),
            Item("Join into one formation", Join, "Ships and submarines, aircraft, helicopters and vehicles each make a formation of their own."),
            Item("Radars on", () => Each("Radars on", Group, u => { u.setEMCON(false); u.EnableAllRadars(); })),
            Item("Radars off (EMCON)", () => Each("Radars off", Group, u => u.setEMCON(true))),
            Item("Cease fire" + MenuHotkeys.Suffix(KeyAction.CeaseFire), () => Each("Cease fire", Group, CeaseFireHolds.Order)),
        };
        bool Follows(ObjectBase u) => u.Formation?.LeaderStation?.UnitObject != null && !u.IsFormationLeader;
        if (Group.Any(Follows))
            sub.Add(Item("Return to formation", () => Each("Return to formation", Group.Where(Follows), u => u.Formation.ReturnToFormation(u))));
        if (Group.Any(u => u.IsAirUnit))
            sub.Add(Item("Return to base, aircraft" + MenuHotkeys.Suffix(KeyAction.AircraftReturnToBase), () => ReturnToBase(Group)));
        int layers = SonobuoyPatternTool.Layers(Group);
        if (layers > 0) sub.Add(Item($"Lay sonobuoy pattern, {layers} aircraft (Ctrl+Alt+drag)", SonobuoyPatternTool.Arm, "Then drag a box on the map and pick a pattern. Ctrl+Alt+drag does the same without this menu."));
        sub.Add(Item("Clear selection", Clear));
        items.Insert(0, SonobuoyPatternTool.MenuItem($"Selected group ({Group.Count} units)", null, sub, "Orders for every unit in the group. Shift+drag selects a group, Shift+click adds or removes a unit."));
    }

    [HarmonyPatch(typeof(ObjectBaseViewModel), nameof(ObjectBaseViewModel.GetContextMenuItems))]
    internal static class OwnMenuPatch
    {
        private static readonly AccessTools.FieldRef<ObjectBaseViewModel, ObjectBase> Unit = AccessTools.FieldRefAccess<ObjectBaseViewModel, ObjectBase>("_objectBase");

        static void Postfix(ObjectBaseViewModel __instance, TrulyObservableCollection<ContextMenuItem> __result)
        {
            try { AddMenu(Unit(__instance), __result); }
            catch (Exception e) { Plugin.Log.LogWarning("Drag select menu: " + e.Message); }
        }
    }

    /// <summary>A formation's own menu (the Formation Manager's rows): the whole formation, or the selected group it is part of.</summary>
    [HarmonyPatch(typeof(UnitFormation), nameof(UnitFormation.GetContextMenuItems))]
    internal static class FormationMenuPatch
    {
        static void Postfix(UnitFormation __instance, TrulyObservableCollection<ContextMenuItem> __result)
        {
            try
            {
                if (!Settings.DragSelect.Value || __result == null) return;
                var units = UnitsOf(__instance).Where(u => u._ai != null && u.IsControllable).ToList();
                if (units.Count == 0) return;
                bool all = Group.Count > units.Count && units.All(Group.Contains);
                __result.Insert(0, all ? EngageMenu(Group.ToList(), $"Engage with ({Group.Count} selected units)") : EngageMenu(units));
            }
            catch (Exception e) { Plugin.Log.LogWarning("Drag select, formation menu: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(MapUnitViewModel), nameof(MapUnitViewModel.GetContextMenuItems))]
    internal static class MapMenuPatch
    {
        static void Postfix(MapUnitViewModel __instance, TrulyObservableCollection<ContextMenuItem> __result)
        {
            try { AddMenu(__instance.Unit?.BaseObject, __result); }
            catch (Exception e) { Plugin.Log.LogWarning("Drag select menu: " + e.Message); }
        }
    }
}
