using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NeonDistrict.Tests.Experience
{
    public class UiInteractionExperiencePlayModeTests
    {
        [UnityTest]
        public IEnumerator PointerCommandsAndNestedAuditRestoreGameplayFocus()
        {
            var failures = new List<string>();
            using var input = new ExperienceInputProbe(failures);
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 120 && !scene.isLoaded; i++) yield return null;
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            GameRuntimeCoordinator.EnsureCoordinatedOnAfterSceneLoad();
            yield return null;
            var game = GameRuntimeCoordinator.Instance;
            var ui = game?.UiController;
            var focus = game?.Bootstrap?.FocusState;
            void Check(bool ok, string message)
            {
                if (!ok) failures.Add($"帧 {Time.frameCount} {message}");
            }

            void Expect(UiScreenState screen, bool audit = false)
            {
                bool playing = screen == UiScreenState.GameplayHud;
                bool locked = playing && !audit;
                var mode = locked ? CursorLockMode.Locked : CursorLockMode.None;
                Check(ui.CurrentState == screen && ui.GetVisibleScreenCount() == 1 &&
                    ui.IsAuditOverlayVisible == audit && game.F9Panel.IsVisible == audit &&
                    ui.DesiredCursorLockMode == mode && focus.DesiredCursorLockMode == mode &&
                    ui.IsGameplayInputEnabled == locked && focus.IsGameplayInputEnabled == locked &&
                    Cursor.visible != locked && Time.timeScale == (playing ? 1f : 0f),
                    $"预期 {screen} 核查={audit}，实际 {ui.CurrentState} 核查={ui.IsAuditOverlayVisible}/{game.F9Panel.IsVisible} " +
                    $"光标={ui.DesiredCursorLockMode}/{focus.DesiredCursorLockMode} 可见={Cursor.visible} " +
                    $"输入={ui.IsGameplayInputEnabled}/{focus.IsGameplayInputEnabled} 时间={Time.timeScale}");
            }

            IEnumerator Click(string name)
            {
                var button = ui.RootCanvas.GetComponentsInChildren<Button>().FirstOrDefault(b => b.name == name);
                int callbacks = 0;
                void Count() => callbacks++;
                if (button) button.onClick.AddListener(Count);
                // Probe queues move, press and release on separate updates, then waits one frame.
                yield return input.Click(button, name);
                if (button) button.onClick.RemoveListener(Count);
                Check(callbacks == 1, $"{name} 收到 {callbacks} 次点击，界面={ui.CurrentState}");
            }

            if (!ui || !focus || !game.F9Panel || !game.IsInitialized)
                failures.Add($"入口初始化异常 UI={ui} 焦点={focus} 协调器={game}");
            else
            {
                Expect(UiScreenState.MainMenu);
                Check(EventSystem.current && EventSystem.current.currentInputModule is InputSystemUIInputModule,
                    "当前事件系统未启用 Input System");
                var start = ui.MainMenu.NewGameButton;
                var label = start.GetComponentInChildren<Text>();
                Check(label && label.font && label.font.dynamic && label.font.HasCharacter('游') &&
                    label.fontSize >= 18 && !label.raycastTarget && label.text.Contains("新建游戏"), "新建游戏标签不可读");
                Check(start.colors.pressedColor != start.colors.normalColor &&
                    start.colors.disabledColor != start.colors.normalColor, "按钮缺少按下或禁用反馈");
                yield return Click("Btn_Settings");
                Check(ui.MainMenu.IsSettingsSubPanelOpen, "基础设置未打开");
                yield return Click("Btn_CloseSettings");
                Check(!ui.MainMenu.IsSettingsSubPanelOpen, "设置未关闭");
                yield return Click("Btn_NewGame");
                Expect(UiScreenState.GameplayHud);
                int shots = game.WeaponCombat.ShotsFiredCount;

                yield return input.Tap(Key.Tab);
                Expect(UiScreenState.SafehouseTerminal);
                yield return Click("Btn_Atm500");
                var bank = game.BankPanel;
                Check(bank.SelectedTransferAmount == 500, $"转账金额={bank.SelectedTransferAmount}");
                var ledger = game.Session.Ledger;
                long cash = ledger.Cash, balance = ledger.Bank;
                yield return Click("Btn_DepositCashToBank");
                Check(ledger.Cash == cash - 500 && ledger.Bank == balance + 500 &&
                    bank.StatusMessage.Contains("存入") && bank.DisplayedLedgerPageText.Contains("ATM存入"),
                    $"现金 {cash}->{ledger.Cash} 银行 {balance}->{ledger.Bank}，反馈={bank.StatusMessage}");
                yield return Click("Btn_Atm5000");
                Check(!bank.DepositToBankButton.interactable && bank.WithdrawToCashButton.interactable,
                    $"金额 {bank.SelectedTransferAmount} 与存取可用状态不符");
                yield return Click("Btn_CloseBank");
                Expect(UiScreenState.GameplayHud);

                yield return input.Tap(Key.M);
                Expect(UiScreenState.TacticalMapAndContracts);
                yield return Click("Btn_DepositCash");
                Check(game.TacticalPanel.SelectedDepositAccount == AccountType.Cash, "现金托管未选中");
                yield return Click("Btn_CloseTactical");
                yield return input.Tap(Key.G);
                Expect(UiScreenState.GarageAndLoadout);
                yield return Click("Btn_GaragePayCash");
                Check(game.GaragePanel.SelectedPaymentAccount == AccountType.Cash, "车库未切换为现金");
                yield return Click("Btn_CloseGarage");
                yield return input.Tap(Key.B);
                Expect(UiScreenState.BlackMarketAndFactions);
                yield return Click("Btn_ArmoryPayBank");
                Check(game.ArmoryPanel.SelectedPaymentAccount == AccountType.Bank, "军械库未切换为银行");
                yield return Click("Btn_CloseArmory");

                yield return input.Tap(Key.Escape);
                Expect(UiScreenState.PauseMenu);
                yield return input.Tap(Key.F9);
                Expect(UiScreenState.PauseMenu, true);
                Check(!ui.PauseMenu.ResumeButton.IsInteractable(), "核查层下仍可点击继续游戏");
                yield return Click("Btn_AuditClose");
                Expect(UiScreenState.PauseMenu);
                yield return Click("Btn_Resume");
                Expect(UiScreenState.GameplayHud);
                yield return input.Tap(Key.F9);
                Expect(UiScreenState.GameplayHud, true);
                yield return input.Tap(Key.Escape);
                Expect(UiScreenState.GameplayHud);
                Check(game.WeaponCombat.ShotsFiredCount == shots, "界面点击穿透至射击输入");
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }
    }
}
