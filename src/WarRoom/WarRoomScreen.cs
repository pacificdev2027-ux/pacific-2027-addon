using System;
using System.Collections.Generic;
using System.Linq;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using SeaPower;
using UnityEngine;
using UnityEngine.UI;

namespace Pacific2027.WarRoom;

/// <summary>
/// The second monitor while the campaign map is open: a front page with news, intelligence and war will, and tables of our fleets, aircraft and bases to click, and a comparison of ship classes. Uses the monitor the player gave the game in its own options and
/// none otherwise; in battle and in the menus it is hidden, so the game's own second-screen map is untouched.
/// </summary>
internal sealed partial class WarRoomScreen : MonoBehaviour
{
    private Canvas _canvas; private RectTransform _page; private Text _clock; private Font _sans;
    private string _key; private float _next, _nextPage; private bool _failed; private int _display;

    internal static void Start()
    {
        var o = new GameObject("Pacific 2027 war room"); DontDestroyOnLoad(o); o.hideFlags = HideFlags.HideAndDontSave;
        o.AddComponent<WarRoomScreen>();
    }

    private static Color Rgb(int c) => new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255);

    private static int Monitor()
    {
        if (!Singleton<OptionsManager>.InstanceExists()) return 0;
        var o = Singleton<OptionsManager>.Instance;
        int i = CameraManager.IsDisplayAvailable(o.WorldViewMonitor) ? o.WorldViewMonitor : o.SecondMonitorEnabled ? o.SecondMonitorIndex : 0;
        return CameraManager.IsDisplayAvailable(i) ? i : 0;
    }

    private void Update()
    {
        if (_failed) return;
        Mouse();
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.5f;
        try
        {
            var state = Settings.WarRoom.Value && CampaignSession.Active ? CampaignSession.Sim?.State : null;
            int display = state?.Definition == null ? 0 : Monitor();
            if (display == 0) { if (_canvas != null && _canvas.enabled) { _canvas.enabled = false; _key = null; } return; }
            if (_canvas == null) Build();
            if (!_canvas.enabled || _display != display)
            {
                _display = display;
                if (!Display.displays[display].active) Display.displays[display].Activate();
                SecondaryDisplayBlanker.Register(display);
                _canvas.targetDisplay = display; _canvas.enabled = true; _key = null; _nextPage = 0;
                Plugin.Log.LogInfo($"War room shown on monitor {display + 1}.");
            }
            _clock.text = $"{state.Now:HH:mm}Z";
            if (_wanted != null && !ShipPage) _wanted = null; else if (_wanted != null && (DynamicCampaignMod.UI.Kit.UnitReference.Available(_wanted) || ShipList.CardsReady)) { string unit = _wanted; _wanted = null; Look(unit); Again(); }
            if (Time.unscaledTime < _nextPage) return; // at high speed the page is not written anew more than every few seconds
            string key = _tab == Tabs.Front ? WarRoomPage.Key(state) : $"{_tab}|{CampaignSession.UI?._scene != null}|{state.PlayerSideId}|{state.War?.Battles}|{state.War?.Strikes}|{(_tab == Tabs.Fleets ? FleetList.Key(state) : _tab == Tabs.Air ? AirList.Key(state) : ShipPage ? ShipList.Key(state) * 2 + (ShipList.CardsReady ? 1 : 0) : BaseList.Key(state))}|{state.Definition.id}";
            if (key == _key) return;
            _key = key; _nextPage = Time.unscaledTime + 5;
            Clear(state.Now.ToString("dddd d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), WarRoomPage.Figures(state));
            var sim = CampaignSession.Sim;
            if (_tab == Tabs.Front) Draw(WarRoomPage.Read(state)); else if (ShipPage && !ShipList.CardsReady) Put("The game is still reading its unit cards. That takes about three minutes after it has started; this page then opens by itself.", Edge, 132, 1100, 18, Soft); // without the cards it is all worked out anew, which holds the game up for many seconds
            else if (ShipPage) { var ours = ShipList.Read(sim, state, false); var theirs = ShipList.Read(sim, state, true); ShipList.Grade(state, ours, theirs); Ships(ours, theirs, _tab == Tabs.Enemy); } else Table(CampaignSession.UI?._scene != null, _tab == Tabs.Fleets ? FleetList.Read(sim, state) : _tab == Tabs.Air ? AirList.Read(sim, state) : BaseList.Read(sim, state));
        }
        catch (Exception ex)
        {
            _failed = true; if (_canvas != null) _canvas.enabled = false;
            Plugin.Log.LogError("War room is off: " + ex);
        }
    }

    private void Build()
    {
        _sans = Font.CreateDynamicFontFromOSFont(new[] { "Roboto", "Segoe UI", "Arial" }, 24);
        var o = new GameObject("Canvas"); o.transform.SetParent(transform, false);
        _canvas = o.AddComponent<Canvas>(); _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 100; _canvas.enabled = false;
        var s = o.AddComponent<CanvasScaler>(); s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; s.referenceResolution = new Vector2(W, H); s.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        var back = new GameObject("Back").AddComponent<Image>(); back.color = Back; back.raycastTarget = false; back.rectTransform.SetParent(o.transform, false);
        back.rectTransform.anchorMin = Vector2.zero; back.rectTransform.anchorMax = Vector2.one; back.rectTransform.offsetMin = back.rectTransform.offsetMax = Vector2.zero;
        var frame = Sheet("Frame", o.transform); _page = Sheet("Page", frame);
        _clock = Mid("", W - Edge - 150, 0, 150, BarHigh, 30, Ink, true, 1, frame);
    }

    /// <summary>A 1920 x 1080 sheet in the middle of the screen, whatever its shape.</summary>
    private static RectTransform Sheet(string name, Transform parent)
    {
        var r = new GameObject(name).AddComponent<RectTransform>(); r.SetParent(parent, false);
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 0.5f); r.sizeDelta = new Vector2(W, H); return r;
    }

    /// <summary>Clicks on the second monitor: the game's own screens only listen to the first one, so they are read here.</summary>
    private void Mouse()
    {
        if (_canvas == null || !_canvas.enabled) return;
        var m = Display.RelativeMouseAt(Input.mousePosition); Spot over = null;
        if (m != Vector3.zero && (int)m.z == _display) over = _spots.LastOrDefault(s => s.At != null && RectTransformUtility.RectangleContainsScreenPoint(s.At, m, null));
        if (over != _over)
        {
            Light(_over, false); Light(over, true);
            _over = over;
        }
        if (_tab != Tabs.Front && m != Vector3.zero && (int)m.z == _display && Input.mouseScrollDelta.y != 0)
        {
            int way = (int)Mathf.Sign(Input.mouseScrollDelta.y);
            if (ShipPage && _redArea != null && RectTransformUtility.RectangleContainsScreenPoint(_redArea, m, null)) Turn(ref _redFrom, way * 3, _redRows - RedRows);
            else if (ShipPage) Turn(ref _from, way * 3, _rows - ShipRows);
            else Turn(ref _from, way * Deep, (_rows - Slots + Deep - 1) / Deep * Deep); // a column at a time
        }
        if (over == null || !Input.GetMouseButtonDown(0)) return;
        try { over.Do(); } catch (Exception ex) { Plugin.Log.LogWarning("War room, click: " + ex); }
    }

    private void Turn(ref int from, int up, int last)
    {
        int to = Mathf.Clamp(from - up, 0, Math.Max(0, last)); if (to == from) return;
        from = to; Again();
    }

    private bool ShipPage => _tab == Tabs.Ships || _tab == Tabs.Enemy;
    private void Again() { _key = null; _next = _nextPage = 0; }

    private string _wanted; // a class whose card was asked for before the game had read it

    /// <summary>Opens the game's own card of a class on the first monitor. The game reads its cards for some minutes after it has started: a card asked for before that opens as soon as it is there.</summary>
    private void Look(string unit)
    {
        if (DynamicCampaignMod.UI.Kit.UnitReference.Available(unit)) { bool waited = _wanted != null; _wanted = null; DynamicCampaignMod.UI.Kit.UnitReference.Open(unit); if (waited) Again(); return; }
        if (!ShipList.CardsReady) { _wanted = unit; Again(); } else Plugin.Log.LogInfo("War room: the game has no card for " + unit + ".");
    }

    /// <summary>Does on the first monitor what a click there would: selects it and centres the map on it, or opens it.</summary>
    private static void GoTo(TableRow r, bool open)
    {
        var ui = CampaignSession.UI; var state = CampaignSession.Sim?.State;
        if (ui == null || state == null || ui._scene != null) return; // a battle is being set up
        if (r.Kind == RowKind.Flight)
        {
            var f = state.Flights.FirstOrDefault(x => x.Id == r.Id); if (f == null) return; // landed or lost since
            ui.ShowFlight(f); if (open) ui.ShowFlightDetails(f); return;
        }
        if (r.Kind == RowKind.Group || r.Kind == RowKind.Wing)
        {
            var t = state.TaskForces.FirstOrDefault(g => g.Id == r.Id); if (t == null) return;
            if (t.AtSea) ui.ShowTaskForce(t);
            if (open && r.Kind == RowKind.Wing) { ui.ShowDeckOps(t); return; }
            if (t.AtSea) { if (open) ui.ShowDetails(t); return; }
            var port = state.Base(t.PortId); if (port == null) return;
            if (open) ui.OpenBase(port); else ui.ShowBase(port); return;
        }
        var at = state.Base(r.Kind == RowKind.Squadron ? state.Squadron(r.Id)?.BaseId ?? r.BaseId : r.BaseId); if (at == null) return;
        if (!open) ui.ShowBase(at); else if (r.Kind == RowKind.Squadron) ui.ShowAirOps(at); else ui.OpenBase(at);
    }
}

/// <summary>A line through evenly spaced values from 0 (bottom) to 1 (top).</summary>
internal sealed class GraphLine : MaskableGraphic
{
    private float[] _v = new float[0];
    internal void Set(float[] values)
    {
        // A long war has thousands of hours: no more points than can be told apart.
        int step = Math.Max(1, values.Length / 500); _v = values.Where((_, i) => i % step == 0 || i == values.Length - 1).ToArray(); SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper h)
    {
        h.Clear(); if (_v.Length == 0) return;
        var r = rectTransform.rect; int n = Math.Max(2, _v.Length);
        Vector2 At(int i) => new Vector2(r.xMin + r.width * i / (n - 1), r.yMin + r.height * Mathf.Clamp01(_v[Math.Min(i, _v.Length - 1)]));
        for (int i = 0; i + 1 < n; i++)
        {
            Vector2 a = At(i), b = At(i + 1), d = (b - a).normalized, s = new Vector2(-d.y, d.x) * 1.75f; int k = h.currentVertCount;
            h.AddVert(a - s, color, Vector2.zero); h.AddVert(a + s, color, Vector2.zero); h.AddVert(b + s, color, Vector2.zero); h.AddVert(b - s, color, Vector2.zero);
            h.AddTriangle(k, k + 1, k + 2); h.AddTriangle(k + 2, k + 3, k);
        }
    }
}
