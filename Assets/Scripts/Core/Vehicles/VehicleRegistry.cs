using System;
using System.Collections.Generic;
using System.Globalization;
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
        public const string UnknownUpgrade = "UNKNOWN_VEHICLE_UPGRADE";
        public const string UpgradeAlreadyPurchased = "VEHICLE_UPGRADE_ALREADY_PURCHASED";
    }

    public sealed class VehicleUpgradeAndInsuranceState
    {
        public bool HasArmorReinforcement { get; set; }
        public bool HasNitroExpansion { get; set; }
        public bool HasVehicleInsurance { get; set; }
        public int ArmorUpgradeLevel { get; set; }
        public int NitroUpgradeLevel { get; set; }
        public int InsuranceClaimsUsed { get; set; }
        public long TotalInsuranceSaved { get; set; }
        public double BonusNitroCapacity { get; set; }

        public bool HasUpgrade(VehicleUpgradeType upgradeType)
        {
            switch (upgradeType)
            {
                case VehicleUpgradeType.ArmorReinforcement:
                    return HasArmorReinforcement;
                case VehicleUpgradeType.NitroExpansion:
                    return HasNitroExpansion;
                case VehicleUpgradeType.VehicleInsurance:
                    return HasVehicleInsurance;
                default:
                    return false;
            }
        }

        public VehicleUpgradeAndInsuranceState Clone()
        {
            return new VehicleUpgradeAndInsuranceState
            {
                HasArmorReinforcement = HasArmorReinforcement,
                HasNitroExpansion = HasNitroExpansion,
                HasVehicleInsurance = HasVehicleInsurance,
                ArmorUpgradeLevel = ArmorUpgradeLevel,
                NitroUpgradeLevel = NitroUpgradeLevel,
                InsuranceClaimsUsed = InsuranceClaimsUsed,
                TotalInsuranceSaved = TotalInsuranceSaved,
                BonusNitroCapacity = BonusNitroCapacity
            };
        }
    }

    public sealed class VehicleRecord
    {
        public string VehicleId { get; internal set; }
        public string DisplayName { get; internal set; }
        public string VehicleClass { get; internal set; }
        public VehicleState State { get; internal set; }
        public int Durability { get; internal set; }
        public int MaxDurability { get; internal set; }
        public double NitroCapacity { get; internal set; }
        public long PurchasePrice { get; internal set; }
        public long RepairCostBase { get; internal set; }
        public long ImpoundFine { get; internal set; }
        public bool IsSpawnedInScene { get; internal set; }
        public VehicleUpgradeAndInsuranceState Upgrades { get; internal set; }

        public VehicleRecord()
        {
            Upgrades = new VehicleUpgradeAndInsuranceState();
        }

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
                NitroCapacity = NitroCapacity,
                PurchasePrice = PurchasePrice,
                RepairCostBase = RepairCostBase,
                ImpoundFine = ImpoundFine,
                IsSpawnedInScene = IsSpawnedInScene,
                Upgrades = Upgrades != null ? Upgrades.Clone() : new VehicleUpgradeAndInsuranceState()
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
        public long GrossCost { get; set; }
        public long InsuranceClaimDiscount { get; set; }
        public long NetPaid { get; set; }

        public static VehicleOperationResult Success(
            VehicleRecord vehicle,
            LedgerResult ledgerResult = null,
            bool isReplay = false,
            long grossCost = 0,
            long insuranceClaimDiscount = 0,
            long netPaid = 0)
        {
            return new VehicleOperationResult
            {
                Ok = true,
                IsIdempotentReplay = isReplay,
                ErrorCode = VehicleErrors.None,
                ErrorMessage = string.Empty,
                Vehicle = vehicle != null ? vehicle.Clone() : null,
                LedgerResult = ledgerResult,
                GrossCost = grossCost,
                InsuranceClaimDiscount = insuranceClaimDiscount,
                NetPaid = netPaid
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
                LedgerResult = ledgerResult,
                GrossCost = 0,
                InsuranceClaimDiscount = 0,
                NetPaid = 0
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

        public bool TryGetUpgradeAndInsuranceState(string vehicleId, out VehicleUpgradeAndInsuranceState state)
        {
            VehicleRecord internalRec;
            if (!string.IsNullOrEmpty(vehicleId) && _ownedVehicles.TryGetValue(vehicleId, out internalRec))
            {
                state = internalRec.Upgrades != null
                    ? internalRec.Upgrades.Clone()
                    : new VehicleUpgradeAndInsuranceState();
                return true;
            }

            state = null;
            return false;
        }

        public VehicleUpgradeAndInsuranceState GetUpgradeAndInsuranceState(string vehicleId)
        {
            VehicleUpgradeAndInsuranceState state;
            if (!TryGetUpgradeAndInsuranceState(vehicleId, out state))
            {
                throw new KeyNotFoundException("Vehicle not owned: " + vehicleId);
            }
            return state;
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
                NitroCapacity = cfg.NitroCapacity,
                PurchasePrice = cfg.Price,
                RepairCostBase = cfg.RepairCostBase,
                ImpoundFine = cfg.ImpoundFine,
                IsSpawnedInScene = initialState == VehicleState.StreetInUse,
                Upgrades = new VehicleUpgradeAndInsuranceState()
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
                NitroCapacity = cfg.NitroCapacity,
                PurchasePrice = effectivePrice,
                RepairCostBase = cfg.RepairCostBase,
                ImpoundFine = cfg.ImpoundFine,
                IsSpawnedInScene = false,
                Upgrades = new VehicleUpgradeAndInsuranceState()
            };

            _ownedVehicles[cfg.Id] = rec;
            _soldVehicleIds.Remove(cfg.Id);
            LogVehicleEvent(cfg.Id, "None", VehicleState.GarageParked.ToString(), "Purchase", rec.Durability, idempotencyKey);

            var result = VehicleOperationResult.Success(rec, payRes, false, effectivePrice, 0, effectivePrice);
            _idempotentOps[idempotencyKey] = result;
            return result;
        }

        public VehicleOperationResult PurchaseUpgrade(
            string vehicleId,
            VehicleUpgradeType upgradeType,
            AccountType paymentAccount,
            string idempotencyKey)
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

            VehicleUpgradeConfig upgradeCfg;
            if (!_catalog.TryGetVehicleUpgradeByType(upgradeType, out upgradeCfg))
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.UnknownUpgrade,
                    "Unknown vehicle upgrade type: " + upgradeType);
            }

            if (rec.Upgrades == null)
            {
                rec.Upgrades = new VehicleUpgradeAndInsuranceState();
            }

            if (rec.Upgrades.HasUpgrade(upgradeType))
            {
                return VehicleOperationResult.Failure(
                    VehicleErrors.UpgradeAlreadyPurchased,
                    "Vehicle already has upgrade " + upgradeType + ": " + rec.VehicleId);
            }

            if (paymentAccount == AccountType.Dirty)
            {
                return VehicleOperationResult.Failure(
                    LedgerErrors.DirtyMoneyForbidden,
                    "Dirty money cannot be used to purchase vehicle upgrades or insurance.");
            }
            if (paymentAccount != AccountType.Cash && paymentAccount != AccountType.Bank)
            {
                return VehicleOperationResult.Failure(
                    LedgerErrors.InvalidAccount,
                    "Vehicle upgrades and insurance must be paid from Cash or Bank.");
            }

            long cost = upgradeCfg.Cost;
            TransactionPurpose purpose = upgradeType == VehicleUpgradeType.VehicleInsurance
                ? TransactionPurpose.VehicleInsurancePremium
                : TransactionPurpose.VehicleUpgrade;

            LedgerResult payRes = null;
            if (cost > 0)
            {
                payRes = _ledger.RecordExpense(
                    paymentAccount,
                    cost,
                    purpose,
                    idempotencyKey,
                    "Purchase " + upgradeCfg.Id + " for " + rec.VehicleId);
                if (!payRes.Ok)
                {
                    return VehicleOperationResult.Failure(payRes.ErrorCode, payRes.ErrorMessage, payRes);
                }
            }

            ApplyUpgradeEffects(rec, upgradeCfg, _catalog);
            LogVehicleUpgradePurchasedEvent(rec, upgradeCfg, paymentAccount, cost, idempotencyKey);

            var result = VehicleOperationResult.Success(rec, payRes, false, cost, 0, cost);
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

            long grossCost = CalculateRepairCost(rec);
            long insuranceClaimDiscount = CalculateInsuranceClaimDiscount(rec, grossCost, true);
            long netPaid = grossCost - insuranceClaimDiscount;

            LedgerResult payRes = null;
            if (grossCost > 0)
            {
                VehicleOperationResult paymentFailure;
                if (!TrySettleInsuredExpense(
                    rec,
                    paymentAccount,
                    grossCost,
                    insuranceClaimDiscount,
                    TransactionPurpose.VehicleRepair,
                    idempotencyKey,
                    "Repair vehicle " + rec.VehicleId,
                    "Repair",
                    out payRes,
                    out paymentFailure))
                {
                    return paymentFailure;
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
            var result = VehicleOperationResult.Success(rec, payRes, false, grossCost, insuranceClaimDiscount, netPaid);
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

            long grossCost = rec.ImpoundFine;
            long insuranceClaimDiscount = CalculateInsuranceClaimDiscount(rec, grossCost, false);
            long netPaid = grossCost - insuranceClaimDiscount;

            LedgerResult payRes = null;
            if (grossCost > 0)
            {
                VehicleOperationResult paymentFailure;
                if (!TrySettleInsuredExpense(
                    rec,
                    paymentAccount,
                    grossCost,
                    insuranceClaimDiscount,
                    TransactionPurpose.VehicleImpoundRedeem,
                    idempotencyKey,
                    "Redeem impounded vehicle " + rec.VehicleId,
                    "ImpoundRedeem",
                    out payRes,
                    out paymentFailure))
                {
                    return paymentFailure;
                }
            }

            VehicleState prev = rec.State;
            rec.State = rec.Durability > 0 ? VehicleState.GarageParked : VehicleState.DamagedNeedsRepair;
            rec.IsSpawnedInScene = false;
            LogVehicleEvent(rec.VehicleId, prev.ToString(), rec.State.ToString(), "Redeem", rec.Durability, idempotencyKey);

            var result = VehicleOperationResult.Success(rec, payRes, false, grossCost, insuranceClaimDiscount, netPaid);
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
                if (rec.Upgrades == null
                    || rec.Upgrades.InsuranceClaimsUsed < 0
                    || rec.Upgrades.TotalInsuranceSaved < 0
                    || rec.Upgrades.BonusNitroCapacity < 0.0)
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
                if (evt == null || evt.Metadata == null)
                {
                    continue;
                }

                if (evt.EventType == DomainEventType.VehicleUpgradePurchased)
                {
                    ReplayVehicleUpgradeEvent(registry, catalog, evt);
                    continue;
                }

                if (evt.EventType == DomainEventType.VehicleInsuranceClaimed)
                {
                    ReplayVehicleInsuranceClaimEvent(registry, catalog, evt);
                    continue;
                }

                if (evt.EventType != DomainEventType.VehicleStateChanged)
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

                VehicleRecord rec = GetOrCreateReplayRecord(registry, catalog, vehicleId);
                if (rec == null)
                {
                    continue;
                }

                rec.State = parsedState;
                rec.Durability = Clamp(durability, 0, rec.MaxDurability);
                rec.IsSpawnedInScene = parsedState == VehicleState.StreetInUse;
            }

            return registry;
        }

        private static VehicleRecord GetOrCreateReplayRecord(
            VehicleRegistry registry,
            ExternalConfigCatalog catalog,
            string vehicleId)
        {
            if (string.IsNullOrEmpty(vehicleId))
            {
                return null;
            }

            VehicleRecord rec;
            if (registry._ownedVehicles.TryGetValue(vehicleId, out rec))
            {
                if (rec.Upgrades == null)
                {
                    rec.Upgrades = new VehicleUpgradeAndInsuranceState();
                }
                return rec;
            }

            VehicleConfig cfg;
            if (!catalog.TryGetVehicle(vehicleId, out cfg))
            {
                return null;
            }

            rec = new VehicleRecord
            {
                VehicleId = cfg.Id,
                DisplayName = cfg.DisplayName,
                VehicleClass = cfg.VehicleClass,
                MaxDurability = cfg.MaxDurability,
                NitroCapacity = cfg.NitroCapacity,
                PurchasePrice = cfg.Price,
                RepairCostBase = cfg.RepairCostBase,
                ImpoundFine = cfg.ImpoundFine,
                Upgrades = new VehicleUpgradeAndInsuranceState()
            };
            registry._ownedVehicles[cfg.Id] = rec;
            return rec;
        }

        private static void ReplayVehicleUpgradeEvent(
            VehicleRegistry registry,
            ExternalConfigCatalog catalog,
            DomainEvent evt)
        {
            VehicleRecord rec = GetOrCreateReplayRecord(registry, catalog, evt.AggregateId);
            if (rec == null)
            {
                return;
            }

            string typeStr;
            if (!evt.Metadata.TryGetValue("upgradeType", out typeStr))
            {
                return;
            }

            VehicleUpgradeType upgradeType;
            if (!Enum.TryParse(typeStr, true, out upgradeType))
            {
                return;
            }

            VehicleUpgradeConfig upgradeCfg;
            if (catalog.TryGetVehicleUpgradeByType(upgradeType, out upgradeCfg))
            {
                ApplyUpgradeEffects(rec, upgradeCfg, catalog);
            }
            else
            {
                switch (upgradeType)
                {
                    case VehicleUpgradeType.ArmorReinforcement:
                        rec.Upgrades.HasArmorReinforcement = true;
                        rec.Upgrades.ArmorUpgradeLevel = Math.Max(1, rec.Upgrades.ArmorUpgradeLevel);
                        break;
                    case VehicleUpgradeType.NitroExpansion:
                        rec.Upgrades.HasNitroExpansion = true;
                        rec.Upgrades.NitroUpgradeLevel = Math.Max(1, rec.Upgrades.NitroUpgradeLevel);
                        break;
                    case VehicleUpgradeType.VehicleInsurance:
                        rec.Upgrades.HasVehicleInsurance = true;
                        break;
                }
            }

            string maxDurStr;
            int parsedMaxDur;
            if (evt.Metadata.TryGetValue("maxDurability", out maxDurStr)
                && int.TryParse(maxDurStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedMaxDur)
                && parsedMaxDur > 0)
            {
                rec.MaxDurability = parsedMaxDur;
            }

            string durStr;
            int parsedDur;
            if (evt.Metadata.TryGetValue("durability", out durStr)
                && int.TryParse(durStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedDur))
            {
                rec.Durability = Clamp(parsedDur, 0, rec.MaxDurability);
            }

            string bonusNitroStr;
            double parsedBonusNitro;
            if (evt.Metadata.TryGetValue("bonusNitroCapacity", out bonusNitroStr)
                && double.TryParse(bonusNitroStr, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedBonusNitro)
                && parsedBonusNitro >= 0.0)
            {
                rec.Upgrades.BonusNitroCapacity = parsedBonusNitro;
            }

            string nitroCapStr;
            double parsedNitroCap;
            if (evt.Metadata.TryGetValue("nitroCapacity", out nitroCapStr)
                && double.TryParse(nitroCapStr, NumberStyles.Float, CultureInfo.InvariantCulture, out parsedNitroCap)
                && parsedNitroCap >= 0.0)
            {
                rec.NitroCapacity = parsedNitroCap;
            }
        }

        private static void ReplayVehicleInsuranceClaimEvent(
            VehicleRegistry registry,
            ExternalConfigCatalog catalog,
            DomainEvent evt)
        {
            VehicleRecord rec = GetOrCreateReplayRecord(registry, catalog, evt.AggregateId);
            if (rec == null)
            {
                return;
            }

            long discount = evt.Amount;
            string discountStr;
            long parsedDiscount;
            if (evt.Metadata.TryGetValue("discount", out discountStr)
                && long.TryParse(discountStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedDiscount))
            {
                discount = parsedDiscount;
            }

            rec.Upgrades.InsuranceClaimsUsed++;
            if (discount > 0)
            {
                rec.Upgrades.TotalInsuranceSaved += discount;
            }
        }

        private long CalculateInsuranceClaimDiscount(VehicleRecord rec, long grossCost, bool isRepair)
        {
            if (rec == null || grossCost <= 0 || rec.Upgrades == null || !rec.Upgrades.HasVehicleInsurance)
            {
                return 0;
            }

            VehicleUpgradeConfig insCfg;
            if (!_catalog.TryGetVehicleUpgradeByType(VehicleUpgradeType.VehicleInsurance, out insCfg))
            {
                return 0;
            }

            if (insCfg.MaxClaimsPerPolicy > 0 && rec.Upgrades.InsuranceClaimsUsed >= insCfg.MaxClaimsPerPolicy)
            {
                return 0;
            }

            double rate = isRepair ? insCfg.RepairDiscountRate : insCfg.ImpoundDiscountRate;
            if (rate <= 0.0)
            {
                return 0;
            }
            if (rate > 1.0)
            {
                rate = 1.0;
            }

            long discount = (long)Math.Round(grossCost * rate, MidpointRounding.AwayFromZero);
            if (discount < 0) discount = 0;
            if (discount > grossCost) discount = grossCost;
            return discount;
        }

        private bool TrySettleInsuredExpense(
            VehicleRecord rec,
            AccountType paymentAccount,
            long grossCost,
            long insuranceClaimDiscount,
            TransactionPurpose expensePurpose,
            string idempotencyKey,
            string expenseNote,
            string claimType,
            out LedgerResult payRes,
            out VehicleOperationResult failure)
        {
            payRes = null;
            failure = null;

            long netPaid = grossCost - insuranceClaimDiscount;
            if (insuranceClaimDiscount > 0)
            {
                if (paymentAccount == AccountType.Dirty)
                {
                    failure = VehicleOperationResult.Failure(
                        LedgerErrors.DirtyMoneyForbidden,
                        "Dirty money cannot be used for " + expensePurpose + ".");
                    return false;
                }
                if (paymentAccount != AccountType.Cash && paymentAccount != AccountType.Bank)
                {
                    failure = VehicleOperationResult.Failure(
                        LedgerErrors.InvalidAccount,
                        "Insured payment must use Cash or Bank.");
                    return false;
                }
                if (_ledger.GetBalance(paymentAccount) < netPaid)
                {
                    failure = VehicleOperationResult.Failure(
                        LedgerErrors.InsufficientFunds,
                        "Insufficient balance in " + paymentAccount + ".");
                    return false;
                }

                LedgerResult claimRes = _ledger.RecordIncome(
                    paymentAccount,
                    insuranceClaimDiscount,
                    TransactionPurpose.VehicleInsuranceClaim,
                    idempotencyKey + ":claim",
                    "Insurance claim (" + claimType + ") for " + rec.VehicleId);
                if (!claimRes.Ok)
                {
                    failure = VehicleOperationResult.Failure(claimRes.ErrorCode, claimRes.ErrorMessage, claimRes);
                    return false;
                }
            }

            payRes = _ledger.RecordExpense(
                paymentAccount,
                grossCost,
                expensePurpose,
                idempotencyKey,
                expenseNote);
            if (!payRes.Ok)
            {
                failure = VehicleOperationResult.Failure(payRes.ErrorCode, payRes.ErrorMessage, payRes);
                return false;
            }

            if (insuranceClaimDiscount > 0)
            {
                rec.Upgrades.InsuranceClaimsUsed++;
                rec.Upgrades.TotalInsuranceSaved += insuranceClaimDiscount;
                LogVehicleInsuranceClaimedEvent(
                    rec,
                    claimType,
                    paymentAccount,
                    grossCost,
                    insuranceClaimDiscount,
                    netPaid,
                    idempotencyKey);
            }

            return true;
        }

        private static void ApplyUpgradeEffects(
            VehicleRecord rec,
            VehicleUpgradeConfig upgradeCfg,
            ExternalConfigCatalog catalog)
        {
            if (rec == null || upgradeCfg == null)
            {
                return;
            }
            if (rec.Upgrades == null)
            {
                rec.Upgrades = new VehicleUpgradeAndInsuranceState();
            }

            VehicleConfig vehicleCfg = null;
            bool hasVehicleCfg = catalog != null && catalog.TryGetVehicle(rec.VehicleId, out vehicleCfg);
            int baseMaxDurability = hasVehicleCfg ? vehicleCfg.MaxDurability : rec.MaxDurability;
            double baseNitro = hasVehicleCfg ? vehicleCfg.NitroCapacity : rec.NitroCapacity;

            switch (upgradeCfg.UpgradeType)
            {
                case VehicleUpgradeType.ArmorReinforcement:
                    if (!rec.Upgrades.HasArmorReinforcement)
                    {
                        int ratioBonus = (int)Math.Round(
                            baseMaxDurability * Math.Max(0.0, upgradeCfg.DurabilityBonusRatio),
                            MidpointRounding.AwayFromZero);
                        int durabilityBonus = Math.Max(0, ratioBonus + Math.Max(0, upgradeCfg.FlatDurabilityBonus));
                        rec.Upgrades.HasArmorReinforcement = true;
                        rec.Upgrades.ArmorUpgradeLevel = Math.Max(1, upgradeCfg.MaxLevel);
                        rec.MaxDurability = baseMaxDurability + durabilityBonus;
                        if (rec.Durability > 0)
                        {
                            rec.Durability = Clamp(rec.Durability + durabilityBonus, 0, rec.MaxDurability);
                        }
                    }
                    break;

                case VehicleUpgradeType.NitroExpansion:
                    if (!rec.Upgrades.HasNitroExpansion)
                    {
                        double nitroBonus = Math.Max(0.0, baseNitro * Math.Max(0.0, upgradeCfg.NitroCapacityBonusRatio))
                            + Math.Max(0.0, upgradeCfg.FlatNitroBonus);
                        rec.Upgrades.HasNitroExpansion = true;
                        rec.Upgrades.NitroUpgradeLevel = Math.Max(1, upgradeCfg.MaxLevel);
                        rec.Upgrades.BonusNitroCapacity = nitroBonus;
                        rec.NitroCapacity = baseNitro + nitroBonus;
                    }
                    break;

                case VehicleUpgradeType.VehicleInsurance:
                    rec.Upgrades.HasVehicleInsurance = true;
                    break;
            }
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
                result = VehicleOperationResult.Success(
                    existing.Vehicle,
                    existing.LedgerResult,
                    true,
                    existing.GrossCost,
                    existing.InsuranceClaimDiscount,
                    existing.NetPaid);
                return false;
            }

            result = null;
            return true;
        }

        private void LogVehicleUpgradePurchasedEvent(
            VehicleRecord rec,
            VehicleUpgradeConfig upgradeCfg,
            AccountType paymentAccount,
            long cost,
            string idempotencyKey)
        {
            if (_eventLog == null)
            {
                return;
            }

            TransactionPurpose purpose = upgradeCfg.UpgradeType == VehicleUpgradeType.VehicleInsurance
                ? TransactionPurpose.VehicleInsurancePremium
                : TransactionPurpose.VehicleUpgrade;

            var meta = new Dictionary<string, string>
            {
                { "vehicleId", rec.VehicleId },
                { "upgradeId", upgradeCfg.Id ?? string.Empty },
                { "upgradeType", upgradeCfg.UpgradeType.ToString() },
                { "paymentAccount", paymentAccount.ToString() },
                { "cost", cost.ToString(CultureInfo.InvariantCulture) },
                { "maxDurability", rec.MaxDurability.ToString(CultureInfo.InvariantCulture) },
                { "durability", rec.Durability.ToString(CultureInfo.InvariantCulture) },
                { "bonusNitroCapacity", rec.Upgrades.BonusNitroCapacity.ToString("R", CultureInfo.InvariantCulture) },
                { "nitroCapacity", rec.NitroCapacity.ToString("R", CultureInfo.InvariantCulture) }
            };

            _eventLog.Append(
                DomainEventType.VehicleUpgradePurchased,
                rec.VehicleId,
                idempotencyKey ?? string.Empty,
                paymentAccount,
                null,
                purpose,
                cost,
                0,
                0,
                string.Empty,
                "PurchaseUpgrade:" + upgradeCfg.UpgradeType,
                meta);
        }

        private void LogVehicleInsuranceClaimedEvent(
            VehicleRecord rec,
            string claimType,
            AccountType paymentAccount,
            long grossCost,
            long discount,
            long netPaid,
            string idempotencyKey)
        {
            if (_eventLog == null)
            {
                return;
            }

            var meta = new Dictionary<string, string>
            {
                { "vehicleId", rec.VehicleId },
                { "claimType", claimType ?? string.Empty },
                { "grossCost", grossCost.ToString(CultureInfo.InvariantCulture) },
                { "discount", discount.ToString(CultureInfo.InvariantCulture) },
                { "netPaid", netPaid.ToString(CultureInfo.InvariantCulture) },
                { "claimsUsed", rec.Upgrades.InsuranceClaimsUsed.ToString(CultureInfo.InvariantCulture) },
                { "totalSaved", rec.Upgrades.TotalInsuranceSaved.ToString(CultureInfo.InvariantCulture) }
            };

            _eventLog.Append(
                DomainEventType.VehicleInsuranceClaimed,
                rec.VehicleId,
                idempotencyKey ?? string.Empty,
                null,
                paymentAccount,
                TransactionPurpose.VehicleInsuranceClaim,
                discount,
                0,
                0,
                string.Empty,
                "InsuranceClaim:" + claimType,
                meta);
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
