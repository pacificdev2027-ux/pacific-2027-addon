using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI;
using DynamicCampaignMod.UI.Kit;
using HarmonyLib;
using Noesis;
using Pacific2027.Intent;
using Pacific2027.Missiles;
using Pacific2027.State;
using SeapowerUI;

namespace Pacific2027.Staff;

public sealed class ProductionRow
{
    // A nation heading, or a production line.
    public string Heading { get; set; }
    public Visibility HeadingVisibility => Heading != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LineVisibility => Heading == null ? Visibility.Visible : Visibility.Collapsed;
    public string Name { get; set; }
    public string Kind { get; set; }
    public string Stock { get; set; }
    public string Output { get; set; }
    public string Pips { get; set; }
    public string Pending { get; set; }
    public string Cover { get; set; }
    public Brush CoverBrush { get; set; }
    public string Cost { get; set; }
    public string Tip { get; set; }
    public ICommand Down { get; set; }
    public ICommand Up { get; set; }
    public ICommand Emergency { get; set; }
    public string EmergencyText { get; set; }
    public string UpText { get; set; } = "Faster";
    public string DownText { get; set; } = "Slower";
    public string EmergencyTip { get; set; }
}

public sealed class LogisticsRow
{
    public string Name { get; set; }
    public string Kind { get; set; }
    public string Fuel { get; set; }
    public Brush FuelBrush { get; set; }
    public double FuelWidth { get; set; }
    public string Weapons { get; set; }
    public Brush WeaponsBrush { get; set; }
    public double WeaponsWidth { get; set; }
    public string Incoming { get; set; }
    public Brush Back { get; set; }
    public ICommand Select { get; set; }
    public string ConvoyText { get; set; }
    public Visibility ConvoyVisibility { get; set; } = Visibility.Collapsed;
    public ICommand Convoy { get; set; }
    public ICommand Airlift { get; set; }
}

/// <summary>One thing a place can be sent: a munitions class or a fuel, with a tick to include it.</summary>
public sealed class CargoLine : UiBase
{
    internal System.Action Changed;
    public string Name { get; set; }
    public string Detail { get; set; }
    public Brush Brush { get; set; }
    private bool _include;
    public bool Include { get => _include; set { if (Set(ref _include, value)) Changed?.Invoke(); } }
    internal string Key;
    internal double Lack;
    public override void Refresh() { }
}

public sealed class StrikeRow
{
    public string Name { get; set; }
    public string Kind { get; set; }
    public string Ready { get; set; }
    public string Count { get; set; }
    public Brush ReadyBrush { get; set; }
    public ICommand MinusFive { get; set; }
    public ICommand Minus { get; set; }
    public ICommand Plus { get; set; }
    public ICommand PlusFive { get; set; }
    public ICommand All { get; set; }
}

/// <summary>A target our missiles can be sent at, in the list on the left of the strike page.</summary>
public sealed class TargetRow
{
    public string Name { get; set; }
    public string Detail { get; set; }
    public Brush DetailBrush { get; set; }
    public Brush Back { get; set; }
    public ICommand Select { get; set; }
}

/// <summary>A line of the strike results.</summary>
public sealed class ResultRow
{
    public string When { get; set; }
    public string Who { get; set; }
    public Brush WhoBrush { get; set; }
    public string Text { get; set; }
}

/// <summary>A missile brigade or battery of ours, or a heading above some.</summary>
public sealed class LauncherRow
{
    public string Heading { get; set; }
    public Visibility HeadingVisibility => Heading != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility LineVisibility => Heading == null ? Visibility.Visible : Visibility.Collapsed;
    public string Name { get; set; }
    public string Detail { get; set; }
    public string State { get; set; }
    public Brush StateBrush { get; set; }
}

public sealed class IntentRow
{
    public string Text { get; set; }
    public ICommand Cancel { get; set; }
    public Visibility CancelVisibility { get; set; } = Visibility.Visible;
}

/// <summary>
/// The staff window (strategy bar button "Staff"), four pages: missile strikes (a new one, the results, our launchers), munitions
/// production with levels, upkeep and rush orders, supply by convoy and airlift, and orders to commanders with the running ones.
/// Where the units are and the player's commander are behind two small buttons. What our fleets, aircraft and bases do is on the war room's pages.
/// </summary>
public sealed class CommandWindowModel : UiBase
{
    private int _tab = NewStrike;
    private const int Launchers = 0, Results = 3, NewStrike = 5; // the three views of the strike page
    public int Tab { get => _tab; set { if (Set(ref _tab, value)) { _search = ""; Raise(nameof(Search)); Vis(); Refresh(); } } }
    public ICommand TabForces { get; }
    public ICommand OpenOverview { get; }
    public ICommand TabProduction { get; }
    public ICommand TabLogistics { get; }
    public ICommand TabStrikes { get; }
    public ICommand TabIntents { get; }
    public ICommand TabStrike { get; }
    public ICommand FireCommand { get; }
    public ObservableCollection<StrikeRow> StrikeRows { get; } = new ObservableCollection<StrikeRow>();
    public ObservableCollection<TargetRow> StrikeTargets { get; } = new ObservableCollection<TargetRow>();
    public ObservableCollection<ResultRow> ResultRows { get; } = new ObservableCollection<ResultRow>();
    public ObservableCollection<LauncherRow> LauncherRows { get; } = new ObservableCollection<LauncherRow>();
    private string _strikeTarget, _fired;
    private string _targetTitle = "", _cantReach = "", _fireText = "Fire";
    public string TargetTitle { get => _targetTitle; set => Set(ref _targetTitle, value); }
    public string CantReach { get => _cantReach; set => Set(ref _cantReach, value); }
    public string FireText { get => _fireText; set => Set(ref _fireText, value); }
    private bool _canFire;
    public bool CanFire { get => _canFire; set => Set(ref _canFire, value); }
    public ICommand ClearCounts { get; }

    /// <summary>Shows <paramref name="rows"/> only if they read differently from what is there: a list made anew under the mouse loses the click.</summary>
    private readonly System.Collections.Generic.Dictionary<object, string> _shown = new System.Collections.Generic.Dictionary<object, string>();
    private void Show<T>(ObservableCollection<T> list, System.Collections.Generic.List<T> rows, Func<T, string> text)
    {
        string now = string.Join("\n", rows.Select(text));
        if (_shown.TryGetValue(list, out var was) && was == now && list.Count == rows.Count) return;
        _shown[list] = now;
        list.Clear();
        foreach (var r in rows) list.Add(r);
    }
    private string _strikePreview = "";
    public string StrikePreview { get => _strikePreview; set => Set(ref _strikePreview, value); }
    private readonly System.Collections.Generic.Dictionary<string, int> _counts = new System.Collections.Generic.Dictionary<string, int>();
    private System.Collections.Generic.List<(string Kind, string Id, string Name, Geo At)> _targets = new System.Collections.Generic.List<(string, string, string, Geo)>();

    private Visibility[] _vis = Enumerable.Range(0, 7).Select(i => i == NewStrike ? Visibility.Visible : Visibility.Collapsed).ToArray();
    public Visibility CommandVisibility => _vis[6];
    public ICommand TabCommand { get; }
    private string _commandText = "", _strengthNote = "";
    public string CommandText { get => _commandText; set => Set(ref _commandText, value); }
    public string StrengthNote { get => _strengthNote; set => Set(ref _strengthNote, value); }
    public ObservableCollection<string> StrengthChoices { get; } = new ObservableCollection<string>();
    private System.Collections.Generic.List<string> _strengthIds = new System.Collections.Generic.List<string>();
    private int _strengthPick;
    public int SelectedStrength { get => _strengthPick; set => Set(ref _strengthPick, value); }
    public ICommand TakeStrength { get; }
    // Co-op: a guest picks a strength and a flaw, a host without a flaw picks that.
    public ObservableCollection<string> FlawChoices { get; } = new ObservableCollection<string>();
    private System.Collections.Generic.List<string> _flawIds = new System.Collections.Generic.List<string>();
    private int _flawPick = -1;
    public int SelectedFlaw { get => _flawPick; set => Set(ref _flawPick, value); }
    private Visibility _strengthVisible = Visibility.Visible, _flawVisible = Visibility.Collapsed;
    public Visibility StrengthPickVisibility { get => _strengthVisible; set => Set(ref _strengthVisible, value); }
    public Visibility FlawPickVisibility { get => _flawVisible; set => Set(ref _flawVisible, value); }
    private string _takeText = "Take this strength";
    public string TakeText { get => _takeText; set => Set(ref _takeText, value); }
    private static string PickedId(System.Collections.Generic.List<string> ids, int pick) => pick >= 0 && pick < ids.Count ? ids[pick] : null;

    /// <summary>A list of choices; what was picked stays picked when the list changes. Returns the pick.</summary>
    private static int Offer(System.Collections.Generic.List<string> ids, CommanderEffects.Effect[] of, ref System.Collections.Generic.List<string> shown, ObservableCollection<string> texts, int pick)
    {
        if (ids.SequenceEqual(shown)) return pick;
        string was = PickedId(shown, pick);
        shown = ids; texts.Clear();
        foreach (var id in ids) { var e = of.First(x => x.Id == id); texts.Add($"{e.Name}: {e.Text}"); }
        return was == null ? -1 : ids.IndexOf(was);
    }
    private Visibility _pickVisible = Visibility.Collapsed;
    public Visibility PickVisibility { get => _pickVisible; set => Set(ref _pickVisible, value); }
    public Visibility ForcesVisibility => _vis[0];
    public Visibility ProductionVisibility => _vis[1];
    public Visibility LogisticsVisibility => _vis[2];
    public Visibility StrikesVisibility => _vis[3];
    public Visibility IntentsVisibility => _vis[4];
    public Visibility StrikeVisibility => _vis[5];
    public Visibility StrikePageVisibility => _tab == NewStrike || _tab == Results || _tab == Launchers ? Visibility.Visible : Visibility.Collapsed;
    private string _commanderText = "Your commander";
    public string CommanderText { get => _commanderText; set => Set(ref _commanderText, value); }
    private bool _onlyLow;
    private string _lowText = "";
    public string LowText { get => _lowText; set => Set(ref _lowText, value); }
    public ICommand ToggleLow { get; }

    private string _header = "", _note = "";
    public string Header { get => _header; set => Set(ref _header, value); }
    public string Note { get => _note; set => Set(ref _note, value); }

    internal FrameworkElement Host;

    // Search box (one per tab; cleared on a tab change).
    private string _search = "";
    public string Search { get => _search; set { if (Set(ref _search, value ?? "")) Refresh(); } }
    private bool Matches(params string[] texts) => string.IsNullOrWhiteSpace(_search)
        || texts.Any(t => t != null && t.IndexOf(_search.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
    public ICommand ClearSearch { get; }

    // Logistics: a place picked from the list, what to send it and how much.
    private string _place;
    private bool _onlyShort = true;
    private double _share = 1.0;
    public ObservableCollection<CargoLine> Cargo { get; } = new ObservableCollection<CargoLine>();
    private string _placeTitle = "", _placeInfo = "", _cargoPrice = "", _filterText = "", _shareText = "";
    public string PlaceTitle { get => _placeTitle; set => Set(ref _placeTitle, value); }
    public string PlaceInfo { get => _placeInfo; set => Set(ref _placeInfo, value); }
    public string CargoPrice { get => _cargoPrice; set => Set(ref _cargoPrice, value); }
    public string FilterText { get => _filterText; set => Set(ref _filterText, value); }
    public string ShareText { get => _shareText; set => Set(ref _shareText, value); }
    private Visibility _detailVisible = Visibility.Collapsed;
    public Visibility DetailVisibility { get => _detailVisible; set => Set(ref _detailVisible, value); }
    public ICommand ToggleShort { get; }
    public ICommand Share25 { get; }
    public ICommand Share50 { get; }
    public ICommand Share100 { get; }
    public ICommand SendConvoy { get; }
    public ICommand SendAirlift { get; }

    // Orders: the commander picked and the same intent panel the base and mission screens have.
    public ObservableCollection<string> CommanderChoices { get; } = new ObservableCollection<string>();
    private System.Collections.Generic.List<int> _commanderIds = new System.Collections.Generic.List<int>();
    private int _commander;
    public int SelectedCommander { get => _commander; set { if (Set(ref _commander, value)) PickCommander(); } }
    public FrameworkElement OrderPanel { get; private set; }

    // The area an order is for (Ctrl + right-click on the map, or this list): only the commands there take part.
    public ObservableCollection<string> ScopeChoices { get; } = new ObservableCollection<string>(
        new[] { "The whole theatre" }.Concat(Areas.All.OrderBy(a => a.Sea).ThenBy(a => a.Name).Select(a => (a.Sea ? "Sea: " : "") + a.Name)));
    private readonly System.Collections.Generic.List<string> ScopeIds =
        new[] { (string)null }.Concat(Areas.All.OrderBy(a => a.Sea).ThenBy(a => a.Name).Select(a => a.Id)).ToList();
    private int _scope;
    public int SelectedScope { get => _scope; set { if (Set(ref _scope, value)) ApplyScope(); } }

    private void ApplyScope()
    {
        if (_orders == null) return;
        _orders.ScopeAreaId = _scope > 0 && _scope < ScopeIds.Count ? ScopeIds[_scope] : null;
        _orders.Reread(); // re-read the order with the new scope
        try { _orders.Refresh(); } catch { }
    }

    /// <summary>Opens the Orders tab for an area, the theatre staff picked.</summary>
    internal void ForArea(string areaId)
    {
        Tab = 4;
        int k = Math.Max(0, ScopeIds.IndexOf(areaId));
        _scope = -1;
        SelectedScope = k;
        SelectedCommander = 0;
    }
    private Intent.IntentViewModel _orders;

    public ObservableCollection<ProductionRow> Production { get; } = new ObservableCollection<ProductionRow>();
    private string _productionIntro = "", _boardText = "", _boardState = "";
    public string ProductionIntro { get => _productionIntro; set => Set(ref _productionIntro, value); }
    public string BoardText { get => _boardText; set => Set(ref _boardText, value); }
    public string BoardState { get => _boardState; set => Set(ref _boardState, value); }
    public ICommand BoardCommand { get; }
    public ObservableCollection<LogisticsRow> Logistics { get; } = new ObservableCollection<LogisticsRow>();
    public ObservableCollection<IntentRow> IntentRows { get; } = new ObservableCollection<IntentRow>();

    public CommandWindowModel()
    {
        TabForces = Command("Staff: forces", () => Tab = 0);
        OpenOverview = Command("Forces by place", () => Opening.ForcesReport.Open());
        TabProduction = Command("Staff: production", () => Tab = 1);
        TabLogistics = Command("Staff: logistics", () => Tab = 2);
        TabStrikes = Command("Staff: strikes", () => Tab = 3);
        TabIntents = Command("Staff: intents", () => Tab = 4);
        TabStrike = Command("Staff: missile strike", () => Tab = 5);
        ClearCounts = Command("Clear the missiles set", () => { _counts.Clear(); Refresh(); });
        ToggleLow = Command("Production filter", () => { _onlyLow = !_onlyLow; Refresh(); });
        FireCommand = Command("Fire missile strike", Fire);
        BoardCommand = Command("Munitions board", ToggleBoard);
        ClearSearch = Command("Clear search", () => Search = "");
        TabCommand = Command("Staff: your command", () => Tab = 6);
        TakeStrength = Command("Take a second strength", () =>
        {
            var sim = CampaignSession.Sim;
            if (sim != null && Coop.Officers.Mine(sim.State)) { Coop.Officers.Take(sim.State, PickedId(_strengthIds, _strengthPick), PickedId(_flawIds, _flawPick)); Refresh(); return; }
            if (sim == null || Coop.CoopGame.AsGuest || _strengthPick < 0 || _strengthPick >= _strengthIds.Count) return;
            var addon = AddonState.For(sim.State);
            if (addon.SecondStrength != null) return;
            addon.SecondStrength = _strengthIds[_strengthPick];
            addon.SecondStrengthHour = MissileWar.Hour(sim.State);
            Refresh();
        });
        ToggleShort = Command("Logistics filter", () => { _onlyShort = !_onlyShort; Refresh(); });
        Share25 = Command("Send a quarter", () => { _share = 0.25; FillCargoPrice(); });
        Share50 = Command("Send half", () => { _share = 0.5; FillCargoPrice(); });
        Share100 = Command("Send all", () => { _share = 1.0; FillCargoPrice(); });
        SendConvoy = Command("Buy convoy", BuyConvoy);
        SendAirlift = Command("Call airlift", CallAirlift);
        try
        {
            _orders = new Intent.IntentViewModel();
            OrderPanel = XamlLoader.Parse(Intent.IntentPanelPatches.Markup);
            OrderPanel.DataContext = _orders;
            _orders.Host = OrderPanel;
            Intent.IntentViewModel.EnterIssues(OrderPanel, _orders);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Staff order panel: " + ex.Message); }
    }

    private void Vis()
    {
        for (int i = 0; i < _vis.Length; i++) _vis[i] = i == _tab ? Visibility.Visible : Visibility.Collapsed;
        foreach (var p in new[] { nameof(ForcesVisibility), nameof(ProductionVisibility), nameof(LogisticsVisibility), nameof(StrikesVisibility), nameof(IntentsVisibility), nameof(StrikeVisibility), nameof(CommandVisibility), nameof(StrikePageVisibility) })
            Raise(p);
    }

    public override void Refresh()
    {
        var sim = CampaignSession.Sim;
        if (sim == null) return;
        var state = sim.State;
        MissileWar.EnsureSeeded(sim);
        var addon = AddonState.For(state);
        var data = MissileData.For(state.Definition?.FilePath);
        string me = state.PlayerSideId;
        double now = MissileWar.Hour(state);

        double upkeep = data == null ? 0 : Missiles.Production.Lines(data).Where(l => l.Side == me).Sum(l => Missiles.Production.UpkeepPerDay(addon, l));
        // What the lines will cost once every pending change reaches the factories.
        double planned = data == null ? 0 : Missiles.Production.Lines(data).Where(l => l.Side == me).Sum(l => Missiles.Production.UpkeepAt(l, NextLevel(addon, l)));
        Header = $"{state.PointsOf(me):N0} points   ·   munitions cost {upkeep:0} a day" + (Math.Abs(planned - upkeep) >= 0.5 ? $", soon {planned:0}" : "");
        CommanderText = OpenPick(state, addon) ? "Your commander: pick a strength" : "Your commander";

        switch (_tab)
        {
            case Launchers: FillLaunchers(sim, addon, data, me, now); break;
            case 1: FillProduction(sim, addon, data, me, now); break;
            case 2: FillLogistics(sim, me); break;
            case 3:
                Show(ResultRows, addon.Reports.AsEnumerable().Reverse().Where(r => Matches(r.Summary, r.Side == me ? "ours" : "theirs")).Take(60).Select(r => new ResultRow
                {
                    When = Day(r.Hour), Who = r.Side == me ? "Ours" : "Theirs", WhoBrush = r.Side == me ? Ours : Bad, Text = r.Summary,
                }).ToList(), r => r.When + r.Who + r.Text);
                Note = ResultRows.Count > 0 ? "The newest strike is on top." : string.IsNullOrWhiteSpace(_search) ? "No missile strikes yet." : "No strike matches the search.";
                break;
            case 4: FillIntents(sim, addon); FillCommanders(state); break;
            case 5: FillStrike(sim, addon, data, me, now); break;
            case 6: FillCommand(sim, addon); break;
        }
    }

    private static bool OpenPick(CampaignState state, AddonState addon) =>
        Coop.Officers.Mine(state) || addon.SecondStrength == null && state.Player != null && !Coop.CoopGame.AsGuest;

    private void FillCommand(DynamicCampaignMod.Core.Sim.CampaignSim sim, AddonState addon)
    {
        var state = sim.State;
        CommandText = string.Join("\n\n", CommanderEffects.Summary(state));
        bool officer = Coop.Officers.Mine(state);
        // The host's commander is not a guest's to complete.
        bool open = OpenPick(state, addon);
        StrengthPickVisibility = officer && !Coop.CoopGame.AsGuest ? Visibility.Collapsed : Visibility.Visible;
        FlawPickVisibility = officer ? Visibility.Visible : Visibility.Collapsed;
        TakeText = !officer ? "Take this strength" : Coop.CoopGame.AsGuest ? "Take this strength and flaw" : "Take this flaw";
        PickVisibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (officer)
        {
            SelectedStrength = Offer(Coop.Officers.Strengths(state), CommanderEffects.Strengths, ref _strengthIds, StrengthChoices, _strengthPick);
            SelectedFlaw = Offer(Coop.Officers.Flaws(state, PickedId(_strengthIds, _strengthPick)), CommanderEffects.Flaws, ref _flawIds, FlawChoices, _flawPick);
            StrengthNote = (Coop.CoopGame.AsGuest ? "Your commander needs a strength (first list) and a flaw (second list)." : "Your commander needs a flaw.")
                           + " It is for the whole war and can't be changed. Time stands still until every player has picked.";
        }
        else if (open)
        {
            var guests = Coop.Officers.Traits(state).ToList();
            var choices = CommanderEffects.Strengths.Where(e => e.Id != state.Player.Trait && !guests.Contains(e.Id) && !e.Text.StartsWith("No add-on")).ToList();
            var ids = choices.Select(e => e.Id).ToList();
            if (!ids.SequenceEqual(_strengthIds))
            {
                _strengthIds = ids;
                StrengthChoices.Clear();
                foreach (var e in choices) StrengthChoices.Add($"{e.Name}: {e.Text}");
            }
            StrengthNote = "Your career screen gave you one strength and one flaw. Pick your second strength here; it is for the whole war and can't be changed.";
        }
        else StrengthNote = "";
        Note = Coop.CoopGame.Playing ? "The branch, strengths and flaws of all players count for the whole side. Each is worth about 5%."
            : "Branch, strengths and flaw come from your career screen (and the second strength from here). Each is worth about 5%.";
    }

    private static string Day(double hour)
    {
        var t = MissileWar.Epoch.AddHours(hour);
        return t.ToString("dd MMM HH:mm");
    }

    private void FillLaunchers(DynamicCampaignMod.Core.Sim.CampaignSim sim, AddonState addon, MissileData data, string me, double now)
    {
        var rows = new System.Collections.Generic.List<LauncherRow>();
        if (data == null) { Show(LauncherRows, rows, r => ""); Note = "This campaign has no missile war."; return; }
        var brigades = addon.Brigades.Where(b => b.Side == me).OrderBy(b => b.Destroyed).ThenBy(b => b.Name).Select(b =>
        {
            var (state, brush) = b.Destroyed ? ("destroyed", Quiet) : b.RevealedHour.HasValue ? ("located by the enemy", Bad) : now < b.MovingUntilHour ? ("on the road", Warn) : now < b.ReadyAtHour ? ("reloading", Warn) : ("ready", Ok);
            var stock = string.Join(", ", b.Stock.Select(kv => $"{kv.Value} {(data.Pools.TryGetValue(kv.Key, out var p) ? p.Label : kv.Key)}"));
            return new LauncherRow { Name = b.Name, Detail = b.Destroyed ? "" : $"{Many(b.Launchers, "launcher")}   ·   {stock}", State = state, StateBrush = brush };
        }).Where(r => Matches(r.Name, r.Detail, r.State)).ToList();
        if (brigades.Count > 0) { rows.Add(new LauncherRow { Heading = "STRIKE MISSILES" }); rows.AddRange(brigades); }
        var batteries = addon.Batteries.Where(b => b.Side == me).Select(b => (At: sim.State.Base(b.BaseId)?.name ?? b.BaseId, B: b)).OrderBy(x => x.At).ThenBy(x => x.B.Name).Select(x => new LauncherRow
        {
            Name = x.At, Detail = x.B.Name + (x.B.Destroyed ? "" : "   ·   " + string.Join(", ", x.B.Rounds.Select(kv => $"{kv.Value} {MissileWar.AmmoName(sim, kv.Key)}"))),
            State = x.B.Destroyed ? $"knocked out, back in {Math.Max(0, (x.B.RepairedAtHour - now) / 24):0.#} days" : "ready", StateBrush = x.B.Destroyed ? Bad : Ok,
        }).Where(r => Matches(r.Name, r.Detail, r.State)).ToList();
        if (batteries.Count > 0) { rows.Add(new LauncherRow { Heading = "MISSILE DEFENCE" }); rows.AddRange(batteries); }
        Show(LauncherRows, rows, r => $"{r.Heading}|{r.Name}|{r.Detail}|{r.State}");
        Note = $"Enemy launchers: {addon.Brigades.Count(b => !b.Destroyed && b.Side != me && b.RevealedHour.HasValue)} located now, {addon.Brigades.Count(b => b.Destroyed && b.Side != me)} destroyed. The national reserves are on the Production page.";
    }

    private static readonly SolidColorBrush Ours = new SolidColorBrush(Color.FromArgb(255, 120, 185, 245));
    private static readonly SolidColorBrush Ok = new SolidColorBrush(Color.FromArgb(255, 200, 205, 210));
    private static readonly SolidColorBrush Warn = new SolidColorBrush(Color.FromArgb(255, 240, 190, 70));
    private static readonly SolidColorBrush Bad = new SolidColorBrush(Color.FromArgb(255, 240, 100, 90));

    private static string NationName(string n) => n switch
    {
        "US" => "United States", "South_Korea" => "South Korea", "RoC" => "Taiwan", "North_Korea" => "North Korea", "Soviet" => "Russia",
        null => "Other", _ => n.Replace('_', ' '),
    };

    private static string KindName(string k) => k switch
    {
        "cruise" => "cruise missile", "srbm" => "short-range ballistic", "mrbm" => "medium-range ballistic", "irbm" => "intermediate-range ballistic",
        "glide" => "hypersonic glide", "rocket" => "guided rocket", "interceptor" => "interceptor", _ => k ?? "",
    };

    private static CommandNode Theatre(CampaignState state) => state.Command?.Nodes.FirstOrDefault(n => n.Level == CommandLevel.Theatre);

    private void ToggleBoard()
    {
        var sim = CampaignSession.Sim;
        if (sim == null) return;
        var addon = AddonState.For(sim.State);
        var board = addon.Intents.FirstOrDefault(i => i.Status == "Active" && i.Aim == "Production" && i.SideId == sim.State.PlayerSideId);
        if (board != null) Intents.Cancel(sim, board);
        else if (Theatre(sim.State) is CommandNode t) Staff.StaffIntents.Issue(sim, t, "Production", null, "Moderate", 24 * 30);
        Refresh();
    }

    private void FillProduction(DynamicCampaignMod.Core.Sim.CampaignSim sim, AddonState addon, MissileData data, string me, double now)
    {
        var rows = new System.Collections.Generic.List<ProductionRow>();
        if (data == null) { ProductionIntro = "This campaign has no missile production."; return; }
        ProductionIntro = "Every missile and interceptor type is made in a factory line that adds rounds to the national stock each day. "
            + "Faster: more rounds a day at a higher daily cost, rising faster than output (level 6 costs about 1.4 times normal, level 10 four times; takes 3 days to reach the factories). Slower: fewer rounds, cheaper (1 day). "
            + "Rush order: ten days of normal output delivered tomorrow, for SM-3 and SM-6 at least one ship's full load, for scarce missiles at least 8 or a fifth of the war's first stock, whichever is less; its price doubles with each rush of that line in the last 5 days. "
            + "\"Lasts\" is how long the stock holds at last week's use.";
        var board = addon.Intents.FirstOrDefault(i => i.Status == "Active" && i.Aim == "Production" && i.SideId == me);
        BoardText = board != null ? "Take back control" : "Let the munitions board run it";
        BoardState = board != null ? "The munitions board is running production: it speeds up lines running low and rush-orders when a stock is about to run out. Your changes still apply."
            : "You run production. Or hand it to the munitions board, which adjusts every line by days of cover.";

        foreach (var nation in Missiles.Production.Lines(data).Where(l => l.Side == me).GroupBy(l => l.Nation).OrderBy(g => g.Key == "US" ? "" : NationName(g.Key)))
        {
            var shown = nation.Where(l => Matches(l.Name, KindName(l.Kind), NationName(nation.Key)))
                .Where(l => !_onlyLow || Missiles.Production.CoverDays(addon, data, l, now) < 10 || Missiles.Production.NearlyOut(Missiles.Production.Stock(addon, data, l), l.Start)).ToList();
            if (shown.Count == 0) continue;
            rows.Add(new ProductionRow { Heading = NationName(nation.Key).ToUpperInvariant() });
            foreach (var line in shown.OrderBy(l => l.Interceptor).ThenBy(l => l.Name))
            {
                var l = line;
                int level = Missiles.Production.Level(addon, l.Key);
                double perDay = Missiles.Production.PerDay(addon, l);
                double cover = Missiles.Production.CoverDays(addon, data, l, now);
                double use = Missiles.Production.DailyUse(addon, l.Key, now);
                int stock = Missiles.Production.Stock(addon, data, l);
                string pending = addon.PendingLevels.TryGetValue(l.Key, out var p)
                    ? $"going {(p.Level > level ? "up" : "down")} to {p.Level} ({l.NormalPerDay * p.Level / Missiles.Production.Normal:0.##} a day) in {Math.Max(0, (p.AtHour - now) / 24):0.#} d" : "";
                var due = addon.Deliveries.Where(d => d.Line == l.Key).Sum(d => d.Rounds);
                if (due > 0) pending = (pending.Length > 0 ? pending + "; " : "") + $"+{due} rushed, due tomorrow";
                int rush = l.RushRounds;
                double price = Missiles.Production.EmergencyPrice(addon, l, now);
                rows.Add(new ProductionRow
                {
                    Name = l.Name, Kind = KindName(l.Kind),
                    Stock = !addon.Seeded ? "—" : !l.Interceptor ? stock.ToString() : $"{stock}\n+{Aboard(sim, data, addon, l)} loaded",
                    Output = perDay < 0.005 ? "stopped" : $"{perDay:0.##} a day",
                    Pips = $"level {level} of {Missiles.Production.Max}" + (level == Missiles.Production.Normal ? " (normal)" : ""),
                    Pending = pending,
                    Cover = !addon.Seeded ? "" : use <= 0 ? "not used yet" : double.IsInfinity(cover) ? "factories keep up" : $"lasts {cover:0} days",
                    CoverBrush = !addon.Seeded || double.IsInfinity(cover) ? Ok : cover < 3 ? Bad : cover < 10 ? Warn : Ok,
                    Cost = $"{Missiles.Production.UpkeepPerDay(addon, l):0.#} pts a day"
                           + (addon.PendingLevels.TryGetValue(l.Key, out var pc) ? $"\nthen {Missiles.Production.UpkeepAt(l, pc.Level):0.#}" : ""),
                    Tip = $"{l.Name}: {KindName(l.Kind)}. Output level {level} of {Missiles.Production.Max} (5 is normal, {l.NormalPerDay:0.##} a day). "
                          + $"Cost a day: level 4 {Missiles.Production.UpkeepAt(l, 4):0.#}, level 5 {Missiles.Production.UpkeepAt(l, 5):0.#}, level 6 {Missiles.Production.UpkeepAt(l, 6):0.#}, level 8 {Missiles.Production.UpkeepAt(l, 8):0.#}, level 10 {Missiles.Production.UpkeepAt(l, 10):0.#}. "
                          + $"Used over the last week: {use:0.#} a day.",
                    Down = Command("Production down", () => { Missiles.Production.Request(addon, l.Key, (addon.PendingLevels.TryGetValue(l.Key, out var q) ? q.Level : Missiles.Production.Level(addon, l.Key)) - 1, MissileWar.Hour(sim.State)); Refresh(); }),
                    Up = Command("Production up", () => { Missiles.Production.Request(addon, l.Key, (addon.PendingLevels.TryGetValue(l.Key, out var q) ? q.Level : Missiles.Production.Level(addon, l.Key)) + 1, MissileWar.Hour(sim.State)); Refresh(); }),
                    DownText = NextLevel(addon, l) <= 0 ? "Stopped" : $"Slower {Missiles.Production.UpkeepAt(l, NextLevel(addon, l) - 1) - Missiles.Production.UpkeepAt(l, NextLevel(addon, l)):+0.#;-0.#}/d",
                    UpText = NextLevel(addon, l) >= Missiles.Production.Max ? "At maximum" : $"Faster {Missiles.Production.UpkeepAt(l, NextLevel(addon, l) + 1) - Missiles.Production.UpkeepAt(l, NextLevel(addon, l)):+0.#;-0.#}/d",
                    EmergencyText = $"Rush {rush}{(l.ShipLoad > 0 ? " (a ship)" : "")} · {price:0} pts",
                    EmergencyTip = $"Rush order: {rush} rounds of {l.Name} delivered tomorrow for {price:0} points.",
                    Emergency = Command("Emergency buy", () =>
                    {
                        int got = Missiles.Production.Emergency(addon, l, MissileWar.Hour(sim.State), c => Economy2027.TryPay(sim.State, me, c, $"Rush order, {l.Name}"));
                        Note = got > 0 ? $"{l.Name}: {got} rounds arrive tomorrow." : $"{l.Name}: not enough points for a rush order.";
                        Refresh();
                    }),
                });
            }
        }
        Show(Production, rows, r => $"{r.Heading}|{r.Name}|{r.Stock}|{r.Output}|{r.Pips}|{r.Pending}|{r.Cover}|{r.Cost}|{r.EmergencyText}|{r.UpText}|{r.DownText}");
        LowText = _onlyLow ? "Show all" : "Show only what runs low";
        Note = rows.Count == 0 ? "Nothing here runs low or matches the search." : addon.Seeded ? "" : "Stocks are counted when the campaign clock first runs: start time to see them.";
    }

    private static int NextLevel(AddonState addon, Missiles.Production.Line l) =>
        addon.PendingLevels.TryGetValue(l.Key, out var q) ? q.Level : Missiles.Production.Level(addon, l.Key);

    /// <summary>Interceptors already in ships' magazines and batteries (outside the national reserve).</summary>
    private static int Aboard(DynamicCampaignMod.Core.Sim.CampaignSim sim, MissileData data, AddonState addon, Missiles.Production.Line l)
    {
        var st = data.InterceptorStocks.FirstOrDefault(x => "int:" + x.Key == l.Key);
        if (st == null) return 0;
        int ships = 0;
        try { ships = ShipReloadPatch.Aboard(sim.State, st); } catch { }
        int batteries = addon.Batteries.Where(b => !b.Destroyed && b.Side == st.Side && (b.Nation ?? st.Nation) == st.Nation)
            .Sum(b => b.Rounds.Where(kv => kv.Key.StartsWith(st.Ammo, StringComparison.OrdinalIgnoreCase)).Sum(kv => kv.Value));
        return ships + batteries;
    }

    private static readonly SolidColorBrush Quiet = new SolidColorBrush(Color.FromArgb(255, 138, 144, 151));
    private static readonly SolidColorBrush Picked = new SolidColorBrush(Color.FromArgb(255, 74, 64, 44));
    private static readonly SolidColorBrush NoBack = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));

    private static Brush Level(double pct) => pct < 40 ? Bad : pct < 75 ? Warn : Ok;

    private static string ClassName(string key)
    {
        var c = DynamicCampaignMod.Core.Data.SupplyClasses.OfKey(key);
        return c == DynamicCampaignMod.Core.Data.SupplyClass.None ? key : DynamicCampaignMod.Core.Data.SupplyClasses.Name(c);
    }

    private static (double Fuel, double Weapons) Fill(DynamicCampaignMod.Core.Sim.CampaignSim sim, BaseDefinition b)
    {
        var (want, have) = sim.Supply.Holdings(b);
        double fw = want.JetFuelT + want.ShipFuelT, fh = Math.Min(have.JetFuelT, want.JetFuelT) + Math.Min(have.ShipFuelT, want.ShipFuelT);
        double ww = want.Ammo.Where(kv => kv.Value > 0).Sum(kv => (double)kv.Value);
        double wh = want.Ammo.Where(kv => kv.Value > 0).Sum(kv => (double)Math.Min(kv.Value, have.AmmoOf(kv.Key)));
        return (fw <= 0 ? 100 : 100 * fh / fw, ww <= 0 ? 100 : 100 * wh / ww);
    }

    private static string Kind(BaseDefinition b) => b.kind == BaseKind.AirBase ? (string.IsNullOrEmpty(b.port) ? "airfield" : "airfield and port")
        : b.kind == BaseKind.NavalBase ? "naval base" : "port";

    private void FillLogistics(DynamicCampaignMod.Core.Sim.CampaignSim sim, string me)
    {
        var rows = new System.Collections.Generic.List<LogisticsRow>();
        var state = sim.State;
        var places = state.Definition.bases.Where(b => state.OwnerOf(b.id) == me && !state.IsDepot(b)).Select(b => (B: b, F: Fill(sim, b))).ToList();
        var listed = places.Where(x => (!_onlyShort || Math.Min(x.F.Fuel, x.F.Weapons) < 75 || x.B.id == _place) && Matches(x.B.name, Kind(x.B)))
            .OrderBy(x => Math.Min(x.F.Fuel, x.F.Weapons)).ThenBy(x => x.B.name).ToList();
        FilterText = _onlyShort ? $"Show all {places.Count} places" : "Show only places running low";
        foreach (var (b, f) in listed)
        {
            var bb = b;
            bool incoming = sim.Airlift.Inbound(b) || state.TaskForces.Any(t => t.Convoy != null && t.Convoy.Phase == ConvoyPhase.Outbound
                                                                               && (t.Convoy.ToBaseId == b.id || t.Convoy.ToBaseId == b.port));
            int? price = Convoys2027.Quote(sim, b, out _);
            rows.Add(new LogisticsRow
            {
                ConvoyText = price.HasValue ? $"Convoy · {price} pts" : "", ConvoyVisibility = price.HasValue ? Visibility.Visible : Visibility.Collapsed,
                Convoy = Command("Buy convoy", () => BuyConvoy(bb.id, null)),
                Airlift = Command("Call airlift", () => CallAirlift(bb.id)),
                Name = b.name, Kind = Kind(b),
                Fuel = $"{f.Fuel:0} %", FuelBrush = Level(f.Fuel), FuelWidth = Math.Max(2, 0.8 * f.Fuel),
                Weapons = $"{f.Weapons:0} %", WeaponsBrush = Level(f.Weapons), WeaponsWidth = Math.Max(2, 0.8 * f.Weapons),
                Incoming = incoming ? "supplies on the way" : "",
                Back = b.id == _place ? (Brush)Picked : NoBack,
                Select = Command("Pick place", () => { _place = bb.id; _sent = null; _share = 1.0; Cargo.Clear(); Refresh(); }),
            });
        }
        Show(Logistics, rows, r => $"{r.Name}|{r.Fuel}|{r.Weapons}|{r.Incoming}|{r.ConvoyText}|{r.Back == (Brush)Picked}");
        FillPlace(sim, me);
        // The outcome of the last order stays until another place is picked: this window refreshes itself all the time.
        Note = _sent ?? "Convoy: all it lacks, by sea. Airlift: what it lacks most, by air. Sea lanes, depots and priorities are in the game's own Logistics screen.";
    }

    private void FillPlace(DynamicCampaignMod.Core.Sim.CampaignSim sim, string me)
    {
        var b = _place == null ? null : sim.State.Base(_place);
        if (b == null || sim.State.OwnerOf(b.id) != me) { DetailVisibility = Visibility.Collapsed; Cargo.Clear(); return; }
        DetailVisibility = Visibility.Visible;
        var (want, have) = sim.Supply.Holdings(b);
        bool fresh = Cargo.Count == 0;
        var keep = Cargo.ToDictionary(c => c.Key, c => c.Include);
        Cargo.Clear();
        PlaceTitle = b.name;
        int? quote = Convoys2027.Quote(sim, b, out var why);
        PlaceInfo = $"{Kind(b)} · supply priority {sim.State.PriorityOf(b.id)}" + (quote.HasValue ? "" : $" · convoy: {why}");
        void Line(string key, string name, double wanted, double held, string unit)
        {
            if (wanted <= 0) return;
            double pct = 100 * Math.Min(held, wanted) / wanted;
            double lack = Math.Max(0, wanted - held);
            var line = new CargoLine
            {
                Key = key, Name = name, Lack = lack, Brush = Level(pct),
                Detail = $"{pct:0} %   {held:#,0} of {wanted:#,0}{unit}" + (lack > 0 ? $"   short {lack:#,0}{unit}" : ""),
            };
            line.Include = fresh ? lack > 0 && pct < 75 : keep.TryGetValue(key, out var k) && k;
            line.Changed = FillCargoPrice;
            Cargo.Add(line);
        }
        Line("jet", "Aviation fuel", want.JetFuelT, have.JetFuelT, " t");
        Line("ship", "Ship fuel", want.ShipFuelT, have.ShipFuelT, " t");
        foreach (var kv in want.Ammo.Where(kv => kv.Value > 0).OrderBy(kv => ClassName(kv.Key)))
            Line(kv.Key, ClassName(kv.Key), kv.Value, have.AmmoOf(kv.Key), "");
        FillCargoPrice();
    }

    private BaseStock ChosenCargo(string baseId)
    {
        var cargo = new BaseStock { BaseId = baseId };
        foreach (var c in Cargo.Where(c => c.Include && c.Lack > 0))
        {
            double n = Math.Ceiling(c.Lack * _share);
            if (c.Key == "jet") cargo.JetFuelT = n;
            else if (c.Key == "ship") cargo.ShipFuelT = n;
            else cargo.Add(c.Key, (int)n);
        }
        return cargo;
    }

    private void FillCargoPrice()
    {
        if (CampaignSession.Sim == null || _place == null) return;
        ShareText = _share >= 1 ? "Send: all of what it lacks" : _share >= 0.5 ? "Send: half of what it lacks" : "Send: a quarter of what it lacks";
        var cargo = ChosenCargo(_place);
        CargoPrice = cargo.IsEmpty ? "Tick at least one thing it is short of."
            : $"Convoy: {Convoys2027.Tons(cargo):#,0} t for {Convoys2027.Price(cargo)} points. It sails from its depot and can be attacked on the way.";
    }

    private string _sent;

    private void BuyConvoy() { if (_place != null) BuyConvoy(_place, ChosenCargo(_place)); }

    /// <summary>Buys a convoy with <paramref name="cargo"/> (null: all the place lacks).</summary>
    private void BuyConvoy(string place, BaseStock cargo)
    {
        var sim = CampaignSession.Sim;
        var b = sim?.State.Base(place);
        if (b == null) return;
        string refused = Convoys2027.Buy(sim, sim.State.PlayerSideId, b, cargo);
        _sent = refused == null ? $"Convoy to {b.name} bought and sailing." : $"{b.name}: {refused}.";
        Cargo.Clear();
        Refresh();
    }

    private void CallAirlift() { if (_place != null) CallAirlift(_place); }

    private void CallAirlift(string place)
    {
        var sim = CampaignSession.Sim;
        var b = sim?.State.Base(place);
        if (b == null) return;
        string refused = sim.Airlift.Request(sim.State.PlayerSideId, b, out var warning);
        _sent = refused == null ? $"Airlift to {b.name} ordered: the transports bring the weapons and aviation fuel it lacks most." + (string.IsNullOrEmpty(warning) ? "" : " " + warning) : $"{b.name}: {refused}";
        Refresh();
    }

    // ---------------- orders ----------------

    private static readonly string[] NationOrder = { "US", "Japan", "South_Korea", "RoC", "Australia", "Philippines" };

    /// <summary>The nation a command belongs to: its base's, its ships', else most of what it commands.</summary>
    private static string NationOf(CampaignState state, CommandNode n, int depth = 0)
    {
        if (!string.IsNullOrEmpty(n.BaseId) && state.Base(n.BaseId) is BaseDefinition b) return b.nation;
        var tf = state.TaskForces.FirstOrDefault(t => t.Id == n.MoverId);
        if (tf != null) return tf.Ships.GroupBy(h => h.Nation ?? tf.Nation).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? tf.Nation;
        if (depth > 4) return null;
        return state.Command.Children(n).Select(c => NationOf(state, c, depth + 1)).Where(x => x != null)
            .GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
    }

    private static string Where(CampaignState state, CommandNode n)
    {
        if (!string.IsNullOrEmpty(n.BaseId) && state.Base(n.BaseId) is BaseDefinition b) return "at " + b.name;
        var tf = state.TaskForces.FirstOrDefault(t => t.Id == n.MoverId);
        if (tf != null)
        {
            if (!tf.AtSea) return "in port at " + (state.Base(tf.PortId)?.name ?? "port");
            var near = state.Definition.bases.OrderBy(x => DynamicCampaignMod.Core.Geo.GeoPoint.DistanceNm(tf.Position, state.Position(x))).FirstOrDefault();
            return near == null ? "at sea" : $"at sea, {DynamicCampaignMod.Core.Geo.GeoPoint.DistanceNm(tf.Position, state.Position(near)):0} nm from {near.name}";
        }
        if (n.Level == CommandLevel.Sector)
            return state.Definition.sectors?.FirstOrDefault(x => x.id == n.SectorId)?.name ?? "sector";
        if (n.Level == CommandLevel.Fleet)
        {
            var f = state.Definition.fleets?.FirstOrDefault(x => x.id == n.FleetId);
            return f == null ? "fleet" : f.name + (state.Base(f.@base) is BaseDefinition fb ? ", based at " + fb.name : "");
        }
        return "";
    }

    private void FillCommanders(CampaignState state)
    {
        var tree = state.Command;
        if (tree == null) return;
        var shown = tree.Nodes.Where(n => n.Level == CommandLevel.Theatre || n.Level == CommandLevel.Fleet || n.Level == CommandLevel.Sector
                                          || n.Level == CommandLevel.TaskForce || n.Level == CommandLevel.Base)
            .Select(n => (Node: n, Nation: n.Level == CommandLevel.Theatre ? "" : NationOf(state, n) ?? "Other"))
            .Where(x => x.Node.Level == CommandLevel.Theatre || Matches(Label(state, x.Node, x.Nation)))
            .OrderBy(x => x.Node.Level == CommandLevel.Theatre ? -1 : Array.IndexOf(NationOrder, x.Nation) is int i && i >= 0 ? i : 99)
            .ThenBy(x => x.Nation)
            .ThenBy(x => x.Node.Level == CommandLevel.Fleet ? 0 : x.Node.Level == CommandLevel.Sector ? 1 : x.Node.Level == CommandLevel.Base ? 2 : 3)
            .ThenBy(x => Label(state, x.Node, x.Nation)).ToList();
        var ids = shown.Select(x => x.Node.Id).ToList();
        if (ids.SequenceEqual(_commanderIds)) return;
        int keep = _commander >= 0 && _commander < _commanderIds.Count ? _commanderIds[_commander] : -1;
        _commanderIds = ids;
        CommanderChoices.Clear();
        foreach (var x in shown) CommanderChoices.Add(Label(state, x.Node, x.Nation));
        _commander = Math.Max(0, ids.IndexOf(keep));
        Raise(nameof(SelectedCommander));
        PickCommander();
    }

    private static string Label(CampaignState state, CommandNode n, string nation)
    {
        if (n.Level == CommandLevel.Theatre) return "THEATRE STAFF: every command";
        string who;
        try { who = Commanders.Who(state, n); } catch { who = n.Commander; }
        string post = n.Level switch
        {
            CommandLevel.Fleet => "Fleet",
            CommandLevel.Sector => "Sector",
            CommandLevel.Base => (state.Base(n.BaseId)?.kind == BaseKind.AirBase ? "Air base" : "Base"),
            _ => state.TaskForces.FirstOrDefault(t => t.Id == n.MoverId)?.Name ?? "Task force",
        };
        string nat = NationName(nation).ToUpperInvariant();
        return $"{nat}  ·  {post}  ·  {who}  ·  {Where(state, n)}";
    }

    private void PickCommander()
    {
        if (_orders == null || _commander < 0 || _commander >= _commanderIds.Count) return;
        _orders.FixedNodeId = _commanderIds[_commander];
        try { _orders.Refresh(); } catch (Exception ex) { Plugin.Log.LogWarning("Staff order panel: " + ex.Message); }
    }

    /// <summary>Ships at sea take anti-ship missiles only (or ones with their own seeker), as the enemy's own ship strikes do.</summary>
    /// <summary>The warhead weight of one missile as the campaign counts it.</summary>
    private static double Weight(DynamicCampaignMod.Core.Sim.CampaignSim sim, PoolDef p)
    {
        WeaponSpec spec = null;
        try { spec = sim.Catalog.Weapon(p.Ammo); } catch { }
        return Math.Max(1, spec == null ? WeaponSpec.UsualPower(AmmoCategory.Missile) : spec.Power > 0 ? spec.Power : WeaponSpec.UsualPower(spec.Category));
    }

    private static bool Fits(PoolDef p, string kind) => kind != "group" || p.AntiShip || p.Seeker;

    private void FillStrike(DynamicCampaignMod.Core.Sim.CampaignSim sim, AddonState addon, MissileData data, string me, double now)
    {
        var state = sim.State;
        if (data == null) { StrikePreview = "This campaign has no missile war."; return; }
        // The targets of our running strike orders first: sites (a refinery, a radio station, a rail junction) and ordered bases.
        var orders = state.AdmiraltyOrders.Where(o => o.Status == OrderStatus.Active && o.Kind == OrderKind.LandStrike && o.SideId == me).ToList();
        var ordered = new System.Collections.Generic.HashSet<string>(orders.Select(o => o.IsSite ? "site" + o.Id : o.BaseId));
        // Targets: enemy places our side has seen, enemy groups at sea within sight of our forces (the same rule the
        // enemy's own missile strikes use against ours), then located enemy launchers.
        var targets = state.Definition.bases
            .Where(b => state.OwnerOf(b.id) != null && state.OwnerOf(b.id) != me && (ordered.Contains(b.id) || Satellites.Known(state, addon, me, b, now)))
            .Where(b => Matches(b.name, ordered.Contains(b.id) ? "order" : "")).OrderBy(b => b.name).Select(b => (Kind: "base", Id: b.id, Name: b.name, At: new Geo(b.lat, b.lon)))
            .Concat(orders.Where(o => o.IsSite && Matches(o.SiteName, o.SiteType ?? "", "order"))
                .Select(o => (Kind: "site", Id: "site" + o.Id, Name: o.SiteName, At: MissileWar.G(o.Area))))
            .Concat(state.TaskForces.Where(t => t.AtSea && t.SideId != me && t.Ships.Count > 0
                                                && StrikeAi.Seen(state, me, MissileWar.G(t.Position)) && Matches(t.Name, "ships", "group"))
                .Select(t => (Kind: "group", Id: t.Id.ToString(), Name: $"Ships: {t.Name} ({t.Ships.Count})", At: MissileWar.G(t.Position))))
            .Concat(addon.Brigades.Where(b => !b.Destroyed && b.Side != me && b.RevealedHour.HasValue && Matches(b.Name, "launchers"))
                .Select(b => (Kind: "brigade", Id: b.Id, Name: "Launchers: " + b.Name, At: new Geo(b.Lat, b.Lon))))
            .ToList();
        // Targets in reach of something ready come first, each labelled with how many of our missile types reach it.
        int Reach((string Kind, string Id, string Name, Geo At) t) => data.Pools.Values.Count(p => p.Side == me && Fits(p, t.Kind) && addon.Brigades.Any(b =>
            !b.Destroyed && b.Side == me && b.Stock.TryGetValue(p.Id, out var r) && r > 0 && Geo.Nm(new Geo(b.Lat, b.Lon), t.At) <= p.RangeNm));
        var reach = targets.ToDictionary(t => t.Id, Reach);
        targets = targets.OrderByDescending(t => ordered.Contains(t.Id)).ThenByDescending(t => reach[t.Id] > 0).ThenBy(t => t.Name).ToList();
        _targets = targets;
        // What was picked stays picked while it is listed; a search that leaves it out picks the first it finds.
        if (targets.Count > 0 && targets.All(t => t.Id != _strikeTarget)) Pick(targets[0].Id);
        Show(StrikeTargets, targets.Select(t => new TargetRow
        {
            Name = t.Name, Detail = (ordered.Contains(t.Id) ? "Strike order   ·   " : "") + (reach[t.Id] == 0 ? "out of reach" : reach[t.Id] == 1 ? "1 missile type reaches it" : $"{reach[t.Id]} missile types reach it"),
            DetailBrush = ordered.Contains(t.Id) ? Warn : Quiet, Back = t.Id == _strikeTarget ? Picked : NoBack,
            Select = Command("Pick target", () => { Pick(t.Id); Refresh(); }),
        }).ToList(), r => $"{r.Name}|{r.Detail}|{r.Back == (Brush)Picked}");
        double? leaves = null; // minutes until the launchers aimed at move
        var rows = new System.Collections.Generic.List<StrikeRow>();
        var cant = new System.Collections.Generic.List<(string Why, string Name)>();
        if (targets.Count == 0)
        {
            Show(StrikeRows, rows, r => r.Name);
            bool searched = !string.IsNullOrWhiteSpace(_search);
            TargetTitle = searched ? $"No target matches \"{_search.Trim()}\"" : "No targets";
            StrikePreview = searched ? "Only enemy places seen recently, ships in sight and located launchers can be targets." : "No enemy place seen recently and no launchers located.";
            CantReach = ""; FireText = "Fire"; CanFire = false; Note = _fired ?? "";
            return;
        }
        var target = targets.First(t => t.Id == _strikeTarget);
        if (target.Kind == "brigade" && addon.Brigades.FirstOrDefault(b => b.Id == target.Id)?.MoveAtHour is double moves) leaves = Math.Max(0, (moves - now) * 60);
        foreach (var p in data.Pools.Values.Where(p => p.Side == me && Fits(p, target.Kind) && addon.Brigades.Any(b => b.Side == me && b.Stock.ContainsKey(p.Id))).OrderBy(p => p.Label))
        {
            var mine = addon.Brigades.Where(b => !b.Destroyed && b.Side == me && b.Stock.TryGetValue(p.Id, out var r0) && r0 > 0).ToList();
            var inRange = mine.Where(b => Geo.Nm(new Geo(b.Lat, b.Lon), target.At) <= p.RangeNm).ToList();
            var inReach = inRange.Where(b => now >= b.ReadyAtHour && now >= b.MovingUntilHour).ToList();
            int ready = inReach.Sum(b => b.Stock[p.Id]);
            var pool = p;
            if (ready == 0)
            {
                cant.Add(mine.Count == 0 ? ("None left", p.Label)
                    : inRange.Count == 0 ? ("Too far", $"{p.Label} ({mine.Min(b => Geo.Nm(new Geo(b.Lat, b.Lon), target.At)):0} nm away, reaches {p.RangeNm:0})")
                    : ("Reloading or moving", p.Label));
                _counts.Remove(p.Id);
                continue;
            }
            _counts.TryGetValue(p.Id, out var n);
            n = Math.Min(n, ready);
            _counts[p.Id] = n;
            double nm = inReach.Min(b => Geo.Nm(new Geo(b.Lat, b.Lon), target.At));
            double minutes = nm / MissileWar.KnotsOf(sim, p) * 60 + (p.Ballistic ? 6 : 0); // as Launch counts it
            bool late = leaves.HasValue && minutes > leaves.Value;
            void Add(int d) { _counts[pool.Id] = Math.Max(0, Math.Min(ready, _counts[pool.Id] + d)); Refresh(); }
            rows.Add(new StrikeRow
            {
                Name = p.Label, Kind = KindName(p.Kind), Ready = $"{ready} ready   ·   {minutes:0} min flight" + (late ? "   ·   too late, they will have moved" : ""), ReadyBrush = late ? Warn : Ok, Count = n.ToString(),
                MinusFive = Command("Five fewer", () => Add(-5)), Minus = Command("Fewer", () => Add(-1)),
                Plus = Command("More", () => Add(1)), PlusFive = Command("Five more", () => Add(5)),
                All = Command("All", () => { _counts[pool.Id] = _counts[pool.Id] == ready ? 0 : ready; Refresh(); }),
            });
        }
        Show(StrikeRows, rows, r => $"{r.Name}|{r.Ready}|{r.Count}|{target.Id}");
        CantReach = string.Join("\n", cant.GroupBy(c => c.Why).OrderBy(g => g.Key == "Reloading or moving" ? 0 : g.Key == "Too far" ? 1 : 2).Select(g => $"{g.Key}: {string.Join(", ", g.Select(c => c.Name))}"));
        TargetTitle = target.Name;
        var lines = new System.Collections.Generic.List<string>();
        if (target.Kind == "base")
        {
            var b = state.Base(target.Id);
            var seen = sim.Invasions.Known(me, b);
            int bty = addon.Batteries.Count(x => !x.Destroyed && x.BaseId == b.id);
            lines.Add($"Known defences: {Many(seen?.SamSites ?? 0, "SAM site")}, {Many(seen?.Batteries ?? 0, "shore battery", "shore batteries")}, {Many(bty, "missile-defence battery", "missile-defence batteries")}");
            lines.Add($"Last seen there: {seen?.Aircraft ?? 0} aircraft, {Many(seen?.ShipsInPort ?? 0, "ship")} in port");
        }
        else if (target.Kind == "site") { } // the strike order below says it all
        else if (target.Kind == "group")
        {
            var tf = state.TaskForces.FirstOrDefault(t => t.Id.ToString() == target.Id);
            lines.Add($"Ships at sea: {tf?.Ships.Count ?? 0}; only anti-ship missiles (and missiles with their own seeker) are offered. The group keeps moving: slow missiles may arrive where it was.");
        }
        else lines.Add(leaves.HasValue ? $"These launchers are packing up and move in {leaves.Value:0} min: missiles that arrive later all miss."
            : "Located launchers: they move soon after firing, or some hours after being found. Ballistic missiles usually arrive in time, slow ones may not.");
        int total = _counts.Values.Sum();
        // A strike order: what the missiles set would do for it, by the game's own sum.
        var strikeOrder = orders.FirstOrDefault(o => (o.IsSite ? "site" + o.Id : o.BaseId) == target.Id);
        if (strikeOrder != null)
        {
            double weight = _counts.Where(kv => kv.Value > 0 && data.Pools.ContainsKey(kv.Key)).Sum(kv => kv.Value * Weight(sim, data.Pools[kv.Key]));
            lines.Add($"Strike order, {Math.Max(0, (strikeOrder.Deadline - state.Now).TotalHours):0} h left. " + sim.Admiralty.StrikeVerdict(strikeOrder, weight, true, 0, 0).Line);
        }
        if (rows.Count == 0) lines.Add("No missiles of ours can reach it now.");
        StrikePreview = string.Join("\n", lines);
        CanFire = total > 0;
        FireText = total > 0 ? $"Fire {Many(total, "missile")}" : "Fire";
        Note = _fired ?? "The nearest launchers fire. What comes of it is in your messages and under Results.";
    }

    private void Pick(string target) { if (_strikeTarget == target) return; _strikeTarget = target; _counts.Clear(); _fired = null; }

    private static string Many(int n, string one, string more = null) => $"{n} {(n == 1 ? one : more ?? one + "s")}";

    private void Fire()
    {
        var sim = CampaignSession.Sim;
        if (sim == null || _targets.All(t => t.Id != _strikeTarget)) return;
        var state = sim.State;
        var addon = AddonState.For(state);
        var data = MissileData.For(state.Definition?.FilePath);
        var target = _targets.First(t => t.Id == _strikeTarget);
        int site = target.Kind == "brigade" ? addon.Brigades.FirstOrDefault(b => b.Id == target.Id)?.SiteVersion ?? 0 : 0;
        int strikeId = addon.NewId(), fired = 0;
        foreach (var kv in _counts.Where(kv => kv.Value > 0).ToList())
            if (data.Pools.TryGetValue(kv.Key, out var p) && Fits(p, target.Kind))
                fired += MissileWar.Launch(sim, addon, data, p, kv.Value, target.Kind, target.Id, (target.Kind == "brigade" ? target.Name.Substring(target.Name.IndexOf(": ") + 2) : target.Name), target.At, strikeId, site);
        foreach (var s in addon.Salvos.Where(s => s.StrikeId == strikeId)) s.Ordered = true;
        _counts.Clear();
        _fired = fired > 0 ? $"{Many(fired, "missile")} fired at {target.Name}. What comes of it is in your messages and under Results." : "Nothing fired: set how many of each first.";
        Refresh();
    }

    private void FillIntents(DynamicCampaignMod.Core.Sim.CampaignSim sim, AddonState addon)
    {
        IntentRows.Clear();
        double now = MissileWar.Hour(sim.State);
        foreach (var i in addon.Intents.Where(x => x.Status == "Active" && Matches(x.CommanderName, Intents.Describe(x))))
        {
            var ii = i;
            IntentRows.Add(new IntentRow
            {
                Text = $"{i.CommanderName}: {Intents.Describe(i)} — {Math.Max(0, i.DeadlineHour - now):0} h left" + (i.Log.Count > 0 ? $"\n   latest: {i.Log.Last()}" : ""),
                Cancel = Command("Cancel intent", () => { Intents.Cancel(sim, ii); Refresh(); }),
            });
        }
        int active = IntentRows.Count;
        foreach (var i in addon.Intents.Where(x => x.Status != "Active" && x.Report != null).OrderByDescending(x => x.ClosedHour).Take(8))
            IntentRows.Add(new IntentRow { Text = i.Report, CancelVisibility = Visibility.Collapsed });
        Note = "";
    }
}

internal static class CommandWindow
{
    private static Window _window;
    private static CommandWindowModel _model;
    private static ToggleButton _button;

    internal static bool IsOpen => _window != null;

    internal static void Toggle()
    {
        if (_window != null) { Close(); return; }
        try
        {
            var view = XamlLoader.Parse(Markup);
            _model = new CommandWindowModel();
            view.DataContext = _model;
            _window = new Window
            {
                Header = "Staff", Content = view, CanResize = true,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                X = 80f, Y = 70f, Width = 1000f, Height = 660f,
            };
            _window.DataContext = _window;
            // No outer scroller: each tab scrolls its own list (so the mouse wheel works and columns keep their width).
            if (CampaignView.Instance.TryFindResource("WindowLayoutNoScroll") is ControlTemplate noScroll) _window.Template = noScroll;
            _window.Draggable = true;
            _model.Host = view;
            _model.Refresh();
            WindowHostCommands.OpenWindowCommand.Execute(_window, CampaignView.Instance);
        }
        catch (Exception ex) { Plugin.Log.LogError("Staff window: " + ex); _window = null; }
        Sync();
    }

    /// <summary>The Staff window's page about your commander.</summary>
    internal static void OpenForCommand()
    {
        if (_window == null) Toggle();
        if (_model != null) _model.Tab = 6;
    }

    /// <summary>Ctrl + right-click on the map: the Staff window's Orders tab for the area under the cursor.</summary>
    internal static void OpenForArea(string areaId)
    {
        if (_window == null) Toggle();
        try { _model?.ForArea(areaId); } catch (Exception ex) { Plugin.Log.LogWarning("Area orders: " + ex.Message); }
    }

    internal static void Close()
    {
        try { if (_window != null) WindowHostCommands.CloseWindowCommand.Execute(_window, CampaignView.Instance); } catch { }
        _window = null;
        _model = null;
        Sync();
    }

    internal static void Tick()
    {
        if (_window == null) return;
        if (_window.Parent == null && VisualTreeHelper.GetParent(_window) == null) { _window = null; _model = null; Sync(); return; } // closed by its X
        if (++_ticks % 4 == 0) _model?.Refresh();
    }
    private static int _ticks;

    private static void Sync() { if (_button != null) _button.IsChecked = _window != null; }

    /// <summary>Adds a "Staff" button to the foot of the left strategy bar.</summary>
    internal static void AddButton(FrameworkElement strategyView)
    {
        if (!(strategyView is Grid grid)) return;
        var inner = (grid.FindName("Bar") as Border)?.Child as Grid;
        var foot = inner?.Children.OfType<StackPanel>().FirstOrDefault(s => Grid.GetRow(s) == 2);
        if (foot == null) { Plugin.Log.LogWarning("Staff button: strategy bar layout not found"); return; }
        _button = new ToggleButton { Focusable = false, Tag = "Staff", ToolTip = "Staff: missile strikes, munitions production, supply, and orders to your commanders.\nCtrl + right-click on the map: an order for the bases and groups in that area." };
        if (inner.TryFindResource("BarRow") is Style style) _button.Style = style;
        var glyph = new Path { Data = Geometry.Parse("M 3,20 L 12,4 L 21,20 Z M 8,16 L 16,16"), Width = 24f, Height = 24f, Stretch = Stretch.Uniform };
        if (inner.TryFindResource("Glyph") is Style g) glyph.Style = g;
        var content = new Grid();
        content.Children.Add(glyph);
        _button.Content = content;
        _button.Click += (s, e) => Toggle();
        foot.Children.Insert(Math.Min(1, foot.Children.Count), _button);
        Sync();
    }

    private const string Markup = @"
<Grid xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""10"" MinWidth=""700"">
  <Grid.Resources>
    <Style x:Key=""P27Button"" TargetType=""Button"">
      <Setter Property=""Foreground"" Value=""#FFE4E6E8""/>
      <Setter Property=""FontSize"" Value=""12""/>
      <Setter Property=""Focusable"" Value=""False""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""Back"" Background=""#FF353A41"" BorderBrush=""#FF4E555E"" BorderThickness=""1"" Padding=""8,2"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Back"" Property=""Background"" Value=""#FF4A525C""/><Setter TargetName=""Back"" Property=""BorderBrush"" Value=""#FFD9A441""/></Trigger>
              <Trigger Property=""IsPressed"" Value=""True""><Setter TargetName=""Back"" Property=""Background"" Value=""#FF5C6672""/></Trigger>
              <Trigger Property=""IsEnabled"" Value=""False""><Setter TargetName=""Back"" Property=""Opacity"" Value=""0.4""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key=""Tab"" TargetType=""Button"">
      <Setter Property=""Focusable"" Value=""False""/><Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""Template""><Setter.Value><ControlTemplate TargetType=""Button"">
        <Border x:Name=""Over"" Background=""Transparent""><ContentPresenter/></Border>
        <ControlTemplate.Triggers><Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Over"" Property=""Background"" Value=""#FF30363D""/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key=""P27Fire"" TargetType=""Button"">
      <Setter Property=""Foreground"" Value=""White""/><Setter Property=""FontSize"" Value=""14""/><Setter Property=""FontWeight"" Value=""Bold""/><Setter Property=""Focusable"" Value=""False""/>
      <Setter Property=""Template""><Setter.Value><ControlTemplate TargetType=""Button"">
        <Border x:Name=""Back"" Background=""#FF8E3B32"" BorderBrush=""#FFC0594D"" BorderThickness=""1"" Padding=""14,2""><ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/></Border>
        <ControlTemplate.Triggers>
          <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Back"" Property=""Background"" Value=""#FFAA493E""/></Trigger>
          <Trigger Property=""IsEnabled"" Value=""False""><Setter TargetName=""Back"" Property=""Opacity"" Value=""0.35""/></Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate></Setter.Value></Setter>
    </Style>
    <Style x:Key=""GameButton"" TargetType=""Button"" BasedOn=""{StaticResource P27Button}""/>
    <Style x:Key=""Label"" TargetType=""TextBlock""><Setter Property=""FontSize"" Value=""11""/><Setter Property=""Foreground"" Value=""#FF8A9097""/></Style>
    <Style x:Key=""Body"" TargetType=""TextBlock""><Setter Property=""FontSize"" Value=""12""/><Setter Property=""Foreground"" Value=""#FFE4E6E8""/></Style>
  </Grid.Resources>
  <Grid.RowDefinitions><RowDefinition Height=""Auto""/><RowDefinition Height=""*""/><RowDefinition Height=""Auto""/></Grid.RowDefinitions>
  <Border Grid.Row=""0"" BorderBrush=""#FF3A4047"" BorderThickness=""0,0,0,1"" Margin=""0,0,0,10"">
    <Grid>
      <Grid.ColumnDefinitions><ColumnDefinition Width=""Auto""/><ColumnDefinition Width=""*""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
      <StackPanel Orientation=""Horizontal"">
      <Button Style=""{StaticResource Tab}"" Command=""{Binding TabStrike}"" ToolTip=""Fire at a target, read what strikes did, and see your launchers"">
        <Grid><TextBlock Text=""Missile strikes"" FontSize=""14"" Foreground=""#FFB8BDC3"" Margin=""14,7""/>
          <Border Visibility=""{Binding StrikePageVisibility}"" Background=""#FF353A41"" BorderBrush=""#FFD9A441"" BorderThickness=""0,0,0,2""><TextBlock Text=""Missile strikes"" FontSize=""14"" Foreground=""White"" Margin=""14,7,14,5""/></Border></Grid>
      </Button>
      <Button Style=""{StaticResource Tab}"" Command=""{Binding TabProduction}"" ToolTip=""How many missiles are made, and rush orders"">
        <Grid><TextBlock Text=""Production"" FontSize=""14"" Foreground=""#FFB8BDC3"" Margin=""14,7""/>
          <Border Visibility=""{Binding ProductionVisibility}"" Background=""#FF353A41"" BorderBrush=""#FFD9A441"" BorderThickness=""0,0,0,2""><TextBlock Text=""Production"" FontSize=""14"" Foreground=""White"" Margin=""14,7,14,5""/></Border></Grid>
      </Button>
      <Button Style=""{StaticResource Tab}"" Command=""{Binding TabLogistics}"" ToolTip=""Convoys and airlifts to places that run low"">
        <Grid><TextBlock Text=""Supply"" FontSize=""14"" Foreground=""#FFB8BDC3"" Margin=""14,7""/>
          <Border Visibility=""{Binding LogisticsVisibility}"" Background=""#FF353A41"" BorderBrush=""#FFD9A441"" BorderThickness=""0,0,0,2""><TextBlock Text=""Supply"" FontSize=""14"" Foreground=""White"" Margin=""14,7,14,5""/></Border></Grid>
      </Button>
      <Button Style=""{StaticResource Tab}"" Command=""{Binding TabIntents}"" ToolTip=""Give a commander, an area or the whole theatre an order; running orders and their reports"">
        <Grid><TextBlock Text=""Orders"" FontSize=""14"" Foreground=""#FFB8BDC3"" Margin=""14,7""/>
          <Border Visibility=""{Binding IntentsVisibility}"" Background=""#FF353A41"" BorderBrush=""#FFD9A441"" BorderThickness=""0,0,0,2""><TextBlock Text=""Orders"" FontSize=""14"" Foreground=""White"" Margin=""14,7,14,5""/></Border></Grid>
      </Button>
      </StackPanel>
      <TextBlock Grid.Column=""1"" Text=""{Binding Header}"" Foreground=""#FFD9A441"" FontSize=""12"" VerticalAlignment=""Center"" HorizontalAlignment=""Center"" TextWrapping=""Wrap"" Margin=""10,0""/>
      <StackPanel Grid.Column=""2"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
        <Button Style=""{StaticResource P27Button}"" Content=""Where are my units"" Command=""{Binding OpenOverview}"" Margin=""0,0,4,0"" ToolTip=""A list of your ships, aircraft and batteries by place, with what is damaged""/>
        <Button Style=""{StaticResource P27Button}"" Content=""{Binding CommanderText}"" Command=""{Binding TabCommand}"" ToolTip=""What your commander's branch, strengths and flaw do""/>
      </StackPanel>
    </Grid>
  </Border>
  <Grid Grid.Row=""1"">
    <Grid Visibility=""{Binding StrikePageVisibility}"">
      <Grid.RowDefinitions><RowDefinition Height=""Auto""/><RowDefinition Height=""*""/></Grid.RowDefinitions>
      <Grid Margin=""0,0,0,8"">
        <StackPanel Orientation=""Horizontal"">
        <Button Style=""{StaticResource Tab}"" Command=""{Binding TabStrike}"" ToolTip=""Pick a target and set how many missiles to fire"" Margin=""0,0,4,0"">
          <Grid><Border BorderBrush=""#FF4E555E"" BorderThickness=""1"" Padding=""12,3""><TextBlock Text=""New strike"" FontSize=""12"" Foreground=""#FFB8BDC3""/></Border>
            <Border Visibility=""{Binding StrikeVisibility}"" Background=""#FF4A402C"" BorderBrush=""#FFD9A441"" BorderThickness=""1"" Padding=""12,3""><TextBlock Text=""New strike"" FontSize=""12"" Foreground=""White""/></Border></Grid>
        </Button>
        <Button Style=""{StaticResource Tab}"" Command=""{Binding TabStrikes}"" ToolTip=""What our strikes and theirs did"" Margin=""0,0,4,0"">
          <Grid><Border BorderBrush=""#FF4E555E"" BorderThickness=""1"" Padding=""12,3""><TextBlock Text=""Results"" FontSize=""12"" Foreground=""#FFB8BDC3""/></Border>
            <Border Visibility=""{Binding StrikesVisibility}"" Background=""#FF4A402C"" BorderBrush=""#FFD9A441"" BorderThickness=""1"" Padding=""12,3""><TextBlock Text=""Results"" FontSize=""12"" Foreground=""White""/></Border></Grid>
        </Button>
        <Button Style=""{StaticResource Tab}"" Command=""{Binding TabForces}"" ToolTip=""Missile brigades and missile-defence batteries, and what they have left"" Margin=""0,0,4,0"">
          <Grid><Border BorderBrush=""#FF4E555E"" BorderThickness=""1"" Padding=""12,3""><TextBlock Text=""Our launchers"" FontSize=""12"" Foreground=""#FFB8BDC3""/></Border>
            <Border Visibility=""{Binding ForcesVisibility}"" Background=""#FF4A402C"" BorderBrush=""#FFD9A441"" BorderThickness=""1"" Padding=""12,3""><TextBlock Text=""Our launchers"" FontSize=""12"" Foreground=""White""/></Border></Grid>
        </Button>
        </StackPanel>
        <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"">
        <TextBlock Text=""Search"" Style=""{StaticResource Label}"" VerticalAlignment=""Center"" Margin=""0,0,6,0""/>
        <TextBox Text=""{Binding Search, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"" Width=""200"" VerticalAlignment=""Center"" ToolTip=""A place, missile, brigade or group; e.g. Shanghai""/>
        <Button Style=""{StaticResource P27Button}"" Content=""x"" Command=""{Binding ClearSearch}"" Margin=""2,0,0,0"" ToolTip=""Clear the search""/>
        </StackPanel>
      </Grid>
      <Grid Grid.Row=""1"" Visibility=""{Binding StrikeVisibility}"">
        <Grid.ColumnDefinitions><ColumnDefinition Width=""290""/><ColumnDefinition Width=""12""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
        <Border Background=""#FF24282D"">
          <ScrollViewer VerticalScrollBarVisibility=""Auto"">
            <ItemsControl ItemsSource=""{Binding StrikeTargets}"">
              <ItemsControl.ItemTemplate><DataTemplate>
                <Button Style=""{StaticResource Tab}"" Command=""{Binding Select}"" HorizontalContentAlignment=""Stretch"">
                  <Border Background=""{Binding Back}"" BorderBrush=""#FF30353B"" BorderThickness=""0,0,0,1"" Padding=""10,5"">
                    <StackPanel>
                      <TextBlock Text=""{Binding Name}"" Foreground=""#FFE4E6E8"" FontSize=""13"" TextTrimming=""CharacterEllipsis""/>
                      <TextBlock Text=""{Binding Detail}"" Foreground=""{Binding DetailBrush}"" FontSize=""11""/>
                    </StackPanel>
                  </Border>
                </Button>
              </DataTemplate></ItemsControl.ItemTemplate>
            </ItemsControl>
          </ScrollViewer>
        </Border>
        <Grid Grid.Column=""2"">
          <Grid.RowDefinitions><RowDefinition Height=""Auto""/><RowDefinition Height=""*""/><RowDefinition Height=""Auto""/></Grid.RowDefinitions>
          <StackPanel Margin=""0,0,0,8"">
            <TextBlock Text=""{Binding TargetTitle}"" Foreground=""White"" FontSize=""18"" FontWeight=""Bold"" TextWrapping=""Wrap""/>
            <TextBlock Text=""{Binding StrikePreview}"" Foreground=""#FFB8BDC3"" FontSize=""12"" TextWrapping=""Wrap"" Margin=""0,2,0,0""/>
          </StackPanel>
          <ScrollViewer Grid.Row=""1"" VerticalScrollBarVisibility=""Auto"">
            <StackPanel>
              <ItemsControl ItemsSource=""{Binding StrikeRows}"">
                <ItemsControl.ItemTemplate><DataTemplate>
                  <Border BorderBrush=""#FF30353B"" BorderThickness=""0,0,0,1"" Padding=""0,5"">
                    <Grid>
                      <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""Auto""/><ColumnDefinition Width=""54""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                      <StackPanel VerticalAlignment=""Center"">
                        <StackPanel Orientation=""Horizontal"">
                          <TextBlock Text=""{Binding Name}"" Foreground=""#FFE4E6E8"" FontSize=""14""/>
                          <TextBlock Text=""{Binding Kind}"" Foreground=""#FF8A9097"" FontSize=""11"" VerticalAlignment=""Center"" Margin=""8,1,0,0""/>
                        </StackPanel>
                        <TextBlock Text=""{Binding Ready}"" Foreground=""{Binding ReadyBrush}"" FontSize=""12"" TextWrapping=""Wrap""/>
                      </StackPanel>
                      <StackPanel Grid.Column=""1"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
                        <Button Style=""{StaticResource P27Button}"" Content=""−5"" Command=""{Binding MinusFive}"" Width=""36"" Height=""26"" Margin=""0,0,2,0""/>
                        <Button Style=""{StaticResource P27Button}"" Content=""−1"" Command=""{Binding Minus}"" Width=""36"" Height=""26""/>
                      </StackPanel>
                      <TextBlock Grid.Column=""2"" Text=""{Binding Count}"" Foreground=""#FFD9A441"" FontSize=""18"" FontWeight=""Bold"" VerticalAlignment=""Center"" HorizontalAlignment=""Center""/>
                      <StackPanel Grid.Column=""3"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
                        <Button Style=""{StaticResource P27Button}"" Content=""+1"" Command=""{Binding Plus}"" Width=""36"" Height=""26"" Margin=""0,0,2,0""/>
                        <Button Style=""{StaticResource P27Button}"" Content=""+5"" Command=""{Binding PlusFive}"" Width=""36"" Height=""26"" Margin=""0,0,2,0""/>
                        <Button Style=""{StaticResource P27Button}"" Content=""All"" Command=""{Binding All}"" Width=""40"" Height=""26"" ToolTip=""All that are ready; again for none""/>
                      </StackPanel>
                    </Grid>
                  </Border>
                </DataTemplate></ItemsControl.ItemTemplate>
              </ItemsControl>
              <TextBlock Text=""{Binding CantReach}"" Foreground=""#FF8A9097"" FontSize=""11"" TextWrapping=""Wrap"" Margin=""0,10,0,0""/>
            </StackPanel>
          </ScrollViewer>
          <StackPanel Grid.Row=""2"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,8,0,0"">
            <Button Style=""{StaticResource P27Button}"" Content=""Clear"" Command=""{Binding ClearCounts}"" IsEnabled=""{Binding CanFire}"" MinWidth=""70"" Height=""30"" Margin=""0,0,6,0""/>
            <Button Style=""{StaticResource P27Fire}"" Content=""{Binding FireText}"" Command=""{Binding FireCommand}"" IsEnabled=""{Binding CanFire}"" MinWidth=""150"" Height=""30""/>
          </StackPanel>
        </Grid>
      </Grid>
      <ScrollViewer Grid.Row=""1"" Visibility=""{Binding StrikesVisibility}"" VerticalScrollBarVisibility=""Auto"">
        <ItemsControl ItemsSource=""{Binding ResultRows}"">
          <ItemsControl.ItemTemplate><DataTemplate>
            <Border BorderBrush=""#FF30353B"" BorderThickness=""0,0,0,1"" Padding=""0,5"">
              <Grid>
                <Grid.ColumnDefinitions><ColumnDefinition Width=""100""/><ColumnDefinition Width=""60""/><ColumnDefinition Width=""*""/></Grid.ColumnDefinitions>
                <TextBlock Text=""{Binding When}"" Foreground=""#FF8A9097"" FontSize=""12""/>
                <TextBlock Grid.Column=""1"" Text=""{Binding Who}"" Foreground=""{Binding WhoBrush}"" FontSize=""12"" FontWeight=""Bold""/>
                <TextBlock Grid.Column=""2"" Text=""{Binding Text}"" Foreground=""#FFE4E6E8"" FontSize=""12"" TextWrapping=""Wrap""/>
              </Grid>
            </Border>
          </DataTemplate></ItemsControl.ItemTemplate>
        </ItemsControl>
      </ScrollViewer>
      <ScrollViewer Grid.Row=""1"" Visibility=""{Binding ForcesVisibility}"" VerticalScrollBarVisibility=""Auto"">
        <ItemsControl ItemsSource=""{Binding LauncherRows}"">
          <ItemsControl.ItemTemplate><DataTemplate>
            <StackPanel>
              <TextBlock Text=""{Binding Heading}"" Visibility=""{Binding HeadingVisibility}"" FontSize=""12"" FontWeight=""Bold"" Foreground=""#FFD9A441"" Margin=""0,8,0,3""/>
              <Border Visibility=""{Binding LineVisibility}"" BorderBrush=""#FF30353B"" BorderThickness=""0,0,0,1"" Padding=""0,4"">
                <Grid>
                  <Grid.ColumnDefinitions><ColumnDefinition Width=""270""/><ColumnDefinition Width=""*""/><ColumnDefinition Width=""190""/></Grid.ColumnDefinitions>
                  <TextBlock Text=""{Binding Name}"" Foreground=""#FFE4E6E8"" FontSize=""13"" TextWrapping=""Wrap"" Margin=""0,0,8,0""/>
                  <TextBlock Grid.Column=""1"" Text=""{Binding Detail}"" Foreground=""#FFB8BDC3"" FontSize=""12"" TextWrapping=""Wrap"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                  <TextBlock Grid.Column=""2"" Text=""{Binding State}"" Foreground=""{Binding StateBrush}"" FontSize=""12"" TextWrapping=""Wrap"" VerticalAlignment=""Center""/>
                </Grid>
              </Border>
            </StackPanel>
          </DataTemplate></ItemsControl.ItemTemplate>
        </ItemsControl>
      </ScrollViewer>
    </Grid>
    <Grid Visibility=""{Binding ProductionVisibility}"">
      <Grid.RowDefinitions><RowDefinition Height=""Auto""/><RowDefinition Height=""Auto""/><RowDefinition Height=""Auto""/><RowDefinition Height=""*""/></Grid.RowDefinitions>
      <Grid Grid.Row=""0"" Margin=""0,0,0,8"">
        <StackPanel Orientation=""Horizontal"">
          <Button Style=""{StaticResource P27Button}"" Content=""{Binding LowText}"" Command=""{Binding ToggleLow}"" Margin=""0,0,8,0"" ToolTip=""Under ten days left at last week's use, or under a fifth of the war's first stock""/>
          <Border Background=""Transparent"" ToolTip=""{Binding ProductionIntro}""><TextBlock Text=""How does this work?"" Foreground=""#FF8FC1E8"" FontSize=""12"" VerticalAlignment=""Center""/></Border>
        </StackPanel>
        <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"">
        <TextBlock Text=""Search"" Style=""{StaticResource Label}"" VerticalAlignment=""Center"" Margin=""0,0,6,0""/>
        <TextBox Text=""{Binding Search, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"" Width=""200"" VerticalAlignment=""Center"" ToolTip=""A missile, its kind or a nation""/>
        <Button Style=""{StaticResource P27Button}"" Content=""x"" Command=""{Binding ClearSearch}"" Margin=""2,0,0,0"" ToolTip=""Clear the search""/>
        </StackPanel>
      </Grid>
      <Grid Grid.Row=""1"" Margin=""0,0,0,8"">
        <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
        <TextBlock Text=""{Binding BoardState}"" TextWrapping=""Wrap"" Foreground=""#FFE4E6E8"" FontSize=""12"" VerticalAlignment=""Center""/>
        <Button Grid.Column=""1"" Style=""{StaticResource P27Button}"" Content=""{Binding BoardText}"" Command=""{Binding BoardCommand}"" Margin=""8,0,0,0""
                ToolTip=""A standing intent for the munitions board (30 days): it speeds up lines with under 10 days of cover, slows lines with plenty, and rush-orders below 3 days""/>
      </Grid>
      <Grid Grid.Row=""2"" Margin=""0,0,0,2"">
        <Grid.ColumnDefinitions><ColumnDefinition Width=""190""/><ColumnDefinition Width=""95""/><ColumnDefinition Width=""170""/><ColumnDefinition Width=""110""/><ColumnDefinition Width=""90""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
        <TextBlock Grid.Column=""0"" Text=""TYPE"" FontSize=""11"" Foreground=""#FF8A9097""/>
        <TextBlock Grid.Column=""1"" Text=""STOCK"" FontSize=""11"" Foreground=""#FF8A9097"" ToolTip=""Missiles: rounds in the national stock and with the launchers. Interceptors: the national reserve, and below it what ships and batteries already carry""/>
        <TextBlock Grid.Column=""2"" Text=""OUTPUT"" FontSize=""11"" Foreground=""#FF8A9097"" ToolTip=""Rounds made a day; the squares are the output level (5 of 10 is normal)""/>
        <TextBlock Grid.Column=""3"" Text=""LASTS"" FontSize=""11"" Foreground=""#FF8A9097"" ToolTip=""How long the stock holds at last week's use, net of output""/>
        <TextBlock Grid.Column=""4"" Text=""COST"" FontSize=""11"" Foreground=""#FF8A9097"" ToolTip=""Points a day for this line at its output level""/>
      </Grid>
      <ScrollViewer Grid.Row=""3"" VerticalScrollBarVisibility=""Auto"">
        <ItemsControl ItemsSource=""{Binding Production}"">
          <ItemsControl.ItemTemplate><DataTemplate>
            <StackPanel>
              <TextBlock Text=""{Binding Heading}"" Visibility=""{Binding HeadingVisibility}"" FontSize=""12"" FontWeight=""Bold"" Foreground=""#FFD9A441"" Margin=""0,10,0,3""/>
              <Border Visibility=""{Binding LineVisibility}"" BorderBrush=""#FF30353B"" BorderThickness=""0,0,0,1"" Padding=""0,3"" Background=""Transparent"" ToolTip=""{Binding Tip}"">
                <Grid>
                  <Grid.ColumnDefinitions><ColumnDefinition Width=""190""/><ColumnDefinition Width=""95""/><ColumnDefinition Width=""170""/><ColumnDefinition Width=""110""/><ColumnDefinition Width=""90""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
                  <StackPanel Grid.Column=""0"" VerticalAlignment=""Center"">
                    <TextBlock Text=""{Binding Name}"" Foreground=""#FFE4E6E8"" FontSize=""13""/>
                    <TextBlock Text=""{Binding Kind}"" Foreground=""#FF8A9097"" FontSize=""11""/>
                  </StackPanel>
                  <TextBlock Grid.Column=""1"" Text=""{Binding Stock}"" Foreground=""#FFE4E6E8"" FontSize=""12"" VerticalAlignment=""Center""/>
                  <StackPanel Grid.Column=""2"" VerticalAlignment=""Center"">
                    <TextBlock Text=""{Binding Output}"" Foreground=""#FFE4E6E8"" FontSize=""12""/>
                    <TextBlock Text=""{Binding Pips}"" Foreground=""#FF8A9097"" FontSize=""11""/>
                    <TextBlock Text=""{Binding Pending}"" Foreground=""#FF8FC1E8"" FontSize=""11"" TextWrapping=""Wrap""/>
                  </StackPanel>
                  <TextBlock Grid.Column=""3"" Text=""{Binding Cover}"" Foreground=""{Binding CoverBrush}"" FontSize=""12"" VerticalAlignment=""Center"" TextWrapping=""Wrap""/>
                  <TextBlock Grid.Column=""4"" Text=""{Binding Cost}"" Foreground=""#FFB8BDC3"" FontSize=""12"" VerticalAlignment=""Center"" TextWrapping=""Wrap""/>
                  <StackPanel Grid.Column=""5"" Orientation=""Horizontal"" VerticalAlignment=""Center"" Margin=""8,0,0,0"">
                    <Button Style=""{StaticResource P27Button}"" Content=""{Binding DownText}"" Command=""{Binding Down}"" Margin=""0,0,3,0"" ToolTip=""One output level down (takes effect in 1 day)""/>
                    <Button Style=""{StaticResource P27Button}"" Content=""{Binding UpText}"" Command=""{Binding Up}"" Margin=""0,0,8,0"" ToolTip=""One output level up (takes effect in 3 days)""/>
                    <Button Style=""{StaticResource P27Button}"" Content=""{Binding EmergencyText}"" Command=""{Binding Emergency}"" ToolTip=""{Binding EmergencyTip}""/>
                  </StackPanel>
                </Grid>
              </Border>
            </StackPanel>
          </DataTemplate></ItemsControl.ItemTemplate>
        </ItemsControl>
      </ScrollViewer>
    </Grid>
    <Grid Visibility=""{Binding LogisticsVisibility}"">
      <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""12""/><ColumnDefinition Width=""340""/></Grid.ColumnDefinitions>
      <Grid Grid.Column=""0"">
        <Grid.RowDefinitions><RowDefinition Height=""Auto""/><RowDefinition Height=""Auto""/><RowDefinition Height=""*""/></Grid.RowDefinitions>
        <Grid Margin=""0,0,0,8"">
          <Button Style=""{StaticResource P27Button}"" Content=""{Binding FilterText}"" Command=""{Binding ToggleShort}"" HorizontalAlignment=""Left""/>
          <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"">
          <TextBlock Text=""Search"" Style=""{StaticResource Label}"" VerticalAlignment=""Center"" Margin=""0,0,6,0""/>
        <TextBox Text=""{Binding Search, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"" Width=""150"" VerticalAlignment=""Center"" ToolTip=""A place""/>
        <Button Style=""{StaticResource P27Button}"" Content=""x"" Command=""{Binding ClearSearch}"" Margin=""2,0,0,0"" ToolTip=""Clear the search""/>
          </StackPanel>
        </Grid>
        <Grid Grid.Row=""1"" Margin=""0,0,0,2"">
          <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""100""/><ColumnDefinition Width=""100""/><ColumnDefinition Width=""200""/></Grid.ColumnDefinitions>
          <TextBlock Text=""PLACE"" FontSize=""11"" Foreground=""#FF8A9097""/>
          <TextBlock Grid.Column=""1"" Text=""FUEL"" FontSize=""11"" Foreground=""#FF8A9097""/>
          <TextBlock Grid.Column=""2"" Text=""WEAPONS"" FontSize=""11"" Foreground=""#FF8A9097""/>
        </Grid>
        <ScrollViewer Grid.Row=""2"" VerticalScrollBarVisibility=""Auto"">
          <ItemsControl ItemsSource=""{Binding Logistics}"">
            <ItemsControl.ItemTemplate><DataTemplate>
              <Grid>
              <Button Command=""{Binding Select}"" Focusable=""False"" HorizontalContentAlignment=""Stretch"" Cursor=""Hand"">
                <Button.Template><ControlTemplate TargetType=""Button""><ContentPresenter/></ControlTemplate></Button.Template>
                <Border Background=""{Binding Back}"" BorderBrush=""#FF30353B"" BorderThickness=""0,0,0,1"" Padding=""4,4"">
                  <Grid>
                    <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""100""/><ColumnDefinition Width=""100""/><ColumnDefinition Width=""200""/></Grid.ColumnDefinitions>
                    <StackPanel>
                      <TextBlock Text=""{Binding Name}"" Foreground=""#FFE4E6E8"" FontSize=""13""/>
                      <TextBlock Text=""{Binding Kind}"" Foreground=""#FF8A9097"" FontSize=""11""/>
                      <TextBlock Text=""{Binding Incoming}"" Foreground=""#FF8FC1E8"" FontSize=""11""/>
                    </StackPanel>
                    <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"">
                      <TextBlock Text=""{Binding Fuel}"" Foreground=""{Binding FuelBrush}"" FontSize=""12""/>
                      <Grid Width=""80"" Height=""3"" HorizontalAlignment=""Left""><Border Background=""#FF3A3F46""/><Border Background=""{Binding FuelBrush}"" Width=""{Binding FuelWidth}"" HorizontalAlignment=""Left""/></Grid>
                    </StackPanel>
                    <StackPanel Grid.Column=""2"" VerticalAlignment=""Center"">
                      <TextBlock Text=""{Binding Weapons}"" Foreground=""{Binding WeaponsBrush}"" FontSize=""12""/>
                      <Grid Width=""80"" Height=""3"" HorizontalAlignment=""Left""><Border Background=""#FF3A3F46""/><Border Background=""{Binding WeaponsBrush}"" Width=""{Binding WeaponsWidth}"" HorizontalAlignment=""Left""/></Grid>
                    </StackPanel>
                  </Grid>
                </Border>
              </Button>
              <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,4,0"">
                <Button Style=""{StaticResource P27Button}"" Content=""{Binding ConvoyText}"" Command=""{Binding Convoy}"" Visibility=""{Binding ConvoyVisibility}"" Margin=""0,0,4,0""
                        ToolTip=""Buy and sail a convoy with all this place lacks""/>
                <Button Style=""{StaticResource P27Button}"" Content=""Airlift"" Command=""{Binding Airlift}""
                        ToolTip=""Our nearest ready transports fly in the weapons and aviation fuel it lacks most""/>
              </StackPanel>
              </Grid>
            </DataTemplate></ItemsControl.ItemTemplate>
          </ItemsControl>
        </ScrollViewer>
      </Grid>
      <Border Grid.Column=""2"" Background=""#FF24282D"" Padding=""10"">
        <Grid>
          <TextBlock Text=""Pick a place on the left to send it supplies."" Foreground=""#FF8A9097"" TextWrapping=""Wrap"" FontSize=""12""/>
          <Grid Visibility=""{Binding DetailVisibility}"" Background=""#FF24282D"">
            <Grid.RowDefinitions><RowDefinition Height=""Auto""/><RowDefinition Height=""Auto""/><RowDefinition Height=""*""/><RowDefinition Height=""Auto""/><RowDefinition Height=""Auto""/><RowDefinition Height=""Auto""/><RowDefinition Height=""Auto""/></Grid.RowDefinitions>
            <TextBlock Grid.Row=""0"" Text=""{Binding PlaceTitle}"" Foreground=""White"" FontSize=""16"" FontWeight=""Bold"" TextWrapping=""Wrap""/>
            <TextBlock Grid.Row=""1"" Text=""{Binding PlaceInfo}"" Foreground=""#FF8A9097"" FontSize=""11"" TextWrapping=""Wrap"" Margin=""0,0,0,8""/>
            <ScrollViewer Grid.Row=""2"" VerticalScrollBarVisibility=""Auto"">
              <ItemsControl ItemsSource=""{Binding Cargo}"">
                <ItemsControl.ItemTemplate><DataTemplate>
                  <CheckBox IsChecked=""{Binding Include, Mode=TwoWay}"" Margin=""0,2"" Focusable=""False"">
                    <StackPanel Margin=""4,0,0,0"">
                      <TextBlock Text=""{Binding Name}"" Foreground=""#FFE4E6E8"" FontSize=""12""/>
                      <TextBlock Text=""{Binding Detail}"" Foreground=""{Binding Brush}"" FontSize=""11""/>
                    </StackPanel>
                  </CheckBox>
                </DataTemplate></ItemsControl.ItemTemplate>
              </ItemsControl>
            </ScrollViewer>
            <TextBlock Grid.Row=""3"" Text=""{Binding ShareText}"" Foreground=""#FFE4E6E8"" FontSize=""12"" Margin=""0,8,0,2""/>
            <StackPanel Grid.Row=""4"" Orientation=""Horizontal"">
              <Button Style=""{StaticResource P27Button}"" Content=""A quarter"" Command=""{Binding Share25}"" Margin=""0,0,4,0""/>
              <Button Style=""{StaticResource P27Button}"" Content=""Half"" Command=""{Binding Share50}"" Margin=""0,0,4,0""/>
              <Button Style=""{StaticResource P27Button}"" Content=""All it lacks"" Command=""{Binding Share100}""/>
            </StackPanel>
            <TextBlock Grid.Row=""5"" Text=""{Binding CargoPrice}"" Foreground=""#FFB8BDC3"" FontSize=""12"" TextWrapping=""Wrap"" Margin=""0,8""/>
            <StackPanel Grid.Row=""6"" Orientation=""Horizontal"">
              <Button Style=""{StaticResource P27Button}"" Content=""Buy convoy"" Command=""{Binding SendConvoy}"" Margin=""0,0,6,0""
                      ToolTip=""Buy and sail a convoy with the ticked supplies to this place's port""/>
              <Button Style=""{StaticResource P27Button}"" Content=""Call airlift"" Command=""{Binding SendAirlift}""
                      ToolTip=""Our nearest ready transports fly in the weapons and aviation fuel it lacks most (the airlift picks its own load)""/>
            </StackPanel>
          </Grid>
        </Grid>
      </Border>
    </Grid>
    <ScrollViewer Visibility=""{Binding CommandVisibility}"" VerticalScrollBarVisibility=""Auto"">
      <StackPanel>
        <TextBlock Text=""{Binding CommandText}"" TextWrapping=""Wrap"" Foreground=""#FFE4E6E8"" FontSize=""13""/>
        <StackPanel Visibility=""{Binding PickVisibility}"" Margin=""0,14,0,0"">
          <TextBlock Text=""{Binding StrengthNote}"" TextWrapping=""Wrap"" Foreground=""#FFD9A441"" FontSize=""12"" Margin=""0,0,0,4""/>
          <ComboBox BorderBrush=""#FFD9A441"" BorderThickness=""1"" ItemsSource=""{Binding StrengthChoices}"" SelectedIndex=""{Binding SelectedStrength, Mode=TwoWay}"" Visibility=""{Binding StrengthPickVisibility}"" Margin=""0,2,0,6""/>
          <ComboBox BorderBrush=""#FFD9A441"" BorderThickness=""1"" ItemsSource=""{Binding FlawChoices}"" SelectedIndex=""{Binding SelectedFlaw, Mode=TwoWay}"" Visibility=""{Binding FlawPickVisibility}"" Margin=""0,2,0,6""/>
          <Button Style=""{StaticResource P27Button}"" Content=""{Binding TakeText}"" Command=""{Binding TakeStrength}"" HorizontalAlignment=""Left""/>
        </StackPanel>
      </StackPanel>
    </ScrollViewer>
    <ScrollViewer Visibility=""{Binding IntentsVisibility}"" VerticalScrollBarVisibility=""Auto"">
      <StackPanel>
      <Border Background=""#FF24282D"" Padding=""10"" Margin=""0,0,0,10"">
        <StackPanel>
          <TextBlock Text=""FOR"" FontSize=""11"" Foreground=""#FF8A9097""/>
          <ComboBox BorderBrush=""#FFD9A441"" BorderThickness=""1"" ItemsSource=""{Binding ScopeChoices}"" SelectedIndex=""{Binding SelectedScope, Mode=TwoWay}"" Margin=""0,2,0,6""
                    ToolTip=""Only the bases and groups in or near this area take part (Ctrl + right-click on the map opens this for the area under the cursor)""/>
          <Grid Margin=""0,2,0,2"">
            <TextBlock Text=""GIVE AN ORDER TO"" FontSize=""11"" Foreground=""#FF8A9097"" VerticalAlignment=""Center""/>
            <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"">
            <TextBlock Text=""Search commanders and orders"" Style=""{StaticResource Label}"" VerticalAlignment=""Center"" Margin=""0,0,6,0""/>
        <TextBox Text=""{Binding Search, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"" Width=""200"" VerticalAlignment=""Center"" ToolTip=""A name, place, nation or group""/>
        <Button Style=""{StaticResource P27Button}"" Content=""x"" Command=""{Binding ClearSearch}"" Margin=""2,0,0,0"" ToolTip=""Clear the search""/>
            </StackPanel>
          </Grid>
          <ComboBox BorderBrush=""#FFD9A441"" BorderThickness=""1"" ItemsSource=""{Binding CommanderChoices}"" SelectedIndex=""{Binding SelectedCommander, Mode=TwoWay}"" Margin=""0,2,0,6""
                    ToolTip=""Theatre staff orders reach every command (e.g. all air bases run CAP 24/7); the search box narrows this list""/>
          <ContentControl Content=""{Binding OrderPanel}""/>
        </StackPanel>
      </Border>
      <TextBlock Text=""RUNNING ORDERS AND LAST REPORTS"" FontSize=""11"" Foreground=""#FF8A9097"" Margin=""0,0,0,4""/>
      <ItemsControl ItemsSource=""{Binding IntentRows}"">
        <ItemsControl.ItemTemplate><DataTemplate>
          <Grid Margin=""0,2"">
            <Grid.ColumnDefinitions><ColumnDefinition Width=""*""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
            <TextBlock Text=""{Binding Text}"" TextWrapping=""Wrap"" Foreground=""#FFE4E6E8""/>
            <Button Grid.Column=""1"" Style=""{StaticResource P27Button}"" Content=""Cancel"" Command=""{Binding Cancel}"" Visibility=""{Binding CancelVisibility}"" VerticalAlignment=""Top""/>
          </Grid>
        </DataTemplate></ItemsControl.ItemTemplate>
      </ItemsControl>
      </StackPanel>
    </ScrollViewer>
  </Grid>
  <TextBlock Grid.Row=""2"" Text=""{Binding Note}"" FontSize=""12"" TextWrapping=""Wrap"" Margin=""0,8,0,0"" Foreground=""#FFE4E6E8"" Opacity=""0.8""/>
</Grid>";
}

internal static class CommandWindowPatches
{
    [HarmonyPatch(typeof(CampaignUI), "AttachBars")]
    internal static class BarPatch
    {
        internal static void Postfix(CampaignUI __instance)
        {
            try { CommandWindow.AddButton(__instance._strategyView); }
            catch (Exception ex) { Plugin.Log.LogWarning("Staff button: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(CampaignUI), nameof(CampaignUI.Detach))]
    internal static class DetachPatch
    {
        static void Prefix() { try { CommandWindow.Close(); } catch { } }
    }
}
