using System;
using System.Linq;
using DynamicCampaignMod.Core.Geo;
using DynamicCampaignMod.Core.State;
using DynamicCampaignMod.Game.Session;
using DynamicCampaignMod.UI;
using DynamicCampaignMod.UI.Kit;
using DynamicCampaignMod.UI.Report;
using HarmonyLib;
using Noesis;
using SeapowerUI;

namespace Pacific2027.Missiles;

/// <summary>
/// A small window when a missile strike damages or sinks our ships (always, whatever the alert threshold), and for results the campaign writes no paper report of.
/// Such results wait until no paper is open or due, so the two are never on top of each other.
/// </summary>
internal static class ShipHitPopup
{
    private static Window _window;
    private static readonly System.Collections.Generic.List<string> Lines = new System.Collections.Generic.List<string>();

    private static string _groupId;
    private static GeoPoint? _where;
    private static bool _results;
    private static readonly System.Collections.Generic.List<(string Title, string Text, GeoPoint? Where)> Waiting = new System.Collections.Generic.List<(string, string, GeoPoint?)>();

    private static bool IsOpen => _window != null && (_window.Parent != null || VisualTreeHelper.GetParent(_window) != null);

    /// <summary>The campaign looks every frame whether a paper report is due.</summary>
    [HarmonyPatch(typeof(ReportGate), nameof(ReportGate.Next))]
    internal static class PaperFirst
    {
        static void Postfix(bool held, BattleReport __result)
        {
            if (Waiting.Count == 0 && !(_results && _window != null)) return;
            try
            {
                if (__result != null)
                {
                    // a paper opens now: our window makes room and comes back after it
                    if (!_results || !IsOpen) return;
                    Waiting.InsertRange(0, Lines.Select(l => (_title, l, _where)));
                    Close();
                }
                else if (!held && !WindowService.IsOpen("report") && Waiting.Count > 0)
                {
                    var now = Waiting.ToList(); Waiting.Clear();
                    foreach (var w in now) Open(w.Title, w.Text, null, w.Where, true);
                }
            }
            catch (Exception ex) { Waiting.Clear(); Plugin.Log.LogWarning("Results after the paper: " + ex.Message); }
        }
    }

    private static string _title;

    internal static void Show(string title, string text, string groupId = null, GeoPoint? where = null, bool results = false)
    {
        if (Opening.OpeningDays.Rolling) return;
        if (results) Waiting.Add((title, text, where));
        else Open(title, text, groupId, where, false);
    }

    private static void Open(string title, string text, string groupId, GeoPoint? where, bool results)
    {
        try
        {
            _title = title; _groupId = groupId; _where = where; // the latest strike's target
            if (!results) GameAlerts.Raise(title);
            // Strikes landing together go into one window.
            bool open = IsOpen;
            if (open && results != _results)
            {
                if (results) return;   // our ships hit come first: the result is in the message list
                Lines.Clear();
            }
            _results = results;
            if (!open) Lines.Clear();
            Lines.Add(text);
            if (open) Close(keep: true);
            if (Lines.Count > 1) { title = results ? $"{Lines.Count} results" : $"{Lines.Count} missile strikes hit our ships"; text = string.Join("\n\n", Lines); }
            var view = XamlLoader.Parse(@"
<Border xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation"" Background=""#FF24282D"" Padding=""14"" MinWidth=""420"" MaxWidth=""620"">
  <StackPanel>
    <TextBlock x:Name=""T"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" FontSize=""16"" FontWeight=""Bold"" Foreground=""#FFF06A5A"" TextWrapping=""Wrap""/>
    <TextBlock x:Name=""B"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" FontSize=""13"" Foreground=""#FFE4E6E8"" TextWrapping=""Wrap"" Margin=""0,8,0,0""/>
    <Button x:Name=""Go"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Content=""Take me there"" HorizontalAlignment=""Left"" Margin=""0,10,0,0"" Padding=""10,3""
            Background=""#FF353A41"" Foreground=""#FFE4E6E8"" BorderBrush=""#FFD9A441"" BorderThickness=""1""/>
    <TextBlock x:Name=""Foot"" xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Text=""The game is paused. Every strike is in the Staff window: Missile strikes, Results."" FontSize=""11"" Foreground=""#FF8A9097"" TextWrapping=""Wrap"" Margin=""0,10,0,0""/>
  </StackPanel>
</Border>");
            if (view.FindName("T") is TextBlock t) { t.Text = title; if (results) t.Foreground = new SolidColorBrush(Color.FromArgb(255, 217, 164, 65)); }
            if (results && view.FindName("Foot") is TextBlock foot) foot.Visibility = Visibility.Collapsed;
            if (view.FindName("B") is TextBlock b) b.Text = text;
            if (view.FindName("Go") is Button go)
            {
                go.Visibility = _groupId != null || _where != null ? Visibility.Visible : Visibility.Collapsed;
                go.Click += (_, __) => TakeMeThere();
            }
            _window = new Window { Header = results ? "Results" : "Ships hit", Content = view, CanResize = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _window.DataContext = _window;
            WindowHostCommands.OpenWindowCommand.Execute(_window, CampaignView.Instance);
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Ship hit popup: " + ex.Message); }
    }

    /// <summary>Selects the group that was hit and centres the map on it (or on the impact point).</summary>
    private static void TakeMeThere()
    {
        try
        {
            var ui = CampaignSession.UI;
            var tf = _groupId == null ? null : CampaignSession.Sim?.State?.TaskForces.FirstOrDefault(t => t.Id.ToString() == _groupId);
            if (ui != null && tf != null) ui.Peek(tf);
            else if (ui != null && _where.HasValue) ui.Center(_where.Value.Lat, _where.Value.Lon);
            Close();
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Ship hit popup, take me there: " + ex.Message); }
    }

    internal static void Close(bool keep = false)
    {
        if (!keep) Lines.Clear();
        try { if (_window != null) WindowHostCommands.CloseWindowCommand.Execute(_window, CampaignView.Instance); } catch { }
        _window = null;
    }
}
