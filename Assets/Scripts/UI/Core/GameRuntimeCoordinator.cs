using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NeonDistrict.Core;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Gameplay.AI;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Contracts;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.Gameplay.World;
using NeonDistrict.UI.Screens;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NeonDistrict.UI.Core
{
    public sealed class GameRuntimeCoordinator : MonoBehaviour
    {
        private static bool _sceneHookRegistered;

        private readonly HudSnapshot _hudSnapshot = new HudSnapshot();
        private GameplayOnboarding _onboarding = new GameplayOnboarding();
        private readonly List<InteractableTerminalTrigger> _worldTerminals = new List<InteractableTerminalTrigger>();
        private GameObject _systemsRoot;
        private string _saveDirectory;
        private bool _initialized;
        private bool _isSettlingPlayerDefeat;
        private CityAlertLevel _lastSyncedAlertLevel = CityAlertLevel.Low;
        private int _lastSyncedRoadblockCount = -1;
        private bool _suppressAmbientPatrolAfterClear;
        private int _wantedCrimeSeq;

        public static GameRuntimeCoordinator Instance { get; private set; }

        public bool IsInitialized => _initialized;
        public CursorLockMode DesiredCursorLockMode => UiController != null
            ? UiController.DesiredCursorLockMode : CursorLockMode.None;
        public bool IsCursorLocked => DesiredCursorLockMode == CursorLockMode.Locked;
        public int PlayerDefeatRecoveryCount { get; private set; }
        public string SaveDirectory => _saveDirectory;
        public NeonDistrictBootstrap Bootstrap { get; private set; }
        public ExternalConfigCatalog ConfigCatalog { get; private set; }
        public GameDomainSession Session { get; private set; }

        public VehicleWorldSpawner VehicleSpawner { get; private set; }
        public PlayerVehicleMountController VehicleMount { get; private set; }
        public CityTrafficManager TrafficManager { get; private set; }
        public CityPedestrianManager PedestrianManager { get; private set; }
        public CityEcologyDirector EcologyDirector { get; private set; }
        public WeaponCombatController WeaponCombat { get; private set; }
        public WantedPursuitDirector WantedDirector { get; private set; }
        public CityRoadblockDirector RoadblockDirector { get; private set; }
        public DynamicWeatherLightingController WeatherController { get; private set; }
        public ContractWorldOrchestrator ContractOrchestrator { get; private set; }
        public IReadOnlyList<InteractableTerminalTrigger> WorldTerminals => _worldTerminals;
        public IReadOnlyList<WorldCoverSpot> CoverSpots => Bootstrap != null ? Bootstrap.CoverSpots : Array.Empty<WorldCoverSpot>();

        public UiStateMachineController UiController { get; private set; }
        public TacticalMapContractPanel TacticalPanel { get; private set; }
        public GarageImpoundPanel GaragePanel { get; private set; }
        public ArmoryLoadoutPanel ArmoryPanel { get; private set; }
        public BankLaunderPanel BankPanel { get; private set; }
        public F9AuditInspectorPanel F9Panel { get; private set; }

        public event Action<GameDomainSession> OnSessionRebound;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticStateForDomainReloadDisabled()
        {
            if (_sceneHookRegistered)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                _sceneHookRegistered = false;
            }
            Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void EnsureCoordinatedOnAfterSceneLoad()
        {
            if (!_sceneHookRegistered)
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                _sceneHookRegistered = true;
            }

            TryAutoCoordinateActiveScene();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (IsRunningAutomatedTests())
            {
                return;
            }

            TryAutoCoordinateActiveScene();
        }

        private static bool IsRunningAutomatedTests()
        {
#if UNITY_EDITOR
            // Existing test fixtures load their own isolated save slots after sceneLoaded.
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "-runTests", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
#endif
            return false;
        }

        public static GameRuntimeCoordinator TryAutoCoordinateActiveScene()
        {
            var activeScene = SceneManager.GetActiveScene();
            if (activeScene.path != RealisticAssetPaths.SceneAssetPath)
            {
                return null;
            }

            return BootstrapForScene(saveDirectory: null, initialScreenState: UiScreenState.MainMenu);
        }

        public static GameRuntimeCoordinator BootstrapForScene(
            string saveDirectory = null,
            UiScreenState initialScreenState = UiScreenState.MainMenu,
            bool equipDefaultWeapons = true)
        {
            var existing = FindFirstObjectByType<GameRuntimeCoordinator>();
            if (existing == null)
            {
                var go = new GameObject("NeonDistrict_GameRuntimeCoordinator");
                existing = go.AddComponent<GameRuntimeCoordinator>();
            }

            existing.InitializeIfNeeded(saveDirectory, initialScreenState, equipDefaultWeapons);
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

        public void InitializeIfNeeded(
            string saveDirectory = null,
            UiScreenState initialScreenState = UiScreenState.MainMenu,
            bool equipDefaultWeapons = true)
        {
            Instance = this;
            if (_initialized) return;

            TraceStage("初始化开始");
            Bootstrap = NeonDistrictBootstrap.Instance ?? NeonDistrictBootstrap.TryBootstrapActiveScene();
            if (Bootstrap == null)
            {
                var bGo = new GameObject("NeonDistrictBootstrap");
                Bootstrap = bGo.AddComponent<NeonDistrictBootstrap>();
            }
            Bootstrap.InitializeIfNeeded();

            _saveDirectory = ResolveSaveDirectory(saveDirectory);
            // AtomicSaveSlotStore creates the directory on the first write.

            string catalogPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ConfigCatalog = ExternalConfigCatalog.LoadFromFile(catalogPath);
            Session = new GameDomainSession(ConfigCatalog, _saveDirectory, equipDefaultWeapons);

            InitializeGameplaySystems();
            InitializeUiSystems(initialScreenState);
            WireCrossSystemEvents();
            ApplySaveSlotViews(F9Panel.LastSummary);
            SyncHudSnapshot();
            _initialized = true;
            TraceStage("初始化完成");
        }

        public void StartNewGame()
        {
            if (ConfigCatalog == null) return;

            ResetTransientWorldActors();
            _onboarding = new GameplayOnboarding();
            Session = new GameDomainSession(ConfigCatalog, _saveDirectory, equipDefaultWeapons: true);
            RebindAllSystemsToSession(newSession: true);
            ApplySaveSlotViews(F9Panel.LastSummary);
            // The main menu can already have switched screens before this listener runs.
            if (UiController && UiController.CurrentState != UiScreenState.GameplayHud)
                UiController.TransitionTo(UiScreenState.GameplayHud);
            else
                SyncHudSnapshot();
        }

        public SaveSlotWriteResult SaveToSlot(int slotIndex, string label = null)
        {
            if (Session == null)
            {
                return new SaveSlotWriteResult { Ok = false, SlotIndex = slotIndex, ErrorMessage = "Session unavailable." };
            }

            string slotLabel = string.IsNullOrWhiteSpace(label) ? $"存档槽位 {slotIndex}" : label;
            float? remaining = ContractOrchestrator != null && ContractOrchestrator.HasActiveWorldContract
                ? ContractOrchestrator.RemainingTimeSeconds
                : (float?)null;
            TraceStage($"写入槽位 {slotIndex}");
            var res = Session.SaveToSlot(slotIndex, slotLabel, remaining);
            ApplySaveSlotViews(F9Panel?.Refresh());

            if (UiController != null && UiController.PauseMenu != null)
            {
                UiController.PauseMenu.SetStatusMessage(
                    res.Ok ? $"已安全写入存档槽位 {slotIndex}（SHA-256 已校验）" : $"保存槽位 {slotIndex} 失败：{res.ErrorMessage}");
            }
            TraceStage($"写入完成 {res.Ok}");
            return res;
        }

        public SaveSlotLoadResult LoadFromSlot(int slotIndex)
        {
            if (Session == null)
            {
                return new SaveSlotLoadResult { Status = SaveLoadStatus.NotFound, SlotIndex = slotIndex };
            }

            TraceStage($"读取槽位 {slotIndex}");
            var res = Session.LoadFromSlot(slotIndex);
            if (res.LoadedSuccessfully)
            {
                ResetTransientWorldActors();
                RebindAllSystemsToSession(newSession: false,
                    restoredContractRemainingSeconds: res.Snapshot.ActiveContract?.RemainingTimeSeconds);
                UiController?.TransitionTo(UiScreenState.GameplayHud, force: true);
                string msg = res.Status == SaveLoadStatus.RolledBackToBackup
                    ? $"主档损坏已安全回退健康备份（槽位 {slotIndex}）"
                    : $"已恢复存档槽位 {slotIndex}";
                UiController?.MainMenu?.SetStatusMessage(msg);
                UiController?.PauseMenu?.SetStatusMessage(msg);
            }
            else
            {
                string err = res.Status == SaveLoadStatus.CorruptedNoBackup
                    ? $"槽位 {slotIndex} 存档被篡改/损坏且无可用备份，已拒绝加载脏数据"
                    : $"槽位 {slotIndex} 无存档记录";
                UiController?.MainMenu?.SetStatusMessage(err);
                UiController?.PauseMenu?.SetStatusMessage(err);
            }

            ApplySaveSlotViews(F9Panel?.Refresh());
            if (!res.LoadedSuccessfully) SyncHudSnapshot();
            TraceStage($"读取完成 {res.Status}");
            return res;
        }

        public void DeleteSlot(int slotIndex)
        {
            if (Session == null) return;
            Session.SaveStore.DeleteSlot(slotIndex);
            ApplySaveSlotViews(F9Panel?.Refresh());
        }

        public void RefreshSaveSlotViews() => ApplySaveSlotViews(null);

        private void ApplySaveSlotViews(DomainAuditSummary freshAudit)
        {
            if (Session == null || UiController == null) return;

            // An audit already verified both files. Menu opens still inspect disk afresh.
            var summaries = new List<SaveSlotSummary>(3);
            for (int slot = 1; slot <= 3; slot++)
            {
                SaveSlotHealthReport report = null;
                if (freshAudit != null)
                {
                    foreach (var existing in freshAudit.SlotHealthReports)
                        if (existing.SlotIndex == slot) { report = existing; break; }
                }
                report ??= Session.SaveStore.InspectSlotHealth(slot);
                bool exists = report.PrimaryExists || report.BackupExists;
                string ts = "空槽位";
                string detail = "暂无存档记录";

                if (exists)
                {
                    if (!string.IsNullOrEmpty(report.SavedAtUtc) && DateTime.TryParse(report.SavedAtUtc, out var parsed))
                    {
                        ts = parsed.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        ts = "已保存";
                    }

                    detail = report.PrimaryHealthy
                        ? (report.BackupHealthy ? "SHA-256 正常 · 含健康备份" : "SHA-256 正常")
                        : (report.BackupHealthy ? "主档异常 · 可安全回退健康备份" : "存档损坏且无可用备份");
                }

                summaries.Add(new SaveSlotSummary
                {
                    SlotIndex = slot,
                    Exists = exists,
                    IsCorrupted = exists && !report.PrimaryHealthy,
                    HasHealthyBackup = report.BackupHealthy,
                    Label = string.IsNullOrEmpty(report.Label) ? $"存档槽位 {slot}" : report.Label,
                    TimestampText = ts,
                    SummaryText = detail
                });
            }

            UiController.SetSaveSlots(summaries);
        }

        public void RefreshAllPanels()
        {
            TacticalPanel?.Refresh();
            GaragePanel?.Refresh();
            ArmoryPanel?.Refresh();
            BankPanel?.Refresh();
            F9Panel?.Refresh();
            SyncHudSnapshot();
        }

        private void InitializeGameplaySystems()
        {
            _systemsRoot = new GameObject("NeonDistrict_CoordinatedSystems");
            _systemsRoot.transform.SetParent(transform, false);

            Camera followCam = Bootstrap.PlayerRig != null && Bootstrap.PlayerRig.FollowCamera != null
                ? Bootstrap.PlayerRig.FollowCamera
                : Camera.main;

            VehicleSpawner = _systemsRoot.AddComponent<VehicleWorldSpawner>();
            VehicleSpawner.Initialize(Session.Vehicles, ConfigCatalog, Bootstrap.Catalog, Bootstrap.AudioController);

            VehicleMount = _systemsRoot.AddComponent<PlayerVehicleMountController>();
            VehicleMount.Initialize(
                Bootstrap.PlayerRig,
                Session.Vehicles,
                VehicleSpawner,
                Bootstrap.FocusState,
                Bootstrap.AudioController,
                followCam);

            TrafficManager = _systemsRoot.AddComponent<CityTrafficManager>();
            TrafficManager.Initialize(
                Bootstrap.Catalog,
                Bootstrap.PlayerRig != null ? Bootstrap.PlayerRig.transform : null,
                vehicleCountOverride: 6);

            PedestrianManager = _systemsRoot.AddComponent<CityPedestrianManager>();
            PedestrianManager.Initialize(
                Bootstrap.Catalog,
                Bootstrap.PlayerRig != null ? Bootstrap.PlayerRig.transform : null,
                countOverride: 8);

            WeaponCombat = _systemsRoot.AddComponent<WeaponCombatController>();
            WeaponCombat.Initialize(
                Session.Combat,
                Bootstrap.PlayerRig,
                Bootstrap.Catalog,
                Bootstrap.FocusState,
                Bootstrap.AudioController,
                followCam);

            RoadblockDirector = Bootstrap.RoadblockDirector ?? _systemsRoot.AddComponent<CityRoadblockDirector>();

            WantedDirector = _systemsRoot.AddComponent<WantedPursuitDirector>();
            WantedDirector.Initialize(
                Session.Combat,
                WeaponCombat,
                Bootstrap.PlayerRig,
                Bootstrap.Catalog,
                Bootstrap.AudioController,
                VehicleMount,
                RoadblockDirector);
            WantedDirector.RegisterCoverSpots(Bootstrap.CoverSpots);

            WeatherController = Bootstrap.WeatherController
                ?? DynamicWeatherLightingController.Instance
                ?? FindFirstObjectByType<DynamicWeatherLightingController>();
            if (WeatherController != null && ConfigCatalog != null)
            {
                ConfigCatalog.TryGetWeatherPreset(WeatherMode.ClearDusk, out var duskPreset);
                ConfigCatalog.TryGetWeatherPreset(WeatherMode.NeonRainyNight, out var nightPreset);
                WeatherController.ApplyWeatherPresets(duskPreset, nightPreset);
            }

            RoadblockDirector.Initialize(Bootstrap.Catalog, Bootstrap.AudioController, WantedDirector);

            EcologyDirector = _systemsRoot.AddComponent<CityEcologyDirector>();
            EcologyDirector.Initialize(
                PedestrianManager,
                TrafficManager,
                Session.CityAlert,
                RoadblockDirector,
                WantedDirector,
                basePedestrians: 8,
                baseTraffic: 6);
            EcologyDirector.BindWeaponCombat(WeaponCombat);
            EcologyDirector.BindVehicleMount(VehicleMount);
            EcologyDirector.SetPlayerTransform(Bootstrap.PlayerRig != null ? Bootstrap.PlayerRig.transform : null);
            SyncEcologyMonitoredVehicles();

            ContractOrchestrator = Bootstrap.ContractOrchestrator ?? _systemsRoot.AddComponent<ContractWorldOrchestrator>();
            ContractOrchestrator.Initialize(
                Session.Contracts,
                ConfigCatalog,
                Session.Combat,
                WantedDirector,
                Bootstrap.PlayerRig,
                Bootstrap.Catalog,
                Bootstrap.FocusState,
                Bootstrap.AudioController,
                RoadblockDirector,
                VehicleMount);

            SyncCityAlertToWorld(force: true);
            SyncWeatherFromSession(immediate: true);

            _worldTerminals.Clear();
            var spawnedTerminals = InteractableTerminalTrigger.SpawnDefaultWorldTerminals(
                _systemsRoot.transform,
                Bootstrap.Catalog,
                Bootstrap.PlayerRig != null ? Bootstrap.PlayerRig.transform : null,
                Bootstrap.FocusState,
                Bootstrap.AudioController);
            _worldTerminals.AddRange(spawnedTerminals);
        }

        private void InitializeUiSystems(UiScreenState initialScreenState)
        {
            UiController = UiStateMachineController.CreateOrAttach(
                Bootstrap.FocusState,
                Bootstrap.AudioController,
                initialScreenState,
                buildFallbackPanels: false);

            Transform canvasRoot = UiController.RootCanvas.transform;

            TacticalPanel = new GameObject("Panel_TacticalMapContracts", typeof(RectTransform))
                .AddComponent<TacticalMapContractPanel>();
            TacticalPanel.Initialize(canvasRoot, Session, UiController);
            UiController.RegisterPanel(TacticalPanel);

            GaragePanel = new GameObject("Panel_GarageImpound", typeof(RectTransform))
                .AddComponent<GarageImpoundPanel>();
            GaragePanel.Initialize(canvasRoot, Session, UiController);
            UiController.RegisterPanel(GaragePanel);

            ArmoryPanel = new GameObject("Panel_ArmoryLoadout", typeof(RectTransform))
                .AddComponent<ArmoryLoadoutPanel>();
            ArmoryPanel.Initialize(canvasRoot, Session, UiController);
            UiController.RegisterPanel(ArmoryPanel);

            BankPanel = new GameObject("Panel_BankLaunder", typeof(RectTransform))
                .AddComponent<BankLaunderPanel>();
            BankPanel.Initialize(canvasRoot, Session, UiController);
            UiController.RegisterPanel(BankPanel);

            F9Panel = new GameObject("Panel_F9AuditInspector", typeof(RectTransform))
                .AddComponent<F9AuditInspectorPanel>();
            F9Panel.Initialize(canvasRoot, Session, UiController);

            // This coordinator supplies the full snapshot. Only the radar needs a world
            // reference; polling the session in HUD.Update would replay the previous hints.
            UiController.GameplayHud?.BindRuntimeContext(null, Bootstrap.WorldResult);
            if (Session != null)
            {
                UiController.SyncWeatherVisuals(Session.GetWeatherLightingState().Mode);
            }
        }

        private void WireCrossSystemEvents()
        {
            InteractableTerminalTrigger.OnAnyTerminalOpened += HandleWorldTerminalOpened;

            if (UiController != null)
            {
                if (UiController.MainMenu != null)
                {
                    UiController.MainMenu.OnNewGameRequested += StartNewGame;
                    UiController.MainMenu.OnLoadSlotRequested += HandleLoadSlotRequested;
                    UiController.MainMenu.OnDeleteSlotRequested += DeleteSlot;
                }
                if (UiController.PauseMenu != null)
                {
                    UiController.PauseMenu.OnSaveSlotRequested += HandleSaveSlotRequested;
                    UiController.PauseMenu.OnLoadSlotRequested += HandleLoadSlotRequested;
                }
                UiController.OnScreenStateChanged += HandleScreenStateChanged;
                UiController.OnAuditOverlayToggled += HandleAuditOverlayToggled;
                UiController.OnWeatherModeChanged += HandleWeatherModeChangedFromUi;
            }

            if (TacticalPanel != null)
            {
                TacticalPanel.OnContractAccepted += HandleContractAcceptedFromUi;
                TacticalPanel.OnContractExecutionStarted += HandleContractExecutionStartedFromUi;
                TacticalPanel.OnContractAborted += HandleContractAbortedFromUi;
                TacticalPanel.OnContractFailed += HandleContractAbortedFromUi;
                TacticalPanel.OnShadowTrailChoiceSelected += HandleShadowTrailChoiceSelectedFromUi;
            }

            if (VehicleMount != null)
            {
                VehicleMount.OnMountStateChanged += HandleVehicleMountStateChanged;
                VehicleMount.OnVehicleSignatureChanged += HandleVehicleSignatureChanged;
            }

            if (WeaponCombat != null)
            {
                WeaponCombat.OnPlayerDefeated += HandlePlayerDefeated;
                WeaponCombat.OnPlayerRespawned += HandlePlayerRespawned;
                WeaponCombat.ShotAccepted += HandleShotAccepted;
                WeaponCombat.HitConfirmed += HandleHitConfirmed;
            }

            if (WantedDirector != null)
            {
                WantedDirector.OnWantedLevelChanged += HandleWantedLevelChanged;
            }

            if (GaragePanel != null)
            {
                GaragePanel.OnVehiclePurchased += _ => SyncVehiclesAndRefresh();
                GaragePanel.OnVehicleRepaired += _ => SyncVehiclesAndRefresh();
                GaragePanel.OnVehicleRedeemed += _ => SyncVehiclesAndRefresh();
                GaragePanel.OnVehicleUpgraded += _ => SyncVehiclesAndRefresh();
                GaragePanel.OnVehicleDeployed += HandleVehicleDeployedFromUi;
                GaragePanel.OnVehicleParked += _ => SyncVehiclesAndRefresh();
                GaragePanel.OnSafehouseRestWeatherSwitched += HandleSafehouseRestWeatherSwitched;
            }

            if (ArmoryPanel != null)
            {
                ArmoryPanel.OnWeaponEquipped += HandleWeaponEquippedFromUi;
                ArmoryPanel.OnItemPurchased += (_, __) => RefreshAllPanels();
            }

            if (BankPanel != null)
            {
                BankPanel.OnTransferCompleted += _ => RefreshAllPanels();
                BankPanel.OnLaunderCompleted += _ => RefreshAllPanels();
            }

            if (ContractOrchestrator != null)
            {
                ContractOrchestrator.OnContractWorldStageUpdated += (_, __) => RefreshAllPanels();
                ContractOrchestrator.OnContractWorldEnded += (_, __) => RefreshAllPanels();
            }
        }

        private void HandleSaveSlotRequested(int slotIndex) => SaveToSlot(slotIndex);
        private void HandleLoadSlotRequested(int slotIndex) => LoadFromSlot(slotIndex);

        private void HandleWeatherModeChangedFromUi(WeatherMode mode)
        {
            if (Session != null && Session.GetWeatherLightingState().Mode != mode)
            {
                Session.SetWeatherLightingState(mode, reason: "UiWeatherSwitch");
            }
            F9Panel?.Refresh();
            SyncHudSnapshot();
        }

        private void HandleSafehouseRestWeatherSwitched(WeatherMode mode)
        {
            UiController?.SyncWeatherVisuals(mode);
            F9Panel?.Refresh();
            SyncHudSnapshot();
        }

        private void HandleWantedLevelChanged(int oldLevel, int newLevel, string reason)
        {
            if (Session == null) return;

            if (newLevel <= 0 && oldLevel > 0)
            {
                _suppressAmbientPatrolAfterClear = true;
                WantedDirector?.ApplyCityAlert(CityAlertLevel.Low, 1.0f);
                RefreshAllPanels();
                return;
            }

            if (newLevel <= oldLevel) return;

            bool wasSuppressed = _suppressAmbientPatrolAfterClear;
            _suppressAmbientPatrolAfterClear = false;
            _wantedCrimeSeq++;
            int weight = Math.Max(1, newLevel - oldLevel);
            Session.RecordCrimeEvent(weight, newLevel, $"coord_wanted_{_wantedCrimeSeq}_{newLevel}");
            SyncCityAlertToWorld(force: false);
            if (wasSuppressed && WantedDirector != null)
            {
                var alertState = Session.GetCityAlertState();
                if (alertState != null)
                {
                    WantedDirector.ApplyCityAlert(alertState.Level, (float)alertState.PatrolDensityMultiplier);
                }
            }
            RefreshAllPanels();
        }

        public void SyncCityAlertToWorld(bool force = false)
        {
            if (Session == null) return;

            var alertState = Session.GetCityAlertState();
            if (alertState == null) return;

            bool heistOwnsRoadblocks = ContractOrchestrator != null
                && ContractOrchestrator.IsGarageHeistActive
                && ContractOrchestrator.CurrentGarageHeistStage == GarageHeistStage.BreakoutRoadblock;

            if (force || alertState.Level != _lastSyncedAlertLevel || alertState.RoadblockCount != _lastSyncedRoadblockCount)
            {
                _suppressAmbientPatrolAfterClear = false;
                _lastSyncedAlertLevel = alertState.Level;
                _lastSyncedRoadblockCount = alertState.RoadblockCount;
                EcologyDirector?.ApplyAlertState(alertState, immediate: force);
                if (RoadblockDirector != null && (!heistOwnsRoadblocks || force))
                {
                    RoadblockDirector.ApplyAlertState(alertState);
                }
            }
        }

        public void SyncWeatherFromSession(bool immediate = false)
        {
            if (Session == null) return;
            WeatherMode mode = Session.GetWeatherLightingState().Mode;
            // Reapplying settled weather restarts GI and all three reflection probes.
            if (WeatherController != null && (!WeatherController.ActiveSkyboxMaterial ||
                RenderSettings.skybox != WeatherController.ActiveSkyboxMaterial ||
                WeatherController.IsTransitioning || WeatherController.CurrentMode != mode))
            {
                if (immediate)
                {
                    WeatherController.SetWeather(mode, transitionDurationSeconds: 0f, immediate: true);
                }
                else
                {
                    WeatherController.SetWeather(mode);
                }
            }
            UiController?.SyncWeatherVisuals(mode);
        }

        private void HandleShotAccepted()
        {
            if (!UiController.IsGameplayInputEnabled || VehicleMount.IsMounted) return;
            bool melee = WeaponCombat.LastFireResult.IsMeleeAttack;
            if (!melee) _onboarding.RecordShot();
            UiController.GameplayHud.ShowAttackFeedback(melee ? "攻击" : "开火", false);
        }

        private void HandleHitConfirmed()
        {
            if (UiController.IsGameplayInputEnabled && !VehicleMount.IsMounted)
            {
                UiController.GameplayHud.ShowAttackFeedback("命中", true);
                TraceStage("命中");
            }
        }

        private void HandleScreenStateChanged(UiScreenState prev, UiScreenState next)
        {
            TraceStage($"{prev} -> {next}");
            if (next == UiScreenState.GameplayHud)
            {
                SyncHudSnapshot();
                return;
            }
            if (next == UiScreenState.PauseMenu || next == UiScreenState.MainMenu)
            {
                RefreshSaveSlotViews();
            }
        }

        private void HandleAuditOverlayToggled(bool visible)
        {
            if (UiController.CurrentState == UiScreenState.GameplayHud) SyncHudSnapshot();
        }

        private void HandleWorldTerminalOpened(TerminalOpenRequest req)
        {
            if (UiController == null) return;
            UiScreenState target = MapTerminalToScreen(req.Kind);
            UiController.TransitionTo(target);
        }

        private void HandleContractAcceptedFromUi(ContractOperationResult res)
        {
            if (res == null || !res.Ok || res.Contract == null || ContractOrchestrator == null) return;
            if (res.IsIdempotentReplay && ContractOrchestrator.HasActiveWorldContract) return;

            // Reuse the exact idempotency key from TacticalMapContractPanel so no duplicate charge occurs
            string key = TacticalPanel != null && !string.IsNullOrEmpty(TacticalPanel.LastIdempotencyKey)
                ? TacticalPanel.LastIdempotencyKey
                : $"coord_accept_{res.Contract.RunId}";

            ContractOrchestrator.AcceptAndSpawnContract(
                res.Contract.ContractId,
                res.Contract.DepositAccount,
                key,
                res.Contract.InvolvedVehicleId);

            RefreshAllPanels();
        }

        private void HandleContractExecutionStartedFromUi(ContractOperationResult res)
        {
            RefreshAllPanels();
        }

        private void HandleContractAbortedFromUi(ContractOperationResult res)
        {
            ContractOrchestrator?.CleanupAllWorldContractObjects();
            VehicleSpawner?.SyncWithRegistry();
            RefreshAllPanels();
        }

        private void HandleShadowTrailChoiceSelectedFromUi(ContractOperationResult res)
        {
            RefreshAllPanels();
        }

        private void HandleVehicleMountStateChanged(bool isMounted, RealisticVehicleController vehicle)
        {
            if (vehicle != null)
            {
                EcologyDirector?.RegisterMonitoredVehicle(vehicle);
            }
            WantedDirector?.BindVehicleMountController(VehicleMount);
            SyncHudSnapshot();
        }

        private void HandleVehicleSignatureChanged(string prevSignature, string nextSignature, RealisticVehicleController vehicle)
        {
            if (vehicle != null)
            {
                EcologyDirector?.RegisterMonitoredVehicle(vehicle);
            }
            WantedDirector?.BindVehicleMountController(VehicleMount);
            SyncHudSnapshot();
        }

        private void SyncEcologyMonitoredVehicles()
        {
            if (EcologyDirector == null || VehicleSpawner == null) return;
            foreach (var vehicle in VehicleSpawner.GetAllSpawnedVehicles())
            {
                if (vehicle != null)
                {
                    EcologyDirector.RegisterMonitoredVehicle(vehicle);
                }
            }
        }

        private void HandlePlayerDefeated(DamageAppliedResult damageResult, Vector3 sourcePosition, string sourceName)
        {
            SettlePlayerDefeatAndRespawn();
        }

        private void HandlePlayerRespawned()
        {
            if (_isSettlingPlayerDefeat) return;
            VehicleSpawner?.SyncWithRegistry();
            UiController?.TransitionTo(UiScreenState.GameplayHud, force: true);
            RefreshAllPanels();
        }

        public void SettlePlayerDefeatAndRespawn()
        {
            if (_isSettlingPlayerDefeat || Session == null) return;

            _isSettlingPlayerDefeat = true;
            try
            {
                Vector3 safehousePos = ResolveSafehouseRespawnPosition();
                if (WeaponCombat != null)
                {
                    WeaponCombat.ExecuteDefeatSettlementAndRespawn(safehousePos);
                }
                else
                {
                    if (VehicleMount != null && VehicleMount.IsMounted)
                    {
                        VehicleMount.DismountCurrentVehicle();
                    }

                    if (ContractOrchestrator != null && ContractOrchestrator.HasActiveWorldContract)
                    {
                        ContractOrchestrator.FailActiveContract("PlayerDefeated", involvedVehiclePenalty: VehicleState.PoliceImpounded);
                    }
                    else if (Session.Contracts.HasActiveContract)
                    {
                        var active = Session.Contracts.ActiveContract;
                        Session.Contracts.AbortOrFailContract(
                            active.ContractId,
                            "PlayerDefeated",
                            $"coord_defeat_fail_{active.RunId}",
                            isAbort: false,
                            involvedVehiclePenaltyState: VehicleState.PoliceImpounded);
                    }

                    if (WantedDirector != null)
                    {
                        WantedDirector.ForceClearWanted("PlayerDefeatedRespawn");
                    }
                    else
                    {
                        Session.Combat.ClearWanted("PlayerDefeatedRespawn");
                    }

                    if (Bootstrap?.PlayerRig != null)
                    {
                        var rig = Bootstrap.PlayerRig;
                        if (rig.Controller != null) rig.Controller.enabled = false;
                        rig.transform.position = safehousePos;
                        rig.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                        if (rig.CharacterVisualRoot != null) rig.CharacterVisualRoot.gameObject.SetActive(true);
                        if (rig.Controller != null) rig.Controller.enabled = true;
                        rig.enabled = true;
                        rig.SetCameraAngles(180f, 14f);
                    }

                    Session.Combat.SetHealth(Session.Combat.MaxHealth);
                }

                VehicleSpawner?.SyncWithRegistry();
                UiController?.TransitionTo(UiScreenState.GameplayHud, force: true);
                PlayerDefeatRecoveryCount++;
                RefreshAllPanels();
            }
            finally
            {
                _isSettlingPlayerDefeat = false;
            }
        }

        private Vector3 ResolveSafehouseRespawnPosition()
        {
            Vector3 basePos = new Vector3(34f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -30f);
            if (Bootstrap?.WorldResult?.DistrictAnchors != null &&
                Bootstrap.WorldResult.DistrictAnchors.TryGetValue(NeonDistrictWorldBuilder.AnchorSafehouse, out var anchor) &&
                anchor != null)
            {
                basePos = anchor.position;
            }

            if (Physics.Raycast(basePos + Vector3.up * 3f, Vector3.down, out var hit, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                basePos.y = hit.point.y + 0.06f;
            }
            return basePos;
        }

        private void HandleVehicleDeployedFromUi(string vehicleId)
        {
            if (VehicleSpawner == null) return;
            VehicleSpawner.SyncWithRegistry();
            if (VehicleSpawner.TryGetSpawnedVehicle(vehicleId, out var ctrl) && ctrl != null)
            {
                // Keep the first car in sight and clear of the traffic lanes at x = ±4.
                var point = new Vector3(4f, 0.06f, -26f);
                var spawn = Bootstrap.WorldResult.PlayerSpawnPoint;
                var pickup = spawn + new Vector3(1.5f, 0.01f, 5f);
                if (Vector3.Distance(Bootstrap.PlayerRig.transform.position, spawn) < 2f &&
                    !Physics.CheckBox(pickup + Vector3.up, new Vector3(1.3f, 0.9f, 2.5f),
                        Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    point = pickup;
                ctrl.TeleportAndReset(point, 0f);
                ctrl.SyncFromRegistry();
            }
            RefreshAllPanels();
            SyncEcologyMonitoredVehicles();
        }

        private void HandleWeaponEquippedFromUi(string weaponId)
        {
            WeaponCombat?.SwitchWeaponById(weaponId);
            RefreshAllPanels();
        }

        private void SyncVehiclesAndRefresh()
        {
            VehicleSpawner?.SyncWithRegistry();
            SyncEcologyMonitoredVehicles();
            RefreshAllPanels();
        }

        private void ResetTransientWorldActors()
        {
            _suppressAmbientPatrolAfterClear = false;
            if (VehicleMount != null && VehicleMount.IsMounted)
            {
                VehicleMount.DismountCurrentVehicle();
            }
            WantedDirector?.ClearAllPursuitUnits();
            ContractOrchestrator?.CleanupAllWorldContractObjects();
        }

        private void RebindAllSystemsToSession(bool newSession, float? restoredContractRemainingSeconds = null)
        {
            Camera followCam = Bootstrap.PlayerRig != null && Bootstrap.PlayerRig.FollowCamera != null
                ? Bootstrap.PlayerRig.FollowCamera
                : Camera.main;

            VehicleSpawner?.Initialize(Session.Vehicles, ConfigCatalog, Bootstrap.Catalog, Bootstrap.AudioController,
                hideStaticShowroomPlaceholders: false);
            VehicleMount?.Initialize(
                Bootstrap.PlayerRig,
                Session.Vehicles,
                VehicleSpawner,
                Bootstrap.FocusState,
                Bootstrap.AudioController,
                followCam);
            WeaponCombat?.Initialize(
                Session.Combat,
                Bootstrap.PlayerRig,
                Bootstrap.Catalog,
                Bootstrap.FocusState,
                Bootstrap.AudioController,
                followCam);
            WantedDirector?.Initialize(
                Session.Combat,
                WeaponCombat,
                Bootstrap.PlayerRig,
                Bootstrap.Catalog,
                Bootstrap.AudioController,
                VehicleMount,
                RoadblockDirector);
            WantedDirector?.RegisterCoverSpots(Bootstrap.CoverSpots);
            RoadblockDirector?.Initialize(Bootstrap.Catalog, Bootstrap.AudioController, WantedDirector);
            EcologyDirector?.BindAlertService(Session.CityAlert, syncImmediately: false);
            EcologyDirector?.BindWeaponCombat(WeaponCombat);
            EcologyDirector?.BindVehicleMount(VehicleMount);
            EcologyDirector?.SetPlayerTransform(Bootstrap.PlayerRig != null ? Bootstrap.PlayerRig.transform : null);
            SyncEcologyMonitoredVehicles();
            ContractOrchestrator?.Initialize(
                Session.Contracts,
                ConfigCatalog,
                Session.Combat,
                WantedDirector,
                Bootstrap.PlayerRig,
                Bootstrap.Catalog,
                Bootstrap.FocusState,
                Bootstrap.AudioController,
                RoadblockDirector,
                VehicleMount);

            if (ContractOrchestrator != null && ContractOrchestrator.HasActiveWorldContract)
            {
                if (restoredContractRemainingSeconds.HasValue && restoredContractRemainingSeconds.Value > 0f)
                {
                    ContractOrchestrator.RestoreWorldStateFromActiveContract(restoredContractRemainingSeconds.Value);
                }
                else if (ContractOrchestrator.CurrentObjective == null || ContractOrchestrator.RemainingTimeSeconds <= 0f)
                {
                    ContractOrchestrator.RestoreWorldStateFromActiveContract(null);
                }
            }

            // Loading restores the same session in place. Its catalog rows and callbacks remain valid.
            if (newSession)
            {
                TacticalPanel?.BindSession(Session);
                GaragePanel?.BindSession(Session);
                ArmoryPanel?.BindSession(Session);
                F9Panel?.BindSession(Session);
            }
            else
            {
                TacticalPanel?.Refresh();
                GaragePanel?.Refresh();
                ArmoryPanel?.Refresh();
            }
            if (newSession || BankPanel?.CurrentPage != 0) BankPanel?.BindSession(Session);
            else BankPanel?.Refresh();

            SyncCityAlertToWorld(force: true);
            SyncWeatherFromSession(immediate: true);

            OnSessionRebound?.Invoke(Session);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && VehicleMount != null && VehicleMount.CurrentVehicle != null)
                VehicleMount.CurrentVehicle.ClearInputs();
        }

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        private void TraceStage(string stage)
        {
            Debug.Log($"[续玩] {stage} 帧={Time.frameCount} 实时={Time.realtimeSinceStartupAsDouble:F3}s " +
                $"时间倍率={Time.timeScale} 输入={UiController?.IsGameplayInputEnabled} " +
                $"归属={VehicleMount?.ActiveInputOwner} 车速={VehicleMount?.CurrentVehicle?.DisplaySpeedKph:F1}");
        }

        private void Update()
        {
            if (!_initialized || Session == null || UiController == null) return;
            SyncCityAlertToWorld(force: false);
        }

        // Input owners resolve focus, interaction and combat in Update before the HUD reads them.
        private void LateUpdate()
        {
            if (_initialized && UiController && UiController.CurrentState == UiScreenState.GameplayHud)
                SyncHudSnapshot(observeInput: true);
        }

        private void SyncHudSnapshot(bool observeInput = false)
        {
            if (UiController == null || UiController.GameplayHud == null || Session == null) return;

            var combat = Session.Combat;
            var ledger = Session.Ledger;
            var activeWpn = combat.ActiveWeapon;

            _hudSnapshot.Health = combat.Health;
            _hudSnapshot.MaxHealth = combat.MaxHealth;
            _hudSnapshot.Armor = combat.Armor;
            _hudSnapshot.MaxArmor = combat.MaxArmor;

            _hudSnapshot.WeaponName = activeWpn != null ? activeWpn.DisplayName : "未装备武器";
            _hudSnapshot.MagazineAmmo = activeWpn != null ? activeWpn.MagazineAmmo : 0;
            _hudSnapshot.MagazineCapacity = activeWpn != null ? activeWpn.MagazineSize : 0;
            _hudSnapshot.ReserveAmmo = activeWpn != null ? activeWpn.ReserveAmmo : 0;
            _hudSnapshot.IsReloading = WeaponCombat != null && WeaponCombat.IsReloading;

            _hudSnapshot.WantedStars = combat.WantedLevel;
            _hudSnapshot.WantedDecayRemainingSeconds = (float)combat.WantedCooldownRemaining;
            _hudSnapshot.WantedDecayTotalSeconds = Mathf.Max(1f, ConfigCatalog.Data.Limits.WantedDecaySecondsPerStar);
            _hudSnapshot.PoliceLineOfSight = WantedDirector != null && WantedDirector.IsPlayerInPoliceSight;

            _hudSnapshot.Cash = ledger.Cash;
            _hudSnapshot.Bank = ledger.Bank;
            _hudSnapshot.Dirty = ledger.Dirty;
            _hudSnapshot.Escrow = ledger.Escrow;

            var activeContract = Session.Contracts.ActiveContract;
            _hudSnapshot.HasActiveContract = activeContract != null;
            bool isShadowTrail = ContractOrchestrator != null && ContractOrchestrator.IsShadowTrailActive;
            ShadowTrailWorldSnapshot shadowTrail = isShadowTrail
                ? ContractOrchestrator.GetShadowTrailSnapshot()
                : default;

            if (activeContract != null)
            {
                bool isGarageHeist = activeContract.GarageHeistStage != GarageHeistStage.None ||
                    string.Equals(activeContract.ContractId, ContractStateMachine.GarageHeistContractId, StringComparison.Ordinal);
                bool isShadowContract = isShadowTrail ||
                    string.Equals(activeContract.ContractId, ContractStateMachine.ShadowTrailContractId, StringComparison.OrdinalIgnoreCase);
                _hudSnapshot.IsGarageHeistActive = isGarageHeist;
                _hudSnapshot.GarageHeistStage = activeContract.GarageHeistStage;
                _hudSnapshot.ContractTitle = activeContract.Title;
                _hudSnapshot.ContractStageLabel = isGarageHeist
                    ? FormatGarageHeistStage(activeContract.GarageHeistStage)
                    : (isShadowContract
                        ? FormatShadowTrailStage(activeContract.ShadowTrailStage)
                        : FormatContractStage(activeContract.Stage));
                _hudSnapshot.ContractObjective = ContractOrchestrator != null && ContractOrchestrator.CurrentObjective != null
                    ? ContractOrchestrator.CurrentObjective.LabelZh
                    : (isShadowTrail && !string.IsNullOrEmpty(shadowTrail.StatusMessageZh)
                        ? shadowTrail.StatusMessageZh
                        : (ContractOrchestrator != null ? ContractOrchestrator.LastStatusMessage : string.Empty));
                _hudSnapshot.ContractRemainingSeconds = ContractOrchestrator != null ? ContractOrchestrator.RemainingTimeSeconds : 0f;
            }
            else
            {
                _hudSnapshot.IsGarageHeistActive = false;
                _hudSnapshot.GarageHeistStage = GarageHeistStage.None;
                _hudSnapshot.ContractTitle = string.Empty;
                _hudSnapshot.ContractStageLabel = string.Empty;
                _hudSnapshot.ContractObjective = string.Empty;
                _hudSnapshot.ContractRemainingSeconds = 0f;
            }

            if (shadowTrail.IsActive)
            {
                _hudSnapshot.IsShadowTrailActive = true;
                _hudSnapshot.ShadowTrailStage = shadowTrail.Stage;
                _hudSnapshot.ShadowTrailTargetBehavior = shadowTrail.TargetBehavior;
                _hudSnapshot.ShadowTrailDistanceMeters = shadowTrail.DistanceToTargetMeters;
                _hudSnapshot.ShadowTrailSuspicionNormalized = shadowTrail.SuspicionNormalized;
                _hudSnapshot.ShadowTrailLostContactRemainingSeconds = Mathf.Max(0f, shadowTrail.LostContactLimitSeconds - shadowTrail.LostContactTimer);
                _hudSnapshot.ShadowTrailInvestigationProgress = shadowTrail.InvestigationProgress;
                _hudSnapshot.ShadowTrailTooCloseWarning = shadowTrail.IsTooCloseWarning;
                _hudSnapshot.ShadowTrailTooFarWarning = shadowTrail.IsTooFarWarning;
                _hudSnapshot.ShadowTrailCanRetry = shadowTrail.CanRetryTailing;
                _hudSnapshot.ShadowTrailStatusHint = shadowTrail.StatusMessageZh ?? string.Empty;
            }
            else
            {
                _hudSnapshot.IsShadowTrailActive = false;
                _hudSnapshot.ShadowTrailStage = ShadowTrailStage.Available;
                _hudSnapshot.ShadowTrailTargetBehavior = ShadowTrailTargetBehavior.Normal;
                _hudSnapshot.ShadowTrailDistanceMeters = 0f;
                _hudSnapshot.ShadowTrailSuspicionNormalized = 0f;
                _hudSnapshot.ShadowTrailLostContactRemainingSeconds = 0f;
                _hudSnapshot.ShadowTrailInvestigationProgress = 0f;
                _hudSnapshot.ShadowTrailTooCloseWarning = false;
                _hudSnapshot.ShadowTrailTooFarWarning = false;
                _hudSnapshot.ShadowTrailCanRetry = false;
                _hudSnapshot.ShadowTrailStatusHint = string.Empty;
            }

            var alertState = Session.GetCityAlertState();
            if (alertState != null)
            {
                _hudSnapshot.CityAlertLevel = alertState.Level;
                _hudSnapshot.CityAlertDisplayName = alertState.DisplayName;
                _hudSnapshot.BlackMarketFeeSurcharge = alertState.BlackMarketFeeSurcharge;
                _hudSnapshot.RoadblockCount = RoadblockDirector != null
                    ? Math.Max(alertState.RoadblockCount, RoadblockDirector.ActiveRoadblockCount)
                    : alertState.RoadblockCount;
            }
            _hudSnapshot.EffectiveBlackMarketFeeRate = Session.GetEffectiveBlackMarketFeeRate("safehouse_terminal");

            var weatherState = Session.GetWeatherLightingState();
            if (weatherState != null)
            {
                _hudSnapshot.CurrentWeatherMode = weatherState.Mode;
                _hudSnapshot.WeatherDisplayName = FormatWeatherMode(weatherState.Mode);
            }

            bool isDriving = VehicleMount != null && VehicleMount.IsMounted;
            if (isDriving != _hudSnapshot.IsDriving) TraceStage(isDriving ? "上车" : "下车");
            _hudSnapshot.IsDriving = isDriving;
            var dash = isDriving ? VehicleMount.CurrentDashboard : default;
            _hudSnapshot.SpeedKmh = dash.SpeedKmh;
            if (isDriving)
            {
                _hudSnapshot.VehicleName = dash.DisplayName;
                _hudSnapshot.NitroNormalized = dash.NitroNormalized;
                _hudSnapshot.VehicleDurabilityNormalized = dash.DurabilityNormalized;
                _hudSnapshot.VehicleStatusLabel = GarageImpoundPanel.FormatState(dash.State);
            }

            if (Bootstrap != null && Bootstrap.PlayerRig != null)
            {
                _hudSnapshot.PlayerWorldPosition = Bootstrap.PlayerRig.transform.position;
                _hudSnapshot.PlayerYawDegrees = Bootstrap.PlayerRig.FollowCamera != null
                    ? Bootstrap.PlayerRig.FollowCamera.transform.eulerAngles.y
                    : Bootstrap.PlayerRig.transform.eulerAngles.y;
            }

            _hudSnapshot.WaypointWorldPosition = ContractOrchestrator != null && ContractOrchestrator.CurrentObjective != null
                ? ContractOrchestrator.CurrentObjective.WorldPosition
                : (shadowTrail.IsActive && shadowTrail.HasTargetVehicle
                    ? shadowTrail.TargetPosition
                    : (Vector3?)null);

            PursuitSnapshot pursuit = WantedDirector != null ? WantedDirector.GetPursuitSnapshot() : null;
            PopulatePursuitAndNavigationSnapshot(_hudSnapshot, pursuit);

            BuildRadarBlips(_hudSnapshot.Blips, pursuit, shadowTrail);
            _hudSnapshot.ContextPromptKey = _hudSnapshot.ContextPromptAction = string.Empty;
            var hints = GameplayHintState.Compose(isDriving, false, false, dash.SpeedKmh, null, null);
            var player = Bootstrap.PlayerRig;
            // Show the current controls on entry even while the closing click is consumed.
            bool gameplayVisible = UiController.CurrentState == UiScreenState.GameplayHud && !UiController.IsAuditOverlayVisible;
            if (gameplayVisible && combat.IsAlive && player && (isDriving || player.isActiveAndEnabled))
            {
                bool inputEnabled = observeInput && UiController.IsGameplayInputEnabled;
                bool canEnter = ResolveContextPrompt(isDriving, out _hudSnapshot.ContextPromptKey, out _hudSnapshot.ContextPromptAction);
                if (isDriving)
                    hints = _onboarding.Driving(dash.SpeedKmh, dash.NitroCurrent > 0.5f, inputEnabled);
                else
                {
                    string guide = _onboarding.NeedsVehicleGuide && string.IsNullOrEmpty(_hudSnapshot.ContextPromptAction)
                        ? GetVehicleGuide() : string.Empty;
                    bool armed = WeaponCombat && WeaponCombat.isActiveAndEnabled && activeWpn != null;
                    hints = _onboarding.OnFoot(player, inputEnabled, canEnter, guide, armed ? activeWpn : null,
                        inputEnabled && armed && !activeWpn.IsMelee && WeaponCombat.IsAiming, _hudSnapshot.IsReloading);
                }
            }

            UiController.GameplayHud.ApplySnapshot(_hudSnapshot, hints);
        }

        private void PopulatePursuitAndNavigationSnapshot(HudSnapshot snapshot, PursuitSnapshot pursuit)
        {
            snapshot.DiscoveredPolicePositions ??= new List<Vector3>();
            snapshot.DiscoveredPolicePositions.Clear();
            snapshot.RoadblockPositions ??= new List<Vector3>();
            snapshot.RoadblockPositions.Clear();
            snapshot.NavigationPathWorldPoints ??= new List<Vector3>();
            snapshot.NavigationPathWorldPoints.Clear();

            if (pursuit != null)
            {
                if (pursuit.DiscoveredPoliceUnits != null)
                {
                    for (int i = 0; i < pursuit.DiscoveredPoliceUnits.Count; i++)
                    {
                        snapshot.DiscoveredPolicePositions.Add(pursuit.DiscoveredPoliceUnits[i].Position);
                    }
                }

                if (pursuit.ActiveRoadblockPositions != null && pursuit.ActiveRoadblockPositions.Count > 0)
                {
                    snapshot.RoadblockPositions.AddRange(pursuit.ActiveRoadblockPositions);
                }

                snapshot.HasPoliceSearchZone = pursuit.PursuitPhase == PursuitPhase.AreaSearch && pursuit.SearchRadius > 0.5f;
                snapshot.PoliceSearchCenter = pursuit.LastKnownPlayerPos;
                snapshot.PoliceSearchRadius = pursuit.SearchRadius;
                snapshot.PoliceSearchRemainingSeconds = pursuit.SearchRemainingTime;
                snapshot.PursuitPhaseLabel = FormatPursuitPhase(pursuit.PursuitPhase);
                snapshot.IsPlayerInCover = pursuit.IsPlayerInCover;
                snapshot.IsVehicleDisguised = WantedDirector != null && WantedDirector.IsVehicleDisguised;
                snapshot.LastEvadeMethod = pursuit.LastEvadeMethod ?? string.Empty;
            }
            else
            {
                snapshot.HasPoliceSearchZone = false;
                snapshot.PoliceSearchCenter = Vector3.zero;
                snapshot.PoliceSearchRadius = 0f;
                snapshot.PoliceSearchRemainingSeconds = 0f;
                snapshot.PursuitPhaseLabel = string.Empty;
                snapshot.IsPlayerInCover = false;
                snapshot.IsVehicleDisguised = false;
                snapshot.LastEvadeMethod = string.Empty;
            }

            if (snapshot.RoadblockPositions.Count == 0 && RoadblockDirector != null)
            {
                snapshot.RoadblockPositions.AddRange(RoadblockDirector.GetActiveRoadblockPositions());
            }

            if (snapshot.WaypointWorldPosition.HasValue)
            {
                Vector3 start = snapshot.PlayerWorldPosition;
                Vector3 goal = snapshot.WaypointWorldPosition.Value;
                snapshot.NavigationPathWorldPoints.Add(start);
                if (Mathf.Abs(goal.x - start.x) > 8f && Mathf.Abs(goal.z - start.z) > 8f)
                {
                    Vector3 corner = Mathf.Abs(start.x) < Mathf.Abs(start.z)
                        ? new Vector3(start.x, start.y, goal.z)
                        : new Vector3(goal.x, start.y, start.z);
                    snapshot.NavigationPathWorldPoints.Add(corner);
                }
                snapshot.NavigationPathWorldPoints.Add(goal);
            }
        }

        private void BuildRadarBlips(List<RadarBlipData> blips, PursuitSnapshot pursuit, ShadowTrailWorldSnapshot shadowTrail)
        {
            blips.Clear();

            if (Bootstrap?.WorldResult?.DistrictAnchors != null)
            {
                foreach (var kv in Bootstrap.WorldResult.DistrictAnchors)
                {
                    if (kv.Value == null) continue;
                    var kind = kv.Key == NeonDistrictWorldBuilder.AnchorSafehouse
                        ? RadarBlipKind.Safehouse
                        : RadarBlipKind.District;
                    blips.Add(new RadarBlipData(kind, kv.Key, kv.Value.position));
                }
            }

            if (pursuit != null && pursuit.DiscoveredPoliceUnits != null)
            {
                for (int i = 0; i < pursuit.DiscoveredPoliceUnits.Count; i++)
                {
                    var unit = pursuit.DiscoveredPoliceUnits[i];
                    blips.Add(new RadarBlipData(RadarBlipKind.Police, unit.UnitId, unit.Position));
                }
            }

            if (_hudSnapshot.RoadblockPositions != null)
            {
                for (int i = 0; i < _hudSnapshot.RoadblockPositions.Count; i++)
                {
                    blips.Add(new RadarBlipData(RadarBlipKind.Roadblock, "道路封锁", _hudSnapshot.RoadblockPositions[i]));
                }
            }

            if (shadowTrail.IsActive && shadowTrail.HasTargetVehicle)
            {
                blips.Add(new RadarBlipData(RadarBlipKind.ShadowTrailTarget, "暗线追踪目标", shadowTrail.TargetPosition));
            }

            if (ContractOrchestrator != null && ContractOrchestrator.CurrentObjective != null)
            {
                blips.Add(new RadarBlipData(
                    RadarBlipKind.ContractObjective,
                    ContractOrchestrator.CurrentObjective.LabelZh,
                    ContractOrchestrator.CurrentObjective.WorldPosition));
            }

            if (VehicleSpawner != null)
            {
                foreach (var v in VehicleSpawner.GetAllSpawnedVehicles())
                {
                    if (v != null && v.gameObject.activeInHierarchy)
                    {
                        blips.Add(new RadarBlipData(RadarBlipKind.Vehicle, v.DisplayName, v.transform.position));
                    }
                }
            }
        }

        private bool ResolveContextPrompt(bool isDriving, out string key, out string action)
        {
            key = "E";
            action = string.Empty;

            if (ContractOrchestrator != null && ContractOrchestrator.IsShadowTrailActive && ContractOrchestrator.ShadowTrailController != null)
            {
                if (ContractOrchestrator.ShadowTrailController.CanRetryTailing)
                {
                    key = "R";
                    action = "重试尾随追踪";
                    return false;
                }
                if (ContractOrchestrator.ShadowTrailController.IsChoicePending)
                {
                    key = "1 / 2";
                    action = "选择情报交付对象";
                    return false;
                }
            }
            if (isDriving)
            {
                action = "下车";
                return false;
            }

            var position = Bootstrap.PlayerRig.transform.position;
            var target = ContractOrchestrator.HeistTargetVehicle;
            if (ContractOrchestrator.IsGarageHeistActive && target && target.isActiveAndEnabled &&
                !target.IsPlayerControlled && target.CanBeDriven && Vector3.Distance(position, target.transform.position) <= 5.2f)
            {
                action = $"驾驶 {target.DisplayName}";
                return true;
            }
            if (ContractOrchestrator.CurrentObjective != null)
            {
                float dist = Vector3.Distance(position, ContractOrchestrator.CurrentObjective.WorldPosition);
                if (dist <= ContractOrchestrator.CurrentObjective.InteractRadius)
                {
                    key = ContractOrchestrator.CurrentStage == ContractStage.Preparation ? "E / F" : "E";
                    action = ContractOrchestrator.CurrentObjective.LabelZh;
                    return false;
                }
            }

            float closest = float.PositiveInfinity;
            foreach (var t in _worldTerminals)
            {
                if (!t || !t.isActiveAndEnabled || !t.IsPlayerInRange) continue;
                float distance = (position - t.transform.position).sqrMagnitude;
                if (distance >= closest) continue;
                closest = distance;
                action = $"打开{t.DisplayNameZh}";
            }
            if (action.Length != 0) return false;
            if (VehicleMount.TryGetEntryTarget(out var vehicle))
            {
                action = $"驾驶 {vehicle.DisplayName}";
                return true;
            }
            key = string.Empty;
            return false;
        }

        private string GetVehicleGuide()
        {
            var player = Bootstrap.PlayerRig;
            RealisticVehicleController nearest = null;
            string garage = "G 车库 · 购车后选定出库驾驶";
            float distance = float.PositiveInfinity;
            foreach (var vehicle in VehicleSpawner.GetAllSpawnedVehicles())
            {
                if (!vehicle || !vehicle.isActiveAndEnabled || vehicle.IsPlayerControlled) continue;
                if (!vehicle.CanBeDriven)
                {
                    garage = $"G 车库 · {GarageImpoundPanel.FormatState(vehicle.CurrentState)}";
                    continue;
                }
                if (vehicle.CurrentState == VehicleState.GarageParked)
                {
                    garage = "G 车库 · 选择车辆并出库驾驶";
                    continue;
                }
                float d = Vector3.Distance(player.transform.position, vehicle.transform.position);
                if (d > distance) continue;
                distance = d;
                nearest = vehicle;
            }
            if (nearest == null) return garage;

            Vector3 offset = player.FollowCamera.transform.InverseTransformDirection(
                nearest.transform.position - player.transform.position);
            string direction = Mathf.Abs(offset.x) > Mathf.Abs(offset.z)
                ? (offset.x > 0 ? "右侧" : "左侧") : (offset.z > 0 ? "前方" : "后方");
            return $"靠近{direction} {distance:F0} 米的{nearest.DisplayName}";
        }

        private static UiScreenState MapTerminalToScreen(TerminalKind kind)
        {
            switch (kind)
            {
                case TerminalKind.ContractBoard: return UiScreenState.TacticalMapAndContracts;
                case TerminalKind.GarageTerminal: return UiScreenState.GarageAndLoadout;
                case TerminalKind.ArmoryBench: return UiScreenState.BlackMarketAndFactions;
                case TerminalKind.LaunderTerminal:
                case TerminalKind.StreetAtm:
                default:
                    return UiScreenState.SafehouseTerminal;
            }
        }

        private static string FormatContractStage(ContractStage stage)
        {
            switch (stage)
            {
                case ContractStage.Preparation: return "准备/踩点";
                case ContractStage.Execution: return "现场执行";
                case ContractStage.Escape: return "逃逸撤离";
                case ContractStage.Settlement: return "结算销赃";
                default: return "待命";
            }
        }

        private static string FormatGarageHeistStage(GarageHeistStage stage)
        {
            switch (stage)
            {
                case GarageHeistStage.PowerSabotage: return "1. 断电/干扰安保";
                case GarageHeistStage.BreachRollerDoor: return "2. 破拆车库卷帘门";
                case GarageHeistStage.BreakoutRoadblock: return "3. 驾车冲破警方路障";
                case GarageHeistStage.SafehouseDelivery: return "4. 安全屋交车结算";
                case GarageHeistStage.Completed: return "已完成";
                case GarageHeistStage.Aborted: return "已放弃";
                case GarageHeistStage.Failed: return "目标载具损毁";
                default: return "待命";
            }
        }

        private static string FormatShadowTrailStage(ShadowTrailStage stage)
        {
            switch (stage)
            {
                case ShadowTrailStage.Accepted: return "1. 接近目标车辆";
                case ShadowTrailStage.Tailing: return "2. 驾车尾随追踪";
                case ShadowTrailStage.StealthInvestigate: return "3. 隐蔽调查取证";
                case ShadowTrailStage.IntelAcquired:
                case ShadowTrailStage.ChoicePending: return "4. 选择情报交付对象";
                case ShadowTrailStage.Extracting: return "5. 携带情报撤离结算";
                case ShadowTrailStage.Completed: return "已完成";
                case ShadowTrailStage.Failed: return "已失败";
                case ShadowTrailStage.Aborted: return "已放弃";
                default: return "待命";
            }
        }

        private static string FormatPursuitPhase(PursuitPhase phase)
        {
            switch (phase)
            {
                case PursuitPhase.VisualChase: return "视线追捕";
                case PursuitPhase.AreaSearch: return "区域搜索";
                case PursuitPhase.Evaded: return "已摆脱追捕";
                default: return string.Empty;
            }
        }

        private static string FormatWeatherMode(WeatherMode mode)
        {
            return mode == WeatherMode.NeonRainyNight ? "霓虹雨夜" : "晴朗黄昏";
        }

        private static string ResolveSaveDirectory(string explicitDirectory)
        {
            if (!string.IsNullOrWhiteSpace(explicitDirectory))
            {
                return explicitDirectory;
            }

            try
            {
                string dataParent = Directory.GetParent(Application.dataPath)?.FullName;
                if (!string.IsNullOrWhiteSpace(dataParent))
                {
                    return Path.Combine(dataParent, "Saves");
                }
            }
            catch
            {
                // Fallback to persistentDataPath
            }

            return Path.Combine(Application.persistentDataPath, "NeonDistrictSaves");
        }

        private void OnDestroy()
        {
            InteractableTerminalTrigger.OnAnyTerminalOpened -= HandleWorldTerminalOpened;

            if (UiController != null)
            {
                if (UiController.MainMenu != null)
                {
                    UiController.MainMenu.OnNewGameRequested -= StartNewGame;
                    UiController.MainMenu.OnLoadSlotRequested -= HandleLoadSlotRequested;
                    UiController.MainMenu.OnDeleteSlotRequested -= DeleteSlot;
                }
                if (UiController.PauseMenu != null)
                {
                    UiController.PauseMenu.OnSaveSlotRequested -= HandleSaveSlotRequested;
                    UiController.PauseMenu.OnLoadSlotRequested -= HandleLoadSlotRequested;
                }
                UiController.OnScreenStateChanged -= HandleScreenStateChanged;
                UiController.OnAuditOverlayToggled -= HandleAuditOverlayToggled;
                UiController.OnWeatherModeChanged -= HandleWeatherModeChangedFromUi;
            }

            if (TacticalPanel != null)
            {
                TacticalPanel.OnContractAccepted -= HandleContractAcceptedFromUi;
                TacticalPanel.OnContractExecutionStarted -= HandleContractExecutionStartedFromUi;
                TacticalPanel.OnContractAborted -= HandleContractAbortedFromUi;
                TacticalPanel.OnContractFailed -= HandleContractAbortedFromUi;
                TacticalPanel.OnShadowTrailChoiceSelected -= HandleShadowTrailChoiceSelectedFromUi;
            }

            if (VehicleMount != null)
            {
                VehicleMount.OnMountStateChanged -= HandleVehicleMountStateChanged;
                VehicleMount.OnVehicleSignatureChanged -= HandleVehicleSignatureChanged;
            }

            if (WeaponCombat != null)
            {
                WeaponCombat.OnPlayerDefeated -= HandlePlayerDefeated;
                WeaponCombat.OnPlayerRespawned -= HandlePlayerRespawned;
                WeaponCombat.ShotAccepted -= HandleShotAccepted;
                WeaponCombat.HitConfirmed -= HandleHitConfirmed;
            }

            if (WantedDirector != null)
            {
                WantedDirector.OnWantedLevelChanged -= HandleWantedLevelChanged;
            }

            if (GaragePanel != null)
            {
                GaragePanel.OnSafehouseRestWeatherSwitched -= HandleSafehouseRestWeatherSwitched;
            }

            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}
