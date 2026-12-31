using System;
using System.Linq;
using System.Windows.Input;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.Base;
using DynamicCampaignMod.UI.Kit;
using HarmonyLib;
using Noesis;

namespace Pacific2027.Staff;

/// <summary>
/// The base screen's Supply tab: what the core has no button for there (its own are Airlift here, and the fill levels in Logistics).
///  - Airlift to fill: transports bring what the base's full storage lacks, not only its supply target.
///  - Rush a delivery (points): the next sea-lane delivery from the base's depot sails now, with a full half-day's
///    load, instead of waiting its 5-7 h turn. It still carries only what the depot can spare and still runs the lane's risks.
/// </summary>
public sealed class StocksOrdersViewModel : UiBase
{
    internal const int RushPoints = 50;
    private const double RushLoadHours = 12.0;   // DCM's own cap on one delivery's load
    private const double RushGapHours = 2.0;     // since the last delivery on the lane

    internal FrameworkElement Host;

    public ICommand FillCommand { get; }
    public ICommand RushCommand { get; }
    public WingPickerViewModel Wings { get; } = new WingPickerViewModel();

    // The panel on screen, so that the page's own refresh reaches it.
    private static WeakReference<StocksOrdersViewModel> _shown;
    internal static void RefreshShown() { if (_shown != null && _shown.TryGetTarget(out var vm) && vm.PanelVisibility == Visibility.Visible) vm.Refresh(); }

    private bool _fillEnabled = true;
    public bool FillEnabled { get => _fillEnabled; set => Set(ref _fillEnabled, value); }
    private string _fillTip = FillTipText;
    public string FillTip { get => _fillTip; set => Set(ref _fillTip, value); }
    private const string FillTipText = "Transports bring weapons and fuel toward the base's full storage, not only its supply target (as much as the depot can spare).";

    private string _message = "", _rushText = "", _rushTip = "", _deliveries = "";
    public string Message { get => _message; set => Set(ref _message, value); }
    public string RushText { get => _rushText; set => Set(ref _rushText, value); }
    public string RushTip { get => _rushTip; set => Set(ref _rushTip, value); }
    public string DeliveriesText { get => _deliveries; set => Set(ref _deliveries, value); }
    private Visibility _visible = Visibility.Collapsed;
    public Visibility PanelVisibility { get => _visible; set => Set(ref _visible, value); }

    public StocksOrdersViewModel()
    {
        FillCommand = Command("Airlift to fill", Fill);
        RushCommand = Command("Rush a delivery", Rush);
        Wings.Groups = () => CampaignSession.Sim is CampaignSim sim && Base() is BaseDefinition b ? Carriers(sim, b) : null;
        Wings.Ordered = Refresh;
    }

    private BaseDefinition Base()
    {
        for (var e = Host; e != null; e = (e.Parent as FrameworkElement) ?? (VisualTreeHelper.GetParent(e) as FrameworkElement))
            if (e.DataContext is BaseScreenViewModel b) return b.Base;
        return null;
    }

    public override void Refresh()
    {
        var sim = CampaignSession.Sim;
        var b = sim == null ? null : Base();
        if (b == null || !Settings.StocksOrders.Value || sim.State.OwnerOf(b.id) != sim.State.PlayerSideId)
        {
            PanelVisibility = Visibility.Collapsed;
            return;
        }
        PanelVisibility = Visibility.Visible;
        _shown = new WeakReference<StocksOrdersViewModel>(this);
        string noLift = AirliftButtons.Refused(sim, b);
        FillEnabled = noLift == null;
        int left = AirliftButtons.Left(sim.State, sim.State.PlayerSideId);
        FillTip = noLift ?? FillTipText + $"\nIts transports are taken until they are home and serviced: {left} airlift{(left == 1 ? "" : "s")} left to send now.";
        try { Wings.Refresh(); }
        catch (Exception e) { Wings.PanelVisibility = Visibility.Collapsed; Plugin.Log.LogWarning("Stocks orders, air wings: " + e.Message); }
        RushText = $"Rush a delivery · {RushPoints} pts";
        var into = sim.Flow.DeliveriesInto(b);
        string waits = NationalShort(sim, b);
        if (into == null)
        {
            bool depot = sim.State.IsDepot(b);
            DeliveriesText = depot ? "A supply depot: sea lanes start here. It makes its own stock every day and ships it to other bases; an airlift can top it up."
                                   : "No sea lane delivers here.";
            DeliveriesText += waits;
            RushTip = depot ? "This base is a depot: sea lanes leave from it, none delivers to it. An airlift can top it up."
                            : "No sea lane delivers to this base: airlift is the way to supply it.";
        }
        else
        {
            var (lane, record) = into.Value;
            double hours = Math.Max(0, (record.Next - sim.State.Now).TotalHours);
            DeliveriesText = $"Next delivery by sea in {hours:0.#} h." + waits;
            RushTip = $"The next delivery sails now with a full half-day's load, for {RushPoints} points (you have {sim.State.PointsOf(sim.State.PlayerSideId):N0}). It carries only what the depot can spare.";
        }
    }

    /// <summary>Scarce interceptors the ships in port wait for: these come from the national stock, not from the base's.</summary>
    private static string NationalShort(CampaignSim sim, BaseDefinition b)
    {
        try
        {
            var names = sim.State.TaskForces.Where(t => !t.AtSea && t.PortId == b.id && t.SideId == sim.State.PlayerSideId && t.Convoy == null)
                .SelectMany(t => Missiles.ShipReloadPatch.Short(sim.Logistics, t)).Distinct().ToList();
            return names.Count == 0 ? "" : $"\nShips here wait for {string.Join(", ", names)}: {(Settings.ShareInterceptors.Value ? "every allied stock is empty" : "the national stock is empty")}, whatever this base holds. Raise or rush its production in the Command window.";
        }
        catch (Exception e) { Plugin.Log.LogWarning("Stocks orders, national stock: " + e.Message); return ""; }
    }

    private static System.Collections.Generic.List<TaskForce> Carriers(CampaignSim sim, BaseDefinition b) =>
        !Settings.WingRestock.Value ? new System.Collections.Generic.List<TaskForce>()
        : sim.State.TaskForces.Where(t => !t.AtSea && t.PortId == b.id && t.SideId == sim.State.PlayerSideId && WingRestock.HasCarrier(sim, t)).ToList();

    private void Done(string refused, string ok)
    {
        Message = refused ?? ok;
        Refresh();
    }

    /// <summary>The core's Airlift here, but filling toward the base's full storage, not only its supply target.</summary>
    private void Fill()
    {
        var sim = CampaignSession.Sim;
        var b = sim == null ? null : Base();
        if (b == null) return;
        var state = sim.State;
        string refused = Lessons.Refused(state, "logistics.airlift") ?? Career.OutsideBaseText(state, b.id);
        string warning = null;
        if (refused == null)
        {
            bool had = state.Targets.TryGetValue(b.id, out var target);
            var cap = sim.Supply.CapacityOf(b).Copy(b.id);
            var full = (target ?? new BaseStock { BaseId = b.id }).Copy(b.id);
            foreach (var e in cap.Ammo) if (e.Value > full.AmmoOf(e.Key)) full.Add(e.Key, e.Value - full.AmmoOf(e.Key));
            full.JetFuelT = Math.Max(full.JetFuelT, cap.JetFuelT);
            full.ShipFuelT = Math.Max(full.ShipFuelT, cap.ShipFuelT);
            state.Targets[b.id] = full;
            try { refused = sim.Airlift.Request(state.PlayerSideId, b, out warning); }
            finally { if (had) state.Targets[b.id] = target; else state.Targets.Remove(b.id); }
        }
        Done(refused, "An airlift is loading for " + b.name + ", filling toward its storage." + (warning != null ? " " + warning : ""));
    }

    private void Rush()
    {
        var sim = CampaignSession.Sim;
        var b = sim == null ? null : Base();
        if (b == null) return;
        var state = sim.State;
        string side = state.PlayerSideId;
        string refused = Career.OutsideBaseText(state, b.id);
        var into = refused == null ? sim.Flow.DeliveriesInto(b) : null;
        if (refused == null && into == null) refused = state.IsDepot(b) ? b.name + " is a depot: sea lanes leave from it, none delivers to it." : "No sea lane delivers to this base.";
        if (refused == null)
        {
            var record = into.Value.Record;
            if ((state.Now - record.Last).TotalHours < RushGapHours)
                refused = $"A delivery came in {(state.Now - record.Last).TotalHours * 60:0} min ago: rush the next one in {RushGapHours:0} h or more.";
            else if (state.PointsOf(side) < RushPoints)
                refused = $"Not enough points: {RushPoints} needed (you have {state.PointsOf(side):N0}).";
        }
        if (refused != null) { Done(refused, null); return; }

        var (lane, rec) = into.Value;
        var row = sim.Flow.RowOf(b);
        if (row == null || row.AvailT <= 0.0 || row.CapacityT <= 0.0) { Done($"{row?.From?.name ?? "The depot"} has nothing to spare for {b.name} now.", null); return; }
        state.Points[side] = state.PointsOf(side) - RushPoints;
        rec.Last = state.Now.AddHours(-RushLoadHours);
        sim.Flow.Deliver(lane, rec);
        string msg = $"Rushed delivery to {b.name} for {RushPoints} points: it sailed from {row.From?.name ?? "its depot"} now.";
        state.Tell(side, msg, MessageKind.Supply, MessageLevel.Routine);
        Plugin.Log.LogInfo("Stocks orders: " + msg);
        Done(null, msg);
    }

    internal const string Markup = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" x:Name=""P2027StocksOrders""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""2,10,2,4"" Visibility=""{Binding PanelVisibility}"">
  <WrapPanel>
    <Button Content=""Airlift to fill"" Command=""{Binding FillCommand}"" Margin=""0,0,8,6"" Padding=""10,2"" Focusable=""False""
            IsEnabled=""{Binding FillEnabled}"" ToolTip=""{Binding FillTip}"" ToolTipService.ShowOnDisabled=""True""/>
    <Button Content=""{Binding RushText}"" Command=""{Binding RushCommand}"" Margin=""0,0,8,6"" Padding=""10,2"" Focusable=""False"" ToolTip=""{Binding RushTip}""/>
  </WrapPanel>
  <TextBlock Text=""{Binding DeliveriesText}"" Foreground=""#FF9AA0A6"" FontSize=""12"" TextWrapping=""Wrap"" Margin=""0,6,0,0""/>
  <TextBlock Text=""{Binding Message}"" Foreground=""#FFD9A441"" FontSize=""12"" TextWrapping=""Wrap"" Margin=""0,2,0,0""/>
</StackPanel>";
}

/// <summary>Puts the row in the Supply tab under the core's Airlifts line and its message.</summary>
[HarmonyPatch(typeof(XamlLoader), nameof(XamlLoader.Load))]
internal static class StocksOrdersPanel
{
    static void Postfix(string fileName, FrameworkElement __result)
    {
        if (__result == null || fileName != "BaseScreen.xaml") return;
        try
        {
            if (Find(__result, e => e.Name == "P2027StocksOrders") != null) return;
            var parent = (__result.FindName("SupplyScroll") as ScrollViewer)?.Content as Panel;
            var airlifts = parent?.Children.OfType<Border>().FirstOrDefault(b => Find(b, e => e is TextBlock t && t.Text == "Airlifts") != null);
            if (airlifts == null) { Plugin.Log.LogWarning("Stocks orders: no Airlifts line on the base screen"); return; }
            var panel = (FrameworkElement)XamlLoader.Parse(StocksOrdersViewModel.Markup);
            var vm = new StocksOrdersViewModel { Host = panel };
            panel.DataContext = vm;
            var wings = (FrameworkElement)XamlLoader.Parse(WingPickerViewModel.Markup);
            wings.DataContext = vm.Wings;
            ((Panel)panel).Children.Add(wings);
            panel.Loaded += (s, e) => vm.Refresh();
            panel.IsVisibleChanged += (s, e) => { if (panel.IsVisible) vm.Refresh(); };
            parent.Children.Insert(parent.Children.IndexOf(airlifts) + 2, panel);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Stocks orders could not be added: " + ex.Message); }
    }

    internal static FrameworkElement Find(FrameworkElement root, Func<FrameworkElement, bool> match)
    {
        if (root == null) return null;
        if (match(root)) return root;
        if (root is Panel p)
            foreach (var c in p.Children)
                if (c is FrameworkElement fe && Find(fe, match) is FrameworkElement hit) return hit;
        if (root is Decorator d && d.Child is FrameworkElement dc && Find(dc, match) is FrameworkElement h2) return h2;
        if (root is ContentControl cc && cc.Content is FrameworkElement ce && Find(ce, match) is FrameworkElement h3) return h3;
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
            if (VisualTreeHelper.GetChild(root, i) is FrameworkElement c && Find(c, match) is FrameworkElement hit) return hit;
        return null;
    }
}
