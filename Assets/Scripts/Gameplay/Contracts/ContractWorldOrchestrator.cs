using System;
using System.Collections.Generic;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

namespace NeonDistrict.Gameplay.Contracts
{
    public enum ContractMissionKind
    {
        EncryptedConvoy = 0,
        IndustrialStronghold = 1,
        HighWantedBreakout = 2,
        BlackMarketGarageHeist = 3,
        ShadowTrail = 4
    }

    public sealed class ContractWorldObjective
    {
        public string ObjectiveId;
        public string LabelZh;
        public ContractStage TargetStage;
        public Vector3 WorldPosition;
        public float InteractRadius;
        public GameObject RootObject;
        public bool IsLootCrate;
    }

    public sealed class ContractAlertZone
    {
        public string ZoneId;
        public Vector3 Center;
        public float Radius;
        public GameObject RootObject;
        public Light AlarmLight;
        public bool Triggered;
    }

    public sealed class ContractWorldOrchestrator : MonoBehaviour
    {
        private static readonly List<ContractWorldOrchestrator> ActiveOrchestrators = new List<ContractWorldOrchestrator>();

        private ContractStateMachine _stateMachine;
        private ExternalConfigCatalog _configCatalog;
        private PlayerCombatModel _combatModel;
        private WantedPursuitDirector _wantedDirector;
        private ThirdPersonPlayerRig _playerRig;
        private RealisticAssetCatalog _assetCatalog;
        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private CityRoadblockDirector _roadblockDirector;
        private PlayerVehicleMountController _vehicleMountController;
        private ShadowTrailWorldController _shadowTrailController;

        private Transform _worldContractsRoot;
        private readonly List<GameObject> _spawnedObjects = new List<GameObject>();
        private readonly List<CombatTargetActor> _spawnedGuards = new List<CombatTargetActor>();
        private readonly List<PlayableGraph> _guardGraphs = new List<PlayableGraph>();
        private readonly List<ContractAlertZone> _alertZones = new List<ContractAlertZone>();

        private int _opSerial;
        private float _alarmFlashTimer;
        private ContractMissionKind _activeKind;

        // Garage Heist (contract_garage_heist) runtime entities
        private GameObject _garagePowerBox;
        private Light _garagePowerBoxLight;
        private GameObject _garageRollerDoorRoot;
        private Transform _garageRollerDoorPanel;
        private Collider _garageRollerDoorCollider;
        private Vector3 _rollerDoorClosedLocalPos;
        private bool _rollerDoorAnimActive;
        private float _rollerDoorAnimElapsed;
        private RealisticVehicleController _heistTargetVehicle;
        private bool _roadblockActivatedByHeist;
        private CityAlertLevel _prevRoadblockAlertLevel = CityAlertLevel.Low;
        private float _prevRoadblockDensity;
        private float _prevPatrolDensity = 1.0f;
        private bool _isHandlingHeistFailure;

        public static bool HasActiveObjectiveInRange(Vector3 worldPos)
        {
            for (int i = 0; i < ActiveOrchestrators.Count; i++)
            {
                var orch = ActiveOrchestrators[i];
                if (orch == null || !orch.isActiveAndEnabled) continue;
                if (!orch.HasActiveWorldContract || orch.CurrentObjective == null) continue;
                if (Vector3.Distance(worldPos, orch.CurrentObjective.WorldPosition) <= orch.CurrentObjective.InteractRadius)
                {
                    return true;
                }
            }
            return false;
        }

        private void OnEnable()
        {
            if (!ActiveOrchestrators.Contains(this))
            {
                ActiveOrchestrators.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveOrchestrators.Remove(this);
        }

        public bool HasActiveWorldContract => _stateMachine != null && _stateMachine.HasActiveContract;
        public ActiveContractState ActiveContract => _stateMachine?.ActiveContract;
        public ContractStage CurrentStage => _stateMachine?.ActiveContract?.Stage ?? ContractStage.Inactive;
        public GarageHeistStage CurrentGarageHeistStage => _stateMachine?.ActiveContract?.GarageHeistStage ?? GarageHeistStage.None;
        public ContractApproach CurrentApproach => _stateMachine?.ActiveContract?.Approach ?? ContractApproach.None;
        public ContractMissionKind ActiveMissionKind => _activeKind;
        public bool IsGarageHeistActive => HasActiveWorldContract && _activeKind == ContractMissionKind.BlackMarketGarageHeist;
        public bool IsShadowTrailActive => HasActiveWorldContract && _activeKind == ContractMissionKind.ShadowTrail;
        public ShadowTrailStage CurrentShadowTrailStage => _stateMachine?.ActiveContract?.ShadowTrailStage ?? ShadowTrailStage.Available;
        public ShadowTrailWorldController ShadowTrailController => _shadowTrailController;
        public ContractWorldObjective CurrentObjective { get; private set; }
        public float RemainingTimeSeconds { get; private set; }
        public bool IsAlarmActive { get; private set; }
        public bool IsLootCollected { get; private set; }
        public int ActiveSpawnedObjectCount => _spawnedObjects.Count;
        public int ActiveGuardCount => _spawnedGuards.Count;
        public int ActiveAlertZoneCount => _alertZones.Count;
        public string LastStatusMessage { get; private set; } = string.Empty;
        public GameObject GaragePowerBoxObject => _garagePowerBox;
        public GameObject GarageRollerDoorObject => _garageRollerDoorRoot;
        public bool IsRollerDoorBreached { get; private set; }
        public int RollerDoorBreachFeedbackCount { get; private set; }
        public RealisticVehicleController HeistTargetVehicle => _heistTargetVehicle;
        public string HeistTargetVehicleId => _heistTargetVehicle != null ? _heistTargetVehicle.VehicleId : string.Empty;
        public bool IsHeistRoadblockBreached { get; private set; }
        public int HeistRoadblockBreachCount { get; private set; }

        public event Action<ActiveContractState, string> OnContractWorldStageUpdated;
        public event Action<string, Vector3> OnSecurityAlarmTriggered;
        public event Action<ActiveContractState, bool> OnContractWorldEnded;

        public void BindRoadblockDirector(CityRoadblockDirector director)
        {
            if (_roadblockDirector != null)
            {
                _roadblockDirector.OnRoadblockBreached -= HandleHeistRoadblockBreached;
            }
            _roadblockDirector = director;
            if (_roadblockDirector != null && IsGarageHeistActive)
            {
                _roadblockDirector.OnRoadblockBreached += HandleHeistRoadblockBreached;
            }
        }

        public void BindVehicleMountController(PlayerVehicleMountController mountController)
        {
            _vehicleMountController = mountController;
            _shadowTrailController?.BindVehicleMountController(mountController);
        }

        public ShadowTrailWorldSnapshot GetShadowTrailSnapshot()
        {
            return _shadowTrailController != null ? _shadowTrailController.GetShadowTrailSnapshot() : default;
        }

        public ContractOperationResult SelectShadowTrailDelivery(ShadowTrailDeliveryChoice choice, string idempotencyKey = null)
        {
            if (!IsShadowTrailActive || _shadowTrailController == null)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active ShadowTrail contract.");
            }
            var res = _shadowTrailController.SelectDeliveryChoice(choice, idempotencyKey);
            SyncShadowTrailState();
            return res;
        }

        public bool TryRetryShadowTrailTailing()
        {
            if (!IsShadowTrailActive || _shadowTrailController == null)
            {
                return false;
            }
            bool ok = _shadowTrailController.RetryTailing();
            SyncShadowTrailState();
            return ok;
        }

        public void Initialize(
            ContractStateMachine stateMachine,
            ExternalConfigCatalog configCatalog,
            PlayerCombatModel combatModel,
            WantedPursuitDirector wantedDirector,
            ThirdPersonPlayerRig playerRig,
            RealisticAssetCatalog assetCatalog,
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null,
            CityRoadblockDirector roadblockDirector = null,
            PlayerVehicleMountController vehicleMountController = null)
        {
            _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
            _configCatalog = configCatalog ?? throw new ArgumentNullException(nameof(configCatalog));
            _combatModel = combatModel;
            _wantedDirector = wantedDirector;
            _playerRig = playerRig;
            _assetCatalog = assetCatalog;
            _focusState = focusState;
            _audioController = audioController;
            if (roadblockDirector != null) _roadblockDirector = roadblockDirector;
            if (vehicleMountController != null) _vehicleMountController = vehicleMountController;

            if (_worldContractsRoot == null)
            {
                var go = new GameObject("ContractWorld_ActiveEntities");
                go.transform.SetParent(transform, false);
                _worldContractsRoot = go.transform;
            }

            EnsureShadowTrailController();
            CleanupAllWorldContractObjects();

            if (HasActiveWorldContract)
            {
                RestoreWorldStateFromActiveContract(remainingTimeOverride: null);
            }
        }

        private void EnsureShadowTrailController()
        {
            if (_shadowTrailController == null)
            {
                _shadowTrailController = GetComponent<ShadowTrailWorldController>() ?? gameObject.AddComponent<ShadowTrailWorldController>();
                _shadowTrailController.OnStageChanged += HandleShadowTrailStageChanged;
                _shadowTrailController.OnShadowTrailEnded += HandleShadowTrailEnded;
            }

            _shadowTrailController.Initialize(
                _stateMachine,
                _configCatalog,
                _wantedDirector,
                _playerRig,
                _assetCatalog,
                _focusState,
                _audioController,
                _vehicleMountController);
        }

        private void HandleShadowTrailStageChanged(ActiveContractState state, string statusMessage)
        {
            SyncShadowTrailState();
            if (!string.IsNullOrEmpty(statusMessage))
            {
                LastStatusMessage = statusMessage;
            }
            OnContractWorldStageUpdated?.Invoke(state, LastStatusMessage);
        }

        private void HandleShadowTrailEnded(ActiveContractState state, bool succeeded)
        {
            CurrentObjective = null;
            if (_shadowTrailController != null && !string.IsNullOrEmpty(_shadowTrailController.StatusMessageZh))
            {
                LastStatusMessage = _shadowTrailController.StatusMessageZh;
            }
            OnContractWorldEnded?.Invoke(state, succeeded);
        }

        private void SyncShadowTrailState()
        {
            if (_shadowTrailController == null) return;
            CurrentObjective = _shadowTrailController.CurrentObjective;
            if (!string.IsNullOrEmpty(_shadowTrailController.StatusMessageZh))
            {
                LastStatusMessage = _shadowTrailController.StatusMessageZh;
            }
        }

        public bool RestoreWorldStateFromActiveContract(float? remainingTimeOverride = null)
        {
            if (!HasActiveWorldContract || _configCatalog == null)
            {
                return false;
            }

            ActiveContractState active = _stateMachine.ActiveContract;
            if (active == null)
            {
                return false;
            }

            CleanupAllWorldContractObjects();

            _activeKind = ResolveMissionKind(active.ContractId);
            ContractConfig cfg = _configCatalog.GetContract(active.ContractId);
            float defaultLimit = cfg != null ? Mathf.Max(30f, cfg.TimeLimitSeconds) : 180f;
            RemainingTimeSeconds = remainingTimeOverride.HasValue && remainingTimeOverride.Value > 0f
                ? remainingTimeOverride.Value
                : defaultLimit;
            IsLootCollected = active.Stage == ContractStage.Escape || active.Stage == ContractStage.Settlement;
            IsAlarmActive = active.Stage == ContractStage.Execution && active.Approach == ContractApproach.Assault;

            if (_activeKind == ContractMissionKind.ShadowTrail)
            {
                EnsureShadowTrailController();
                bool started = _shadowTrailController.StartOrRestoreActiveContract();
                SyncShadowTrailState();
                return started;
            }

            switch (active.Stage)
            {
                case ContractStage.Preparation:
                    SpawnPreparationScene(_activeKind, cfg);
                    LastStatusMessage = _activeKind == ContractMissionKind.BlackMarketGarageHeist
                        ? $"已恢复合约：{active.Title}（阶段1：断电/干扰安保，[E]潜入 / [F]强攻）"
                        : $"已恢复合约：{active.Title}（阶段：准备/踩点，[E]潜入 / [F]强攻）";
                    break;

                case ContractStage.Execution:
                    Vector3 siteCenter = GetDistrictAnchorPos(_activeKind);
                    SpawnAlertZone("AlertZone_" + active.ContractId, siteCenter, _activeKind == ContractMissionKind.IndustrialStronghold ? 10.5f : 8.5f);
                    SpawnContractGuard("Guard_" + active.ContractId + "_1", siteCenter + new Vector3(-4.5f, 0f, -3.5f));
                    SpawnContractGuard("Guard_" + active.ContractId + "_2", siteCenter + new Vector3(4.2f, 0f, -4.0f));
                    if (_activeKind == ContractMissionKind.BlackMarketGarageHeist)
                    {
                        SpawnGarageHeistPowerBox(siteCenter, sabotaged: true);
                        SpawnGarageHeistRollerDoor(siteCenter, breached: false);
                    }
                    SpawnExecutionObjective(_activeKind, active.Approach);
                    if (IsAlarmActive)
                    {
                        for (int i = 0; i < _alertZones.Count; i++)
                        {
                            _alertZones[i].Triggered = true;
                            if (_alertZones[i].AlarmLight != null)
                            {
                                _alertZones[i].AlarmLight.enabled = true;
                                _alertZones[i].AlarmLight.intensity = 18f;
                            }
                        }
                    }
                    LastStatusMessage = _activeKind == ContractMissionKind.BlackMarketGarageHeist
                        ? $"已恢复合约：{active.Title}（阶段2：破拆车库卷帘门）"
                        : (active.Approach == ContractApproach.Assault
                            ? $"已恢复合约：{active.Title}（强攻执行中）"
                            : $"已恢复合约：{active.Title}（潜入执行中）");
                    break;

                case ContractStage.Escape:
                    if (_activeKind == ContractMissionKind.BlackMarketGarageHeist)
                    {
                        Vector3 heistSite = GetDistrictAnchorPos(_activeKind);
                        SpawnGarageHeistRollerDoor(heistSite, breached: true);
                        IsRollerDoorBreached = true;
                        ActivateGarageHeistBreakoutPhase();
                        LastStatusMessage = $"已恢复合约：{active.Title}（阶段3：驾驶目标跑车冲破警方路障）";
                    }
                    else
                    {
                        SpawnEscapeObjective(_activeKind);
                        LastStatusMessage = $"已恢复合约：{active.Title}（逃逸撤离中）";
                    }
                    break;

                case ContractStage.Settlement:
                    if (_activeKind == ContractMissionKind.BlackMarketGarageHeist)
                    {
                        SpawnHeistTargetVehicle(GetDistrictAnchorPos(_activeKind));
                        IsRollerDoorBreached = true;
                        IsHeistRoadblockBreached = true;
                        SpawnGarageHeistDeliveryObjective();
                        LastStatusMessage = $"已恢复合约：{active.Title}（阶段4：驶入安全屋交车结算）";
                    }
                    else
                    {
                        SpawnSettlementDropoffObjective();
                        LastStatusMessage = $"已恢复合约：{active.Title}（前往安全屋交付结算）";
                    }
                    break;
            }

            OnContractWorldStageUpdated?.Invoke(active, LastStatusMessage);
            return CurrentObjective != null;
        }

        public ContractOperationResult AcceptAndSpawnContract(
            string contractIdOrAlias,
            AccountType depositAccount,
            string idempotencyKey,
            string involvedVehicleId = "")
        {
            if (_stateMachine == null)
            {
                return ContractOperationResult.Failure("NOT_INITIALIZED", "ContractWorldOrchestrator is not initialized.");
            }

            ContractOperationResult res = _stateMachine.AcceptContract(contractIdOrAlias, depositAccount, idempotencyKey, involvedVehicleId);
            if (!res.Ok)
            {
                LastStatusMessage = res.ErrorMessage;
                return res;
            }

            CleanupAllWorldContractObjects();

            _activeKind = ResolveMissionKind(res.Contract.ContractId);
            ContractConfig cfg = _configCatalog.GetContract(res.Contract.ContractId);
            RemainingTimeSeconds = Mathf.Max(30f, cfg.TimeLimitSeconds);
            IsLootCollected = false;
            IsAlarmActive = false;

            if (_activeKind == ContractMissionKind.ShadowTrail)
            {
                EnsureShadowTrailController();
                _shadowTrailController.StartOrRestoreActiveContract();
                SyncShadowTrailState();
                return res;
            }

            SpawnPreparationScene(_activeKind, cfg);
            LastStatusMessage = _activeKind == ContractMissionKind.BlackMarketGarageHeist
                ? $"已接取合约：{cfg.Title}（阶段1：断电/干扰安保）"
                : $"已接取合约：{cfg.Title}（阶段：准备/踩点）";
            OnContractWorldStageUpdated?.Invoke(res.Contract, LastStatusMessage);
            return res;
        }

        public ContractOperationResult BeginContractExecution(ContractApproach approach, string reason = "")
        {
            if (!HasActiveWorldContract)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            string contractId = _stateMachine.ActiveContract.ContractId;
            ContractOperationResult res = _stateMachine.BeginExecution(contractId, approach, reason);
            if (!res.Ok)
            {
                LastStatusMessage = res.ErrorMessage;
                return res;
            }

            ClearCurrentObjectiveVisual();
            if (_activeKind == ContractMissionKind.BlackMarketGarageHeist)
            {
                SabotageGaragePowerBox();
            }
            SpawnExecutionObjective(_activeKind, approach);

            if (approach == ContractApproach.Assault)
            {
                int heat = _activeKind == ContractMissionKind.IndustrialStronghold ? 3 : 2;
                TriggerSecurityAlarm("强攻分支触发安保警报", heat);
            }

            LastStatusMessage = _activeKind == ContractMissionKind.BlackMarketGarageHeist
                ? "阶段2：安保已切断，前往破拆车库卷帘门 [E]"
                : (approach == ContractApproach.Stealth
                    ? "现场执行：潜入模式（避开警戒区，低调夺取目标箱）"
                    : "现场执行：强攻模式（警报已拉响，强行夺取目标箱）");
            OnContractWorldStageUpdated?.Invoke(res.Contract, LastStatusMessage);
            return res;
        }

        public ContractOperationResult CompleteExecutionObjectiveAndBeginEscape(string reason = "ObjectiveSecured")
        {
            if (!HasActiveWorldContract)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            string contractId = _stateMachine.ActiveContract.ContractId;
            ContractOperationResult res = _activeKind == ContractMissionKind.BlackMarketGarageHeist
                ? _stateMachine.AdvanceGarageHeistStage(GarageHeistStage.BreakoutRoadblock, $"heist_breach_{++_opSerial}")
                : _stateMachine.AdvanceToEscape(contractId, reason);
            if (!res.Ok)
            {
                LastStatusMessage = res.ErrorMessage;
                return res;
            }

            IsLootCollected = true;
            ClearCurrentObjectiveVisual();
            _audioController?.PlayInteract();

            if (_activeKind == ContractMissionKind.BlackMarketGarageHeist)
            {
                TriggerRollerDoorBreach();
                ActivateGarageHeistBreakoutPhase();
                LastStatusMessage = "阶段3：卷帘门已破拆，驾驶目标高价跑车冲破警方路障";
            }
            else
            {
                if (_activeKind == ContractMissionKind.HighWantedBreakout && _wantedDirector != null)
                {
                    int needed = Mathf.Max(0, 3 - _wantedDirector.CurrentWantedLevel);
                    if (needed > 0)
                    {
                        _wantedDirector.ReportContractHeat(needed, "HighWantedBreakoutTriggered");
                    }
                }

                SpawnEscapeObjective(_activeKind);
                LastStatusMessage = "逃逸撤离：摆脱警方追捕并前往撤离通道";
            }

            OnContractWorldStageUpdated?.Invoke(res.Contract, LastStatusMessage);
            return res;
        }

        public ContractOperationResult AdvanceEscapeToSettlement(string reason = "EscapedToSafehouseRoute")
        {
            if (!HasActiveWorldContract)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            string contractId = _stateMachine.ActiveContract.ContractId;
            ContractOperationResult res = _activeKind == ContractMissionKind.BlackMarketGarageHeist
                ? _stateMachine.AdvanceGarageHeistStage(GarageHeistStage.SafehouseDelivery, $"heist_breakout_{++_opSerial}")
                : _stateMachine.AdvanceToSettlement(contractId, reason);
            if (!res.Ok)
            {
                LastStatusMessage = res.ErrorMessage;
                return res;
            }

            ClearCurrentObjectiveVisual();
            if (_activeKind == ContractMissionKind.BlackMarketGarageHeist)
            {
                SpawnGarageHeistDeliveryObjective();
                LastStatusMessage = "阶段4：已冲破警方路障，驾驶目标跑车驶入安全屋交车区结算";
            }
            else
            {
                SpawnSettlementDropoffObjective();
                LastStatusMessage = "结算销赃：前往安全屋交付目标箱并完成结算";
            }
            OnContractWorldStageUpdated?.Invoke(res.Contract, LastStatusMessage);
            return res;
        }

        public ContractOperationResult SettleActiveContract(string idempotencyKey = null)
        {
            if (!HasActiveWorldContract)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            if (IsShadowTrailActive && _shadowTrailController != null)
            {
                var stRes = _shadowTrailController.CompleteExtractionAndSettle(idempotencyKey);
                if (stRes.Ok)
                {
                    CleanupAllWorldContractObjects();
                }
                return stRes;
            }

            string contractId = _stateMachine.ActiveContract.ContractId;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? $"contract_settle_{contractId}_{++_opSerial}"
                : idempotencyKey;

            ContractOperationResult res = _activeKind == ContractMissionKind.BlackMarketGarageHeist
                ? _stateMachine.AdvanceGarageHeistStage(GarageHeistStage.Completed, key)
                : _stateMachine.SettleSuccess(contractId, key);
            if (!res.Ok)
            {
                LastStatusMessage = res.ErrorMessage;
                return res;
            }

            CleanupAllWorldContractObjects();
            _audioController?.PlayInteract();
            LastStatusMessage = $"合约完成结算：黑钱 +¥{res.DirtyRewardPaid}，合法奖金 +¥{res.CleanRewardPaid}";
            OnContractWorldEnded?.Invoke(res.Contract, true);
            return res;
        }

        public ContractOperationResult FailHeistVehicleDestroyed(string idempotencyKey = null)
        {
            if (_isHandlingHeistFailure)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "Failure already in progress.");
            }

            if (!HasActiveWorldContract)
            {
                CleanupAllWorldContractObjects();
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            _isHandlingHeistFailure = true;
            try
            {
                string contractId = _stateMachine.ActiveContract.ContractId;
                string targetVehicleId = !string.IsNullOrEmpty(HeistTargetVehicleId)
                    ? HeistTargetVehicleId
                    : _stateMachine.ActiveContract.InvolvedVehicleId;
                string key = string.IsNullOrWhiteSpace(idempotencyKey)
                    ? $"contract_veh_destroyed_{contractId}_{++_opSerial}"
                    : idempotencyKey;

                ContractOperationResult res = _stateMachine.FailContractVehicleDestroyed(targetVehicleId, key);
                CleanupAllWorldContractObjects();

                if (res.Ok)
                {
                    LastStatusMessage = $"合约失败：目标高价载具已损毁（没收保证金 ¥{res.DepositForfeited}）";
                    OnContractWorldEnded?.Invoke(res.Contract, false);
                }

                return res;
            }
            finally
            {
                _isHandlingHeistFailure = false;
            }
        }

        public bool TryMountHeistTargetVehicle()
        {
            if (!IsGarageHeistActive || _heistTargetVehicle == null || !_heistTargetVehicle.CanBeDriven)
            {
                return false;
            }

            var mount = ResolveVehicleMountController();
            if (mount == null) return false;
            if (mount.IsMounted && mount.CurrentVehicle == _heistTargetVehicle) return true;
            return mount.TryMountVehicle(_heistTargetVehicle);
        }

        public ContractOperationResult AbortActiveContract(
            string reason = "PlayerAborted",
            string idempotencyKey = null,
            VehicleState? involvedVehiclePenalty = null)
        {
            return TerminateContractInternal(isAbort: true, reason, idempotencyKey, involvedVehiclePenalty);
        }

        public ContractOperationResult FailActiveContract(
            string reason = "ContractFailed",
            string idempotencyKey = null,
            VehicleState? involvedVehiclePenalty = null)
        {
            return TerminateContractInternal(isAbort: false, reason, idempotencyKey, involvedVehiclePenalty);
        }

        public bool IsPlayerWithinCurrentObjective()
        {
            if (!HasActiveWorldContract || CurrentObjective == null)
            {
                return false;
            }
            if (_playerRig == null)
            {
                return true;
            }
            return Vector3.Distance(_playerRig.transform.position, CurrentObjective.WorldPosition) <= CurrentObjective.InteractRadius;
        }

        public bool TryTriggerAssaultBranch(bool requireProximity = true)
        {
            if (!HasActiveWorldContract || CurrentStage != ContractStage.Preparation)
            {
                return false;
            }
            if (requireProximity && !IsPlayerWithinCurrentObjective())
            {
                return false;
            }
            return BeginContractExecution(ContractApproach.Assault, "PlayerAssaultInteract").Ok;
        }

        public bool TryInteractWithCurrentObjective(ContractApproach preferredApproach = ContractApproach.Stealth)
        {
            if (!HasActiveWorldContract)
            {
                return false;
            }

            if (IsShadowTrailActive && _shadowTrailController != null)
            {
                bool interacted = _shadowTrailController.TryInteractWithCurrentObjective();
                SyncShadowTrailState();
                return interacted;
            }

            if (CurrentObjective == null)
            {
                return false;
            }

            if (!IsPlayerWithinCurrentObjective())
            {
                return false;
            }

            switch (CurrentStage)
            {
                case ContractStage.Preparation:
                    string reason = preferredApproach == ContractApproach.Assault ? "PlayerAssaultInteract" : "PlayerReconInteract";
                    return BeginContractExecution(preferredApproach, reason).Ok;
                case ContractStage.Execution:
                    return CompleteExecutionObjectiveAndBeginEscape("PlayerSecuredLootCrate").Ok;
                case ContractStage.Escape:
                    return AdvanceEscapeToSettlement("PlayerReachedEscapeWaypoint").Ok;
                case ContractStage.Settlement:
                    return SettleActiveContract().Ok;
                default:
                    return false;
            }
        }

        public void TriggerSecurityAlarm(string reason, int wantedStarDelta = 2)
        {
            if (!HasActiveWorldContract) return;

            IsAlarmActive = true;
            Vector3 alarmPos = _alertZones.Count > 0 ? _alertZones[0].Center : GetDistrictAnchorPos(_activeKind);

            for (int i = 0; i < _alertZones.Count; i++)
            {
                _alertZones[i].Triggered = true;
                if (_alertZones[i].AlarmLight != null)
                {
                    _alertZones[i].AlarmLight.enabled = true;
                    _alertZones[i].AlarmLight.intensity = 18f;
                }
            }

            if (_wantedDirector != null && wantedStarDelta > 0)
            {
                _wantedDirector.ReportSecurityAlarm(alarmPos, wantedStarDelta, reason);
            }

            OnSecurityAlarmTriggered?.Invoke(reason ?? "SecurityAlarm", alarmPos);
        }

        public void SimulateTimeElapsed(float deltaSeconds)
        {
            if (!HasActiveWorldContract || deltaSeconds <= 0f) return;

            RemainingTimeSeconds = Mathf.Max(0f, RemainingTimeSeconds - deltaSeconds);
            if (RemainingTimeSeconds <= 0f)
            {
                FailActiveContract("ContractTimeout");
            }
        }

        public void CleanupAllWorldContractObjects()
        {
            IsAlarmActive = false;
            RemainingTimeSeconds = 0f;
            CurrentObjective = null;
            IsRollerDoorBreached = false;
            IsHeistRoadblockBreached = false;
            _rollerDoorAnimActive = false;
            _rollerDoorAnimElapsed = 0f;

            _shadowTrailController?.CleanupEntities();

            if (_roadblockDirector != null)
            {
                _roadblockDirector.OnRoadblockBreached -= HandleHeistRoadblockBreached;
                if (_roadblockActivatedByHeist)
                {
                    _roadblockActivatedByHeist = false;
                    if (_prevRoadblockAlertLevel == CityAlertLevel.Low && _prevRoadblockDensity <= 0.01f)
                    {
                        _roadblockDirector.ClearRoadblocks();
                    }
                    else
                    {
                        _roadblockDirector.ApplyAlertLevel(_prevRoadblockAlertLevel, _prevRoadblockDensity, _prevPatrolDensity);
                    }
                }
            }

            if (_heistTargetVehicle != null)
            {
                _heistTargetVehicle.OnVehicleDisabled -= HandleHeistVehicleDisabled;
                var mount = ResolveVehicleMountController();
                if (mount != null && mount.IsMounted && mount.CurrentVehicle == _heistTargetVehicle)
                {
                    mount.DismountCurrentVehicle();
                }
                _heistTargetVehicle = null;
            }

            _garagePowerBox = null;
            _garagePowerBoxLight = null;
            _garageRollerDoorRoot = null;
            _garageRollerDoorPanel = null;
            _garageRollerDoorCollider = null;

            for (int i = 0; i < _guardGraphs.Count; i++)
            {
                if (_guardGraphs[i].IsValid())
                {
                    _guardGraphs[i].Destroy();
                }
            }
            _guardGraphs.Clear();

            for (int i = 0; i < _spawnedGuards.Count; i++)
            {
                if (_spawnedGuards[i] != null && _spawnedGuards[i].gameObject != null)
                {
                    _spawnedGuards[i].gameObject.SetActive(false);
                }
            }
            _spawnedGuards.Clear();

            for (int i = 0; i < _alertZones.Count; i++)
            {
                if (_alertZones[i].AlarmLight != null)
                {
                    _alertZones[i].AlarmLight.enabled = false;
                    _alertZones[i].AlarmLight.intensity = 0f;
                }
            }
            _alertZones.Clear();

            for (int i = 0; i < _spawnedObjects.Count; i++)
            {
                var go = _spawnedObjects[i];
                if (go != null)
                {
                    go.SetActive(false);
                    if (Application.isPlaying) Destroy(go);
                    else DestroyImmediate(go);
                }
            }
            _spawnedObjects.Clear();
        }

        private void Update()
        {
            if (!HasActiveWorldContract) return;

            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                SimulateTimeElapsed(dt);
                if (!HasActiveWorldContract) return;

                if (IsAlarmActive)
                {
                    _alarmFlashTimer += dt * 8f;
                    float intensity = Mathf.Sin(_alarmFlashTimer) >= 0f ? 20f : 2f;
                    for (int i = 0; i < _alertZones.Count; i++)
                    {
                        if (_alertZones[i].AlarmLight != null)
                        {
                            _alertZones[i].AlarmLight.intensity = intensity;
                        }
                    }
                }

                if (_rollerDoorAnimActive && _garageRollerDoorPanel != null)
                {
                    _rollerDoorAnimElapsed += dt;
                    float t = Mathf.Clamp01(_rollerDoorAnimElapsed / 0.65f);
                    float eased = Mathf.SmoothStep(0f, 1f, t);
                    _garageRollerDoorPanel.localPosition = _rollerDoorClosedLocalPos + Vector3.up * (3.6f * eased);
                    if (t >= 1f)
                    {
                        _rollerDoorAnimActive = false;
                    }
                }
            }

            if (IsShadowTrailActive && _shadowTrailController != null)
            {
                CurrentObjective = _shadowTrailController.CurrentObjective;
            }

            // Garage Heist target vehicle durability & safehouse delivery zone monitoring
            if (IsGarageHeistActive && _heistTargetVehicle != null)
            {
                if (_heistTargetVehicle.Durability <= 0 || _heistTargetVehicle.CurrentState == VehicleState.DamagedNeedsRepair)
                {
                    FailHeistVehicleDestroyed();
                    return;
                }

                if (CurrentStage == ContractStage.Settlement && CurrentObjective != null)
                {
                    Vector3 vPos = _heistTargetVehicle.transform.position;
                    Vector3 oPos = CurrentObjective.WorldPosition;
                    float flatDist = Vector2.Distance(new Vector2(vPos.x, vPos.z), new Vector2(oPos.x, oPos.z));
                    if (flatDist <= CurrentObjective.InteractRadius)
                    {
                        SettleActiveContract();
                        return;
                    }
                }
            }

            if (_playerRig == null) return;

            // Stealth alert zone check: standing inside alert zone without crouching trips alarm
            if (CurrentStage == ContractStage.Execution && CurrentApproach == ContractApproach.Stealth && !IsAlarmActive)
            {
                Vector3 pPos = _playerRig.transform.position;
                for (int i = 0; i < _alertZones.Count; i++)
                {
                    var zone = _alertZones[i];
                    if (!zone.Triggered && Vector3.Distance(pPos, zone.Center) <= zone.Radius && !_playerRig.IsCrouching)
                    {
                        TriggerSecurityAlarm("StealthBreachInAlertZone", 2);
                        break;
                    }
                }
            }

            if (_focusState != null && !_focusState.IsGameplayInputEnabled) return;
            if (!_playerRig.enabled) return; // Player is mounted in a vehicle; E key is reserved for dismount

            var kb = Keyboard.current;
            if (kb != null)
            {
                // Allow mounting the spawned heist target sports coupe with real E key when nearby on foot
                if (IsGarageHeistActive &&
                    _heistTargetVehicle != null &&
                    !_heistTargetVehicle.IsPlayerControlled &&
                    _heistTargetVehicle.CanBeDriven &&
                    kb.eKey.wasPressedThisFrame &&
                    Vector3.Distance(_playerRig.transform.position, _heistTargetVehicle.transform.position) <= 5.2f &&
                    PlayerVehicleMountController.TryConsumeInteractKeyThisFrame())
                {
                    TryMountHeistTargetVehicle();
                    return;
                }

                if (CurrentObjective != null && IsPlayerWithinCurrentObjective())
                {
                    if (CurrentStage == ContractStage.Preparation && kb.fKey.wasPressedThisFrame)
                    {
                        TryInteractWithCurrentObjective(ContractApproach.Assault);
                    }
                    else if (kb.eKey.wasPressedThisFrame && PlayerVehicleMountController.TryConsumeInteractKeyThisFrame())
                    {
                        ContractApproach approach = CurrentStage == ContractStage.Preparation
                            ? ContractApproach.Stealth
                            : (CurrentApproach == ContractApproach.Assault ? ContractApproach.Assault : ContractApproach.Stealth);
                        TryInteractWithCurrentObjective(approach);
                    }
                }
            }
        }

        private ContractOperationResult TerminateContractInternal(
            bool isAbort,
            string reason,
            string idempotencyKey,
            VehicleState? involvedVehiclePenalty)
        {
            if (!HasActiveWorldContract)
            {
                CleanupAllWorldContractObjects();
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            string contractId = _stateMachine.ActiveContract.ContractId;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? $"contract_{(isAbort ? "abort" : "fail")}_{contractId}_{++_opSerial}"
                : idempotencyKey;

            ContractOperationResult res = _stateMachine.AbortOrFailContract(
                contractId,
                reason ?? (isAbort ? "PlayerAborted" : "ContractFailed"),
                key,
                isAbort,
                involvedVehiclePenalty);

            CleanupAllWorldContractObjects();

            if (res.Ok)
            {
                LastStatusMessage = isAbort
                    ? $"合约已中止（没收保证金 ¥{res.DepositForfeited}，退还 ¥{res.DepositRefunded}）"
                    : $"合约失败（没收保证金 ¥{res.DepositForfeited}）";
                OnContractWorldEnded?.Invoke(res.Contract, false);
            }

            return res;
        }

        private void SpawnPreparationScene(ContractMissionKind kind, ContractConfig cfg)
        {
            Vector3 siteCenter = GetDistrictAnchorPos(kind);

            if (kind == ContractMissionKind.BlackMarketGarageHeist)
            {
                Vector3 powerBoxPos = SpawnGarageHeistPowerBox(siteCenter, sabotaged: false);
                SpawnGarageHeistRollerDoor(siteCenter, breached: false);

                CurrentObjective = SpawnObjectiveMarker(
                    "Obj_GarageHeist_PowerBox",
                    "阶段1：断电/干扰安保 [E] 潜入断电 / [F] 强攻突破",
                    ContractStage.Preparation,
                    powerBoxPos,
                    interactRadius: 4.5f,
                    isLootCrate: false,
                    beaconColor: new Color(0.15f, 0.92f, 1f));

                SpawnAlertZone("AlertZone_" + cfg.Id, siteCenter, 9.5f);
                SpawnContractGuard("Guard_" + cfg.Id + "_1", siteCenter + new Vector3(-3.5f, 0f, 3.0f));
                SpawnContractGuard("Guard_" + cfg.Id + "_2", siteCenter + new Vector3(3.5f, 0f, -3.0f));
                return;
            }

            Vector3 reconPos = siteCenter + new Vector3(6.5f, 0f, 6.5f);
            reconPos.y = SampleGroundY(reconPos);

            CurrentObjective = SpawnObjectiveMarker(
                "Obj_Recon_" + cfg.Id,
                "准备/踩点：[E] 潜入执行 / [F] 强攻突破",
                ContractStage.Preparation,
                reconPos,
                interactRadius: 4.5f,
                isLootCrate: false,
                beaconColor: new Color(0.15f, 0.85f, 1f));

            // Spawn alert zone & site props depending on contract kind
            SpawnAlertZone("AlertZone_" + cfg.Id, siteCenter, kind == ContractMissionKind.IndustrialStronghold ? 10.5f : 8.5f);

            if (kind == ContractMissionKind.EncryptedConvoy && _assetCatalog != null)
            {
                int dummy = 0;
                GameObject convoyPrefab = _assetCatalog.armoredPolicePrefab ?? _assetCatalog.sedanPrefab;
                if (convoyPrefab != null)
                {
                    var convoyGo = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                        convoyPrefab, _worldContractsRoot, "Contract_EncryptedConvoy_Lead", siteCenter + new Vector3(-3.5f, 0f, 0f), 90f, 5.8f, true, false, ref dummy);
                    if (convoyGo != null) _spawnedObjects.Add(convoyGo);
                }
            }

            SpawnContractGuard("Guard_" + cfg.Id + "_1", siteCenter + new Vector3(-4.5f, 0f, -3.5f));
            SpawnContractGuard("Guard_" + cfg.Id + "_2", siteCenter + new Vector3(4.2f, 0f, -4.0f));
        }

        private void SpawnExecutionObjective(ContractMissionKind kind, ContractApproach approach)
        {
            Vector3 siteCenter = GetDistrictAnchorPos(kind);
            siteCenter.y = SampleGroundY(siteCenter);

            if (kind == ContractMissionKind.BlackMarketGarageHeist)
            {
                Vector3 doorPos = _garageRollerDoorRoot != null ? _garageRollerDoorRoot.transform.position : siteCenter;
                doorPos.y = SampleGroundY(doorPos);
                CurrentObjective = SpawnObjectiveMarker(
                    "Obj_GarageHeist_RollerDoor",
                    "阶段2：破拆车库卷帘门 [E]",
                    ContractStage.Execution,
                    doorPos,
                    interactRadius: 4.8f,
                    isLootCrate: false,
                    beaconColor: new Color(1f, 0.55f, 0.12f));
                return;
            }

            string label = kind == ContractMissionKind.EncryptedConvoy
                ? "夺取加密数据黑钱箱 [E]"
                : (kind == ContractMissionKind.IndustrialStronghold ? "窃取工业军工账本箱 [E]" : "截获巷道黑市货箱 [E]");

            Color color = approach == ContractApproach.Assault
                ? new Color(1f, 0.35f, 0.15f)
                : new Color(0.25f, 1f, 0.55f);

            CurrentObjective = SpawnObjectiveMarker(
                "Obj_LootCrate_" + kind,
                label,
                ContractStage.Execution,
                siteCenter,
                interactRadius: 4.2f,
                isLootCrate: true,
                beaconColor: color);
        }

        private void SpawnEscapeObjective(ContractMissionKind kind)
        {
            Vector3 escapePos = kind == ContractMissionKind.HighWantedBreakout
                ? new Vector3(0f, 0f, -24f)
                : new Vector3(12f, 0f, -12f);
            escapePos.y = SampleGroundY(escapePos);

            CurrentObjective = SpawnObjectiveMarker(
                "Obj_EscapeRoute_" + kind,
                "逃逸撤离通道 [E]",
                ContractStage.Escape,
                escapePos,
                interactRadius: 5.5f,
                isLootCrate: false,
                beaconColor: new Color(1f, 0.78f, 0.2f));
        }

        private void SpawnSettlementDropoffObjective()
        {
            Vector3 safehousePos = GetSafehouseDropoffPos();
            safehousePos.y = SampleGroundY(safehousePos);

            CurrentObjective = SpawnObjectiveMarker(
                "Obj_SafehouseSettlement",
                "安全屋交付结算点 [E]",
                ContractStage.Settlement,
                safehousePos,
                interactRadius: 5.0f,
                isLootCrate: false,
                beaconColor: new Color(0.2f, 0.95f, 0.85f));
        }

        private ContractWorldObjective SpawnObjectiveMarker(
            string id,
            string labelZh,
            ContractStage stage,
            Vector3 worldPos,
            float interactRadius,
            bool isLootCrate,
            Color beaconColor)
        {
            var root = new GameObject(id);
            root.transform.SetParent(_worldContractsRoot, false);
            root.transform.position = worldPos;
            _spawnedObjects.Add(root);

            int dummy = 0;
            GameObject propPrefab = isLootCrate
                ? (_assetCatalog != null ? (_assetCatalog.militaryCratePrefab ?? _assetCatalog.ammoBoxPrefab) : null)
                : (_assetCatalog != null ? _assetCatalog.ammoBoxPrefab : null);

            if (propPrefab != null)
            {
                NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    propPrefab, root.transform, id + "_Prop", worldPos, 20f, isLootCrate ? 1.5f : 0.9f, true, false, ref dummy);
            }

            var beaconMat = RealisticAssetCatalog.CreateEmissiveMaterial("Mat_" + id, beaconColor, beaconColor, 3.2f);
            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = id + "_Beacon";
            ring.transform.SetParent(root.transform, false);
            ring.transform.localPosition = new Vector3(0f, 1.35f, 0f);
            ring.transform.localScale = new Vector3(0.32f, 1.3f, 0.32f);
            ring.GetComponent<Renderer>().sharedMaterial = beaconMat;
            var col = ring.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            var lightGo = new GameObject(id + "_Light");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = beaconColor;
            light.range = 10f;
            light.intensity = 10f;
            light.shadows = LightShadows.None;

            return new ContractWorldObjective
            {
                ObjectiveId = id,
                LabelZh = labelZh,
                TargetStage = stage,
                WorldPosition = worldPos,
                InteractRadius = interactRadius,
                RootObject = root,
                IsLootCrate = isLootCrate
            };
        }

        private void SpawnAlertZone(string zoneId, Vector3 center, float radius)
        {
            center.y = SampleGroundY(center);
            var go = new GameObject(zoneId);
            go.transform.SetParent(_worldContractsRoot, false);
            go.transform.position = center;
            _spawnedObjects.Add(go);

            var alarmLightGo = new GameObject(zoneId + "_AlarmLight");
            alarmLightGo.transform.SetParent(go.transform, false);
            alarmLightGo.transform.localPosition = new Vector3(0f, 3.8f, 0f);
            var light = alarmLightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.14f, 0.12f);
            light.range = radius + 6f;
            light.intensity = 0f;
            light.enabled = false;
            light.shadows = LightShadows.None;

            _alertZones.Add(new ContractAlertZone
            {
                ZoneId = zoneId,
                Center = center,
                Radius = radius,
                RootObject = go,
                AlarmLight = light,
                Triggered = false
            });
        }

        private void SpawnContractGuard(string guardId, Vector3 pos)
        {
            pos.y = SampleGroundY(pos);
            var root = new GameObject(guardId);
            root.transform.SetParent(_worldContractsRoot, false);
            root.transform.position = pos;
            _spawnedObjects.Add(root);

            if (_assetCatalog != null && _assetCatalog.playerCharacterPrefab != null)
            {
                var model = Instantiate(_assetCatalog.playerCharacterPrefab, root.transform);
                model.name = guardId + "_Model";
                model.transform.localPosition = Vector3.zero;
                foreach (var c in model.GetComponentsInChildren<Collider>(true)) c.enabled = false;

                var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model);
                if (bounds.size.y > 0.01f)
                {
                    model.transform.localScale *= Mathf.Clamp(1.78f / bounds.size.y, 0.01f, 10f);
                    bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model);
                    float yOffset = root.transform.position.y - bounds.min.y;
                    if (!float.IsNaN(yOffset) && !float.IsInfinity(yOffset))
                    {
                        model.transform.position += new Vector3(0f, yOffset, 0f);
                    }
                }

                AnimationClip guardClip = _assetCatalog.rifleAimIdleClip ?? _assetCatalog.idleClip;
                if (guardClip != null)
                {
                    var animator = model.GetComponentInChildren<Animator>() ?? model.AddComponent<Animator>();
                    animator.applyRootMotion = false;
                    if (animator.avatar == null && _assetCatalog.locomotionAvatar != null)
                    {
                        animator.avatar = _assetCatalog.locomotionAvatar;
                    }
                    var graph = PlayableGraph.Create("ContractGuard_" + guardId);
                    graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
                    var clipPlayable = AnimationClipPlayable.Create(graph, guardClip);
                    clipPlayable.SetApplyFootIK(true);
                    var output = AnimationPlayableOutput.Create(graph, "GuardAnim", animator);
                    output.SetSourcePlayable(clipPlayable);
                    graph.Play();
                    _guardGraphs.Add(graph);
                }
            }

            var cap = root.AddComponent<CapsuleCollider>();
            cap.height = 1.78f;
            cap.radius = 0.36f;
            cap.center = new Vector3(0f, 0.89f, 0f);

            var actor = root.AddComponent<CombatTargetActor>();
            actor.Initialize(guardId, "SyndicateGuard", 80, 1.2f);
            _spawnedGuards.Add(actor);
        }

        private void ClearCurrentObjectiveVisual()
        {
            if (CurrentObjective != null && CurrentObjective.RootObject != null)
            {
                _spawnedObjects.Remove(CurrentObjective.RootObject);
                CurrentObjective.RootObject.SetActive(false);
                if (Application.isPlaying) Destroy(CurrentObjective.RootObject);
                else DestroyImmediate(CurrentObjective.RootObject);
            }
            CurrentObjective = null;
        }

        private Vector3 SpawnGarageHeistPowerBox(Vector3 siteCenter, bool sabotaged)
        {
            Vector3 pos = siteCenter + new Vector3(0f, 0f, 6.0f);
            pos.y = SampleGroundY(pos);

            var root = new GameObject("GarageHeist_PowerBox");
            root.transform.SetParent(_worldContractsRoot, false);
            root.transform.position = pos;
            _spawnedObjects.Add(root);
            _garagePowerBox = root;

            int dummy = 0;
            if (_assetCatalog != null && _assetCatalog.utilityBoxPrefab != null)
            {
                NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    _assetCatalog.utilityBoxPrefab, root.transform, "PowerBox_Mesh", pos, 90f, 1.8f, true, false, ref dummy);
            }
            else
            {
                var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.name = "PowerBox_Body";
                body.transform.SetParent(root.transform, false);
                body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                body.transform.localScale = new Vector3(1.1f, 1.8f, 0.65f);
            }

            Color neonColor = sabotaged ? new Color(0.25f, 0.25f, 0.28f) : new Color(0.15f, 0.95f, 1f);
            var neonMat = RealisticAssetCatalog.CreateEmissiveMaterial("Mat_HeistPowerNeon", neonColor, neonColor, sabotaged ? 0.5f : 3.6f, _assetCatalog);
            var strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            strip.name = "PowerBox_NeonSign";
            strip.transform.SetParent(root.transform, false);
            strip.transform.localPosition = new Vector3(0f, 2.05f, 0f);
            strip.transform.localScale = new Vector3(1.35f, 0.22f, 0.22f);
            strip.GetComponent<Renderer>().sharedMaterial = neonMat;
            var stripCol = strip.GetComponent<Collider>();
            if (stripCol != null)
            {
                if (Application.isPlaying) Destroy(stripCol);
                else DestroyImmediate(stripCol);
            }

            var lightGo = new GameObject("PowerBox_NeonLight");
            lightGo.transform.SetParent(root.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.3f, 0f);
            var pt = lightGo.AddComponent<Light>();
            pt.type = LightType.Point;
            pt.color = new Color(0.15f, 0.95f, 1f);
            pt.range = 10f;
            pt.intensity = sabotaged ? 0f : 12f;
            pt.enabled = !sabotaged;
            pt.shadows = LightShadows.None;
            _garagePowerBoxLight = pt;

            return pos;
        }

        private void SabotageGaragePowerBox()
        {
            if (_garagePowerBoxLight != null)
            {
                _garagePowerBoxLight.intensity = 0f;
                _garagePowerBoxLight.enabled = false;
            }
            _audioController?.PlayInteract();
            if (_garagePowerBox != null)
            {
                SpawnBreachBurstVfx(_garagePowerBox.transform.position + Vector3.up * 1.4f, new Color(0.25f, 0.85f, 1f));
            }
        }

        private void SpawnGarageHeistRollerDoor(Vector3 siteCenter, bool breached)
        {
            Vector3 pos = siteCenter;
            pos.y = SampleGroundY(pos);

            var root = new GameObject("GarageHeist_RollerDoor");
            root.transform.SetParent(_worldContractsRoot, false);
            root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, 90f, 0f));
            _spawnedObjects.Add(root);
            _garageRollerDoorRoot = root;

            PbrTextureSet metalTex = _assetCatalog != null ? _assetCatalog.curbPbr : default;
            var frameMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_HeistDoorFrame", metalTex, new Vector2(2f, 2f), 0.45f, new Color(0.24f, 0.26f, 0.30f), catalog: _assetCatalog);
            if (frameMat != null && frameMat.HasProperty("_Metallic")) frameMat.SetFloat("_Metallic", 0.65f);
            var shutterMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_HeistRollerShutter", metalTex, new Vector2(3f, 4f), 0.50f, new Color(0.38f, 0.41f, 0.46f), catalog: _assetCatalog);
            if (shutterMat != null && shutterMat.HasProperty("_Metallic")) shutterMat.SetFloat("_Metallic", 0.72f);
            var warningMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_HeistRollerWarning", new Color(1f, 0.55f, 0.12f), new Color(1f, 0.52f, 0.1f), 3.4f, _assetCatalog);

            // Side pillars + lintel
            CreateDoorPart(root.transform, "DoorFrame_Left", new Vector3(-2.6f, 2.0f, 0f), new Vector3(0.45f, 4.0f, 0.65f), frameMat, withCollider: false);
            CreateDoorPart(root.transform, "DoorFrame_Right", new Vector3(2.6f, 2.0f, 0f), new Vector3(0.45f, 4.0f, 0.65f), frameMat, withCollider: false);
            CreateDoorPart(root.transform, "DoorFrame_Top", new Vector3(0f, 4.1f, 0f), new Vector3(5.65f, 0.45f, 0.75f), frameMat, withCollider: false);
            CreateDoorPart(root.transform, "DoorHeader_Neon", new Vector3(0f, 4.42f, 0.25f), new Vector3(4.6f, 0.24f, 0.18f), warningMat, withCollider: false);

            // Breachable shutter panel
            _rollerDoorClosedLocalPos = new Vector3(0f, 1.9f, 0f);
            var panel = CreateDoorPart(
                root.transform,
                "RollerDoor_ShutterPanel",
                breached ? _rollerDoorClosedLocalPos + Vector3.up * 3.6f : _rollerDoorClosedLocalPos,
                new Vector3(4.8f, 3.8f, 0.24f),
                shutterMat,
                withCollider: !breached);
            _garageRollerDoorPanel = panel.transform;
            _garageRollerDoorCollider = panel.GetComponent<Collider>();
        }

        private void TriggerRollerDoorBreach()
        {
            IsRollerDoorBreached = true;
            RollerDoorBreachFeedbackCount++;

            if (_garageRollerDoorCollider != null)
            {
                _garageRollerDoorCollider.enabled = false;
            }
            if (_garageRollerDoorPanel != null)
            {
                _rollerDoorAnimActive = true;
                _rollerDoorAnimElapsed = 0f;
            }

            Vector3 fxPos = _garageRollerDoorRoot != null
                ? _garageRollerDoorRoot.transform.position + Vector3.up * 1.8f
                : GetDistrictAnchorPos(ContractMissionKind.BlackMarketGarageHeist) + Vector3.up * 1.8f;
            SpawnBreachBurstVfx(fxPos, new Color(1f, 0.68f, 0.22f));
            _audioController?.PlayInteract();
            _audioController?.PlayUiToggle();
        }

        private void ActivateGarageHeistBreakoutPhase()
        {
            Vector3 siteCenter = GetDistrictAnchorPos(ContractMissionKind.BlackMarketGarageHeist);
            SpawnHeistTargetVehicle(siteCenter);

            var rbDirector = ResolveRoadblockDirector();
            if (rbDirector != null)
            {
                if (!_roadblockActivatedByHeist)
                {
                    _prevRoadblockAlertLevel = rbDirector.CurrentAlertLevel;
                    _prevRoadblockDensity = rbDirector.CurrentRoadblockDensity;
                    _prevPatrolDensity = rbDirector.CurrentPatrolDensity;
                    _roadblockActivatedByHeist = true;
                }

                if (rbDirector.ActiveRoadblockCount < 2)
                {
                    rbDirector.ApplyAlertLevel(CityAlertLevel.High, 2f, 1.75f);
                }

                rbDirector.OnRoadblockBreached -= HandleHeistRoadblockBreached;
                rbDirector.OnRoadblockBreached += HandleHeistRoadblockBreached;
            }

            if (_wantedDirector != null)
            {
                int needed = Mathf.Max(0, 3 - _wantedDirector.CurrentWantedLevel);
                if (needed > 0)
                {
                    _wantedDirector.ReportContractHeat(needed, "GarageHeistRoadblockPursuit");
                }
            }

            Vector3 roadblockPos = new Vector3(0f, 0f, 44f);
            if (rbDirector != null && rbDirector.Roadblocks.Count > 0)
            {
                for (int i = 0; i < rbDirector.Roadblocks.Count; i++)
                {
                    var node = rbDirector.Roadblocks[i];
                    if (node != null && !node.IsBreached)
                    {
                        roadblockPos = node.Position;
                        break;
                    }
                }
            }
            roadblockPos.y = SampleGroundY(roadblockPos);

            CurrentObjective = SpawnObjectiveMarker(
                "Obj_GarageHeist_RoadblockBreakout",
                "阶段3：驾驶目标高价跑车冲破警方路障",
                ContractStage.Escape,
                roadblockPos,
                interactRadius: 8.5f,
                isLootCrate: false,
                beaconColor: new Color(1f, 0.3f, 0.15f));
        }

        private void SpawnHeistTargetVehicle(Vector3 siteCenter)
        {
            if (_heistTargetVehicle != null) return;

            // Place on the main avenue apron facing North straight toward Roadblock_NorthAvenue (0, 0, 44)
            Vector3 spawnPos = new Vector3(-4.5f, 0.06f, Mathf.Clamp(siteCenter.z, 12f, 26f));
            spawnPos.y = SampleGroundY(spawnPos) + 0.06f;

            var root = new GameObject("GarageHeist_TargetSportsCoupe");
            root.transform.SetParent(_worldContractsRoot, false);
            root.transform.SetPositionAndRotation(spawnPos, Quaternion.identity);
            _spawnedObjects.Add(root);

            GameObject prefab = _assetCatalog != null ? (_assetCatalog.sportsCoupePrefab ?? _assetCatalog.sedanPrefab) : null;
            if (prefab != null)
            {
                int unused = 0;
                var visual = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    prefab, root.transform, "HeistCoupe_Visual", spawnPos, 0f, 4.6f, addBoxCollider: false, addLodCulling: false, ref unused);
                if (visual != null)
                {
                    foreach (var c in visual.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                    var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(visual);
                    if (bounds.size.sqrMagnitude > 0.01f)
                    {
                        var box = root.AddComponent<BoxCollider>();
                        box.center = root.transform.InverseTransformPoint(bounds.center);
                        box.size = new Vector3(
                            Mathf.Clamp(bounds.size.x, 1.7f, 2.6f),
                            Mathf.Clamp(bounds.size.y, 1.1f, 2.0f),
                            Mathf.Clamp(bounds.size.z, 3.6f, 5.4f));
                    }
                }
            }
            else
            {
                var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.name = "HeistCoupe_FallbackBody";
                body.transform.SetParent(root.transform, false);
                body.transform.localPosition = new Vector3(0f, 0.75f, 0f);
                body.transform.localScale = new Vector3(2.0f, 1.25f, 4.5f);
            }

            // High-readability golden-cyan roof marker for target sports car
            var markerMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_HeistTargetCarBeacon", new Color(1f, 0.85f, 0.2f), new Color(1f, 0.8f, 0.15f), 3.6f, _assetCatalog);
            var roofBeacon = GameObject.CreatePrimitive(PrimitiveType.Cube);
            roofBeacon.name = "HeistCoupe_RoofBeacon";
            roofBeacon.transform.SetParent(root.transform, false);
            roofBeacon.transform.localPosition = new Vector3(0f, 1.65f, 0f);
            roofBeacon.transform.localScale = new Vector3(0.85f, 0.12f, 0.28f);
            roofBeacon.GetComponent<Renderer>().sharedMaterial = markerMat;
            var beaconCol = roofBeacon.GetComponent<Collider>();
            if (beaconCol != null)
            {
                if (Application.isPlaying) Destroy(beaconCol);
                else DestroyImmediate(beaconCol);
            }

            VehicleConfig baseSports = _configCatalog != null && _configCatalog.TryGetVehicle("veh_sports_01", out var cfg) ? cfg : null;
            var heistCfg = new VehicleConfig
            {
                Id = "heist_target_coupe",
                DisplayName = "黑市改装超跑",
                VehicleClass = "SportsCoupe",
                MaxDurability = baseSports != null ? baseSports.MaxDurability : 85,
                TopSpeed = baseSports != null ? baseSports.TopSpeed : 48.0,
                Acceleration = baseSports != null ? baseSports.Acceleration : 19.5,
                Handling = baseSports != null ? baseSports.Handling : 1.25,
                NitroCapacity = baseSports != null ? baseSports.NitroCapacity : 100.0
            };

            var controller = root.AddComponent<RealisticVehicleController>();
            controller.Initialize(heistCfg, registry: null, _audioController, VehicleState.StreetInUse);
            controller.OnVehicleDisabled += HandleHeistVehicleDisabled;
            _heistTargetVehicle = controller;
        }

        private void SpawnGarageHeistDeliveryObjective()
        {
            Vector3 safehousePos = GetSafehouseDropoffPos();
            // Place vehicle delivery bay right outside the Safehouse +Z entrance driveway
            Vector3 deliveryPos = safehousePos + new Vector3(0f, 0f, 12f);
            deliveryPos.y = SampleGroundY(deliveryPos);

            CurrentObjective = SpawnObjectiveMarker(
                "Obj_GarageHeist_SafehouseDelivery",
                "阶段4：驶入安全屋交车区自动结算",
                ContractStage.Settlement,
                deliveryPos,
                interactRadius: 6.5f,
                isLootCrate: false,
                beaconColor: new Color(0.2f, 0.98f, 0.72f));
        }

        private void HandleHeistRoadblockBreached(string nodeId, RealisticVehicleController vehicle, float impactSpeed)
        {
            if (!HasActiveWorldContract || !IsGarageHeistActive) return;
            if (CurrentStage != ContractStage.Escape) return;
            if (_heistTargetVehicle != null && vehicle != null && vehicle != _heistTargetVehicle) return;

            IsHeistRoadblockBreached = true;
            HeistRoadblockBreachCount++;
            AdvanceEscapeToSettlement("HeistRoadblockBreached:" + nodeId);
        }

        private void HandleHeistVehicleDisabled(RealisticVehicleController vehicle, VehicleState newState)
        {
            if (!HasActiveWorldContract || !IsGarageHeistActive) return;
            if (vehicle != _heistTargetVehicle) return;
            FailHeistVehicleDestroyed();
        }

        private void SpawnBreachBurstVfx(Vector3 worldPos, Color sparkColor)
        {
            var vfxGo = new GameObject("GarageHeist_BreachVFX");
            vfxGo.SetActive(false);
            vfxGo.transform.SetParent(_worldContractsRoot, false);
            vfxGo.transform.position = worldPos;

            var flash = vfxGo.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.color = sparkColor;
            flash.range = 14f;
            flash.intensity = 20f;
            flash.shadows = LightShadows.None;

            var ps = vfxGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 0.55f;
            main.loop = false;
            main.startLifetime = 0.45f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.24f);
            main.startColor = sparkColor;
            main.gravityModifier = 1.1f;
            main.maxParticles = 40;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 28) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.5f;

            var psRenderer = ps.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null)
            {
                var mat = RealisticAssetCatalog.CreateEmissiveMaterial("Mat_HeistSpark", sparkColor, sparkColor, 3.2f, _assetCatalog);
                if (mat != null) psRenderer.sharedMaterial = mat;
            }

            vfxGo.SetActive(true);
            ps.Play();
            _spawnedObjects.Add(vfxGo);
            if (Application.isPlaying) Destroy(vfxGo, 1.2f);
        }

        private static GameObject CreateDoorPart(
            Transform parent,
            string name,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            bool withCollider)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            if (mat != null)
            {
                var r = part.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = mat;
            }
            if (!withCollider)
            {
                var col = part.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
            }
            return part;
        }

        private CityRoadblockDirector ResolveRoadblockDirector()
        {
            if (_roadblockDirector == null)
            {
                _roadblockDirector = NeonDistrictBootstrap.Instance != null && NeonDistrictBootstrap.Instance.RoadblockDirector != null
                    ? NeonDistrictBootstrap.Instance.RoadblockDirector
                    : FindFirstObjectByType<CityRoadblockDirector>();
            }
            return _roadblockDirector;
        }

        private PlayerVehicleMountController ResolveVehicleMountController()
        {
            if (_vehicleMountController == null)
            {
                _vehicleMountController = FindFirstObjectByType<PlayerVehicleMountController>();
            }
            return _vehicleMountController;
        }

        private static ContractMissionKind ResolveMissionKind(string contractId)
        {
            if (string.Equals(contractId, ContractStateMachine.ShadowTrailContractId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(contractId, "ShadowTrail", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(contractId, "暗线追踪", StringComparison.OrdinalIgnoreCase))
            {
                return ContractMissionKind.ShadowTrail;
            }
            if (string.Equals(contractId, ContractStateMachine.GarageHeistContractId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(contractId, "BlackMarketGarageHeist", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(contractId, "GarageHeist", StringComparison.OrdinalIgnoreCase))
            {
                return ContractMissionKind.BlackMarketGarageHeist;
            }
            if (string.Equals(contractId, "contract_dock_infiltration", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(contractId, "IndustrialStronghold", StringComparison.OrdinalIgnoreCase))
            {
                return ContractMissionKind.IndustrialStronghold;
            }
            if (string.Equals(contractId, "contract_alley_intercept", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(contractId, "HighWantedBreakout", StringComparison.OrdinalIgnoreCase))
            {
                return ContractMissionKind.HighWantedBreakout;
            }
            return ContractMissionKind.EncryptedConvoy;
        }

        private static Vector3 GetDistrictAnchorPos(ContractMissionKind kind)
        {
            if (kind == ContractMissionKind.BlackMarketGarageHeist)
            {
                return new Vector3(-14f, NeonDistrictWorldBuilder.SidewalkHeight, 20f);
            }

            string anchorName;
            Vector3 fallback;
            switch (kind)
            {
                case ContractMissionKind.IndustrialStronghold:
                    anchorName = "Anchor_" + NeonDistrictWorldBuilder.AnchorIndustrial;
                    fallback = new Vector3(-42f, NeonDistrictWorldBuilder.SidewalkHeight, -42f);
                    break;
                case ContractMissionKind.HighWantedBreakout:
                    anchorName = "Anchor_" + NeonDistrictWorldBuilder.AnchorResidential;
                    fallback = new Vector3(-38f, NeonDistrictWorldBuilder.SidewalkHeight, 38f);
                    break;
                default:
                    anchorName = "Anchor_" + NeonDistrictWorldBuilder.AnchorCommercial;
                    fallback = new Vector3(36f, NeonDistrictWorldBuilder.SidewalkHeight, 36f);
                    break;
            }

            var anchorObj = GameObject.Find(anchorName);
            return anchorObj != null ? anchorObj.transform.position : fallback;
        }

        private static Vector3 GetSafehouseDropoffPos()
        {
            var anchorObj = GameObject.Find("Anchor_" + NeonDistrictWorldBuilder.AnchorSafehouse);
            return anchorObj != null
                ? anchorObj.transform.position
                : new Vector3(34f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -30f);
        }

        private static float SampleGroundY(Vector3 pos)
        {
            if (Physics.Raycast(pos + Vector3.up * 4f, Vector3.down, out var hit, 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                return hit.point.y;
            }
            return 0f;
        }

        private void OnDestroy()
        {
            CleanupAllWorldContractObjects();
        }
    }
}
