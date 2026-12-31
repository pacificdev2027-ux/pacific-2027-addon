using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Pacific2027;

/// <summary>
/// Installs patches one feature group at a time. If any patch in a group cannot find its target
/// (for example after a core update), that whole group is rolled back and the rest keep working.
/// </summary>
internal static class Patches
{
    internal const string HarmonyId = "local.pacific2027.dcm";
    private static Harmony _harmony;

    private static readonly (string Group, Type[] Classes)[] Groups =
    {
        ("smoke test", new[] { typeof(CampaignOpenedPatch) }),
        ("save data", new[] { typeof(State.SavePatches.WritePatch), typeof(State.SavePatches.ReadPatch) }),
        ("missile war", new[] { typeof(Missiles.FlySalvosPatch), typeof(Missiles.ArrivePatch), typeof(Missiles.SiteWeightPatch), typeof(Missiles.RailWeightPatch), typeof(Missiles.BaseWeightPatch) }),
        ("bought batteries", new[] { typeof(Missiles.BoughtBatteries.PricePatch), typeof(Missiles.BoughtBatteries.KindPatch), typeof(Missiles.BoughtBatteries.OfferTextPatch), typeof(Missiles.BoughtBatteries.StandingTextPatch), typeof(Missiles.BoughtBatteries.RefusedPatch), typeof(Missiles.BoughtBatteries.ArrivedPatch), typeof(Missiles.BoughtBatteries.LoadPatch), typeof(Missiles.BoughtBatteries.UnknownPatch), typeof(Missiles.BoughtBatteries.PanelPatch) }),
        ("strike preview", new[] { typeof(Missiles.PreviewPatch) }),
        ("wider mission panel", new[] { typeof(Missiles.MissionPanelWidth) }),
        ("ship interceptor reloads", new[] { typeof(Missiles.ShipReloadPatch), typeof(Missiles.ShipReloadPatch.RehearsalPatch), typeof(Missiles.ShipReloadPatch.WaitingPatch), typeof(Missiles.ShipReloadPatch.NewShipsPatch) }),
        ("strike missile use", new[] { typeof(Missiles.StrikeMissileUse.LaunchPatch), typeof(Missiles.StrikeMissileUse.BattlePatch), typeof(Missiles.StrikeMissileUse.MapStrikePatch) }),
        ("carrier missile limits", new[] { typeof(Missiles.DeckMissiles.BindPatch), typeof(Missiles.DeckMissiles.CapacityPatch), typeof(Missiles.DeckMissiles.CostPatch), typeof(Missiles.DeckMissiles.FieldPatch), typeof(Missiles.DeckMissiles.RefillPatch), typeof(Missiles.DeckMissiles.LowestPatch), typeof(Missiles.DeckMissiles.BattlePatch), typeof(Missiles.DeckMissiles.AvailablePatch), typeof(Missiles.DeckMissiles.LandedPatch), typeof(Missiles.DeckMissiles.RecoverAllPatch) }),
        ("enemy aircraft reserves", new[] { typeof(Staff.EnemyAircraft.FieldsPatch), typeof(Staff.EnemyAircraft.WingsPatch), typeof(Staff.EnemyAircraft.WorthPatch), typeof(Staff.EnemyAircraft.WaitPatch), typeof(Staff.EnemyAircraft.RoomPatch) }),
        ("air assault", new[] { typeof(Staff.AirAssault.MenuPatch), typeof(Staff.AirAssault.EntryPatch) }),
        ("commander intent", new[] { typeof(Intent.IntentPatches.CommandPatch), typeof(Intent.IntentPatches.HandedStrikePatch), typeof(Intent.IntentPatches.StrikePlanPatch) }),
        ("commander intent panel", new[] { typeof(Intent.IntentPanelPatches.LoadPatch) }),
        ("staff window", new[] { typeof(Staff.CommandWindowPatches.BarPatch), typeof(Staff.CommandWindowPatches.DetachPatch) }),
        ("unit pictures", new[] { typeof(Map.UnitPictures) }),
        ("base flight circles", new[] { typeof(Map.BaseFlightCircles.DrawPatch), typeof(Map.BaseFlightCircles.DetachPatch), typeof(Map.BaseFlightCircles.KeyPatch), typeof(Map.BaseFlightCircles.StartPatch) }),
        ("paper before results", new[] { typeof(Missiles.ShipHitPopup.PaperFirst) }),
        ("decision results", new[] { typeof(Staff.DecisionResults) }),
        ("missing flags", new[] { typeof(Map.MissingFlags) }),
        ("standing air patrols", new[] { typeof(Staff.StandingAir.CapsPatch), typeof(Staff.StandingAir.SearchPatch) }),
        ("battle classes", new[] { typeof(Map.BattleClasses.OurSummaryPatch), typeof(Map.BattleClasses.DescribePatch), typeof(Map.BattleClasses.DescribeSeenPatch) }),
        ("task force classes", new[] { typeof(Map.BattleClasses.TaskForceHeaderPatch) }),
        ("airlift payloads", new[] { typeof(Staff.AirliftPayloadPatch) }),
        ("air safety", new[] { typeof(Staff.AirSafety.AssignPatch) }),
        ("commanders fight air", new[] { typeof(Staff.AirFights.LeavePatch), typeof(Staff.AirFights.JoinPatch) }),
        ("believable air losses", new[] { typeof(Staff.BelievableAir.FightPatch), typeof(Staff.BelievableAir.ViewerPatch) }),
        ("call me for warships", new[] { typeof(Staff.CallMeForWarships) }),
        ("battle size", new[] { typeof(Map.BattleSize), typeof(Map.BattleSize.PlanPatch) }),
        ("flights of four", new[] { typeof(Staff.FlightsOfFour) }),
        ("flights of four at take-off", new[] { typeof(Staff.FlightsOfFourAtTakeOff) }),
        ("own loadouts", new[] { typeof(Staff.OwnLoadouts) }),
        ("stealth aircraft: internal weapons only", new[] { typeof(Staff.InternalOnly) }),
        ("external loads cost stealth", new[] { typeof(Staff.ExternalLoads.MapPatch), typeof(Staff.ExternalLoads.BattlePatch), typeof(Staff.ExternalLoads.CardPatch), typeof(Staff.ExternalLoads.SettledPatch) }),
        ("stealthy F-35s", new[] { typeof(Staff.StealthyF35) }),
        ("fighter pairs", new[] { typeof(Battle.FighterPairs) }),
        ("base jet fuel limits launches", new[] { typeof(Battle.FieldFuel.LaunchPatch), typeof(Battle.FieldFuel.AbortPatch), typeof(Battle.FieldFuel.LoadingPatch), typeof(Battle.FieldFuel.CountPatch) }),
        ("added islands", new[] { typeof(Battle.AddedIslands.SeabedPatch), typeof(Battle.AddedIslands.SpotsPatch) }),
        ("what ships wait for", new[] { typeof(Staff.WaitsForWhat) }),
        ("airlift buttons", new[] { typeof(Staff.AirliftButtons) }),
        ("hide spent loadouts", new[] { typeof(Battle.HideSpentLoadouts.ListPatch), typeof(Battle.HideSpentLoadouts.RefreshPatch) }),
        ("spread shots", new[] { typeof(Battle.SpreadShots) }),
        ("hold for sure shots", new[] { typeof(Battle.HoldForSureShots.FighterPatch), typeof(Battle.HoldForSureShots.ShipPatch), typeof(Battle.HoldForSureShots.ShipRangePatch) }),
        ("datum shots", new[] { typeof(Battle.DatumShots) }),
        ("missile fates", new[] { typeof(Battle.MissileFates.LossPatch), typeof(Battle.MissileFates.EndPatch) }),
        ("shooter in range", new[] { typeof(Battle.ShooterInRange), typeof(Battle.ShooterInRange.KeepAttack) }),
        ("cease fire holds", new[] { typeof(Battle.CeaseFireHolds.UnitPatch), typeof(Battle.CeaseFireHolds.FormationPatch), typeof(Battle.CeaseFireHolds.TargetsPatch), typeof(Battle.CeaseFireHolds.CapPatch), typeof(Battle.CeaseFireHolds.AttackPatch), typeof(Battle.CeaseFireHolds.StatusPatch) }),
        ("island marks", new[] { typeof(Battle.IslandMarks.TickPatch), typeof(Battle.IslandMarks.DisposePatch) }),
        ("lost missile marks", new[] { typeof(Battle.LostMissiles.EndPatch), typeof(Battle.LostMissiles.TickPatch), typeof(Battle.LostMissiles.DisposePatch) }),
        ("bay doors", new[] { typeof(Battle.BayDoors.UpdatePatch), typeof(Battle.BayDoors.OpenPatch) }),
        ("fall back while guiding", new[] { typeof(Battle.FallBack.MovePatch), typeof(Battle.FallBack.HomePatch) }),
        ("menu hotkeys", new[] { typeof(Battle.MenuHotkeys.UnitMenuPatch), typeof(Battle.MenuHotkeys.FormationMenuPatch) }),
        ("group hotkeys", new[] { typeof(Battle.MenuHotkeys.GroupKeysPatch) }),
        ("carrier auto-resolve", new[] { typeof(Staff.CarrierAutoResolve) }),
        ("front support without a mission", new[] { typeof(Staff.FrontSupportAnytime.OrderOnPatch), typeof(Staff.FrontSupportAnytime.OrderOfPatch), typeof(Staff.FrontSupportAnytime.DropPatch), typeof(Staff.FrontSupportAnytime.DaysPatch), typeof(Staff.FrontSupportAnytime.ChoicesPatch), typeof(Staff.FrontSupportAnytime.VerdictPatch), typeof(Staff.FrontSupportAnytime.FrontsPatch), typeof(Staff.FrontSupportAnytime.HintPatch), typeof(Staff.FrontSupportAnytime.TipPatch) }),
        ("rebase by tanker", new[] { typeof(Staff.TankerRebase.ChoicesPatch), typeof(Staff.TankerRebase.SendPatch), typeof(Staff.TankerRebase.PlotPatch) }),
        ("strike launchers", new[] { typeof(Missiles.LauncherStrikes.MenuPatch), typeof(Missiles.LauncherStrikes.ArrivePatch), typeof(Missiles.LauncherStrikes.ViewPatch) }),
        ("nose on target", new[] { typeof(Battle.NoseOnTarget) }),
        ("ships keep firing", new[] { typeof(Battle.ShipsKeepFiring) }),
        ("kongo guidance", new[] { typeof(Battle.KongoGuidance) }),
        ("holding fire", new[] { typeof(Battle.HoldingFire) }),
        ("strikers shoot aircraft", new[] { typeof(Battle.StrikersShootAircraft) }),
        ("steady clouds", new[] { typeof(Battle.SteadyClouds) }),
        ("sea life in battles", new[] { typeof(Battle.SeaLifeTraffic) }),
        ("birds, pods and shoals", new[] { typeof(Battle.SeaLife) }),
        ("deck crew scale", new[] { typeof(Battle.DeckCrewScale) }),
        ("soryu decoy release", new[] { typeof(Battle.SoryuDecoyRelease) }),
        ("landless assault", new[] { typeof(Battle.LandlessAssault) }),
        ("token garrison", new[] { typeof(Battle.TokenGarrison.Unopposed), typeof(Battle.TokenGarrison.AfterCapture) }),
        ("airfield stocks", new[] { typeof(Missiles.AirfieldStocks.BindPatch), typeof(Missiles.AirfieldStocks.SetUpPatch), typeof(Missiles.AirfieldStocks.AddLoadPatch), typeof(Missiles.AirfieldStocks.LoadoutOwners), typeof(Missiles.AirfieldStocks.CanArmPatch), typeof(Missiles.AirfieldStocks.NeedsPatch), typeof(Missiles.AirfieldStocks.ReservePatch), typeof(Missiles.AirfieldStocks.CopyPatch), typeof(Missiles.AirfieldStocks.SortiePatch), typeof(Missiles.AirfieldStocks.LeftForPatch), typeof(Missiles.AirfieldStocks.FieldsPatch), typeof(Missiles.AirfieldStocks.CardPatch) }),
        ("hide empty loadouts", new[] { typeof(Staff.EmptyLoadouts), typeof(Staff.EmptyDeckLoadouts) }),
        ("loadout card names", new[] { typeof(Staff.LoadoutCardNames), typeof(Staff.LoadoutCardPicked) }),
        ("readable loadout names", new[] { typeof(Staff.ShownLoadoutNames.GamePatch), typeof(Staff.ShownLoadoutNames.DeckPatch), typeof(Staff.ShownLoadoutNames.ConverterPatch), typeof(Staff.ShownLoadoutNames.TellPatch), typeof(Staff.ShownLoadoutNames.PendingPatch), typeof(Staff.ShownLoadoutNames.RefusedPatch) }),
        ("deployment loadout names", new[] { typeof(Staff.ShownLoadoutNames.RowPatch), typeof(Staff.ShownLoadoutNames.StepperPatch), typeof(Staff.ShownLoadoutNames.ScreenPatch) }),
        ("missing text log", new[] { typeof(Staff.MissingTextLog) }),
        ("stocks orders", new[] { typeof(Staff.StocksOrdersPanel) }),
        ("ships tab as cards", new[] { typeof(Staff.OldShipsTab) }),
        ("airfield base button", new[] { typeof(Staff.AirfieldBaseButton) }),
        ("wing restock button", new[] { typeof(Staff.WingRestockButton.LoadPatch), typeof(Staff.WingRestockButton.RefreshPatch), typeof(Staff.WingRestockButton.OrderListPatch) }),
        ("strike loadout names", new[] { typeof(Staff.StrikeLoadoutNames) }),
        ("identify breaks formation", new[] { typeof(Battle.IdentifyBreaksFormation.FromRightClick), typeof(Battle.IdentifyBreaksFormation.FromIdentifyMode), typeof(Battle.IdentifyBreaksFormation.AirDone), typeof(Battle.IdentifyBreaksFormation.SurfaceDone) }),
        ("formation return button and width", new[] { typeof(Battle.FormationReturnButton) }),
        ("formation manager follows the map", new[] { typeof(Battle.FormationManagerScroll), typeof(Battle.FormationManagerScroll.ClickPatch), typeof(Battle.FormationManagerScroll.WheelPatch) }),
        ("sonobuoy drop on point", new[] { typeof(Battle.SonobuoyDropOnPoint) }),
        ("dodge overrides course",new[] { typeof(Battle.DodgeOverridesCourse) }),
        ("harder dodge", new[] { typeof(Battle.HarderDodge.Sooner), typeof(Battle.HarderDodge.Begin), typeof(Battle.HarderDodge.Hold) }),
        ("battle-start flights of four", new[] { typeof(Battle.BattleStartFlightsOfFour) }),
        ("battle names without the base", new[] { typeof(Battle.NamesWithoutBase) }),
        ("airfield flights of four",new[] { typeof(Battle.AirbaseFlightsOfFour.LaunchPatch), typeof(Battle.AirbaseFlightsOfFour.ScramblePatch) }),
        ("leader selection", new[] { typeof(Battle.DoubleClickLeader.Down), typeof(Battle.DoubleClickLeader.Up) }),
        ("area orders click", new[] { typeof(Staff.AreaOrdersClick) }),
        ("commander price effects", new[] { typeof(Staff.CommanderEffects.PricePatch) }),
        ("career screen effects", new[] { typeof(Staff.CommanderEffects.CareerScreenPatch), typeof(Staff.CommanderEffects.CareerScreenPatch.ViewPatch), typeof(Staff.CommanderEffects.CareerScreenPatch.StepPatch), typeof(Staff.CommanderEffects.CareerScreenPatch.SumPatch) }),
        ("coastal missile batteries", new[] { typeof(Map.CoastalMissiles) }),
        ("intercept overlay", new[] { typeof(Map.InterceptLayerPatches.AttachPatch), typeof(Map.InterceptLayerPatches.DetachPatch), typeof(Map.InterceptLayerPatches.TickPatch) }),
        ("radar coverage", new[] { typeof(Map.RadarLayer.MenuPatch), typeof(Map.RadarLayer.AttachPatch), typeof(Map.RadarLayer.DetachPatch), typeof(Map.RadarLayer.TickPatch) }),
        ("battle sonar coverage", new[] { typeof(Battle.BattleSonarLayer.TickPatch), typeof(Battle.BattleSonarLayer.DisposePatch) }),
        ("launcher error guard", new[] { typeof(Battle.LauncherGuard) }),
        ("contact areas in battle", new[] { typeof(Battle.ContactAreas.LaunchPatch), typeof(Battle.ContactAreas.TickPatch), typeof(Battle.ContactAreas.DisposePatch) }),
        ("battle radar coverage", new[] { typeof(Battle.BattleRadarLayer.TickPatch), typeof(Battle.BattleRadarLayer.DisposePatch) }),
        ("torpedo no-escape range", new[] { typeof(Battle.TorpedoNoEscape.AimPatch), typeof(Battle.TorpedoNoEscape.TickPatch), typeof(Battle.TorpedoNoEscape.DisposePatch) }),
        ("jamming hints", new[] { typeof(Battle.JamHints.ShownPatch), typeof(Battle.JamHints.GonePatch) }),
        ("jamming reach to ships", new[] { typeof(Battle.JamHints.ShipLinePatch) }),
        ("map hints", new[] { typeof(Battle.MapHints.MapPatch), typeof(Battle.MapHints.TickPatch), typeof(Battle.MapHints.DisposePatch) }),
        ("submarine fight fighters", new[] { typeof(Battle.SubmarineFightFighters), typeof(Battle.SubmarineFightFighters.HiddenSubPatch) }),
        ("launcher radars", new[] { typeof(Map.LauncherRadars) }),
        ("coastal missile places", new[] { typeof(Map.CoastalMissilePlaces) }),
        ("hills in the way", new[] { typeof(Battle.HillsInTheWay.TargetsPatch), typeof(Battle.HillsInTheWay.OrderPatch) }),
        ("fighters guard bases", new[] { typeof(Battle.FightersGuardBases) }),
        ("missiles pass own ships", new[] { typeof(Battle.MissilesPassOwnShips) }),
        ("enemy ship cover", new[] { typeof(Battle.EnemyShipCover.PortPatch), typeof(Battle.EnemyShipCover.CoverPatch) }),
        ("distant fighters", new[] { typeof(Battle.DistantFighters), typeof(Battle.DistantFighters.CountPatch), typeof(Battle.DistantFighters.StartPatch) }),
        ("sonobuoy patterns", new[] { typeof(Battle.SonobuoyPatternTool.DownPatch), typeof(Battle.SonobuoyPatternTool.UpPatch) }),
        ("formation manager", new[] { typeof(Battle.FormationManagerFixes.TabIndexGetPatch), typeof(Battle.FormationManagerFixes.TabIndexSetPatch), typeof(Battle.FormationManagerFixes.SelectCategoryPatch), typeof(Battle.FormationManagerFixes.SelectionLayoutPatch), typeof(Battle.FormationManagerFixes.MapPicksGroupPatch) }),
        ("enemy ships air sense", new[] { typeof(Battle.EnemyShipsAirSense.AssignPatch), typeof(Battle.EnemyShipsAirSense.ChasePatch), typeof(Battle.EnemyShipsAirSense.RaidPatch) }),
        ("enemy offensives", new[] { typeof(Battle.EnemyOffensives.NextPeakPatch), typeof(Battle.EnemyOffensives.PeaksPatch) }),
        ("landing navies", new[] { typeof(Battle.LandingNavies.ComposePatch), typeof(Battle.LandingNavies.LiftPatch), typeof(Battle.LandingNavies.LoadPatch) }),
        ("aircraft limits", new[] { typeof(Staff.AircraftLimit.OrderPatch), typeof(Staff.AircraftLimit.RequestPatch), typeof(Staff.AircraftLimit.RowPatch) }),
        ("ships changed to a better model", new[] { typeof(Missiles.ReplacedUnits) }),
        ("helicopter mixes", new[] { typeof(Staff.HelicopterMixes.SimPatch), typeof(Staff.HelicopterMixes.CareerPatch), typeof(Staff.HelicopterMixes.ChoicesPatch), typeof(Staff.HelicopterMixes.TypesPatch) }),
        ("finite fleets", new[] { typeof(Battle.FiniteGroups.ClassesPatch), typeof(Battle.FiniteGroups.DrawPatch), typeof(Battle.FiniteLandingEscorts) }),
        ("modern ground forces", new[] { typeof(Battle.ModernGroundForces) }),
        ("enemy destroyer groups", new[] { typeof(Battle.EnemyDestroyerGroups) }),
        ("enemy air sense", new[] { typeof(Battle.EnemyAirSense.React), typeof(Battle.EnemyAirSense.StrikeGroupPatch), typeof(Battle.EnemyAirSense.StrikeAtPatch), typeof(Battle.EnemyAirSense.LaunchPatch), typeof(Battle.EnemyAirSense.FlyDeckPatch), typeof(Battle.EnemyAirSense.ChasePatch) }),
        ("fuel readout", new[] { typeof(Staff.FuelReadout) }),
        ("dry ships stop", new[] { typeof(Staff.FuelRescue.SpeedPatch), typeof(Staff.FuelRescue.TextPatch), typeof(Staff.FuelRescue.CoursePatch) }),
        ("fuel warning", new[] { typeof(Staff.FuelAsk.CoursePatch), typeof(Staff.FuelAsk.MissionPatch), typeof(Staff.FuelAsk.FramePatch) }),
        ("track and engage", new[] { typeof(Map.TrackEnemy.HasMenuPatch), typeof(Map.TrackEnemy.MenuPatch), typeof(Map.TrackEnemy.QuarryPatch), typeof(Map.TrackEnemy.MissionPatch), typeof(Map.TrackEnemy.CoursePatch), typeof(Map.TrackEnemy.StepPatch) }),
        ("weightier letters", new[] { typeof(Staff.WeightyLetters) }),
        ("newer ship missiles", new[] { typeof(Staff.NewerShipMissiles) }),
        ("drag select", new[] { typeof(Battle.DragSelect.DownPatch), typeof(Battle.DragSelect.UpPatch), typeof(Battle.DragSelect.OrderPatch), typeof(Battle.DragSelect.WeaponOrderPatch), typeof(Battle.DragSelect.OneVoicePatch), typeof(Battle.DragSelect.OwnMenuPatch), typeof(Battle.DragSelect.MapMenuPatch), typeof(Battle.DragSelect.FormationMenuPatch) }),
        ("air torpedo salvo", new[] { typeof(Battle.AirTorpedoSalvo) }),
        ("air torpedo aim", new[] { typeof(Battle.AirTorpedoAim) }),
        ("air torpedo contact", new[] { typeof(Battle.AirTorpedoContact.WatchPatch), typeof(Battle.AirTorpedoContact.DropPatch) }),
        ("launch cap", new[] { typeof(Battle.LaunchCap.TagPatch), typeof(Battle.LaunchCap.LaunchedPatch), typeof(Battle.LaunchCap.MenuPatch) }),
        ("asw screen", new[] { typeof(Battle.AswScreen.LaunchPatch), typeof(Battle.AswScreen.OwnMenuPatch), typeof(Battle.AswScreen.MenuPatch) }),
        ("right-click own unit", new[] { typeof(Battle.RightClickOwnUnit) }),
        ("own unit menu", new[] { typeof(Battle.OwnUnitMenu) }),
        ("flights restored", new[] { typeof(Battle.FlightRestore.SentHomePatch), typeof(Battle.FlightRestore.CalledOffPatch), typeof(Battle.FlightRestore.TickPatch) }),
        ("waypoint depth", new[] { typeof(Battle.WaypointDepth) }),
        ("engage with, Esc", new[] { typeof(Battle.DragSelect.EscapePatch) }),
        ("formation manager shift-click", new[] { typeof(Battle.DragSelect.ManagerRowPatch) }),
        ("co-op", new[] { typeof(Coop.CoopPatches.RunPatch), typeof(Coop.CoopPatches.SavePatch), typeof(Coop.CoopPatches.FightPatch), typeof(Coop.CoopPatches.BattlePatch), typeof(Coop.CoopPatches.FastForwardPatch), typeof(Coop.CoopPatches.FastForwardFramePatch) }),
        ("co-op nations", new[] { typeof(Coop.Theaters.UnitPatch), typeof(Coop.Theaters.BasePatch), typeof(Coop.Theaters.SquadronPatch), typeof(Coop.Theaters.TextPatch), typeof(Coop.Theaters.BaseTextPatch), typeof(Coop.Theaters.StepPatch),
            typeof(Coop.GatePatches.OrderPatch), typeof(Coop.GatePatches.SilentPatch), typeof(Coop.GatePatches.MakerPatch), typeof(Coop.GatePatches.FormPatch), typeof(Coop.GatePatches.ReservePatch), typeof(Coop.GatePatches.SteerPatch), typeof(Coop.GatePatches.FightPatch), typeof(Coop.GatePatches.SpendPatch), typeof(Coop.GatePatches.PointsPatch) }),
        ("co-op battles", new[] { typeof(Coop.BattleTogether.BackPatch), typeof(Coop.Theaters.SidesPatch) }),
        ("opening days", new[] { typeof(Opening.OpeningDays.StartPatch), typeof(Opening.OpeningDays.MakePatch), typeof(Opening.OpeningDays.LoadPatch), typeof(Opening.ReportFirstPatch) }),
        ("airlifts left", new[] { typeof(Staff.AirliftsLeft.TabPatch), typeof(Staff.AirliftsLeft.LinePatch) }),
        ("land on the lane chart", new[] { typeof(Map.LaneChartLand) }),
        ("all strike targets", new[] { typeof(Staff.AllTargets) }),
        ("points for merchants", new[] { typeof(Staff.MerchantPoints.ReportPatch) }),
        ("points for spy ships", new[] { typeof(Staff.SpyShipPoints) }),
        ("faster battles", new[] { typeof(Battle.FasterBattles.Lookouts), typeof(Battle.FasterBattles.Ashore), typeof(Battle.FasterBattles.AirfieldLook), typeof(Battle.FasterBattles.AirfieldLook.CountOnce) }),
        ("battle unit limit", new[] { typeof(Battle.UnitLimit.PlanPatch), typeof(Battle.UnitLimit.TellPatch), typeof(Battle.UnitLimit.OursPatch), typeof(Battle.UnitLimit.TheirsPatch), typeof(Battle.UnitLimit.TheirFieldsPatch), typeof(Battle.UnitLimit.PassingPatch), typeof(Battle.UnitLimit.NeutralsPatch) }),
        ("deep enough starts", new[] { typeof(Battle.DeepEnoughStarts.FirstPatch), typeof(Battle.DeepEnoughStarts.GroupPatch), typeof(Battle.DeepEnoughStarts.ShipPatch) }),
        ("fresh radio calls", new[] { typeof(Battle.FreshRadio) }),
        ("joining a formation", new[] { typeof(Battle.JoinFast) }),
        ("ship kinds", new[] { typeof(Map.ShipKinds) }),
        ("ratings by fit", new[] { typeof(WarRoom.FitSensors) }),
        ("land missiles first", new[] { typeof(Missiles.PureLandMissilesFirst.LaunchPatch), typeof(Missiles.PureLandMissilesFirst.MenuPatch) }),
        ("pairs at stealth aircraft", new[] { typeof(Battle.PairsAtStealth) }),
        ("stealth fighters stand off", new[] { typeof(Battle.StealthStandOff.SteerPatch), typeof(Battle.StealthStandOff.CommanderPatch) }),
        ("air defence reach", new[] { typeof(Battle.AirDefenceReach.ShipPatch), typeof(Battle.AirDefenceReach.SettledPatch), typeof(Battle.AirDefenceReach.FightersPatch) }),
        ("unaimed missiles are threats", new[] { typeof(Battle.UnaimedMissiles) }),
        ("dodging ships keep off land", new[] { typeof(Battle.DodgeKeepsOffLand.ShipPatch), typeof(Battle.DodgeKeepsOffLand.SubmarinePatch) }),
        ("masts stay down", new[] { typeof(Battle.MastsStayDown) }),
        ("damaged submarines louder", new[] { typeof(Battle.DamagedBoatsLouder) }),
        ("enemy damage unknown", new[] { typeof(Battle.DamageUnknown.ListPatch), typeof(Battle.DamageUnknown.OutcomePatch) }),
        ("chase limit", new[] { typeof(Battle.ChaseLimit.PossiblePatch), typeof(Battle.ChaseLimit.AttackPatch), typeof(Battle.ChaseLimit.CommanderPatch) }),
        ("sighting memory", new[] { typeof(Battle.SightingMemory) }),
        ("formation manager row selects", new[] { typeof(Battle.FormationManagerFixes.RowSelectsUnitPatch) }),
    };

    internal static readonly List<string> Failed = new List<string>();

    /// <summary>Takes a failed group's patches out again. (Patch() returns the replaced methods, which cannot be unpatched; the originals are looked up.)</summary>
    private static void TakeBack(Type[] classes)
    {
        try
        {
            foreach (var original in Harmony.GetAllPatchedMethods().ToList())
            {
                var info = Harmony.GetPatchInfo(original);
                if (info == null) continue;
                foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).ToList())
                    if (p.owner == HarmonyId && classes.Contains(p.PatchMethod.DeclaringType)) _harmony.Unpatch(original, p.PatchMethod);
            }
        }
        catch (Exception ex) { Plugin.Log.LogWarning("Taking back a failed feature: " + ex.GetBaseException().Message); }
    }

    internal static void Install()
    {
        _harmony = new Harmony(HarmonyId);
        foreach (var (group, classes) in Groups)
        {
            var done = new List<MethodBase>();
            try
            {
                foreach (var c in classes)
                    done.AddRange(_harmony.CreateClassProcessor(c).Patch() ?? new List<MethodInfo>());
                Plugin.Log.LogInfo($"Patched: {group} ({done.Count} method(s)).");
            }
            catch (Exception ex)
            {
                TakeBack(classes);
                Failed.Add(group);
                Plugin.Log.LogError($"Feature '{group}' is off: {ex.GetBaseException().Message}");
            }
        }
        State.SaveRecovery.CatchUp();
        if (!Failed.Contains("co-op")) Coop.CoopGame.Start();
        WarRoom.WarRoomScreen.Start();
    }
}

/// <summary>Phase 0 proof: logs when a dynamic campaign's map opens, with the campaign id.</summary>
[HarmonyPatch]
internal static class CampaignOpenedPatch
{
    static MethodBase TargetMethod() =>
        AccessTools.Method("DynamicCampaignMod.UI.CampaignUI:AttachBars")
        ?? throw new MissingMethodException("DynamicCampaignMod.UI.CampaignUI", "AttachBars");

    internal static void Postfix()
    {
        try
        {
            Staff.AirSafety.Forget();
            var def = DynamicCampaignMod.Game.Session.CampaignSession.Sim?.State?.Definition;
            if (DynamicCampaignMod.Game.Session.CampaignSession.Sim != null) Missiles.MissileWar.EnsureSeeded(DynamicCampaignMod.Game.Session.CampaignSession.Sim);
            if (DynamicCampaignMod.Game.Session.CampaignSession.Sim != null) Staff.InitialOrders.Give(DynamicCampaignMod.Game.Session.CampaignSession.Sim);
            if (DynamicCampaignMod.Game.Session.CampaignSession.Sim != null) Opening.OpeningDays.Report(DynamicCampaignMod.Game.Session.CampaignSession.Sim.State);
            Plugin.Log.LogInfo($"Campaign opened: {def?.Id ?? "(unknown)"} from {def?.FilePath}. The add-on can see the core's campaign state.");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning("Campaign opened, but reading its state failed: " + ex.Message);
        }
    }
}
