using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Core;
using NeonDistrict.UI.Screens;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode.UI
{
    public class TerminalsAndF9AuditPlayModeTests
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
            _tempSaveDir = Path.Combine(Path.GetTempPath(), "NeonDistrict_UiTerminals_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempSaveDir);

            string catalogPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            var catalog = ExternalConfigCatalog.LoadFromFile(catalogPath);
            _session = new GameDomainSession(catalog, _tempSaveDir, equipDefaultWeapons: true);

            _hostGo = new GameObject("TerminalsAndF9TestHost");
            _audioController = _hostGo.AddComponent<UrbanAudioController>();
            _audioController.Initialize(null);
            _focusState = _hostGo.AddComponent<RuntimeFocusState>();
            _focusState.Initialize(_audioController);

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
                // Ignore temp cleanup contention
            }
        }

        [UnityTest]
        public IEnumerator FourTerminals_AndF9AuditInspector_FullDomainIntegration_EndToEnd()
        {
            var failures = new List<string>();
            yield return null;

            // 0. Verify F9 is collapsed by default and initial focus is GameplayHud
            if (_f9Panel.IsVisible || _uiController.IsAuditOverlayVisible)
            {
                failures.Add("F9AuditInspectorPanel must be collapsed by default.");
            }
            VerifyFocus(failures, "Initial GameplayHud", UiScreenState.GameplayHud, false, true, 1f);

            // 1. TacticalMapContractPanel (M): 4 districts, 3 contracts, accept with burst idempotency, track, abort & settle
            yield return TapKey(_keyboard, Key.M);
            VerifyFocus(failures, "Open TacticalMapContractPanel (M)", UiScreenState.TacticalMapAndContracts, false, false, 0f);

            if (!_tacticalPanel.IsVisible || _tacticalPanel.DistrictCount != 4 || _tacticalPanel.ContractRowCount < 3)
            {
                failures.Add($"TacticalMapContractPanel layout mismatch: visible={_tacticalPanel.IsVisible}, districts={_tacticalPanel.DistrictCount}, contracts={_tacticalPanel.ContractRowCount}");
            }

            long bankBeforeAccept = _session.Ledger.Bank;
            int repBeforeContract = _session.Factions.GetReputation("underground_crew");
            var acceptBtn = _tacticalPanel.GetAcceptButton("contract_convoy_heist");
            if (acceptBtn == null)
            {
                failures.Add("Missing accept button for contract_convoy_heist.");
            }
            else
            {
                // Simulate rapid double-click (burst idempotency)
                acceptBtn.onClick.Invoke();
                acceptBtn.onClick.Invoke();
                yield return null;

                if (!_session.Contracts.HasActiveContract || _session.Contracts.ActiveContract.ContractId != "contract_convoy_heist")
                {
                    failures.Add("Contract contract_convoy_heist was not accepted via TacticalMapContractPanel.");
                }
                if (_session.Ledger.Escrow != 1500 || _session.Ledger.Bank != bankBeforeAccept - 1500)
                {
                    failures.Add($"Escrow lock mismatch after burst click: escrow={_session.Ledger.Escrow}, bank={_session.Ledger.Bank}, before={bankBeforeAccept}");
                }

                // Track another contract
                _tacticalPanel.GetTrackButton("contract_dock_infiltration")?.onClick.Invoke();
                if (_tacticalPanel.TrackedContractId != "contract_dock_infiltration")
                {
                    failures.Add($"TrackContract failed: tracked={_tacticalPanel.TrackedContractId}");
                }

                // Abort & settle cleanly via button
                _tacticalPanel.AbortActiveContractButton.onClick.Invoke();
                yield return null;

                if (_session.Contracts.HasActiveContract || _session.Ledger.Escrow != 0)
                {
                    failures.Add($"Contract abort did not settle cleanly: active={_session.Contracts.HasActiveContract}, escrow={_session.Ledger.Escrow}");
                }
                int repAfterAbort = _session.Factions.GetReputation("underground_crew");
                if (repAfterAbort >= repBeforeContract)
                {
                    failures.Add($"Faction rep did not decrease on contract abort: before={repBeforeContract}, after={repAfterAbort}");
                }
            }

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close TacticalMapContractPanel (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 2. GarageImpoundPanel (G): Purchase with burst idempotency, Deploy, Damaged -> Repair, Impounded -> Redeem
            yield return TapKey(_keyboard, Key.G);
            VerifyFocus(failures, "Open GarageImpoundPanel (G)", UiScreenState.GarageAndLoadout, false, false, 0f);

            long bankBeforeCar = _session.Ledger.Bank;
            var buySedanBtn = _garagePanel.GetPurchaseButton("veh_sedan_01");
            if (buySedanBtn == null)
            {
                failures.Add("Missing Purchase button for veh_sedan_01.");
            }
            else
            {
                // Rapid double-click purchase -> idempotency must prevent double charge
                buySedanBtn.onClick.Invoke();
                buySedanBtn.onClick.Invoke();
                yield return null;

                if (!_session.Vehicles.TryGetVehicle("veh_sedan_01", out var sedan) || sedan.State != VehicleState.GarageParked)
                {
                    failures.Add($"veh_sedan_01 purchase failed or wrong state: owned={_session.Vehicles.IsOwned("veh_sedan_01")}");
                }
                else
                {
                    long paid = bankBeforeCar - _session.Ledger.Bank;
                    if (paid != sedan.PurchasePrice)
                    {
                        failures.Add($"Vehicle purchase double-charged or mismatch: paid={paid}, expected={sedan.PurchasePrice}");
                    }

                    // Deploy to street
                    _garagePanel.GetDeployButton("veh_sedan_01").onClick.Invoke();
                    yield return null;
                    _session.Vehicles.TryGetVehicle("veh_sedan_01", out sedan);
                    if (sedan.State != VehicleState.StreetInUse)
                    {
                        failures.Add($"Expected StreetInUse after Deploy, got {sedan.State}");
                    }

                    // Mark damaged -> verify deploy disabled -> Repair via UI
                    _session.Vehicles.MarkDamaged("veh_sedan_01", "PlayModeDamageTest");
                    _garagePanel.Refresh();
                    if (_garagePanel.GetDeployButton("veh_sedan_01").interactable)
                    {
                        failures.Add("Deploy button must be disabled while vehicle is DamagedNeedsRepair.");
                    }

                    long bankBeforeRepair = _session.Ledger.Bank;
                    _garagePanel.GetRepairButton("veh_sedan_01").onClick.Invoke();
                    _garagePanel.GetRepairButton("veh_sedan_01").onClick.Invoke();
                    yield return null;

                    _session.Vehicles.TryGetVehicle("veh_sedan_01", out sedan);
                    if (sedan.State != VehicleState.GarageParked || sedan.Durability != sedan.MaxDurability)
                    {
                        failures.Add($"Repair failed: state={sedan.State}, dur={sedan.Durability}/{sedan.MaxDurability}");
                    }
                    if (bankBeforeRepair - _session.Ledger.Bank != sedan.RepairCostBase)
                    {
                        failures.Add($"Repair cost mismatch: paid={bankBeforeRepair - _session.Ledger.Bank}, expected={sedan.RepairCostBase}");
                    }

                    // Impound -> verify deploy & repair disabled -> Redeem via UI
                    _session.Vehicles.ImpoundVehicle("veh_sedan_01", "PlayModeImpoundTest");
                    _garagePanel.Refresh();
                    if (_garagePanel.GetDeployButton("veh_sedan_01").interactable || _garagePanel.GetRepairButton("veh_sedan_01").interactable)
                    {
                        failures.Add("Deploy and Repair buttons must be disabled while vehicle is PoliceImpounded.");
                    }

                    long bankBeforeRedeem = _session.Ledger.Bank;
                    _garagePanel.GetRedeemButton("veh_sedan_01").onClick.Invoke();
                    _garagePanel.GetRedeemButton("veh_sedan_01").onClick.Invoke();
                    yield return null;

                    _session.Vehicles.TryGetVehicle("veh_sedan_01", out sedan);
                    if (sedan.State != VehicleState.GarageParked)
                    {
                        failures.Add($"Redeem failed: state={sedan.State}");
                    }
                    if (bankBeforeRedeem - _session.Ledger.Bank != sedan.ImpoundFine)
                    {
                        failures.Add($"Redeem fine mismatch: paid={bankBeforeRedeem - _session.Ledger.Bank}, expected={sedan.ImpoundFine}");
                    }
                }
            }

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close GarageImpoundPanel (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 3. ArmoryLoadoutPanel (B): Faction dynamic pricing, armor & ammo purchase, weapon equip switch
            yield return TapKey(_keyboard, Key.B);
            VerifyFocus(failures, "Open ArmoryLoadoutPanel (B)", UiScreenState.BlackMarketAndFactions, false, false, 0f);

            _armoryPanel.SelectFaction("street_guild");
            long priceBeforeRepBoost = _armoryPanel.GetAdjustedArmorPrice("armor_light");
            _session.Factions.ApplyReputationDelta("street_guild", 50, "TestDiscountBoost");
            _armoryPanel.Refresh();
            long priceAfterRepBoost = _armoryPanel.GetAdjustedArmorPrice("armor_light");
            if (priceAfterRepBoost >= priceBeforeRepBoost)
            {
                failures.Add($"Armory dynamic faction discount failed: before={priceBeforeRepBoost}, after={priceAfterRepBoost}");
            }

            // Damage armor, buy armor via UI button
            _session.Combat.SetArmor(20);
            _armoryPanel.Refresh();
            long cashBeforeArmor = _session.Ledger.Cash;
            _armoryPanel.GetArmorBuyButton("armor_light").onClick.Invoke();
            yield return null;
            if (_session.Combat.Armor != 70 || cashBeforeArmor - _session.Ledger.Cash != priceAfterRepBoost)
            {
                failures.Add($"Armor purchase mismatch: armor={_session.Combat.Armor}, paid={cashBeforeArmor - _session.Ledger.Cash}, expected={priceAfterRepBoost}");
            }

            // Switch weapon to wpn_m9a1 and buy 1 magazine
            _armoryPanel.GetWeaponEquipButton("wpn_m9a1")?.onClick.Invoke();
            yield return null;
            if (_session.Combat.ActiveWeapon == null || _session.Combat.ActiveWeapon.WeaponId != "wpn_m9a1")
            {
                failures.Add($"Weapon equip switch failed: active={_session.Combat.ActiveWeapon?.WeaponId}");
            }

            int reserveBeforeAmmo = _session.Combat.ActiveWeapon.ReserveAmmo;
            _armoryPanel.GetWeaponAmmoButton("wpn_m9a1")?.onClick.Invoke();
            yield return null;
            if (_session.Combat.ActiveWeapon.ReserveAmmo <= reserveBeforeAmmo)
            {
                failures.Add($"Ammo purchase did not increase reserve: before={reserveBeforeAmmo}, after={_session.Combat.ActiveWeapon.ReserveAmmo}");
            }

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close ArmoryLoadoutPanel (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 4. BankLaunderPanel (Tab): ATM Cash<->Bank transfer, wanted-scaled launder fee quote, launder execution, paginated ledger
            _session.Ledger.RecordIncome(AccountType.Dirty, 6000, TransactionPurpose.ContractReward, "test_seed_dirty_6000", "测试赃款入账");
            yield return TapKey(_keyboard, Key.Tab);
            VerifyFocus(failures, "Open BankLaunderPanel (Tab)", UiScreenState.SafehouseTerminal, false, false, 0f);

            long cashBeforeAtm = _session.Ledger.Cash;
            long bankBeforeAtm = _session.Ledger.Bank;
            _bankPanel.SetTransferAmount(500);
            _bankPanel.DepositToBankButton.onClick.Invoke();
            yield return null;
            if (_session.Ledger.Cash != cashBeforeAtm - 500 || _session.Ledger.Bank != bankBeforeAtm + 500)
            {
                failures.Add($"ATM deposit failed: cash={_session.Ledger.Cash}, bank={_session.Ledger.Bank}");
            }

            _bankPanel.WithdrawToCashButton.onClick.Invoke();
            yield return null;
            if (_session.Ledger.Cash != cashBeforeAtm || _session.Ledger.Bank != bankBeforeAtm)
            {
                failures.Add($"ATM withdraw failed: cash={_session.Ledger.Cash}, bank={_session.Ledger.Bank}");
            }

            // Compare launder fee quote at 0 stars vs 3 stars
            _bankPanel.SelectChannel("safehouse_terminal");
            _bankPanel.SetLaunderAmount(2000);
            var quote0 = _bankPanel.GetCurrentLaunderQuote();
            _session.Combat.AddWantedHeat(3, "TestHeatSurcharge");
            _bankPanel.Refresh();
            var quote3 = _bankPanel.GetCurrentLaunderQuote();

            if (quote3.EstimatedFee <= quote0.EstimatedFee || quote3.EffectiveFeeRate <= quote0.EffectiveFeeRate)
            {
                failures.Add($"Wanted heat did not raise launder fee: star0={quote0.EstimatedFee}, star3={quote3.EstimatedFee}");
            }

            long bankBeforeLaunder = _session.Ledger.Bank;
            long dirtyBeforeLaunder = _session.Ledger.Dirty;
            _bankPanel.SubmitLaunderButton.onClick.Invoke();
            yield return null;

            if (_session.Ledger.Dirty != dirtyBeforeLaunder - 2000 || _session.Ledger.Bank != bankBeforeLaunder + quote3.EstimatedNet)
            {
                failures.Add($"Launder execution mismatch: dirty={_session.Ledger.Dirty}, bank={_session.Ledger.Bank}, expectedNet={quote3.EstimatedNet}");
            }
            if (_bankPanel.GetChannelCooldownRemaining("safehouse_terminal") <= 0f)
            {
                failures.Add("Launder channel cooldown did not activate after successful launder.");
            }

            // Paginated transaction ledger check
            if (_bankPanel.TotalPages < 2)
            {
                failures.Add($"Expected at least 2 pages of atomic transactions, got {_bankPanel.TotalPages}");
            }
            else
            {
                _bankPanel.NextPageButton.onClick.Invoke();
                yield return null;
                if (_bankPanel.CurrentPage != 1 || !_bankPanel.DisplayedPageIndicator.Contains("2 /"))
                {
                    failures.Add($"Ledger pagination NextPage failed: page={_bankPanel.CurrentPage}, indicator={_bankPanel.DisplayedPageIndicator}");
                }
            }

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close BankLaunderPanel (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 5. F9AuditInspectorPanel (F9): Save twice to create backup, verify all-green audit, then tamper primary and verify rollback/health display
            var save1 = _session.SaveToSlot(1, "首轮核查档");
            var save2 = _session.SaveToSlot(1, "二轮核查档");
            if (!save1.Ok || !save2.Ok || !save2.RotatedBackup)
            {
                failures.Add($"Save slot creation/backup rotation failed: s1={save1.Ok}, s2={save2.Ok}, bak={save2.RotatedBackup}");
            }

            yield return TapKey(_keyboard, Key.F9);
            VerifyFocus(failures, "Open F9AuditInspectorPanel (F9)", UiScreenState.GameplayHud, true, false, 1f);

            if (!_f9Panel.IsVisible || !_f9Panel.IsAllChecksGreen || !_f9Panel.IsLedgerConservedGreen || !_f9Panel.IsReplayConsistentGreen)
            {
                failures.Add($"F9 audit failed to report all green: visible={_f9Panel.IsVisible}, all={_f9Panel.IsAllChecksGreen}, ledger={_f9Panel.IsLedgerConservedGreen}, replay={_f9Panel.IsReplayConsistentGreen}");
            }
            if (!_f9Panel.DisplayedLedgerText.Contains("差额 ¥0") || !_f9Panel.DisplayedReplayText.Contains("重演完全一致") || !_f9Panel.DisplayedSaveHealthText.Contains("主档SHA-256正常"))
            {
                failures.Add($"F9 display text missing expected audit badges.\nLedger: {_f9Panel.DisplayedLedgerText}\nReplay: {_f9Panel.DisplayedReplayText}\nSave: {_f9Panel.DisplayedSaveHealthText}");
            }

            // Tamper primary save file -> LoadFromSlot should safely roll back to backup and F9 should reflect SHA-256 tampering & healthy backup
            string primaryPath = _session.SaveStore.GetPrimaryPath(1);
            File.WriteAllText(primaryPath, File.ReadAllText(primaryPath).Replace("\"cash\":", "\"cash\":999999999, \"tampered\":"));
            var loadRes = _session.LoadFromSlot(1);
            _f9Panel.Refresh();

            if (loadRes.Status != SaveLoadStatus.RolledBackToBackup)
            {
                failures.Add($"Tampered save did not roll back to healthy backup: status={loadRes.Status}");
            }
            if (!_f9Panel.DisplayedSaveHealthText.Contains("主档篡改/损坏") || !_f9Panel.DisplayedSaveHealthText.Contains("备份健康可用"))
            {
                failures.Add($"F9 save health panel did not report tampered primary + healthy backup: {_f9Panel.DisplayedSaveHealthText}");
            }

            // Collapse F9 via real F9 key
            yield return TapKey(_keyboard, Key.F9);
            VerifyFocus(failures, "Collapse F9AuditInspectorPanel (F9)", UiScreenState.GameplayHud, false, true, 1f);

            Assert.IsEmpty(failures, "TerminalsAndF9AuditPlayModeTests failures:\n" + string.Join("\n", failures));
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
            if (_uiController.GetVisibleScreenCount() != 1)
            {
                failures.Add($"[{stage}] Exclusive panel violation: visibleCount={_uiController.GetVisibleScreenCount()}");
            }
            if (_uiController.DesiredCursorLockMode != expectedLockMode || _focusState.DesiredCursorLockMode != expectedLockMode)
            {
                failures.Add($"[{stage}] CursorLockMode mismatch: expected={expectedLockMode}, ui={_uiController.DesiredCursorLockMode}, focus={_focusState.DesiredCursorLockMode}");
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
