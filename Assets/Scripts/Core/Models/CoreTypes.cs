using System;
using System.Collections.Generic;

namespace NeonDistrict.Core.Models
{
    public enum AccountType
    {
        Cash = 0,
        Bank = 1,
        Dirty = 2,
        Escrow = 3
    }

    public enum TransactionType
    {
        Income = 0,
        Expense = 1,
        Transfer = 2,
        EscrowLock = 3,
        EscrowRefund = 4,
        EscrowForfeit = 5,
        Launder = 6
    }

    public enum TransactionPurpose
    {
        General = 0,
        ContractReward = 1,
        ContractDeposit = 2,
        ContractDepositRefund = 3,
        ContractDepositForfeit = 4,
        VehiclePurchase = 5,
        VehicleSale = 6,
        VehicleRepair = 7,
        VehicleImpoundRedeem = 8,
        WeaponPurchase = 9,
        AmmoPurchase = 10,
        ArmorPurchase = 11,
        AtmDeposit = 12,
        AtmWithdraw = 13,
        Launder = 14,
        Bounty = 15,
        Fine = 16
    }

    public enum VehicleState
    {
        GarageParked = 0,
        StreetInUse = 1,
        DamagedNeedsRepair = 2,
        PoliceImpounded = 3
    }

    public enum ContractStage
    {
        Inactive = 0,
        Preparation = 1,
        Execution = 2,
        Escape = 3,
        Settlement = 4,
        Completed = 5,
        Failed = 6,
        Aborted = 7
    }

    public enum ContractApproach
    {
        None = 0,
        Stealth = 1,
        Assault = 2
    }

    public enum DomainEventType
    {
        LedgerIncome = 0,
        LedgerExpense = 1,
        LedgerTransfer = 2,
        LedgerEscrowLock = 3,
        LedgerEscrowRefund = 4,
        LedgerEscrowForfeit = 5,
        LedgerLaunder = 6,
        VehicleStateChanged = 7,
        ContractStageChanged = 8,
        FactionReputationChanged = 9,
        WantedLevelChanged = 10,
        Custom = 99
    }

    public static class LedgerErrors
    {
        public const string None = "";
        public const string InsufficientFunds = "INSUFFICIENT_FUNDS";
        public const string DirtyMoneyForbidden = "DIRTY_MONEY_FORBIDDEN";
        public const string InvalidAmount = "INVALID_AMOUNT";
        public const string InvalidAccount = "INVALID_ACCOUNT";
        public const string InvalidChannel = "INVALID_CHANNEL";
        public const string InvalidIdempotencyKey = "INVALID_IDEMPOTENCY_KEY";
    }

    public sealed class InitialEconomyConfig
    {
        public long Cash { get; set; }
        public long Bank { get; set; }
        public long Dirty { get; set; }
        public long Escrow { get; set; }

        public long TotalAssets
        {
            get { return Cash + Bank + Dirty + Escrow; }
        }
    }

    public sealed class NumericLimitsConfig
    {
        public int MaxHealth { get; set; }
        public int MaxArmor { get; set; }
        public int MinWantedLevel { get; set; }
        public int MaxWantedLevel { get; set; }
        public int MinReputation { get; set; }
        public int MaxReputation { get; set; }
        public int WantedDecaySecondsPerStar { get; set; }
    }

    public sealed class FactionConfig
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public int InitialReputation { get; set; }
        public int HostileThreshold { get; set; }
        public int FriendlyThreshold { get; set; }
        public double MaxDiscountRate { get; set; }
        public double MaxMarkupRate { get; set; }
    }

    public sealed class VehicleConfig
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string VehicleClass { get; set; }
        public long Price { get; set; }
        public long RepairCostBase { get; set; }
        public long ImpoundFine { get; set; }
        public int MaxDurability { get; set; }
        public double TopSpeed { get; set; }
        public double Acceleration { get; set; }
        public double Handling { get; set; }
        public double NitroCapacity { get; set; }
        public string RequiredFactionId { get; set; }
        public int MinReputation { get; set; }
        public string AssetPath { get; set; }
    }

    public sealed class WeaponConfig
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string WeaponType { get; set; }
        public long Price { get; set; }
        public long AmmoPricePerMag { get; set; }
        public int MagazineSize { get; set; }
        public int MaxReserveAmmo { get; set; }
        public int Damage { get; set; }
        public double FireRate { get; set; }
        public double Recoil { get; set; }
        public double Spread { get; set; }
        public double Range { get; set; }
        public string AssetPath { get; set; }
    }

    public sealed class ArmorItemConfig
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public long Price { get; set; }
        public int ArmorRestore { get; set; }
    }

    public sealed class ContractConfig
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string FactionId { get; set; }
        public string RivalFactionId { get; set; }
        public int MinReputation { get; set; }
        public long DepositAmount { get; set; }
        public long BaseDirtyReward { get; set; }
        public long StealthBonusDirty { get; set; }
        public long AssaultBonusDirty { get; set; }
        public long CleanBonusCash { get; set; }
        public int TimeLimitSeconds { get; set; }
        public int RepGainOnSuccess { get; set; }
        public int RepLossOnFail { get; set; }
        public int RivalRepDelta { get; set; }
        public double ForfeitRatioOnAbort { get; set; }
        public List<string> Stages { get; set; }

        public ContractConfig()
        {
            Stages = new List<string>();
        }
    }

    public sealed class LaunderChannelConfig
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public double BaseFeeRate { get; set; }
        public double WantedSurchargePerStar { get; set; }
        public double MaxFeeRate { get; set; }
        public int CooldownSeconds { get; set; }
        public long MinAmount { get; set; }
        public long MaxAmount { get; set; }
        public AccountType TargetAccount { get; set; }
        public string RequiredFactionId { get; set; }
        public int MinReputation { get; set; }
    }

    public sealed class GameCatalogData
    {
        public int ConfigVersion { get; set; }
        public InitialEconomyConfig InitialEconomy { get; set; }
        public NumericLimitsConfig Limits { get; set; }
        public List<FactionConfig> Factions { get; set; }
        public List<VehicleConfig> Vehicles { get; set; }
        public List<WeaponConfig> Weapons { get; set; }
        public List<ArmorItemConfig> ArmorItems { get; set; }
        public List<ContractConfig> Contracts { get; set; }
        public List<LaunderChannelConfig> LaunderChannels { get; set; }

        public GameCatalogData()
        {
            Factions = new List<FactionConfig>();
            Vehicles = new List<VehicleConfig>();
            Weapons = new List<WeaponConfig>();
            ArmorItems = new List<ArmorItemConfig>();
            Contracts = new List<ContractConfig>();
            LaunderChannels = new List<LaunderChannelConfig>();
        }
    }

    public sealed class AccountSnapshot
    {
        public long Cash { get; set; }
        public long Bank { get; set; }
        public long Dirty { get; set; }
        public long Escrow { get; set; }

        public long TotalAssets
        {
            get { return Cash + Bank + Dirty + Escrow; }
        }
    }

    public sealed class LedgerTransaction
    {
        public long SequenceNumber { get; set; }
        public string TransactionId { get; set; }
        public string IdempotencyKey { get; set; }
        public string TimestampUtc { get; set; }
        public TransactionType Type { get; set; }
        public TransactionPurpose Purpose { get; set; }
        public AccountType? FromAccount { get; set; }
        public AccountType? ToAccount { get; set; }
        public long Amount { get; set; }
        public long FeeAmount { get; set; }
        public long NetAmount { get; set; }
        public string ChannelId { get; set; }
        public int WantedLevel { get; set; }
        public string Note { get; set; }
        public long CashAfter { get; set; }
        public long BankAfter { get; set; }
        public long DirtyAfter { get; set; }
        public long EscrowAfter { get; set; }
    }

    public sealed class LedgerResult
    {
        public bool Ok { get; set; }
        public bool IsIdempotentReplay { get; set; }
        public string ErrorCode { get; set; }
        public string ErrorMessage { get; set; }
        public LedgerTransaction Transaction { get; set; }

        public static LedgerResult Success(LedgerTransaction tx, bool isReplay = false)
        {
            return new LedgerResult
            {
                Ok = true,
                IsIdempotentReplay = isReplay,
                ErrorCode = LedgerErrors.None,
                ErrorMessage = string.Empty,
                Transaction = tx
            };
        }

        public static LedgerResult Failure(string errorCode, string message)
        {
            return new LedgerResult
            {
                Ok = false,
                IsIdempotentReplay = false,
                ErrorCode = errorCode ?? string.Empty,
                ErrorMessage = message ?? string.Empty,
                Transaction = null
            };
        }
    }

    public sealed class LedgerConservationReport
    {
        public bool IsValid { get; set; }
        public long InitialTotalAssets { get; set; }
        public long TotalIncome { get; set; }
        public long TotalExpense { get; set; }
        public long TotalFees { get; set; }
        public long TotalForfeits { get; set; }
        public long ExpectedTotalAssets { get; set; }
        public long ActualTotalAssets { get; set; }
        public long Discrepancy { get; set; }
        public int TransactionCount { get; set; }
    }

    public sealed class DomainEvent
    {
        public long SequenceNumber { get; set; }
        public string EventId { get; set; }
        public DomainEventType EventType { get; set; }
        public string TimestampUtc { get; set; }
        public string AggregateId { get; set; }
        public string IdempotencyKey { get; set; }
        public AccountType? FromAccount { get; set; }
        public AccountType? ToAccount { get; set; }
        public TransactionPurpose Purpose { get; set; }
        public long Amount { get; set; }
        public long FeeAmount { get; set; }
        public int WantedLevel { get; set; }
        public string ChannelId { get; set; }
        public string Reason { get; set; }
        public Dictionary<string, string> Metadata { get; set; }

        public DomainEvent()
        {
            Metadata = new Dictionary<string, string>();
        }
    }
}
