using System;
using System.Text.RegularExpressions;
using DynamicCampaignMod.UI.Kit;
using HarmonyLib;

namespace Pacific2027.Staff;

/// <summary>The base window's Ships tab as cards, as it was before Dynamic Campaign Mod 1.0.7: each task force a card, its ships two to a
/// row with larger pictures, fuel and ammunition as figures over their bars. What 1.0.7 added (when each ship is ready, the port's steps) stays.
/// Where the core's markup is not as expected, its own tab is left alone.</summary>
[HarmonyPatch(typeof(XamlLoader))]
internal static class OldShipsTab
{
    static bool _off;

    [HarmonyPatch("Read"), HarmonyPostfix]
    static void Read(string fileName, ref string __result)
    {
        if (_off || fileName != "BaseScreen.xaml" || __result == null) return;
        var cards = Cards(__result);
        if (cards == null) { _off = true; Plugin.Log.LogWarning("Ships tab: the base window is not as expected, its own look is kept"); return; }
        __result = cards;
    }

    /// <summary>A window that does not load with the cards is loaded again as it is.</summary>
    [HarmonyPatch(nameof(XamlLoader.Load)), HarmonyFinalizer]
    static Exception Load(string fileName, ref Noesis.FrameworkElement __result, Exception __exception)
    {
        if (_off || fileName != "BaseScreen.xaml" || __exception == null) return __exception;
        _off = true;
        Plugin.Log.LogWarning("Ships tab: the cards could not be shown: " + __exception.Message);
        __result = XamlLoader.Load(fileName);
        return null;
    }

    internal static string Cards(string xaml)
    {
        int from = xaml.IndexOf("<Grid Visibility=\"{Binding ShipsTab.Visibility}\">", StringComparison.Ordinal);
        int to = from < 0 ? -1 : xaml.IndexOf("<ScrollViewer", from, StringComparison.Ordinal);
        int foot = to < 0 ? -1 : xaml.IndexOf("</ScrollViewer>", to, StringComparison.Ordinal);
        if (foot < 0) return null;
        string head = xaml.Substring(from, to - from), list = xaml.Substring(to, foot - to);

        // No table heading over cards.
        int row = head.IndexOf("<RowDefinition Height=\"21\"/>", StringComparison.Ordinal), rule = head.IndexOf("<Border ", StringComparison.Ordinal);
        if (row < 0 || rule < 0) return null;
        head = head.Insert(rule + 8, "Visibility=\"Collapsed\" ").Replace("<RowDefinition Height=\"21\"/>", "<RowDefinition Height=\"0\"/>");

        // The ships: from their list's start to its end, just before the task force's own triggers.
        int ships = list.IndexOf("<ItemsControl ItemsSource=\"{Binding Ships}\"", StringComparison.Ordinal);
        var end = ships < 0 ? null : Regex.Match(list.Substring(ships), @"</ItemsControl>\s*</StackPanel>\s*<DataTemplate\.Triggers>");
        var card = Regex.Match(list, @"<StackPanel Margin=""0,0,0,8"">");
        if (end == null || !end.Success || !card.Success || card.Index > ships) return null;
        string tail = list.Substring(ships + end.Index + "</ItemsControl>".Length);
        int close = tail.IndexOf("</StackPanel>", StringComparison.Ordinal) + "</StackPanel>".Length;
        list = list.Substring(0, card.Index) + "<Border Style=\"{StaticResource Panel}\" Margin=\"0,0,0,10\"><StackPanel>"
             + list.Substring(card.Index + card.Length, ships - card.Index - card.Length) + Ships
             + tail.Substring(0, close) + "</Border>" + tail.Substring(close);
        return xaml.Substring(0, from) + head + list + xaml.Substring(foot);
    }

    static string Gauge(string column, string of, string brush, string margin) => $@"
<StackPanel Grid.Column=""{column}"" DataContext=""{{Binding {of}}}"" VerticalAlignment=""Center"" Margin=""{margin}"" Background=""Transparent"">
  <TextBlock Text=""{{Binding Text}}"" FontSize=""11"" Foreground=""{{DynamicResource Brush.Foreground.Normal}}"" TextTrimming=""CharacterEllipsis""/>
  <Grid Height=""4"" Width=""60"" HorizontalAlignment=""Left"" Margin=""0,2,0,0"" Visibility=""{{Binding BarVisibility}}"">
    <Border Background=""{{StaticResource Brush.BarTrack}}""/>
    <Border Background=""{{StaticResource {brush}}}"" HorizontalAlignment=""Left"" Width=""{{Binding Width}}""/>
  </Grid>
</StackPanel>";

    static readonly string Ships = @"
<ItemsControl ItemsSource=""{Binding Ships}"" Focusable=""False"">
  <ItemsControl.ItemsPanel><ItemsPanelTemplate><UniformGrid Columns=""2""/></ItemsPanelTemplate></ItemsControl.ItemsPanel>
  <ItemsControl.ItemTemplate>
    <DataTemplate>
      <ContentControl Style=""{StaticResource TableRow}"" Padding=""10,5,8,5"">
        <Grid MinHeight=""46"">
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width=""Auto""/><ColumnDefinition Width=""104""/><ColumnDefinition Width=""*""/><ColumnDefinition Width=""72""/><ColumnDefinition Width=""66""/>
          </Grid.ColumnDefinitions>
          <CheckBox Focusable=""False"" Style=""{StaticResource Tick}"" IsChecked=""{Binding Selected, Mode=TwoWay}"" Margin=""0,0,8,0"" ToolTip=""Select: to form a new task force or move it to another""/>
          <ContentControl Grid.Column=""1"" Content=""{Binding}"" Style=""{StaticResource PictureBox}"" Width=""104"" Height=""40""/>
          <StackPanel Grid.Column=""2"" Margin=""10,0,8,0"" VerticalAlignment=""Center"">
            <DockPanel LastChildFill=""True"">
              <Image DockPanel.Dock=""Left"" Source=""{Binding Flag}"" Visibility=""{Binding FlagVisibility}"" Width=""18"" Height=""12"" Stretch=""Uniform"" Margin=""0,0,6,0"" VerticalAlignment=""Center""/>
              <Border x:Name=""Pill"" DockPanel.Dock=""Right"" Margin=""6,0,0,0"" Padding=""4,0"" BorderThickness=""1"" VerticalAlignment=""Center""
                      Background=""{DynamicResource Brush.Damage.Light}"" BorderBrush=""{DynamicResource Brush.Damage.Border.Light}"" Visibility=""{Binding DamageVisibility}"" ToolTip=""{Binding DamageTip}"">
                <TextBlock Text=""{Binding Damage}"" FontSize=""10"" FontWeight=""Bold"" Foreground=""{DynamicResource Brush.Damage.Foreground}""/>
              </Border>
              <TextBlock Text=""{Binding Name}"" FontWeight=""Bold"" TextTrimming=""CharacterEllipsis"" ToolTip=""{Binding Name}""/>
            </DockPanel>
            <DockPanel LastChildFill=""True"" Margin=""0,2,0,0"">
              <Button DockPanel.Dock=""Right"" Focusable=""False"" Style=""{StaticResource RowAction}"" Width=""32"" Height=""18"" Margin=""6,0,0,0"" Content=""Ref"" Command=""{Binding ReferenceCommand}""
                      Visibility=""{Binding ReferenceVisibility}"" ToolTip=""The game's unit reference: description, dimensions, weapons, sensors, loadouts""/>
              <TextBlock Text=""{Binding Type}"" Style=""{StaticResource Secondary}"" ToolTip=""{Binding Type}"" VerticalAlignment=""Center""/>
            </DockPanel>
            <TextBlock x:Name=""Now"" Text=""{Binding Now}"" FontSize=""11"" Foreground=""{StaticResource Brush.Base.LowInk}"" Background=""Transparent"" Margin=""0,1,0,0"" TextTrimming=""CharacterEllipsis"" ToolTip=""{Binding NowTip}""/>
            <TextBlock Text=""{Binding Note}"" Style=""{StaticResource Secondary}"" Foreground=""{StaticResource Brush.Strained}"" Visibility=""{Binding NoteVisibility}"" ToolTip=""{Binding Note}""/>
          </StackPanel>"
        + Gauge("3", "Fuel", "Brush.Fleet.Fuel", "0,0,8,0") + Gauge("4", "Ammo", "Brush.GoodBar", "0") + @"
        </Grid>
      </ContentControl>
      <DataTemplate.Triggers>
        <DataTrigger Binding=""{Binding NowReady}"" Value=""True""><Setter TargetName=""Now"" Property=""Foreground"" Value=""{StaticResource Brush.Good}""/></DataTrigger>
        <DataTrigger Binding=""{Binding DamageLevel}"" Value=""Moderate"">
          <Setter TargetName=""Pill"" Property=""Background"" Value=""{DynamicResource Brush.Damage.Moderate}""/>
          <Setter TargetName=""Pill"" Property=""BorderBrush"" Value=""{DynamicResource Brush.Damage.Border.Moderate}""/>
        </DataTrigger>
        <DataTrigger Binding=""{Binding DamageLevel}"" Value=""Heavy"">
          <Setter TargetName=""Pill"" Property=""Background"" Value=""{DynamicResource Brush.Damage.Heavy}""/>
          <Setter TargetName=""Pill"" Property=""BorderBrush"" Value=""{DynamicResource Brush.Damage.Border.Heavy}""/>
        </DataTrigger>
      </DataTemplate.Triggers>
    </DataTemplate>
  </ItemsControl.ItemTemplate>
</ItemsControl>";
}
