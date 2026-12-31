using System;
using System.Windows.Input;
using DynamicCampaignMod.Core.Data;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI.AirBase;
using DynamicCampaignMod.UI.Kit;
using HarmonyLib;
using Noesis;

namespace Pacific2027.Staff;

/// <summary>An airfield without a port opens Air Ops, never the base window, so its Defences tab could not be reached except
/// by a button inside our folded intent section. This puts one in the Air Ops header, always in sight.</summary>
public sealed class AirfieldBaseViewModel : UiBase
{
    internal FrameworkElement Host;
    private Visibility _visible = Visibility.Collapsed;
    public Visibility ButtonVisibility { get => _visible; set => Set(ref _visible, value); }
    public ICommand OpenCommand { get; }

    public AirfieldBaseViewModel() => OpenCommand = Command("Open the airfield's defences", Open);

    private BaseDefinition Field()
    {
        for (var e = Host; e != null; e = (e.Parent as FrameworkElement) ?? (VisualTreeHelper.GetParent(e) as FrameworkElement))
        {
            if (e.DataContext is AirOpsViewModel o) return o.Field;
            if (e.DataContext is DynamicCampaignMod.UI.Strategy.StripWindowViewModel w && w.Body is AirOpsViewModel b) return b.Field;
        }
        return null;
    }

    public override void Refresh()
    {
        var state = CampaignSession.Sim?.State;
        var field = state == null ? null : Field(); // null on a carrier
        ButtonVisibility = field != null && state.IsPlayerSide(state.OwnerOf(field.id)) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Open()
    {
        var ui = CampaignSession.UI;
        var field = Field();
        if (ui == null || field == null) return;
        ui.OpenBase(field);
        if (ui._baseScreen != null && ui._baseScreen.Is(field)) ui._baseScreen.Show("Defences");
    }

    internal const string Markup = @"
<Button xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" x:Name=""P2027AirfieldBase""
        Content=""Base defences and supply"" Command=""{Binding OpenCommand}"" Visibility=""{Binding ButtonVisibility}"" HorizontalAlignment=""Left"" Padding=""12,4"" Margin=""0,6,0,0"" Focusable=""False""
        ToolTip=""Open this airfield's base window at its Defences tab: see and buy SAM sites, radars and batteries. Its stocks and supply are on the tabs beside it.""/>";
}

[HarmonyPatch(typeof(XamlLoader), nameof(XamlLoader.Load))]
internal static class AirfieldBaseButton
{
    static void Postfix(string fileName, FrameworkElement __result)
    {
        if (__result == null || fileName != "AirOps.xaml") return;
        try
        {
            if (StocksOrdersPanel.Find(__result, e => e.Name == "P2027AirfieldBase") != null) return;
            // The header's name and context lines: the only 24-point text in the window.
            var name = StocksOrdersPanel.Find(__result, e => e is TextBlock t && t.FontSize == 24f && t.Parent is StackPanel);
            if (!(name?.Parent is StackPanel head)) { Plugin.Log.LogWarning("Airfield base button: no header in Air Ops"); return; }
            var button = (FrameworkElement)XamlLoader.Parse(AirfieldBaseViewModel.Markup);
            var vm = new AirfieldBaseViewModel { Host = head };
            button.DataContext = vm;
            __result.Loaded += (s, e) => vm.Refresh();
            __result.DataContextChanged += (s, e) => vm.Refresh();
            head.Children.Add(button);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Airfield base button could not be added: " + ex.Message); }
    }
}
