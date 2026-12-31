using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx.Configuration;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Battle;
using DynamicCampaignMod.Game.Session;
using HarmonyLib;
using Pacific2027.State;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UnityEngine;

namespace Pacific2027.Coop;

/// <summary>Co-op in the running game: finds the multiplayer mod, shares or joins a campaign, and shows how it stands.</summary>
internal sealed class CoopGame : MonoBehaviour
{
    internal static CoopSession Session { get; private set; }
    private static LiveCampaign _live; private static MultiplayerLink _link;
    internal static bool Playing => Session != null && Session.Now != CoopSession.Stage.Alone && Session.Now != CoopSession.Stage.Invited;
    internal static bool AsGuest => Playing && !Session.IsHost;

    private float _swapUntil, _nextFind, _lookUntil, _nextLook; private int _finds; private static string _said; private static float _saidUntil;

    internal static void Start()
    {
        var o = new GameObject("Pacific 2027 co-op"); DontDestroyOnLoad(o); o.hideFlags = HideFlags.HideAndDontSave;
        o.AddComponent<CoopGame>();
    }

    internal static void Say(string text) { _said = text; _saidUntil = Time.unscaledTime + 12; Plugin.Log.LogInfo("Co-op: " + text); }

    private static string _asker; private static float _askedUntil;
    internal static void Asked(string name)
    {
        if (CampaignSession.Sim?.State.PendingEngagement == null) return;
        _asker = name; _askedUntil = Time.unscaledTime + 60; Plugin.Log.LogInfo("Co-op: " + name + " asks for the battle.");
    }

    /// <summary>Host: the waiting battle, with the ships and aircraft the campaign itself would bring.</summary>
    internal static void StartBattle()
    {
        _asker = null; var sim = CampaignSession.Sim; var e = sim?.State.PendingEngagement; if (e == null || CampaignSession.UI == null) return;
        try
        {
            BattlePlan plan;
            Battle.UnitLimit.Begin(sim.Battles, e);
            try { plan = ContactDefaults.Plan(sim, e, ContactDefaults.Preset(sim, e)); } finally { Battle.UnitLimit.End(); }
            CampaignSession.UI.PlayBattle(plan, "Co-op battle");
        }
        catch (Exception ex) { Plugin.Log.LogError("Co-op: the battle could not be started: " + ex); Say("The battle could not be started this way. Press Fight in its window."); }
    }

    private void Update()
    {
        if (Session == null)
        {
            if (Time.unscaledTime < _nextFind || _finds > 20) return;
            _nextFind = Time.unscaledTime + 3; _finds++;
            _link = MultiplayerLink.Find(out var wrong);
            if (_link == null) { if (_finds == 20) Plugin.Log.LogInfo("Co-op is not available: " + wrong + "."); return; }
            _live = new LiveCampaign(); Session = new CoopSession(_link, _live);
            Plugin.Log.LogInfo("Co-op is available: the multiplayer mod was found.");
        }
        try { Frame(); }
        catch (Exception ex) { Plugin.Log.LogError("Co-op stopped: " + ex); Session.Leave("Co-op stopped on an error; see the log. You go on alone."); }
    }

    private bool _askedPick;

    private void Frame()
    {
        float now = Time.unscaledTime;
        bool touched = Input.anyKeyDown || Input.GetMouseButtonUp(0) || Input.GetMouseButtonUp(1);
        if (touched) _lookUntil = now + 0.4f;
        // Now and then also without a click: a fight can be settled, or a window can act, by itself while time stands still.
        bool look = now >= _nextLook && (now < _lookUntil || now >= _nextLook + 1); if (look) _nextLook = now + 0.1f;
        // Between "ready" and the host's step the guest may not order anything: a click waits for the step, usually a few hundredths of a second.
        if (touched && Session.Still)
        {
            float end = Time.realtimeSinceStartup + 0.25f;
            while (Session.Still && Time.realtimeSinceStartup < end) { _link.Poll(); Session.Tick(now, false); System.Threading.Thread.Sleep(1); }
        }
        _live.Frame(); BattleTogether.Frame();
        if (Playing && _live.Gone) Session.Leave(Session.IsHost ? "The host has closed the campaign." : null);
        Session.Tick(now, look);
        if (!Playing) _live.Release();
        // Once by itself, then by the button.
        if (Session.Now != CoopSession.Stage.Running) _askedPick = false;
        else if (!_askedPick && _live.Open && Officers.Mine(CampaignSession.Sim.State)) { _askedPick = true; Staff.CommandWindow.OpenForCommand(); }
    }

    private static GUIStyle _box, _text;
    private void OnGUI()
    {
        if (Session == null) return;
        string line = null, button = null; Action press = null;
        var stage = Session.Now; float now = Time.unscaledTime;
        if (!Playing) _swapUntil = now + 90; // offered while the campaign is being shared out, then out of the way
        if (Playing)
        {
            line = stage == CoopSession.Stage.Running ? (Session.IsHost ? "Co-op with " + string.Join(", ", Session.Names) : "Co-op")
                : stage == CoopSession.Stage.Joining ? "Waiting for the host..." : Session.Progress < 1 ? $"Sending the campaign: {Session.Progress:P0}" : "Waiting for the other player to load...";
            if (stage == CoopSession.Stage.Running && _live.Open && Theaters.MineText(CampaignSession.Sim.State) is string mine)
            {
                line += ". You command: " + mine;
                if (Session.IsHost && now < _swapUntil) { button = "Swap commands"; press = () => Theaters.Swap(CampaignSession.Sim.State); }
            }
            if (stage == CoopSession.Stage.Running && _live.Open && Officers.Waiting(CampaignSession.Sim.State) is { Count: > 0 } waiting)
            {
                if (waiting.Contains(Session.Slot)) { line = Session.IsHost ? "Your commander needs a flaw. Time stands still until you pick one." : "Pick a strength and a flaw for your commander. Time stands still until then."; button = "Pick now"; press = Staff.CommandWindow.OpenForCommand; }
                else { line = "Time stands still until " + string.Join(" and ", waiting.Select(Session.NameOf)) + " picked a strength and a flaw."; button = null; }
            }
            if (_live.InBattle || BattleTogether.Fetched) line = "Co-op battle. Right-click a ship to hand it to another player.";
        }
        else if (stage == CoopSession.Stage.Invited) { line = "The host shares a campaign."; button = "Join"; press = () => Session.Join(MultiplayerLink.MyName()); }
        else if (_link.Up && _link.IsHost && _live.Open && _live.Ours) { line = Session.Sharing ? "Waiting for the other player to join..." : null; if (!Session.Sharing) { button = "Share this campaign (co-op)"; press = Session.Share; } }
        if (_asker != null && (now > _askedUntil || !Playing || !Session.IsHost || !_live.Open || CampaignSession.Sim.State.PendingEngagement == null)) _asker = null;
        if (_asker != null) { line = _asker + " wants to fight this battle."; button = "Start the battle"; press = StartBattle; }
        if (Session.HostFast && !Session.IsHost && stage == CoopSession.Stage.Running) { line = "The host fast-forwards the campaign."; button = "Stop here"; press = Session.AskToStop; }
        bool more = stage == CoopSession.Stage.Running && _live.Open && Theaters.MineText(CampaignSession.Sim.State) != null; if (!more) _panel = false;
        string note = Session.Problem != null && !Playing ? Session.Problem : Time.unscaledTime < _saidUntil ? _said : null;
        if (line == null && button == null && note == null) return;
        _box ??= new GUIStyle(GUI.skin.box); _text ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
        float w = 460, h = 14 + (line != null ? 22 : 0) + (note != null ? 26 + 20 * (note.Length / 60) : 0) + (button != null ? 30 : 0) + (more ? 26 : 0) + (_panel ? PanelHeight() : 0);
        GUILayout.BeginArea(new Rect((Screen.width - w) / 2, 60, w, h), _box);
        if (line != null) GUILayout.Label(line, _text);
        if (note != null) GUILayout.Label(note, _text);
        if (button != null && GUILayout.Button(button)) press();
        if (more && GUILayout.Button(_panel ? "Close" : "Points and ships")) _panel = !_panel;
        if (_panel && more) Panel();
        GUILayout.EndArea();
    }

    // ---------------- sending points, lending ships ----------------

    private static bool _panel; private static readonly int[] Sums = { 50, 200, 1000 };
    private static TaskForce Picked => CampaignSession.UI?._bottomBar?._mover as TaskForce;
    private static float PanelHeight() => 30 + 26 * Theaters.Others(CampaignSession.Sim.State).Count + 30 + 26 * Math.Max(1, Theaters.Others(CampaignSession.Sim.State).Count);

    private static void Panel()
    {
        var s = CampaignSession.Sim.State; var addon = AddonState.For(s); var mine = Theaters.Mine(s); var others = Theaters.Others(s);
        GUILayout.Label("Your points: " + Purses.Of(addon.CoopPurses, mine).ToString("N0"), _text);
        foreach (var (name, share) in others)
        {
            GUILayout.BeginHorizontal(); GUILayout.Label($"{name}: {Purses.Of(addon.CoopPurses, share):N0}. Send", GUILayout.Width(220));
            foreach (int sum in Sums) if (GUILayout.Button(sum.ToString("N0")))
                CoopGame.Say(Purses.Send(addon.CoopPurses, mine, share[0], sum) ?? $"{sum:N0} points sent to {name}.");
            GUILayout.EndHorizontal();
        }
        var tf = Picked; string owner = tf == null || !s.IsPlayerSide(tf.SideId) || tf.Convoy != null ? null : Theaters.OwnerOf(s, tf);
        if (owner == null) { GUILayout.Label("Select a group of ships on the map to lend it.", _text); return; }
        string home = Theaters.HomeOf(s, tf); bool ours = mine.Contains(owner), born = mine.Contains(home);
        GUILayout.Label(tf.Name + (ours ? born ? ": yours" : ": lent to you" : born ? ": yours, lent out" : ": not yours to lend"), _text);
        if (ours && born) { foreach (var (name, share) in others) if (GUILayout.Button("Lend to " + name)) { Theaters.Lend(s, tf, share[0]); CoopGame.Say(tf.Name + " is lent to " + name + "."); } }
        else if ((ours || born) && GUILayout.Button(born ? "Take back" : "Give back")) { Theaters.Lend(s, tf, null); CoopGame.Say(tf.Name + " is back with its nation."); }
    }
}

/// <summary>The campaign of this PC, as co-op sees it.</summary>
internal sealed class LiveCampaign : ICoopCampaign
{
    private CampaignSim _old; private bool _loading; private float _openSince = -1; private string _path; private bool _was;
    private static CampaignSim Sim => CampaignSession.Sim;

    internal bool InBattle => BattleSession.Active;
    /// <summary>It was open and is gone: the player went back to the menu.</summary>
    internal bool Gone { get; private set; }

    internal void Frame()
    {
        bool up = CampaignSession.Active && Sim != null && CampaignSession.UI != null && !BattleSession.Active && !(_loading && ReferenceEquals(Sim, _old));
        if (!up) _openSince = -1; else if (_openSince < 0) _openSince = Time.unscaledTime;
        if (Open) { _loading = false; _was = true; Gone = false; }
        else if (_was && !_loading && Sim == null && !BattleSession.Active) { _was = false; Gone = true; }
    }

    /// <summary>For a second after the map opens its windows still settle.</summary>
    public bool Open => _openSince >= 0 && Time.unscaledTime - _openSince > 1;

    internal bool Ours => Sim?.State?.Definition is CampaignDefinition d && (d.Id == "local.pacific_2027" || d.Id.StartsWith("p27.", StringComparison.Ordinal));

    public object[] Roots => new object[] { Sim.State, AddonState.For(Sim.State) };

    // "campaign id|name|file|core build|add-on build|other mods that change the campaign"
    public string Kind => Describe(Sim.State.Definition.FilePath, Sim.State.Definition.Id, Sim.State.Definition.name) + "|" + string.Join(";", Others());

    /// <summary>
    /// The other mods running here that work on the campaign's code. One that runs on only one PC (or that a mod loader held back there) would
    /// make the two campaigns drift apart, however alike the lists of ticked mods look.
    /// </summary>
    private static List<string> Others()
    {
        var core = typeof(CampaignState).Assembly; string name = core.GetName().Name; var found = new HashSet<System.Reflection.Assembly>();
        foreach (var method in HarmonyLib.Harmony.GetAllPatchedMethods())
        {
            if (method.DeclaringType?.Assembly != core) continue;
            var info = HarmonyLib.Harmony.GetPatchInfo(method); if (info == null) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers)) if (p.PatchMethod?.DeclaringType != null) found.Add(p.PatchMethod.DeclaringType.Assembly);
        }
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (!a.IsDynamic && a.GetReferencedAssemblies().Any(r => r.Name == name)) found.Add(a);
        found.Remove(core); found.Remove(typeof(LiveCampaign).Assembly);
        return found.Where(a => !a.IsDynamic).Select(a => a.GetName().Name.Replace('|', ' ').Replace(';', ' ') + " " + a.GetName().Version + "/" + a.ManifestModule.ModuleVersionId.ToString("N").Substring(0, 6)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
    }

    private static string Describe(string file, string id, string name)
    {
        using var md5 = MD5.Create();
        string sum = BitConverter.ToString(md5.ComputeHash(File.ReadAllBytes(file)), 0, 6).Replace("-", "");
        return string.Join("|", id, name, sum, Build(typeof(CampaignState)), Build(typeof(LiveCampaign)));
    }
    private static string Build(Type t) => t.Assembly.GetName().Version + "/" + t.Module.ModuleVersionId.ToString("N").Substring(0, 8);

    public string Refuses(string hostKind)
    {
        var host = hostKind.Split('|'); if (host.Length != 6) return "The host has another version of the add-on.";
        if (host[3] != Build(typeof(CampaignState))) return $"Dynamic Campaign Mod differs: the host has {host[3]}, you have {Build(typeof(CampaignState))}.";
        if (host[4] != Build(typeof(LiveCampaign))) return $"The Pacific 2027 add-on differs: the host has {host[4]}, you have {Build(typeof(LiveCampaign))}.";
        var theirs = host[5].Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries); var ours = Others();
        var missing = theirs.Except(ours).ToList(); var extra = ours.Except(theirs).ToList();
        if (missing.Count + extra.Count > 0)
            return "The mods that run differ." + (missing.Count > 0 ? " Only the host runs: " + string.Join(", ", missing) + "." : "") + (extra.Count > 0 ? " Only you run: " + string.Join(", ", extra) + "." : "");
        foreach (var file in Directory.GetFiles(Path.Combine(Application.streamingAssetsPath, "Pacific2027Addon", "dynamic_campaigns"), "campaign.json", SearchOption.AllDirectories))
        {
            var def = CampaignDefinition.Load(file); if (def.Id != host[0]) continue;
            if (Describe(file, def.Id, def.name) != string.Join("|", host.Take(5))) return "Your file of " + host[1] + " differs from the host's.";
            _path = file; return null;
        }
        return "You don't have the campaign " + host[1] + ".";
    }

    public string Save()
    {
        var state = Sim.State; var def = state.Definition;
        return Shared() + "\n" + CampaignSave.Write(state, new CampaignSave.Header { ModVersion = "co-op", CampaignId = def.Id, CampaignName = def.name, Name = "co-op", CampaignTime = state.Now, PlayerSideId = state.PlayerSideId });
    }

    public string Load(string text)
    {
        int cut = text.IndexOf('\n');
        bool guest = !CoopGame.Session.IsHost;
        var def = guest ? CampaignDefinition.Load(_path) : CampaignSession.Definition;
        var state = CampaignSave.Read(text.Substring(cut + 1), def, out _, out var refused);
        if (state == null) return refused;
        if (guest) Take(text.Substring(0, cut));
        _old = Sim; _loading = true; _openSince = -1; Gone = false;
        bool map = UnityEngine.SceneManagement.SceneManager.GetSceneByBuildIndex(5).isLoaded;
        if (Sim == null || map) { CampaignSession.Load(def, state); return null; }
        // Out of the host's battle (or the menu it was left to): the map opens as it does after a battle.
        bool fought = BattleTogether.Live; BattleTogether.Over();
        var scenes = Singleton<BackgroundSceneController>.Instance; var loaded = CampaignSession.MakeLoaded(def, state); scenes.loadActions = new List<LoadAction>();
        if (fought) scenes.loadActions.Add(new LoadAction(20000, "UnloadMission", MissionManager.DoUnload()));
        scenes.loadActions.Add(CampaignSession.Loaded(def, () => loaded)); scenes.loadActions.AddRange(CampaignSession.LoadActions());
        Singleton<MenuSystemViewModel>.Instance.CurrentWindow = new BlankMenuView();
        scenes.StartCoroutine(Singleton<LoadScreen>.Instance.ExecuteLoadScreen(scenes.loadActions));
        return null;
    }

    public void Advance(DateTime to)
    {
        // A window that holds the clock on this PC must not hold the step: the host has already made it.
        bool held = Sim.Held, pause = Sim.State.WarWill.PauseNow; Sim.Held = false; Sim.State.WarWill.PauseNow = false;
        try { Sim.Advance(to); if (Sim.State.Now != to) throw new InvalidOperationException($"the step to {to:HH:mm:ss} was not made"); }
        finally { Sim.Held = held; Sim.State.WarWill.PauseNow |= pause; }
    }

    public List<DateTime> Run(double seconds)
    {
        if (Run_ is FastForward fast) return FastRun(fast);
        var times = new List<DateTime>(); var s = Sim.State; float end = Time.realtimeSinceStartup + 0.15f;
        while (seconds >= 1 && !Sim.ClockStopped && !(s.Decided && !s.VictoryShown) && !(CampaignSession.UI?.OutcomeHolds ?? false))
        {
            int outcomes = s.Outcomes.Count, awards = s.Service.Awards.Count, paper = s.CareerProgress.NextPaperId, fired = s.Events.Fired;
            double step = Math.Min(60, Math.Floor(seconds)); seconds -= step;
            var to = s.Now.AddSeconds(step); Sim.Advance(to); times.Add(to);
            // Where the core itself stops to show something.
            if (s.Outcomes.Count > outcomes || s.Service.Awards.Count > awards || s.CareerProgress.NextPaperId > paper || s.Events.Fired > fired || s.WarWill.PauseNow || s.Decided) break;
            if (Time.realtimeSinceStartup > end) break;
        }
        return times;
    }

    // ---------------- fast-forward ----------------
    // The host's own fast-forward decides. Its minutes are made as turns like any others; what it does between them (contacts settled, the stop)
    // reaches the guests as a change of the campaign.

    private static FastForward Run_ => FastForwarding.Active ? FastForwarding.Run : null;
    public bool Fast => Run_ != null;

    public void Between()
    {
        var run = Run_; if (run == null) return;
        Theaters.InStep++;
        try
        {
            run.After(run._seen);
            if (run.Running && Sim.ClockStopped) run.Run(0, null, 1); // says why, and makes no step
        }
        catch (Exception ex) { Log("Co-op: fast-forward: " + ex); if (run.Running) run.Abandon("The fast-forward ran into an error."); }
        finally { Theaters.InStep--; }
    }

    private List<DateTime> FastRun(FastForward run)
    {
        var times = new List<DateTime>(); var s = Sim.State; float end = Time.realtimeSinceStartup + 0.15f;
        if (run._seen.Messages > s.Messages.Count) run._seen.Messages = 0;
        while (run.Running && s.PendingEngagement == null && !Sim.ClockStopped && !(s.Decided && !s.VictoryShown))
        {
            int outcomes = s.Outcomes.Count, messages = s.Messages.Count;
            var to = s.Now.AddSeconds(FastForward.StepSeconds); if (run.Target == FastForwardTarget.Date && run.Until is DateTime until) { if (s.Now >= until) break; if (to > until) to = until; }
            Sim.Advance(to); times.Add(to);
            // Where the fast-forward may want to stop: it looks before the next minute.
            if (s.Outcomes.Count > outcomes || s.WarWill.PauseNow || s.Decided || s.Messages.Count < messages) break;
            bool news = false; for (int i = messages; i < s.Messages.Count && !news; i++) news = s.Messages[i].Stop != FastForwardStop.None && s.IsPlayerSide(s.Messages[i].SideId);
            if (news || Time.realtimeSinceStartup > end) break;
        }
        return times;
    }

    public void StopFast(string name) { if (!Fast) return; CoopGame.Say(name + " stopped the fast-forward."); FastForwarding.Stop(); }

    public void Changed()
    {
        var c = Sim.State.Command; if (c != null) { c._byId = null; c._stamped = false; if (c.Staff != null) c.Staff._byId = null; }
        if (Sim.State.EnemyCommand?.Staff != null) Sim.State.EnemyCommand.Staff._byId = null;
        Sim._views.Clear();
    }

    public void Seat(IReadOnlyList<int> players) => Theaters.Seat(Sim.State, players);

    public void Keep()
    {
        try { File.WriteAllText(Path.Combine(Application.persistentDataPath, "pacific2027-coop-" + (CoopGame.Session.IsHost ? "host" : "guest") + ".json"), Save()); }
        catch (Exception ex) { Log("Co-op: the differing campaign was not kept: " + ex.Message); }
    }

    public void Say(string text) => CoopGame.Say(text);
    public void Asked(string name) => CoopGame.Asked(name);
    public void Log(string text) => Plugin.Log.LogInfo(text);

    // ---------------- options that change what happens in the campaign come from the host ----------------

    private static IEnumerable<(string Name, ConfigEntryBase Entry)> Options() => typeof(Settings).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
        .Where(f => typeof(ConfigEntryBase).IsAssignableFrom(f.FieldType)).Select(f => (f.Name, (ConfigEntryBase)f.GetValue(null))).Where(o => o.Item2 != null && !o.Name.StartsWith("Show", StringComparison.Ordinal));

    private readonly Dictionary<ConfigEntryBase, object> _own = new Dictionary<ConfigEntryBase, object>(); private Func<bool> _ownFriendly;

    private static string Shared() => string.Join("\t", Options().Select(o => o.Name + "=" + o.Entry.GetSerializedValue().Replace("\t", " ").Replace("\n", " ")).Append("core.FriendlyAiOff=" + BattleSides.FriendlyAiOff));

    private void Take(string shared)
    {
        Release();
        var host = shared.Split('\t').Select(x => x.Split(new[] { '=' }, 2)).Where(x => x.Length == 2).ToDictionary(x => x[0], x => x[1]);
        foreach (var (name, entry) in Options())
        {
            if (!host.TryGetValue(name, out var v) || v == entry.GetSerializedValue()) continue;
            var file = entry.ConfigFile; bool save = file.SaveOnConfigSet; file.SaveOnConfigSet = false;
            try { _own[entry] = entry.BoxedValue; entry.SetSerializedValue(v); Log("Co-op: " + name + " is " + v + ", as at the host."); } finally { file.SaveOnConfigSet = save; }
        }
        bool off = host.TryGetValue("core.FriendlyAiOff", out var f) && f == "True";
        _ownFriendly = BattleSides.FriendlyAiDisabled; BattleSides.FriendlyAiDisabled = () => off;
    }

    /// <summary>The player's own options again.</summary>
    internal void Release()
    {
        foreach (var o in _own) { var file = o.Key.ConfigFile; bool save = file.SaveOnConfigSet; file.SaveOnConfigSet = false; try { o.Key.BoxedValue = o.Value; } finally { file.SaveOnConfigSet = save; } }
        _own.Clear();
        if (_ownFriendly != null) { BattleSides.FriendlyAiDisabled = _ownFriendly; _ownFriendly = null; }
    }
}

internal static class CoopPatches
{
    /// <summary>In co-op the clock only asks for time; the session decides when all step together.</summary>
    [HarmonyPatch(typeof(CampaignSim), nameof(CampaignSim.Run))]
    internal static class RunPatch
    {
        static bool Prefix(CampaignSim __instance, double seconds, ref int __result)
        {
            if (!CoopGame.Playing || !ReferenceEquals(__instance, CampaignSession.Sim)) return true;
            if (Officers.Waiting(__instance.State).Count == 0) CoopGame.Session.Wants(seconds);
            __result = 0;
            return false;
        }
    }

    /// <summary>The host keeps the saves. A guest's would push out saves of their own campaign.</summary>
    [HarmonyPatch(typeof(Saves), nameof(Saves.Save))]
    internal static class SavePatch
    {
        static bool Prefix(bool autosave, ref string __result)
        {
            if (!CoopGame.AsGuest) return true;
            __result = autosave ? null : "In co-op the host saves the campaign.";
            return false;
        }
    }

    /// <summary>
    /// A guest's Fight button asks the host. It is stopped before the campaign prepares anything: later on its windows are closed, the battle is
    /// written into the campaign and the map counts as being left.
    /// </summary>
    [HarmonyPatch(typeof(DynamicCampaignMod.UI.CampaignUI), "PlayBattle")]
    internal static class FightPatch
    {
        static bool Prefix(BattlePlan plan)
        {
            if (!CoopGame.AsGuest) return true;
            CampaignSession.Sim?.Battles.PutBackStoodDown(plan);
            CoopGame.Say(CoopGame.Session.AskForBattle() ? "You asked the host to start the battle. You are taken along with your ships." : "The host starts the battles. Try again when the campaign runs.");
            return false;
        }
    }

    [HarmonyPatch(typeof(BattleSession), nameof(BattleSession.Launch))]
    internal static class BattlePatch
    {
        static bool Prefix()
        {
            if (CoopGame.AsGuest) return false;
            if (CoopGame.Playing) CoopGame.Session.HandOverAgain();
            return true;
        }
    }

    [HarmonyPatch(typeof(FastForwarding), nameof(FastForwarding.Start))]
    internal static class FastForwardPatch
    {
        static bool Prefix(ref string __result)
        {
            if (!CoopGame.AsGuest && (!CoopGame.Playing || CoopGame.Session.Now == CoopSession.Stage.Running)) return true;
            __result = CoopGame.AsGuest ? "In co-op the host starts a fast-forward. You can stop it at any time." : "Wait until the other player has the campaign.";
            return false;
        }
    }

    /// <summary>In co-op a fast-forward asks for turns instead of running by itself.</summary>
    [HarmonyPatch(typeof(FastForwarding), nameof(FastForwarding.Frame))]
    internal static class FastForwardFramePatch
    {
        static bool Prefix()
        {
            if (!CoopGame.Playing || FastForwarding.Run == null) return true;
            if (Officers.Waiting(CampaignSession.Sim?.State).Count > 0) return false;
            if (FastForwarding.Run.Running) CoopGame.Session.Wants(FastForward.StepSeconds); else FastForwarding.Finish();
            return false;
        }
    }
}
