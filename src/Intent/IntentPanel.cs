using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.AirBase;
using DynamicCampaignMod.UI.Base;
using DynamicCampaignMod.UI.Mission;
using DynamicCampaignMod.UI.Strategy;
using HarmonyLib;
using Noesis;
using Pacific2027.Missiles;
using Pacific2027.State;

namespace Pacific2027.Intent;

/// <summary>
/// "COMMANDER'S INTENT" section in the Admiralty window's Command tab, laid out like the core's mission panel:
/// pick the objective (enemy bases, nearest first), the aim, acceptable losses and the time allowed, read the
/// preview (distance, known defences, missiles in reach), then Issue. The commander answers with a plan.
/// </summary>
public sealed class IntentViewModel : UiBase
{
    internal static readonly List<WeakReference<IntentViewModel>> Live = new List<WeakReference<IntentViewModel>>();

    internal FrameworkElement Host;
    /// <summary>The commander, when the panel is shown outside their own screen (the Staff window's order box).</summary>
    internal int FixedNodeId = -1;
    /// <summary>On the base screen: 1 = shown when the base has one commander, 2 = when port and airfield have one each.</summary>
    internal int BaseCommanders;
    private int _nodeId = -1;
    private List<BaseDefinition> _targets = new List<BaseDefinition>();

    public ObservableCollection<string> Targets { get; } = new ObservableCollection<string>();
    public ObservableCollection<string> AimChoices { get; } = new ObservableCollection<string>(Intents.AimNames);
    public ObservableCollection<string> ScopeChoices { get; } = new ObservableCollection<string>(new[] { "Strike one place", "Strike a class of targets in a region", "A staff task (sea area, defence, supply, production)", "Defend one of our places" });

    // Defensive choices: one of our places and what to do for it.
    internal static readonly string[] DefendAims = { "ProtectBase", "AirPatrols", "Protect", "Supply", "HuntSubs", "CloseArea" };
    public ObservableCollection<string> DefendAimChoices { get; } = new ObservableCollection<string>(new[]
    {
        "Defend it (fighters on CAP, intercept every raid, naval guard)",
        "Standing air patrols only (choose which below)",
        "Defend every base of ours in its area",
        "Keep it and its area supplied (priority, airlifts, convoys)",
        "Hunt submarines in the waters off it",
        "Close the waters off it to enemy ships",
    });
    public ObservableCollection<string> DefendPlaces { get; } = new ObservableCollection<string>();
    private List<BaseDefinition> _ownPlaces = new List<BaseDefinition>();
    /// <summary>Whole areas (Japan, Taiwan...), listed before the single places for commanders of more than one base.</summary>
    private List<Areas.Area> _ownAreas = new List<Areas.Area>();

    // Which standing patrols: these and no others.
    private static readonly (string Name, string Kinds)[] Patrols =
    {
        ("Fighter CAP only", "cap"), ("CAP and AEW", "cap,aew"), ("CAP and ASW", "cap,asw"), ("CAP and maritime search", "cap,search"),
        ("CAP, ASW and maritime search", "cap,asw,search"), ("All: CAP, ASW, maritime search and AEW", "cap,asw,search,aew"),
    };
    public ObservableCollection<string> PatrolChoices { get; } = new ObservableCollection<string>(Patrols.Select(p => p.Name));
    private int _patrol;
    public int SelectedPatrol { get => _patrol; set { if (Set(ref _patrol, value)) UpdatePreview(); } }
    private (string Name, string Kinds) PatrolPicked => Patrols[Math.Max(0, Math.Min(Patrols.Length - 1, _patrol))];
    private Visibility _patrolVisible = Visibility.Collapsed;
    public Visibility PatrolVisibility { get => _patrolVisible; set => Set(ref _patrolVisible, value); }
    private void UpdatePatrol() => PatrolVisibility = Defend && DefendAims[Math.Max(0, _defendAim)] == "AirPatrols" || StaffTask && Staff.StaffIntents.Aims[Math.Max(0, _staff)].StartsWith("AirPatrols") ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Our air bases under this commander that an order for the area reaches.</summary>
    private int FieldsIn(CampaignState state, string areaId)
    {
        var node = Node(state); var probe = new CommanderIntent { ScopeAreaId = areaId };
        return node == null ? 0 : Staff.StandingAir.Fields(state, node, state.PlayerSideId).Count(f => Staff.StandingAir.InScope(probe, state.Position(f)));
    }
    private int _defendPlace, _defendAim;
    public int SelectedDefendPlace { get => _defendPlace; set { if (Set(ref _defendPlace, value)) UpdatePreview(); } }
    public int SelectedDefendAim { get => _defendAim; set { if (Set(ref _defendAim, value)) { UpdatePatrol(); UpdatePreview(); } } }
    private Visibility _defendVisible = Visibility.Collapsed;
    public Visibility DefendVisibility { get => _defendVisible; set => Set(ref _defendVisible, value); }
    private bool Defend => _scope == 3;
    public ObservableCollection<string> StaffChoices { get; } = new ObservableCollection<string>(Staff.StaffIntents.AimNames);
    public ObservableCollection<string> AreaChoices { get; } = new ObservableCollection<string>(Areas.All.Select(a => (a.Sea ? "Sea: " : "Land: ") + a.Name).Concat(new[] { "Everywhere (supply, production, air patrols)" }));
    private int _staff, _areaPick;
    public int SelectedStaff { get => _staff; set { if (Set(ref _staff, value)) { if (Staff.StaffIntents.Aims[Math.Max(0, value)] == "AirPatrolsAll") SelectedArea = AreaChoices.Count - 1; UpdatePatrol(); UpdatePreview(); } } }
    public int SelectedArea { get => _areaPick; set { if (Set(ref _areaPick, value)) UpdatePreview(); } }
    private Visibility _staffVisible = Visibility.Collapsed;
    public Visibility StaffVisibility { get => _staffVisible; set => Set(ref _staffVisible, value); }
    private bool StaffTask => _scope == 2;
    private string AreaIdPicked => _areaPick >= 0 && _areaPick < Areas.All.Length ? Areas.All[_areaPick].Id : null;
    public ObservableCollection<string> ClassChoices { get; } = new ObservableCollection<string>(AreaIntents.ClassNames);
    public ObservableCollection<string> RegionChoices { get; } = new ObservableCollection<string>(AreaIntents.RegionNames);
    public ObservableCollection<string> MeansChoices { get; } = new ObservableCollection<string>(AreaIntents.MeansNames);

    // Launchers: which missile type, and how many missiles at each brigade as it is spotted.
    internal static readonly (string Name, int Min, int Max)[] Salvos =
    {
        ("Those located now, 8 missiles at a time", 0, 0),
        ("Standing order: 8 to 24 missiles at each one spotted", 8, 24),
        ("Standing order: 24 to 48 missiles at each one spotted", 24, 48),
        ("Standing order: 48 to 96 missiles at each one spotted", 48, 96),
    };
    public ObservableCollection<string> LauncherChoices { get; } = new ObservableCollection<string>();
    public ObservableCollection<string> SalvoChoices { get; } = new ObservableCollection<string>(Salvos.Select(s => s.Name));
    private int _launcher, _salvo;
    public int SelectedLauncher { get => _launcher; set { if (Set(ref _launcher, value)) UpdatePreview(); } }
    public int SelectedSalvo { get => _salvo; set { if (Set(ref _salvo, value)) UpdatePreview(); } }
    private Visibility _launcherVisible = Visibility.Collapsed, _meansVisible = Visibility.Visible;
    public Visibility LauncherVisibility { get => _launcherVisible; set => Set(ref _launcherVisible, value); }
    public Visibility MeansVisibility { get => _meansVisible; set => Set(ref _meansVisible, value); }
    private bool Launchers => AreaIntents.Classes[Math.Max(0, _class)] == "Launchers";
    private string LauncherPicked => Launchers && _launcher > 0 && _launcher <= IntentParser.LauncherTypes.Length ? IntentParser.LauncherTypes[_launcher - 1] : null;
    private (string Name, int Min, int Max) SalvoPicked => Launchers ? Salvos[Math.Max(0, Math.Min(Salvos.Length - 1, _salvo))] : Salvos[0];

    private void UpdateLaunchers()
    {
        LauncherVisibility = Launchers ? Visibility.Visible : Visibility.Collapsed;
        MeansVisibility = Launchers ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The missile types the other side's brigades fire, for the list and for orders in plain words.</summary>
    private void ReadLauncherTypes(CampaignState state)
    {
        var data = MissileData.For(state.Definition.FilePath);
        var types = data == null ? new string[0] : IntentParser.Families(data.Battalions.Select(b => data.Pools.TryGetValue(b.Item1, out var p) ? p : null)
            .Where(p => p != null && p.Side != state.PlayerSideId).Select(p => p.Label));
        if (!types.SequenceEqual(IntentParser.LauncherTypes)) IntentParser.LauncherTypes = types;
        var names = new[] { "Any missile launchers" }.Concat(types.Select(t => t + " launchers")).ToList();
        if (names.SequenceEqual(LauncherChoices)) return;
        LauncherChoices.Clear();
        foreach (var n in names) LauncherChoices.Add(n);
        SelectedLauncher = 0;
    }

    private int _scope, _class, _region, _means;
    public int SelectedScope { get => _scope; set { if (Set(ref _scope, value)) { UpdateScope(); UpdatePreview(); } } }
    public int SelectedClass { get => _class; set { if (Set(ref _class, value)) { UpdateLaunchers(); UpdatePreview(); } } }
    public int SelectedRegion { get => _region; set { if (Set(ref _region, value)) UpdatePreview(); } }
    public int SelectedMeans { get => _means; set => Set(ref _means, value); }
    private Visibility _placeVisible = Visibility.Visible, _areaVisible = Visibility.Collapsed;
    public Visibility PlaceVisibility { get => _placeVisible; set => Set(ref _placeVisible, value); }
    public Visibility AreaVisibility { get => _areaVisible; set => Set(ref _areaVisible, value); }
    private bool Area => _scope == 1;

    private void UpdateScope()
    {
        PlaceVisibility = _scope == 0 ? Visibility.Visible : Visibility.Collapsed;
        AreaVisibility = Area ? Visibility.Visible : Visibility.Collapsed;
        StaffVisibility = StaffTask ? Visibility.Visible : Visibility.Collapsed;
        DefendVisibility = Defend ? Visibility.Visible : Visibility.Collapsed;
        UpdatePatrol();
    }

    /// <summary>What a defensive choice turns into: a staff aim, its area and its place.</summary>
    private (string Aim, string AreaId, BaseDefinition Place) DefendOrder(CampaignState state)
    {
        string aim = DefendAims[Math.Max(0, Math.Min(DefendAims.Length - 1, _defendAim))];
        if (_defendPlace >= 0 && _defendPlace < _ownAreas.Count)
        {
            var whole = _ownAreas[_defendPlace];
            if (aim == "HuntSubs" || aim == "CloseArea") return (aim, Areas.Nearest(whole.Centre, sea: true)?.Id, null);
            return (aim == "ProtectBase" ? "Protect" : aim == "AirPatrols" ? "AirPatrolsAll" : aim, whole.Id, null);
        }
        int own = _defendPlace - _ownAreas.Count;
        if (own < 0 || own >= _ownPlaces.Count) return (null, null, null);
        var place = _ownPlaces[own];
        var at = state.Position(place);
        var sea = Areas.Nearest(at, sea: true);
        var land = Areas.Nearest(at, sea: false);
        string areaId = aim == "Protect" || aim == "Supply" ? (land != null && Areas.Inside(land, at) ? land.Id : sea?.Id) : sea?.Id;
        return (aim, areaId, place);
    }

    private string DefendPreview(DynamicCampaignMod.Core.Sim.CampaignSim sim)
    {
        var state = sim.State;
        var (aim, areaId, place) = DefendOrder(state);
        var area = Areas.ById(areaId);
        if (place == null && area != null)
        {
            int held = state.Definition.bases.Count(b => state.OwnerOf(b.id) == state.PlayerSideId && Areas.Inside(area, state.Position(b)));
            switch (aim)
            {
                case "Protect": return $"All {held} places of ours in {area.Name} go to Defend: their fighters fly CAP and meet every raid, no strikes from them, and they may still fly their own ASW searches. For CAP and nothing else choose standing air patrols.";
                case "AirPatrolsAll": return $"{FieldsIn(state, areaId)} air bases of ours in {area.Name} under this command fly {PatrolPicked.Name}, relieved on station, and no other patrols.";
                case "Supply": return $"The logistics staff watches our {held} places in {area.Name}: priority raised, airlifts called and convoys bought when stocks run short.";
                case "HuntSubs": return $"Groups under this command hunt submarines in {area.Name}.";
                default: return $"Groups under this command patrol {area.Name} and engage anything entering it.";
            }
        }
        if (place == null) return "No place of ours to defend.";
        int fighters = state.Squadrons.Where(q => q.BaseId == place.id).Sum(q => q.Airframes.Count);
        int enemyNear = state.TaskForces.Count(t => t.AtSea && t.SideId != state.PlayerSideId && GeoPoint.DistanceNm(t.Position, state.Position(place)) <= 300);
        string facts = $"{place.name}: {fighters} aircraft based there; known enemy groups within 300 nm: {enemyNear}.";
        switch (aim)
        {
            case "ProtectBase": return facts + $"\n{place.name} goes to Defend: its fighters fly CAP and meet every raid, no strikes from it; the nearest free naval groups guard it; its missile batteries engage everything inbound.";
            case "AirPatrols": return place.kind != BaseKind.AirBase ? facts + "\nIt has no airfield: pick an air base for standing patrols."
                : facts + $"\n{place.name} flies {PatrolPicked.Name}, relieved on station, and no other patrols." + (PatrolPicked.Kinds.Contains("asw") || PatrolPicked.Kinds.Contains("search") ? $" ASW and searches fly over {area?.Name ?? "the nearest sea"}." : "");
            case "Protect": return facts + $"\nEvery base of ours in {area?.Name ?? "its area"} goes to Defend; naval groups guard those threatened from the sea.";
            case "Supply": return facts + $"\nThe logistics staff watches {area?.Name ?? "its area"}: priority raised, airlifts called and convoys bought when stocks run short.";
            case "HuntSubs": return facts + $"\nGroups under this command hunt submarines in {area?.Name ?? "the nearest sea"}.";
            default: return facts + $"\nGroups under this command patrol {area?.Name ?? "the nearest sea"} and engage anything entering it.";
        }
    }
    public ObservableCollection<string> LossChoices { get; } = new ObservableCollection<string>(Intents.Losses.Select(l => l + " losses acceptable"));
    public ObservableCollection<string> WindowChoices { get; } = new ObservableCollection<string>(Intents.WindowHours.Select(h => $"within {h} h"));

    private int _target, _aim, _loss = 1, _window = 1;
    public int SelectedTarget { get => _target; set { if (Set(ref _target, value)) UpdatePreview(); } }
    public int SelectedAim { get => _aim; set { if (Set(ref _aim, value)) UpdatePreview(); } }
    public int SelectedLoss { get => _loss; set => Set(ref _loss, value); }
    public int SelectedWindow { get => _window; set => Set(ref _window, value); }

    private string _status = "", _preview = "", _words = "";
    public string Status { get => _status; set => Set(ref _status, value); }
    public string Preview { get => _preview; set => Set(ref _preview, value); }
    public string Words { get => _words; set { if (Set(ref _words, value)) UpdateReadback(); } }
    private string _readback = "";
    public string Readback { get => _readback; set => Set(ref _readback, value); }
    private ParsedIntent _parsed;
    private List<ParsedIntent> _parsedAll = new List<ParsedIntent>();
    /// <summary>An area order's scope (from a right-click on the map or the Staff window's area list): only commands there take part.</summary>
    internal string ScopeAreaId;

    internal void Reread() => UpdateReadback();

    private void UpdateReadback()
    {
        var sim = CampaignSession.Sim;
        if (sim == null || string.IsNullOrWhiteSpace(_words)) { _parsed = null; Readback = ""; return; }
        var state = sim.State;
        ReadLauncherTypes(state);
        _ = Areas.All; // the parser reads this campaign's place names
        var places = state.Definition.bases.Where(b => state.OwnerOf(b.id) != null && state.OwnerOf(b.id) != state.PlayerSideId).Select(b => (b.id, b.name));
        var own = state.Definition.bases.Where(b => state.OwnerOf(b.id) == state.PlayerSideId).Select(b => (b.id, b.name));
        var node = Node(state);
        var here = node != null && !string.IsNullOrEmpty(node.BaseId) ? state.Base(node.BaseId) : null;
        var group = here == null && node != null ? state.TaskForces.FirstOrDefault(t => t.Id == node.MoverId && Staff.StandingAir.Carriers(t).Any()) : null;
        _parsedAll = group != null ? IntentParser.ParseMany(_words, places, own, "tf:" + group.Id, group.Name) : IntentParser.ParseMany(_words, places, own, here?.id, here?.name);
        foreach (var x in _parsedAll.Where(x => x.Ok && x.StaffAim == "AirPatrols" && x.PlaceId != null && state.Base(x.PlaceId) is BaseDefinition at && at.kind != BaseKind.AirBase))
            x.Problem = $"{x.PlaceName} has no airfield. Name an air base, or an area such as {Areas.At(state.Position(state.Base(x.PlaceId)))?.Name ?? "Japan"}.";
        _parsed = _parsedAll.FirstOrDefault();
        string scope = Areas.ById(ScopeAreaId) is Areas.Area sa ? $"For {sa.Name}: " : "";
        Readback = _parsedAll.Count <= 1 ? scope + IntentParser.Readback(_parsed)
            : scope + string.Join("\n", _parsedAll.Select((x, k) => $"{k + 1}. " + IntentParser.Readback(x)));
    }

    private Visibility _visible = Visibility.Collapsed, _cancelVisible = Visibility.Collapsed;
    public Visibility PanelVisibility { get => _visible; set => Set(ref _visible, value); }
    public Visibility CancelVisibility { get => _cancelVisible; set => Set(ref _cancelVisible, value); }
    private bool _replaceOwn;
    private Visibility _replaceVisible = Visibility.Collapsed;
    /// <summary>A theatre, fleet or sector order may replace the orders its commanders gave themselves or were given.</summary>
    public bool ReplaceOwn { get => _replaceOwn; set => Set(ref _replaceOwn, value); }
    public Visibility ReplaceVisibility { get => _replaceVisible; set => Set(ref _replaceVisible, value); }

    public ICommand IssueCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand JoinCommand { get; }
    public ICommand OpenBaseCommand { get; }
    public ICommand FoldCommand { get; }

    // In Air Ops the section starts folded to one line so the loadout list keeps its room; open, it scrolls in a set height.
    private bool _inAirOps, _open;
    private Visibility _headVisible = Visibility.Collapsed, _bodyVisible = Visibility.Visible;
    public Visibility HeadVisibility { get => _headVisible; set => Set(ref _headVisible, value); }
    public Visibility BodyVisibility { get => _bodyVisible; set => Set(ref _bodyVisible, value); }
    private double _bodyMax = 100000;
    public double BodyMaxHeight { get => _bodyMax; set => Set(ref _bodyMax, value); }
    private string _headText = "";
    public string HeadText { get => _headText; set => Set(ref _headText, value); }
    private string _foldText = "show";
    public string FoldText { get => _foldText; set => Set(ref _foldText, value); }

    private void ApplyFold()
    {
        HeadVisibility = _inAirOps ? Visibility.Visible : Visibility.Collapsed;
        BodyVisibility = !_inAirOps || _open ? Visibility.Visible : Visibility.Collapsed;
        BodyMaxHeight = _inAirOps ? 340 : 100000;
        FoldText = _open ? "hide" : "show";
    }

    // Joining another commander's active intent (one plan, carried out by all who hold it).
    public ObservableCollection<string> JoinChoices { get; } = new ObservableCollection<string>();
    private List<int> _joinIds = new List<int>();
    private int _join;
    public int SelectedJoin { get => _join; set => Set(ref _join, value); }
    private Visibility _joinVisible = Visibility.Collapsed;
    public Visibility JoinVisibility { get => _joinVisible; set => Set(ref _joinVisible, value); }
    private string _cancelText = "Cancel intent";
    public string CancelText { get => _cancelText; set => Set(ref _cancelText, value); }

    // The field commander's card, shown in Air Ops (the base screen has its own).
    private BaseCommandPanel _commander;
    private string _commanderField;
    public BaseCommandPanel Commander { get => _commander; set => Set(ref _commander, value); }
    private Visibility _commanderVisible = Visibility.Collapsed;
    public Visibility CommanderVisibility { get => _commanderVisible; set => Set(ref _commanderVisible, value); }

    public IntentViewModel()
    {
        IssueCommand = Command("Issue commander intent", Issue);
        CancelCommand = Command("Cancel commander intent", Cancel);
        JoinCommand = Command("Join commander intent", Join);
        FoldCommand = Command("Show or hide the commander and intent", () => { _open = !_open; ApplyFold(); });
        OpenBaseCommand = Command("Open the airfield's base screen", () =>
        {
            var sim = CampaignSession.Sim;
            var field = sim == null || _commanderField == null ? null : sim.State.Base(_commanderField);
            if (field == null) return;
            try { CampaignSession.UI?.OpenBase(field); } catch (Exception ex) { Plugin.Log.LogWarning("Open base screen: " + ex.Message); }
        });
        Live.Add(new WeakReference<IntentViewModel>(this));
    }

    private CommandNode Node(CampaignState state) => _nodeId < 0 ? null : state.Command.Node(_nodeId);

    public override void Refresh()
    {
        var sim = CampaignSession.Sim;
        if (sim == null || !Settings.CommanderIntent.Value) { PanelVisibility = Visibility.Collapsed; return; }
        int id = FixedNodeId >= 0 ? FixedNodeId : FindNodeId(Host);
        var state = sim.State;
        var node = id < 0 ? null : state.Command.Node(id);
        bool usable = node != null && node.Level != CommandLevel.TaskGroup;
        if (usable && node.Level == CommandLevel.Theatre && _scope == 0) { SelectedScope = 1; }
        PanelVisibility = usable ? Visibility.Visible : Visibility.Collapsed;
        RefreshCommander(sim);
        bool airOps = FixedNodeId < 0 && IsAirOps(Host);
        if (airOps != _inAirOps) { _inAirOps = airOps; ApplyFold(); }
        if (!usable) { _nodeId = -1; return; }
        if (id != _nodeId)
        {
            _nodeId = id;
            ReadLauncherTypes(state);
            RebuildTargets(state, node);
            // A base's own commander opens on defence; a task force on fleet tasks (a carrier or air-wing group on standing
            // air patrols); others keep what was picked.
            if (!string.IsNullOrEmpty(node.BaseId) && state.OwnerOf(node.BaseId) == state.PlayerSideId) SelectedScope = 3;
            else if (node.Level == CommandLevel.TaskForce)
            {
                var tf = state.TaskForces.FirstOrDefault(t => t.Id == node.MoverId);
                SelectedScope = 2;
                bool deck = tf != null && Staff.StandingAir.Carriers(tf).Any();
                SelectedStaff = Math.Max(0, Array.IndexOf(Staff.StaffIntents.Aims, deck ? "AirPatrols" : "Protect"));
            }
        }

        var addon = AddonState.For(state);
        ReplaceVisibility = node.Level == CommandLevel.TaskForce || !string.IsNullOrEmpty(node.BaseId) ? Visibility.Collapsed : Visibility.Visible;
        var active = Intents.ActiveFor(addon, _nodeId);
        CancelVisibility = active != null ? Visibility.Visible : Visibility.Collapsed;
        CancelText = active != null && active.NodeId != _nodeId ? "Leave this intent" : "Cancel intent";
        var above = Chain.Inherited(state, addon, node);
        string AboveLine(CommanderIntent x) =>
            $"From {Intents.WhoIs(state, x.NodeId)}: {Intents.Describe(x)} ({Math.Max(0, x.DeadlineHour - MissileWar.Hour(state)):0} h left)";
        if (active == null && above.Count > 0)
        {
            Status = "Following orders from above (an order you give here adds to them and takes priority where they conflict):\n"
                     + string.Join("\n", above.Select(AboveLine)) + "\n" + Steering(state, node);
        }
        else if (active == null)
        {
            var last = addon.Intents.LastOrDefault(i => i.HeldBy(_nodeId) && i.Status != "Active");
            Status = "No intent given. " + Steering(state, node)
                     + (last == null ? "" : $"\nLast intent ({last.Status.ToLowerInvariant()}): {Intents.Describe(last)}. {last.Note}.");
        }
        else
        {
            double left = Math.Max(0, active.DeadlineHour - MissileWar.Hour(state));
            string with = active.NodeId != _nodeId ? $"With {active.CommanderName}: "
                : active.Members.Count > 0 ? $"Shared with {string.Join(", ", active.Members.Select(m => Intents.WhoIs(state, m)))}. " : "";
            Status = with + $"{Intents.Describe(active)}; {left:0} h left.\n" + string.Join("\n", active.Plan)
                     + (active.Log.Count > 0 ? "\nLatest: " + active.Log.Last() : "");
            var others = addon.Intents.Where(x => x != active && x.Status == "Active" && x.HeldBy(_nodeId)).ToList();
            if (others.Count > 0)
                Status += "\nAlso in force: " + string.Join("; ", others.Select(x => $"{Intents.Describe(x)} ({Math.Max(0, x.DeadlineHour - MissileWar.Hour(state)):0} h left)"))
                          + ". Cancelling here cancels the first; a new order replaces them all, except a standing order against launchers.";
            if (above.Count > 0)
                Status += "\nAlso from above (this commander's own order takes priority where they conflict):\n" + string.Join("\n", above.Select(AboveLine));
        }
        RefreshJoin(state, addon, active);
        string who;
        try { who = DynamicCampaignMod.Core.Sim.Commanders.Who(state, node); } catch { who = node.Commander; }
        HeadText = $"COMMANDER & INTENT  ·  {who}  ·  " + (active != null ? Intents.Describe(active) + (above.Count > 0 ? $"  (+{above.Count} from above)" : "")
                      : above.Count > 0 ? "from " + Intents.WhoIs(state, above[0].NodeId) + ": " + Intents.Describe(above[0]) + (above.Count > 1 ? $"  (+{above.Count - 1})" : "")
                      : "no intent");
    }

    /// <summary>The steering the commander follows with no intent: stance and priorities, and whether you or they set them.</summary>
    private static string Steering(CampaignState state, CommandNode node)
    {
        var st = node.Steering;
        bool yours(string key) => node.Locked != null && node.Locked.Contains(key);
        string stance = st.Stance switch { Stance.Attack => "Attack (strikes and hunts)", Stance.Defend => "Defend (CAP and intercepts, no strikes)", _ => "Hold (patrols and opportunity strikes)" };
        string prios = st.Priorities == null || st.Priorities.Count == 0 ? "as their superior sets"
            : string.Join(" > ", st.Priorities.Select(p => p switch { CommandPriority.Lanes => "sea lanes", CommandPriority.Submarines => "submarines", CommandPriority.Surface => "surface groups", _ => "bases" }));
        return $"This commander follows stance {stance}{(yours("stance") ? ", set by you" : ", their own choice")}; priorities: {prios}{(yours("priorities") ? " (set by you)" : "")}.";
    }

    private void RefreshJoin(CampaignState state, AddonState addon, CommanderIntent active)
    {
        var open = active != null ? new List<CommanderIntent>()
            : addon.Intents.Where(i => i.Status == "Active" && i.SideId == state.PlayerSideId && !i.HeldBy(_nodeId) && i.Aim != "AirPatrols" && i.Aim != "AirPatrolsAll" && i.Aim != "Production").ToList();
        var ids = open.Select(i => i.Id).ToList();
        if (!ids.SequenceEqual(_joinIds))
        {
            _joinIds = ids;
            JoinChoices.Clear();
            foreach (var i in open) JoinChoices.Add($"Join {i.CommanderName}: {Intents.Describe(i)}");
            SelectedJoin = 0;
        }
        JoinVisibility = open.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Join()
    {
        var sim = CampaignSession.Sim;
        var node = sim == null ? null : Node(sim.State);
        if (node == null || _join < 0 || _join >= _joinIds.Count) return;
        var i = AddonState.For(sim.State).Intents.FirstOrDefault(x => x.Id == _joinIds[_join]);
        if (i == null) return;
        string refused = Intents.Join(sim, i, node);
        if (refused != null) Readback = refused;
        Refresh();
    }

    /// <summary>In Air Ops, the field commander's card (portrait, rank, traits, doing now, relieve), as on the base screen.</summary>
    private void RefreshCommander(DynamicCampaignMod.Core.Sim.CampaignSim sim)
    {
        var field = FindAirOpsField(Host);
        if (field == null) { CommanderVisibility = Visibility.Collapsed; return; }
        if (_commander == null || _commanderField != field.id)
        {
            _commanderField = field.id;
            Commander = new BaseCommandPanel(sim, field, AdmiraltyPictures.Game);
        }
        try { _commander.Refresh(steering: true, supply: true); } catch (Exception ex) { Plugin.Log.LogWarning("Air Ops commander: " + ex.Message); }
        CommanderVisibility = Visibility.Visible;
    }

    private static bool IsAirOps(FrameworkElement from)
    {
        for (var e = from; e != null; e = (e.Parent as FrameworkElement) ?? (VisualTreeHelper.GetParent(e) as FrameworkElement))
        {
            if (e.DataContext is AirOpsViewModel || e.DataContext is StripWindowViewModel w && w.Body is AirOpsViewModel) return true;
            if (e.DataContext is BaseScreenViewModel || e.DataContext is MissionPanelViewModel) return false;
        }
        return false;
    }

    private static BaseDefinition FindAirOpsField(FrameworkElement from)
    {
        for (var e = from; e != null; e = (e.Parent as FrameworkElement) ?? (VisualTreeHelper.GetParent(e) as FrameworkElement))
        {
            switch (e.DataContext)
            {
                case AirOpsViewModel o when o.Field != null: return o.Field;
                case StripWindowViewModel w when w.Body is AirOpsViewModel o2 && o2.Field != null: return o2.Field;
                case BaseScreenViewModel _: return null;
            }
        }
        return null;
    }

    private void RebuildTargets(CampaignState state, CommandNode node)
    {
        var from = Position(state, node);
        _targets = state.Definition.bases
            .Where(b => state.OwnerOf(b.id) != null && state.OwnerOf(b.id) != state.PlayerSideId)
            .OrderBy(b => from.HasValue ? GeoPoint.DistanceNm(from.Value, state.Position(b)) : 0).ThenBy(b => b.name)
            .ToList();
        Targets.Clear();
        foreach (var b in _targets)
            Targets.Add(from.HasValue ? $"{b.name} ({Kind(b)}) · {GeoPoint.DistanceNm(from.Value, state.Position(b)):0} nm" : $"{b.name} ({Kind(b)})");
        SelectedTarget = 0;

        var home = !string.IsNullOrEmpty(node.BaseId) ? state.Base(node.BaseId) : null;
        _ownPlaces = state.Definition.bases
            .Where(b => state.OwnerOf(b.id) == state.PlayerSideId)
            .OrderBy(b => home != null && b.id == home.id ? 0 : 1)
            .ThenBy(b => from.HasValue ? GeoPoint.DistanceNm(from.Value, state.Position(b)) : 0).ThenBy(b => b.name)
            .ToList();
        _ownAreas = home != null || node.Level == CommandLevel.TaskForce ? new List<Areas.Area>()
            : Areas.All.Where(a => !a.Sea && _ownPlaces.Any(b => Areas.Inside(a, state.Position(b)))).OrderBy(a => a.Exact ? 0 : 1).ToList();
        DefendPlaces.Clear();
        foreach (var a in _ownAreas) DefendPlaces.Add($"All of {a.Name} ({_ownPlaces.Count(b => Areas.Inside(a, state.Position(b)))} places)");
        foreach (var b in _ownPlaces)
            DefendPlaces.Add(home != null && b.id == home.id ? $"{b.name} (this base)"
                : from.HasValue ? $"{b.name} ({Kind(b)}) · {GeoPoint.DistanceNm(from.Value, state.Position(b)):0} nm" : $"{b.name} ({Kind(b)})");
        SelectedDefendPlace = 0;
        UpdatePreview();
    }

    private static string Kind(BaseDefinition b) => b.kind == BaseKind.AirBase ? (string.IsNullOrEmpty(b.port) ? "airfield" : "port and airfield")
        : b.kind == BaseKind.NavalBase ? "naval base" : "port";

    private static GeoPoint? Position(CampaignState state, CommandNode node)
    {
        if (!string.IsNullOrEmpty(node.BaseId) && state.Base(node.BaseId) != null) return state.Position(state.Base(node.BaseId));
        var tf = state.TaskForces.FirstOrDefault(t => t.Id == node.MoverId);
        if (tf != null) return tf.AtSea ? tf.Position : state.Position(state.Base(tf.PortId));
        foreach (var child in state.Command.Children(node))
        {
            var p = Position(state, child);
            if (p.HasValue) return p;
        }
        return null;
    }

    private void UpdatePreview()
    {
        var sim = CampaignSession.Sim;
        if (sim != null && Area) { Preview = AreaPreview(sim); return; }
        if (sim != null && StaffTask) { Preview = StaffPreview(sim); return; }
        if (sim != null && Defend) { Preview = DefendPreview(sim); return; }
        if (sim == null || _target < 0 || _target >= _targets.Count) { Preview = ""; return; }
        var state = sim.State;
        var b = _targets[_target];
        var addon = AddonState.For(state);
        var lines = new List<string>();
        var batteries = addon.Batteries.Where(x => !x.Destroyed && x.BaseId == b.id).GroupBy(x => x.Unit).Select(g => $"{g.Count()} × {Pretty(g.Key)}").ToList();
        lines.Add("Missile defences: " + (batteries.Count == 0 ? "none known" : string.Join(", ", batteries)));
        int ships = state.TaskForces.Where(t => t.PortId == b.id).Sum(t => t.Ships.Count);
        int aircraft = state.Squadrons.Where(q => q.BaseId == b.id).Sum(q => q.Airframes.Count);
        lines.Add($"Last known: {aircraft} aircraft, {ships} ships in port");
        var data = MissileData.For(state.Definition.FilePath);
        if (data != null)
        {
            var target = MissileWar.G(state.Position(b));
            var inReach = data.Pools.Values.Where(p => p.Side == state.PlayerSideId)
                .Select(p => (p, n: addon.Brigades.Where(x => !x.Destroyed && x.Side == p.Side && Geo.Nm(new Geo(x.Lat, x.Lon), target) <= p.RangeNm)
                    .Sum(x => x.Stock.TryGetValue(p.Id, out var r) ? r : 0)))
                .Where(x => x.n > 0).Select(x => $"{x.n} × {x.p.Label}").ToList();
            lines.Add("Our missiles in reach: " + (inReach.Count == 0 ? "none" : string.Join(", ", inReach)));
        }
        Preview = string.Join("\n", lines);
    }

    private string StaffPreview(DynamicCampaignMod.Core.Sim.CampaignSim sim)
    {
        var state = sim.State;
        string aim = Staff.StaffIntents.Aims[Math.Max(0, _staff)];
        var area = Areas.ById(AreaIdPicked);
        if (aim == "AirPatrolsAll")
        {
            var n3 = Node(state);
            string scope = AreaIdPicked ?? ScopeAreaId;
            return $"Every air base of ours under this command{(Areas.ById(scope) is Areas.Area sa ? " in " + sa.Name : "")} ({(n3 == null ? 0 : FieldsIn(state, scope))}) flies {PatrolPicked.Name}, relieved on station, and no other patrols. Type e.g. \"all air bases keep CAP and ASW out to 180 nm\" to choose the stations and range.";
        }
        if (aim == "AirPatrols")
        {
            var n2 = Node(state);
            var ab = n2 != null && !string.IsNullOrEmpty(n2.BaseId) ? state.Base(n2.BaseId) : null;
            var cg = ab == null && n2 != null ? state.TaskForces.FirstOrDefault(t => t.Id == n2.MoverId && Staff.StandingAir.Carriers(t).Any()) : null;
            if (cg != null) return $"{cg.Name}'s carrier flies {PatrolPicked.Name}, the CAP kept over the group as it moves, each relieved on station, and no other patrols.";
            return ab == null ? "Open the airfield's Air Ops or a carrier group's mission panel to set standing patrols, or type e.g. \"keep CAP and ASW patrols up from Kadena\"."
                : $"{ab.name} flies {PatrolPicked.Name}, relieved on station, and no other patrols. ASW and searches go to the sea area you pick (or toward the nearest enemy base).";
        }
        if (aim == "ProtectBase")
        {
            var n = Node(state);
            var hb = n != null && !string.IsNullOrEmpty(n.BaseId) ? state.Base(n.BaseId) : null;
            return hb == null ? "Open the base's own screen (or Air Ops) to defend it, or type e.g. \"defend White Beach\"."
                : $"{hb.name} goes to Defend (CAP and intercepts, no strikes), and the nearest free naval groups guard it.";
        }
        if (aim == "Production") return "The munitions board raises or cuts each missile and interceptor line by days of cover, and makes emergency buys when one runs short (paid from your points).";
        if (Staff.StaffIntents.SeaAim(aim) && (area == null || !area.Sea)) return "Pick a sea area for this task.";
        if (aim == "Supply")
        {
            var bases = state.Definition.bases.Where(b => state.OwnerOf(b.id) == state.PlayerSideId && (area == null || Areas.Inside(area, state.Position(b)))).ToList();
            int shortNow = bases.Count(b => sim.Supply.WeaponShort(b));
            return $"Our places in it: {bases.Count}; short of weapons or fuel now: {shortNow}. The logistics staff raises their supply priority and calls airlifts until stocks recover.";
        }
        if (area == null) return "Pick an area.";
        int enemy = state.TaskForces.Count(t => t.AtSea && t.SideId != state.PlayerSideId && Areas.Inside(area, t.Position));
        int ours = state.TaskForces.Count(t => t.AtSea && t.SideId == state.PlayerSideId && Areas.Inside(area, t.Position));
        return $"{area.Name}: our groups at sea there {ours}, known enemy groups {enemy}. The commander steers the groups under them; the previous steering comes back when the intent ends.";
    }

    private string AreaPreview(DynamicCampaignMod.Core.Sim.CampaignSim sim)
    {
        var addon = AddonState.For(sim.State);
        var probe = new CommanderIntent { CoopFor = Coop.Theaters.Tag(sim.State), SideId = sim.State.PlayerSideId, TargetClass = AreaIntents.Classes[Math.Max(0, _class)], Region = AreaIntents.Regions[Math.Max(0, _region)],
            LauncherType = LauncherPicked, SalvoMin = SalvoPicked.Min, SalvoMax = SalvoPicked.Max };
        var found = AreaIntents.Find(sim, addon, probe);
        if (probe.IsHunt)
            return $"Located now: {(found.Count == 0 ? "none" : string.Join(", ", found.Take(8).Select(id => AreaIntents.TargetName(sim, addon, id))) + (found.Count > 8 ? ", ..." : ""))}."
                   + $"\nEach brigade spotted gets one salvo of {probe.SalvoMin} to {probe.SalvoMax} missiles, about four per launcher, and another if it is found at a new site. No fire if fewer than {probe.SalvoMin} can arrive before it moves."
                   + "\nIt stands for 30 days beside this commander's other orders, and replaces the automatic return fire at these launchers. It does not spare the national reserves.";
        if (found.Count == 0) return "Known targets: none yet. The staff will add them as satellites and patrols find them.";
        return $"Known targets: {found.Count} — " + string.Join(", ", found.Take(8).Select(id => AreaIntents.TargetName(sim, addon, id))) + (found.Count > 8 ? ", ..." : "")
               + "\nThe staff spreads missiles across them and hands them to the bases and carriers under this command for air raids.";
    }

    internal static string Pretty(string unit) => unit.Replace("_sam_site", "").Replace("usa_", "").Replace("pla_", "").Replace("wp_", "")
        .Replace("_small", "").Replace("_morden", "B").Replace("_", " ").ToUpperInvariant();

    /// <summary>Enter in the order box gives the order (Shift+Enter does nothing special).</summary>
    internal static void EnterIssues(FrameworkElement panel, IntentViewModel vm)
    {
        if (panel?.FindName("P27Words") is TextBox box)
            box.KeyDown += (_, e) =>
            {
                if ((e.Key == Key.Return || e.Key == Key.Enter) && vm.IssueCommand.CanExecute(null)) { vm.IssueCommand.Execute(null); e.Handled = true; }
            };
    }

    private void Issue()
    {
        var sim = CampaignSession.Sim;
        var node = sim == null ? null : Node(sim.State);
        if (node == null) return;
        int before = AddonState.For(sim.State).Intents.Count;
        IssueOrder(sim, node);
        // Ticked: the commanders under this one (in the order's area) drop their own orders and follow the new one.
        if (_replaceOwn && ReplaceVisibility == Visibility.Visible && AddonState.For(sim.State).Intents.Count > before)
        {
            var state = sim.State; var tree = state.Command;
            var area = Areas.ById(ScopeAreaId);
            foreach (var x in AddonState.For(state).Intents.Where(x => x.Status == "Active" && x.SideId == state.PlayerSideId
                         && x.Aim != "Production" && x.Aim != "Supply" && tree.Node(x.NodeId) is CommandNode h && Chain.Above(tree, node, h)
                         && (area == null || Chain.PositionOf(state, h) is DynamicCampaignMod.Core.Geo.GeoPoint at && Areas.Near(area, at, 120))).ToList())
                Intents.Cancel(sim, x);
            ReplaceOwn = false;
            Refresh();
        }
    }

    private void IssueOrder(DynamicCampaignMod.Core.Sim.CampaignSim sim, CommandNode node)
    {
        if (!string.IsNullOrWhiteSpace(_words))
        {
            // An order typed in plain words takes precedence over the choices below it.
            UpdateReadback();
            if (_parsedAll.Count == 0 || _parsedAll.Any(x => !x.Ok)) return;
            // Several parts of one order stand together as intents of the same commander (a new order replaces them all).
            bool first = true;
            foreach (var p in _parsedAll)
            {
                bool along = !first;
                first = false;
                if (p.Kind == "place") Intents.Issue(sim, node, p.Aim, sim.State.Base(p.PlaceId), p.Losses, p.Hours, _words, along);
                else if (p.Kind == "area") Intents.IssueArea(sim, node, p.TargetClass, p.Region, p.Means, p.Losses, p.Hours, along, p.LauncherType, p.SalvoMin, p.SalvoMax);
                else Staff.StaffIntents.Issue(sim, node, p.StaffAim, p.AreaId, p.Losses, p.Hours, p.PlaceId, p.PatrolKinds, p.RangeNm, p.ScopeId ?? ScopeAreaId, p.InsideCover, along, p.PreferAircraft, p.AlertCount, p.AswRangeNm, p.AswCoastalOnly);
            }
            Words = "";
            Refresh();
            return;
        }
        if (Defend)
        {
            var (aim, areaId, place) = DefendOrder(sim.State);
            if (aim == null || place == null && areaId == null) return;
            if (aim == "AirPatrols" && place.kind != BaseKind.AirBase) { Readback = $"{place.name} has no airfield: pick an air base or a whole area."; return; }
            bool patrols = aim == "AirPatrols" || aim == "AirPatrolsAll", every = aim == "AirPatrolsAll";
            Staff.StaffIntents.Issue(sim, node, aim, every ? null : areaId, Intents.Losses[Math.Max(0, _loss)], Intents.WindowHours[Math.Max(0, _window)], place?.id,
                patrols ? PatrolPicked.Kinds : null, scopeAreaId: every ? areaId : ScopeAreaId, insideCover: every, aswCoastalOnly: every);
            Refresh();
            return;
        }
        if (StaffTask)
        {
            string task = Staff.StaffIntents.Aims[Math.Max(0, _staff)]; bool all = task == "AirPatrolsAll";
            Staff.StaffIntents.Issue(sim, node, task, all ? null : AreaIdPicked, Intents.Losses[Math.Max(0, _loss)], Intents.WindowHours[Math.Max(0, _window)],
                kinds: task.StartsWith("AirPatrols") ? PatrolPicked.Kinds : null, scopeAreaId: all ? AreaIdPicked ?? ScopeAreaId : ScopeAreaId, insideCover: all, aswCoastalOnly: all);
            Refresh();
            return;
        }
        if (Area)
        {
            Intents.IssueArea(sim, node, AreaIntents.Classes[Math.Max(0, _class)], AreaIntents.Regions[Math.Max(0, _region)],
                AreaIntents.MeansChoices[Math.Max(0, _means)], Intents.Losses[Math.Max(0, _loss)],
                SalvoPicked.Max > 0 ? 24 * 30 : Intents.WindowHours[Math.Max(0, _window)], false, LauncherPicked, SalvoPicked.Min, SalvoPicked.Max);
            Refresh();
            return;
        }
        if (_target < 0 || _target >= _targets.Count) return;
        Intents.Issue(sim, node, Intents.Aims[Math.Max(0, _aim)], _targets[_target], Intents.Losses[Math.Max(0, _loss)],
            Intents.WindowHours[Math.Max(0, _window)], Words);
        Words = "";
        Refresh();
    }

    private void Cancel()
    {
        var sim = CampaignSession.Sim;
        if (sim == null) return;
        var active = Intents.ActiveFor(AddonState.For(sim.State), _nodeId);
        if (active != null && active.NodeId != _nodeId) { var n = Node(sim.State); if (n != null) Intents.Leave(sim, active, n); }
        else if (active != null) Intents.Cancel(sim, active);
        Refresh();
    }

    /// <summary>The commander this panel is about: the node selected in the Admiralty window, the task force of the
    /// mission panel, or the base of the base screen (whichever screen the panel sits in).</summary>
    private int FindNodeId(FrameworkElement from)
    {
        for (var e = from; e != null; e = (e.Parent as FrameworkElement) ?? (VisualTreeHelper.GetParent(e) as FrameworkElement))
        {
            switch (e.DataContext)
            {
                case AdmiraltyViewModel a: return a.Chosen1;
                case StripWindowViewModel w when w.Body is AdmiraltyViewModel b: return b.Chosen1;
                case StripWindowViewModel w when w.Body is BaseScreenViewModel s: return OfBase(s);
                case MissionPanelViewModel m: return m.Node?.Id ?? -1;
                case BaseScreenViewModel s: return OfBase(s);
                case BaseCommandPanel p: return p.Node?.Id ?? -1;
                case AirOpsViewModel o when o.Field != null: return CampaignSession.Sim?.State?.Command?.NodeOfBase(o.Field.id)?.Id ?? -1;
                case StripWindowViewModel w when w.Body is AirOpsViewModel o2 && o2.Field != null: return CampaignSession.Sim?.State?.Command?.NodeOfBase(o2.Field.id)?.Id ?? -1;
                // A carrier's (or amphibious ship's) Air Ops: the commander of its task force.
                case AirOpsViewModel og when og.Group != null: return CampaignSession.Sim?.State?.Command?.Nodes.FirstOrDefault(n => n.MoverId == og.Group.Id)?.Id ?? -1;
                case StripWindowViewModel w when w.Body is AirOpsViewModel og2 && og2.Group != null: return CampaignSession.Sim?.State?.Command?.Nodes.FirstOrDefault(n => n.MoverId == og2.Group.Id)?.Id ?? -1;
            }
        }
        return -1;
    }

    private int OfBase(BaseScreenViewModel s) =>
        BaseCommanders != 0 && BaseCommanders != (s.Second != null ? 2 : 1) ? -1 : s.FieldCommander?.Node?.Id ?? -1;

    internal static void RefreshAll()
    {
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            if (!Live[i].TryGetTarget(out var vm) || vm.Host == null) { Live.RemoveAt(i); continue; }
            try { vm.Refresh(); } catch (Exception ex) { Plugin.Log.LogWarning("Intent panel: " + ex.Message); }
        }
    }
}

internal static class IntentPanelPatches
{
    internal const string Markup = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
            x:Name=""P2027Intent"" Margin=""0,6,0,12"" Visibility=""{Binding PanelVisibility}"">
  <StackPanel.Resources>
    <Style x:Key=""P27IntentButton"" TargetType=""Button"">
      <Setter Property=""Foreground"" Value=""#FFE4E6E8""/>
      <Setter Property=""FontSize"" Value=""13""/>
      <Setter Property=""Focusable"" Value=""False""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""Back"" Background=""#FF353A41"" BorderBrush=""#FF4E555E"" BorderThickness=""1"" Padding=""12,4"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Back"" Property=""Background"" Value=""#FF4A525C""/><Setter TargetName=""Back"" Property=""BorderBrush"" Value=""#FFD9A441""/></Trigger>
              <Trigger Property=""IsPressed"" Value=""True""><Setter TargetName=""Back"" Property=""Background"" Value=""#FF5C6672""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </StackPanel.Resources>
  <Border Visibility=""{Binding HeadVisibility}"" Background=""#FF2C3137"" BorderBrush=""#FF4E555E"" BorderThickness=""1"" Padding=""8,4"" Margin=""0,0,0,4"">
    <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""Auto""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
      <TextBlock Text=""{Binding HeadText}"" FontSize=""12"" Foreground=""#FFE4E6E8"" VerticalAlignment=""Center"" TextTrimming=""CharacterEllipsis""/>
      <Button Grid.Column=""1"" Focusable=""False"" Style=""{StaticResource P27IntentButton}"" Content=""Issue intent"" Command=""{Binding IssueCommand}"" Margin=""8,0,0,0""
              ToolTip=""Give the order typed (or chosen) below""/>
      <Button Grid.Column=""2"" Style=""{StaticResource P27IntentButton}"" Content=""{Binding FoldText}"" Command=""{Binding FoldCommand}"" Margin=""8,0,0,0""/>
    </Grid>
  </Border>
  <ScrollViewer Visibility=""{Binding BodyVisibility}"" MaxHeight=""{Binding BodyMaxHeight}"" VerticalScrollBarVisibility=""Auto"">
  <StackPanel>
  <StackPanel Visibility=""{Binding CommanderVisibility}"" Margin=""0,0,0,10""><StackPanel DataContext=""{Binding Commander}"">
    <TextBlock Text=""{Binding NoCommander}"" Style=""{DynamicResource Body}"" Visibility=""{Binding NoCommanderVisibility}"" TextWrapping=""Wrap""/>
    <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width=""Auto""/><ColumnDefinition Width=""12""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
      <Border BorderBrush=""#FF4A4F57"" BorderThickness=""1"" Width=""72"" Height=""96"" VerticalAlignment=""Top"">
        <Grid ClipToBounds=""True"" DataContext=""{Binding Picture}"" Background=""#FF1C1F23"">
          <TextBlock Text=""NO PHOTO"" FontSize=""10"" Foreground=""#FF6F747B"" HorizontalAlignment=""Center"" VerticalAlignment=""Center"" Visibility=""{Binding NoPhotoVisibility}""/>
          <Image Source=""{Binding Portrait}"" Visibility=""{Binding PortraitVisibility}"" Stretch=""UniformToFill""/>
        </Grid>
      </Border>
      <StackPanel Grid.Column=""2"">
        <TextBlock Text=""FIELD COMMANDER"" Style=""{DynamicResource Label}""/>
        <TextBlock Text=""{Binding Name}"" FontSize=""16"" FontWeight=""Bold"" Foreground=""White"" TextWrapping=""Wrap""/>
        <TextBlock Text=""{Binding Since}"" Style=""{DynamicResource Body}"" Opacity=""0.7""/>
        <TextBlock Text=""{Binding Picture.Rank}"" Style=""{DynamicResource Body}"" Opacity=""0.7"" Visibility=""{Binding PersonVisibility}""/>
        <ItemsControl ItemsSource=""{Binding Traits}"" Margin=""0,6,0,0"" Focusable=""False"">
          <ItemsControl.ItemsPanel><ItemsPanelTemplate><WrapPanel Orientation=""Horizontal""/></ItemsPanelTemplate></ItemsControl.ItemsPanel>
          <ItemsControl.ItemTemplate><DataTemplate>
            <Border BorderBrush=""{Binding Brush}"" BorderThickness=""1"" Padding=""5,1"" Margin=""0,0,4,4"" ToolTip=""{Binding Tip}"" Background=""Transparent"">
              <TextBlock Text=""{Binding Name}"" FontSize=""11"" Foreground=""{Binding Brush}""/>
            </Border>
          </DataTemplate></ItemsControl.ItemTemplate>
        </ItemsControl>
      </StackPanel>
    </Grid>
    <TextBlock Text=""{Binding VacantText}"" Style=""{DynamicResource Body}"" TextWrapping=""Wrap"" Visibility=""{Binding VacantVisibility}"" Margin=""0,6,0,0""/>
    <TextBlock Text=""DOING NOW"" Style=""{DynamicResource Label}"" Margin=""0,8,0,0""/>
    <TextBlock Text=""{Binding Doing}"" Style=""{DynamicResource Body}"" TextWrapping=""Wrap""/>
    <Button Focusable=""False"" Style=""{StaticResource P27IntentButton}"" Content=""{Binding RelieveText}"" Command=""{Binding RelieveCommand}"" Visibility=""{Binding RelieveVisibility}""
            ToolTip=""{Binding RelieveTip}"" HorizontalAlignment=""Left"" Margin=""0,6,0,0""/>
  </StackPanel>
  <Button Focusable=""False"" Style=""{StaticResource P27IntentButton}"" Content=""Defences, stocks and supply (base screen)"" Command=""{Binding OpenBaseCommand}""
          HorizontalAlignment=""Left"" Margin=""0,8,0,0"" ToolTip=""Open this airfield's base screen: its SAM sites, radars and batteries (and buy more), its stocks and supply""/>
  </StackPanel>
  <TextBlock Text=""COMMANDER'S INTENT"" Style=""{DynamicResource Label}""/>
  <TextBlock Text=""{Binding Status}"" Style=""{DynamicResource Body}"" TextWrapping=""Wrap"" Margin=""0,0,0,6""/>
  <TextBlock Text=""Type an order in plain words (several parts with commas), or choose below:"" FontSize=""11"" Foreground=""#FF8A9097"" Margin=""0,4,0,2"" TextWrapping=""Wrap""/>
  <TextBox x:Name=""P27Words"" Text=""{Binding Words, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"" Margin=""0,2"" MinHeight=""30"" TextWrapping=""Wrap""
           Background=""#FF1B1F24"" Foreground=""#FFE4E6E8"" BorderBrush=""#FFD9A441"" BorderThickness=""1"" Padding=""6,4"" FontSize=""13""
           ToolTip=""Type your intent in plain words, e.g. strike the shore batteries in mainland China, missiles only, within 48 hours""/>
  <TextBlock Text=""{Binding Readback}"" Style=""{DynamicResource Body}"" TextWrapping=""Wrap"" Margin=""0,0,0,4"" Opacity=""0.85""/>
  <TextBlock Text=""…or choose:"" Style=""{DynamicResource Body}"" Opacity=""0.6"" Margin=""0,2,0,0""/>
  <ComboBox ItemsSource=""{Binding ScopeChoices}"" SelectedIndex=""{Binding SelectedScope, Mode=TwoWay}"" Margin=""0,2""
            ToolTip=""One place, or a whole class of targets in a region (e.g. shore batteries in mainland China) worked through by the staff""/>
  <StackPanel Visibility=""{Binding PlaceVisibility}"">
    <ComboBox ItemsSource=""{Binding Targets}"" SelectedIndex=""{Binding SelectedTarget, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""Objective: enemy places, nearest first""/>
    <ComboBox ItemsSource=""{Binding AimChoices}"" SelectedIndex=""{Binding SelectedAim, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""What you want done there""/>
  </StackPanel>
  <StackPanel Visibility=""{Binding AreaVisibility}"">
    <ComboBox ItemsSource=""{Binding ClassChoices}"" SelectedIndex=""{Binding SelectedClass, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""What to strike""/>
    <ComboBox ItemsSource=""{Binding RegionChoices}"" SelectedIndex=""{Binding SelectedRegion, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""Where""/>
    <ComboBox ItemsSource=""{Binding MeansChoices}"" SelectedIndex=""{Binding SelectedMeans, Mode=TwoWay}"" Visibility=""{Binding MeansVisibility}"" Margin=""0,2"" ToolTip=""With what""/>
    <StackPanel Visibility=""{Binding LauncherVisibility}"">
      <ComboBox ItemsSource=""{Binding LauncherChoices}"" SelectedIndex=""{Binding SelectedLauncher, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""Which launchers: DF-26 covers the DF-26B too""/>
      <ComboBox ItemsSource=""{Binding SalvoChoices}"" SelectedIndex=""{Binding SelectedSalvo, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""How many missiles at each brigade. For other numbers type the order, e.g. fire on any DF-26 spotted with at least 30 missiles but no more than 60""/>
    </StackPanel>
  </StackPanel>
  <StackPanel Visibility=""{Binding StaffVisibility}"">
    <ComboBox ItemsSource=""{Binding StaffChoices}"" SelectedIndex=""{Binding SelectedStaff, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""The task""/>
    <ComboBox ItemsSource=""{Binding AreaChoices}"" SelectedIndex=""{Binding SelectedArea, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""Where (sea areas for naval tasks, land areas for defence and supply)""/>
  </StackPanel>
  <StackPanel Visibility=""{Binding DefendVisibility}"">
    <ComboBox ItemsSource=""{Binding DefendPlaces}"" SelectedIndex=""{Binding SelectedDefendPlace, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""Which of our places: a whole area, or one place (the nearest first)""/>
    <ComboBox ItemsSource=""{Binding DefendAimChoices}"" SelectedIndex=""{Binding SelectedDefendAim, Mode=TwoWay}"" Margin=""0,2"" ToolTip=""How to defend it""/>
  </StackPanel>
  <ComboBox ItemsSource=""{Binding PatrolChoices}"" SelectedIndex=""{Binding SelectedPatrol, Mode=TwoWay}"" Visibility=""{Binding PatrolVisibility}"" Margin=""0,2"" ToolTip=""Which patrols fly: these and no others""/>
  <Grid Margin=""0,2"">
    <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""6""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
    <ComboBox Grid.Column=""0"" ItemsSource=""{Binding LossChoices}"" SelectedIndex=""{Binding SelectedLoss, Mode=TwoWay}""
              ToolTip=""Low: one well-escorted raid at a time, no strike the planner judges too costly. Moderate: stand-off raids even into defences. High: pressed hard.""/>
    <ComboBox Grid.Column=""2"" ItemsSource=""{Binding WindowChoices}"" SelectedIndex=""{Binding SelectedWindow, Mode=TwoWay}"" ToolTip=""Time allowed""/>
  </Grid>
  <Border Background=""#40000000"" Padding=""8,6"" Margin=""0,4"">
    <StackPanel>
      <TextBlock Text=""PREVIEW"" Style=""{DynamicResource Label}""/>
      <TextBlock Text=""{Binding Preview}"" Style=""{DynamicResource Body}"" TextWrapping=""Wrap""/>
    </StackPanel>
  </Border>
  <StackPanel Orientation=""Horizontal"" Margin=""0,6,0,0"">
    <Button Focusable=""False"" Style=""{StaticResource P27IntentButton}"" Content=""Issue intent"" Command=""{Binding IssueCommand}"" Margin=""0,0,6,0""
            ToolTip=""The commander replies with a plan and carries it out with the bases, carriers and missile brigades under them""/>
    <CheckBox IsChecked=""{Binding ReplaceOwn, Mode=TwoWay}"" Visibility=""{Binding ReplaceVisibility}"" VerticalAlignment=""Center"" Margin=""4,0,10,0"" Foreground=""#FFE4E6E8""
              Content=""Replace commanders' own orders"" ToolTip=""Ticked: every commander under this one (in the order's area) drops their own orders and follows this one. Unticked: their own orders keep priority where they conflict.""/>
    <Button Focusable=""False"" Style=""{StaticResource P27IntentButton}"" Content=""{Binding CancelText}"" Command=""{Binding CancelCommand}"" Visibility=""{Binding CancelVisibility}""/>
  </StackPanel>
  <StackPanel Visibility=""{Binding JoinVisibility}"" Margin=""0,8,0,0"">
    <TextBlock Text=""…or join another commander's intent (one plan, carried out together):"" Style=""{DynamicResource Body}"" Opacity=""0.6"" TextWrapping=""Wrap""/>
    <ComboBox ItemsSource=""{Binding JoinChoices}"" SelectedIndex=""{Binding SelectedJoin, Mode=TwoWay}"" Margin=""0,2""/>
    <Button Focusable=""False"" Style=""{StaticResource P27IntentButton}"" Content=""Join"" Command=""{Binding JoinCommand}"" HorizontalAlignment=""Left"" Margin=""0,4,0,0""
            ToolTip=""This commander takes up that intent with their own forces; the plan, map label and after-action report stay one""/>
  </StackPanel>
  </StackPanel>
  </ScrollViewer>
</StackPanel>";

    /// <summary>
    /// Adds the intent section to the three screens where commanders are steered: above "Now" on the
    /// card of the Admiralty's Command tab (fleets, sectors), beside or under the field commander on the base screen, and at the end of the
    /// commander's steering block in a task force's mission panel.
    /// </summary>
    [HarmonyPatch(typeof(XamlLoader), nameof(XamlLoader.Load))]
    internal static class LoadPatch
    {
        static void Postfix(string fileName, FrameworkElement __result)
        {
            if (__result == null) return;
            if (fileName != "AdmiraltyWindow.xaml" && fileName != "BaseScreen.xaml" && fileName != "MissionPanel.xaml" && fileName != "AirOps.xaml") return;
            try
            {
                if (Find(__result, e => e.Name == "P2027Intent") != null) return;
                Panel parent; int index;
                if (fileName == "BaseScreen.xaml") { AddToBase(__result); return; }
                if (fileName == "AirOps.xaml")
                {
                    // Below the launch controls of the loadout column: the field commander's intent.
                    var callsign = Find(__result, e => e is TextBlock t && t.Text == "Callsign");
                    parent = StackAbove(callsign);
                    if (parent == null) { Plugin.Log.LogWarning("Intent panel: no launch controls in Air Ops"); return; }
                    index = parent.Children.Count;
                }
                else if (fileName == "MissionPanel.xaml")
                {
                    var head = Find(__result, e => e is TextBlock t && t.Text == "COMMANDER'S STEERING");
                    parent = StackAbove(head);
                    if (parent == null) { Plugin.Log.LogWarning("Intent panel: no steering block in the mission panel"); return; }
                    index = parent.Children.Count;
                }
                else
                {
                    parent = (__result.FindName("CommandSideScroll") as ScrollViewer)?.Content as Panel;
                    if (parent == null) { Plugin.Log.LogWarning("Intent panel: no commander card in the Admiralty"); return; }
                    var now = parent.Children.OfType<Border>().FirstOrDefault(b => Find(b, e => e is TextBlock t && t.Text == "Now") != null);
                    index = now != null ? parent.Children.IndexOf(now) : Math.Max(0, parent.Children.Count - 1);
                }
                Add(parent, index, 0);
            }
            catch (Exception ex) { Plugin.Log.LogWarning($"Intent panel could not be added to {fileName}: " + ex.Message); }
        }

        private static void Add(Panel parent, int index, int baseCommanders)
        {
            var panel = XamlLoader.Parse(Markup);
            var vm = new IntentViewModel { Host = panel, BaseCommanders = baseCommanders };
            panel.DataContext = vm;
            IntentViewModel.EnterIssues(panel, vm);
            parent.Children.Insert(index, panel);
            vm.Refresh();
        }

        /// <summary>One commander: in the free column beside them. A port and an airfield with one each: under the airfield's.</summary>
        private static void AddToBase(FrameworkElement view)
        {
            var second = view.FindName("FieldCommandScroll") as ScrollViewer;
            if (!(second?.Parent is Panel columns) || !(second.Content is FrameworkElement commander)) { Plugin.Log.LogWarning("Intent panel: no commander columns on the base screen"); return; }
            var free = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            var beside = new ScrollViewer { Style = second.Style, Margin = second.Margin, Content = free, Focusable = false };
            Grid.SetColumn(beside, Grid.GetColumn(second));
            columns.Children.Insert(columns.Children.IndexOf(second), beside);
            Add(free, 0, 1);
            var both = new StackPanel();
            second.Content = null;
            both.Children.Add(commander);
            second.Content = both;
            Add(both, 1, 2);
        }

        /// <summary>The first vertical StackPanel above <paramref name="e"/> that holds more than its header row.</summary>
        private static Panel StackAbove(FrameworkElement e)
        {
            for (var p = e?.Parent as FrameworkElement; p != null; p = p.Parent as FrameworkElement)
                if (p is StackPanel s && s.Orientation == Orientation.Vertical && s.Children.Count > 1) return s;
            return null;
        }
    }

    internal static FrameworkElement Find(FrameworkElement root, Func<FrameworkElement, bool> match)
    {
        if (root == null) return null;
        if (match(root)) return root;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
            if (VisualTreeHelper.GetChild(root, i) is FrameworkElement c && Find(c, match) is FrameworkElement hit) return hit;
        if (root is Panel p)
            foreach (var c in p.Children.OfType<FrameworkElement>())
                if (Find(c, match) is FrameworkElement hit2) return hit2;
        if (root is ContentControl cc && cc.Content is FrameworkElement content) return Find(content, match);
        if (root is Decorator d && d.Child is FrameworkElement child) return Find(child, match);
        return null;
    }
}
