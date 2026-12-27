using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NeonDistrict.Core;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NeonDistrict.Tests.PlayMode.UI
{
    public class V2EndToEndLoopPlayModeTests
    {
        private string _tempSaveDir;
        private Keyboard _keyboard;
        private Mouse _mouse;
        private bool _createdKeyboard;
        private bool _createdMouse;

        [SetUp]
        public void SetUp()
        {
            _tempSaveDir = Path.Combine(Path.GetTempPath(), "NeonDistrict_V2E2E_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempSaveDir);

            if (DynamicWeatherLightingController.Instance != null)
            {
                DynamicWeatherLightingController.Instance.SetWeather(WeatherMode.ClearDusk, transitionDurationSeconds: 0f, immediate: true);
            }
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

            if (DynamicWeatherLightingController.Instance != null)
            {
                DynamicWeatherLightingController.Instance.SetWeather(WeatherMode.ClearDusk, transitionDurationSeconds: 0f, immediate: true);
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

        private sealed class FrameCaptureMetrics
        {
            public bool Ok;
            public double MeanLum;
            public double StdDev;
            public double MeanR;
            public double MeanG;
            public double MeanB;
            public Color32[] Pixels;
        }

        [UnityTest]
        public IEnumerator V2EndToEndLoop_AllExperienceCriteria_WeatherCompare_V1Migration_AndF9Audit()
        {
            var failures = new List<string>();
            var savedScreenshots = new List<string>();
            string projectRoot = ResolveProjectRoot();
            string visualQaDir = Path.Combine(projectRoot, "visual-qa");
            Directory.CreateDirectory(visualQaDir);

            bool buildOk = true;
            bool bootOk = false;
            bool exp01Ok = true;
            bool exp02Ok = true;
            bool exp03Ok = true;
            bool exp04Ok = true;
            bool exp05Ok = true;

            bool pawnVisible = false;
            bool characterUprightVerified = false;
            bool cameraTurnVerified = false;
            bool hudCrisp = false;
            string primaryShotRelPath = string.Empty;

            // Telemetry for proof
            int roadblockCountHighAlert = 0;
            float patrolDensityHighAlert = 1f;
            double duskMeanLum = 0;
            double nightMeanLum = 0;
            double weatherPixelDiff = 0;
            float duskRoadSmoothness = 0f;
            float nightRoadSmoothness = 0f;
            float nightRainRate = 0f;
            float nightRainVol = 0f;

            float camYawDeltaDeg = 0f;
            float walkedMeters = 0f;
            bool garageHeistCompleted = false;
            bool garageHeistFailureHandled = false;
            bool garageHeistAbortHandled = false;
            bool upgradesAndInsuranceOk = false;
            bool alertTaxAndRestrictionOk = false;
            bool v1MigrationOk = false;
            bool tamperRejectedOk = false;
            bool f9AllGreen = false;

            // =========================================================================
            // EXP-05: Cold-Start NeonDistrict.unity & DisableSceneReload Idempotency
            // =========================================================================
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
            // Simulate DisableSceneReload repeated init calls
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            coord.InitializeIfNeeded(_tempSaveDir, UiScreenState.MainMenu, equipDefaultWeapons: true);
            yield return null;

            bootOk = coord != null
                && coord.IsInitialized
                && coord.Session != null
                && coord.UiController != null
                && coord.Bootstrap != null
                && coord.WeatherController != null
                && coord.RoadblockDirector != null
                && coord.ContractOrchestrator != null;

            if (!bootOk)
            {
                exp01Ok = exp02Ok = exp03Ok = exp04Ok = exp05Ok = false;
                failures.Add("V2 cold-start bootstrap failed to initialize coordinator or V2 world systems.");
                WriteV2RuntimeProof(
                    projectRoot, visualQaDir, buildOk, bootOk, failures,
                    pawnVisible, characterUprightVerified, cameraTurnVerified, hudCrisp, primaryShotRelPath, savedScreenshots,
                    exp01Ok, exp02Ok, exp03Ok, exp04Ok, exp05Ok,
                    roadblockCountHighAlert, patrolDensityHighAlert, duskMeanLum, nightMeanLum, weatherPixelDiff,
                    duskRoadSmoothness, nightRoadSmoothness, nightRainRate, nightRainVol,
                    camYawDeltaDeg, walkedMeters, garageHeistCompleted, garageHeistFailureHandled, garageHeistAbortHandled,
                    upgradesAndInsuranceOk, alertTaxAndRestrictionOk, v1MigrationOk, tamperRejectedOk, f9AllGreen);
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            if (UnityEngine.Object.FindObjectsByType<GameRuntimeCoordinator>(FindObjectsSortMode.None).Length != 1)
            {
                exp05Ok = false;
                failures.Add("Idempotent bootstrap created duplicate GameRuntimeCoordinator instances.");
            }

            EnsureInputDevices();
            var ui = coord.UiController;
            var bootstrap = coord.Bootstrap;
            var player = bootstrap.PlayerRig;
            var weather = coord.WeatherController;
            var roadblocks = coord.RoadblockDirector;

            // Ensure clean ClearDusk baseline before visual comparison
            weather.SetWeather(WeatherMode.ClearDusk, transitionDurationSeconds: 0f, immediate: true);
            coord.Session.SetWeatherLightingState(WeatherMode.ClearDusk, reason: "V2E2EBaseline");
            ui.SyncWeatherVisuals(WeatherMode.ClearDusk);

            // Verify MainMenu cold-start focus & collapsed F9 (EXP-02 / EXP-04)
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "ColdStart MainMenu", UiScreenState.MainMenu, false, false, 0f)) exp04Ok = false;
            if (coord.F9Panel == null || coord.F9Panel.IsVisible || ui.IsAuditOverlayVisible)
            {
                exp02Ok = false;
                failures.Add("F9AuditInspectorPanel must be collapsed by default on cold start.");
            }

            // Start New Game via real pointer click on MainMenu button -> GameplayHud
            var initialSession = coord.Session;
            bool newGameClickOk = true;
            yield return ClickButton(_mouse, ui.MainMenu.NewGameButton, "新建游戏", failures, "V2 MainMenu NewGame pointer click", ok => newGameClickOk = ok);
            yield return null;
            yield return new WaitForFixedUpdate();
            if (!newGameClickOk)
            {
                exp01Ok = false;
                exp04Ok = false;
            }
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "NewGame -> GameplayHud", UiScreenState.GameplayHud, false, true, 1f))
            {
                exp01Ok = false;
                exp04Ok = false;
            }
            if (coord.Session == initialSession || ui.GameplayHud == null || !ui.GameplayHud.OnboardingPanelRoot.activeInHierarchy)
            {
                exp01Ok = false;
                exp04Ok = false;
                failures.Add("V2 MainMenu NewGame pointer click did not create a fresh session or show Chinese onboarding guide.");
            }

            // Focus and dismiss Chinese onboarding guide via LeftAlt + real pointer click
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.LeftAlt));
            yield return null;
            if (!_keyboard.leftAltKey.isPressed)
            {
                exp01Ok = false;
                exp04Ok = false;
                failures.Add("V2 LeftAlt key input did not arrive while focusing Chinese onboarding guide.");
            }
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "V2 Onboarding focus (LeftAlt)", UiScreenState.GameplayHud, false, false, 1f))
            {
                exp01Ok = false;
                exp04Ok = false;
            }
            bool closeGuideClickOk = true;
            yield return ClickButton(_mouse, ui.CloseOnboardingButton, "关闭引导", failures, "V2 Close Chinese onboarding pointer click", ok => closeGuideClickOk = ok);
            if (!closeGuideClickOk)
            {
                exp01Ok = false;
                exp04Ok = false;
            }
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "V2 After closing Chinese onboarding", UiScreenState.GameplayHud, false, true, 1f))
            {
                exp01Ok = false;
                exp04Ok = false;
            }
            if (ui.GameplayHud != null && ui.GameplayHud.OnboardingPanelRoot.activeSelf)
            {
                exp01Ok = false;
                exp04Ok = false;
                failures.Add("V2 Chinese onboarding guide remained visible after real pointer click dismissal.");
            }

            // Seed test funds for V2 upgrades, insurance & contracts
            coord.Session.Ledger.RecordIncome(AccountType.Bank, 38000, TransactionPurpose.General, "v2_e2e_seed_bank", "V2端到端测试资金");
            coord.Session.Ledger.RecordIncome(AccountType.Dirty, 8000, TransactionPurpose.ContractReward, "v2_e2e_seed_dirty", "V2端到端测试黑钱");
            coord.RefreshAllPanels();
            yield return null;

            // Verify crisp Chinese UGUI HUD
            if (ui.RootCanvas != null && ui.RootCanvas.isActiveAndEnabled && ui.GameplayHud != null && ui.GameplayHud.IsVisible)
            {
                var scaler = ui.RootCanvas.GetComponent<CanvasScaler>();
                var hudTexts = ui.GameplayHud.GetComponentsInChildren<Text>(false);
                int validTexts = 0;
                if (hudTexts != null)
                {
                    for (int i = 0; i < hudTexts.Length; i++)
                    {
                        if (hudTexts[i] != null && hudTexts[i].font != null && hudTexts[i].fontSize >= 10 && !string.IsNullOrWhiteSpace(hudTexts[i].text))
                        {
                            validTexts++;
                        }
                    }
                }
                hudCrisp = scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize && validTexts >= 4;
            }
            if (!hudCrisp)
            {
                exp02Ok = false;
                failures.Add("V2 Chinese UGUI HUD crispness verification failed.");
            }

            // =========================================================================
            // EXP-01: Visual Readability, High-Alert Roadblocks & Dusk vs RainyNight PNG Comparison
            // =========================================================================
            Camera mainCam = Camera.main;
            if (mainCam == null || player == null || player.CharacterVisualRoot == null)
            {
                exp01Ok = false;
                failures.Add("Main Camera or ThirdPersonPlayerRig missing for V2 visual verification.");
            }
            else
            {
                player.SnapCameraImmediate();
                yield return null;

                // Player upright & visibility check
                var playerShotPath = Path.Combine(visualQaDir, "v2_shot_player.png");
                var playerCap = CaptureViewMetrics(mainCam, "V2_PlayerView", mainCam.transform.position, mainCam.transform.rotation, failures, playerShotPath, 960, 540);
                if (playerCap.Ok)
                {
                    primaryShotRelPath = "visual-qa/v2_shot_player.png";
                    savedScreenshots.Add(primaryShotRelPath);
                }
                else
                {
                    exp01Ok = false;
                }

                Bounds charBounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(player.CharacterVisualRoot.gameObject);
                float uprightDot = Vector3.Dot(player.CharacterVisualRoot.up, Vector3.up);
                float feetDelta = Mathf.Abs(player.FeetWorldY - player.GroundWorldY);
                pawnVisible = playerCap.Ok && charBounds.size.sqrMagnitude > 0.05f;
                characterUprightVerified = uprightDot >= 0.98f && feetDelta <= 0.35f && charBounds.size.y >= 1.2f;
                if (!pawnVisible || !characterUprightVerified)
                {
                    exp01Ok = false;
                    failures.Add($"Player readability check failed: pawnVisible={pawnVisible}, uprightDot={uprightDot:F3}, feetDelta={feetDelta:F3}, height={charBounds.size.y:F2}");
                }

                // Escalate city alert to High/Lockdown and verify roadblock + patrol density sync
                coord.Session.RecordCrimeEvent(5, 4, "v2_e2e_crime_high");
                coord.SyncCityAlertToWorld(force: true);
                yield return null;

                roadblockCountHighAlert = roadblocks.ActiveRoadblockCount;
                patrolDensityHighAlert = coord.WantedDirector.PatrolDensityMultiplier;
                if (roadblockCountHighAlert < 2 || patrolDensityHighAlert <= 1.0f)
                {
                    exp01Ok = false;
                    failures.Add($"High-alert roadblock/patrol linkage failed: roadblocks={roadblockCountHighAlert}, patrolMult={patrolDensityHighAlert:F2}");
                }

                // Capture ClearDusk avenue view (same pose will be reused for NeonRainyNight)
                Vector3 compareCamPos = new Vector3(0f, 3.8f, -18f);
                Quaternion compareCamRot = Quaternion.LookRotation((new Vector3(12f, 3.2f, 18f) - compareCamPos).normalized, Vector3.up);
                duskRoadSmoothness = bootstrap.WorldResult?.AsphaltMaterial != null && bootstrap.WorldResult.AsphaltMaterial.HasProperty("_Smoothness")
                    ? bootstrap.WorldResult.AsphaltMaterial.GetFloat("_Smoothness")
                    : 0f;

                var duskShotPath = Path.Combine(visualQaDir, "v2_shot_clear_dusk.png");
                var duskCap = CaptureViewMetrics(mainCam, "V2_ClearDusk", compareCamPos, compareCamRot, failures, duskShotPath, 640, 360);
                if (duskCap.Ok)
                {
                    duskMeanLum = duskCap.MeanLum;
                    savedScreenshots.Add("visual-qa/v2_shot_clear_dusk.png");
                }
                else
                {
                    exp01Ok = false;
                }

                // Trigger NeonRainyNight via REAL InputSystem F6 key (EXP-04 + EXP-03)
                yield return TapKey(_keyboard, Key.F6);
                if (ui.CurrentWeatherMode != WeatherMode.NeonRainyNight ||
                    coord.Session.GetWeatherLightingState().Mode != WeatherMode.NeonRainyNight ||
                    weather.TargetMode != WeatherMode.NeonRainyNight)
                {
                    exp04Ok = false;
                    failures.Add($"Real F6 key did not switch weather to NeonRainyNight: ui={ui.CurrentWeatherMode}, session={coord.Session.GetWeatherLightingState().Mode}, ctrl={weather.TargetMode}");
                }
                if (!VerifyFocus(failures, ui, bootstrap.FocusState, "After F6 weather toggle in HUD", UiScreenState.GameplayHud, false, true, 1f)) exp04Ok = false;

                // Advance smooth transition to completion and verify rain + wet asphalt + audio
                weather.AdvanceTransition(4.0f);
                if (weather.RainParticleSystem != null)
                {
                    weather.RainParticleSystem.Simulate(0.35f, withChildren: true, restart: false);
                    weather.RainParticleSystem.Play();
                }
                yield return null;

                nightRoadSmoothness = bootstrap.WorldResult?.AsphaltMaterial != null && bootstrap.WorldResult.AsphaltMaterial.HasProperty("_Smoothness")
                    ? bootstrap.WorldResult.AsphaltMaterial.GetFloat("_Smoothness")
                    : 0f;
                nightRainRate = weather.RainParticleSystem != null ? weather.RainParticleSystem.emission.rateOverTime.constant : 0f;
                nightRainVol = weather.RainAmbienceSource != null ? weather.RainAmbienceSource.volume : 0f;

                if (nightRoadSmoothness <= duskRoadSmoothness + 0.25f || nightRainRate < 400f || nightRainVol < 0.45f)
                {
                    exp03Ok = false;
                    failures.Add($"NeonRainyNight atmosphere parameters insufficient: roadSmooth={duskRoadSmoothness:F2}->{nightRoadSmoothness:F2}, rainRate={nightRainRate:F1}, rainVol={nightRainVol:F2}");
                }

                var nightShotPath = Path.Combine(visualQaDir, "v2_shot_neon_rainy_night.png");
                var nightCap = CaptureViewMetrics(mainCam, "V2_NeonRainyNight", compareCamPos, compareCamRot, failures, nightShotPath, 640, 360);
                if (nightCap.Ok)
                {
                    nightMeanLum = nightCap.MeanLum;
                    savedScreenshots.Add("visual-qa/v2_shot_neon_rainy_night.png");
                }
                else
                {
                    exp01Ok = false;
                }

                if (duskCap.Ok && nightCap.Ok)
                {
                    weatherPixelDiff = ComputeMeanRgbDiff(duskCap.Pixels, nightCap.Pixels);
                    if (weatherPixelDiff < 0.03)
                    {
                        exp01Ok = false;
                        failures.Add($"ClearDusk vs NeonRainyNight visual contrast too small: meanRgbDiff={weatherPixelDiff:F4}, duskLum={duskMeanLum:F4}, nightLum={nightMeanLum:F4}");
                    }
                }

                // Capture active roadblock landmark screenshot
                if (roadblocks.Roadblocks.Count > 0 && roadblocks.Roadblocks[0] != null)
                {
                    Vector3 rbPos = roadblocks.Roadblocks[0].Position;
                    Vector3 rbCamPos = rbPos + new Vector3(0f, 3.2f, -13f);
                    Quaternion rbCamRot = Quaternion.LookRotation((rbPos + Vector3.up * 1.2f - rbCamPos).normalized, Vector3.up);
                    var rbShotPath = Path.Combine(visualQaDir, "v2_shot_roadblock.png");
                    var rbCap = CaptureViewMetrics(mainCam, "V2_RoadblockLandmark", rbCamPos, rbCamRot, failures, rbShotPath, 640, 360);
                    if (rbCap.Ok)
                    {
                        savedScreenshots.Add("visual-qa/v2_shot_roadblock.png");
                    }
                    else
                    {
                        exp01Ok = false;
                    }
                }
            }

            // =========================================================================
            // EXP-02 & EXP-04: Chinese UI Flows (Alert Tax, Restriction, Garage Upgrades/Insurance, Rest & Pause Weather)
            // =========================================================================
            var alertState = coord.Session.GetCityAlertState();
            coord.RefreshAllPanels();
            yield return null;

            bool hudShowsAlertAndWeather = ui.GameplayHud.DisplayedCityAlertBadge.Contains(alertState.DisplayName)
                && ui.GameplayHud.DisplayedBlackMarketTaxSummary.Contains("高危限购")
                && ui.GameplayHud.DisplayedWeatherSummary.Contains("霓虹雨夜");
            if (!hudShowsAlertAndWeather)
            {
                exp02Ok = false;
                failures.Add($"HUD missing V2 alert/tax/weather info: alert='{ui.GameplayHud.DisplayedCityAlertBadge}', tax='{ui.GameplayHud.DisplayedBlackMarketTaxSummary}', weather='{ui.GameplayHud.DisplayedWeatherSummary}'");
            }

            // BankLaunderPanel (Tab) -> dynamic alert surcharge
            yield return TapKey(_keyboard, Key.Tab);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open BankLaunderPanel (Tab)", UiScreenState.SafehouseTerminal, false, false, 0f)) exp04Ok = false;
            coord.BankPanel.SelectChannel("safehouse_terminal");
            coord.BankPanel.SetLaunderAmount(2000);
            var launderQuote = coord.BankPanel.GetCurrentLaunderQuote();
            long bankBeforeLaunder = coord.Session.Ledger.Bank;
            coord.BankPanel.SubmitLaunderButton.onClick.Invoke();
            yield return null;
            bool taxOk = launderQuote.AlertFeeSurcharge > 0.0 && coord.Session.Ledger.Bank == bankBeforeLaunder + launderQuote.EstimatedNet;
            yield return TapKey(_keyboard, Key.Escape);

            // ArmoryLoadoutPanel (B) -> high-alert restriction
            yield return TapKey(_keyboard, Key.B);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open ArmoryLoadoutPanel (B)", UiScreenState.BlackMarketAndFactions, false, false, 0f)) exp04Ok = false;
            var heavyArmorBtn = coord.ArmoryPanel.GetArmorBuyButton("armor_heavy");
            var restrictedRes = coord.ArmoryPanel.PurchaseArmor("armor_heavy", "v2_e2e_restricted_armor");
            bool restrictionOk = heavyArmorBtn != null && !heavyArmorBtn.interactable && !restrictedRes.Ok && restrictedRes.ErrorCode == GameDomainSession.StoreEquipmentRestrictedError;
            alertTaxAndRestrictionOk = taxOk && restrictionOk;
            if (!alertTaxAndRestrictionOk)
            {
                exp02Ok = false;
                failures.Add($"Alert tax/restriction failed: taxOk={taxOk}, restrictionOk={restrictionOk}");
            }
            yield return TapKey(_keyboard, Key.Escape);

            // GarageImpoundPanel (G) -> purchase, upgrades (Armor/Nitro/Insurance), insured repair/redeem, Safehouse rest toggle
            yield return TapKey(_keyboard, Key.G);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open GarageImpoundPanel (G)", UiScreenState.GarageAndLoadout, false, false, 0f)) exp04Ok = false;
            coord.GaragePanel.GetPurchaseButton("veh_sedan_01")?.onClick.Invoke();
            yield return null;
            coord.GaragePanel.GetArmorUpgradeButton("veh_sedan_01")?.onClick.Invoke();
            coord.GaragePanel.GetNitroUpgradeButton("veh_sedan_01")?.onClick.Invoke();
            coord.GaragePanel.GetInsuranceUpgradeButton("veh_sedan_01")?.onClick.Invoke();
            yield return null;

            coord.Session.Vehicles.TryGetVehicle("veh_sedan_01", out var sedanUp);
            coord.Session.Vehicles.MarkDamaged("veh_sedan_01", "V2E2EInsuredRepair");
            coord.GaragePanel.Refresh();
            long bankBeforeRep = coord.Session.Ledger.Bank;
            coord.GaragePanel.GetRepairButton("veh_sedan_01")?.onClick.Invoke();
            yield return null;
            long netRep = bankBeforeRep - coord.Session.Ledger.Bank;

            coord.Session.Vehicles.ImpoundVehicle("veh_sedan_01", "V2E2EInsuredRedeem");
            coord.GaragePanel.Refresh();
            long bankBeforeRed = coord.Session.Ledger.Bank;
            coord.GaragePanel.GetRedeemButton("veh_sedan_01")?.onClick.Invoke();
            yield return null;
            long netRed = bankBeforeRed - coord.Session.Ledger.Bank;

            upgradesAndInsuranceOk = sedanUp != null
                && sedanUp.Upgrades.HasArmorReinforcement
                && sedanUp.Upgrades.HasNitroExpansion
                && sedanUp.Upgrades.HasVehicleInsurance
                && netRep > 0 && netRep < sedanUp.RepairCostBase
                && netRed > 0 && netRed < sedanUp.ImpoundFine;
            if (!upgradesAndInsuranceOk)
            {
                exp02Ok = false;
                failures.Add($"Garage upgrades/insurance failed: armor={sedanUp?.Upgrades.HasArmorReinforcement}, nitro={sedanUp?.Upgrades.HasNitroExpansion}, ins={sedanUp?.Upgrades.HasVehicleInsurance}, netRep={netRep}/{sedanUp?.RepairCostBase}, netRed={netRed}/{sedanUp?.ImpoundFine}");
            }

            // Safehouse Rest toggles weather from NeonRainyNight -> ClearDusk
            coord.GaragePanel.SafehouseRestButton.onClick.Invoke();
            yield return null;
            if (coord.Session.GetWeatherLightingState().Mode != WeatherMode.ClearDusk)
            {
                exp04Ok = false;
                failures.Add($"SafehouseRestButton did not toggle weather back to ClearDusk: got {coord.Session.GetWeatherLightingState().Mode}");
            }
            yield return TapKey(_keyboard, Key.Escape);

            // PauseMenu (ESC) weather button sync check
            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open PauseMenu (ESC)", UiScreenState.PauseMenu, false, false, 0f)) exp04Ok = false;
            ui.PauseMenu.NeonRainyNightButton.onClick.Invoke();
            yield return null;
            if (ui.CurrentWeatherMode != WeatherMode.NeonRainyNight || coord.Session.GetWeatherLightingState().Mode != WeatherMode.NeonRainyNight)
            {
                exp04Ok = false;
                failures.Add($"PauseMenu NeonRainyNight button did not sync session/UI: ui={ui.CurrentWeatherMode}, session={coord.Session.GetWeatherLightingState().Mode}");
            }
            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Resume GameplayHud (ESC)", UiScreenState.GameplayHud, false, true, 1f)) exp04Ok = false;

            // =========================================================================
            // EXP-03: Camera Feel, Locomotion & 4-Stage Black-Market Garage Heist + Branches
            // =========================================================================
            if (player != null && mainCam != null)
            {
                player.SnapCameraImmediate();
                yield return null;
                float yawBefore = mainCam.transform.eulerAngles.y;
                for (int f = 0; f < 6; f++)
                {
                    InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(60f, -4f) });
                    yield return null;
                }
                InputSystem.QueueStateEvent(_mouse, new MouseState { delta = Vector2.zero });
                for (int f = 0; f < 3; f++) yield return null;

                camYawDeltaDeg = Mathf.Abs(Mathf.DeltaAngle(yawBefore, mainCam.transform.eulerAngles.y));
                cameraTurnVerified = camYawDeltaDeg >= 10f;
                if (!cameraTurnVerified)
                {
                    exp03Ok = false;
                    failures.Add($"Real mouse delta camera turn too small: {camYawDeltaDeg:F2}deg");
                }

                player.SetCameraAngles(0f, 14f);
                yield return null;
                Vector3 walkStart = player.transform.position;
                yield return HoldKeysFixedFrames(_keyboard, new[] { Key.W }, 18);
                walkedMeters = Vector3.Distance(new Vector3(walkStart.x, 0f, walkStart.z), new Vector3(player.transform.position.x, 0f, player.transform.position.z));
                if (walkedMeters < 0.5f)
                {
                    exp03Ok = false;
                    failures.Add($"Real W-key walking displacement too small: {walkedMeters:F2}m");
                }

                // Verify on-foot UI open/close blocks conflicting inputs and restores walking control & camera
                bool onFootFocusOk = true;
                yield return VerifyUiFocusConflictAndRecovery(coord, ui, bootstrap, failures, driving: false, "V2 OnFoot TacticalMap Focus", ok => onFootFocusOk = ok);
                if (!onFootFocusOk)
                {
                    exp01Ok = false;
                    exp04Ok = false;
                }
            }

            // Accept 4th contract "黑市车库劫案" via TacticalMapContractPanel (M)
            yield return TapKey(_keyboard, Key.M);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open TacticalMap (M)", UiScreenState.TacticalMapAndContracts, false, false, 0f)) exp04Ok = false;
            long dirtyBeforeHeist = coord.Session.Ledger.Dirty;
            coord.TacticalPanel.GetAcceptButton(ContractStateMachine.GarageHeistContractId)?.onClick.Invoke();
            yield return null;
            yield return TapKey(_keyboard, Key.Escape);

            var orch = coord.ContractOrchestrator;
            if (!orch.IsGarageHeistActive || orch.CurrentGarageHeistStage != GarageHeistStage.PowerSabotage)
            {
                exp03Ok = false;
                failures.Add($"Garage heist accept did not enter PowerSabotage: active={orch.IsGarageHeistActive}, stage={orch.CurrentGarageHeistStage}");
            }
            else if (player != null)
            {
                // Stage 1 -> Stage 2 (PowerSabotage -> BreachRollerDoor) via real E-key
                PositionPlayer(player, orch.CurrentObjective.WorldPosition + new Vector3(1.0f, 0.05f, 0f), 270f);
                Physics.SyncTransforms();
                yield return TapKey(_keyboard, Key.E);

                // Stage 2 -> Stage 3 (BreachRollerDoor -> BreakoutRoadblock) via real E-key
                if (orch.CurrentObjective != null)
                {
                    PositionPlayer(player, orch.CurrentObjective.WorldPosition + new Vector3(1.5f, 0.05f, 0f), 270f);
                    Physics.SyncTransforms();
                    yield return TapKey(_keyboard, Key.E);
                }
                yield return WaitFixedFrames(6);

                // Stage 3 -> Stage 4 (Mount HeistTargetVehicle & breach roadblock with real W+Shift)
                if (orch.HeistTargetVehicle != null)
                {
                    // Approach from the west side of the heist coupe so the player stays clear of the x=-1.6 northbound traffic lane.
                    PositionPlayer(player, orch.HeistTargetVehicle.transform.position + new Vector3(-2.2f, 0.05f, 0f), 90f);
                    Physics.SyncTransforms();
                    yield return TapKey(_keyboard, Key.E);

                    if (!coord.VehicleMount.IsMounted || coord.VehicleMount.CurrentVehicle != orch.HeistTargetVehicle)
                    {
                        exp03Ok = false;
                        failures.Add($"Real E-key did not mount HeistTargetVehicle: mounted={coord.VehicleMount.IsMounted}, current={coord.VehicleMount.CurrentVehicle?.VehicleId ?? "null"}.");
                    }

                    // Align on the east half of North Avenue (x=+1.4, clear of x=-1.6/-4.0 traffic lanes and flanking patrol cars)
                    // and drive through Roadblock_NorthAvenue (0, 0, 44) with real W + LeftShift.
                    orch.HeistTargetVehicle.TeleportAndReset(new Vector3(1.4f, 0.06f, 22f), 0f);
                    Physics.SyncTransforms();
                    yield return null;
                    yield return new WaitForFixedUpdate();
                    yield return HoldKeysFixedFramesUntil(_keyboard, new[] { Key.W, Key.LeftShift }, 90, () => orch.IsHeistRoadblockBreached);

                    // Fallback to Roadblock_WestAvenue (-42, 0, 0) along the traffic-free z=0 median if a pursuit vehicle crossed North Avenue.
                    if (!orch.IsHeistRoadblockBreached && orch.HeistTargetVehicle != null && coord.VehicleMount.CurrentVehicle == orch.HeistTargetVehicle)
                    {
                        orch.HeistTargetVehicle.TeleportAndReset(new Vector3(-20f, 0.06f, 0f), 270f);
                        Physics.SyncTransforms();
                        yield return null;
                        yield return new WaitForFixedUpdate();
                        yield return HoldKeysFixedFramesUntil(_keyboard, new[] { Key.W, Key.LeftShift }, 90, () => orch.IsHeistRoadblockBreached);
                    }

                    // Verify driving-state UI open/close blocks conflicting inputs and restores driving control & chase camera
                    // on a clear northbound avenue segment before Stage 4 delivery settlement.
                    if (orch.HeistTargetVehicle != null && coord.VehicleMount.IsMounted)
                    {
                        orch.HeistTargetVehicle.TeleportAndReset(new Vector3(4f, 0.06f, -34f), 0f);
                        Physics.SyncTransforms();
                        yield return null;
                        yield return new WaitForFixedUpdate();
                    }
                    bool drivingFocusOk = true;
                    yield return VerifyUiFocusConflictAndRecovery(coord, ui, bootstrap, failures, driving: true, "V2 Driving TacticalMap Focus", ok => drivingFocusOk = ok);
                    if (!drivingFocusOk)
                    {
                        exp01Ok = false;
                        exp04Ok = false;
                    }

                    // Stage 4 -> Safehouse delivery auto-settle
                    if (orch.CurrentObjective != null && orch.HeistTargetVehicle != null)
                    {
                        Vector3 delivPos = orch.CurrentObjective.WorldPosition;
                        orch.HeistTargetVehicle.TeleportAndReset(delivPos + new Vector3(0f, 0.06f, 1.0f), 180f);
                        Physics.SyncTransforms();
                        yield return null;
                        yield return new WaitForFixedUpdate();
                    }
                }

                garageHeistCompleted = !orch.HasActiveWorldContract
                    && coord.Session.Ledger.Escrow == 0
                    && coord.Session.Ledger.Dirty > dirtyBeforeHeist
                    && orch.ActiveSpawnedObjectCount == 0;
                if (!garageHeistCompleted)
                {
                    exp03Ok = false;
                    failures.Add($"Garage heist 4-stage completion failed: active={orch.HasActiveWorldContract}, stage={orch.CurrentGarageHeistStage}, breached={orch.IsHeistRoadblockBreached}, escrow={coord.Session.Ledger.Escrow}, dirty={coord.Session.Ledger.Dirty}/{dirtyBeforeHeist}, objs={orch.ActiveSpawnedObjectCount}");
                }
            }

            coord.WantedDirector.ForceClearWanted("V2E2EPostHeistSuccess");

            // Failure branch: target vehicle destroyed
            orch.AcceptAndSpawnContract(ContractStateMachine.GarageHeistContractId, AccountType.Bank, "v2_e2e_gh_fail_accept");
            orch.BeginContractExecution(ContractApproach.Stealth, "V2E2EFailPower");
            orch.CompleteExecutionObjectiveAndBeginEscape("V2E2EFailBreach");
            yield return null;
            if (orch.HeistTargetVehicle != null)
            {
                orch.TryMountHeistTargetVehicle();
                orch.HeistTargetVehicle.ApplyImpactDamage(999, "V2E2EFatalCrash");
                yield return null;
                yield return new WaitForFixedUpdate();
            }
            garageHeistFailureHandled = !orch.HasActiveWorldContract && coord.Session.Ledger.Escrow == 0 && orch.ActiveSpawnedObjectCount == 0;
            if (!garageHeistFailureHandled)
            {
                exp03Ok = false;
                failures.Add("Garage heist vehicle-destroyed failure branch did not settle/cleanup cleanly.");
            }

            coord.WantedDirector.ForceClearWanted("V2E2EPostHeistFail");

            // Abort branch
            orch.AcceptAndSpawnContract(ContractStateMachine.GarageHeistContractId, AccountType.Bank, "v2_e2e_gh_abort_accept");
            orch.BeginContractExecution(ContractApproach.Assault, "V2E2EAbortAssault");
            yield return null;
            orch.AbortActiveContract("V2E2EPlayerAbort", "v2_e2e_gh_abort_exec");
            garageHeistAbortHandled = !orch.HasActiveWorldContract && coord.Session.Ledger.Escrow == 0 && orch.ActiveSpawnedObjectCount == 0;
            if (!garageHeistAbortHandled)
            {
                exp03Ok = false;
                failures.Add("Garage heist abort branch did not settle/cleanup cleanly.");
            }
            coord.WantedDirector.ForceClearWanted("V2E2EPostHeistAbort");

            // =========================================================================
            // EXP-05: V1 -> V2 Lossless Save Migration, Tamper Rejection & F9 All-Green Audit
            // =========================================================================
            var v1SeedSession = new GameDomainSession(coord.ConfigCatalog, _tempSaveDir, equipDefaultWeapons: true);
            v1SeedSession.Vehicles.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "v2_e2e_v1_buy");
            v1SeedSession.Contracts.AcceptContract("EncryptedConvoy", AccountType.Cash, "v2_e2e_v1_acc", "veh_sedan_01");
            v1SeedSession.Contracts.BeginExecution("EncryptedConvoy", ContractApproach.Stealth, "Silent");
            v1SeedSession.Contracts.AdvanceToEscape("EncryptedConvoy", "Escape");
            v1SeedSession.Contracts.AdvanceToSettlement("EncryptedConvoy", "Settle");
            v1SeedSession.Contracts.SettleSuccess("EncryptedConvoy", "v2_e2e_v1_done");
            v1SeedSession.Ledger.LaunderDirtyMoney(5000, 0, "safehouse_terminal", "v2_e2e_v1_laun");

            long expectedV1Cash = v1SeedSession.Ledger.Cash;
            long expectedV1Bank = v1SeedSession.Ledger.Bank;
            long expectedV1Dirty = v1SeedSession.Ledger.Dirty;
            int expectedV1Events = v1SeedSession.EventLog.Count;

            string legacyV1Json = SaveSlotEnvelope.CreateLegacyV1Schema2Json(
                3,
                v1SeedSession.CaptureSnapshot(3, "V1历史测试档"),
                "2026-02-01T08:30:00.0000000Z");
            string slot3Path = coord.Session.SaveStore.GetPrimaryPath(3);
            File.WriteAllText(slot3Path, legacyV1Json, new UTF8Encoding(false));

            var migrateRes = coord.LoadFromSlot(3);
            yield return null;
            v1MigrationOk = migrateRes.LoadedSuccessfully
                && migrateRes.MigratedFromVersion == 1
                && coord.Session.Ledger.Cash == expectedV1Cash
                && coord.Session.Ledger.Bank == expectedV1Bank
                && coord.Session.Ledger.Dirty == expectedV1Dirty
                && coord.Session.EventLog.Count == expectedV1Events
                && coord.Session.Vehicles.IsOwned("veh_sedan_01")
                && coord.Session.GetCityAlertState().Level == CityAlertLevel.Low
                && coord.Session.GetWeatherLightingState().Mode == WeatherMode.ClearDusk;
            if (!v1MigrationOk)
            {
                exp05Ok = false;
                failures.Add($"V1->V2 migration failed: loaded={migrateRes.LoadedSuccessfully}, migratedFrom={migrateRes.MigratedFromVersion}, cash={coord.Session.Ledger.Cash}/{expectedV1Cash}, bank={coord.Session.Ledger.Bank}/{expectedV1Bank}, dirty={coord.Session.Ledger.Dirty}/{expectedV1Dirty}");
            }

            // Tamper slot 3 primary save (no backup) -> must reject cleanly without corrupting live session
            File.WriteAllText(slot3Path, legacyV1Json.Replace($"\"bank\":{expectedV1Bank}", "\"bank\":999999999"), new UTF8Encoding(false));
            var tamperRes = coord.LoadFromSlot(3);
            yield return null;
            tamperRejectedOk = !tamperRes.LoadedSuccessfully
                && tamperRes.Status == SaveLoadStatus.CorruptedNoBackup
                && coord.Session.Ledger.Bank == expectedV1Bank;
            if (!tamperRejectedOk)
            {
                exp05Ok = false;
                failures.Add($"Tampered save was not rejected cleanly: status={tamperRes.Status}, bank={coord.Session.Ledger.Bank}/{expectedV1Bank}");
            }

            // Write healthy V2 save to slot 1 and verify F9 all-green audit via real F9 key
            coord.DeleteSlot(3);
            coord.SaveToSlot(1, "V2健康验收终档");

            yield return TapKey(_keyboard, Key.F9);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open F9 Audit (F9)", UiScreenState.GameplayHud, true, false, 1f)) exp04Ok = false;

            f9AllGreen = coord.F9Panel.IsVisible
                && coord.F9Panel.IsAllChecksGreen
                && coord.F9Panel.IsLedgerConservedGreen
                && coord.F9Panel.IsReplayConsistentGreen
                && coord.F9Panel.DisplayedLedgerText.Contains("差额 ¥0")
                && coord.F9Panel.DisplayedReplayText.Contains("重演完全一致")
                && coord.F9Panel.DisplayedDomainText.Contains("街区警戒与天气");
            if (!f9AllGreen)
            {
                exp05Ok = false;
                failures.Add($"F9 audit failed all-green V2 check: all={coord.F9Panel.IsAllChecksGreen}, ledger={coord.F9Panel.IsLedgerConservedGreen}, replay={coord.F9Panel.IsReplayConsistentGreen}");
            }

            yield return TapKey(_keyboard, Key.F9);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Collapse F9 Audit (F9)", UiScreenState.GameplayHud, false, true, 1f)) exp04Ok = false;

            WriteV2RuntimeProof(
                projectRoot, visualQaDir, buildOk, bootOk, failures,
                pawnVisible, characterUprightVerified, cameraTurnVerified, hudCrisp, primaryShotRelPath, savedScreenshots,
                exp01Ok, exp02Ok, exp03Ok, exp04Ok, exp05Ok,
                roadblockCountHighAlert, patrolDensityHighAlert, duskMeanLum, nightMeanLum, weatherPixelDiff,
                duskRoadSmoothness, nightRoadSmoothness, nightRainRate, nightRainVol,
                camYawDeltaDeg, walkedMeters, garageHeistCompleted, garageHeistFailureHandled, garageHeistAbortHandled,
                upgradesAndInsuranceOk, alertTaxAndRestrictionOk, v1MigrationOk, tamperRejectedOk, f9AllGreen);

            Assert.IsEmpty(failures, "V2EndToEndLoopPlayModeTests failures:\n" + string.Join("\n", failures));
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

        private static bool VerifyFocus(
            List<string> failures,
            UiStateMachineController ui,
            RuntimeFocusState focus,
            string stage,
            UiScreenState expectedState,
            bool expectedAudit,
            bool expectedLocked,
            float expectedTimeScale)
        {
            int before = failures.Count;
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
            if (ui.IsGameplayInputEnabled != expectedLocked || (focus != null && focus.IsGameplayInputEnabled != expectedLocked))
            {
                failures.Add($"[{stage}] IsGameplayInputEnabled mismatch: expected={expectedLocked}, ui={ui.IsGameplayInputEnabled}, focus={focus?.IsGameplayInputEnabled}");
            }
            if (Cursor.visible != expectedVisible)
            {
                failures.Add($"[{stage}] Cursor.visible mismatch: expected={expectedVisible}, actual={Cursor.visible}");
            }
            if (!Mathf.Approximately(Time.timeScale, expectedTimeScale))
            {
                failures.Add($"[{stage}] Time.timeScale mismatch: expected={expectedTimeScale}, actual={Time.timeScale}");
            }
            return failures.Count == before;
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

        private static IEnumerator WaitFixedFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator ClickButton(
            Mouse mouse,
            Button button,
            string expectedLabel,
            List<string> failures,
            string stage,
            Action<bool> onResult = null)
        {
            if (button == null)
            {
                failures.Add($"[{stage}] Target button missing ({expectedLabel}).");
                onResult?.Invoke(false);
                yield break;
            }

            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)button.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            int clicks = 0;
            UnityEngine.Events.UnityAction onClick = () => clicks++;
            button.onClick.AddListener(onClick);
            try
            {
                var state = new MouseState { position = point };
                InputSystem.QueueStateEvent(mouse, state);
                yield return null;
                InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left));
                yield return null;
                bool pressed = mouse.leftButton.isPressed;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;

                var labelText = button.GetComponentInChildren<Text>(true);
                bool labelOk = labelText != null && !string.IsNullOrEmpty(labelText.text) && labelText.text.Contains(expectedLabel);
                bool ok = labelOk && pressed && !mouse.leftButton.isPressed && clicks == 1;
                if (!ok)
                {
                    failures.Add($"[{stage}] Real pointer click failed for '{expectedLabel}': label='{labelText?.text}', point={point}, pressed={pressed}, released={!mouse.leftButton.isPressed}, clicks={clicks}");
                }
                onResult?.Invoke(ok);
            }
            finally
            {
                if (button != null)
                {
                    button.onClick.RemoveListener(onClick);
                }
            }
        }

        private IEnumerator VerifyUiFocusConflictAndRecovery(
            GameRuntimeCoordinator coord,
            UiStateMachineController ui,
            NeonDistrictBootstrap bootstrap,
            List<string> failures,
            bool driving,
            string stagePrefix,
            Action<bool> onResult = null)
        {
            int beforeCount = failures.Count;
            var player = bootstrap?.PlayerRig;
            var car = coord?.VehicleMount?.CurrentVehicle;
            var cam = player != null && player.FollowCamera != null ? player.FollowCamera : Camera.main;
            if (player == null || cam == null || (driving && (!coord.VehicleMount.IsMounted || car == null)))
            {
                failures.Add($"[{stagePrefix}] Missing actor or camera for focus check (driving={driving}, mounted={coord?.VehicleMount?.IsMounted}, car={car}).");
                onResult?.Invoke(false);
                yield break;
            }

            Transform actor = driving ? car.transform : player.transform;
            Transform camTransform = cam.transform;

            yield return TapKey(_keyboard, Key.M);
            VerifyFocus(failures, ui, bootstrap.FocusState, $"{stagePrefix} Open TacticalMap (M)", UiScreenState.TacticalMapAndContracts, false, false, 0f);

            Vector3 blockedStartPos = actor.position;
            Quaternion blockedStartRot = camTransform.rotation;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.W, Key.E, Key.C));
            InputSystem.QueueDeltaStateEvent(_mouse.delta, new Vector2(180f, 0f));
            yield return null;
            if (!_keyboard.wKey.isPressed || !_keyboard.eKey.isPressed || !_keyboard.cKey.isPressed)
            {
                failures.Add($"[{stagePrefix}] Conflicting W/E/C input did not arrive while UI focused (driving={driving}).");
            }
            float blockedDelta = _mouse.delta.ReadValue().x;
            yield return new WaitForSecondsRealtime(0.15f);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            if (blockedDelta < 100f ||
                Vector3.Distance(blockedStartPos, actor.position) > 0.01f ||
                Quaternion.Angle(blockedStartRot, camTransform.rotation) > 0.5f ||
                coord.VehicleMount.IsMounted != driving ||
                (!driving && player.IsCrouching))
            {
                failures.Add($"[{stagePrefix}] Conflicting input leaked while UI open (driving={driving}, delta={blockedDelta:F1}, moved={Vector3.Distance(blockedStartPos, actor.position):F3}m, angle={Quaternion.Angle(blockedStartRot, camTransform.rotation):F2}deg, mounted={coord.VehicleMount.IsMounted}, crouch={player.IsCrouching}).");
            }

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, ui, bootstrap.FocusState, $"{stagePrefix} Close TacticalMap (ESC)", UiScreenState.GameplayHud, false, true, 1f);
            // Align back to Dynamic Update after TapKey's WaitForFixedUpdate so QueueDeltaStateEvent is sampled on the next Update.
            yield return null;

            Vector3 recoverStartPos = actor.position;
            Quaternion recoverStartRot = camTransform.rotation;
            Vector3 recoverStartCamPos = camTransform.position;
            InputSystem.QueueStateEvent(_keyboard, driving ? new KeyboardState(Key.W, Key.LeftShift) : new KeyboardState(Key.W));
            InputSystem.QueueDeltaStateEvent(_mouse.delta, new Vector2(160f, 0f));
            yield return null;
            if (!_keyboard.wKey.isPressed || (driving && !_keyboard.leftShiftKey.isPressed))
            {
                failures.Add($"[{stagePrefix}] Recovery input did not arrive after closing UI (driving={driving}, W={_keyboard.wKey.isPressed}, Shift={_keyboard.leftShiftKey.isPressed}).");
            }
            float recoverDelta = _mouse.delta.ReadValue().x;
            if (driving)
            {
                for (int i = 0; i < 30; i++)
                {
                    yield return new WaitForFixedUpdate();
                }
            }
            else
            {
                yield return new WaitForSecondsRealtime(0.45f);
            }
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();

            float movedMeters = Vector3.ProjectOnPlane(actor.position - recoverStartPos, Vector3.up).magnitude;
            float camTurnDeg = Quaternion.Angle(recoverStartRot, camTransform.rotation);
            float camFollowMeters = Vector3.Distance(recoverStartCamPos, camTransform.position);
            float minMove = driving ? 1.5f : 0.1f;
            if (recoverDelta < 100f ||
                movedMeters < minMove ||
                camFollowMeters < 0.05f ||
                (!driving && (camTurnDeg < 3f || player.IsCrouching)) ||
                coord.VehicleMount.IsMounted != driving ||
                player.enabled == driving ||
                (driving && (!car.IsPlayerControlled || coord.VehicleMount.CurrentVehicle != car)))
            {
                failures.Add($"[{stagePrefix}] Control/camera recovery failed (driving={driving}, delta={recoverDelta:F1}, moved={movedMeters:F2}m, camTurn={camTurnDeg:F2}deg, camFollow={camFollowMeters:F2}m, mounted={coord.VehicleMount.IsMounted}, rigEnabled={player.enabled}, controlled={car?.IsPlayerControlled}).");
            }

            onResult?.Invoke(failures.Count == beforeCount);
        }

        private static IEnumerator TapKey(Keyboard kb, Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
        }

        private static IEnumerator HoldKeysFixedFrames(Keyboard kb, Key[] keys, int fixedFrames)
        {
            yield return HoldKeysFixedFramesUntil(kb, keys, fixedFrames, stopCondition: null);
        }

        private static IEnumerator HoldKeysFixedFramesUntil(Keyboard kb, Key[] keys, int maxFixedFrames, Func<bool> stopCondition)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(keys));
            yield return null;
            for (int i = 0; i < maxFixedFrames; i++)
            {
                if (stopCondition != null && stopCondition()) break;
                yield return new WaitForFixedUpdate();
            }
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
        }

        private static FrameCaptureMetrics CaptureViewMetrics(
            Camera cam,
            string label,
            Vector3 position,
            Quaternion rotation,
            List<string> failures,
            string outputPngPath,
            int width,
            int height)
        {
            var metrics = new FrameCaptureMetrics { Ok = true };
            Vector3 prevPos = cam.transform.position;
            Quaternion prevRot = cam.transform.rotation;
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);

            try
            {
                cam.transform.SetPositionAndRotation(position, rotation);
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();

                Color32[] pixels = tex.GetPixels32();
                metrics.Pixels = pixels;
                double sumLum = 0, sumSq = 0, sumR = 0, sumG = 0, sumB = 0;
                int count = 0;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    double r = pixels[i].r / 255.0;
                    double g = pixels[i].g / 255.0;
                    double b = pixels[i].b / 255.0;
                    double lum = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                    sumLum += lum;
                    sumSq += lum * lum;
                    sumR += r;
                    sumG += g;
                    sumB += b;
                    count++;
                }

                metrics.MeanLum = count > 0 ? sumLum / count : 0;
                metrics.MeanR = count > 0 ? sumR / count : 0;
                metrics.MeanG = count > 0 ? sumG / count : 0;
                metrics.MeanB = count > 0 ? sumB / count : 0;
                double variance = count > 0 ? Math.Max(0, (sumSq / count) - (metrics.MeanLum * metrics.MeanLum)) : 0;
                metrics.StdDev = Math.Sqrt(variance);

                if (metrics.MeanLum < 0.025)
                {
                    metrics.Ok = false;
                    failures.Add($"Screenshot [{label}] appears black/blank: meanLum={metrics.MeanLum:F4}");
                }
                else if (metrics.StdDev < 0.012)
                {
                    metrics.Ok = false;
                    failures.Add($"Screenshot [{label}] appears flat/solid void: stdDev={metrics.StdDev:F4}");
                }

                if (!string.IsNullOrEmpty(outputPngPath))
                {
                    string dir = Path.GetDirectoryName(outputPngPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    byte[] pngBytes = ImageConversion.EncodeToPNG(tex);
                    if (pngBytes == null || pngBytes.Length == 0)
                    {
                        metrics.Ok = false;
                        failures.Add($"Screenshot [{label}] PNG encode returned empty bytes.");
                    }
                    else
                    {
                        File.WriteAllBytes(outputPngPath, pngBytes);
                    }
                }
            }
            catch (Exception ex)
            {
                metrics.Ok = false;
                failures.Add($"Screenshot [{label}] threw exception: {ex.Message}");
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                cam.transform.SetPositionAndRotation(prevPos, prevRot);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(tex);
            }

            return metrics;
        }

        private static double ComputeMeanRgbDiff(Color32[] a, Color32[] b)
        {
            if (a == null || b == null || a.Length != b.Length || a.Length == 0) return 0;
            double sum = 0;
            int count = 0;
            for (int i = 0; i < a.Length; i += 4)
            {
                double dr = Math.Abs(a[i].r - b[i].r) / 255.0;
                double dg = Math.Abs(a[i].g - b[i].g) / 255.0;
                double db = Math.Abs(a[i].b - b[i].b) / 255.0;
                sum += (dr + dg + db) / 3.0;
                count++;
            }
            return count > 0 ? sum / count : 0;
        }

        private static string ResolveProjectRoot() => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        private static void WriteV2RuntimeProof(
            string projectRoot,
            string visualQaDir,
            bool buildOk,
            bool bootOk,
            List<string> failures,
            bool pawnVisible,
            bool characterUprightVerified,
            bool cameraTurnVerified,
            bool hudCrisp,
            string playerShotPath,
            List<string> savedScreenshots,
            bool exp01Ok,
            bool exp02Ok,
            bool exp03Ok,
            bool exp04Ok,
            bool exp05Ok,
            int roadblockCountHighAlert,
            float patrolDensityHighAlert,
            double duskMeanLum,
            double nightMeanLum,
            double weatherPixelDiff,
            float duskRoadSmoothness,
            float nightRoadSmoothness,
            float nightRainRate,
            float nightRainVol,
            float camYawDeltaDeg,
            float walkedMeters,
            bool garageHeistCompleted,
            bool garageHeistFailureHandled,
            bool garageHeistAbortHandled,
            bool upgradesAndInsuranceOk,
            bool alertTaxAndRestrictionOk,
            bool v1MigrationOk,
            bool tamperRejectedOk,
            bool f9AllGreen)
        {
            var flows = new List<RuntimeProofFlowEntry>
            {
                RuntimeProofMerger.CreateFlow(
                    "EXP-01",
                    exp01Ok,
                    $"{{\"weather\":\"ClearDusk\",\"roadblocks\":0,\"duskLum\":{RuntimeProofMerger.JsonFloat(duskMeanLum)}}}",
                    $"{{\"weather\":\"NeonRainyNight\",\"roadblocks\":{roadblockCountHighAlert},\"patrolDensity\":{RuntimeProofMerger.JsonFloat(patrolDensityHighAlert)},\"nightLum\":{RuntimeProofMerger.JsonFloat(nightMeanLum)},\"meanRgbDiff\":{RuntimeProofMerger.JsonFloat(weatherPixelDiff)}}}",
                    $"Verified upright player readability, high-alert roadblocks ({roadblockCountHighAlert}), and ClearDusk vs NeonRainyNight sync PNG contrast (diff={weatherPixelDiff:F4})."),
                RuntimeProofMerger.CreateFlow(
                    "EXP-02",
                    exp02Ok,
                    "{\"f9Collapsed\":true,\"alertLevel\":\"Low\"}",
                    $"{{\"hudCrisp\":{RuntimeProofMerger.JsonBool(hudCrisp)},\"alertTaxAndRestrictionOk\":{RuntimeProofMerger.JsonBool(alertTaxAndRestrictionOk)},\"upgradesAndInsuranceOk\":{RuntimeProofMerger.JsonBool(upgradesAndInsuranceOk)}}}",
                    "Verified Chinese UGUI HUD, dynamic alert tax surcharge, high-alert store restriction, garage armor/nitro/insurance upgrades & insured claims, and F9 default collapsed."),
                RuntimeProofMerger.CreateFlow(
                    "EXP-03",
                    exp03Ok,
                    $"{{\"roadSmoothness\":{RuntimeProofMerger.JsonFloat(duskRoadSmoothness)},\"rainRate\":0,\"garageHeist\":false}}",
                    $"{{\"camYawDeltaDeg\":{RuntimeProofMerger.JsonFloat(camYawDeltaDeg)},\"walkedMeters\":{RuntimeProofMerger.JsonFloat(walkedMeters)},\"roadSmoothness\":{RuntimeProofMerger.JsonFloat(nightRoadSmoothness)},\"rainRate\":{RuntimeProofMerger.JsonFloat(nightRainRate)},\"rainVol\":{RuntimeProofMerger.JsonFloat(nightRainVol)},\"garageHeistCompleted\":{RuntimeProofMerger.JsonBool(garageHeistCompleted)},\"failureHandled\":{RuntimeProofMerger.JsonBool(garageHeistFailureHandled)},\"abortHandled\":{RuntimeProofMerger.JsonBool(garageHeistAbortHandled)}}}",
                    $"Verified mouse camera turn ({camYawDeltaDeg:F1}deg), W-key walk ({walkedMeters:F2}m), rainy night wetness/particles/audio, and 4-stage Black-Market Garage Heist success/failure/abort branches."),
                RuntimeProofMerger.CreateFlow(
                    "EXP-04",
                    exp04Ok,
                    "{\"initialState\":\"MainMenu\",\"cursorLocked\":false}",
                    "{\"realInputVerified\":true,\"f6WeatherToggleVerified\":true,\"pauseWeatherSyncVerified\":true,\"safehouseRestVerified\":true}",
                    "Verified real InputSystem M/Tab/G/B/F6/F9/ESC/E/W/Shift input chain with strict DesiredCursorLockMode, IsCursorLocked, Cursor.visible & Time.timeScale sync."),
                RuntimeProofMerger.CreateFlow(
                    "EXP-05",
                    exp05Ok,
                    "{\"saveVersion\":1,\"tampered\":false}",
                    $"{{\"bootOk\":{RuntimeProofMerger.JsonBool(bootOk)},\"v1MigrationOk\":{RuntimeProofMerger.JsonBool(v1MigrationOk)},\"tamperRejectedOk\":{RuntimeProofMerger.JsonBool(tamperRejectedOk)},\"f9AllGreen\":{RuntimeProofMerger.JsonBool(f9AllGreen)}}}",
                    "Verified DisableSceneReload idempotent cold start, V1->V2 lossless save migration, SHA-256 tamper rejection, and F9 all-green V2 audit.")
            };

            RuntimeProofMerger.WriteMergedProof(
                projectRoot,
                visualQaDir,
                buildOk,
                bootOk,
                failures,
                pawnVisible,
                characterUprightVerified,
                cameraTurnVerified,
                hudCrisp,
                playerShotPath,
                savedScreenshots,
                flows);
        }
    }
}
