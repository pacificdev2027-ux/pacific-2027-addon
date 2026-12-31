using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using DynamicCampaignMod.Core.Sim;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using Noesis;

namespace Pacific2027.Staff;

/// <summary>One aircraft type a carrier has lost, and how many of it to order.</summary>
public sealed class WingPickRow : UiBase
{
    internal WingRestock.Gap Gap;
    internal int Group, Count;
    private string _name = "", _line = "", _number = "0";
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Line { get => _line; set => Set(ref _line, value); }
    public string Number { get => _number; set => Set(ref _number, value); }
    public ICommand Less { get; }
    public ICommand More { get; }
    public ICommand All { get; }

    internal WingPickRow(Action<WingPickRow, int> pick)
    {
        Less = Command("One aircraft fewer", () => pick(this, Count - 1));
        More = Command("One aircraft more", () => pick(this, Count + 1));
        All = Command("All lost aircraft of a type", () => pick(this, Gap.Lost));
    }

    public override void Refresh() { }
}

/// <summary>
/// The list under "Lost aircraft" in the carrier's air ops window and on a port's Supply tab: for each type lost, how many to
/// order. A replacement costs what a new aircraft does, so nothing is picked until the player picks it.
/// </summary>
public sealed class WingPickerViewModel : UiBase
{
    internal Func<List<TaskForce>> Groups;
    internal Action Ordered;
    private readonly Dictionary<(int Hull, string Type), int> _picked = new Dictionary<(int, string), int>();
    private string _key, _groups = "", _title = "", _order = "", _message = "";
    private Visibility _panel = Visibility.Collapsed, _list = Visibility.Collapsed, _can = Visibility.Collapsed;

    public ObservableCollection<WingPickRow> Rows { get; } = new ObservableCollection<WingPickRow>();
    public string Title { get => _title; set => Set(ref _title, value); }
    public string OrderText { get => _order; set => Set(ref _order, value); }
    public string Message { get => _message; set => Set(ref _message, value); }
    public Visibility PanelVisibility { get => _panel; set => Set(ref _panel, value); }
    public Visibility ListVisibility { get => _list; set => Set(ref _list, value); }
    public Visibility OrderVisibility { get => _can; set => Set(ref _can, value); }
    public ICommand OrderCommand { get; }

    public WingPickerViewModel() => OrderCommand = Command("Order replacement aircraft", Order);

    public override void Refresh()
    {
        var sim = CampaignSession.Sim;
        var groups = sim == null ? null : Groups?.Invoke();
        if (groups == null || groups.Count == 0) { PanelVisibility = Visibility.Collapsed; Message = ""; _picked.Clear(); _groups = ""; return; }
        string ids = string.Join(",", groups.Select(t => t.Id));
        if (ids != _groups) { _groups = ids; Message = ""; _picked.Clear(); }      // another carrier: start afresh

        var gaps = groups.SelectMany(t => WingRestock.Gaps(sim, t).Select(g => (Group: t.Id, Gap: g))).ToList();
        string key = string.Join(";", gaps.Select(g => g.Gap.Hull.Id + "|" + g.Gap.Type));
        if (key != _key)
        {
            _key = key;
            Rows.Clear();
            foreach (var _ in gaps) Rows.Add(new WingPickRow(Pick));
        }
        bool several = gaps.Select(g => g.Gap.Hull.Id).Distinct().Count() > 1;
        for (int i = 0; i < gaps.Count; i++)
        {
            var (row, g) = (Rows[i], gaps[i].Gap);
            row.Group = gaps[i].Group;
            row.Gap = g;
            row.Count = _picked.TryGetValue((g.Hull.Id, g.Type), out int n) ? Math.Min(n, g.Lost) : 0;
            row.Number = row.Count.ToString();
            row.Name = sim.Catalog.DisplayName(g.Type) + (several ? " · " + g.Hull.Name : "");
            row.Line = $"{g.Lost} lost · {g.Price:N0} pts each";
        }
        int have = sim.State.PointsOf(sim.State.PlayerSideId), planes = Rows.Sum(r => r.Count), cost = Rows.Sum(r => r.Count * r.Gap.Price);
        ListVisibility = gaps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelVisibility = gaps.Count > 0 || Message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Title = $"Lost aircraft: pick what to replace (you have {have:N0} pts)";
        OrderText = cost > have ? $"{planes} aircraft · {cost:N0} pts · {cost - have:N0} too many" : $"Order {planes} aircraft · {cost:N0} pts";
        OrderVisibility = planes > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Pick(WingPickRow row, int count)
    {
        if (row.Gap == null) return;
        _picked[(row.Gap.Hull.Id, row.Gap.Type)] = Math.Max(0, Math.Min(row.Gap.Lost, count));
        Message = "";
        Refresh();
    }

    private void Order()
    {
        var sim = CampaignSession.Sim;
        if (sim == null) return;
        Refresh();                                                  // what is lost may have changed since the list was drawn
        int have = sim.State.PointsOf(sim.State.PlayerSideId), cost = Rows.Sum(r => r.Count * r.Gap.Price), planes = Rows.Sum(r => r.Count);
        if (planes == 0) return;
        if (cost > have) { Message = $"Not enough points: {cost:N0} needed, {have:N0} in hand."; return; }
        string no = null;
        foreach (var part in Rows.Where(r => r.Count > 0).GroupBy(r => r.Group).ToList())
        {
            var tf = sim.State.TaskForces.FirstOrDefault(t => t.Id == part.Key);
            no = WingRestock.Buy(sim, tf, part.ToDictionary(r => (r.Gap.Hull.Id, r.Gap.Type), r => r.Count)) ?? no;
        }
        int spent = have - sim.State.PointsOf(sim.State.PlayerSideId);
        if (spent > 0) _picked.Clear();
        Message = ((spent > 0 ? $"Aircraft ordered for {spent:N0} points: {WingRestock.Rules(sim.State).PerDay} a day land aboard each carrier, at sea too. " : "") + no).Trim();
        Ordered?.Invoke();
        Refresh();
    }

    /// <summary>To be put in a window whose own panel sets the DataContext to this model.</summary>
    internal const string Markup = @"
<StackPanel xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" x:Name=""P2027WingRestock""
            xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Margin=""0,4,0,10"" HorizontalAlignment=""Left"" Visibility=""{Binding PanelVisibility}"">
  <StackPanel Visibility=""{Binding ListVisibility}"">
    <TextBlock Text=""{Binding Title}"" Foreground=""#FFE4E6E8"" FontSize=""12"" Margin=""0,0,0,3""
               ToolTip=""A replacement costs as much as a new aircraft. The aircraft land aboard a few a day, at sea too; the Shipyard lists them. Lost helicopters come back free.""/>
    <ItemsControl ItemsSource=""{Binding Rows}"" Focusable=""False"">
      <ItemsControl.ItemTemplate><DataTemplate>
        <Grid Margin=""0,2"">
          <Grid.ColumnDefinitions><ColumnDefinition Width=""190""/><ColumnDefinition Width=""150""/><ColumnDefinition Width=""Auto""/></Grid.ColumnDefinitions>
          <TextBlock Text=""{Binding Name}"" Foreground=""#FFE4E6E8"" FontSize=""13"" VerticalAlignment=""Center"" TextTrimming=""CharacterEllipsis"" Margin=""0,0,8,0""/>
          <TextBlock Grid.Column=""1"" Text=""{Binding Line}"" Foreground=""#FF9AA0A6"" FontSize=""12"" VerticalAlignment=""Center""/>
          <StackPanel Grid.Column=""2"" Orientation=""Horizontal"">
            <Button Content=""-"" Command=""{Binding Less}"" Width=""26"" Padding=""0,1"" Focusable=""False"" ToolTip=""One fewer""/>
            <TextBlock Text=""{Binding Number}"" Width=""30"" TextAlignment=""Center"" Foreground=""#FFE4E6E8"" FontSize=""13"" VerticalAlignment=""Center""/>
            <Button Content=""+"" Command=""{Binding More}"" Width=""26"" Padding=""0,1"" Focusable=""False"" ToolTip=""One more""/>
            <Button Content=""All"" Command=""{Binding All}"" Margin=""6,0,0,0"" Padding=""8,1"" Focusable=""False"" ToolTip=""All she has lost of this type""/>
          </StackPanel>
        </Grid>
      </DataTemplate></ItemsControl.ItemTemplate>
    </ItemsControl>
    <Button Content=""{Binding OrderText}"" Command=""{Binding OrderCommand}"" Visibility=""{Binding OrderVisibility}"" HorizontalAlignment=""Left"" Margin=""0,5,0,0"" Padding=""12,4"" Focusable=""False""/>
  </StackPanel>
  <TextBlock Text=""{Binding Message}"" Foreground=""#FFD9A441"" FontSize=""12"" TextWrapping=""Wrap"" MaxWidth=""460"" HorizontalAlignment=""Left"" Margin=""0,4,0,0""/>
</StackPanel>";
}
