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
        HighWantedBreakout = 2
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

        private Transform _worldContractsRoot;
        private readonly List<GameObject> _spawnedObjects = new List<GameObject>();
        private readonly List<CombatTargetActor> _spawnedGuards = new List<CombatTargetActor>();
        private readonly List<PlayableGraph> _guardGraphs = new List<PlayableGraph>();
        private readonly List<ContractAlertZone> _alertZones = new List<ContractAlertZone>();

        private int _opSerial;
        private float _alarmFlashTimer;
        private ContractMissionKind _activeKind;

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
        public ContractApproach CurrentApproach => _stateMachine?.ActiveContract?.Approach ?? ContractApproach.None;
        public ContractMissionKind ActiveMissionKind => _activeKind;
        public ContractWorldObjective CurrentObjective { get; private set; }
        public float RemainingTimeSeconds { get; private set; }
        public bool IsAlarmActive { get; private set; }
        public bool IsLootCollected { get; private set; }
        public int ActiveSpawnedObjectCount => _spawnedObjects.Count;
        public int ActiveGuardCount => _spawnedGuards.Count;
        public int ActiveAlertZoneCount => _alertZones.Count;
        public string LastStatusMessage { get; private set; } = string.Empty;

        public event Action<ActiveContractState, string> OnContractWorldStageUpdated;
        public event Action<string, Vector3> OnSecurityAlarmTriggered;
        public event Action<ActiveContractState, bool> OnContractWorldEnded;

        public void Initialize(
            ContractStateMachine stateMachine,
            ExternalConfigCatalog configCatalog,
            PlayerCombatModel combatModel,
            WantedPursuitDirector wantedDirector,
            ThirdPersonPlayerRig playerRig,
            RealisticAssetCatalog assetCatalog,
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null)
        {
            _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
            _configCatalog = configCatalog ?? throw new ArgumentNullException(nameof(configCatalog));
            _combatModel = combatModel;
            _wantedDirector = wantedDirector;
            _playerRig = playerRig;
            _assetCatalog = assetCatalog;
            _focusState = focusState;
            _audioController = audioController;

            if (_worldContractsRoot == null)
            {
                var go = new GameObject("ContractWorld_ActiveEntities");
                go.transform.SetParent(transform, false);
                _worldContractsRoot = go.transform;
            }

            CleanupAllWorldContractObjects();

            if (HasActiveWorldContract)
            {
                RestoreWorldStateFromActiveContract(remainingTimeOverride: null);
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

            switch (active.Stage)
            {
                case ContractStage.Preparation:
                    SpawnPreparationScene(_activeKind, cfg);
                    LastStatusMessage = $"已恢复合约：{active.Title}（阶段：准备/踩点，[E]潜入 / [F]强攻）";
                    break;

                case ContractStage.Execution:
                    Vector3 siteCenter = GetDistrictAnchorPos(_activeKind);
                    SpawnAlertZone("AlertZone_" + active.ContractId, siteCenter, _activeKind == ContractMissionKind.IndustrialStronghold ? 10.5f : 8.5f);
                    SpawnContractGuard("Guard_" + active.ContractId + "_1", siteCenter + new Vector3(-4.5f, 0f, -3.5f));
                    SpawnContractGuard("Guard_" + active.ContractId + "_2", siteCenter + new Vector3(4.2f, 0f, -4.0f));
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
                    LastStatusMessage = active.Approach == ContractApproach.Assault
                        ? $"已恢复合约：{active.Title}（强攻执行中）"
                        : $"已恢复合约：{active.Title}（潜入执行中）";
                    break;

                case ContractStage.Escape:
                    SpawnEscapeObjective(_activeKind);
                    LastStatusMessage = $"已恢复合约：{active.Title}（逃逸撤离中）";
                    break;

                case ContractStage.Settlement:
                    SpawnSettlementDropoffObjective();
                    LastStatusMessage = $"已恢复合约：{active.Title}（前往安全屋交付结算）";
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

            SpawnPreparationScene(_activeKind, cfg);
            LastStatusMessage = $"已接取合约：{cfg.Title}（阶段：准备/踩点）";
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
            SpawnExecutionObjective(_activeKind, approach);

            if (approach == ContractApproach.Assault)
            {
                int heat = _activeKind == ContractMissionKind.IndustrialStronghold ? 3 : 2;
                TriggerSecurityAlarm("强攻分支触发安保警报", heat);
            }

            LastStatusMessage = approach == ContractApproach.Stealth
                ? "现场执行：潜入模式（避开警戒区，低调夺取目标箱）"
                : "现场执行：强攻模式（警报已拉响，强行夺取目标箱）";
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
            ContractOperationResult res = _stateMachine.AdvanceToEscape(contractId, reason);
            if (!res.Ok)
            {
                LastStatusMessage = res.ErrorMessage;
                return res;
            }

            IsLootCollected = true;
            ClearCurrentObjectiveVisual();
            _audioController?.PlayInteract();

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
            ContractOperationResult res = _stateMachine.AdvanceToSettlement(contractId, reason);
            if (!res.Ok)
            {
                LastStatusMessage = res.ErrorMessage;
                return res;
            }

            ClearCurrentObjectiveVisual();
            SpawnSettlementDropoffObjective();
            LastStatusMessage = "结算销赃：前往安全屋交付目标箱并完成结算";
            OnContractWorldStageUpdated?.Invoke(res.Contract, LastStatusMessage);
            return res;
        }

        public ContractOperationResult SettleActiveContract(string idempotencyKey = null)
        {
            if (!HasActiveWorldContract)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            string contractId = _stateMachine.ActiveContract.ContractId;
            string key = string.IsNullOrWhiteSpace(idempotencyKey)
                ? $"contract_settle_{contractId}_{++_opSerial}"
                : idempotencyKey;

            ContractOperationResult res = _stateMachine.SettleSuccess(contractId, key);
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
            if (!HasActiveWorldContract || CurrentObjective == null)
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
            if (kb != null && CurrentObjective != null && IsPlayerWithinCurrentObjective())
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

        private static ContractMissionKind ResolveMissionKind(string contractId)
        {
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
