using System;
using System.Collections.Generic;
using System.Linq;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Battle;

/// <summary>
/// A sonobuoy pattern gives each aircraft of a flight its own lane. They all left the formation at once, however far the area
/// was: four P-8s flew 200 nm out side by side, each on its own course, up to 3 nm apart and falling behind (30 Dec 2026).
/// Now the wingmen stay with their leader until the flight is near the area, take their lanes there, and rejoin when done.
/// </summary>
internal static class FlyOutTogether
{
    private const double NearNm = 30.0, RejoinLegNm = 3.0;

    private sealed class Job
    {
        public ObjectBase Leader;
        public List<Pt> Route;
        public Pt LeaderStart;
        public double Lat0, Lon0;
    }

    private static readonly Dictionary<ObjectBase, Job> Waiting = new Dictionary<ObjectBase, Job>();
    private static Runner _runner;

    internal static void Forget(ObjectBase unit) => Waiting.Remove(unit);

    /// <summary>True if the aircraft stays in formation for now: it follows a leader who flies to the same pattern, still far off.</summary>
    internal static bool Wait(ObjectBase unit, List<Pt> route, double lat0, double lon0, List<SonobuoyPatternTool.Flier> fliers, List<List<Pt>> routes)
    {
        var leader = unit.Formation?.LeaderStation?.UnitObject;
        if (leader == null || leader == unit || !unit.FollowingFormation || !(unit is Aircraft) || !(leader is Aircraft)) return false;
        int k = fliers.FindIndex(f => f.Unit == leader);
        if (k < 0 || k >= routes.Count || routes[k].Count == 0) return false;
        var job = new Job { Leader = leader, Route = route, LeaderStart = routes[k][0], Lat0 = lat0, Lon0 = lon0 };
        if (Near(unit, job)) return false;
        Waiting[unit] = job;
        if (_runner == null)
        {
            var go = new GameObject("Pacific2027 flights to a buoy pattern");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _runner = go.AddComponent<Runner>();
        }
        _runner.enabled = true;
        return true;
    }

    private static Pt Place(ObjectBase u, Job j) => SonobuoyGeometry.ToLocal(u._geoPosition._latitude, u._geoPosition._longitude, j.Lat0, j.Lon0);

    private static bool Near(ObjectBase unit, Job j) =>
        Place(unit, j).DistanceTo(j.Route[0]) <= NearNm || Place(j.Leader, j).DistanceTo(j.LeaderStart) <= NearNm;

    /// <summary>Ends the lane with the game's own "return to formation" waypoint, a little past the last drop: at the drop itself it would call off the last buoy.</summary>
    internal static void ThenRejoin(ObjectBase unit)
    {
        if (!(unit is Aircraft) || unit.Formation == null || unit.IsFormationLeader || !(unit.GetLastWaypoint() is AttackAtWaypoint drop)) return;
        var from = drop._waypointGeoPos.value;
        SonobuoyGeometry.ToGeo(new Pt(0, RejoinLegNm), from._latitude, from._longitude, out double lat, out double lon);
        var task = unit.setWaypointTask(new GeoPosition(lat, lon), "wp", WaypointData.WaypointHeightState.NoChange);
        if (task != null && unit.GetLastWaypoint() == task) task._returnToFormation = true;
    }

    private static bool LaysBuoys(ObjectBase u) =>
        u._userRoot != null && u._userRoot.TaskViewModels.Any(t => t?.Task is AttackAtWaypoint a && a._ammo?._ap != null && a._ammo._ap._subType == Ammunition.Type.Sonobuoy);

    internal sealed class Runner : MonoBehaviour
    {
        private float _next;

        private void Update()
        {
            if (Waiting.Count == 0) { enabled = false; return; }
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            foreach (var (unit, job) in Waiting.Select(w => (w.Key, w.Value)).ToList())
            {
                try
                {
                    if (unit == null || unit.IsDestroyed || unit.IsLanding) { Waiting.Remove(unit); continue; }
                    bool led = job.Leader != null && !job.Leader.IsDestroyed && unit.Formation?.LeaderStation?.UnitObject == job.Leader;
                    if (led)
                    {
                        // Sent elsewhere by hand since, alone or with its leader: the pattern no longer counts for it.
                        if (!unit.FollowingFormation || !LaysBuoys(job.Leader)) { Waiting.Remove(unit); continue; }
                        if (!Near(unit, job)) continue;
                    }
                    Waiting.Remove(unit); // near the area, or its leader is gone: on to its own lane
                    var flier = SonobuoyPatternTool.FlierOf(unit, false);
                    if (flier == null) continue;
                    int drops = SonobuoyPatternTool.Lane(unit, job.Route, job.Lat0, job.Lon0, false, flier);
                    if (drops > 0) ThenRejoin(unit);
                    Plugin.Log.LogInfo($"Sonobuoy pattern: {unit.getUIDAndName()} leaves its flight for its own lane, {drops} drops.");
                }
                catch (Exception e) { Waiting.Remove(unit); Plugin.Log.LogWarning("Sonobuoy pattern, flying out together: " + e.Message); }
            }
        }
    }
}
