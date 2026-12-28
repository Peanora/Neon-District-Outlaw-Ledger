using System;
using System.Collections.Generic;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Screens;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace NeonDistrict.UI.Core
{
    // Resolve UI hotkeys before gameplay samples the same Input System update.
    [DefaultExecutionOrder(-120)]
    public sealed class UiStateMachineController : MonoBehaviour
    {
        public const string AuditOverlayPanelId = "AuditOverlay";

        private sealed class TerminalShellPanel : IUiScreenPanel
        {
            public UiScreenState ScreenState { get; }
            public GameObject RootObject { get; }
            public bool IsVisible => RootObject != null && RootObject.activeSelf;

            public TerminalShellPanel(UiScreenState state, Transform parent, Action onClose)
            {
                ScreenState = state;
                var desc = UiScreenCatalog.Get(state);

                var root = ChineseUiStyleFactory.CreatePanel($"Screen_{state}", parent, new Color(0.02f, 0.05f, 0.09f, 0.84f));
                ChineseUiStyleFactory.StretchFull(root);

                var card = ChineseUiStyleFactory.CreatePanel("TerminalCard", root, ChineseUiStyleFactory.PanelBg, ChineseUiStyleFactory.AccentCyan);
                card.anchorMin = new Vector2(0.14f, 0.14f);
                card.anchorMax = new Vector2(0.86f, 0.86f);
                card.offsetMin = Vector2.zero;
                card.offsetMax = Vector2.zero;
                ChineseUiStyleFactory.AddPanelLayout(card.gameObject, 24, 14f);

                var title = ChineseUiStyleFactory.CreateText("Title", card, desc.DisplayNameZh, 26, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft, FontStyle.Bold);
                title.gameObject.AddComponent<LayoutElement>().minHeight = 36f;

                var hint = ChineseUiStyleFactory.CreateText("Hint", card, "按 ESC 或点击下方按钮返回游戏。", 16, ChineseUiStyleFactory.TextSecondary, TextAnchor.UpperLeft);
                hint.gameObject.AddComponent<LayoutElement>().minHeight = 40f;

                ChineseUiStyleFactory.CreateButton("Btn_CloseTerminal", card, "返回游戏 (ESC)", onClose, ChineseUiStyleFactory.ButtonAccent, 17, 44f);

                RootObject = root.gameObject;
                RootObject.SetActive(false);
            }

            public void SetVisible(bool visible)
            {
                if (RootObject != null) RootObject.SetActive(visible);
            }

            public void Refresh() { }
        }

        private readonly Dictionary<UiScreenState, IUiScreenPanel> _panels = new Dictionary<UiScreenState, IUiScreenPanel>();

        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private UserSettingsData _settings = new UserSettingsData();
        private bool _initialized;
        private bool _disabledFocusUpdate;
        private RuntimeFocusState _suspendedSceneFocus;
        private int _resumeFrame = -1;
        private CanvasGroup _coveredScreen;
        private bool _wasInteractable, _wasBlockingRaycasts;

        private Text _auditLedgerText;
        private Text _auditReplayText;
        private Text _auditDomainText;
        private Text _auditSaveText;

        public static UiStateMachineController Instance { get; private set; }

        public UiScreenState CurrentState { get; private set; } = UiScreenState.GameplayHud;
        public UiScreenState PreviousState { get; private set; } = UiScreenState.GameplayHud;
        public bool IsAuditOverlayVisible { get; private set; }
        public RuntimeFocusState FocusState => _focusState;
        public Canvas RootCanvas { get; private set; }
        public MainMenuPanel MainMenu { get; private set; }
        public GameplayHudPanel GameplayHud { get; private set; }
        public PauseMenuPanel PauseMenu { get; private set; }
        public GameObject AuditOverlayRoot { get; private set; }

        public CursorLockMode DesiredCursorLockMode { get; private set; } = CursorLockMode.Locked;
        public bool IsCursorLocked => DesiredCursorLockMode == CursorLockMode.Locked;
        public bool IsGameplayInputEnabled => IsCursorLocked && _resumeFrame != Time.frameCount &&
            (_focusState == null || _focusState.IsGameplayInputEnabled);
        public UserSettingsData CurrentSettings => _settings;
        public WeatherMode CurrentWeatherMode { get; private set; } = WeatherMode.ClearDusk;

        public event Action<UiScreenState, UiScreenState> OnScreenStateChanged;
        public event Action<bool> OnAuditOverlayToggled;
        public event Action<UserSettingsData> OnSettingsUpdated;
        public event Action OnWeatherToggleRequested;
        public event Action<WeatherMode> OnWeatherModeChanged;

        public static UiStateMachineController CreateOrAttach(
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null,
            UiScreenState initialState = UiScreenState.GameplayHud,
            bool buildFallbackPanels = true)
        {
            var existing = FindFirstObjectByType<UiStateMachineController>();
            if (existing == null)
            {
                var go = new GameObject("NeonDistrict_UiStateMachine");
                existing = go.AddComponent<UiStateMachineController>();
            }
            existing.Initialize(focusState, audioController, initialState, buildFallbackPanels);
            return existing;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        public void Initialize(
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null,
            UiScreenState initialState = UiScreenState.GameplayHud,
            bool buildFallbackPanels = true)
        {
            if (_initialized)
            {
                if (focusState != null && _focusState != focusState)
                {
                    BindFocusState(focusState);
                }
                if (audioController != null)
                {
                    _audioController = audioController;
                }
                TransitionTo(initialState, force: true);
                return;
            }

            _initialized = true;
            Instance = this;
            _audioController = audioController;
            BindFocusState(focusState);

            ChineseUiStyleFactory.EnsureEventSystem();
            RootCanvas = ChineseUiStyleFactory.CreateRootCanvas("NeonDistrict_UICanvas", transform, sortingOrder: 30);

            BuildCorePanels();
            // The coordinator registers the real terminals and audit overlay during setup.
            if (buildFallbackPanels)
            {
                BuildTerminalShells();
                BuildAuditOverlay();
            }

            IsAuditOverlayVisible = false;
            if (DynamicWeatherLightingController.Instance != null)
            {
                CurrentWeatherMode = DynamicWeatherLightingController.Instance.TargetMode;
            }
            SyncWeatherVisuals(CurrentWeatherMode);

            TransitionTo(initialState, force: true);
        }

        public void BindFocusState(RuntimeFocusState focusState)
        {
            if (_focusState != null && _disabledFocusUpdate)
            {
                _focusState.enabled = true;
                _disabledFocusUpdate = false;
            }

            _focusState = focusState;
            if (_focusState != null && _focusState.enabled)
            {
                // Single ActiveInputOwner for ESC: UiStateMachineController drives RuntimeFocusState atomically.
                _focusState.enabled = false;
                _disabledFocusUpdate = true;
            }
            if (RootCanvas != null) SyncRuntimeFocusState();
        }

        public void RegisterPanel(IUiScreenPanel panel)
        {
            if (panel == null) return;
            if (_panels.TryGetValue(panel.ScreenState, out var existing) && existing != panel && existing.RootObject != null)
            {
                Destroy(existing.RootObject);
            }
            _panels[panel.ScreenState] = panel;
            panel.SetVisible(panel.ScreenState == CurrentState);
            if (AuditOverlayRoot != null)
            {
                AuditOverlayRoot.transform.SetAsLastSibling();
            }
        }

        public void RegisterAuditOverlay(GameObject customOverlayRoot)
        {
            if (customOverlayRoot == null) return;
            if (AuditOverlayRoot != null && AuditOverlayRoot != customOverlayRoot)
            {
                Destroy(AuditOverlayRoot);
            }
            AuditOverlayRoot = customOverlayRoot;
            AuditOverlayRoot.transform.SetParent(RootCanvas.transform, false);
            AuditOverlayRoot.transform.SetAsLastSibling();
            AuditOverlayRoot.SetActive(IsAuditOverlayVisible);
        }

        public void SetSaveSlots(IReadOnlyList<SaveSlotSummary> slots)
        {
            MainMenu?.SetSaveSlots(slots);
            PauseMenu?.SetSaveSlots(slots);
        }

        public void SetAuditSummary(string ledgerStatus, string replayStatus, string domainStatus, string saveStatus)
        {
            if (_auditLedgerText != null) _auditLedgerText.text = $"总账核对：{ledgerStatus}";
            if (_auditReplayText != null) _auditReplayText.text = $"事件重放：{replayStatus}";
            if (_auditDomainText != null) _auditDomainText.text = $"领域合规：{domainStatus}";
            if (_auditSaveText != null) _auditSaveText.text = $"存档健康：{saveStatus}";
        }

        public bool TransitionTo(UiScreenState nextState, bool force = false)
            => ChangeScreen(nextState, force, consumeInput: true);

        private bool ChangeScreen(UiScreenState nextState, bool force, bool consumeInput)
        {
            if (!force && CurrentState == nextState)
            {
                SyncRuntimeFocusState();
                return false;
            }

            PreviousState = CurrentState;
            CurrentState = nextState;

            foreach (var kv in _panels)
            {
                kv.Value?.SetVisible(kv.Key == CurrentState);
            }

            SyncRuntimeFocusState(consumeInput);
            _audioController?.PlayUiToggle();
            OnScreenStateChanged?.Invoke(PreviousState, CurrentState);
            return true;
        }

        public void ToggleScreen(UiScreenState targetState)
        {
            if (CurrentState == targetState)
            {
                TransitionTo(UiScreenState.GameplayHud);
            }
            else if (CurrentState != UiScreenState.MainMenu && CurrentState != UiScreenState.PauseMenu)
            {
                TransitionTo(targetState);
            }
        }

        public void ToggleAuditOverlay()
        {
            SetAuditOverlayVisible(!IsAuditOverlayVisible);
        }

        public void SetAuditOverlayVisible(bool visible)
        {
            if (IsAuditOverlayVisible == visible)
            {
                SyncRuntimeFocusState();
                return;
            }

            IsAuditOverlayVisible = visible;
            if (AuditOverlayRoot != null)
            {
                AuditOverlayRoot.SetActive(IsAuditOverlayVisible);
                if (IsAuditOverlayVisible)
                {
                    AuditOverlayRoot.transform.SetAsLastSibling();
                }
            }

            SyncRuntimeFocusState();
            _audioController?.PlayUiToggle();
            OnAuditOverlayToggled?.Invoke(IsAuditOverlayVisible);
        }

        public void HandleEscapeInput()
        {
            if (IsAuditOverlayVisible)
            {
                SetAuditOverlayVisible(false);
                return;
            }

            if (CurrentState == UiScreenState.MainMenu)
            {
                if (MainMenu != null && MainMenu.IsSettingsSubPanelOpen)
                {
                    MainMenu.CloseSubPanels();
                    _audioController?.PlayUiToggle();
                }
                return;
            }

            if (CurrentState == UiScreenState.GameplayHud)
            {
                TransitionTo(UiScreenState.PauseMenu);
                return;
            }

            TransitionTo(UiScreenState.GameplayHud);
        }

        public WeatherMode RequestWeatherToggle()
        {
            WeatherMode next = CurrentWeatherMode == WeatherMode.ClearDusk
                ? WeatherMode.NeonRainyNight
                : WeatherMode.ClearDusk;
            return RequestWeatherMode(next);
        }

        public WeatherMode RequestWeatherMode(WeatherMode mode)
        {
            CurrentWeatherMode = mode;

            var weatherCtrl = DynamicWeatherLightingController.Instance;
            if (weatherCtrl != null)
            {
                weatherCtrl.SetWeather(mode);
            }

            SyncWeatherVisuals(mode);
            _audioController?.PlayUiToggle();
            OnWeatherToggleRequested?.Invoke();
            OnWeatherModeChanged?.Invoke(mode);
            return mode;
        }

        public void SyncWeatherVisuals(WeatherMode mode)
        {
            CurrentWeatherMode = mode;
            GameplayHud?.SetWeatherMode(mode);
            PauseMenu?.SetWeatherMode(mode, notify: false);
            if (TryGetPanel(UiScreenState.GarageAndLoadout, out var panel) && panel is GarageImpoundPanel garage)
            {
                garage.SyncWeatherModeDisplay(mode);
            }
        }

        public int GetVisibleScreenCount()
        {
            int count = 0;
            foreach (var kv in _panels)
            {
                if (kv.Value != null && kv.Value.IsVisible)
                {
                    count++;
                }
            }
            return count;
        }

        public bool TryGetPanel(UiScreenState state, out IUiScreenPanel panel)
        {
            return _panels.TryGetValue(state, out panel);
        }

        private void Update()
        {
            if (!_initialized) return;

            var kb = Keyboard.current;
            if (kb == null) return;

            // A separately bound UI can coexist with the scene's standalone ESC handler.
            // Consume Escape here even when F9 takes priority or the player rig is inactive.
            if (kb.escapeKey.wasPressedThisFrame)
            {
                var bootstrap = NeonDistrictBootstrap.Instance;
                var sceneFocus = bootstrap ? bootstrap.FocusState : null;
                if (sceneFocus && sceneFocus != _focusState && sceneFocus.isActiveAndEnabled)
                {
                    _suspendedSceneFocus = sceneFocus;
                    sceneFocus.enabled = false;
                }
            }

            if (kb.f9Key.wasPressedThisFrame)
            {
                ToggleAuditOverlay();
                return;
            }

            if (kb.escapeKey.wasPressedThisFrame)
            {
                HandleEscapeInput();
                return;
            }

            if (IsAuditOverlayVisible || CurrentState == UiScreenState.MainMenu || CurrentState == UiScreenState.PauseMenu)
            {
                return;
            }

            if (kb.f6Key.wasPressedThisFrame)
            {
                RequestWeatherToggle();
                return;
            }

            if (kb.mKey.wasPressedThisFrame)
            {
                ToggleScreen(UiScreenState.TacticalMapAndContracts);
            }
            else if (kb.tabKey.wasPressedThisFrame)
            {
                ToggleScreen(UiScreenState.SafehouseTerminal);
            }
            else if (kb.gKey.wasPressedThisFrame)
            {
                ToggleScreen(UiScreenState.GarageAndLoadout);
            }
            else if (kb.bKey.wasPressedThisFrame)
            {
                ToggleScreen(UiScreenState.BlackMarketAndFactions);
            }
        }

        private void HandleNewGameRequested()
        {
            // A release alone cannot fire. Keep the guard for submit keys and same-frame presses.
            var mouse = Mouse.current;
            var keyboard = Keyboard.current;
            bool cleanRelease = mouse != null && mouse.leftButton.wasReleasedThisFrame &&
                !mouse.leftButton.wasPressedThisFrame && !mouse.leftButton.isPressed && !mouse.rightButton.isPressed &&
                (keyboard == null || (!keyboard.anyKey.isPressed && !keyboard.anyKey.wasPressedThisFrame));
            ChangeScreen(UiScreenState.GameplayHud, force: false, consumeInput: !cleanRelease);
        }

        private void SyncRuntimeFocusState(bool consumeInput = true)
        {
            var desc = UiScreenCatalog.Get(CurrentState);
            bool gameplayActive = desc.LocksCursor && !IsAuditOverlayVisible;
            if (consumeInput && gameplayActive && !IsCursorLocked) _resumeFrame = Time.frameCount;
            DesiredCursorLockMode = gameplayActive ? CursorLockMode.Locked : CursorLockMode.None;
            SyncPanelInteraction();
            if (_focusState != null)
            {
                _focusState.SetUiPanels(CurrentState == UiScreenState.GameplayHud ? null : desc.PanelId,
                    desc.PausesTime, IsAuditOverlayVisible ? AuditOverlayPanelId : null, consumeInput);
                return;
            }

            ApplyGlobalFocus(desc.PausesTime);
        }

        private void ApplyGlobalFocus(bool paused)
        {
            // An unfocused window cannot retain a lock. Reapply it on focus instead.
            if ((!IsCursorLocked || Application.isFocused) && Cursor.lockState != DesiredCursorLockMode)
                Cursor.lockState = DesiredCursorLockMode;
            if (Cursor.visible == IsCursorLocked) Cursor.visible = !IsCursorLocked;
            float scale = paused ? 0f : 1f;
            if (Time.timeScale != scale) Time.timeScale = scale;
        }

        private void LateUpdate()
        {
            RestoreSceneFocus();
            if (!_initialized || Instance != this) return;
            // Correct global drift without replaying panel events or extending the input guard.
            if (_focusState && _focusState.DesiredCursorLockMode != DesiredCursorLockMode)
                SyncRuntimeFocusState();
            else
                ApplyGlobalFocus(UiScreenCatalog.Get(CurrentState).PausesTime);
        }

        private void OnDisable() => RestoreSceneFocus();

        private void RestoreSceneFocus()
        {
            if (_suspendedSceneFocus) _suspendedSceneFocus.enabled = true;
            _suspendedSceneFocus = null;
        }

        private void SyncPanelInteraction()
        {
            if (_coveredScreen)
            {
                _coveredScreen.interactable = _wasInteractable;
                _coveredScreen.blocksRaycasts = _wasBlockingRaycasts;
                _coveredScreen = null;
            }
            if (IsAuditOverlayVisible && _panels.TryGetValue(CurrentState, out var screen))
            {
                var root = screen.RootObject;
                if (!root.TryGetComponent(out _coveredScreen)) _coveredScreen = root.AddComponent<CanvasGroup>();
                _wasInteractable = _coveredScreen.interactable;
                _wasBlockingRaycasts = _coveredScreen.blocksRaycasts;
                _coveredScreen.interactable = _coveredScreen.blocksRaycasts = false;
            }

            var events = EventSystem.current;
            var selected = events ? events.currentSelectedGameObject : null;
            if (selected && (!selected.activeInHierarchy || IsCursorLocked ||
                (IsAuditOverlayVisible && !selected.transform.IsChildOf(AuditOverlayRoot.transform))))
                events.SetSelectedGameObject(null);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused && _initialized) SyncRuntimeFocusState();
        }

        private void BuildCorePanels()
        {
            var hudGo = new GameObject("Panel_GameplayHud", typeof(RectTransform));
            GameplayHud = hudGo.AddComponent<GameplayHudPanel>();
            GameplayHud.Initialize(RootCanvas.transform);
            _panels[UiScreenState.GameplayHud] = GameplayHud;

            var mainMenuGo = new GameObject("Panel_MainMenu", typeof(RectTransform));
            MainMenu = mainMenuGo.AddComponent<MainMenuPanel>();
            MainMenu.Initialize(RootCanvas.transform, _settings);
            MainMenu.OnNewGameRequested += HandleNewGameRequested;
            MainMenu.OnSettingsChanged += HandleSettingsChanged;
            _panels[UiScreenState.MainMenu] = MainMenu;

            var pauseGo = new GameObject("Panel_PauseMenu", typeof(RectTransform));
            PauseMenu = pauseGo.AddComponent<PauseMenuPanel>();
            PauseMenu.Initialize(RootCanvas.transform, _settings);
            PauseMenu.OnResumeRequested += () => TransitionTo(UiScreenState.GameplayHud);
            PauseMenu.OnReturnToMainMenuRequested += () => TransitionTo(UiScreenState.MainMenu);
            PauseMenu.OnSettingsChanged += HandleSettingsChanged;
            PauseMenu.OnWeatherModeRequested += mode => RequestWeatherMode(mode);
            _panels[UiScreenState.PauseMenu] = PauseMenu;
        }

        private void BuildTerminalShells()
        {
            _panels[UiScreenState.TacticalMapAndContracts] = new TerminalShellPanel(
                UiScreenState.TacticalMapAndContracts, RootCanvas.transform, () => TransitionTo(UiScreenState.GameplayHud));
            _panels[UiScreenState.SafehouseTerminal] = new TerminalShellPanel(
                UiScreenState.SafehouseTerminal, RootCanvas.transform, () => TransitionTo(UiScreenState.GameplayHud));
            _panels[UiScreenState.GarageAndLoadout] = new TerminalShellPanel(
                UiScreenState.GarageAndLoadout, RootCanvas.transform, () => TransitionTo(UiScreenState.GameplayHud));
            _panels[UiScreenState.BlackMarketAndFactions] = new TerminalShellPanel(
                UiScreenState.BlackMarketAndFactions, RootCanvas.transform, () => TransitionTo(UiScreenState.GameplayHud));
        }

        private void BuildAuditOverlay()
        {
            var panel = ChineseUiStyleFactory.CreatePanel("Panel_F9AuditOverlay", RootCanvas.transform, new Color(0.04f, 0.07f, 0.12f, 0.94f), ChineseUiStyleFactory.AccentAmber);
            panel.anchorMin = new Vector2(0.56f, 0.42f);
            panel.anchorMax = new Vector2(0.98f, 0.96f);
            panel.offsetMin = Vector2.zero;
            panel.offsetMax = Vector2.zero;
            ChineseUiStyleFactory.AddPanelLayout(panel.gameObject, 18, 10f);

            var title = ChineseUiStyleFactory.CreateText("AuditTitle", panel, "F9 总账与系统一致性核查面板", 20, ChineseUiStyleFactory.AccentAmber, TextAnchor.MiddleLeft, FontStyle.Bold);
            title.gameObject.AddComponent<LayoutElement>().minHeight = 30f;

            _auditLedgerText = ChineseUiStyleFactory.CreateText("AuditLedger", panel, "总账核对：守恒通过（差异 ¥0）", 15, ChineseUiStyleFactory.AccentEmerald, TextAnchor.MiddleLeft);
            _auditLedgerText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            _auditReplayText = ChineseUiStyleFactory.CreateText("AuditReplay", panel, "事件重放：一致性校验通过", 15, ChineseUiStyleFactory.AccentCyan, TextAnchor.MiddleLeft);
            _auditReplayText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            _auditDomainText = ChineseUiStyleFactory.CreateText("AuditDomain", panel, "领域合规：载具 / 合约 / 势力状态合法", 15, ChineseUiStyleFactory.TextPrimary, TextAnchor.MiddleLeft);
            _auditDomainText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            _auditSaveText = ChineseUiStyleFactory.CreateText("AuditSave", panel, "存档健康：校验正常，备份可用", 15, ChineseUiStyleFactory.TextSecondary, TextAnchor.MiddleLeft);
            _auditSaveText.gameObject.AddComponent<LayoutElement>().minHeight = 24f;

            ChineseUiStyleFactory.CreateButton("Btn_CloseAudit", panel, "收起核查面板 (F9 / ESC)", () => SetAuditOverlayVisible(false), ChineseUiStyleFactory.ButtonNormal, 15, 38f);

            AuditOverlayRoot = panel.gameObject;
            AuditOverlayRoot.SetActive(false);
        }

        private void HandleSettingsChanged(UserSettingsData updated)
        {
            if (updated == null) return;
            _settings = updated.Clone();
            MainMenu?.SetSettings(_settings);
            PauseMenu?.SetSettings(_settings);
            GameplayHud?.SetOnboardingVisible(_settings.ShowOnboardingHints);
            OnSettingsUpdated?.Invoke(_settings.Clone());
        }

        private void OnDestroy()
        {
            if (_focusState != null && _disabledFocusUpdate)
            {
                _focusState.enabled = true;
                _disabledFocusUpdate = false;
            }
            if (Instance == this)
            {
                if (_focusState != null) _focusState.CloseAllPanels();
                else
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                    Time.timeScale = 1f;
                }
                Instance = null;
            }
        }
    }
}
