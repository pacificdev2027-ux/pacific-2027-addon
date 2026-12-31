using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// "ASW Screen" in one of our ships' right-click menu: the ships' helicopters lay a grid of passive sonobuoys ahead of
/// the group, buoys 5 nm apart, the first row at least 10 nm ahead of the front ship when the helicopter gets there, centred on the course and kept off land. Up to 4 helicopters
/// share the one grid, a lane each: the clicked ship's own first, then those of the ships in its formation. Those already
/// up near the group with passive buoys fly straight to their lane; the rest are launched from the decks with a loadout carrying sonobuoys and take their lane once airborne.
/// With its last buoy down each one returns to base.
/// </summary>
internal static class AswScreen
{
    private const double SpacingNm = 5.0;
    private const double AheadNm = 10.0;
    private const double NearNm = 15.0;
    private const int MaxHelos = 4;
    private const double HomeLegNm = 1.5;

    private sealed class Job { public string Ship; public List<Pt> Route; public Frame Frame; public float LaunchedAt; public ObjectBase Unit; }

    /// <summary>Where a screen was laid out: its origin, the course (radians), its first row along it, and the ships it goes ahead of.</summary>
    private sealed class Frame
    {
        public double Lat0, Lon0, Course, RowNm;
        public List<ObjectBase> Ships;

        public Pt FromEast(Pt p) => new Pt(p.X * Math.Cos(Course) - p.Y * Math.Sin(Course), p.X * Math.Sin(Course) + p.Y * Math.Cos(Course));
        public Pt ToEast(Pt p) => new Pt(p.X * Math.Cos(Course) + p.Y * Math.Sin(Course), p.Y * Math.Cos(Course) - p.X * Math.Sin(Course));
        public Pt Place(ObjectBase u) => FromEast(SonobuoyGeometry.ToLocal(u._geoPosition._latitude, u._geoPosition._longitude, Lat0, Lon0));

        /// <summary>The foremost ship near the lead (a far-off picket does not count), along the course.</summary>
        public double Front(out double knots)
        {
            knots = 0;
            var up = Ships.Where(IsShip).ToList();
            if (up.Count == 0) return double.NegativeInfinity;
            var lead = Place(up[0]);
            var front = up.Select(s => (Ship: s, At: Place(s))).Where(x => x.At.DistanceTo(lead) <= NearNm).OrderByDescending(x => x.At.Y).First();
            knots = up[0].getVelocityInKnots() * Math.Cos(up[0].getHeading() * Math.PI / 180.0 - Course);
            return front.At.Y;
        }
    }

    private static readonly Dictionary<LaunchTaskParameters, Queue<Job>> Waiting = new Dictionary<LaunchTaskParameters, Queue<Job>>();
    private static readonly List<Job> Launched = new List<Job>();
    private static Runner _runner;

    private static int Avail(Loadout l) => Traverse.Create(l).Property("Available").Property("Value").GetValue<int>();

    private static bool IsShip(ObjectBase o) => o != null && o._type == ObjectBase.ObjectType.Vessel && !o.IsDestroyed;

    private static bool LooksLikeBuoy(string ammo)
    {
        string a = ammo?.ToLowerInvariant() ?? "";
        return (a.Contains("ssq") || a.Contains("buoy")) && !a.Contains("62") && !a.Contains("dicass") && !a.Contains("active");
    }

    /// <summary>The ships whose helicopters screen: the ship and the ships of its formation.</summary>
    private static List<ObjectBase> Ships(ObjectBase ship)
    {
        var list = new List<ObjectBase> { ship };
        if (ship.Formation != null)
            foreach (var st in ship.Formation.Stations)
                if (IsShip(st?.UnitObject) && !list.Contains(st.UnitObject)) list.Add(st.UnitObject);
        return list;
    }

    private static IEnumerable<(VehicleTypeOnBoard V, Loadout L, Squadron S, int Buoys)> DeckHelos(ObjectBase ship)
    {
        var deck = ship._obp?._flightDeck;
        if (deck == null) yield break;
        foreach (var v in deck._vehiclesOnBoard)
        {
            if (v == null || v._objectType != ObjectBase.ObjectType.Helicopter) continue;
            var sq = v.Squadrons.FirstOrDefault(s => s.Numbers > 0 && s.Callsigns.Count > 0);
            if (sq == null) continue;
            var best = v.Loadouts.Where(l => Avail(l) > 0)
                .Select(l => (L: l, N: l.AmmunitionAmounts.Where(a => LooksLikeBuoy(a.Key)).Sum(a => a.Value)))
                .Where(x => x.N > 0).OrderByDescending(x => x.N).FirstOrDefault();
            if (best.L == null) continue;
            int count = Math.Min(sq.Numbers, Avail(best.L));
            for (int i = 0; i < count; i++) yield return (v, best.L, sq, best.N);
        }
    }

    private static void Wait(LaunchTaskParameters ltp, Job job)
    {
        if (!Waiting.TryGetValue(ltp, out var q)) Waiting[ltp] = q = new Queue<Job>();
        q.Enqueue(job);
    }

    /// <summary>Passive buoys a helicopter waiting to launch will carry; 0 for anything else.</summary>
    private static int PendingBuoys(PendingLaunchTask t)
    {
        var v = t.VehicleType;
        if (v == null || v._objectType != ObjectBase.ObjectType.Helicopter || t._loadoutIndex < 0) return 0;
        var l = v.Loadouts.ElementAtOrDefault(t._loadoutIndex);
        return l == null ? 0 : l.AmmunitionAmounts.Where(a => LooksLikeBuoy(a.Key)).Sum(a => a.Value);
    }

    /// <summary>
    /// The game puts a helicopter on alert on deck when a battle starts: ready, but held until someone presses Launch. Given a
    /// lane it must be let go, or it blocks the spot (a frigate has one) for all the others too. True if it was held.
    /// </summary>
    private static bool LetGo(PendingLaunchTask t)
    {
        if (t.launchAllowed) return false;
        try { if (t._stateMachine?.CurrentState is HandleAwaitSpawnTask) t.AllowLaunchFunc(null); }
        catch (ArgumentOutOfRangeException) { } // its Launch button was gone already
        t.launchAllowed = true;
        return true;
    }

    /// <summary>With no spot free, an alert helicopter that cannot lay the screen goes back into the hangar. True if one did.</summary>
    private static bool ClearSpot(FlightDeck deck)
    {
        if (deck.LaunchesDisabled || deck.DisabledByMission || deck.AssignedDeckParkSlots < deck.DeckParkSlots) return false;
        var idle = deck.FlightDeckTasks.OfType<PendingLaunchTask>().FirstOrDefault(t => !t.launchAllowed && t.VehicleType?._objectType == ObjectBase.ObjectType.Helicopter &&
                                                                                        t.AssignedDeckSpots > 0 && PendingBuoys(t) <= 0);
        if (idle == null) return false;
        deck.abortLaunchTask(idle._uid);
        return true;
    }

    /// <summary>Sea, as the game's terrain has it; where it has no data, taken for sea.</summary>
    private static bool Water(double lat, double lon)
    {
        float h = TerrainUtils.GetHeightAt(new GeoPosition(lat, lon));
        return h < 0f || float.IsNaN(h);
    }

    internal static void Order(ObjectBase ship)
    {
        var vm = Globals._mainGameViewModel;
        var ships = Ships(ship);
        var lead = ship.Formation?.LeaderStation?.UnitObject;
        if (!IsShip(lead)) lead = ship;
        var at = lead._geoPosition;
        double lat0 = at._latitude, lon0 = at._longitude;
        // The screen's frame: X to the right of the course, Y along it.
        var frame = new Frame { Lat0 = lat0, Lon0 = lon0, Course = lead.getHeading() * Math.PI / 180.0, Ships = new[] { lead }.Concat(ships.Where(s => s != lead)).ToList() };
        frame.RowNm = AheadNm + Math.Max(0, frame.Front(out _));
        Pt ToEast(Pt p) => frame.ToEast(p);
        Pt Place(ObjectBase u) => frame.Place(u);

        // Who takes part, and what sends each on its way once the grid is dealt out. True if it went.
        var found = new List<(bool Mine, BuoyPlane Plane, Func<List<Pt>, bool> Send)>();
        int flying = 0, launching = 0, laid = 0, alert = 0, cleared = 0;

        var up = (Globals._playerTaskforce?._taskforceHelicopters ?? Enumerable.Empty<ObjectBase>())
            .Where(u => SonobuoyPatternTool.Airborne(u) && u.AcceptsOrdersFromPlayer && !SonobuoyPatternTool.Attacking(u) &&
                        ships.Any(s => Place(u).DistanceTo(Place(s)) <= NearNm))
            .Select(u => SonobuoyPatternTool.FlierOf(u, false)).Where(f => f != null).ToList();
        foreach (var f in up)
        {
            found.Add((ship._childAircraft.Contains(f.Unit), new BuoyPlane(Place(f.Unit), f.Buoys),
                route => { if (!Give(f.Unit, route, frame)) return false; flying++; return true; }));
        }
        foreach (var s in ships)
        {
            var deck = s._obp?._flightDeck;
            if (deck == null) continue;
            // Helicopters already ordered up but still being readied: they take their lane once airborne.
            foreach (var t in deck.FlightDeckTasks.OfType<PendingLaunchTask>().ToList())
            {
                int n = PendingBuoys(t);
                if (n <= 0 || t._ltp == null) continue;
                Waiting.Remove(t._ltp);   // ordered again: the new grid replaces the old
                for (int i = 0; i < Math.Max(1, t.LaunchCount); i++)
                    found.Add((s == ship, new BuoyPlane(Place(s), n), route =>
                    {
                        Wait(t._ltp, new Job { Ship = s.getUIDAndName(), Route = route, Frame = frame });
                        if (LetGo(t)) alert++;
                        launching++;
                        return true;
                    }));
            }
        }
        foreach (var s in ships)
        {
            var deck = s._obp?._flightDeck;
            if (deck == null) continue;
            foreach (var (v, l, sq, n) in DeckHelos(s).ToList())
            {
                found.Add((s == ship, new BuoyPlane(Place(s), n), route =>
                {
                    SonobuoyGeometry.ToGeo(route[0], lat0, lon0, out double la, out double lo);
                    if (ClearSpot(deck)) cleared++;
                    var ltp = new LaunchTaskParameters { _missionType = FlightDeckTask.MissionType.None };
                    ltp._waypoints.Add(new GeoPosition(la, lo));
                    if (deck.createLaunchTask(v, l, sq, sq.Callsigns[0], ltp) == null) return false;
                    Wait(ltp, new Job { Ship = s.getUIDAndName(), Route = route, Frame = frame });
                    launching++;
                    return true;
                }));
            }
        }

        // The clicked ship's own helicopters first, then those of the ships with it, all in one grid.
        bool any = found.Count > 0;
        found = found.OrderByDescending(x => x.Mine).Take(MaxHelos).ToList();
        var planes = found.Select(x => x.Plane).ToList();
        var routes = SonobuoyGeometry.ScreenAhead(planes, SpacingNm, frame.RowNm, p =>
        {
            SonobuoyGeometry.ToGeo(ToEast(p), lat0, lon0, out double la, out double lo);
            return Water(la, lo);
        });
        for (int i = 0; i < routes.Count; i++)
            if (routes[i].Count > 0 && found[i].Send(routes[i].Select(ToEast).ToList())) laid += routes[i].Count;

        string msg = !any
            ? "ASW Screen: no helicopter of this group carries passive sonobuoys (up nearby or ready on deck). Helicopters with a dipping sonar only (like the Korean Lynx) cannot lay a screen."
            : routes.All(r => r.Count == 0) ? "ASW Screen: no open water ahead of the group on this course."
            : laid == 0 ? "ASW Screen: none of the helicopters could take the order."
            : $"ASW Screen: a grid of {laid} buoys {SpacingNm:0} nm apart, starting at least {AheadNm:0} nm ahead of the front ship ({flying} helicopter(s) up, {launching} launching or being readied on deck)."
              + (cleared > 0 ? $" {cleared} alert helicopter(s) without passive sonobuoys went back into the hangar to free the deck." : "");
        vm?.RaiseAlert(msg);
        Plugin.Log.LogInfo(msg + (alert > 0 ? $" {alert} from the alert on deck." : ""));
        if (launching > 0) Run();
    }

    /// <summary>Gives a helicopter its lane, as the sonobuoy tool gives its patterns.</summary>
    private static bool Give(ObjectBase u, List<Pt> route, Frame frame)
    {
        double lat0 = frame.Lat0, lon0 = frame.Lon0;
        var f = SonobuoyPatternTool.FlierOf(u, false);
        if (f == null || u._userRoot == null) return false;
        // The ships have sailed on since the order, and sail on while it flies out: the lane moves on along the course with them.
        double front = frame.Front(out double knots);
        double on = SonobuoyGeometry.ScreenShift(frame.RowNm, front, knots, frame.Place(u), u.MaxForwardSpeedInKnots > 0 ? 0.8 * u.MaxForwardSpeedInKnots : 120, AheadNm, SpacingNm);
        if (on > 0)
        {
            var step = frame.ToEast(new Pt(0, on));
            var moved = route.Select(p => new Pt(p.X + step.X, p.Y + step.Y)).Where(p =>
            {
                SonobuoyGeometry.ToGeo(p, lat0, lon0, out double la, out double lo);
                return Water(la, lo);
            }).ToList();
            if (moved.Count > 0) route = moved;
            Plugin.Log.LogInfo($"ASW Screen: {u.getUIDAndName()}'s lane moved {on:0} nm on, the ships make {knots:0} kn.");
        }
        SonobuoyPatternTool.TakeOver(u);
        var left = f.Stock.ToList();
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
        bool home = dropped > 0 && ThenHome(u);
        if (dropped > 0) Globals._mainGameViewModel?.RaiseAlert(u, $"${{Name}}: ASW screen, {dropped} passive buoys" + (home ? ", then return to base" : ""));
        return dropped > 0;
    }

    /// <summary>
    /// Ends the route with the game's own "return to base on arrival" waypoint. It lies a little past the last drop, towards
    /// home: ordered at the drop itself, the return would call off the last buoy. New orders replace it with the rest of the route.
    /// </summary>
    private static bool ThenHome(ObjectBase u)
    {
        var home = u.getHomeBase();
        if ((home == null || home.IsDestroyed) && !u.VirtualRecovery.Available) return false;
        if (!(u.GetLastWaypoint() is AttackAtWaypoint drop)) return false;
        var from = drop._waypointGeoPos.value;
        var to = home != null && !home.IsDestroyed ? home._geoPosition : u._geoPosition;
        var way = SonobuoyGeometry.ToLocal(to._latitude, to._longitude, from._latitude, from._longitude);
        double far = way.DistanceTo(new Pt(0, 0));
        var leg = far > 0.01 ? new Pt(way.X / far * HomeLegNm, way.Y / far * HomeLegNm) : new Pt(0, HomeLegNm);
        SonobuoyGeometry.ToGeo(leg, from._latitude, from._longitude, out double lat, out double lon);
        var task = u.setWaypointTask(new GeoPosition(lat, lon), "wp", WaypointData.WaypointHeightState.NoChange);
        if (task == null || u.GetLastWaypoint() != task) return false; // not at the end of the route: no early return
        task._completionOrder = WaypointCompletionOrder.ReturnToBase;
        return true;
    }

    private static void Run()
    {
        if (_runner == null)
        {
            var go = new GameObject("Pacific2027 ASW screen");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<Runner>();
        }
        _runner.enabled = true;
    }

    /// <summary>A helicopter launched for the screen gets its lane once it is up (a few seconds after leaving the deck).</summary>
    internal sealed class Runner : MonoBehaviour
    {
        private void Update()
        {
            if (Launched.Count == 0 && Waiting.Count == 0) { enabled = false; return; }
            for (int i = Launched.Count - 1; i >= 0; i--)
            {
                var j = Launched[i];
                try
                {
                    if (j.Unit == null || j.Unit.IsDestroyed || Time.time - j.LaunchedAt > 300f) { Launched.RemoveAt(i); continue; }
                    if (Time.time - j.LaunchedAt < 8f || !SonobuoyPatternTool.Airborne(j.Unit)) continue;
                    Launched.RemoveAt(i);
                    if (!Give(j.Unit, j.Route, j.Frame))
                        Plugin.Log.LogWarning($"ASW Screen: {j.Unit.getUIDAndName()} from {j.Ship} came up with no passive buoys to lay.");
                }
                catch (Exception e) { Launched.RemoveAt(i); Plugin.Log.LogWarning("ASW Screen: " + e.Message); }
            }
        }
    }

    [HarmonyPatch(typeof(FlightDeck), nameof(FlightDeck.launchVehicle))]
    internal static class LaunchPatch
    {
        static void Postfix(LaunchTaskParameters ltp, ObjectBase __result)
        {
            if (ltp == null || __result == null || !Waiting.TryGetValue(ltp, out var jobs)) return;
            var job = jobs.Dequeue();
            if (jobs.Count == 0) Waiting.Remove(ltp);
            job.Unit = __result;
            job.LaunchedAt = Time.time;
            Launched.Add(job);
            Run();
        }
    }

    /// <summary>
    /// A ship of the group flies helicopters, or one of ours is up. The number on deck does not matter: it drops to 0 as
    /// soon as a launch is ordered, and the item used to vanish then (the order itself says if none carries sonobuoys).
    /// </summary>
    private static bool HasHelos(ObjectBase ship)
    {
        foreach (var s in Ships(ship))
            if (s._obp?._flightDeck?._vehiclesOnBoard?.Any(v => v != null && v._objectType == ObjectBase.ObjectType.Helicopter) == true)
                return true;
        return Globals._playerTaskforce?._taskforceHelicopters?.Any(u => SonobuoyPatternTool.Airborne(u)) ?? false;
    }

    private static void Add(ObjectBase ship, TrulyObservableCollection<ContextMenuItem> items)
    {
        if (!Settings.AswScreen.Value || items == null || !IsShip(ship) || !ship.AcceptsOrdersFromPlayer || !HasHelos(ship)) return;
        items.Add(SonobuoyPatternTool.MenuItem("ASW Screen", () => Order(ship), tip: "The group's helicopters take off and lay a grid of passive sonobuoys ahead of the ships, off land."));
    }

    /// <summary>The menu of one of our ships (right-click on it: Unit Reference, Damage Control, Orders ...).</summary>
    [HarmonyPatch(typeof(ObjectBaseViewModel), nameof(ObjectBaseViewModel.GetContextMenuItems))]
    internal static class OwnMenuPatch
    {
        private static readonly AccessTools.FieldRef<ObjectBaseViewModel, ObjectBase> Unit =
            AccessTools.FieldRefAccess<ObjectBaseViewModel, ObjectBase>("_objectBase");

        static void Postfix(ObjectBaseViewModel __instance, TrulyObservableCollection<ContextMenuItem> __result)
        {
            try { Add(Unit(__instance), __result); }
            catch (Exception e) { Plugin.Log.LogWarning("ASW Screen menu: " + e.Message); }
        }
    }

    /// <summary>The map symbol's menu (right-click on one of our ships while another unit is selected).</summary>
    [HarmonyPatch(typeof(MapUnitViewModel), nameof(MapUnitViewModel.GetContextMenuItems))]
    internal static class MenuPatch
    {
        static void Postfix(MapUnitViewModel __instance, TrulyObservableCollection<ContextMenuItem> __result)
        {
            try { Add(__instance.Unit?.BaseObject, __result); }
            catch (Exception e) { Plugin.Log.LogWarning("ASW Screen menu: " + e.Message); }
        }
    }
}
