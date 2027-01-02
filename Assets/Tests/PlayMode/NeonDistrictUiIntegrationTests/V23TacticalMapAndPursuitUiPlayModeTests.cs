using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NeonDistrict.Core;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.UI.Core;
using NeonDistrict.UI.Screens;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode.UI
{
    public class V23TacticalMapAndPursuitUiPlayModeTests
    {
        private string _tempSaveDir;
        private Keyboard _keyboard;
        private Mouse _mouse;
        private bool _createdKeyboard;
        private bool _createdMouse;

        [SetUp]
        public void SetUp()
        {
            _tempSaveDir = Path.Combine(Path.GetTempPath(), "NeonDistrict_V23Ui_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempSaveDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (GameRuntimeCoordinator.Instance != null)
            {
                UnityEngine.Object.DestroyImmediate(GameRuntimeCoordinator.Instance.gameObject);
            }

            if (UiStateMachineController.Instance != null)
            {
                UnityEngine.Object.DestroyImmediate(UiStateMachineController.Instance.gameObject);
            }

            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (_createdKeyboard && _keyboard != null)
            {
                InputSystem.RemoveDevice(_keyboard);
                _keyboard = null;
                _createdKeyboard = false;
            }

            if (_createdMouse && _mouse != null)
            {
                InputSystem.RemoveDevice(_mouse);
                _mouse = null;
                _createdMouse = false;
            }

            try
            {
                if (!string.IsNullOrEmpty(_tempSaveDir) && Directory.Exists(_tempSaveDir))
                {
                    Directory.Delete(_tempSaveDir, true);
                }
            }
            catch
            {
                // Ignore temp cleanup contention
            }
        }

        [UnityTest]
        public IEnumerator EcologyThreatAndAlertSync_InProductionScene()
        {
            var failures = new List<string>();
            yield return LoadProductionSceneAndBootstrap(failures);

            var coord = GameRuntimeCoordinator.Instance;
            if (coord == null || !coord.IsInitialized)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            var ui = coord.UiController;
            var bootstrap = coord.Bootstrap;
            EnsureInputDevices();

            // 1. Verify V2.3 global wiring, cover spots, and default collapsed F9 + focus state
            if (bootstrap.CoverAndLandmarks == null || !bootstrap.CoverAndLandmarks.IsBuilt)
            {
                failures.Add("Bootstrap.CoverAndLandmarks was not initialized in production scene.");
            }
            if (coord.CoverSpots == null || coord.CoverSpots.Count == 0)
            {
                failures.Add("WorldCoverSpot instances were not bound from metadata.");
            }
            if (coord.EcologyDirector == null)
            {
                failures.Add("GameRuntimeCoordinator.EcologyDirector was not initialized.");
            }
            if (coord.F9Panel == null || coord.F9Panel.IsVisible || ui.IsAuditOverlayVisible)
            {
                failures.Add("F9 audit panel must be collapsed by default on boot.");
            }

            VerifyFocus(failures, ui, bootstrap.FocusState, "ColdStart MainMenu", UiScreenState.MainMenu, false, false, 0f);
            ui.MainMenu.NewGameButton.onClick.Invoke();
            yield return null;
            yield return new WaitForFixedUpdate();
            VerifyFocus(failures, ui, bootstrap.FocusState, "NewGame GameplayHud", UiScreenState.GameplayHud, false, true, 1f);

            // 2. Gunshot via real InputSystem left mouse click triggers pedestrian panic through EcologyDirector
            var pedMgr = coord.PedestrianManager;
            var ecology = coord.EcologyDirector;
            if (pedMgr != null && ecology != null && pedMgr.Agents.Count > 0 && bootstrap.PlayerRig != null)
            {
                var targetPed = pedMgr.Agents[0];
                Vector3 nearPed = targetPed.Transform.position + new Vector3(0f, 0.05f, -5.0f);
                PositionPlayer(bootstrap.PlayerRig, nearPed, 0f);
                Physics.SyncTransforms();
                yield return null;

                int broadcastsBefore = ecology.GunshotThreatBroadcasts;
                int panicBefore = pedMgr.TotalPanicEvents;

                yield return ClickLeftMouse(_mouse);
                yield return new WaitForFixedUpdate();
                yield return null;

                if (ecology.GunshotThreatBroadcasts <= broadcastsBefore)
                {
                    failures.Add($"Real mouse fire did not reach CityEcologyDirector.GunshotThreatBroadcasts ({broadcastsBefore} -> {ecology.GunshotThreatBroadcasts}).");
                }
                if (pedMgr.TotalPanicEvents <= panicBefore || pedMgr.FleeingPedestrianCount <= 0)
                {
                    failures.Add($"Pedestrians did not flee after gunshot threat: panic={panicBefore}->{pedMgr.TotalPanicEvents}, fleeing={pedMgr.FleeingPedestrianCount}");
                }
            }
            else
            {
                failures.Add("PedestrianManager or EcologyDirector missing active pedestrians for gunshot panic test.");
            }

            // 3. Escalate CityAlertService -> sync to EcologyDirector, WantedPursuitDirector, CityRoadblockDirector
            int lowPedTarget = ecology != null ? ecology.TargetPedestrianCount : 0;
            int lowTrafficTarget = ecology != null ? ecology.TargetTrafficCount : 0;

            coord.Session.RecordCrimeEvent(6, 4, "v23_test_alert_escalate");
            coord.SyncCityAlertToWorld(force: false);
            yield return null;

            var alertState = coord.Session.GetCityAlertState();
            if (alertState.Level < CityAlertLevel.High)
            {
                failures.Add($"Expected CityAlertLevel >= High after crime escalation, got {alertState.Level}.");
            }
            if (ecology != null && ecology.CurrentAlertLevel != alertState.Level)
            {
                failures.Add($"EcologyDirector did not sync alert level: expected={alertState.Level}, actual={ecology.CurrentAlertLevel}.");
            }
            if (ecology != null && ecology.TargetPedestrianCount > lowPedTarget && alertState.PedestrianDensityMultiplier < 1.0)
            {
                failures.Add($"EcologyDirector pedestrian target did not reduce under high alert: low={lowPedTarget}, high={ecology.TargetPedestrianCount}.");
            }
            if (ecology != null && ecology.TargetTrafficCount > lowTrafficTarget && alertState.TrafficDensityMultiplier < 1.0)
            {
                failures.Add($"EcologyDirector traffic target did not reduce under high alert: low={lowTrafficTarget}, high={ecology.TargetTrafficCount}.");
            }
            if (coord.WantedDirector.PatrolDensityMultiplier <= 1.0f)
            {
                failures.Add($"WantedPursuitDirector patrol density did not scale with alert: {coord.WantedDirector.PatrolDensityMultiplier:F2}.");
            }
            if (coord.RoadblockDirector.ActiveRoadblockCount < 2)
            {
                failures.Add($"CityRoadblockDirector did not activate roadblocks under high alert: active={coord.RoadblockDirector.ActiveRoadblockCount}.");
            }

            Assert.IsEmpty(failures, "EcologyThreatAndAlertSync_InProductionScene failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator TacticalMinimapPursuitAndAdaptiveZoom_InProductionScene()
        {
            var failures = new List<string>();
            yield return LoadProductionSceneAndBootstrap(failures);

            var coord = GameRuntimeCoordinator.Instance;
            if (coord == null || !coord.IsInitialized)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            var ui = coord.UiController;
            var hud = ui.GameplayHud;
            var bootstrap = coord.Bootstrap;
            EnsureInputDevices();

            ui.MainMenu.NewGameButton.onClick.Invoke();
            yield return null;
            yield return new WaitForFixedUpdate();

            // Seed funds and purchase/deploy 2 vehicles for adaptive zoom + vehicle switch evasion
            coord.Session.Ledger.RecordIncome(AccountType.Bank, 50000, TransactionPurpose.General, "v23_zoom_seed", "V23测试资金");
            coord.Session.Vehicles.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "v23_buy_sedan");
            coord.Session.Vehicles.PurchaseVehicle("veh_sports_01", AccountType.Bank, "v23_buy_sports");
            coord.VehicleSpawner.SyncWithRegistry();
            coord.RefreshAllPanels();
            yield return null;

            // 1. On-foot minimap zoom baseline
            hud.StepMinimapZoom(1.0f, immediate: true);
            if (hud.IsDrivingZoomMode || !Mathf.Approximately(hud.TargetZoomRange, GameplayHudPanel.OnFootZoomRange))
            {
                failures.Add($"Expected on-foot minimap zoom ({GameplayHudPanel.OnFootZoomRange}m), got driving={hud.IsDrivingZoomMode}, target={hud.TargetZoomRange}.");
            }
            if (!hud.DisplayedZoomRangeText.Contains("步行"))
            {
                failures.Add($"Minimap zoom label missing '步行': '{hud.DisplayedZoomRangeText}'.");
            }

            // 2. Mount first vehicle via real E-key -> minimap auto-expands to DrivingZoomRange
            if (coord.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var sedan) && sedan != null)
            {
                sedan.TeleportAndReset(new Vector3(4f, 0.06f, -20f), 0f);
                PositionPlayer(bootstrap.PlayerRig, sedan.transform.position + new Vector3(2.0f, 0.05f, 0f), 270f);
                Physics.SyncTransforms();
                yield return TapKey(_keyboard, Key.E);
                yield return null;

                if (!coord.VehicleMount.IsMounted)
                {
                    failures.Add("Real E-key failed to mount deployed sedan.");
                }
                else
                {
                    hud.StepMinimapZoom(2.0f, immediate: false);
                    if (!hud.IsDrivingZoomMode || !Mathf.Approximately(hud.TargetZoomRange, GameplayHudPanel.DrivingZoomRange))
                    {
                        failures.Add($"Minimap did not switch to driving zoom target: driving={hud.IsDrivingZoomMode}, target={hud.TargetZoomRange}.");
                    }
                    if (hud.CurrentZoomRange <= GameplayHudPanel.OnFootZoomRange + 40f)
                    {
                        failures.Add($"Minimap zoom range did not expand while driving: current={hud.CurrentZoomRange:F1}m.");
                    }
                    if (!hud.DisplayedZoomRangeText.Contains("驾驶"))
                    {
                        failures.Add($"Minimap zoom label missing '驾驶': '{hud.DisplayedZoomRangeText}'.");
                    }
                }
            }
            else
            {
                failures.Add("Failed to spawn veh_sedan_01 for driving zoom test.");
            }

            // 3. Trigger pursuit + high alert roadblocks -> verify discovered police, roadblocks, search zone & cover/vehicle switch
            coord.Session.RecordCrimeEvent(5, 3, "v23_minimap_roadblock_alert");
            coord.SyncCityAlertToWorld(force: true);
            coord.WantedDirector.AddWantedStars(2, "V23MinimapPursuitTest");
            yield return null;
            yield return new WaitForFixedUpdate();

            if (hud.ActiveRoadblockBlipCount <= 0)
            {
                failures.Add($"Tactical minimap missing active roadblock blips: count={hud.ActiveRoadblockBlipCount}.");
            }
            if (hud.ActivePoliceBlipCount <= 0)
            {
                failures.Add($"Tactical minimap missing discovered police blips: count={hud.ActivePoliceBlipCount}.");
            }

            // Dismount via real E-key after mount toggleCooldown (0.25s) -> zoom returns to on-foot, and hide in a bound cover spot far from police
            if (coord.VehicleMount.IsMounted)
            {
                yield return WaitForMountCooldown();
                yield return TapKey(_keyboard, Key.E);
                yield return null;
                if (coord.VehicleMount.IsMounted)
                {
                    failures.Add("Real E-key failed to dismount deployed sedan after toggleCooldown.");
                }
                hud.StepMinimapZoom(2.0f, immediate: false);
                if (hud.IsDrivingZoomMode || !Mathf.Approximately(hud.TargetZoomRange, GameplayHudPanel.OnFootZoomRange))
                {
                    failures.Add($"Minimap did not return to on-foot zoom after dismount: driving={hud.IsDrivingZoomMode}, target={hud.TargetZoomRange}.");
                }
            }

            // Move police units far away and place player inside a bound cover spot to verify AreaSearch + search zone highlight
            var coverSpot = coord.CoverSpots != null && coord.CoverSpots.Count > 0 ? coord.CoverSpots[0] : null;
            if (coverSpot != null)
            {
                foreach (var unit in coord.WantedDirector.PoliceVehicles)
                {
                    if (unit != null && unit.RootObject != null)
                    {
                        unit.RootObject.transform.position = coverSpot.WorldPosition + new Vector3(70f, 0f, 70f);
                    }
                }
                PositionPlayer(bootstrap.PlayerRig, coverSpot.WorldPosition, 0f);
                Physics.SyncTransforms();
                yield return null;
                yield return new WaitForFixedUpdate();
                yield return null;

                if (coord.WantedDirector.CurrentPursuitPhase != PursuitPhase.AreaSearch)
                {
                    failures.Add($"Expected AreaSearch phase when out of police sight in cover, got {coord.WantedDirector.CurrentPursuitPhase}.");
                }
                if (!coord.WantedDirector.IsPlayerInCover)
                {
                    failures.Add("WantedPursuitDirector did not detect player inside bound WorldCoverSpot.");
                }
                if (!hud.IsSearchZoneHighlighted || hud.SearchZoneRadarDiameterPx <= 0f)
                {
                    failures.Add($"Tactical minimap did not highlight police search zone during AreaSearch: highlighted={hud.IsSearchZoneHighlighted}, diameter={hud.SearchZoneRadarDiameterPx:F1}.");
                }

                // Mount second vehicle out-of-sight -> triggers vehicle-switch disguise bonus
                if (coord.VehicleSpawner.TryGetSpawnedVehicle("veh_sports_01", out var sports) && sports != null)
                {
                    yield return WaitForMountCooldown();
                    sports.TeleportAndReset(coverSpot.WorldPosition + new Vector3(2.2f, 0.06f, 0f), 0f);
                    PositionPlayer(bootstrap.PlayerRig, sports.transform.position + new Vector3(1.8f, 0.05f, 0f), 270f);
                    Physics.SyncTransforms();
                    yield return TapKey(_keyboard, Key.E);
                    yield return null;
                    yield return new WaitForFixedUpdate();

                    if (!coord.VehicleMount.IsMounted)
                    {
                        failures.Add("Real E-key failed to mount second vehicle (veh_sports_01) for disguise test.");
                    }
                    if (!coord.WantedDirector.IsVehicleDisguised || coord.WantedDirector.VehicleSwitchEvadeBonusCount <= 0)
                    {
                        failures.Add($"Out-of-sight vehicle switch did not trigger disguise evade bonus: disguised={coord.WantedDirector.IsVehicleDisguised}, bonusCount={coord.WantedDirector.VehicleSwitchEvadeBonusCount}.");
                    }
                }
            }
            else
            {
                failures.Add("No bound WorldCoverSpot available for AreaSearch & cover test.");
            }

            coord.WantedDirector.ForceClearWanted("V23MinimapTestCleanup");
            Assert.IsEmpty(failures, "TacticalMinimapPursuitAndAdaptiveZoom_InProductionScene failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator V22LegacySaveAndV23RoundTripPersistence_InProductionScene()
        {
            var failures = new List<string>();
            yield return LoadProductionSceneAndBootstrap(failures);

            var coord = GameRuntimeCoordinator.Instance;
            if (coord == null || !coord.IsInitialized)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            var ui = coord.UiController;
            var bootstrap = coord.Bootstrap;
            EnsureInputDevices();

            ui.MainMenu.NewGameButton.onClick.Invoke();
            yield return null;
            yield return new WaitForFixedUpdate();

            // 1. V2.2 legacy save compatibility (schemaVersion=2 payload without V2.3 tradePriceModifiers)
            var v22Seed = new GameDomainSession(coord.ConfigCatalog, _tempSaveDir, equipDefaultWeapons: true);
            v22Seed.Ledger.RecordIncome(AccountType.Bank, 12000, TransactionPurpose.General, "v22_legacy_income", "V2.2历史收入");
            v22Seed.Vehicles.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "v22_legacy_buy_car");
            v22Seed.RecordCrimeEvent(2, 2, "v22_legacy_crime");
            v22Seed.SetWeatherLightingState(WeatherMode.NeonRainyNight, "v22_legacy_weather", "V2.2雨夜");

            long expectedV22Cash = v22Seed.Ledger.Cash;
            long expectedV22Bank = v22Seed.Ledger.Bank;
            long expectedV22Dirty = v22Seed.Ledger.Dirty;
            int expectedV22Events = v22Seed.EventLog.Count;

            var v22Snapshot = v22Seed.CaptureSnapshot(3, "V2.2历史兼容档");
            v22Snapshot.TradePriceModifiers = null;
            var v22Envelope = SaveSlotEnvelope.Create(3, v22Snapshot);
            string slot3Path = coord.Session.SaveStore.GetPrimaryPath(3);
            File.WriteAllText(slot3Path, v22Envelope.ToJson(), new UTF8Encoding(false));

            var v22Load = coord.LoadFromSlot(3);
            yield return null;
            if (!v22Load.LoadedSuccessfully
                || coord.Session.Ledger.Cash != expectedV22Cash
                || coord.Session.Ledger.Bank != expectedV22Bank
                || coord.Session.Ledger.Dirty != expectedV22Dirty
                || coord.Session.EventLog.Count != expectedV22Events
                || !coord.Session.Vehicles.IsOwned("veh_sedan_01")
                || coord.Session.GetWeatherLightingState().Mode != WeatherMode.NeonRainyNight)
            {
                failures.Add($"V2.2 legacy save compatibility failed: loaded={v22Load.LoadedSuccessfully}, bank={coord.Session.Ledger.Bank}/{expectedV22Bank}, weather={coord.Session.GetWeatherLightingState().Mode}.");
            }
            coord.DeleteSlot(3);

            // 2. V2.3 Shadow Trail contract progress -> choice -> settlement -> save/load round-trip
            yield return TapKey(_keyboard, Key.M);
            VerifyFocus(failures, ui, bootstrap.FocusState, "Open TacticalMap (M)", UiScreenState.TacticalMapAndContracts, false, false, 0f);
            var acceptBtn = coord.TacticalPanel.GetAcceptButton(ContractStateMachine.ShadowTrailContractId);
            if (acceptBtn == null)
            {
                failures.Add("TacticalMapContractPanel missing ShadowTrail accept button.");
            }
            else
            {
                acceptBtn.onClick.Invoke();
                yield return null;
            }
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, ui, bootstrap.FocusState, "Close TacticalMap (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            var orch = coord.ContractOrchestrator;
            if (!orch.IsShadowTrailActive || orch.ShadowTrailController == null)
            {
                failures.Add("ShadowTrail contract did not activate in ContractWorldOrchestrator.");
            }
            else
            {
                var st = orch.ShadowTrailController;
                st.BeginTailing();
                st.ForceArriveAtDealSiteAndStartInvestigation();
                yield return null;

                // Save mid-contract progress to slot 1 and reload to verify active ShadowTrail persistence
                var midSave = coord.SaveToSlot(1, "V2.3暗线追踪中途档");
                if (!midSave.Ok)
                {
                    failures.Add($"Mid-contract save to slot 1 failed: {midSave.ErrorMessage}");
                }

                // Advance to ChoicePending -> SellToRival -> Settle
                coord.Session.Contracts.AdvanceShadowTrailStage(ShadowTrailStage.IntelAcquired, "v23_test_intel");
                coord.Session.Contracts.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, "v23_test_choice_pending");
                st.StartOrRestoreActiveContract();
                yield return null;

                var choiceRes = coord.TacticalPanel.ChooseShadowTrailDelivery(ShadowTrailDeliveryChoice.SellToRival, "v23_test_sell_rival");
                if (!choiceRes.Ok)
                {
                    failures.Add($"ShadowTrail delivery choice failed: {choiceRes.ErrorCode} {choiceRes.ErrorMessage}");
                }

                var settleRes = st.CompleteExtractionAndSettle("v23_test_settle");
                if (!settleRes.Ok)
                {
                    failures.Add($"ShadowTrail extraction settlement failed: {settleRes.ErrorCode} {settleRes.ErrorMessage}");
                }
                yield return null;

                int expectedGuildRep = coord.Session.Factions.GetReputation("street_guild");
                int expectedRivalRep = coord.Session.Factions.GetReputation("industrial_syndicate");
                double expectedGuildMult = coord.Session.TradePrices.GetEffectiveMultiplier("street_guild");
                double expectedRivalMult = coord.Session.TradePrices.GetEffectiveMultiplier("industrial_syndicate");
                long expectedCash = coord.Session.Ledger.Cash;
                long expectedBank = coord.Session.Ledger.Bank;
                long expectedDirty = coord.Session.Ledger.Dirty;
                int expectedEvents = coord.Session.EventLog.Count;

                // Save settled V2.3 state to slot 2
                var saveRes = coord.SaveToSlot(2, "V2.3结算终档");
                if (!saveRes.Ok)
                {
                    failures.Add($"V2.3 settled save to slot 2 failed: {saveRes.ErrorMessage}");
                }

                // Reset via StartNewGame, then reload slot 2 and verify exact restoration
                coord.StartNewGame();
                yield return null;

                var loadRes = coord.LoadFromSlot(2);
                yield return null;
                if (!loadRes.LoadedSuccessfully)
                {
                    failures.Add($"Failed to reload V2.3 settled save from slot 2: {loadRes.Status} {loadRes.PrimaryError}");
                }
                else
                {
                    if (coord.Session.Factions.GetReputation("street_guild") != expectedGuildRep
                        || coord.Session.Factions.GetReputation("industrial_syndicate") != expectedRivalRep)
                    {
                        failures.Add($"Faction reputation mismatch after V2.3 reload: guild={coord.Session.Factions.GetReputation("street_guild")}/{expectedGuildRep}, rival={coord.Session.Factions.GetReputation("industrial_syndicate")}/{expectedRivalRep}.");
                    }
                    if (Math.Abs(coord.Session.TradePrices.GetEffectiveMultiplier("street_guild") - expectedGuildMult) > 0.001
                        || Math.Abs(coord.Session.TradePrices.GetEffectiveMultiplier("industrial_syndicate") - expectedRivalMult) > 0.001)
                    {
                        failures.Add($"Trade price multiplier mismatch after V2.3 reload: guild={coord.Session.TradePrices.GetEffectiveMultiplier("street_guild"):F3}/{expectedGuildMult:F3}, rival={coord.Session.TradePrices.GetEffectiveMultiplier("industrial_syndicate"):F3}/{expectedRivalMult:F3}.");
                    }
                    if (coord.Session.Ledger.Cash != expectedCash
                        || coord.Session.Ledger.Bank != expectedBank
                        || coord.Session.Ledger.Dirty != expectedDirty
                        || coord.Session.EventLog.Count != expectedEvents)
                    {
                        failures.Add($"Ledger/EventLog mismatch after V2.3 reload: cash={coord.Session.Ledger.Cash}/{expectedCash}, bank={coord.Session.Ledger.Bank}/{expectedBank}, dirty={coord.Session.Ledger.Dirty}/{expectedDirty}, events={coord.Session.EventLog.Count}/{expectedEvents}.");
                    }
                }

                // Reload mid-contract slot 1 and verify ShadowTrail stage restored cleanly
                var midLoad = coord.LoadFromSlot(1);
                yield return null;
                if (!midLoad.LoadedSuccessfully || !coord.ContractOrchestrator.IsShadowTrailActive || coord.ContractOrchestrator.CurrentShadowTrailStage != ShadowTrailStage.StealthInvestigate)
                {
                    failures.Add($"Mid-contract ShadowTrail reload failed: loaded={midLoad.LoadedSuccessfully}, active={coord.ContractOrchestrator.IsShadowTrailActive}, stage={coord.ContractOrchestrator.CurrentShadowTrailStage}.");
                }
            }

            // 3. Verify F9 audit overlay via real F9 key + focus restoration
            yield return TapKey(_keyboard, Key.F9);
            VerifyFocus(failures, ui, bootstrap.FocusState, "Open F9 Audit (F9)", UiScreenState.GameplayHud, true, false, 1f);
            if (!coord.F9Panel.IsAllChecksGreen || !coord.F9Panel.IsLedgerConservedGreen || !coord.F9Panel.IsReplayConsistentGreen)
            {
                failures.Add($"F9 audit checks not all green after V2.3 save/load: all={coord.F9Panel.IsAllChecksGreen}, ledger={coord.F9Panel.IsLedgerConservedGreen}, replay={coord.F9Panel.IsReplayConsistentGreen}.");
            }
            yield return TapKey(_keyboard, Key.F9);
            VerifyFocus(failures, ui, bootstrap.FocusState, "Collapse F9 Audit (F9)", UiScreenState.GameplayHud, false, true, 1f);

            Assert.IsEmpty(failures, "V22LegacySaveAndV23RoundTripPersistence_InProductionScene failures:\n" + string.Join("\n", failures));
        }

        private IEnumerator LoadProductionSceneAndBootstrap(List<string> failures)
        {
#if UNITY_EDITOR
            var loadedScene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath,
                new LoadSceneParameters(LoadSceneMode.Single));
            int waitFrames = 0;
            while (!loadedScene.isLoaded && waitFrames < 120)
            {
                waitFrames++;
                yield return null;
            }
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName, LoadSceneMode.Single);
#endif
            yield return null;
            yield return new WaitForFixedUpdate();

            var coord = GameRuntimeCoordinator.BootstrapForScene(_tempSaveDir, UiScreenState.MainMenu, equipDefaultWeapons: true);
            // Verify DisableSceneReload idempotency
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            coord.InitializeIfNeeded(_tempSaveDir, UiScreenState.MainMenu, equipDefaultWeapons: true);
            yield return null;

            if (coord == null || !coord.IsInitialized || coord.Bootstrap == null || coord.UiController == null)
            {
                failures.Add("Production scene failed to bootstrap GameRuntimeCoordinator.");
            }
        }

        private void EnsureInputDevices()
        {
            _keyboard = Keyboard.current;
            if (_keyboard == null)
            {
                _keyboard = InputSystem.AddDevice<Keyboard>();
                _createdKeyboard = true;
            }
            _keyboard.MakeCurrent();

            _mouse = Mouse.current;
            if (_mouse == null)
            {
                _mouse = InputSystem.AddDevice<Mouse>();
                _createdMouse = true;
            }
            _mouse.MakeCurrent();
        }

        private static IEnumerator WaitForMountCooldown()
        {
            for (int i = 0; i < 18; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            yield return null;
        }

        private static IEnumerator TapKey(Keyboard kb, Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
        }

        private static IEnumerator ClickLeftMouse(Mouse mouse)
        {
            var pressed = new MouseState();
            pressed.WithButton(MouseButton.Left, true);
            InputSystem.QueueStateEvent(mouse, pressed);
            yield return null;
            var released = new MouseState();
            released.WithButton(MouseButton.Left, false);
            InputSystem.QueueStateEvent(mouse, released);
            yield return null;
        }

        private static void PositionPlayer(ThirdPersonPlayerRig playerRig, Vector3 pos, float yawDegrees)
        {
            if (playerRig == null) return;
            bool wasEnabled = playerRig.Controller != null && playerRig.Controller.enabled;
            if (playerRig.Controller != null) playerRig.Controller.enabled = false;
            playerRig.transform.position = pos;
            playerRig.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            if (playerRig.Controller != null) playerRig.Controller.enabled = wasEnabled;
            playerRig.SetCameraAngles(yawDegrees, 10f);
        }

        private static void VerifyFocus(
            List<string> failures,
            UiStateMachineController ui,
            RuntimeFocusState focus,
            string stage,
            UiScreenState expectedState,
            bool expectedAudit,
            bool expectedLocked,
            float expectedTimeScale)
        {
            CursorLockMode expectedLock = expectedLocked ? CursorLockMode.Locked : CursorLockMode.None;
            bool expectedVisible = !expectedLocked;

            if (ui.CurrentState != expectedState)
            {
                failures.Add($"[{stage}] State mismatch: expected={expectedState}, actual={ui.CurrentState}");
            }
            if (ui.IsAuditOverlayVisible != expectedAudit)
            {
                failures.Add($"[{stage}] AuditOverlay mismatch: expected={expectedAudit}, actual={ui.IsAuditOverlayVisible}");
            }
            if (ui.DesiredCursorLockMode != expectedLock || (focus != null && focus.DesiredCursorLockMode != expectedLock))
            {
                failures.Add($"[{stage}] CursorLockMode mismatch: expected={expectedLock}, ui={ui.DesiredCursorLockMode}, focus={focus?.DesiredCursorLockMode}");
            }
            if (ui.IsCursorLocked != expectedLocked)
            {
                failures.Add($"[{stage}] IsCursorLocked mismatch: expected={expectedLocked}, actual={ui.IsCursorLocked}");
            }
            if (Cursor.visible != expectedVisible)
            {
                failures.Add($"[{stage}] Cursor.visible mismatch: expected={expectedVisible}, actual={Cursor.visible}");
            }
            if (!Mathf.Approximately(Time.timeScale, expectedTimeScale))
            {
                failures.Add($"[{stage}] Time.timeScale mismatch: expected={expectedTimeScale}, actual={Time.timeScale}");
            }
        }
    }
}
