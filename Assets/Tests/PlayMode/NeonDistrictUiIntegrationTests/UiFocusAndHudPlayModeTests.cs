using System.Collections;
using System.Collections.Generic;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NeonDistrict.Tests.PlayMode.UI
{
    public class UiFocusAndHudPlayModeTests
    {
        private GameObject _hostGo;
        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private UiStateMachineController _uiController;
        private Keyboard _keyboard;
        private bool _createdKeyboard;

        [SetUp]
        public void SetUp()
        {
            _hostGo = new GameObject("UiFocusTestHost");
            _audioController = _hostGo.AddComponent<UrbanAudioController>();
            _audioController.Initialize(null);
            _focusState = _hostGo.AddComponent<RuntimeFocusState>();
            _focusState.Initialize(_audioController);

            _uiController = _hostGo.AddComponent<UiStateMachineController>();
            _uiController.Initialize(_focusState, _audioController, UiScreenState.GameplayHud);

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
                Object.DestroyImmediate(_hostGo);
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
        }

        [UnityTest]
        public IEnumerator SevenStates_F9AuditOverlay_FocusSync_AndHudTelemetry_EndToEnd()
        {
            var failures = new List<string>();
            yield return null;

            // 1. Verify Chinese font & initial GameplayHud state (F9 collapsed by default)
            if (ChineseUiStyleFactory.GetChineseFont() == null)
            {
                failures.Add("ChineseUiStyleFactory.GetChineseFont() returned null.");
            }
            VerifyFocus(failures, "Initial GameplayHud", UiScreenState.GameplayHud, expectedAudit: false, expectedLocked: true, expectedTimeScale: 1f);

            // 2. Real InputSystem chain: M -> TacticalMapAndContracts -> ESC -> GameplayHud
            yield return TapKey(_keyboard, Key.M);
            VerifyFocus(failures, "Open TacticalMap (M)", UiScreenState.TacticalMapAndContracts, false, false, 0f);
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close TacticalMap (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 3. Real InputSystem chain: Tab -> SafehouseTerminal -> ESC -> GameplayHud
            yield return TapKey(_keyboard, Key.Tab);
            VerifyFocus(failures, "Open SafehouseTerminal (Tab)", UiScreenState.SafehouseTerminal, false, false, 0f);
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close SafehouseTerminal (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 4. Real InputSystem chain: G -> GarageAndLoadout -> ESC -> GameplayHud
            yield return TapKey(_keyboard, Key.G);
            VerifyFocus(failures, "Open GarageAndLoadout (G)", UiScreenState.GarageAndLoadout, false, false, 0f);
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close GarageAndLoadout (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 5. Real InputSystem chain: B -> BlackMarketAndFactions -> ESC -> GameplayHud
            yield return TapKey(_keyboard, Key.B);
            VerifyFocus(failures, "Open BlackMarketAndFactions (B)", UiScreenState.BlackMarketAndFactions, false, false, 0f);
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Close BlackMarketAndFactions (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 6. Real InputSystem chain: ESC -> PauseMenu -> ESC -> GameplayHud
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Open PauseMenu (ESC)", UiScreenState.PauseMenu, false, false, 0f);
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "Resume from PauseMenu (ESC)", UiScreenState.GameplayHud, false, true, 1f);

            // 7. Independent F9 Audit Overlay on GameplayHud & nested on PauseMenu
            yield return TapKey(_keyboard, Key.F9);
            VerifyFocus(failures, "Toggle F9 on GameplayHud", UiScreenState.GameplayHud, true, false, 1f);
            yield return TapKey(_keyboard, Key.F9);
            VerifyFocus(failures, "Collapse F9 on GameplayHud", UiScreenState.GameplayHud, false, true, 1f);

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "PauseMenu before nested F9", UiScreenState.PauseMenu, false, false, 0f);
            yield return TapKey(_keyboard, Key.F9);
            VerifyFocus(failures, "Nested F9 over PauseMenu", UiScreenState.PauseMenu, true, false, 0f);
            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "ESC closes F9 first while keeping PauseMenu", UiScreenState.PauseMenu, false, false, 0f);

            // 8. PauseMenu -> MainMenu -> ESC guard -> NewGame -> GameplayHud
            _uiController.PauseMenu.ReturnToMainMenuButton.onClick.Invoke();
            yield return null;
            VerifyFocus(failures, "PauseMenu -> MainMenu", UiScreenState.MainMenu, false, false, 0f);

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, "ESC in MainMenu must not leak to GameplayHud", UiScreenState.MainMenu, false, false, 0f);

            _uiController.MainMenu.NewGameButton.onClick.Invoke();
            yield return null;
            VerifyFocus(failures, "MainMenu -> NewGame -> GameplayHud", UiScreenState.GameplayHud, false, true, 1f);

            // 9. GameplayHudPanel telemetry: on-foot vs driving auto-appear, accounts, wanted, contract, radar, context prompt
            var hud = _uiController.GameplayHud;
            var onFootSnap = new HudSnapshot
            {
                Health = 82f,
                MaxHealth = 100f,
                Armor = 40f,
                MaxArmor = 100f,
                WeaponName = "AK-47 战术步枪",
                MagazineAmmo = 24,
                MagazineCapacity = 30,
                ReserveAmmo = 90,
                WantedStars = 3,
                WantedDecayRemainingSeconds = 18.5f,
                WantedDecayTotalSeconds = 25f,
                PoliceLineOfSight = false,
                Cash = 2400,
                Bank = 15800,
                Dirty = 6500,
                Escrow = 1200,
                HasActiveContract = true,
                ContractTitle = "高价值加密数据箱抢运",
                ContractStageLabel = "逃逸撤离",
                ContractObjective = "摆脱警方追捕并返回安全屋交付",
                ContractRemainingSeconds = 142f,
                IsDriving = false,
                PlayerWorldPosition = new Vector3(-22f, 0f, 18f),
                WaypointWorldPosition = new Vector3(34f, 0f, -30f),
                ContextPromptKey = "E",
                ContextPromptAction = "进入安全屋终端",
                Blips = new List<RadarBlipData>
                {
                    new RadarBlipData(RadarBlipKind.Police, "警车", new Vector3(-10f, 0f, 12f)),
                    new RadarBlipData(RadarBlipKind.Safehouse, "安全屋", new Vector3(34f, 0f, -30f)),
                    new RadarBlipData(RadarBlipKind.Facility, "黑市联络点", new Vector3(-40f, 0f, -35f))
                }
            };
            hud.ApplySnapshot(onFootSnap);

            if (hud.DrivingPanelRoot.activeSelf)
            {
                failures.Add("DrivingPanelRoot should be hidden when IsDriving is false.");
            }
            if (!hud.DisplayedAccountsSummary.Contains("2,400") || !hud.DisplayedAccountsSummary.Contains("15,800") || !hud.DisplayedAccountsSummary.Contains("6,500"))
            {
                failures.Add($"HUD accounts summary mismatch: {hud.DisplayedAccountsSummary}");
            }
            if (!hud.DisplayedWantedSummary.Contains("★3") || !hud.DisplayedWantedSummary.Contains("18.5s"))
            {
                failures.Add($"HUD wanted summary mismatch: {hud.DisplayedWantedSummary}");
            }
            if (!hud.DisplayedContractSummary.Contains("加密数据箱"))
            {
                failures.Add($"HUD contract summary mismatch: {hud.DisplayedContractSummary}");
            }
            if (!hud.DisplayedAmmoSummary.Contains("24 / 90"))
            {
                failures.Add($"HUD ammo summary mismatch: {hud.DisplayedAmmoSummary}");
            }
            if (hud.ActiveRadarBlipCount != 3)
            {
                failures.Add($"Expected 3 active radar blips, got {hud.ActiveRadarBlipCount}.");
            }
            if (!hud.ContextPromptRoot.activeSelf || !hud.DisplayedContextPrompt.Contains("安全屋终端"))
            {
                failures.Add($"Context prompt mismatch: active={hud.ContextPromptRoot.activeSelf}, text={hud.DisplayedContextPrompt}");
            }

            onFootSnap.IsDriving = true;
            onFootSnap.VehicleName = "高速跑车 GT";
            onFootSnap.SpeedKmh = 118f;
            onFootSnap.NitroNormalized = 0.72f;
            onFootSnap.VehicleDurabilityNormalized = 0.64f;
            hud.ApplySnapshot(onFootSnap);

            if (!hud.DrivingPanelRoot.activeSelf || !hud.DisplayedSpeedSummary.Contains("118"))
            {
                failures.Add($"Driving telemetry failed to appear: active={hud.DrivingPanelRoot.activeSelf}, speed={hud.DisplayedSpeedSummary}");
            }

            // 10. Multi-slot Save/Load/Delete and Settings callbacks on MainMenu & PauseMenu
            var slots = SaveSlotSummary.CreateDefaultSlots(3);
            slots[0].Exists = true;
            slots[0].TimestampText = "2026-12-26 01:00";
            slots[0].SummaryText = "现金 ¥2,400 · 银行 ¥15,800";
            _uiController.SetSaveSlots(slots);

            int loadedFromMain = -1;
            int deletedFromMain = -1;
            int savedFromPause = -1;
            int loadedFromPause = -1;
            bool settingsSynced = false;

            _uiController.MainMenu.OnLoadSlotRequested += s => loadedFromMain = s;
            _uiController.MainMenu.OnDeleteSlotRequested += s => deletedFromMain = s;
            _uiController.PauseMenu.OnSaveSlotRequested += s => savedFromPause = s;
            _uiController.PauseMenu.OnLoadSlotRequested += s => loadedFromPause = s;
            _uiController.OnSettingsUpdated += cfg => settingsSynced = cfg.QualityLevelIndex == 1;

            _uiController.MainMenu.GetLoadSlotButton(1).onClick.Invoke();
            _uiController.MainMenu.GetDeleteSlotButton(1).onClick.Invoke();
            _uiController.PauseMenu.GetSaveSlotButton(2).onClick.Invoke();
            _uiController.PauseMenu.SetSaveSlots(slots);
            slots[1].Exists = true;
            _uiController.PauseMenu.SetSaveSlots(slots);
            _uiController.PauseMenu.GetLoadSlotButton(2).onClick.Invoke();
            _uiController.PauseMenu.SetQualityLevel(1);

            if (loadedFromMain != 1 || deletedFromMain != 1)
            {
                failures.Add($"MainMenu slot actions failed: load={loadedFromMain}, delete={deletedFromMain}");
            }
            if (savedFromPause != 2 || loadedFromPause != 2)
            {
                failures.Add($"PauseMenu slot actions failed: save={savedFromPause}, load={loadedFromPause}");
            }
            if (!settingsSynced)
            {
                failures.Add("Settings update did not propagate through UiStateMachineController.");
            }

            Assert.IsEmpty(failures, "UiFocusAndHudPlayModeTests failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator GameplayHud_ContextPromptDynamicLayout_AndFourQuadrantDistrictMapping()
        {
            var failures = new List<string>();
            yield return null;

            var hud = _uiController.GameplayHud;
            var badgeRt = hud.ContextPromptRoot.GetComponent<RectTransform>();
            var keyCapRt = badgeRt.Find("KeyCap") as RectTransform;
            var keyIconGo = keyCapRt != null && keyCapRt.Find("KeyIcon") != null ? keyCapRt.Find("KeyIcon").gameObject : null;
            var keyLabel = keyCapRt != null && keyCapRt.Find("KeyLabel") != null ? keyCapRt.Find("KeyLabel").GetComponent<Text>() : null;
            var actionLabel = badgeRt.Find("ActionLabel") != null ? badgeRt.Find("ActionLabel").GetComponent<Text>() : null;

            if (keyCapRt == null || keyLabel == null || actionLabel == null)
            {
                Assert.Fail("ContextPromptBadge is missing required KeyCap, KeyLabel, or ActionLabel children.");
            }

            // 1. Long Chinese context prompt must dynamically expand actionLabel and badge width beyond 56px
            var snap = new HudSnapshot
            {
                ContextPromptKey = "E",
                ContextPromptAction = "打开安全屋洗钱终端",
                PlayerWorldPosition = new Vector3(36f, 0f, 36f)
            };
            hud.ApplySnapshot(snap);
            yield return null;

            if (!hud.ContextPromptRoot.activeSelf)
            {
                failures.Add("ContextPromptRoot should be active for long Chinese prompt.");
            }
            if (actionLabel.rectTransform.sizeDelta.x <= 120f)
            {
                failures.Add($"Long Chinese prompt action width did not expand sufficiently: {actionLabel.rectTransform.sizeDelta.x}");
            }
            if (actionLabel.rectTransform.sizeDelta.x < actionLabel.preferredWidth)
            {
                failures.Add($"ActionLabel width ({actionLabel.rectTransform.sizeDelta.x}) is narrower than preferredWidth ({actionLabel.preferredWidth}).");
            }
            if (badgeRt.sizeDelta.x < keyCapRt.sizeDelta.x + actionLabel.rectTransform.sizeDelta.x)
            {
                failures.Add($"ContextPromptBadge width ({badgeRt.sizeDelta.x}) is smaller than KeyCap ({keyCapRt.sizeDelta.x}) + ActionLabel ({actionLabel.rectTransform.sizeDelta.x}).");
            }

            // 2. Multi-key "E / F" prompt must hide static KeyIcon, restore opaque KeyLabel text, and widen KeyCap + ActionLabel
            snap.ContextPromptKey = "E / F";
            snap.ContextPromptAction = "合约踩点：按 E 潜入或按 F 强攻";
            hud.ApplySnapshot(snap);
            yield return null;

            if (hud.DisplayedContextKey != "E / F")
            {
                failures.Add($"Expected DisplayedContextKey 'E / F', got '{hud.DisplayedContextKey}'.");
            }
            if (keyIconGo != null && keyIconGo.activeSelf)
            {
                failures.Add("KeyIcon must be hidden when ContextPromptKey has no matching single-key icon ('E / F').");
            }
            if (keyLabel.color.a < 0.95f)
            {
                failures.Add($"KeyLabel alpha must be restored to opaque for 'E / F', got {keyLabel.color.a:F2}.");
            }
            if (keyCapRt.sizeDelta.x <= 36f)
            {
                failures.Add($"KeyCap width must expand for 'E / F', got {keyCapRt.sizeDelta.x}.");
            }
            if (actionLabel.rectTransform.sizeDelta.x <= 160f)
            {
                failures.Add($"ActionLabel width must expand for multi-choice Chinese prompt, got {actionLabel.rectTransform.sizeDelta.x}.");
            }
            if (badgeRt.sizeDelta.x < keyCapRt.sizeDelta.x + actionLabel.rectTransform.sizeDelta.x)
            {
                failures.Add($"ContextPromptBadge width ({badgeRt.sizeDelta.x}) is smaller than KeyCap + ActionLabel for 'E / F' prompt.");
            }

            // 3. Switching back to single-key vehicle prompt resizes cleanly
            snap.ContextPromptKey = "E";
            snap.ContextPromptAction = "驾驶 日常轿车";
            hud.ApplySnapshot(snap);
            yield return null;

            if (hud.DisplayedContextPrompt != "驾驶 日常轿车" || actionLabel.rectTransform.sizeDelta.x <= 90f)
            {
                failures.Add($"Vehicle prompt layout mismatch: text='{hud.DisplayedContextPrompt}', width={actionLabel.rectTransform.sizeDelta.x}");
            }

            // 4. Four-quadrant minimap district mapping must match NeonDistrictWorldBuilder & TacticalMapContractPanel
            var quadrantCases = new (string label, Vector3 pos, string expectedDistrict)[]
            {
                ("NE Commercial", new Vector3(36f, 0f, 36f), "商业中心广场"),
                ("NW Residential", new Vector3(-38f, 0f, 38f), "公寓住宅巷道区"),
                ("SW Industrial", new Vector3(-42f, 0f, -42f), "工业码头仓库区"),
                ("SE Safehouse", new Vector3(34f, 0f, -30f), "安全屋与地下车库"),
                ("Origin Boundary", new Vector3(0f, 0f, 0f), "商业中心广场")
            };

            for (int i = 0; i < quadrantCases.Length; i++)
            {
                var c = quadrantCases[i];
                snap.PlayerWorldPosition = c.pos;
                hud.ApplySnapshot(snap);
                if (hud.DisplayedDistrictName != c.expectedDistrict)
                {
                    failures.Add($"[{c.label}] District mismatch at {c.pos}: expected='{c.expectedDistrict}', actual='{hud.DisplayedDistrictName}'.");
                }
            }

            Assert.IsEmpty(failures, "GameplayHud dynamic prompt & district mapping failures:\n" + string.Join("\n", failures));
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
            if (_focusState.IsCursorLocked != expectedLocked || _focusState.DesiredCursorLockMode != expectedLockMode)
            {
                failures.Add($"[{stage}] RuntimeFocusState lock mismatch: expected={expectedLockMode}, actual={_focusState.DesiredCursorLockMode}");
            }
            if (_uiController.IsCursorLocked != expectedLocked || _uiController.DesiredCursorLockMode != expectedLockMode)
            {
                failures.Add($"[{stage}] UiStateMachineController lock mismatch: expected={expectedLockMode}, actual={_uiController.DesiredCursorLockMode}");
            }
            if (Cursor.visible != expectedVisible)
            {
                failures.Add($"[{stage}] Cursor.visible mismatch: expected={expectedVisible}, actual={Cursor.visible}");
            }
            if (!Mathf.Approximately(Time.timeScale, expectedTimeScale))
            {
                failures.Add($"[{stage}] Time.timeScale mismatch: expected={expectedTimeScale}, actual={Time.timeScale}");
            }
            if (_focusState.IsGameplayInputEnabled != expectedLocked)
            {
                failures.Add($"[{stage}] RuntimeFocusState.IsGameplayInputEnabled mismatch: expected={expectedLocked}, actual={_focusState.IsGameplayInputEnabled}");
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
