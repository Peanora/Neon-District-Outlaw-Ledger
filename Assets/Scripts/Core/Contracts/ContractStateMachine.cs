using System;
using System.Collections.Generic;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;

namespace NeonDistrict.Core.Contracts
{
    public static class ContractErrors
    {
        public const string None = "";
        public const string UnknownContract = "UNKNOWN_CONTRACT";
        public const string ActiveContractAlreadyRunning = "ACTIVE_CONTRACT_ALREADY_RUNNING";
        public const string NoActiveContract = "NO_ACTIVE_CONTRACT";
        public const string ContractMismatch = "CONTRACT_MISMATCH";
        public const string InvalidStageTransition = "INVALID_STAGE_TRANSITION";
        public const string InvalidApproach = "INVALID_APPROACH";
        public const string InsufficientReputation = "INSUFFICIENT_REPUTATION";
        public const string VehicleNotDrivable = "VEHICLE_NOT_DRIVABLE";
        public const string RewardAlreadyClaimed = "REWARD_ALREADY_CLAIMED";
        public const string InvalidIdempotencyKey = "INVALID_IDEMPOTENCY_KEY";
    }

    public enum GarageHeistStage
    {
        None = 0,
        PowerSabotage = 1,
        BreachRollerDoor = 2,
        BreakoutRoadblock = 3,
        SafehouseDelivery = 4,
        Completed = 5,
        Failed = 6,
        Aborted = 7
    }

    public sealed class ActiveContractState
    {
        public string RunId { get; internal set; }
        public string ContractId { get; internal set; }
        public string Title { get; internal set; }
        public string FactionId { get; internal set; }
        public string RivalFactionId { get; internal set; }
        public ContractStage Stage { get; internal set; }
        public GarageHeistStage GarageHeistStage { get; internal set; }
        public ShadowTrailStage ShadowTrailStage { get; internal set; }
        public ShadowTrailDeliveryChoice ShadowTrailChoice { get; internal set; }
        public ShadowTrailContractState ShadowTrail { get; internal set; }
        public ContractApproach Approach { get; internal set; }
        public AccountType DepositAccount { get; internal set; }
        public long LockedDeposit { get; internal set; }
        public string InvolvedVehicleId { get; internal set; }
        public bool RewardClaimed { get; internal set; }
        public bool EscrowSettled { get; internal set; }
        public long DirtyRewardPaid { get; internal set; }
        public long CleanRewardPaid { get; internal set; }
        public long DepositForfeited { get; internal set; }
        public long DepositRefunded { get; internal set; }

        public ActiveContractState Clone()
        {
            return new ActiveContractState
            {
                RunId = RunId,
                ContractId = ContractId,
                Title = Title,
                FactionId = FactionId,
                RivalFactionId = RivalFactionId,
                Stage = Stage,
                GarageHeistStage = GarageHeistStage,
                ShadowTrailStage = ShadowTrailStage,
                ShadowTrailChoice = ShadowTrailChoice,
                ShadowTrail = ShadowTrail != null ? ShadowTrail.Clone() : null,
                Approach = Approach,
                DepositAccount = DepositAccount,
                LockedDeposit = LockedDeposit,
                InvolvedVehicleId = InvolvedVehicleId,
                RewardClaimed = RewardClaimed,
                EscrowSettled = EscrowSettled,
                DirtyRewardPaid = DirtyRewardPaid,
                CleanRewardPaid = CleanRewardPaid,
                DepositForfeited = DepositForfeited,
                DepositRefunded = DepositRefunded
            };
        }
    }

    public sealed class ContractOperationResult
    {
        public bool Ok { get; set; }
        public bool IsIdempotentReplay { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
        public ActiveContractState Contract { get; set; }
        public long DirtyRewardPaid { get; set; }
        public long CleanRewardPaid { get; set; }
        public long DepositRefunded { get; set; }
        public long DepositForfeited { get; set; }

        public static ContractOperationResult Success(ActiveContractState state, bool isReplay = false)
        {
            return new ContractOperationResult
            {
                Ok = true,
                IsIdempotentReplay = isReplay,
                ErrorCode = ContractErrors.None,
                ErrorMessage = string.Empty,
                Contract = state != null ? state.Clone() : null,
                DirtyRewardPaid = state != null ? state.DirtyRewardPaid : 0,
                CleanRewardPaid = state != null ? state.CleanRewardPaid : 0,
                DepositRefunded = state != null ? state.DepositRefunded : 0,
                DepositForfeited = state != null ? state.DepositForfeited : 0
            };
        }

        public static ContractOperationResult Failure(string errorCode, string message)
        {
            return new ContractOperationResult
            {
                Ok = false,
                IsIdempotentReplay = false,
                ErrorCode = errorCode ?? string.Empty,
                ErrorMessage = message ?? string.Empty,
                Contract = null
            };
        }
    }

    public sealed class ContractStateMachine
    {
        public const string GarageHeistContractId = "contract_garage_heist";
        public const string ShadowTrailContractId = "contract_shadow_trail";

        private static readonly Dictionary<string, string> ContractAliases =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "EncryptedConvoy", "contract_convoy_heist" },
                { "IndustrialStronghold", "contract_dock_infiltration" },
                { "HighWantedBreakout", "contract_alley_intercept" },
                { "BlackMarketGarageHeist", GarageHeistContractId },
                { "GarageHeist", GarageHeistContractId },
                { "ShadowTrail", ShadowTrailContractId },
                { "暗线追踪", ShadowTrailContractId }
            };

        private readonly ExternalConfigCatalog _catalog;
        private readonly AccountLedger _ledger;
        private readonly FactionReputationService _factionService;
        private readonly VehicleRegistry _vehicleRegistry;
        private readonly DomainEventLog _eventLog;
        private readonly TradePriceModifierService _tradePriceService;
        private readonly List<ActiveContractState> _history = new List<ActiveContractState>();
        private readonly Dictionary<string, ContractOperationResult> _idempotentOps =
            new Dictionary<string, ContractOperationResult>(StringComparer.Ordinal);
        private readonly Dictionary<string, ContractOperationResult> _settledByRunId =
            new Dictionary<string, ContractOperationResult>(StringComparer.Ordinal);
        private ActiveContractState _activeContract;
        private long _nextRunNumber = 1;

        public bool HasActiveContract
        {
            get { return _activeContract != null; }
        }

        public ActiveContractState ActiveContract
        {
            get { return _activeContract != null ? _activeContract.Clone() : null; }
        }

        public IReadOnlyList<ActiveContractState> History
        {
            get
            {
                var copy = new List<ActiveContractState>(_history.Count);
                for (int i = 0; i < _history.Count; i++)
                {
                    copy.Add(_history[i].Clone());
                }
                return copy.AsReadOnly();
            }
        }

        public ContractStateMachine(
            ExternalConfigCatalog catalog,
            AccountLedger ledger,
            FactionReputationService factionService = null,
            VehicleRegistry vehicleRegistry = null,
            DomainEventLog eventLog = null,
            TradePriceModifierService tradePriceService = null)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (ledger == null) throw new ArgumentNullException("ledger");

            _catalog = catalog;
            _ledger = ledger;
            _factionService = factionService;
            _vehicleRegistry = vehicleRegistry;
            _eventLog = eventLog ?? ledger.EventLog;
            _tradePriceService = tradePriceService;
        }

        public static bool IsLegalTransition(ContractStage from, ContractStage to)
        {
            switch (from)
            {
                case ContractStage.Inactive:
                    return to == ContractStage.Preparation;
                case ContractStage.Preparation:
                    return to == ContractStage.Execution || to == ContractStage.Aborted || to == ContractStage.Failed;
                case ContractStage.Execution:
                    return to == ContractStage.Escape || to == ContractStage.Aborted || to == ContractStage.Failed;
                case ContractStage.Escape:
                    return to == ContractStage.Settlement || to == ContractStage.Aborted || to == ContractStage.Failed;
                case ContractStage.Settlement:
                    return to == ContractStage.Completed || to == ContractStage.Aborted || to == ContractStage.Failed;
                default:
                    return false;
            }
        }

        public static bool IsLegalGarageHeistTransition(GarageHeistStage from, GarageHeistStage to)
        {
            switch (from)
            {
                case GarageHeistStage.PowerSabotage:
                    return to == GarageHeistStage.BreachRollerDoor || to == GarageHeistStage.Aborted || to == GarageHeistStage.Failed;
                case GarageHeistStage.BreachRollerDoor:
                    return to == GarageHeistStage.BreakoutRoadblock || to == GarageHeistStage.Aborted || to == GarageHeistStage.Failed;
                case GarageHeistStage.BreakoutRoadblock:
                    return to == GarageHeistStage.SafehouseDelivery || to == GarageHeistStage.Aborted || to == GarageHeistStage.Failed;
                case GarageHeistStage.SafehouseDelivery:
                    return to == GarageHeistStage.Completed || to == GarageHeistStage.Aborted || to == GarageHeistStage.Failed;
                default:
                    return false;
            }
        }

        public static bool IsLegalShadowTrailTransition(ShadowTrailStage from, ShadowTrailStage to)
        {
            return ShadowTrailContractModel.IsLegalTransition(from, to);
        }

        public string ResolveContractId(string contractId)
        {
            if (string.IsNullOrWhiteSpace(contractId))
            {
                return string.Empty;
            }

            ContractConfig cfg;
            if (_catalog.TryGetContract(contractId, out cfg))
            {
                return cfg.Id;
            }

            string mapped;
            if (ContractAliases.TryGetValue(contractId.Trim(), out mapped) && _catalog.TryGetContract(mapped, out cfg))
            {
                return cfg.Id;
            }

            return string.Empty;
        }

        public ContractOperationResult AcceptContract(
            string contractId,
            AccountType depositAccount,
            string idempotencyKey,
            string involvedVehicleId = "")
        {
            ContractOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            if (_activeContract != null)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.ActiveContractAlreadyRunning,
                    "Another contract is already active: " + _activeContract.ContractId);
            }

            string resolvedId = ResolveContractId(contractId);
            ContractConfig cfg;
            if (string.IsNullOrEmpty(resolvedId) || !_catalog.TryGetContract(resolvedId, out cfg))
            {
                return ContractOperationResult.Failure(ContractErrors.UnknownContract, "Unknown contract: " + contractId);
            }

            if (_factionService != null && !string.IsNullOrEmpty(cfg.FactionId))
            {
                FactionStanding standing;
                if (_factionService.TryGetStanding(cfg.FactionId, out standing) && standing.Reputation < cfg.MinReputation)
                {
                    return ContractOperationResult.Failure(
                        ContractErrors.InsufficientReputation,
                        "Reputation too low to accept contract " + cfg.Id + ".");
                }
            }

            if (!string.IsNullOrEmpty(involvedVehicleId) && _vehicleRegistry != null && !_vehicleRegistry.CanDrive(involvedVehicleId))
            {
                return ContractOperationResult.Failure(
                    ContractErrors.VehicleNotDrivable,
                    "Selected vehicle is not drivable: " + involvedVehicleId);
            }

            if (cfg.DepositAmount > 0)
            {
                LedgerResult lockRes = _ledger.LockEscrow(
                    depositAccount,
                    cfg.DepositAmount,
                    idempotencyKey,
                    "Contract deposit for " + cfg.Id);
                if (!lockRes.Ok)
                {
                    return ContractOperationResult.Failure(lockRes.ErrorCode, lockRes.ErrorMessage);
                }
            }

            bool isShadowTrail = IsShadowTrail(cfg.Id);
            _activeContract = new ActiveContractState
            {
                RunId = "run_" + (_nextRunNumber++).ToString("D6"),
                ContractId = cfg.Id,
                Title = cfg.Title,
                FactionId = cfg.FactionId,
                RivalFactionId = cfg.RivalFactionId,
                Stage = ContractStage.Preparation,
                GarageHeistStage = IsGarageHeist(cfg.Id) ? GarageHeistStage.PowerSabotage : GarageHeistStage.None,
                ShadowTrailStage = isShadowTrail ? ShadowTrailStage.Accepted : ShadowTrailStage.Available,
                ShadowTrailChoice = ShadowTrailDeliveryChoice.None,
                ShadowTrail = isShadowTrail
                    ? new ShadowTrailContractState
                    {
                        Stage = ShadowTrailStage.Accepted,
                        EmployerFactionId = cfg.FactionId,
                        RivalFactionId = cfg.RivalFactionId
                    }
                    : null,
                Approach = ContractApproach.None,
                DepositAccount = depositAccount,
                LockedDeposit = cfg.DepositAmount,
                InvolvedVehicleId = involvedVehicleId ?? string.Empty,
                RewardClaimed = false,
                EscrowSettled = cfg.DepositAmount == 0
            };

            LogStageEvent(_activeContract, ContractStage.Inactive, ContractStage.Preparation, idempotencyKey, "AcceptContract");
            var result = ContractOperationResult.Success(_activeContract);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        public ContractOperationResult BeginExecution(string contractId, ContractApproach approach, string reason = "")
        {
            if (approach != ContractApproach.Stealth && approach != ContractApproach.Assault)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidApproach,
                    "Execution approach must be Stealth or Assault.");
            }

            return AdvanceStage(contractId, ContractStage.Execution, approach, reason);
        }

        public ContractOperationResult AdvanceToEscape(string contractId, string reason = "")
        {
            return AdvanceStage(contractId, ContractStage.Escape, ContractApproach.None, reason);
        }

        public ContractOperationResult AdvanceToSettlement(string contractId, string reason = "")
        {
            return AdvanceStage(contractId, ContractStage.Settlement, ContractApproach.None, reason);
        }

        public ContractOperationResult AdvanceStage(
            string contractId,
            ContractStage nextStage,
            ContractApproach approach = ContractApproach.None,
            string reason = "")
        {
            ContractOperationResult activeCheck = ValidateActiveContract(contractId);
            if (activeCheck != null)
            {
                return activeCheck;
            }

            if (nextStage == ContractStage.Completed || nextStage == ContractStage.Aborted || nextStage == ContractStage.Failed)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "Use SettleSuccess or AbortOrFailContract for terminal contract stages.");
            }

            if (!IsLegalTransition(_activeContract.Stage, nextStage))
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "Illegal contract transition from " + _activeContract.Stage + " to " + nextStage + ".");
            }

            if (nextStage == ContractStage.Execution)
            {
                if (approach != ContractApproach.Stealth && approach != ContractApproach.Assault)
                {
                    return ContractOperationResult.Failure(
                        ContractErrors.InvalidApproach,
                        "Execution requires Stealth or Assault approach.");
                }
                _activeContract.Approach = approach;
            }

            ContractStage prev = _activeContract.Stage;
            _activeContract.Stage = nextStage;
            SyncGarageHeistStage(_activeContract);
            LogStageEvent(_activeContract, prev, nextStage, string.Empty, reason);
            return ContractOperationResult.Success(_activeContract);
        }

        public ContractOperationResult AdvanceGarageHeistStage(GarageHeistStage nextStage, string idempotencyKey)
        {
            ContractOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            ContractOperationResult activeCheck = ValidateActiveContract(GarageHeistContractId);
            if (activeCheck != null)
            {
                return activeCheck;
            }

            if (nextStage == GarageHeistStage.None || nextStage == GarageHeistStage.Aborted || nextStage == GarageHeistStage.Failed)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "Use AbortOrFailContract or FailContractVehicleDestroyed for abort/fail transitions.");
            }

            GarageHeistStage currentGarageStage = _activeContract.GarageHeistStage != GarageHeistStage.None
                ? _activeContract.GarageHeistStage
                : MapToGarageHeistStage(_activeContract.Stage);
            _activeContract.GarageHeistStage = currentGarageStage;

            if (!IsLegalGarageHeistTransition(currentGarageStage, nextStage))
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "Illegal garage heist transition from " + currentGarageStage + " to " + nextStage + ".");
            }

            if (nextStage == GarageHeistStage.Completed)
            {
                return SettleSuccess(GarageHeistContractId, idempotencyKey);
            }

            ContractStage prevStage = _activeContract.Stage;
            ContractStage mappedStage = MapFromGarageHeistStage(nextStage);
            _activeContract.Stage = mappedStage;
            _activeContract.GarageHeistStage = nextStage;
            LogStageEvent(_activeContract, prevStage, mappedStage, idempotencyKey, "GarageHeist:" + nextStage);

            var result = ContractOperationResult.Success(_activeContract);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        public ContractOperationResult AdvanceShadowTrailStage(
            ShadowTrailStage nextStage,
            string idempotencyKey,
            ShadowTrailDeliveryChoice choice = ShadowTrailDeliveryChoice.None)
        {
            ContractOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            ContractOperationResult activeCheck = ValidateActiveContract(ShadowTrailContractId);
            if (activeCheck != null)
            {
                return activeCheck;
            }

            if (nextStage == ShadowTrailStage.Available || nextStage == ShadowTrailStage.Accepted ||
                nextStage == ShadowTrailStage.Failed || nextStage == ShadowTrailStage.Aborted)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "Illegal shadow trail stage transition target: " + nextStage + ".");
            }

            ShadowTrailStage currentStage = _activeContract.ShadowTrailStage;
            if (!IsLegalShadowTrailTransition(currentStage, nextStage))
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "Illegal shadow trail transition from " + currentStage + " to " + nextStage + ".");
            }

            if (nextStage == ShadowTrailStage.Completed)
            {
                return SettleShadowTrail(_activeContract.RunId, idempotencyKey);
            }

            if (nextStage == ShadowTrailStage.Extracting)
            {
                ShadowTrailDeliveryChoice resolvedChoice = choice != ShadowTrailDeliveryChoice.None
                    ? choice
                    : _activeContract.ShadowTrailChoice;
                if (resolvedChoice != ShadowTrailDeliveryChoice.DeliverToEmployer &&
                    resolvedChoice != ShadowTrailDeliveryChoice.SellToRival)
                {
                    return ContractOperationResult.Failure(
                        ContractErrors.InvalidApproach,
                        "ShadowTrail requires DeliverToEmployer or SellToRival choice before Extracting.");
                }
                _activeContract.ShadowTrailChoice = resolvedChoice;
                if (_activeContract.ShadowTrail != null)
                {
                    _activeContract.ShadowTrail.DeliveryChoice = resolvedChoice;
                }
            }

            ContractStage prevStage = _activeContract.Stage;
            ContractStage mappedStage = MapFromShadowTrailStage(nextStage);
            _activeContract.Stage = mappedStage;
            _activeContract.ShadowTrailStage = nextStage;
            if (_activeContract.ShadowTrail != null)
            {
                _activeContract.ShadowTrail.Stage = nextStage;
                if (nextStage == ShadowTrailStage.IntelAcquired)
                {
                    _activeContract.ShadowTrail.IntelAcquired = true;
                    _activeContract.ShadowTrail.InvestigationProgress = 1.0;
                }
            }

            LogStageEvent(_activeContract, prevStage, mappedStage, idempotencyKey, "ShadowTrail:" + nextStage);
            var result = ContractOperationResult.Success(_activeContract);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        public ContractOperationResult ChooseShadowTrailDelivery(
            ShadowTrailDeliveryChoice choice,
            string idempotencyKey)
        {
            return AdvanceShadowTrailStage(ShadowTrailStage.Extracting, idempotencyKey, choice);
        }

        public ContractOperationResult SettleShadowTrail(string runId, string idempotencyKey)
        {
            ContractOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            if (!string.IsNullOrWhiteSpace(runId))
            {
                ContractOperationResult alreadySettled;
                if (_settledByRunId.TryGetValue(runId, out alreadySettled))
                {
                    var replayResult = ContractOperationResult.Success(alreadySettled.Contract, true);
                    _idempotentOps[idempotencyKey] = replayResult;
                    return replayResult;
                }
            }

            ContractOperationResult activeCheck = ValidateActiveContract(ShadowTrailContractId);
            if (activeCheck != null)
            {
                return activeCheck;
            }

            if (!string.IsNullOrWhiteSpace(runId) &&
                !string.Equals(_activeContract.RunId, runId, StringComparison.Ordinal))
            {
                return ContractOperationResult.Failure(
                    ContractErrors.ContractMismatch,
                    "Active shadow trail runId is " + _activeContract.RunId + ", not " + runId + ".");
            }

            if (_activeContract.RewardClaimed)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.RewardAlreadyClaimed,
                    "Contract reward has already been claimed.");
            }

            if (_activeContract.ShadowTrailStage != ShadowTrailStage.Extracting)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "ShadowTrail must be in Extracting stage before settlement. Current stage: " + _activeContract.ShadowTrailStage);
            }

            ShadowTrailDeliveryChoice choice = _activeContract.ShadowTrailChoice;
            if (choice != ShadowTrailDeliveryChoice.DeliverToEmployer &&
                choice != ShadowTrailDeliveryChoice.SellToRival)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidApproach,
                    "ShadowTrail requires a valid delivery choice before settlement.");
            }

            ContractConfig cfg = _catalog.GetContract(_activeContract.ContractId);
            ShadowTrailConfig stCfg = (_catalog.Data != null && _catalog.Data.ShadowTrail != null)
                ? _catalog.Data.ShadowTrail
                : new ShadowTrailConfig();

            string ledgerScopeKey = "shadow_trail:" + _activeContract.RunId;

            if (_activeContract.LockedDeposit > 0 && !_activeContract.EscrowSettled)
            {
                LedgerResult refundRes = _ledger.RefundEscrow(
                    _activeContract.DepositAccount,
                    _activeContract.LockedDeposit,
                    ledgerScopeKey + ":refund",
                    "Refund contract deposit for " + cfg.Id);
                if (!refundRes.Ok)
                {
                    return ContractOperationResult.Failure(refundRes.ErrorCode, refundRes.ErrorMessage);
                }
                _activeContract.DepositRefunded = _activeContract.LockedDeposit;
                _activeContract.EscrowSettled = true;
            }

            bool toEmployer = choice == ShadowTrailDeliveryChoice.DeliverToEmployer;
            long dirtyPayout = toEmployer ? stCfg.EmployerDirtyReward : stCfg.RivalDirtyReward;
            long cleanPayout = toEmployer ? stCfg.EmployerCleanReward : stCfg.RivalCleanReward;
            int employerRepDelta = toEmployer ? stCfg.EmployerRepDelta : stCfg.RivalEmployerRepDelta;
            int rivalRepDelta = toEmployer ? stCfg.EmployerRivalRepDelta : stCfg.RivalRepDelta;
            double employerPriceDelta = toEmployer ? stCfg.EmployerTradePriceDelta : stCfg.RivalEmployerTradePriceDelta;
            double rivalPriceDelta = toEmployer ? stCfg.EmployerRivalTradePriceDelta : stCfg.RivalTradePriceDelta;

            if (dirtyPayout > 0)
            {
                LedgerResult dirtyRes = _ledger.RecordIncome(
                    AccountType.Dirty,
                    dirtyPayout,
                    TransactionPurpose.ContractReward,
                    ledgerScopeKey + ":dirty",
                    "ShadowTrail dirty payout (" + choice + ")");
                if (!dirtyRes.Ok)
                {
                    return ContractOperationResult.Failure(dirtyRes.ErrorCode, dirtyRes.ErrorMessage);
                }
                _activeContract.DirtyRewardPaid = dirtyPayout;
            }

            if (cleanPayout > 0)
            {
                LedgerResult cleanRes = _ledger.RecordIncome(
                    AccountType.Cash,
                    cleanPayout,
                    TransactionPurpose.ContractReward,
                    ledgerScopeKey + ":clean",
                    "ShadowTrail clean payout (" + choice + ")");
                if (!cleanRes.Ok)
                {
                    return ContractOperationResult.Failure(cleanRes.ErrorCode, cleanRes.ErrorMessage);
                }
                _activeContract.CleanRewardPaid = cleanPayout;
            }

            if (_factionService != null)
            {
                if (!string.IsNullOrEmpty(cfg.FactionId) && employerRepDelta != 0)
                {
                    _factionService.ApplyReputationDelta(cfg.FactionId, employerRepDelta, "ShadowTrail:" + choice);
                }
                if (!string.IsNullOrEmpty(cfg.RivalFactionId) && rivalRepDelta != 0)
                {
                    _factionService.ApplyReputationDelta(cfg.RivalFactionId, rivalRepDelta, "ShadowTrail:" + choice);
                }
            }

            if (_tradePriceService != null)
            {
                if (!string.IsNullOrEmpty(cfg.FactionId) && Math.Abs(employerPriceDelta) > 0.0001)
                {
                    _tradePriceService.ApplyModifier(
                        cfg.FactionId,
                        employerPriceDelta,
                        "ShadowTrail:" + choice,
                        _activeContract.RunId,
                        ledgerScopeKey + ":price_employer");
                }
                if (!string.IsNullOrEmpty(cfg.RivalFactionId) && Math.Abs(rivalPriceDelta) > 0.0001)
                {
                    _tradePriceService.ApplyModifier(
                        cfg.RivalFactionId,
                        rivalPriceDelta,
                        "ShadowTrail:" + choice,
                        _activeContract.RunId,
                        ledgerScopeKey + ":price_rival");
                }
            }

            if (_eventLog != null)
            {
                var choiceMeta = new Dictionary<string, string>
                {
                    { "runId", _activeContract.RunId },
                    { "contractId", _activeContract.ContractId },
                    { "choice", choice.ToString() },
                    { "cleanReward", cleanPayout.ToString() },
                    { "dirtyReward", dirtyPayout.ToString() }
                };
                _eventLog.Append(
                    DomainEventType.ShadowTrailChoiceMade,
                    _activeContract.ContractId,
                    ledgerScopeKey + ":choice",
                    null,
                    null,
                    TransactionPurpose.ContractReward,
                    cleanPayout + dirtyPayout,
                    0,
                    0,
                    string.Empty,
                    "ShadowTrail:" + choice,
                    choiceMeta);
            }

            ContractStage prev = _activeContract.Stage;
            _activeContract.RewardClaimed = true;
            _activeContract.Stage = ContractStage.Completed;
            _activeContract.ShadowTrailStage = ShadowTrailStage.Completed;
            if (_activeContract.ShadowTrail != null)
            {
                _activeContract.ShadowTrail.Stage = ShadowTrailStage.Completed;
            }
            LogStageEvent(_activeContract, prev, ContractStage.Completed, idempotencyKey, "SettleShadowTrail:" + choice);

            ActiveContractState finalized = _activeContract;
            _history.Add(finalized);
            _activeContract = null;

            var result = ContractOperationResult.Success(finalized);
            _idempotentOps[idempotencyKey] = result;
            if (!string.IsNullOrEmpty(finalized.RunId))
            {
                _settledByRunId[finalized.RunId] = result;
            }
            return result;
        }

        public ContractOperationResult FailContractVehicleDestroyed(string targetVehicleId, string idempotencyKey)
        {
            ContractOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            if (_activeContract == null)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            string contractId = _activeContract.ContractId;
            if (!string.IsNullOrWhiteSpace(targetVehicleId))
            {
                if (string.IsNullOrEmpty(_activeContract.InvolvedVehicleId))
                {
                    _activeContract.InvolvedVehicleId = targetVehicleId;
                }
                else if (!string.Equals(_activeContract.InvolvedVehicleId, targetVehicleId, StringComparison.Ordinal)
                    && _vehicleRegistry != null
                    && _vehicleRegistry.IsOwned(targetVehicleId))
                {
                    _vehicleRegistry.MarkDamaged(targetVehicleId, "Contract target vehicle destroyed: " + contractId);
                }
            }

            string reason = string.IsNullOrWhiteSpace(targetVehicleId)
                ? "Target vehicle destroyed"
                : "Target vehicle destroyed: " + targetVehicleId;

            return AbortOrFailContract(
                contractId,
                reason,
                idempotencyKey,
                false,
                VehicleState.DamagedNeedsRepair);
        }

        public ContractOperationResult SettleSuccess(string contractId, string idempotencyKey)
        {
            ContractOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            ContractOperationResult activeCheck = ValidateActiveContract(contractId);
            if (activeCheck != null)
            {
                return activeCheck;
            }

            if (IsShadowTrail(_activeContract.ContractId))
            {
                return SettleShadowTrail(_activeContract.RunId, idempotencyKey);
            }

            if (_activeContract.RewardClaimed)
            {
                return ContractOperationResult.Failure(
                    ContractErrors.RewardAlreadyClaimed,
                    "Contract reward has already been claimed.");
            }

            if (!IsLegalTransition(_activeContract.Stage, ContractStage.Completed))
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "Contract must be in Settlement stage before SettleSuccess. Current stage: " + _activeContract.Stage);
            }

            ContractConfig cfg = _catalog.GetContract(_activeContract.ContractId);

            if (_activeContract.LockedDeposit > 0 && !_activeContract.EscrowSettled)
            {
                LedgerResult refundRes = _ledger.RefundEscrow(
                    _activeContract.DepositAccount,
                    _activeContract.LockedDeposit,
                    idempotencyKey + ":refund",
                    "Refund contract deposit for " + cfg.Id);
                if (!refundRes.Ok)
                {
                    return ContractOperationResult.Failure(refundRes.ErrorCode, refundRes.ErrorMessage);
                }
                _activeContract.DepositRefunded = _activeContract.LockedDeposit;
                _activeContract.EscrowSettled = true;
            }

            long approachBonus = _activeContract.Approach == ContractApproach.Stealth
                ? cfg.StealthBonusDirty
                : (_activeContract.Approach == ContractApproach.Assault ? cfg.AssaultBonusDirty : 0);
            long totalDirty = cfg.BaseDirtyReward + approachBonus;

            if (totalDirty > 0)
            {
                LedgerResult dirtyRes = _ledger.RecordIncome(
                    AccountType.Dirty,
                    totalDirty,
                    TransactionPurpose.ContractReward,
                    idempotencyKey + ":dirty",
                    "Contract dirty payout for " + cfg.Id);
                if (!dirtyRes.Ok)
                {
                    return ContractOperationResult.Failure(dirtyRes.ErrorCode, dirtyRes.ErrorMessage);
                }
                _activeContract.DirtyRewardPaid = totalDirty;
            }

            if (cfg.CleanBonusCash > 0)
            {
                LedgerResult cleanRes = _ledger.RecordIncome(
                    AccountType.Cash,
                    cfg.CleanBonusCash,
                    TransactionPurpose.ContractReward,
                    idempotencyKey + ":clean",
                    "Contract clean bonus for " + cfg.Id);
                if (!cleanRes.Ok)
                {
                    return ContractOperationResult.Failure(cleanRes.ErrorCode, cleanRes.ErrorMessage);
                }
                _activeContract.CleanRewardPaid = cfg.CleanBonusCash;
            }

            if (_factionService != null)
            {
                if (!string.IsNullOrEmpty(cfg.FactionId) && cfg.RepGainOnSuccess != 0)
                {
                    _factionService.ApplyReputationDelta(cfg.FactionId, cfg.RepGainOnSuccess, "ContractCompleted:" + cfg.Id);
                }
                if (!string.IsNullOrEmpty(cfg.RivalFactionId) && cfg.RivalRepDelta != 0)
                {
                    _factionService.ApplyReputationDelta(cfg.RivalFactionId, cfg.RivalRepDelta, "RivalContractCompleted:" + cfg.Id);
                }
            }

            ContractStage prev = _activeContract.Stage;
            _activeContract.RewardClaimed = true;
            _activeContract.Stage = ContractStage.Completed;
            SyncGarageHeistStage(_activeContract);
            LogStageEvent(_activeContract, prev, ContractStage.Completed, idempotencyKey, "SettleSuccess");

            ActiveContractState finalized = _activeContract;
            _history.Add(finalized);
            _activeContract = null;

            var result = ContractOperationResult.Success(finalized);
            _idempotentOps[idempotencyKey] = result;
            if (!string.IsNullOrEmpty(finalized.RunId))
            {
                _settledByRunId[finalized.RunId] = result;
            }
            return result;
        }

        public ContractOperationResult AbortOrFailContract(
            string contractId,
            string reason,
            string idempotencyKey,
            bool isAbort = true,
            VehicleState? involvedVehiclePenaltyState = null)
        {
            ContractOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            ContractOperationResult activeCheck = ValidateActiveContract(contractId);
            if (activeCheck != null)
            {
                return activeCheck;
            }

            ContractStage targetStage = isAbort ? ContractStage.Aborted : ContractStage.Failed;
            if (!IsLegalTransition(_activeContract.Stage, targetStage))
            {
                return ContractOperationResult.Failure(
                    ContractErrors.InvalidStageTransition,
                    "Cannot transition contract from " + _activeContract.Stage + " to " + targetStage + ".");
            }

            ContractConfig cfg = _catalog.GetContract(_activeContract.ContractId);

            if (_activeContract.LockedDeposit > 0 && !_activeContract.EscrowSettled)
            {
                double forfeitRatio = isAbort ? cfg.ForfeitRatioOnAbort : 1.0;
                long forfeitAmount = (long)Math.Round(_activeContract.LockedDeposit * forfeitRatio, MidpointRounding.AwayFromZero);
                if (forfeitAmount < 0) forfeitAmount = 0;
                if (forfeitAmount > _activeContract.LockedDeposit) forfeitAmount = _activeContract.LockedDeposit;
                long refundAmount = _activeContract.LockedDeposit - forfeitAmount;

                if (forfeitAmount > 0)
                {
                    LedgerResult forfeitRes = _ledger.ForfeitEscrow(
                        forfeitAmount,
                        idempotencyKey + ":forfeit",
                        (isAbort ? "Abort" : "Fail") + " forfeit for " + cfg.Id);
                    if (!forfeitRes.Ok)
                    {
                        return ContractOperationResult.Failure(forfeitRes.ErrorCode, forfeitRes.ErrorMessage);
                    }
                    _activeContract.DepositForfeited = forfeitAmount;
                }

                if (refundAmount > 0)
                {
                    LedgerResult refundRes = _ledger.RefundEscrow(
                        _activeContract.DepositAccount,
                        refundAmount,
                        idempotencyKey + ":refund",
                        "Partial deposit refund for " + cfg.Id);
                    if (!refundRes.Ok)
                    {
                        return ContractOperationResult.Failure(refundRes.ErrorCode, refundRes.ErrorMessage);
                    }
                    _activeContract.DepositRefunded = refundAmount;
                }

                _activeContract.EscrowSettled = true;
            }

            if (!string.IsNullOrEmpty(_activeContract.InvolvedVehicleId) &&
                _vehicleRegistry != null &&
                _vehicleRegistry.IsOwned(_activeContract.InvolvedVehicleId))
            {
                VehicleState penaltyState = involvedVehiclePenaltyState.HasValue
                    ? involvedVehiclePenaltyState.Value
                    : (isAbort ? VehicleState.DamagedNeedsRepair : VehicleState.PoliceImpounded);

                if (penaltyState == VehicleState.PoliceImpounded)
                {
                    _vehicleRegistry.ImpoundVehicle(_activeContract.InvolvedVehicleId, "Contract " + targetStage + ": " + reason);
                }
                else if (penaltyState == VehicleState.DamagedNeedsRepair)
                {
                    _vehicleRegistry.MarkDamaged(_activeContract.InvolvedVehicleId, "Contract " + targetStage + ": " + reason);
                }
            }

            if (_factionService != null && !string.IsNullOrEmpty(cfg.FactionId) && cfg.RepLossOnFail > 0)
            {
                _factionService.ApplyReputationDelta(
                    cfg.FactionId,
                    -cfg.RepLossOnFail,
                    "Contract" + targetStage + ":" + cfg.Id);
            }

            ContractStage prev = _activeContract.Stage;
            _activeContract.Stage = targetStage;
            SyncGarageHeistStage(_activeContract);
            SyncShadowTrailTerminalStage(_activeContract, targetStage, reason);
            LogStageEvent(_activeContract, prev, targetStage, idempotencyKey, reason);

            ActiveContractState finalized = _activeContract;
            _history.Add(finalized);
            _activeContract = null;

            var result = ContractOperationResult.Success(finalized);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        private ContractOperationResult ValidateActiveContract(string contractId)
        {
            if (_activeContract == null)
            {
                return ContractOperationResult.Failure(ContractErrors.NoActiveContract, "No active contract.");
            }

            string resolved = ResolveContractId(contractId);
            if (!string.Equals(_activeContract.ContractId, resolved, StringComparison.Ordinal))
            {
                return ContractOperationResult.Failure(
                    ContractErrors.ContractMismatch,
                    "Active contract is " + _activeContract.ContractId + ", not " + contractId + ".");
            }

            return null;
        }

        private bool TryCheckIdempotency(string idempotencyKey, out ContractOperationResult result)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
            {
                result = ContractOperationResult.Failure(ContractErrors.InvalidIdempotencyKey, "IdempotencyKey is required.");
                return false;
            }

            ContractOperationResult existing;
            if (_idempotentOps.TryGetValue(idempotencyKey, out existing))
            {
                result = ContractOperationResult.Success(existing.Contract, true);
                return false;
            }

            result = null;
            return true;
        }

        private void LogStageEvent(
            ActiveContractState state,
            ContractStage fromStage,
            ContractStage toStage,
            string idempotencyKey,
            string reason)
        {
            if (_eventLog == null)
            {
                return;
            }

            var meta = new Dictionary<string, string>
            {
                { "runId", state.RunId },
                { "contractId", state.ContractId },
                { "fromStage", fromStage.ToString() },
                { "toStage", toStage.ToString() },
                { "approach", state.Approach.ToString() }
            };
            if (state.GarageHeistStage != GarageHeistStage.None)
            {
                meta["garageHeistStage"] = state.GarageHeistStage.ToString();
            }
            if (IsShadowTrail(state.ContractId))
            {
                meta["shadowTrailStage"] = state.ShadowTrailStage.ToString();
                meta["shadowTrailChoice"] = state.ShadowTrailChoice.ToString();
            }
            _eventLog.Append(
                DomainEventType.ContractStageChanged,
                state.ContractId,
                idempotencyKey ?? string.Empty,
                null,
                null,
                TransactionPurpose.General,
                0,
                0,
                0,
                string.Empty,
                reason ?? string.Empty,
                meta);
        }

        private static bool IsGarageHeist(string contractId)
        {
            return string.Equals(contractId, GarageHeistContractId, StringComparison.Ordinal);
        }

        private static bool IsShadowTrail(string contractId)
        {
            return string.Equals(contractId, ShadowTrailContractId, StringComparison.Ordinal);
        }

        private static void SyncShadowTrailTerminalStage(ActiveContractState state, ContractStage targetStage, string reason)
        {
            if (state == null || !IsShadowTrail(state.ContractId))
            {
                return;
            }
            ShadowTrailStage terminal = targetStage == ContractStage.Aborted
                ? ShadowTrailStage.Aborted
                : ShadowTrailStage.Failed;
            state.ShadowTrailStage = terminal;
            if (state.ShadowTrail != null)
            {
                state.ShadowTrail.Stage = terminal;
                state.ShadowTrail.FailReason = reason ?? string.Empty;
            }
        }

        private static ContractStage MapFromShadowTrailStage(ShadowTrailStage stage)
        {
            switch (stage)
            {
                case ShadowTrailStage.Accepted: return ContractStage.Preparation;
                case ShadowTrailStage.Tailing:
                case ShadowTrailStage.StealthInvestigate:
                case ShadowTrailStage.IntelAcquired: return ContractStage.Execution;
                case ShadowTrailStage.ChoicePending: return ContractStage.Escape;
                case ShadowTrailStage.Extracting: return ContractStage.Settlement;
                case ShadowTrailStage.Completed: return ContractStage.Completed;
                case ShadowTrailStage.Failed: return ContractStage.Failed;
                case ShadowTrailStage.Aborted: return ContractStage.Aborted;
                default: return ContractStage.Inactive;
            }
        }

        private static void SyncGarageHeistStage(ActiveContractState state)
        {
            if (state != null && IsGarageHeist(state.ContractId))
            {
                state.GarageHeistStage = MapToGarageHeistStage(state.Stage);
            }
        }

        private static GarageHeistStage MapToGarageHeistStage(ContractStage stage)
        {
            switch (stage)
            {
                case ContractStage.Preparation: return GarageHeistStage.PowerSabotage;
                case ContractStage.Execution: return GarageHeistStage.BreachRollerDoor;
                case ContractStage.Escape: return GarageHeistStage.BreakoutRoadblock;
                case ContractStage.Settlement: return GarageHeistStage.SafehouseDelivery;
                case ContractStage.Completed: return GarageHeistStage.Completed;
                case ContractStage.Failed: return GarageHeistStage.Failed;
                case ContractStage.Aborted: return GarageHeistStage.Aborted;
                default: return GarageHeistStage.None;
            }
        }

        private static ContractStage MapFromGarageHeistStage(GarageHeistStage stage)
        {
            switch (stage)
            {
                case GarageHeistStage.PowerSabotage: return ContractStage.Preparation;
                case GarageHeistStage.BreachRollerDoor: return ContractStage.Execution;
                case GarageHeistStage.BreakoutRoadblock: return ContractStage.Escape;
                case GarageHeistStage.SafehouseDelivery: return ContractStage.Settlement;
                case GarageHeistStage.Completed: return ContractStage.Completed;
                case GarageHeistStage.Failed: return ContractStage.Failed;
                case GarageHeistStage.Aborted: return ContractStage.Aborted;
                default: return ContractStage.Inactive;
            }
        }
    }
}
