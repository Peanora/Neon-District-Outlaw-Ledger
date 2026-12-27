using System;
using System.Collections.Generic;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Vehicles
{
    public static class VehicleErrors
    {
        public const string None = "";
        public const string UnknownVehicle = "UNKNOWN_VEHICLE";
        public const string AlreadyOwned = "VEHICLE_ALREADY_OWNED";
        public const string NotOwned = "VEHICLE_NOT_OWNED";
        public const string AlreadySold = "VEHICLE_ALREADY_SOLD";
        public const string InvalidStateTransition = "INVALID_VEHICLE_STATE_TRANSITION";
        public const string VehicleNotDrivable = "VEHICLE_NOT_DRIVABLE";
        public const string DuplicateSpawnBlocked = "DUPLICATE_VEHICLE_SPAWN_BLOCKED";
        public const string InsufficientReputation = "INSUFFICIENT_REPUTATION";
        public const string PaymentFailed = "PAYMENT_FAILED";
        public const string InvalidIdempotencyKey = "INVALID_IDEMPOTENCY_KEY";
    }

    public sealed class VehicleRecord
    {
        public string VehicleId { get; internal set; }
        public string DisplayName { get; internal set; }
        public string VehicleClass { get; internal set; }
        public VehicleState State { get; internal set; }
        public int Durability { get; internal set; }
        public int MaxDurability { get; internal set; }
        public long PurchasePrice { get; internal set; }
        public long RepairCostBase { get; internal set; }
        public long ImpoundFine { get; internal set; }
        public bool IsSpawnedInScene { get; internal set; }

        public bool CanDrive
        {
            get
            {
                return (State == VehicleState.GarageParked || State == VehicleState.StreetInUse)
                    && Durability > 0;
            }
        }

        public VehicleRecord Clone()
        {
            return new VehicleRecord
            {
                VehicleId = VehicleId,
                DisplayName = DisplayName,
                VehicleClass = VehicleClass,
                State = State,
                Durability = Durability,
                MaxDurability = MaxDurability,
                PurchasePrice = PurchasePrice,
                RepairCostBase = RepairCostBase,
                ImpoundFine = ImpoundFine,
                IsSpawnedInScene = IsSpawnedInScene
            };
        }
    }

    public sealed class VehicleOperationResult
    {
        public bool Ok { get; set; }
        public bool IsIdempotentReplay { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
        public VehicleRecord Vehicle { get; set; }
        public LedgerResult LedgerResult { get; set; }

        public static VehicleOperationResult Success(VehicleRecord vehicle, LedgerResult ledgerResult = null, bool isReplay = false)
        {
            return new VehicleOperationResult
            {
                Ok = true,
                IsIdempotentReplay = isReplay,
                ErrorCode = VehicleErrors.None,
                ErrorMessage = string.Empty,
                Vehicle = vehicle != null ? vehicle.Clone() : null,
                LedgerResult = ledgerResult
            };
        }

        public static VehicleOperationResult Failure(string errorCode, string message, LedgerResult ledgerResult = null)
        {
            return new VehicleOperationResult
            {
                Ok = false,
                IsIdempotentReplay = false,
                ErrorCode = errorCode ?? string.Empty,
                ErrorMessage = message ?? string.Empty,
                Vehicle = null,
                LedgerResult = ledgerResult
            };
        }
    }

    public sealed class VehicleRegistry
    {
        private readonly ExternalConfigCatalog _catalog;
        private readonly AccountLedger _ledger;
        private readonly DomainEventLog _eventLog;
        private readonly FactionReputationService _factionService;
        private readonly Dictionary<string, VehicleRecord> _ownedVehicles = new Dictionary<string, VehicleRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, VehicleOperationResult> _idempotentOps = new Dictionary<string, VehicleOperationResult>(StringComparer.Ordinal);
        private readonly HashSet<string> _soldVehicleIds = new HashSet<string>(StringComparer.Ordinal);

        public int OwnedCount
        {
            get { return _ownedVehicles.Count; }
        }

        public VehicleRegistry(
            ExternalConfigCatalog catalog,
            AccountLedger ledger,
            DomainEventLog eventLog = null,
            FactionReputationService factionService = null)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (ledger == null) throw new ArgumentNullException("ledger");

            _catalog = catalog;
            _ledger = ledger;
            _eventLog = eventLog ?? ledger.EventLog;
            _factionService = factionService;
        }

        public bool IsOwned(string vehicleId)
        {
            return !string.IsNullOrEmpty(vehicleId) && _ownedVehicles.ContainsKey(vehicleId);
        }

        public bool TryGetVehicle(string vehicleId, out VehicleRecord record)
        {
            VehicleRecord internalRec;
            if (!string.IsNullOrEmpty(vehicleId) && _ownedVehicles.TryGetValue(vehicleId, out internalRec))
            {
                record = internalRec.Clone();
                return true;
            }

            record = null;
            return false;
        }

        public VehicleRecord GetVehicle(string vehicleId)
        {
            VehicleRecord record;
            if (!TryGetVehicle(vehicleId, out record))
            {
                throw new KeyNotFoundException("Vehicle not owned: " + vehicleId);
            }
            return record;
        }

        public IReadOnlyList<VehicleRecord> GetAllOwnedVehicles()
        {
            var list = new List<VehicleRecord>(_ownedVehicles.Count);
            foreach (var kv in _ownedVehicles)
            {
                list.Add(kv.Value.Clone());
            }
            return list.AsReadOnly();
        }

        public bool CanDrive(string vehicleId)
        {
            VehicleRecord rec;
            return !string.IsNullOrEmpty(vehicleId)
                && _ownedVehicles.TryGetValue(vehicleId, out rec)
                && rec.CanDrive;
        }

        public VehicleOperationResult RegisterOwnedVehicle(
            string vehicleId,
            VehicleState initialState = VehicleState.GarageParked,
            int? initialDurability = null)
        {
            VehicleConfig cfg;
            if (!_catalog.TryGetVehicle(vehicleId, out cfg))
            {
                return VehicleOperationResult.Failure(VehicleErrors.UnknownVehicle, "Unknown vehicle: " + vehicleId);
            }
            if (_ownedVehicles.ContainsKey(vehicleId))
            {
                return VehicleOperationResult.Failure(VehicleErrors.AlreadyOwned, "Vehicle already owned: " + vehicleId);
            }

            int durability = initialDurability.HasValue
                ? Clamp(initialDurability.Value, 0, cfg.MaxDurability)
                : cfg.MaxDurability;
            if (initialState == VehicleState.DamagedNeedsRepair)
            {
                durability = 0;
            }

            var rec = new VehicleRecord
            {
                VehicleId = cfg.Id,
                DisplayName = cfg.DisplayName,
                VehicleClass = cfg.VehicleClass,
                State = initialState,
                Durability = durability,
                MaxDurability = cfg.MaxDurability,
                PurchasePrice = cfg.Price,
                RepairCostBase = cfg.RepairCostBase,
                ImpoundFine = cfg.ImpoundFine,
                IsSpawnedInScene = initialState == VehicleState.StreetInUse
            };

            _ownedVehicles[cfg.Id] = rec;
            _soldVehicleIds.Remove(cfg.Id);
            LogVehicleEvent(cfg.Id, "None", initialState.ToString(), "Register", durability, string.Empty);
            return VehicleOperationResult.Success(rec);
        }

        public VehicleOperationResult PurchaseVehicle(string vehicleId, AccountType paymentAccount, string idempotencyKey)
        {
            VehicleOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            VehicleConfig cfg;
            if (!_catalog.TryGetVehicle(vehicleId, out cfg))
            {
                return VehicleOperationResult.Failure(VehicleErrors.UnknownVehicle, "Unknown vehicle: " + vehicleId);
            }
            if (_ownedVehicles.ContainsKey(vehicleId))
            {
                return VehicleOperationResult.Failure(VehicleErrors.AlreadyOwned, "Cannot purchase duplicate vehicle: " + vehicleId);
            }

            long effectivePrice = cfg.Price;
            if (_factionService != null && !string.IsNullOrEmpty(cfg.RequiredFactionId))
            {
                FactionStanding standing;
                if (_factionService.TryGetStanding(cfg.RequiredFactionId, out standing))
                {
                    if (standing.Reputation < cfg.MinReputation)
                    {
                        return VehicleOperationResult.Failure(
                            VehicleErrors.InsufficientReputation,
                            "Insufficient reputation with " + standing.FactionId + " to purchase " + cfg.Id + ".");
                    }
                    effectivePrice = _factionService.CalculateAdjustedPrice(standing.FactionId, cfg.Price);
                }
            }

            LedgerResult payRes = _ledger.RecordExpense(
                paymentAccount,
                effectivePrice,
                TransactionPurpose.VehiclePurchase,
                idempotencyKey,
                "Purchase vehicle " + cfg.Id);
            if (!payRes.Ok)
            {
                return VehicleOperationResult.Failure(payRes.ErrorCode, payRes.ErrorMessage, payRes);
            }

            var rec = new VehicleRecord
            {
                VehicleId = cfg.Id,
                DisplayName = cfg.DisplayName,
                VehicleClass = cfg.VehicleClass,
                State = VehicleState.GarageParked,
                Durability = cfg.MaxDurability,
                MaxDurability = cfg.MaxDurability,
                PurchasePrice = effectivePrice,
                RepairCostBase = cfg.RepairCostBase,
                ImpoundFine = cfg.ImpoundFine,
                IsSpawnedInScene = false
            };

            _ownedVehicles[cfg.Id] = rec;
            _soldVehicleIds.Remove(cfg.Id);
            LogVehicleEvent(cfg.Id, "None", VehicleState.GarageParked.ToString(), "Purchase", rec.Durability, idempotencyKey);

            var result = VehicleOperationResult.Success(rec, payRes);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        public VehicleOperationResult SellVehicle(string vehicleId, AccountType targetAccount, string idempotencyKey)
        {
            VehicleOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            VehicleRecord rec;
            if (!_ownedVehicles.TryGetValue(vehicleId ?? string.Empty, out rec))
            {
                string code = _soldVehicleIds.Contains(vehicleId ?? string.Empty)
                    ? VehicleErrors.AlreadySold
                    : VehicleErrors.NotOwned;
                return VehicleOperationResult.Failure(code, "Vehicle cannot be sold: " + vehicleId);
            }

            if (rec.State == VehicleState.PoliceImpounded || rec.State == VehicleState.StreetInUse)
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.InvalidStateTransition,
                    "Cannot sell vehicle while in state " + rec.State + ".");
            }

            double durabilityFactor = rec.MaxDurability > 0
                ? 0.25 + 0.25 * ((double)rec.Durability / rec.MaxDurability)
                : 0.5;
            long salePrice = Math.Max(1, (long)Math.Round(rec.PurchasePrice * durabilityFactor, MidpointRounding.AwayFromZero));

            LedgerResult incomeRes = _ledger.RecordIncome(
                targetAccount,
                salePrice,
                TransactionPurpose.VehicleSale,
                idempotencyKey,
                "Sell vehicle " + rec.VehicleId);
            if (!incomeRes.Ok)
            {
                return VehicleOperationResult.Failure(incomeRes.ErrorCode, incomeRes.ErrorMessage, incomeRes);
            }

            VehicleState prevState = rec.State;
            _ownedVehicles.Remove(rec.VehicleId);
            _soldVehicleIds.Add(rec.VehicleId);
            LogVehicleEvent(rec.VehicleId, prevState.ToString(), "Sold", "Sell", rec.Durability, idempotencyKey);

            var result = VehicleOperationResult.Success(rec, incomeRes);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        public VehicleOperationResult DeployToStreet(string vehicleId, string reason = "")
        {
            VehicleRecord rec;
            if (!_ownedVehicles.TryGetValue(vehicleId ?? string.Empty, out rec))
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "Vehicle not owned: " + vehicleId);
            }

            if (rec.State == VehicleState.StreetInUse || rec.IsSpawnedInScene)
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.DuplicateSpawnBlocked,
                    "Vehicle is already active in scene: " + vehicleId);
            }

            if (rec.State == VehicleState.DamagedNeedsRepair || rec.State == VehicleState.PoliceImpounded || rec.Durability <= 0)
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.VehicleNotDrivable,
                    "Vehicle cannot be driven in state " + rec.State + ".");
            }

            VehicleState prev = rec.State;
            rec.State = VehicleState.StreetInUse;
            rec.IsSpawnedInScene = true;
            LogVehicleEvent(rec.VehicleId, prev.ToString(), rec.State.ToString(), "DeployToStreet", rec.Durability, string.Empty, reason);
            return VehicleOperationResult.Success(rec);
        }

        public VehicleOperationResult ParkInGarage(string vehicleId, string reason = "")
        {
            VehicleRecord rec;
            if (!_ownedVehicles.TryGetValue(vehicleId ?? string.Empty, out rec))
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "Vehicle not owned: " + vehicleId);
            }

            if (rec.State != VehicleState.StreetInUse)
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.InvalidStateTransition,
                    "Only StreetInUse vehicles can be parked in garage. Current state: " + rec.State);
            }

            VehicleState prev = rec.State;
            rec.State = VehicleState.GarageParked;
            rec.IsSpawnedInScene = false;
            LogVehicleEvent(rec.VehicleId, prev.ToString(), rec.State.ToString(), "ParkInGarage", rec.Durability, string.Empty, reason);
            return VehicleOperationResult.Success(rec);
        }

        public VehicleOperationResult ApplyDamage(string vehicleId, int damageAmount, string reason = "")
        {
            VehicleRecord rec;
            if (!_ownedVehicles.TryGetValue(vehicleId ?? string.Empty, out rec))
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "Vehicle not owned: " + vehicleId);
            }
            if (damageAmount <= 0)
            {
                return VehicleOperationResult.Success(rec);
            }

            rec.Durability = Clamp(rec.Durability - damageAmount, 0, rec.MaxDurability);
            if (rec.Durability == 0 && rec.State != VehicleState.PoliceImpounded && rec.State != VehicleState.DamagedNeedsRepair)
            {
                VehicleState prev = rec.State;
                rec.State = VehicleState.DamagedNeedsRepair;
                rec.IsSpawnedInScene = false;
                LogVehicleEvent(rec.VehicleId, prev.ToString(), rec.State.ToString(), "Damaged", rec.Durability, string.Empty, reason);
            }

            return VehicleOperationResult.Success(rec);
        }

        public VehicleOperationResult MarkDamaged(string vehicleId, string reason = "")
        {
            VehicleRecord rec;
            if (!_ownedVehicles.TryGetValue(vehicleId ?? string.Empty, out rec))
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "Vehicle not owned: " + vehicleId);
            }
            if (rec.State == VehicleState.PoliceImpounded)
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.InvalidStateTransition,
                    "Cannot mark impounded vehicle as DamagedNeedsRepair directly.");
            }

            VehicleState prev = rec.State;
            rec.Durability = 0;
            rec.State = VehicleState.DamagedNeedsRepair;
            rec.IsSpawnedInScene = false;
            LogVehicleEvent(rec.VehicleId, prev.ToString(), rec.State.ToString(), "MarkDamaged", rec.Durability, string.Empty, reason);
            return VehicleOperationResult.Success(rec);
        }

        public VehicleOperationResult ImpoundVehicle(string vehicleId, string reason = "")
        {
            VehicleRecord rec;
            if (!_ownedVehicles.TryGetValue(vehicleId ?? string.Empty, out rec))
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "Vehicle not owned: " + vehicleId);
            }
            if (rec.State == VehicleState.PoliceImpounded)
            {
                return VehicleOperationResult.Success(rec);
            }

            VehicleState prev = rec.State;
            rec.State = VehicleState.PoliceImpounded;
            rec.IsSpawnedInScene = false;
            LogVehicleEvent(rec.VehicleId, prev.ToString(), rec.State.ToString(), "Impound", rec.Durability, string.Empty, reason);
            return VehicleOperationResult.Success(rec);
        }

        public VehicleOperationResult RepairVehicle(string vehicleId, AccountType paymentAccount, string idempotencyKey)
        {
            VehicleOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            VehicleRecord rec;
            if (!_ownedVehicles.TryGetValue(vehicleId ?? string.Empty, out rec))
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "Vehicle not owned: " + vehicleId);
            }
            if (rec.State != VehicleState.DamagedNeedsRepair && rec.Durability >= rec.MaxDurability)
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.InvalidStateTransition,
                    "Vehicle does not need repair in state " + rec.State + ".");
            }
            if (rec.State == VehicleState.PoliceImpounded)
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.InvalidStateTransition,
                    "Cannot repair an impounded vehicle before redeeming it.");
            }

            long repairCost = CalculateRepairCost(rec);
            LedgerResult payRes = null;
            if (repairCost > 0)
            {
                payRes = _ledger.RecordExpense(
                    paymentAccount,
                    repairCost,
                    TransactionPurpose.VehicleRepair,
                    idempotencyKey,
                    "Repair vehicle " + rec.VehicleId);
                if (!payRes.Ok)
                {
                    return VehicleOperationResult.Failure(payRes.ErrorCode, payRes.ErrorMessage, payRes);
                }
            }

            VehicleState prev = rec.State;
            rec.Durability = rec.MaxDurability;
            if (rec.State == VehicleState.DamagedNeedsRepair)
            {
                rec.State = VehicleState.GarageParked;
                rec.IsSpawnedInScene = false;
            }

            LogVehicleEvent(rec.VehicleId, prev.ToString(), rec.State.ToString(), "Repair", rec.Durability, idempotencyKey);
            var result = VehicleOperationResult.Success(rec, payRes);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        public VehicleOperationResult RedeemImpoundedVehicle(string vehicleId, AccountType paymentAccount, string idempotencyKey)
        {
            VehicleOperationResult replay;
            if (!TryCheckIdempotency(idempotencyKey, out replay))
            {
                return replay;
            }

            VehicleRecord rec;
            if (!_ownedVehicles.TryGetValue(vehicleId ?? string.Empty, out rec))
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "Vehicle not owned: " + vehicleId);
            }
            if (rec.State != VehicleState.PoliceImpounded)
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.InvalidStateTransition,
                    "Vehicle is not impounded. Current state: " + rec.State);
            }

            LedgerResult payRes = null;
            if (rec.ImpoundFine > 0)
            {
                payRes = _ledger.RecordExpense(
                    paymentAccount,
                    rec.ImpoundFine,
                    TransactionPurpose.VehicleImpoundRedeem,
                    idempotencyKey,
                    "Redeem impounded vehicle " + rec.VehicleId);
                if (!payRes.Ok)
                {
                    return VehicleOperationResult.Failure(payRes.ErrorCode, payRes.ErrorMessage, payRes);
                }
            }

            VehicleState prev = rec.State;
            rec.State = rec.Durability > 0 ? VehicleState.GarageParked : VehicleState.DamagedNeedsRepair;
            rec.IsSpawnedInScene = false;
            LogVehicleEvent(rec.VehicleId, prev.ToString(), rec.State.ToString(), "Redeem", rec.Durability, idempotencyKey);

            var result = VehicleOperationResult.Success(rec, payRes);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        public long CalculateRepairCost(VehicleRecord rec)
        {
            if (rec == null || rec.RepairCostBase <= 0)
            {
                return 0;
            }
            if (rec.State == VehicleState.DamagedNeedsRepair || rec.Durability <= 0)
            {
                return rec.RepairCostBase;
            }

            double missingRatio = rec.MaxDurability > 0
                ? (double)(rec.MaxDurability - rec.Durability) / rec.MaxDurability
                : 1.0;
            return Math.Max(1, (long)Math.Round(rec.RepairCostBase * missingRatio, MidpointRounding.AwayFromZero));
        }

        public bool VerifyCompliance()
        {
            foreach (var kv in _ownedVehicles)
            {
                VehicleRecord rec = kv.Value;
                if (rec == null || !string.Equals(kv.Key, rec.VehicleId, StringComparison.Ordinal))
                {
                    return false;
                }
                if (rec.Durability < 0 || rec.Durability > rec.MaxDurability)
                {
                    return false;
                }
                if ((rec.State == VehicleState.DamagedNeedsRepair || rec.State == VehicleState.PoliceImpounded) &&
                    (rec.IsSpawnedInScene || rec.CanDrive))
                {
                    return false;
                }
                if (rec.State == VehicleState.StreetInUse && !rec.IsSpawnedInScene)
                {
                    return false;
                }
            }
            return true;
        }

        public static VehicleRegistry ReplayFromEvents(
            ExternalConfigCatalog catalog,
            AccountLedger replayedLedger,
            IEnumerable<DomainEvent> events)
        {
            var registry = new VehicleRegistry(catalog, replayedLedger, null, null);
            if (events == null)
            {
                return registry;
            }

            foreach (DomainEvent evt in events)
            {
                if (evt == null || evt.EventType != DomainEventType.VehicleStateChanged || evt.Metadata == null)
                {
                    continue;
                }

                string vehicleId = evt.AggregateId;
                string action;
                evt.Metadata.TryGetValue("action", out action);
                string toStateStr;
                evt.Metadata.TryGetValue("toState", out toStateStr);
                int durability = 0;
                string durStr;
                if (evt.Metadata.TryGetValue("durability", out durStr))
                {
                    int.TryParse(durStr, out durability);
                }

                if (string.Equals(action, "Sell", StringComparison.Ordinal))
                {
                    registry._ownedVehicles.Remove(vehicleId);
                    registry._soldVehicleIds.Add(vehicleId);
                    continue;
                }

                VehicleState parsedState;
                if (!Enum.TryParse(toStateStr, out parsedState))
                {
                    continue;
                }

                VehicleRecord rec;
                if (!registry._ownedVehicles.TryGetValue(vehicleId, out rec))
                {
                    VehicleConfig cfg;
                    if (!catalog.TryGetVehicle(vehicleId, out cfg))
                    {
                        continue;
                    }
                    rec = new VehicleRecord
                    {
                        VehicleId = cfg.Id,
                        DisplayName = cfg.DisplayName,
                        VehicleClass = cfg.VehicleClass,
                        MaxDurability = cfg.MaxDurability,
                        PurchasePrice = cfg.Price,
                        RepairCostBase = cfg.RepairCostBase,
                        ImpoundFine = cfg.ImpoundFine
                    };
                    registry._ownedVehicles[cfg.Id] = rec;
                }

                rec.State = parsedState;
                rec.Durability = Clamp(durability, 0, rec.MaxDurability);
                rec.IsSpawnedInScene = parsedState == VehicleState.StreetInUse;
            }

            return registry;
        }

        private bool TryCheckIdempotency(string idempotencyKey, out VehicleOperationResult result)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
            {
                result = VehicleOperationResult.Failure(VehicleErrors.InvalidIdempotencyKey, "IdempotencyKey is required.");
                return false;
            }

            VehicleOperationResult existing;
            if (_idempotentOps.TryGetValue(idempotencyKey, out existing))
            {
                result = VehicleOperationResult.Success(existing.Vehicle, existing.LedgerResult, true);
                return false;
            }

            result = null;
            return true;
        }

        private void LogVehicleEvent(
            string vehicleId,
            string fromState,
            string toState,
            string action,
            int durability,
            string idempotencyKey,
            string reason = "")
        {
            if (_eventLog == null)
            {
                return;
            }

            var meta = new Dictionary<string, string>
            {
                { "vehicleId", vehicleId },
                { "fromState", fromState },
                { "toState", toState },
                { "action", action },
                { "durability", durability.ToString() }
            };
            _eventLog.Append(
                DomainEventType.VehicleStateChanged,
                vehicleId,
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

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
