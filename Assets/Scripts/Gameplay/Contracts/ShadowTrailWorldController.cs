using System;
using System.Collections.Generic;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonDistrict.Gameplay.Contracts
{
    [Serializable]
    public struct ShadowTrailWorldSnapshot
    {
        public bool IsActive;
        public string ContractId;
        public string RunId;
        public ShadowTrailStage Stage;
        public ShadowTrailTargetBehavior TargetBehavior;
        public ShadowTrailDeliveryChoice DeliveryChoice;
        public float DistanceToTargetMeters;
        public bool HasLineOfSight;
        public float SuspicionMeter;
        public float SuspicionNormalized;
        public float LostContactTimer;
        public float LostContactLimitSeconds;
        public float InvestigationProgress;
        public bool IsTooCloseWarning;
        public bool IsTooFarWarning;
        public bool IsTargetLost;
        public bool IsTargetAlertedEscape;
        public bool CanRetryTailing;
        public bool IsChoicePending;
        public bool IsInCoverSpot;
        public bool HasTargetVehicle;
        public Vector3 TargetPosition;
        public Vector3 ObjectivePosition;
        public string ObjectiveLabelZh;
        public string StatusMessageZh;
        public int RetryCount;
    }

    /// <summary>
    /// World runtime controller for the "Shadow Trail" (暗线追踪) contract.
    /// Drives accept -> tailing (distance, LOS, suspicion, lost contact + retry) -> stealth investigation
    /// -> intel acquired -> Employer / RivalFaction delivery choice -> extraction settlement.
    /// </summary>
    public sealed class ShadowTrailWorldController : MonoBehaviour
    {
        private const float InvestigationRangeMeters = 24f;
        private const float DealAlertCloseMeters = 9f;

        private ContractStateMachine _stateMachine;
        private ExternalConfigCatalog _configCatalog;
        private ShadowTrailConfig _stConfig;
        private WantedPursuitDirector _wantedDirector;
        private ThirdPersonPlayerRig _playerRig;
        private RealisticAssetCatalog _assetCatalog;
        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private PlayerVehicleMountController _vehicleMountController;
        private NeonDistrictCoverAndLandmarks _coverAndLandmarks;

        private Transform _entitiesRoot;
        private readonly List<GameObject> _spawnedObjects = new List<GameObject>();
        private ShadowTrailTargetVehicle _targetVehicle;
        private ShadowTrailContractState _runtimeState;
        private ContractWorldObjective _currentObjective;

        private int _opSerial;
        private bool _isActive;
        private float _distanceToTarget;
        private bool _hasLineOfSight;
        private bool _isTooCloseWarning;
        private bool _isTooFarWarning;
        private bool _isTargetLost;
        private bool _isTargetAlertedEscape;
        private bool _isInCoverSpot;
        private int _retryCount;
        private string _statusMessageZh = string.Empty;

        public bool IsActive => _isActive && _stateMachine != null && _stateMachine.HasActiveContract &&
                                string.Equals(_stateMachine.ActiveContract.ContractId, ContractStateMachine.ShadowTrailContractId, StringComparison.OrdinalIgnoreCase);
        public ShadowTrailStage CurrentStage => IsActive ? _stateMachine.ActiveContract.ShadowTrailStage : ShadowTrailStage.Available;
        public ShadowTrailTargetVehicle TargetVehicle => _targetVehicle;
        public NeonDistrictCoverAndLandmarks CoverAndLandmarks => _coverAndLandmarks;
        public ContractWorldObjective CurrentObjective => _currentObjective;
        public float SuspicionMeter => _runtimeState != null ? (float)_runtimeState.Suspicion : 0f;
        public float LostContactTimer => _runtimeState != null ? (float)_runtimeState.TargetLostSeconds : 0f;
        public float InvestigationProgress => _runtimeState != null ? (float)_runtimeState.InvestigationProgress : 0f;
        public bool IsTooCloseWarning => _isTooCloseWarning;
        public bool IsTooFarWarning => _isTooFarWarning;
        public bool IsTargetLost => _isTargetLost;
        public bool IsTargetAlertedEscape => _isTargetAlertedEscape;
        public bool CanRetryTailing => IsActive && CurrentStage == ShadowTrailStage.Tailing && (_isTargetLost || _isTargetAlertedEscape);
        public bool IsChoicePending => IsActive && CurrentStage == ShadowTrailStage.ChoicePending;
        public int RetryCount => _retryCount;
        public int SpawnedObjectCount => _spawnedObjects.Count;
        public string StatusMessageZh => _statusMessageZh;

        public event Action<ActiveContractState, string> OnStageChanged;
        public event Action<string> OnTailingLostOrAlerted;
        public event Action<ActiveContractState> OnDeliveryChoicePrompted;
        public event Action<ActiveContractState, bool> OnShadowTrailEnded;

        public void Initialize(
            ContractStateMachine stateMachine,
            ExternalConfigCatalog configCatalog,
            WantedPursuitDirector wantedDirector,
            ThirdPersonPlayerRig playerRig,
            RealisticAssetCatalog assetCatalog,
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null,
            PlayerVehicleMountController vehicleMountController = null)
        {
            _stateMachine = stateMachine ?? throw new ArgumentNullException(nameof(stateMachine));
            _configCatalog = configCatalog ?? throw new ArgumentNullException(nameof(configCatalog));
            _stConfig = (_configCatalog.Data != null && _configCatalog.Data.ShadowTrail != null)
                ? _configCatalog.Data.ShadowTrail
                : new ShadowTrailConfig();
            _wantedDirector = wantedDirector;
            _playerRig = playerRig;
            _assetCatalog = assetCatalog ?? RealisticAssetCatalog.LoadOrCreateRuntime();
            _focusState = focusState;
            _audioController = audioController;
            _vehicleMountController = vehicleMountController;

            if (_entitiesRoot == null)
            {
                var go = new GameObject("ShadowTrail_ActiveEntities");
                go.transform.SetParent(transform, false);
                _entitiesRoot = go.transform;
            }
        }

        public void BindVehicleMountController(PlayerVehicleMountController mountController)
        {
            _vehicleMountController = mountController;
        }

        public bool StartOrRestoreActiveContract()
        {
            if (_stateMachine == null || !_stateMachine.HasActiveContract)
            {
                return false;
            }

            ActiveContractState active = _stateMachine.ActiveContract;
            if (!string.Equals(active.ContractId, ContractStateMachine.ShadowTrailContractId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            CleanupEntities();
            _coverAndLandmarks = NeonDistrictCoverAndLandmarks.EnsureInWorld(null, _assetCatalog);
            _runtimeState = active.ShadowTrail != null
                ? active.ShadowTrail.Clone()
                : new ShadowTrailContractState
                {
                    Stage = active.ShadowTrailStage,
                    EmployerFactionId = active.FactionId,
                    RivalFactionId = active.RivalFactionId
                };

            _isActive = true;
            _isTooCloseWarning = false;
            _isTooFarWarning = false;
            _isTargetLost = false;
            _isTargetAlertedEscape = false;

            switch (active.ShadowTrailStage)
            {
                case ShadowTrailStage.Accepted:
                    SpawnTargetVehicle(enableMovement: false);
                    SpawnAcceptedObjective();
                    _statusMessageZh = "已接取「暗线追踪」：前往目标车辆附近开始驾车尾随 [E]";
                    break;

                case ShadowTrailStage.Tailing:
                    SpawnTargetVehicle(enableMovement: true);
                    UpdateTailingObjective();
                    _statusMessageZh = "驾车尾随目标车辆：保持安全距离，避免引起怀疑或跟丢";
                    break;

                case ShadowTrailStage.StealthInvestigate:
                    SpawnTargetVehicle(enableMovement: false);
                    _targetVehicle.ForceArriveAtDealSite();
                    SpawnDealSiteScene();
                    SpawnStealthInvestigateObjective();
                    _statusMessageZh = "目标已抵达神秘交易点：前往隐蔽掩体位蹲伏侦察获取情报";
                    break;

                case ShadowTrailStage.IntelAcquired:
                    _stateMachine.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, NextKey("choice_prompt"));
                    EnterChoicePendingState();
                    break;

                case ShadowTrailStage.ChoicePending:
                    EnterChoicePendingState();
                    break;

                case ShadowTrailStage.Extracting:
                    SpawnExtractionObjective(active.ShadowTrailChoice);
                    _statusMessageZh = active.ShadowTrailChoice == ShadowTrailDeliveryChoice.DeliverToEmployer
                        ? "携带情报撤离：前往街区商会雇主交付点结算 [E]"
                        : "携带情报撤离：前往工业辛迪加黑市收购点结算 [E]";
                    break;
            }

            OnStageChanged?.Invoke(_stateMachine.ActiveContract, _statusMessageZh);
            return true;
        }

        public ContractOperationResult BeginTailing()
        {
            if (!IsActive)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active ShadowTrail contract.");
            }
            if (CurrentStage == ShadowTrailStage.Tailing)
            {
                return ContractOperationResult.Success(_stateMachine.ActiveContract);
            }
            if (CurrentStage != ShadowTrailStage.Accepted)
            {
                return ContractOperationResult.Failure(ContractErrors.InvalidStageTransition, "Cannot begin tailing from " + CurrentStage);
            }

            var res = _stateMachine.AdvanceShadowTrailStage(ShadowTrailStage.Tailing, NextKey("begin_tail"));
            if (!res.Ok) return res;

            _runtimeState.Stage = ShadowTrailStage.Tailing;
            _runtimeState.Suspicion = 0.0;
            _runtimeState.TargetLostSeconds = 0.0;
            _runtimeState.TargetBehavior = ShadowTrailTargetBehavior.Normal;
            _isTargetLost = false;
            _isTargetAlertedEscape = false;

            if (_targetVehicle == null)
            {
                SpawnTargetVehicle(enableMovement: true);
            }
            else
            {
                _targetVehicle.SetMovementEnabled(true);
            }

            ClearCurrentObjectiveVisual();
            UpdateTailingObjective();
            _audioController?.PlayInteract();
            _statusMessageZh = "尾随开始：与目标保持 18m-50m 安全距离，过近将引起怀疑，过远将倒计时跟丢";
            OnStageChanged?.Invoke(res.Contract, _statusMessageZh);
            return res;
        }

        public bool RetryTailing()
        {
            if (!CanRetryTailing)
            {
                return false;
            }

            _retryCount++;
            _isTargetLost = false;
            _isTargetAlertedEscape = false;
            _isTooCloseWarning = false;
            _isTooFarWarning = false;

            _runtimeState.Suspicion = 0.0;
            _runtimeState.TargetLostSeconds = 0.0;
            _runtimeState.TargetBehavior = ShadowTrailTargetBehavior.Normal;
            _runtimeState.TargetAlerted = false;
            _runtimeState.FailReason = string.Empty;

            if (_targetVehicle == null)
            {
                SpawnTargetVehicle(enableMovement: true);
            }
            else
            {
                _targetVehicle.ResetToRouteStart(enableMovement: true);
            }

            UpdateTailingObjective();
            _audioController?.PlayUiToggle();
            _statusMessageZh = $"已重置尾随追踪（第 {_retryCount} 次重试）：重新保持安全距离尾随目标";
            OnStageChanged?.Invoke(_stateMachine.ActiveContract, _statusMessageZh);
            return true;
        }

        public ContractOperationResult ForceArriveAtDealSiteAndStartInvestigation()
        {
            if (!IsActive || CurrentStage != ShadowTrailStage.Tailing)
            {
                return ContractOperationResult.Failure(ContractErrors.InvalidStageTransition, "Not in Tailing stage.");
            }
            if (_targetVehicle != null)
            {
                _targetVehicle.ForceArriveAtDealSite();
            }
            return TransitionToStealthInvestigate();
        }

        public ContractOperationResult SelectDeliveryChoice(ShadowTrailDeliveryChoice choice, string idempotencyKey = null)
        {
            if (!IsActive)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active ShadowTrail contract.");
            }

            if (CurrentStage == ShadowTrailStage.IntelAcquired)
            {
                _stateMachine.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, NextKey("auto_choice_pending"));
            }

            if (CurrentStage != ShadowTrailStage.ChoicePending)
            {
                return ContractOperationResult.Failure(ContractErrors.InvalidStageTransition, "Not in ChoicePending stage: " + CurrentStage);
            }

            string key = string.IsNullOrWhiteSpace(idempotencyKey) ? NextKey("choice_" + choice) : idempotencyKey;
            var res = _stateMachine.ChooseShadowTrailDelivery(choice, key);
            if (!res.Ok) return res;

            _runtimeState.Stage = ShadowTrailStage.Extracting;
            _runtimeState.DeliveryChoice = choice;

            if (choice == ShadowTrailDeliveryChoice.SellToRival && _wantedDirector != null)
            {
                _wantedDirector.ReportContractHeat(1, "ShadowTrailBetrayalHeat");
            }

            ClearCurrentObjectiveVisual();
            SpawnExtractionObjective(choice);
            _audioController?.PlayInteract();
            _statusMessageZh = choice == ShadowTrailDeliveryChoice.DeliverToEmployer
                ? "已选择交付雇主（街区商会）：前往商业广场交付点撤离结算 [E]"
                : "已选择出售敌对势力（工业辛迪加）：前往工业码头黑市点撤离结算 [E]";
            OnStageChanged?.Invoke(res.Contract, _statusMessageZh);
            return res;
        }

        public ContractOperationResult CompleteExtractionAndSettle(string idempotencyKey = null)
        {
            if (!IsActive)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active ShadowTrail contract.");
            }
            if (CurrentStage != ShadowTrailStage.Extracting)
            {
                return ContractOperationResult.Failure(ContractErrors.InvalidStageTransition, "Not in Extracting stage: " + CurrentStage);
            }

            ActiveContractState active = _stateMachine.ActiveContract;
            string key = string.IsNullOrWhiteSpace(idempotencyKey) ? NextKey("settle") : idempotencyKey;
            var res = _stateMachine.SettleShadowTrail(active.RunId, key);
            if (!res.Ok) return res;

            _statusMessageZh = $"「暗线追踪」结算完成：合法奖金 +¥{res.CleanRewardPaid}，黑钱 +¥{res.DirtyRewardPaid}";
            CleanupEntities();
            _audioController?.PlayInteract();
            OnShadowTrailEnded?.Invoke(res.Contract, true);
            return res;
        }

        public void StepSimulation(float dt)
        {
            if (!IsActive || dt <= 0f) return;

            Vector3 observerPos = GetPlayerObserverPosition();
            _isInCoverSpot = _coverAndLandmarks != null && _coverAndLandmarks.IsPointInCover(observerPos, 1.8f);

            switch (CurrentStage)
            {
                case ShadowTrailStage.Accepted:
                    if (_targetVehicle != null)
                    {
                        _distanceToTarget = Vector3.Distance(observerPos, _targetVehicle.Position);
                        _hasLineOfSight = CheckLineOfSight(observerPos, _targetVehicle.Position);
                        if (_distanceToTarget <= 36f)
                        {
                            BeginTailing();
                        }
                    }
                    break;

                case ShadowTrailStage.Tailing:
                    StepTailing(dt, observerPos);
                    break;

                case ShadowTrailStage.StealthInvestigate:
                    StepStealthInvestigation(dt, observerPos);
                    break;

                case ShadowTrailStage.Extracting:
                    CheckExtractionAutoArrive(observerPos);
                    break;
            }
        }

        public bool TryInteractWithCurrentObjective()
        {
            if (!IsActive) return false;

            if (CanRetryTailing)
            {
                return RetryTailing();
            }

            if (_currentObjective == null) return false;
            Vector3 observerPos = GetPlayerObserverPosition();
            if (Vector3.Distance(observerPos, _currentObjective.WorldPosition) > _currentObjective.InteractRadius)
            {
                return false;
            }

            switch (CurrentStage)
            {
                case ShadowTrailStage.Accepted:
                    return BeginTailing().Ok;
                case ShadowTrailStage.Extracting:
                    return CompleteExtractionAndSettle().Ok;
                default:
                    return false;
            }
        }

        public ShadowTrailWorldSnapshot GetShadowTrailSnapshot()
        {
            ActiveContractState active = IsActive ? _stateMachine.ActiveContract : null;
            float failThreshold = _stConfig != null && _stConfig.AlertFailSuspicionThreshold > 0.0
                ? (float)_stConfig.AlertFailSuspicionThreshold
                : 100f;
            float loseLimit = _stConfig != null && _stConfig.LoseTargetSeconds > 0.0
                ? (float)_stConfig.LoseTargetSeconds
                : 15f;

            return new ShadowTrailWorldSnapshot
            {
                IsActive = IsActive,
                ContractId = active != null ? active.ContractId : string.Empty,
                RunId = active != null ? active.RunId : string.Empty,
                Stage = active != null ? active.ShadowTrailStage : ShadowTrailStage.Available,
                TargetBehavior = _targetVehicle != null
                    ? _targetVehicle.CurrentBehavior
                    : (_runtimeState != null ? _runtimeState.TargetBehavior : ShadowTrailTargetBehavior.Normal),
                DeliveryChoice = active != null ? active.ShadowTrailChoice : ShadowTrailDeliveryChoice.None,
                DistanceToTargetMeters = _distanceToTarget,
                HasLineOfSight = _hasLineOfSight,
                SuspicionMeter = SuspicionMeter,
                SuspicionNormalized = Mathf.Clamp01(SuspicionMeter / failThreshold),
                LostContactTimer = LostContactTimer,
                LostContactLimitSeconds = loseLimit,
                InvestigationProgress = InvestigationProgress,
                IsTooCloseWarning = _isTooCloseWarning,
                IsTooFarWarning = _isTooFarWarning,
                IsTargetLost = _isTargetLost,
                IsTargetAlertedEscape = _isTargetAlertedEscape,
                CanRetryTailing = CanRetryTailing,
                IsChoicePending = IsChoicePending,
                IsInCoverSpot = _isInCoverSpot,
                HasTargetVehicle = _targetVehicle != null,
                TargetPosition = _targetVehicle != null ? _targetVehicle.Position : Vector3.zero,
                ObjectivePosition = _currentObjective != null ? _currentObjective.WorldPosition : Vector3.zero,
                ObjectiveLabelZh = _currentObjective != null ? _currentObjective.LabelZh : string.Empty,
                StatusMessageZh = _statusMessageZh,
                RetryCount = _retryCount
            };
        }

        public void CleanupEntities()
        {
            _isActive = false;
            _isTooCloseWarning = false;
            _isTooFarWarning = false;
            _isTargetLost = false;
            _isTargetAlertedEscape = false;
            _isInCoverSpot = false;
            _distanceToTarget = 0f;
            _hasLineOfSight = false;
            _currentObjective = null;
            _targetVehicle = null;
            _runtimeState = null;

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
            if (!IsActive) return;

            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                StepSimulation(dt);
            }

            if (_focusState != null && !_focusState.IsGameplayInputEnabled) return;

            var kb = Keyboard.current;
            if (kb == null) return;

            if (CanRetryTailing && kb.rKey.wasPressedThisFrame)
            {
                RetryTailing();
                return;
            }

            if (IsChoicePending)
            {
                if (kb.digit1Key.wasPressedThisFrame)
                {
                    SelectDeliveryChoice(ShadowTrailDeliveryChoice.DeliverToEmployer);
                    return;
                }
                if (kb.digit2Key.wasPressedThisFrame)
                {
                    SelectDeliveryChoice(ShadowTrailDeliveryChoice.SellToRival);
                    return;
                }
            }
        }

        private void StepTailing(float dt, Vector3 observerPos)
        {
            if (_targetVehicle == null) return;

            _targetVehicle.StepMovement(dt, observerPos);
            _distanceToTarget = Vector3.Distance(observerPos, _targetVehicle.Position);
            _hasLineOfSight = CheckLineOfSight(observerPos, _targetVehicle.Position);

            if (_currentObjective != null)
            {
                _currentObjective.WorldPosition = _targetVehicle.Position;
            }

            if (_isTargetLost || _isTargetAlertedEscape)
            {
                return;
            }

            // If LOS is obstructed while beyond optimal range, treat effective distance as too far so lost-contact counts up
            double effectiveDistance = _distanceToTarget;
            if (!_hasLineOfSight && _distanceToTarget > _stConfig.OptimalMaxDistance)
            {
                effectiveDistance = Math.Max(_distanceToTarget, _stConfig.TooFarDistance + 1.0);
            }

            ShadowTrailTailingStepResult step = ShadowTrailContractModel.EvaluateTailingStep(
                _runtimeState,
                effectiveDistance,
                dt,
                _stConfig);

            _isTooCloseWarning = step.TooClose;
            _isTooFarWarning = step.TooFar;
            _targetVehicle.ApplyBehavior(step.TargetBehavior);

            if (step.FailedBySuspicion)
            {
                _isTargetAlertedEscape = true;
                _statusMessageZh = "目标发现被跟踪并加速逃离！按 [R] 重试尾随追踪";
                OnTailingLostOrAlerted?.Invoke("TargetAlertedAndEscaped");
                return;
            }

            if (step.FailedByLostTarget)
            {
                _isTargetLost = true;
                _targetVehicle.SetMovementEnabled(false);
                _statusMessageZh = "与目标距离过远已跟丢！按 [R] 重试尾随追踪";
                OnTailingLostOrAlerted?.Invoke("TargetLost");
                return;
            }

            if (step.TooClose)
            {
                _statusMessageZh = step.TargetBehavior == ShadowTrailTargetBehavior.Rerouting
                    ? "警告：目标已起疑并临时变道！立即拉开距离"
                    : "警告：距离目标过近，怀疑度快速上升！";
            }
            else if (step.TooFar)
            {
                float remain = Mathf.Max(0f, (float)(_stConfig.LoseTargetSeconds - step.TargetLostSeconds));
                _statusMessageZh = $"警告：距离目标过远，{remain:F1}s 后跟丢！";
            }
            else if (step.TargetBehavior == ShadowTrailTargetBehavior.Rerouting)
            {
                _statusMessageZh = "目标已改变既定路口路线，继续保持安全距离尾随";
            }

            if (_targetVehicle.HasArrivedAtDealSite)
            {
                TransitionToStealthInvestigate();
            }
        }

        private ContractOperationResult TransitionToStealthInvestigate()
        {
            var res = _stateMachine.AdvanceShadowTrailStage(ShadowTrailStage.StealthInvestigate, NextKey("stealth_investigate"));
            if (!res.Ok) return res;

            _runtimeState.Stage = ShadowTrailStage.StealthInvestigate;
            _runtimeState.InvestigationProgress = 0.0;
            _runtimeState.IntelAcquired = false;
            _isTooCloseWarning = false;
            _isTooFarWarning = false;

            ClearCurrentObjectiveVisual();
            SpawnDealSiteScene();
            SpawnStealthInvestigateObjective();
            _audioController?.PlayInteract();
            _statusMessageZh = "目标已抵达神秘交易点：靠近掩体并蹲伏 [C] 隐蔽观察获取情报";
            OnStageChanged?.Invoke(res.Contract, _statusMessageZh);
            return res;
        }

        private void StepStealthInvestigation(float dt, Vector3 observerPos)
        {
            Vector3 dealPos = _coverAndLandmarks != null
                ? _coverAndLandmarks.GetLandmarkPosition(WorldLandmarkKind.ShadowTrailDealSite, new Vector3(-42f, 0.12f, -24f))
                : new Vector3(-42f, 0.12f, -24f);

            float distToDeal = Vector3.Distance(observerPos, dealPos);
            _distanceToTarget = distToDeal;
            _hasLineOfSight = CheckLineOfSight(observerPos, dealPos + Vector3.up * 1.1f);

            bool isCrouching = _playerRig != null && _playerRig.IsCrouching;
            bool stealthPosture = isCrouching || _isInCoverSpot;
            bool inRange = distToDeal <= InvestigationRangeMeters && distToDeal >= 3.0f;

            if (distToDeal < DealAlertCloseMeters && !stealthPosture)
            {
                _isTooCloseWarning = true;
                _statusMessageZh = "距离交易现场过近且未隐蔽！请蹲伏 [C] 或退回掩体";
                return;
            }

            _isTooCloseWarning = false;
            bool isStealthInRange = inRange && stealthPosture;
            bool acquired = ShadowTrailContractModel.EvaluateInvestigationStep(_runtimeState, isStealthInRange, dt, _stConfig);

            if (isStealthInRange && !acquired)
            {
                int pct = Mathf.RoundToInt((float)_runtimeState.InvestigationProgress * 100f);
                _statusMessageZh = $"隐蔽调查中... 情报采集进度 {pct}%";
            }

            if (acquired)
            {
                var intelRes = _stateMachine.AdvanceShadowTrailStage(ShadowTrailStage.IntelAcquired, NextKey("intel_acquired"));
                if (intelRes.Ok)
                {
                    _stateMachine.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, NextKey("choice_pending"));
                    EnterChoicePendingState();
                }
            }
        }

        private void EnterChoicePendingState()
        {
            _runtimeState.Stage = ShadowTrailStage.ChoicePending;
            _runtimeState.IntelAcquired = true;
            _runtimeState.InvestigationProgress = 1.0;

            ClearCurrentObjectiveVisual();
            _audioController?.PlayUiToggle();
            _statusMessageZh = "已获取神秘交易情报！选择交付对象：[1] 交付雇主（街区商会） / [2] 出售给敌对势力（工业辛迪加）";
            OnStageChanged?.Invoke(_stateMachine.ActiveContract, _statusMessageZh);
            OnDeliveryChoicePrompted?.Invoke(_stateMachine.ActiveContract);
        }

        private void CheckExtractionAutoArrive(Vector3 observerPos)
        {
            if (_currentObjective == null) return;
            float flatDist = Vector2.Distance(
                new Vector2(observerPos.x, observerPos.z),
                new Vector2(_currentObjective.WorldPosition.x, _currentObjective.WorldPosition.z));
            if (flatDist <= _currentObjective.InteractRadius && IsPlayerMountedInVehicle())
            {
                CompleteExtractionAndSettle();
            }
        }

        private void SpawnTargetVehicle(bool enableMovement)
        {
            if (_targetVehicle != null) return;

            var go = new GameObject("ShadowTrail_TargetVehicle");
            go.transform.SetParent(_entitiesRoot, false);
            _spawnedObjects.Add(go);

            var target = go.AddComponent<ShadowTrailTargetVehicle>();
            target.Initialize(
                _assetCatalog,
                _coverAndLandmarks != null ? _coverAndLandmarks.PrimaryShadowTrailRoute : null,
                _coverAndLandmarks != null ? _coverAndLandmarks.EvasiveShadowTrailRoute : null);
            target.SetMovementEnabled(enableMovement);
            _targetVehicle = target;
        }

        private void SpawnDealSiteScene()
        {
            if (_entitiesRoot.Find("ShadowTrail_DealContact_1") != null) return;

            Vector3 dealPos = _coverAndLandmarks != null
                ? _coverAndLandmarks.GetLandmarkPosition(WorldLandmarkKind.ShadowTrailDealSite, new Vector3(-42f, 0.12f, -24f))
                : new Vector3(-42f, 0.12f, -24f);

            SpawnDealContact("ShadowTrail_DealContact_1", dealPos + new Vector3(-1.2f, 0f, 0.8f), 110f);
            SpawnDealContact("ShadowTrail_DealContact_2", dealPos + new Vector3(1.2f, 0f, -0.6f), -70f);
        }

        private void SpawnDealContact(string name, Vector3 pos, float yaw)
        {
            var root = new GameObject(name);
            root.transform.SetParent(_entitiesRoot, false);
            root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            _spawnedObjects.Add(root);

            if (_assetCatalog != null && _assetCatalog.playerCharacterPrefab != null)
            {
                int unused = 0;
                var model = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    _assetCatalog.playerCharacterPrefab, root.transform, name + "_Model", pos, yaw, 1.78f, false, false, ref unused);
                if (model != null)
                {
                    foreach (var c in model.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                }
            }
            else
            {
                var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                capsule.name = name + "_Fallback";
                capsule.transform.SetParent(root.transform, false);
                capsule.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                capsule.transform.localScale = new Vector3(0.65f, 0.9f, 0.65f);
                var col = capsule.GetComponent<Collider>();
                if (col != null)
                {
                    if (Application.isPlaying) Destroy(col);
                    else DestroyImmediate(col);
                }
            }
        }

        private void SpawnAcceptedObjective()
        {
            Vector3 pos = _targetVehicle != null
                ? _targetVehicle.Position
                : (_coverAndLandmarks != null
                    ? _coverAndLandmarks.GetLandmarkPosition(WorldLandmarkKind.ShadowTrailStart, new Vector3(4f, 0.04f, -44f))
                    : new Vector3(4f, 0.04f, -44f));

            _currentObjective = CreateObjectiveMarker(
                "Obj_ShadowTrail_Start",
                "暗线追踪：靠近目标车辆开始尾随 [E]",
                ContractStage.Preparation,
                pos,
                interactRadius: 8f,
                beaconColor: new Color(1.0f, 0.78f, 0.14f));
        }

        private void UpdateTailingObjective()
        {
            Vector3 pos = _targetVehicle != null ? _targetVehicle.Position : new Vector3(4f, 0.04f, -44f);
            _currentObjective = new ContractWorldObjective
            {
                ObjectiveId = "Obj_ShadowTrail_TailTarget",
                LabelZh = "驾车尾随目标车辆（保持安全距离）",
                TargetStage = ContractStage.Execution,
                WorldPosition = pos,
                InteractRadius = 6f,
                RootObject = null,
                IsLootCrate = false
            };
        }

        private void SpawnStealthInvestigateObjective()
        {
            Vector3 vantagePos = _coverAndLandmarks != null
                ? _coverAndLandmarks.GetLandmarkPosition(WorldLandmarkKind.ShadowTrailStealthVantage, new Vector3(-28f, 0.12f, -22f))
                : new Vector3(-28f, 0.12f, -22f);

            _currentObjective = CreateObjectiveMarker(
                "Obj_ShadowTrail_StealthVantage",
                "隐蔽调查点：进入掩体或蹲伏 [C] 获取交易情报",
                ContractStage.Execution,
                vantagePos,
                interactRadius: 6.5f,
                beaconColor: new Color(0.25f, 0.96f, 0.62f));
        }

        private void SpawnExtractionObjective(ShadowTrailDeliveryChoice choice)
        {
            bool toEmployer = choice == ShadowTrailDeliveryChoice.DeliverToEmployer;
            WorldLandmarkKind kind = toEmployer
                ? WorldLandmarkKind.ShadowTrailEmployerDropoff
                : WorldLandmarkKind.ShadowTrailRivalDropoff;
            Vector3 fallback = toEmployer ? new Vector3(36f, 0.12f, 32f) : new Vector3(-42f, 0.12f, -46f);
            Vector3 dropoffPos = _coverAndLandmarks != null
                ? _coverAndLandmarks.GetLandmarkPosition(kind, fallback)
                : fallback;

            _currentObjective = CreateObjectiveMarker(
                toEmployer ? "Obj_ShadowTrail_EmployerDropoff" : "Obj_ShadowTrail_RivalDropoff",
                toEmployer ? "雇主情报交付点（街区商会）[E]" : "敌对势力黑市收购点（工业辛迪加）[E]",
                ContractStage.Settlement,
                dropoffPos,
                interactRadius: 7.0f,
                beaconColor: toEmployer ? new Color(0.15f, 0.88f, 1.0f) : new Color(1.0f, 0.34f, 0.14f));
        }

        private ContractWorldObjective CreateObjectiveMarker(
            string id,
            string labelZh,
            ContractStage stage,
            Vector3 worldPos,
            float interactRadius,
            Color beaconColor)
        {
            ClearCurrentObjectiveVisual();

            var root = new GameObject(id);
            root.transform.SetParent(_entitiesRoot, false);
            root.transform.position = worldPos;
            _spawnedObjects.Add(root);

            var mat = RealisticAssetCatalog.CreateEmissiveMaterial("Mat_" + id, beaconColor, beaconColor, 3.2f, _assetCatalog);
            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = id + "_Beacon";
            ring.transform.SetParent(root.transform, false);
            ring.transform.localPosition = new Vector3(0f, 1.35f, 0f);
            ring.transform.localScale = new Vector3(0.32f, 1.3f, 0.32f);
            if (mat != null) ring.GetComponent<Renderer>().sharedMaterial = mat;
            var col = ring.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            return new ContractWorldObjective
            {
                ObjectiveId = id,
                LabelZh = labelZh,
                TargetStage = stage,
                WorldPosition = worldPos,
                InteractRadius = interactRadius,
                RootObject = root,
                IsLootCrate = false
            };
        }

        private void ClearCurrentObjectiveVisual()
        {
            if (_currentObjective != null && _currentObjective.RootObject != null)
            {
                _spawnedObjects.Remove(_currentObjective.RootObject);
                _currentObjective.RootObject.SetActive(false);
                if (Application.isPlaying) Destroy(_currentObjective.RootObject);
                else DestroyImmediate(_currentObjective.RootObject);
            }
            _currentObjective = null;
        }

        private Vector3 GetPlayerObserverPosition()
        {
            if (_vehicleMountController != null && _vehicleMountController.IsMounted && _vehicleMountController.CurrentVehicle != null)
            {
                return _vehicleMountController.CurrentVehicle.transform.position;
            }
            if (_playerRig != null)
            {
                return _playerRig.transform.position;
            }
            return Vector3.zero;
        }

        private bool IsPlayerMountedInVehicle()
        {
            return _vehicleMountController != null && _vehicleMountController.IsMounted && _vehicleMountController.CurrentVehicle != null;
        }

        private bool CheckLineOfSight(Vector3 fromPos, Vector3 toPos)
        {
            Vector3 start = fromPos + Vector3.up * 1.45f;
            Vector3 end = toPos + Vector3.up * 1.15f;
            Vector3 dir = end - start;
            float dist = dir.magnitude;
            if (dist <= 0.5f) return true;

            if (Physics.Raycast(start, dir.normalized, out RaycastHit hit, dist - 0.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (_targetVehicle != null && hit.transform.IsChildOf(_targetVehicle.transform)) return true;
                if (_playerRig != null && hit.transform.IsChildOf(_playerRig.transform)) return true;
                if (_vehicleMountController != null && _vehicleMountController.CurrentVehicle != null &&
                    hit.transform.IsChildOf(_vehicleMountController.CurrentVehicle.transform)) return true;
                return false;
            }
            return true;
        }

        private string NextKey(string suffix)
        {
            string runId = _stateMachine != null && _stateMachine.ActiveContract != null
                ? _stateMachine.ActiveContract.RunId
                : "none";
            return $"st_{runId}_{suffix}_{++_opSerial}";
        }

        private void OnDestroy()
        {
            CleanupEntities();
        }
    }
}
