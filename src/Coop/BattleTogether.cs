using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Game.Battle;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace Pacific2027.Coop;

/// <summary>
/// A battle of a shared campaign, fought by all its players. The host's game runs it as it always does; the multiplayer mod sends it to the
/// others, and each gets the ships of their nations. The campaign itself takes the result on the host's PC and is then handed over again.
/// Members of the multiplayer mod are looked up by name (checked at 1.0.5); without them the host fights alone, as before.
/// </summary>
internal static class BattleTogether
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static bool _looked, _leaving, _letIn, _sent, _fetched; private static float _since = -1, _nextGive, _sentAt; private static int _given, _tries;
    private static MethodInfo _send, _byPeer, _seat, _publish, _give, _owner, _reset, _forget; private static PropertyInfo _ready, _live, _loading, _stands;
    private static object _held; private static MethodInfo _apply;

    internal static string Problem()
    {
        if (!_looked)
        {
            _looked = true; Assembly mod = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetName().Name == "SeapowerMultiplayer") mod = a;
            Type T(string name) => mod?.GetType("SeapowerMultiplayer." + name);
            _send = T("SessionManager")?.GetMethod("CaptureAndSend", Any, null, Type.EmptyTypes, null); _live = T("SessionManager")?.GetProperty("MissionIsLive", Any); _loading = T("SessionManager")?.GetProperty("SceneLoading", Any);
            _apply = T("SessionManager")?.GetMethod("ApplyReceivedSession", Any);
            _byPeer = T("PlayerRegistry")?.GetMethod("TryGetByPeer", Any); _seat = T("PlayerRegistry")?.GetMethod("HostSetTeam", Any); _publish = T("PlayerRegistry")?.GetMethod("HostBroadcastRoster", Any);
            _give = T("FormationOwnership")?.GetMethod("HostAssignFormationOf", Any); _owner = T("FormationOwnership")?.GetMethod("OwnerOf", Any, null, new[] { typeof(int) }, null);
            _ready = T("SimSyncManager")?.GetProperty("AllReady", Any); _stands = T("SimSyncManager")?.GetProperty("CurrentState", Any); _reset = T("SimSyncManager")?.GetMethod("Reset", Any, null, Type.EmptyTypes, null); _forget = T("UnitRegistry")?.GetMethod("Clear", Any, null, Type.EmptyTypes, null);
            if (!Works) return Problem();
            var harmony = new Harmony("local.pacific2027.coop.battle"); harmony.Patch(_apply, prefix: new HarmonyMethod(typeof(BattleTogether), nameof(Received)));
            if (T("Patch_UserRootNode_UpdateSimulation")?.GetMethod("SendEditWaypoint", Any) is MethodInfo edit) harmony.Patch(edit, prefix: new HarmonyMethod(typeof(BattleTogether), nameof(LoadedOnly)));
        }
        return Works ? null : "this version of the multiplayer mod cannot share the battle";
    }

    private static bool Works => _send != null && _live != null && _loading != null && _apply != null && _byPeer != null && _seat != null && _publish != null && _give != null && _owner != null && _ready != null && _stands != null && _reset != null && _forget != null;

    /// <summary>A mission is loaded on this PC.</summary>
    internal static bool Live => Works && (bool)_live.GetValue(null, null);
    /// <summary>
    /// While the campaign's battle loads, the multiplayer mod already passes on the waypoints it sees being made, and fails on units that are
    /// not there yet (an error box for each). The others get the finished battle anyway.
    /// </summary>
    private static bool LoadedOnly() => Live;
    /// <summary>Guest: brought from the campaign map into the host's battle.</summary>
    internal static bool Fetched => _fetched;

    // ---------------- host ----------------

    internal static void Frame()
    {
        if (!CoopGame.Playing) { _sent = false; _since = -1; _tries = 0; return; }
        if (Problem() != null || CoopGame.AsGuest) return;
        if (!BattleSession.Active || !Live) { _sent = false; _since = -1; _tries = 0; return; }
        if (AiTestBattles.Owns(BattleSession.Plan)) return;
        float now = Time.unscaledTime;
        if (!_sent)
        {
            if (_since < 0) _since = now;
            // The campaign's own start of the battle (wings, fuel, commanders) comes first.
            if (now - _since < 2 || (bool)_loading.GetValue(null, null)) return;
            _sent = true; _sentAt = now; _given = 0; _nextGive = 0; _tries++;
            var team = _seat.GetParameters()[1].ParameterType;
            foreach (var p in CoopGame.Session.Peers()) if (Seat(p.Peer) is int seat && seat > 0) _seat.Invoke(null, new[] { (byte)seat, Enum.Parse(team, "Host") });
            _publish.Invoke(null, null); _send.Invoke(null, null);
            if (Idle) Plugin.Log.LogWarning($"Co-op: the multiplayer mod did not take the battle (try {_tries}).");
            else CoopGame.Say("The battle is sent to the other players. It stands still until they have loaded it.");
            return;
        }
        // The multiplayer mod can turn the battle down without an error (a save still being written), or fail to save it a moment later.
        if (Idle && now - _sentAt > 3 && CoopGame.Session.Peers().Any())
        {
            if (_tries < 5) { _sent = false; return; }
            if (_tries == 5) { _tries++; CoopGame.Say("The battle could not be sent to the other players. Press Send in the multiplayer window, or fight it alone."); }
        }
        if (now < _nextGive || !(bool)_ready.GetValue(null, null)) return;
        _nextGive = now + 5; Give();
    }

    /// <summary>The multiplayer mod is neither waiting for the others to load nor playing with them.</summary>
    private static bool Idle => _stands.GetValue(null, null).ToString() == "Idle";

    /// <summary>The seat the multiplayer mod gave to a player, or -1.</summary>
    private static int Seat(object peer)
    {
        var args = new[] { peer, null }; if (!(bool)_byPeer.Invoke(null, args) || args[1] == null) return -1;
        var t = args[1].GetType(); return Convert.ToInt32(t.GetProperty("Slot", Any)?.GetValue(args[1], null) ?? t.GetField("Slot", Any)?.GetValue(args[1]) ?? -1);
    }

    private static readonly HashSet<string> _done = new HashSet<string>();

    /// <summary>Each formation goes once to the player whose nation it is; after that the players hand ships to each other themselves.</summary>
    private static void Give()
    {
        if (_given++ == 0) { _done.Clear(); CoopGame.Say("Everyone has loaded the battle. Press play to begin."); }
        var state = CampaignSession.Sim.State; var plan = BattleSession.Plan; var seats = new Dictionary<int, int> { [0] = 0 };
        foreach (var (peer, slot) in CoopGame.Session.Peers()) if (Seat(peer) is int seat && seat > 0) seats[slot] = seat;
        var units = new Dictionary<string, ObjectBase>();
        foreach (var o in Singleton<ObjectsManager>.Instance._listOfAllUnits) if (o != null && !o.IsDestroyed && !string.IsNullOrEmpty(o._campaignTag)) units[o._campaignTag] = o;
        var count = new Dictionary<int, int>();
        foreach (var u in plan.Units)
        {
            if (!state.IsPlayerSide(u.SideId) || !units.TryGetValue(u.Tag, out var o) || !_done.Add(u.Tag)) continue;
            if (u.GroupId > 0 && !_done.Add("group " + u.GroupId)) continue;
            if (Theaters.SlotOf(state, u.TaskForce, u.Nation) is not int slot || !seats.TryGetValue(slot, out int seat)) continue;
            if (Convert.ToInt32(_owner.Invoke(null, new object[] { o.UniqueID })) != seat) _give.Invoke(null, new object[] { o, (byte)seat });
            count[slot] = (count.TryGetValue(slot, out int n) ? n : 0) + 1;
        }
        if (count.Count > 0) Plugin.Log.LogInfo("Co-op: battle groups by player: " + string.Join(", ", count.Select(c => (c.Key == 0 ? "host" : CoopGame.Session.NameOf(c.Key)) + " " + c.Value)));
    }

    // ---------------- guest ----------------

    /// <summary>The host's battle arrives while the campaign map is open: the map has to go first, as it does on the host.</summary>
    private static bool Received(object[] __args)
    {
        if (_letIn || !CoopGame.AsGuest || CampaignSession.UI == null) { if (CoopGame.AsGuest) _fetched = true; return true; }
        _held = __args[0]; if (_leaving) return false;
        _leaving = true; _fetched = true;
        var scenes = Singleton<BackgroundSceneController>.Instance; scenes.StartCoroutine(Fetch(scenes));
        return false;
    }

    private static IEnumerator Fetch(BackgroundSceneController scenes)
    {
        yield return scenes.StartCoroutine(Singleton<LoadScreen>.Instance.ExecuteLoadScreen(new List<LoadAction> { new LoadAction(0, "Joining the battle", CampaignSession.LeaveForBattle()) }));
        var message = _held; _held = null; _leaving = false; _letIn = true;
        try { _apply.Invoke(null, new[] { message }); }
        catch (Exception ex) { Plugin.Log.LogError("Co-op: the host's battle could not be opened: " + ex); CoopGame.Say("The host's battle could not be opened. The campaign comes back when they have fought it."); }
        finally { _letIn = false; }
    }

    /// <summary>The campaign comes back: the multiplayer mod lets go of the battle.</summary>
    internal static void Over()
    {
        _fetched = false; if (Problem() != null) return;
        try { _reset.Invoke(null, null); _forget.Invoke(null, null); } catch (Exception ex) { Plugin.Log.LogWarning("Co-op: the multiplayer mod's battle was not closed: " + ex.Message); }
    }

    [HarmonyPatch(typeof(BattleSession), nameof(BattleSession.BackToMap))]
    internal static class BackPatch { static void Prefix() { if (CoopGame.Playing) Over(); } }
}
