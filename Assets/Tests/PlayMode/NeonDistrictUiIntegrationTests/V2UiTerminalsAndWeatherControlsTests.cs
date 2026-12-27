using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Core;
using NeonDistrict.UI.Screens;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode.UI
{
    public class V2UiTerminalsAndWeatherControlsTests
    {
        private GameObject _hostGo;
        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private UiStateMachineController _uiController;
        private GameDomainSession _session;
        private string _tempSaveDir;

        private TacticalMapContractPanel _tacticalPanel;
        private GarageImpoundPanel _garagePanel;
        private ArmoryLoadoutPanel _armoryPanel;
        private BankLaunderPanel _bankPanel;
        private F9AuditInspectorPanel _f9Panel;

        private Keyboard _keyboard;
        private bool _createdKeyboard;

        [SetUp]
        public void SetUp()
        {
            _tempSaveDir = Path.Combine(Path.GetTempPath(), "NeonDistrict_V2Ui_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempSaveDir);

            string catalogPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            var catalog = ExternalConfigCatalog.LoadFromFile(catalogPath);
            _session = new GameDomainSession(catalog, _tempSaveDir, equipDefaultWeapons: true);

            _hostGo = new GameObject("V2UiTerminalsTestHost");
            _audioController = _hostGo.AddComponent<UrbanAudioController>();
            _audioController.Initialize(null);
            _focusState = _hostGo.AddComponent<RuntimeFocusState>();
            _focusState.Initialize(_audioController);

            if (DynamicWeatherLightingController.Instance != null)
            {
                DynamicWeatherLightingController.Instance.SetWeather(WeatherMode.ClearDusk, transitionDurationSeconds: 0f, immediate: true);
            }

            _uiController = _hostGo.AddComponent<UiStateMachineController>();
            _uiController.Initialize(_focusState, _audioController, UiScreenState.GameplayHud);

            Transform canvasRoot = _uiController.RootCanvas.transform;

            _tacticalPanel = new GameObject("Panel_TacticalMapContracts", typeof(RectTransform)).AddComponent<TacticalMapContractPanel>();
            _tacticalPanel.Initialize(canvasRoot, _session, _uiController);
            _uiController.RegisterPanel(_tacticalPanel);

            _garagePanel = new GameObject("Panel_GarageImpound", typeof(RectTransform)).AddComponent<GarageImpoundPanel>();
            _garagePanel.Initialize(canvasRoot, _session, _uiController);
            _uiController.RegisterPanel(_garagePanel);

            _armoryPanel = new GameObject("Panel_ArmoryLoadout", typeof(RectTransform)).AddComponent<ArmoryLoadoutPanel>();
            _armoryPanel.Initialize(canvasRoot, _session, _uiController);
            _uiController.RegisterPanel(_armoryPanel);

            _bankPanel = new GameObject("Panel_BankLaunder", typeof(RectTransform)).AddComponent<BankLaunderPanel>();
            _bankPanel.Initialize(canvasRoot, _session, _uiController);
            _uiController.RegisterPanel(_bankPanel);

            _f9Panel = new GameObject("Panel_F9AuditInspector", typeof(RectTransform)).AddComponent<F9AuditInspectorPanel>();
            _f9Panel.Initialize(canvasRoot, _session, _uiController);

            _keyboard = Keyboard.current;
            if (_keyboard == null)
            {
                _keyboard = InputSystem.AddDevice<Keyboard>();
                _createdKeyboard = true;
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (_hostGo != null)
            {
                UnityEngine.Object.DestroyImmediate(_hostGo);
                _hostGo = null;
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

            try
            {
                if (!string.IsNullOrEmpty(_tempSaveDir) && Directory.Exists(_tempSaveDir))
                {
                    Directory.Delete(_tempSaveDir, true);
                }
            }
            catch
            {
                // Ignore temp directory cleanup contention
            }
        }

        [UnityTest]
        public IEnumerator V2Ui_F6WeatherToggle_PauseWeatherButtons_FocusLockSync_AndDefaultCollapsedF9()
        {
            var failures = new List<string>();
            yield return null;

            // 1. Default F9 collapsed & GameplayHud locked cursor
            if (_uiController.IsAuditOverlayVisible || _f9Panel.IsVisible)
            {
                failures.Add("F9 audit debug panel must be collapsed by default on startup.");
            }
            VerifyFocus(failures, "Initial GameplayHud", UiScreenState.GameplayHud, false, true, 1f);

            int toggleEvents = 0;
            _uiController.OnWeatherToggleRequested += () => toggleEvents++;

            // 2. Real InputSystem F6 key toggles weather without breaking gameplay cursor lock or timeScale
            yield return TapKey(_keyboard, Key.F6);
            if (toggleEvents != 1)
            {
                failures.Add($"Expected 1 OnWeatherToggleRequested event after F6, got {toggleEvents}.");
            }
            if (_uiController.CurrentWeatherMode != WeatherMode.NeonRainyNight)
            {
                failures.Add($"Expected NeonRainyNight after F6, got {_uiController.CurrentWeatherMode}.");
            }
            if (!_uiController.GameplayHud.DisplayedWeatherSummary.Contains("霓虹雨夜"))
            {
                failures.Add($"HUD weather summary missing '霓虹雨夜': {_uiController.GameplayHud.DisplayedWeatherSummary}");
            }
            VerifyFocus(failures, "After F6 weather toggle in GameplayHud", UiScreenState.GameplayHud, false, true, 1f);

            // 3. ESC opens PauseMenu -> verify None/visible/timeScale=0 -> click ClearDusk & NeonRainyNight buttons
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Open PauseMenu (ESC)", UiScreenState.PauseMenu, false, false, 0f);

            if (!_uiController.PauseMenu.DisplayedWeatherStatus.Contains("霓虹雨夜"))
            {
                failures.Add($"PauseMenu weather status did not sync to NeonRainyNight: {_uiController.PauseMenu.DisplayedWeatherStatus}");
            }

            _uiController.PauseMenu.ClearDuskButton.onClick.Invoke();
            yield return null;
            if (_uiController.CurrentWeatherMode != WeatherMode.ClearDusk ||
                !_uiController.PauseMenu.DisplayedWeatherStatus.Contains("晴朗黄昏") ||
                !_uiController.GameplayHud.DisplayedWeatherSummary.Contains("晴朗黄昏"))
            {
                failures.Add($"PauseMenu ClearDusk button failed: mode={_uiController.CurrentWeatherMode}, pause='{_uiController.PauseMenu.DisplayedWeatherStatus}', hud='{_uiController.GameplayHud.DisplayedWeatherSummary}'");
            }

            _uiController.PauseMenu.NeonRainyNightButton.onClick.Invoke();
            yield return null;
            if (_uiController.CurrentWeatherMode != WeatherMode.NeonRainyNight ||
                !_uiController.PauseMenu.DisplayedWeatherStatus.Contains("霓虹雨夜"))
            {
                failures.Add($"PauseMenu NeonRainyNight button failed: mode={_uiController.CurrentWeatherMode}, pause='{_uiController.PauseMenu.DisplayedWeatherStatus}'");
            }

            // 4. ESC resumes GameplayHud with Locked / !visible / timeScale=1
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Resume GameplayHud (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            Assert.IsEmpty(failures, "V2Ui weather & focus sync failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator V2Ui_AlertTaxRestriction_GarageUpgradesInsurance_SafehouseRest_AndGarageHeist()
        {
            var failures = new List<string>();
            yield return null;

            // Fund player for upgrades, insurance, and contract deposits
            _session.Ledger.RecordIncome(AccountType.Bank, 35000, TransactionPurpose.General, "v2_ui_test_seed_bank", "V2测试资金");
            _session.Ledger.RecordIncome(AccountType.Dirty, 8000, TransactionPurpose.ContractReward, "v2_ui_test_seed_dirty", "V2测试黑钱");

            // 1. Verify GameplayHud V2 alert badge, tax rate & weather display
            var hud = _uiController.GameplayHud;
            var lowAlertSnap = new HudSnapshot
            {
                CityAlertLevel = CityAlertLevel.Low,
                CityAlertDisplayName = "低警戒",
                BlackMarketFeeSurcharge = 0.0,
                EffectiveBlackMarketFeeRate = 0.15,
                CurrentWeatherMode = WeatherMode.ClearDusk,
                WeatherDisplayName = "晴朗黄昏"
            };
            hud.ApplySnapshot(lowAlertSnap);
            if (!hud.DisplayedCityAlertBadge.Contains("低警戒") || !hud.DisplayedBlackMarketTaxSummary.Contains("15%"))
            {
                failures.Add($"HUD low alert display mismatch: badge='{hud.DisplayedCityAlertBadge}', tax='{hud.DisplayedBlackMarketTaxSummary}'");
            }

            // Escalate city alert to High (score >= 6 / wanted >= 3)
            _session.RecordCrimeEvent(4, 3, "v2_ui_crime_high");
            var highAlert = _session.GetCityAlertState();
            if (highAlert.Level < CityAlertLevel.High)
            {
                failures.Add($"Expected CityAlert >= High, got {highAlert.Level}");
            }

            lowAlertSnap.CityAlertLevel = highAlert.Level;
            lowAlertSnap.CityAlertDisplayName = highAlert.DisplayName;
            lowAlertSnap.BlackMarketFeeSurcharge = highAlert.BlackMarketFeeSurcharge;
            lowAlertSnap.EffectiveBlackMarketFeeRate = _session.GetEffectiveBlackMarketFeeRate("safehouse_terminal");
            lowAlertSnap.RoadblockCount = highAlert.RoadblockCount;
            hud.ApplySnapshot(lowAlertSnap);
            if (!hud.DisplayedCityAlertBadge.Contains(highAlert.DisplayName) || !hud.DisplayedBlackMarketTaxSummary.Contains("高危限购"))
            {
                failures.Add($"HUD high alert display mismatch: badge='{hud.DisplayedCityAlertBadge}', tax='{hud.DisplayedBlackMarketTaxSummary}'");
            }

            // 2. BankLaunderPanel (Tab): dynamic alert surcharge & reason explanation + ledger conservation
            yield return TapKey(_keyboard, Key.Tab);
            VerifyFocus(failures, "Open BankLaunderPanel (Tab)", UiScreenState.SafehouseTerminal, false, false, 0f);

            _bankPanel.SelectChannel("safehouse_terminal");
            _bankPanel.SetLaunderAmount(2000);
            var highQuote = _bankPanel.GetCurrentLaunderQuote();
            if (highQuote.AlertFeeSurcharge <= 0.0 || !(_bankPanel.DisplayedAlertTaxNotice.Contains("上浮") && _bankPanel.DisplayedAlertTaxNotice.Contains(highAlert.DisplayName)))
            {
                failures.Add($"BankLaunderPanel missing alert surcharge notice: surcharge={highQuote.AlertFeeSurcharge}, notice='{_bankPanel.DisplayedAlertTaxNotice}'");
            }

            long bankBeforeLaunder = _session.Ledger.Bank;
            _bankPanel.SubmitLaunderButton.onClick.Invoke();
            yield return null;
            if (_session.Ledger.Bank != bankBeforeLaunder + highQuote.EstimatedNet)
            {
                failures.Add($"BankLaunderPanel alert-surcharged net mismatch: actual={_session.Ledger.Bank - bankBeforeLaunder}, expected={highQuote.EstimatedNet}");
            }

            yield return TapKey(_keyboard, Key.Escape);

            // 3. ArmoryLoadoutPanel (B): High-alert temporary restriction label & disabled buy buttons
            yield return TapKey(_keyboard, Key.B);
            VerifyFocus(failures, "Open ArmoryLoadoutPanel (B)", UiScreenState.BlackMarketAndFactions, false, false, 0f);

            var heavyArmorBtn = _armoryPanel.GetArmorBuyButton("armor_heavy");
            string heavyArmorTitle = _armoryPanel.GetArmorTitleDisplay("armor_heavy");
            if (heavyArmorBtn == null || heavyArmorBtn.interactable || !heavyArmorTitle.Contains("高警戒临时限购"))
            {
                failures.Add($"Armory heavy armor restriction failed: interactable={heavyArmorBtn?.interactable}, title='{heavyArmorTitle}'");
            }
            var restrictedRes = _armoryPanel.PurchaseArmor("armor_heavy", "v2_ui_restricted_armor");
            if (restrictedRes.Ok || restrictedRes.ErrorCode != GameDomainSession.StoreEquipmentRestrictedError)
            {
                failures.Add($"Expected StoreEquipmentRestrictedError for armor_heavy, got ok={restrictedRes.Ok}, code={restrictedRes.ErrorCode}");
            }

            yield return TapKey(_keyboard, Key.Escape);

            // 4. GarageImpoundPanel (G): Upgrades (Armor/Nitro/Insurance), Insured Repair/Redeem breakdown, Safehouse Rest weather toggle
            yield return TapKey(_keyboard, Key.G);
            VerifyFocus(failures, "Open GarageImpoundPanel (G)", UiScreenState.GarageAndLoadout, false, false, 0f);

            _garagePanel.GetPurchaseButton("veh_sedan_01").onClick.Invoke();
            yield return null;

            _session.Vehicles.TryGetVehicle("veh_sedan_01", out var sedanBeforeUp);
            int baseMaxDur = sedanBeforeUp.MaxDurability;
            double baseNitro = sedanBeforeUp.NitroCapacity;

            _garagePanel.GetArmorUpgradeButton("veh_sedan_01").onClick.Invoke();
            _garagePanel.GetNitroUpgradeButton("veh_sedan_01").onClick.Invoke();
            _garagePanel.GetInsuranceUpgradeButton("veh_sedan_01").onClick.Invoke();
            yield return null;

            _session.Vehicles.TryGetVehicle("veh_sedan_01", out var sedanAfterUp);
            if (!sedanAfterUp.Upgrades.HasArmorReinforcement || sedanAfterUp.MaxDurability <= baseMaxDur)
            {
                failures.Add($"Armor upgrade did not apply: has={sedanAfterUp.Upgrades.HasArmorReinforcement}, dur={sedanAfterUp.MaxDurability}/{baseMaxDur}");
            }
            if (!sedanAfterUp.Upgrades.HasNitroExpansion || sedanAfterUp.NitroCapacity <= baseNitro)
            {
                failures.Add($"Nitro upgrade did not apply: has={sedanAfterUp.Upgrades.HasNitroExpansion}, nitro={sedanAfterUp.NitroCapacity}/{baseNitro}");
            }
            if (!sedanAfterUp.Upgrades.HasVehicleInsurance)
            {
                failures.Add("Vehicle insurance upgrade did not apply.");
            }

            // Insured repair settlement preview & execution
            _session.Vehicles.MarkDamaged("veh_sedan_01", "V2UiInsuredRepairTest");
            _garagePanel.Refresh();
            string repairPreview = _garagePanel.GetSettlementPreviewDisplay("veh_sedan_01");
            if (!repairPreview.Contains("原价") || !repairPreview.Contains("保险理赔减免") || !repairPreview.Contains("实付净额"))
            {
                failures.Add($"Insured repair preview missing breakdown fields: '{repairPreview}'");
            }

            long bankBeforeInsuredRepair = _session.Ledger.Bank;
            _garagePanel.GetRepairButton("veh_sedan_01").onClick.Invoke();
            yield return null;
            long netRepairPaid = bankBeforeInsuredRepair - _session.Ledger.Bank;
            if (netRepairPaid <= 0 || netRepairPaid >= sedanAfterUp.RepairCostBase)
            {
                failures.Add($"Insured repair did not reduce net cost: netPaid={netRepairPaid}, gross={sedanAfterUp.RepairCostBase}");
            }
            if (!_garagePanel.DisplayedLastSettlement.Contains("保险理赔减免"))
            {
                failures.Add($"Garage last settlement text missing insurance discount: '{_garagePanel.DisplayedLastSettlement}'");
            }

            // Insured impound redeem settlement preview & execution
            _session.Vehicles.ImpoundVehicle("veh_sedan_01", "V2UiInsuredRedeemTest");
            _garagePanel.Refresh();
            string redeemPreview = _garagePanel.GetSettlementPreviewDisplay("veh_sedan_01");
            if (!redeemPreview.Contains("原价") || !redeemPreview.Contains("保险理赔减免") || !redeemPreview.Contains("实付净额"))
            {
                failures.Add($"Insured redeem preview missing breakdown fields: '{redeemPreview}'");
            }

            long bankBeforeInsuredRedeem = _session.Ledger.Bank;
            _garagePanel.GetRedeemButton("veh_sedan_01").onClick.Invoke();
            yield return null;
            long netRedeemPaid = bankBeforeInsuredRedeem - _session.Ledger.Bank;
            if (netRedeemPaid <= 0 || netRedeemPaid >= sedanAfterUp.ImpoundFine)
            {
                failures.Add($"Insured redeem did not reduce net fine: netPaid={netRedeemPaid}, gross={sedanAfterUp.ImpoundFine}");
            }

            // Safehouse Rest button toggles weather
            WeatherMode weatherBeforeRest = _session.GetWeatherLightingState().Mode;
            _garagePanel.SafehouseRestButton.onClick.Invoke();
            yield return null;
            WeatherMode weatherAfterRest = _session.GetWeatherLightingState().Mode;
            if (weatherAfterRest == weatherBeforeRest)
            {
                failures.Add($"SafehouseRestButton did not toggle weather mode: remained {weatherAfterRest}");
            }

            yield return TapKey(_keyboard, Key.Escape);

            // 5. TacticalMapContractPanel (M): 4th contract "黑市车库劫案" (accept, 4 stages, success / abort / vehicle-destroyed settlement)
            yield return TapKey(_keyboard, Key.M);
            VerifyFocus(failures, "Open TacticalMapContractPanel (M)", UiScreenState.TacticalMapAndContracts, false, false, 0f);

            var heistAcceptBtn = _tacticalPanel.GetAcceptButton(ContractStateMachine.GarageHeistContractId);
            var heistTrackBtn = _tacticalPanel.GetTrackButton(ContractStateMachine.GarageHeistContractId);
            if (heistAcceptBtn == null || heistTrackBtn == null)
            {
                failures.Add("Missing accept or track button for 4th contract contract_garage_heist.");
            }
            else
            {
                heistTrackBtn.onClick.Invoke();
                heistAcceptBtn.onClick.Invoke();
                yield return null;

                if (!_session.Contracts.HasActiveContract || _session.Contracts.ActiveContract.ContractId != ContractStateMachine.GarageHeistContractId)
                {
                    failures.Add("Failed to accept contract_garage_heist via TacticalMapContractPanel.");
                }
                if (!_tacticalPanel.ActiveContractSummary.Contains("断电/干扰安保"))
                {
                    failures.Add($"ActiveContractSummary missing garage heist stage 1 label: '{_tacticalPanel.ActiveContractSummary}'");
                }

                // Advance all 4 stages to success and verify HUD 4-stage guidance + settlement summary
                _session.AdvanceGarageHeistStage(GarageHeistStage.BreachRollerDoor, "v2_ui_gh_s2");
                hud.ApplySnapshot(new HudSnapshot
                {
                    HasActiveContract = true,
                    ContractTitle = "黑市车库劫案",
                    ContractStageLabel = "破拆车库卷帘门",
                    ContractObjective = "破拆车库卷帘门",
                    IsGarageHeistActive = true,
                    GarageHeistStage = GarageHeistStage.BreachRollerDoor
                });
                if (!hud.DisplayedGarageHeistProgress.Contains("破拆车库卷帘门"))
                {
                    failures.Add($"HUD garage heist progress mismatch: '{hud.DisplayedGarageHeistProgress}'");
                }

                _session.AdvanceGarageHeistStage(GarageHeistStage.BreakoutRoadblock, "v2_ui_gh_s3");
                _session.AdvanceGarageHeistStage(GarageHeistStage.SafehouseDelivery, "v2_ui_gh_s4");
                _session.AdvanceGarageHeistStage(GarageHeistStage.Completed, "v2_ui_gh_done");
                _tacticalPanel.Refresh();

                if (!_tacticalPanel.DisplayedLastSettlementSummary.Contains("最近结算【成功】"))
                {
                    failures.Add($"TacticalPanel success settlement summary mismatch: '{_tacticalPanel.DisplayedLastSettlementSummary}'");
                }

                // Abort branch settlement summary
                _tacticalPanel.AcceptContract(ContractStateMachine.GarageHeistContractId, "v2_ui_gh_accept_abort");
                _tacticalPanel.AbortActiveContractButton.onClick.Invoke();
                yield return null;
                if (!_tacticalPanel.DisplayedLastSettlementSummary.Contains("最近结算【中途放弃】"))
                {
                    failures.Add($"TacticalPanel abort settlement summary mismatch: '{_tacticalPanel.DisplayedLastSettlementSummary}'");
                }

                // Repair veh_sedan_01 damaged by the preceding abort penalty before starting the vehicle-destroyed heist run
                var repairAfterAbort = _session.Vehicles.RepairVehicle("veh_sedan_01", AccountType.Bank, "v2_ui_gh_repair_after_abort");
                if (!repairAfterAbort.Ok)
                {
                    failures.Add($"Failed to repair veh_sedan_01 after abort: {repairAfterAbort.ErrorCode} {repairAfterAbort.ErrorMessage}");
                }

                // Target vehicle destroyed failure branch settlement summary
                var failAcceptRes = _tacticalPanel.AcceptContract(ContractStateMachine.GarageHeistContractId, "v2_ui_gh_accept_fail", "veh_sedan_01");
                if (!failAcceptRes.Ok)
                {
                    failures.Add($"Failed to accept garage heist for vehicle-destroyed branch: {failAcceptRes.ErrorCode} {failAcceptRes.ErrorMessage}");
                }
                var failRes = _tacticalPanel.FailActiveContractVehicleDestroyed("veh_sedan_01", "v2_ui_gh_fail_veh");
                if (!failRes.Ok)
                {
                    failures.Add($"FailActiveContractVehicleDestroyed failed: {failRes.ErrorCode} {failRes.ErrorMessage}");
                }
                yield return null;
                if (!_tacticalPanel.DisplayedLastSettlementSummary.Contains("最近结算【载具损毁/失败】"))
                {
                    failures.Add($"TacticalPanel vehicle-destroyed settlement summary mismatch: '{_tacticalPanel.DisplayedLastSettlementSummary}'");
                }
            }

            // 6. Final ledger conservation check across all V2 UI operations
            var conservation = _session.Ledger.VerifyConservation();
            if (!conservation.IsValid)
            {
                failures.Add($"Ledger conservation violated after V2 UI flows: discrepancy={conservation.Discrepancy}");
            }

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close TacticalMapContractPanel (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            Assert.IsEmpty(failures, "V2Ui terminals & garage heist failures:\n" + string.Join("\n", failures));
        }

        private void VerifyFocus(
            List<string> failures,
            string stage,
            UiScreenState expectedState,
            bool expectedAudit,
            bool expectedLocked,
            float expectedTimeScale)
        {
            CursorLockMode expectedLockMode = expectedLocked ? CursorLockMode.Locked : CursorLockMode.None;
            bool expectedVisible = !expectedLocked;

            if (_uiController.CurrentState != expectedState)
            {
                failures.Add($"[{stage}] State mismatch: expected={expectedState}, actual={_uiController.CurrentState}");
            }
            if (_uiController.IsAuditOverlayVisible != expectedAudit)
            {
                failures.Add($"[{stage}] AuditOverlay mismatch: expected={expectedAudit}, actual={_uiController.IsAuditOverlayVisible}");
            }
            if (_uiController.DesiredCursorLockMode != expectedLockMode || _focusState.DesiredCursorLockMode != expectedLockMode)
            {
                failures.Add($"[{stage}] CursorLockMode mismatch: expected={expectedLockMode}, ui={_uiController.DesiredCursorLockMode}, focus={_focusState.DesiredCursorLockMode}");
            }
            if (_uiController.IsCursorLocked != expectedLocked)
            {
                failures.Add($"[{stage}] IsCursorLocked mismatch: expected={expectedLocked}, actual={_uiController.IsCursorLocked}");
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

        private static IEnumerator TapKey(Keyboard kb, Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
        }
    }
}
