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
using NeonDistrict.Core.Vehicles;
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
        private readonly HashSet<(Collider Vehicle, Collider Driver)> _ignoredDriverPairs =
            new HashSet<(Collider, Collider)>();
        private readonly List<Collider> _driverParts = new List<Collider>();
        private readonly List<Collider> _vehicleParts = new List<Collider>();
        private readonly Dictionary<Collider, PhysicsMaterial> _parkedMaterials =
            new Dictionary<Collider, PhysicsMaterial>();
        private PhysicsMaterial _drivingMaterial;
        private readonly List<InteractableTerminalTrigger> _worldTerminals = new List<InteractableTerminalTrigger>();
        private struct SavedContractTimerSnapshot
        {
            public string RunId;
            public string SnapshotSha256;
            public float RemainingSeconds;
        }

        private readonly Dictionary<int, SavedContractTimerSnapshot> _savedContractTimerBySlot =
            new Dictionary<int, SavedContractTimerSnapshot>();
        private readonly Dictionary<int, SavedContractTimerSnapshot> _savedContractTimerBackupBySlot =
            new Dictionary<int, SavedContractTimerSnapshot>();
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
        public int PlayerDefeatRecoveryCount { get; private set; }
        public string SaveDirectory => _saveDirectory;
        public NeonDistrictBootstrap Bootstrap { get; private set; }
        public ExternalConfigCatalog ConfigCatalog { get; private set; }
        public GameDomainSession Session { get; private set; }

        public VehicleWorldSpawner VehicleSpawner { get; private set; }
        public PlayerVehicleMountController VehicleMount { get; private set; }
        public CityTrafficManager TrafficManager { get; private set; }
        public CityPedestrianManager PedestrianManager { get; private set; }
        public WeaponCombatController WeaponCombat { get; private set; }
        public WantedPursuitDirector WantedDirector { get; private set; }
        public CityRoadblockDirector RoadblockDirector { get; private set; }
        public DynamicWeatherLightingController WeatherController { get; private set; }
        public ContractWorldOrchestrator ContractOrchestrator { get; private set; }
        public IReadOnlyList<InteractableTerminalTrigger> WorldTerminals => _worldTerminals;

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

            if (IsRunningAutomatedTests())
            {
                return;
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
            if (Application.isBatchMode) return true;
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
            if (!string.Equals(activeScene.name, NeonDistrictBootstrap.TargetSceneName, StringComparison.OrdinalIgnoreCase))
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
            var existing = Instance != null ? Instance : FindFirstObjectByType<GameRuntimeCoordinator>();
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
            if (Instance != null && Instance != this) return;
            Instance = this;
            if (_initialized)
            {
                return;
            }

            Bootstrap = NeonDistrictBootstrap.TryBootstrapActiveScene();
            if (Bootstrap == null)
            {
                var bGo = new GameObject("NeonDistrictBootstrap");
                Bootstrap = bGo.AddComponent<NeonDistrictBootstrap>();
            }
            Bootstrap.InitializeIfNeeded();

            _saveDirectory = ResolveSaveDirectory(saveDirectory);
            Directory.CreateDirectory(_saveDirectory);

            string catalogPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ConfigCatalog = ExternalConfigCatalog.LoadFromFile(catalogPath);
            Session = new GameDomainSession(ConfigCatalog, _saveDirectory, equipDefaultWeapons);

            InitializeGameplaySystems();
            InitializeUiSystems(initialScreenState);
            WireCrossSystemEvents();
            RefreshSaveSlotViews();
            SyncHudSnapshot();
            _initialized = true;
        }

        public void StartNewGame()
        {
            if (ConfigCatalog == null) return;

            ResetTransientWorldActors();
            Session = new GameDomainSession(ConfigCatalog, _saveDirectory, equipDefaultWeapons: true);
            RebindAllSystemsToSession();
            RefreshSaveSlotViews();
            UiController.GameplayHud.SetOnboardingVisible(UiController.CurrentSettings.ShowOnboardingHints);
            UiController?.TransitionTo(UiScreenState.GameplayHud, force: true);
            SyncHudSnapshot();
        }

        public SaveSlotWriteResult SaveToSlot(int slotIndex, string label = null)
        {
            if (Session == null)
            {
                return new SaveSlotWriteResult { Ok = false, SlotIndex = slotIndex, ErrorMessage = "Session unavailable." };
            }

            string slotLabel = string.IsNullOrWhiteSpace(label) ? $"存档槽位 {slotIndex}" : label;
            var res = Session.SaveToSlot(slotIndex, slotLabel);
            if (res.Ok)
            {
                RecordSavedContractTimer(slotIndex, res);
            }
            RefreshSaveSlotViews();
            F9Panel?.Refresh();

            if (UiController != null && UiController.PauseMenu != null)
            {
                UiController.PauseMenu.SetStatusMessage(
                    res.Ok ? $"已安全写入存档槽位 {slotIndex}（SHA-256 已校验）" : $"保存槽位 {slotIndex} 失败：{res.ErrorMessage}");
            }
            return res;
        }

        public SaveSlotLoadResult LoadFromSlot(int slotIndex)
        {
            if (Session == null)
            {
                return new SaveSlotLoadResult { Status = SaveLoadStatus.NotFound, SlotIndex = slotIndex };
            }

            var res = Session.LoadFromSlot(slotIndex);
            if (res.LoadedSuccessfully)
            {
                float? restoredContractRemaining = ResolveSavedContractRemainingSeconds(slotIndex, res, Session.Contracts.ActiveContract);
                ResetTransientWorldActors();
                RebindAllSystemsToSession(restoredContractRemaining);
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

            RefreshSaveSlotViews();
            F9Panel?.Refresh();
            SyncHudSnapshot();
            return res;
        }

        public void DeleteSlot(int slotIndex)
        {
            if (Session == null) return;
            Session.SaveStore.DeleteSlot(slotIndex);
            _savedContractTimerBySlot.Remove(slotIndex);
            _savedContractTimerBackupBySlot.Remove(slotIndex);
            RefreshSaveSlotViews();
            F9Panel?.Refresh();
        }

        public void RefreshSaveSlotViews()
        {
            if (Session == null || UiController == null) return;

            var summaries = new List<SaveSlotSummary>(3);
            for (int slot = 1; slot <= 3; slot++)
            {
                var report = Session.SaveStore.InspectSlotHealth(slot);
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

        private Camera ResolveFollowCamera()
        {
            var rig = Bootstrap.PlayerRig;
            return rig && rig.FollowCamera ? rig.FollowCamera : Camera.main;
        }

        private void InitializeGameplaySystems()
        {
            _systemsRoot = new GameObject("NeonDistrict_CoordinatedSystems");
            _systemsRoot.transform.SetParent(transform, false);

            Camera followCam = ResolveFollowCamera();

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

            WantedDirector = _systemsRoot.AddComponent<WantedPursuitDirector>();
            WantedDirector.Initialize(
                Session.Combat,
                WeaponCombat,
                Bootstrap.PlayerRig,
                Bootstrap.Catalog,
                Bootstrap.AudioController);

            WeatherController = Bootstrap.WeatherController
                ?? DynamicWeatherLightingController.Instance
                ?? FindFirstObjectByType<DynamicWeatherLightingController>();
            if (WeatherController != null && ConfigCatalog != null)
            {
                ConfigCatalog.TryGetWeatherPreset(WeatherMode.ClearDusk, out var duskPreset);
                ConfigCatalog.TryGetWeatherPreset(WeatherMode.NeonRainyNight, out var nightPreset);
                WeatherController.ApplyWeatherPresets(duskPreset, nightPreset);
            }

            RoadblockDirector = Bootstrap.RoadblockDirector ?? _systemsRoot.AddComponent<CityRoadblockDirector>();
            RoadblockDirector.Initialize(Bootstrap.Catalog, Bootstrap.AudioController, WantedDirector);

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
                initialScreenState);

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

            // SyncHudSnapshot supplies the full frame, including radar and ledger data.
            UiController.GameplayHud?.BindCombatFeedback(WeaponCombat, ResolveFollowCamera());
            if (Session != null)
            {
                UiController.SyncWeatherVisuals(Session.GetWeatherLightingState().Mode);
            }
        }

        private void WireCrossSystemEvents()
        {
            InteractableTerminalTrigger.OnAnyTerminalOpened += HandleWorldTerminalOpened;
            if (VehicleMount != null) VehicleMount.OnMountStateChanged += HandleMountStateChanged;
            Bootstrap.FocusState.OnFocusModeChanged += HandleDrivingFocusChanged;

            if (UiController != null)
            {
                if (UiController.MainMenu != null)
                {
                    UiController.NewGameRequested += StartNewGame;
                    UiController.MainMenu.OnLoadSlotRequested += HandleLoadSlotRequested;
                    UiController.MainMenu.OnDeleteSlotRequested += DeleteSlot;
                }
                if (UiController.PauseMenu != null)
                {
                    UiController.PauseMenu.OnSaveSlotRequested += HandleSaveSlotRequested;
                    UiController.PauseMenu.OnLoadSlotRequested += HandleLoadSlotRequested;
                }
                UiController.OnScreenStateChanged += HandleScreenStateChanged;
                UiController.OnWeatherModeChanged += HandleWeatherModeChangedFromUi;
            }

            if (TacticalPanel != null)
            {
                TacticalPanel.OnContractAccepted += HandleContractAcceptedFromUi;
                TacticalPanel.OnContractExecutionStarted += HandleContractExecutionStartedFromUi;
                TacticalPanel.OnContractAborted += HandleContractAbortedFromUi;
                TacticalPanel.OnContractFailed += HandleContractAbortedFromUi;
            }

            if (WeaponCombat != null)
            {
                WeaponCombat.OnPlayerDefeated += HandlePlayerDefeated;
                WeaponCombat.OnPlayerRespawned += HandlePlayerRespawned;
            }

            if (WantedDirector != null)
            {
                WantedDirector.OnWantedLevelChanged += HandleWantedLevelChanged;
            }

            if (GaragePanel != null)
            {
                GaragePanel.OnVehiclePurchased += HandleVehicleChanged;
                GaragePanel.OnVehicleRepaired += HandleVehicleChanged;
                GaragePanel.OnVehicleRedeemed += HandleVehicleChanged;
                GaragePanel.OnVehicleUpgraded += HandleVehicleChanged;
                GaragePanel.OnVehicleDeployed += HandleVehicleDeployedFromUi;
                GaragePanel.OnVehicleParked += HandleVehicleParked;
                GaragePanel.OnSafehouseRestWeatherSwitched += HandleSafehouseRestWeatherSwitched;
            }

            if (ArmoryPanel != null)
            {
                ArmoryPanel.OnWeaponEquipped += HandleWeaponEquippedFromUi;
                ArmoryPanel.OnItemPurchased += HandleItemPurchased;
            }

            if (BankPanel != null)
            {
                BankPanel.OnTransferCompleted += HandleLedgerChanged;
                BankPanel.OnLaunderCompleted += HandleLedgerChanged;
            }

            if (ContractOrchestrator != null)
            {
                ContractOrchestrator.OnContractWorldStageUpdated += HandleStageChanged;
                ContractOrchestrator.OnContractWorldEnded += HandleContractEnded;
            }
        }

        private void HandleVehicleChanged(VehicleOperationResult result) => SyncVehiclesAndRefresh();
        private void HandleVehicleParked(string id) => SyncVehiclesAndRefresh();
        private void HandleItemPurchased(string id, long cost) => RefreshAllPanels();
        private void HandleLedgerChanged(LedgerResult result) => RefreshAllPanels();
        private void HandleStageChanged(ActiveContractState contract, string stage) => RefreshAllPanels();
        private void HandleContractEnded(ActiveContractState contract, bool success) => RefreshAllPanels();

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
            if (Session == null || RoadblockDirector == null) return;

            var alertState = Session.GetCityAlertState();
            if (alertState == null) return;

            bool heistOwnsRoadblocks = ContractOrchestrator != null
                && ContractOrchestrator.IsGarageHeistActive
                && ContractOrchestrator.CurrentGarageHeistStage == GarageHeistStage.BreakoutRoadblock;
            if (heistOwnsRoadblocks && !force)
            {
                return;
            }

            if (force || alertState.Level != _lastSyncedAlertLevel || alertState.RoadblockCount != _lastSyncedRoadblockCount)
            {
                _suppressAmbientPatrolAfterClear = false;
                _lastSyncedAlertLevel = alertState.Level;
                _lastSyncedRoadblockCount = alertState.RoadblockCount;
                RoadblockDirector.ApplyAlertState(alertState);
            }
        }

        public void SyncWeatherFromSession(bool immediate = false)
        {
            if (Session == null) return;
            WeatherMode mode = Session.GetWeatherLightingState().Mode;
            if (WeatherController != null)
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

        private void HandleScreenStateChanged(UiScreenState prev, UiScreenState next)
        {
            if (next == UiScreenState.PauseMenu || next == UiScreenState.MainMenu)
            {
                RefreshSaveSlotViews();
            }
            if (UiController != null && UiController.TryGetPanel(next, out var panel))
            {
                panel?.Refresh();
            }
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

                    var rig = Bootstrap ? Bootstrap.PlayerRig : null;
                    if (rig)
                    {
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

        private void RecordSavedContractTimer(int slotIndex, SaveSlotWriteResult writeResult)
        {
            if (writeResult != null && writeResult.RotatedBackup)
            {
                if (_savedContractTimerBySlot.TryGetValue(slotIndex, out var previousPrimary))
                {
                    _savedContractTimerBackupBySlot[slotIndex] = previousPrimary;
                }
                else
                {
                    _savedContractTimerBackupBySlot.Remove(slotIndex);
                }
            }

            if (Session != null && Session.Contracts.HasActiveContract && ContractOrchestrator != null && ContractOrchestrator.RemainingTimeSeconds > 0f)
            {
                string runId = Session.Contracts.ActiveContract.RunId ?? string.Empty;
                float remaining = ContractOrchestrator.RemainingTimeSeconds;
                _savedContractTimerBySlot[slotIndex] = new SavedContractTimerSnapshot
                {
                    RunId = runId,
                    SnapshotSha256 = writeResult != null ? (writeResult.Sha256 ?? string.Empty) : string.Empty,
                    RemainingSeconds = remaining
                };
            }
            else
            {
                _savedContractTimerBySlot.Remove(slotIndex);
            }
        }

        private float? ResolveSavedContractRemainingSeconds(int slotIndex, SaveSlotLoadResult loadResult, ActiveContractState activeContract)
        {
            if (activeContract == null || loadResult == null || !loadResult.LoadedSuccessfully) return null;

            var timerTable = loadResult.Status == SaveLoadStatus.RolledBackToBackup
                ? _savedContractTimerBackupBySlot
                : _savedContractTimerBySlot;

            if (!timerTable.TryGetValue(slotIndex, out var entry) || entry.RemainingSeconds <= 0f)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(entry.RunId) &&
                !string.Equals(entry.RunId, activeContract.RunId, StringComparison.Ordinal))
            {
                return null;
            }

            string loadedSha = loadResult.Envelope != null ? loadResult.Envelope.Sha256 : string.Empty;
            if (!string.IsNullOrEmpty(entry.SnapshotSha256) &&
                !string.IsNullOrEmpty(loadedSha) &&
                !string.Equals(entry.SnapshotSha256, loadedSha, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return entry.RemainingSeconds;
        }

        private void HandleVehicleDeployedFromUi(string vehicleId)
        {
            if (VehicleSpawner == null) return;
            VehicleSpawner.SyncWithRegistry();
            if (VehicleSpawner.TryGetSpawnedVehicle(vehicleId, out var ctrl) && ctrl != null)
            {
                ctrl.TeleportAndReset(new Vector3(4.0f, 0.06f, -26.0f), 0f);
                ctrl.SyncFromRegistry();
            }
            RefreshAllPanels();
        }

        private void HandleWeaponEquippedFromUi(string weaponId)
        {
            WeaponCombat?.SwitchWeaponById(weaponId);
            RefreshAllPanels();
        }

        private void SyncVehiclesAndRefresh()
        {
            VehicleSpawner?.SyncWithRegistry();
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

        private void RebindAllSystemsToSession(float? restoredContractRemainingSeconds = null)
        {
            Camera followCam = ResolveFollowCamera();

            VehicleSpawner?.Initialize(Session.Vehicles, ConfigCatalog, Bootstrap.Catalog, Bootstrap.AudioController);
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
                Bootstrap.AudioController);
            RoadblockDirector?.Initialize(Bootstrap.Catalog, Bootstrap.AudioController, WantedDirector);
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

            TacticalPanel?.BindSession(Session);
            GaragePanel?.BindSession(Session);
            ArmoryPanel?.BindSession(Session);
            BankPanel?.BindSession(Session);
            F9Panel?.BindSession(Session);
            UiController?.GameplayHud?.BindCombatFeedback(WeaponCombat, followCam);

            SyncCityAlertToWorld(force: true);
            SyncWeatherFromSession(immediate: true);

            OnSessionRebound?.Invoke(Session);
        }

        private void HandleMountStateChanged(bool mounted, RealisticVehicleController vehicle)
        {
            if (!this || !gameObject.scene.isLoaded) return;
            RestoreDriverCollisions();
            var rig = Bootstrap ? Bootstrap.PlayerRig : null;
            if (!rig || !rig.gameObject.scene.isLoaded || !VehicleMount || !VehicleMount.gameObject.scene.isLoaded) return;
            if (mounted && vehicle)
            {
                // The motor models braking and lateral grip. Avoid additional static friction
                // across the flat chassis contact patch when pulling away from rest.
                if (vehicle.TryGetComponent<BoxCollider>(out var hull))
                {
                    _drivingMaterial = hull.sharedMaterial
                        ? Instantiate(hull.sharedMaterial)
                        : new PhysicsMaterial("DrivingHull");
                    _drivingMaterial.staticFriction = 0f;
                    _drivingMaterial.dynamicFriction = 0f;
                    _drivingMaterial.frictionCombine = PhysicsMaterialCombine.Minimum;
                }
                ApplyDrivingFocus(vehicle, Bootstrap.FocusState && Bootstrap.FocusState.IsGameplayInputEnabled);
            }
            if (_initialized && UiController != null && UiController.CurrentState == UiScreenState.GameplayHud)
                SyncHudSnapshot();
        }

        private void SyncDriverCollisions(RealisticVehicleController vehicle)
        {
            var rig = Bootstrap ? Bootstrap.PlayerRig : null;
            if (!rig || !vehicle || !gameObject.scene.isLoaded || !rig.gameObject.scene.isLoaded ||
                !vehicle.gameObject.scene.isLoaded) return;
            if (rig.Controller && rig.Controller.enabled) rig.Controller.enabled = false;

            // Equipment may activate after mounting. Re-enabling a collider can reset its ignored pairs.
            rig.GetComponentsInChildren(false, _driverParts);
            vehicle.GetComponentsInChildren(false, _vehicleParts);
            foreach (var hull in _vehicleParts)
            {
                if (!hull || !hull.enabled) continue;
                // A compound body can acquire new ground contacts when a child is enabled.
                if (_drivingMaterial && !hull.isTrigger && hull.attachedRigidbody &&
                    hull.attachedRigidbody.gameObject == vehicle.gameObject && !_parkedMaterials.ContainsKey(hull))
                {
                    _parkedMaterials.Add(hull, hull.sharedMaterial);
                    hull.sharedMaterial = _drivingMaterial;
                }
                foreach (var part in _driverParts)
                {
                    if (!part || !part.enabled || part == hull || Physics.GetIgnoreCollision(hull, part)) continue;
                    Physics.IgnoreCollision(hull, part);
                    _ignoredDriverPairs.Add((hull, part));
                }
            }
            _driverParts.Clear();
            _vehicleParts.Clear();
        }

        private void RestoreDriverCollisions()
        {
            foreach (var pair in _parkedMaterials)
                if (pair.Key && pair.Key.sharedMaterial == _drivingMaterial)
                    pair.Key.sharedMaterial = pair.Value;
            _parkedMaterials.Clear();
            if (_drivingMaterial) Destroy(_drivingMaterial);
            _drivingMaterial = null;
            foreach (var pair in _ignoredDriverPairs)
                if (pair.Vehicle && pair.Driver && pair.Vehicle.gameObject.scene.isLoaded &&
                    pair.Driver.gameObject.scene.isLoaded && pair.Vehicle.enabled && pair.Driver.enabled &&
                    pair.Vehicle.gameObject.activeInHierarchy &&
                    pair.Driver.gameObject.activeInHierarchy)
                    Physics.IgnoreCollision(pair.Vehicle, pair.Driver, false);
            _ignoredDriverPairs.Clear();
        }

        private void HandleDrivingFocusChanged(bool gameplay)
        {
            if (!this || !gameObject.scene.isLoaded || !Bootstrap || !Bootstrap.PlayerRig ||
                !VehicleMount || !VehicleMount.IsMounted) return;
            ApplyDrivingFocus(VehicleMount.CurrentVehicle, gameplay);
        }

        private void ApplyDrivingFocus(RealisticVehicleController vehicle, bool gameplay)
        {
            if (!vehicle || !vehicle.gameObject.scene.isLoaded) return;
            // A paused screen can stop physics before the next vehicle Update clears its latches.
            if (!gameplay) vehicle.ClearInputs();
            SyncDriverCollisions(vehicle);
            if (gameplay && vehicle.TryGetComponent<Rigidbody>(out var body) && !body.isKinematic)
                body.WakeUp();
        }

        private void LateUpdate()
        {
            // VehicleMount handles physics ticks. Cover equipment changes between ticks, including pause.
            if (VehicleMount && VehicleMount.IsMounted)
                SyncDriverCollisions(VehicleMount.CurrentVehicle);
        }

        private void Update()
        {
            if (!_initialized || Session == null || UiController == null) return;
            SyncCityAlertToWorld(force: false);
            if (UiController.CurrentState == UiScreenState.GameplayHud)
            {
                SyncHudSnapshot();
            }
        }

        private void SyncHudSnapshot()
        {
            if (!this || !gameObject.scene.isLoaded || UiController == null || UiController.GameplayHud == null || Session == null) return;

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
            if (activeContract != null)
            {
                bool isGarageHeist = activeContract.GarageHeistStage != GarageHeistStage.None ||
                    string.Equals(activeContract.ContractId, ContractStateMachine.GarageHeistContractId, StringComparison.Ordinal);
                _hudSnapshot.IsGarageHeistActive = isGarageHeist;
                _hudSnapshot.GarageHeistStage = activeContract.GarageHeistStage;
                _hudSnapshot.ContractTitle = activeContract.Title;
                _hudSnapshot.ContractStageLabel = isGarageHeist
                    ? FormatGarageHeistStage(activeContract.GarageHeistStage)
                    : FormatContractStage(activeContract.Stage);
                _hudSnapshot.ContractObjective = ContractOrchestrator != null && ContractOrchestrator.CurrentObjective != null
                    ? ContractOrchestrator.CurrentObjective.LabelZh
                    : (ContractOrchestrator != null ? ContractOrchestrator.LastStatusMessage : string.Empty);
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

            var vehicle = VehicleMount && VehicleMount.IsMounted ? VehicleMount.CurrentVehicle : null;
            bool isDriving = vehicle && vehicle.gameObject.scene.isLoaded;
            _hudSnapshot.IsDriving = isDriving;
            if (isDriving)
            {
                var dash = VehicleMount.CurrentDashboard;
                _hudSnapshot.VehicleName = dash.DisplayName;
                _hudSnapshot.SpeedKmh = dash.SpeedKmh;
                _hudSnapshot.NitroNormalized = dash.NitroNormalized;
                _hudSnapshot.VehicleDurabilityNormalized = dash.DurabilityNormalized;
                _hudSnapshot.VehicleStatusLabel = GarageImpoundPanel.FormatState(dash.State);
            }

            var rig = Bootstrap ? Bootstrap.PlayerRig : null;
            var tracked = isDriving ? vehicle.transform : (rig && rig.gameObject.scene.isLoaded ? rig.transform : null);
            if (tracked != null)
            {
                _hudSnapshot.PlayerWorldPosition = tracked.position;
                _hudSnapshot.PlayerYawDegrees = tracked.eulerAngles.y;
            }

            _hudSnapshot.WaypointWorldPosition = ContractOrchestrator != null && ContractOrchestrator.CurrentObjective != null
                ? ContractOrchestrator.CurrentObjective.WorldPosition
                : (Vector3?)null;

            BuildRadarBlips(_hudSnapshot.Blips);
            ResolveContextPrompt(isDriving, out _hudSnapshot.ContextPromptKey, out _hudSnapshot.ContextPromptAction);

            UiController.GameplayHud.ApplySnapshot(_hudSnapshot);
        }

        private void BuildRadarBlips(List<RadarBlipData> blips)
        {
            blips.Clear();

            if (Bootstrap && Bootstrap.WorldResult?.DistrictAnchors != null)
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

            if (WantedDirector != null)
            {
                var cars = WantedDirector.PoliceVehicles;
                for (int i = 0; i < cars.Count; i++)
                {
                    if (cars[i].RootObject != null)
                    {
                        blips.Add(new RadarBlipData(RadarBlipKind.Police, cars[i].UnitId, cars[i].RootObject.transform.position));
                    }
                }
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

        private void ResolveContextPrompt(bool isDriving, out string key, out string action)
        {
            key = string.Empty;
            action = string.Empty;

            if ((UiController && !UiController.IsGameplayInputEnabled) ||
                (Bootstrap && Bootstrap.FocusState && !Bootstrap.FocusState.IsGameplayInputEnabled)) return;

            if (isDriving)
            {
                key = "E";
                action = "下车";
                return;
            }

            if (VehicleMount != null && VehicleMount.TryGetMountCandidate(out var candidate))
            {
                key = "E";
                string name = candidate.IsTraffic ? "街头车辆" : candidate.Root.GetComponent<RealisticVehicleController>().DisplayName;
                action = $"驾驶 {name}";
                return;
            }

            if (ContractOrchestrator != null &&
                ContractOrchestrator.IsGarageHeistActive &&
                ContractOrchestrator.HeistTargetVehicle != null &&
                !ContractOrchestrator.HeistTargetVehicle.IsPlayerControlled &&
                ContractOrchestrator.HeistTargetVehicle.CanBeDriven &&
                Bootstrap && Bootstrap.PlayerRig &&
                Vector3.Distance(Bootstrap.PlayerRig.transform.position, ContractOrchestrator.HeistTargetVehicle.transform.position) <= 5.2f)
            {
                key = "E";
                action = $"驾驶 {ContractOrchestrator.HeistTargetVehicle.DisplayName}";
                return;
            }

            if (ContractOrchestrator != null && ContractOrchestrator.CurrentObjective != null && Bootstrap && Bootstrap.PlayerRig)
            {
                bool isGarageHeistVehicleOnlyStage = ContractOrchestrator.IsGarageHeistActive &&
                    (ContractOrchestrator.CurrentStage == ContractStage.Escape ||
                     ContractOrchestrator.CurrentStage == ContractStage.Settlement);
                if (!isGarageHeistVehicleOnlyStage)
                {
                    float dist = Vector3.Distance(Bootstrap.PlayerRig.transform.position, ContractOrchestrator.CurrentObjective.WorldPosition);
                    if (dist <= ContractOrchestrator.CurrentObjective.InteractRadius)
                    {
                        key = ContractOrchestrator.CurrentStage == ContractStage.Preparation ? "E / F" : "E";
                        action = ContractOrchestrator.CurrentObjective.LabelZh;
                        return;
                    }
                }
            }

            for (int i = 0; i < _worldTerminals.Count; i++)
            {
                var t = _worldTerminals[i];
                if (t != null && t.IsPlayerInRange)
                {
                    key = "E";
                    action = $"打开{t.DisplayNameZh}";
                    return;
                }
            }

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
            RestoreDriverCollisions();
            if (UiController != null && UiController.GameplayHud != null)
                UiController.GameplayHud.BindCombatFeedback(null, null);
            InteractableTerminalTrigger.OnAnyTerminalOpened -= HandleWorldTerminalOpened;
            if (VehicleMount != null) VehicleMount.OnMountStateChanged -= HandleMountStateChanged;
            if (Bootstrap && Bootstrap.FocusState)
                Bootstrap.FocusState.OnFocusModeChanged -= HandleDrivingFocusChanged;

            if (UiController != null)
            {
                if (UiController.MainMenu != null)
                {
                    UiController.NewGameRequested -= StartNewGame;
                    UiController.MainMenu.OnLoadSlotRequested -= HandleLoadSlotRequested;
                    UiController.MainMenu.OnDeleteSlotRequested -= DeleteSlot;
                }
                if (UiController.PauseMenu != null)
                {
                    UiController.PauseMenu.OnSaveSlotRequested -= HandleSaveSlotRequested;
                    UiController.PauseMenu.OnLoadSlotRequested -= HandleLoadSlotRequested;
                }
                UiController.OnScreenStateChanged -= HandleScreenStateChanged;
                UiController.OnWeatherModeChanged -= HandleWeatherModeChangedFromUi;
            }

            if (TacticalPanel != null)
            {
                TacticalPanel.OnContractAccepted -= HandleContractAcceptedFromUi;
                TacticalPanel.OnContractExecutionStarted -= HandleContractExecutionStartedFromUi;
                TacticalPanel.OnContractAborted -= HandleContractAbortedFromUi;
                TacticalPanel.OnContractFailed -= HandleContractAbortedFromUi;
            }

            if (WeaponCombat != null)
            {
                WeaponCombat.OnPlayerDefeated -= HandlePlayerDefeated;
                WeaponCombat.OnPlayerRespawned -= HandlePlayerRespawned;
            }

            if (WantedDirector != null)
            {
                WantedDirector.OnWantedLevelChanged -= HandleWantedLevelChanged;
            }

            if (GaragePanel != null)
            {
                GaragePanel.OnVehiclePurchased -= HandleVehicleChanged;
                GaragePanel.OnVehicleRepaired -= HandleVehicleChanged;
                GaragePanel.OnVehicleRedeemed -= HandleVehicleChanged;
                GaragePanel.OnVehicleUpgraded -= HandleVehicleChanged;
                GaragePanel.OnVehicleDeployed -= HandleVehicleDeployedFromUi;
                GaragePanel.OnVehicleParked -= HandleVehicleParked;
                GaragePanel.OnSafehouseRestWeatherSwitched -= HandleSafehouseRestWeatherSwitched;
            }

            if (ArmoryPanel != null)
            {
                ArmoryPanel.OnWeaponEquipped -= HandleWeaponEquippedFromUi;
                ArmoryPanel.OnItemPurchased -= HandleItemPurchased;
            }

            if (BankPanel != null)
            {
                BankPanel.OnTransferCompleted -= HandleLedgerChanged;
                BankPanel.OnLaunderCompleted -= HandleLedgerChanged;
            }

            if (ContractOrchestrator != null)
            {
                ContractOrchestrator.OnContractWorldStageUpdated -= HandleStageChanged;
                ContractOrchestrator.OnContractWorldEnded -= HandleContractEnded;
            }

            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}
