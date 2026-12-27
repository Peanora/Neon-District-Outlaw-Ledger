using System;
using System.Collections.Generic;
using System.Globalization;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Economy
{
    public sealed class AccountLedger
    {
        private readonly Dictionary<AccountType, long> _balances;
        private readonly List<LedgerTransaction> _transactions = new List<LedgerTransaction>();
        private readonly Dictionary<string, LedgerTransaction> _transactionsByKey = new Dictionary<string, LedgerTransaction>(StringComparer.Ordinal);
        private readonly ExternalConfigCatalog _catalog;
        private readonly DomainEventLog _eventLog;
        private long _nextSequenceNumber = 1;

        public long InitialTotalAssets { get; private set; }
        public long Cash { get { return _balances[AccountType.Cash]; } }
        public long Bank { get { return _balances[AccountType.Bank]; } }
        public long Dirty { get { return _balances[AccountType.Dirty]; } }
        public long Escrow { get { return _balances[AccountType.Escrow]; } }
        public long TotalAssets { get { return Cash + Bank + Dirty + Escrow; } }

        public IReadOnlyList<LedgerTransaction> Transactions
        {
            get { return _transactions.AsReadOnly(); }
        }

        public DomainEventLog EventLog
        {
            get { return _eventLog; }
        }

        public AccountLedger(InitialEconomyConfig initial, ExternalConfigCatalog catalog = null, DomainEventLog eventLog = null)
            : this(
                initial != null ? initial.Cash : 0,
                initial != null ? initial.Bank : 0,
                initial != null ? initial.Dirty : 0,
                initial != null ? initial.Escrow : 0,
                catalog,
                eventLog)
        {
        }

        public AccountLedger(
            long initialCash,
            long initialBank,
            long initialDirty,
            long initialEscrow = 0,
            ExternalConfigCatalog catalog = null,
            DomainEventLog eventLog = null)
        {
            if (initialCash < 0 || initialBank < 0 || initialDirty < 0 || initialEscrow < 0)
            {
                throw new ArgumentOutOfRangeException("Initial account balances cannot be negative.");
            }

            _balances = new Dictionary<AccountType, long>
            {
                { AccountType.Cash, initialCash },
                { AccountType.Bank, initialBank },
                { AccountType.Dirty, initialDirty },
                { AccountType.Escrow, initialEscrow }
            };
            InitialTotalAssets = initialCash + initialBank + initialDirty + initialEscrow;
            _catalog = catalog;
            _eventLog = eventLog;
        }

        public long GetBalance(AccountType account)
        {
            return _balances[account];
        }

        public AccountSnapshot GetSnapshot()
        {
            return new AccountSnapshot
            {
                Cash = Cash,
                Bank = Bank,
                Dirty = Dirty,
                Escrow = Escrow
            };
        }

        public long CalculateLaunderFee(long amount, int wantedLevel, string channelId, double alertFeeSurcharge = 0d)
        {
            if (amount <= 0)
            {
                return 0;
            }

            LaunderChannelConfig channel = ResolveLaunderChannel(channelId);
            if (channel == null)
            {
                throw new ArgumentException("Unknown launder channel: " + channelId, "channelId");
            }

            int minWanted = _catalog != null ? _catalog.Data.Limits.MinWantedLevel : 0;
            int maxWanted = _catalog != null ? _catalog.Data.Limits.MaxWantedLevel : 5;
            int clampedWanted = Math.Max(minWanted, Math.Min(maxWanted, wantedLevel));

            double minRate = Math.Max(0.0, Math.Min(1.0, channel.MinFeeRate));
            double maxRate = Math.Max(minRate, Math.Min(1.0, channel.MaxFeeRate));
            double rawRate = channel.BaseFeeRate + clampedWanted * channel.WantedSurchargePerStar + alertFeeSurcharge;
            double effectiveRate = Math.Max(minRate, Math.Min(maxRate, rawRate));
            long fee = (long)Math.Round(amount * effectiveRate, MidpointRounding.AwayFromZero);
            if (fee < 0) fee = 0;
            if (fee > amount) fee = amount;
            return fee;
        }

        public LedgerResult RecordIncome(
            AccountType targetAccount,
            long amount,
            TransactionPurpose purpose,
            string idempotencyKey,
            string note = "")
        {
            LedgerResult keyCheck;
            if (!TryCheckIdempotency(idempotencyKey, out keyCheck))
            {
                return keyCheck;
            }
            if (amount <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Income amount must be > 0.");
            }
            if (targetAccount == AccountType.Escrow)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "Direct income into Escrow is not allowed.");
            }

            _balances[targetAccount] += amount;
            var tx = CommitTransaction(
                TransactionType.Income,
                purpose,
                null,
                targetAccount,
                amount,
                0,
                amount,
                string.Empty,
                0,
                idempotencyKey,
                note,
                DomainEventType.LedgerIncome);

            return LedgerResult.Success(tx);
        }

        public LedgerResult RecordExpense(
            AccountType sourceAccount,
            long amount,
            TransactionPurpose purpose,
            string idempotencyKey,
            string note = "")
        {
            LedgerResult keyCheck;
            if (!TryCheckIdempotency(idempotencyKey, out keyCheck))
            {
                return keyCheck;
            }
            if (amount <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Expense amount must be > 0.");
            }
            if (sourceAccount == AccountType.Escrow)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "Use ForfeitEscrow for Escrow deductions.");
            }
            if (sourceAccount == AccountType.Dirty && IsDirtyMoneyForbiddenPurpose(purpose))
            {
                return LedgerResult.Failure(
                    LedgerErrors.DirtyMoneyForbidden,
                    "Dirty money cannot be used for " + purpose + ".");
            }
            if (_balances[sourceAccount] < amount)
            {
                return LedgerResult.Failure(LedgerErrors.InsufficientFunds, "Insufficient balance in " + sourceAccount + ".");
            }

            _balances[sourceAccount] -= amount;
            var tx = CommitTransaction(
                TransactionType.Expense,
                purpose,
                sourceAccount,
                null,
                amount,
                0,
                amount,
                string.Empty,
                0,
                idempotencyKey,
                note,
                DomainEventType.LedgerExpense);

            return LedgerResult.Success(tx);
        }

        public LedgerResult Transfer(
            AccountType fromAccount,
            AccountType toAccount,
            long amount,
            TransactionPurpose purpose,
            string idempotencyKey,
            string note = "")
        {
            LedgerResult keyCheck;
            if (!TryCheckIdempotency(idempotencyKey, out keyCheck))
            {
                return keyCheck;
            }
            if (amount <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Transfer amount must be > 0.");
            }
            if (fromAccount == toAccount || fromAccount == AccountType.Escrow || toAccount == AccountType.Escrow)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "Invalid transfer accounts.");
            }
            if (fromAccount == AccountType.Dirty)
            {
                return LedgerResult.Failure(
                    LedgerErrors.DirtyMoneyForbidden,
                    "Dirty money must be laundered before entering clean accounts.");
            }
            if (toAccount == AccountType.Dirty)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "Cannot transfer clean funds into Dirty account.");
            }
            if (_balances[fromAccount] < amount)
            {
                return LedgerResult.Failure(LedgerErrors.InsufficientFunds, "Insufficient balance in " + fromAccount + ".");
            }

            _balances[fromAccount] -= amount;
            _balances[toAccount] += amount;

            var tx = CommitTransaction(
                TransactionType.Transfer,
                purpose,
                fromAccount,
                toAccount,
                amount,
                0,
                amount,
                string.Empty,
                0,
                idempotencyKey,
                note,
                DomainEventType.LedgerTransfer);

            return LedgerResult.Success(tx);
        }

        public LedgerResult LockEscrow(
            AccountType sourceAccount,
            long amount,
            string idempotencyKey,
            string note = "")
        {
            LedgerResult keyCheck;
            if (!TryCheckIdempotency(idempotencyKey, out keyCheck))
            {
                return keyCheck;
            }
            if (amount <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Escrow lock amount must be > 0.");
            }
            if (sourceAccount == AccountType.Dirty)
            {
                return LedgerResult.Failure(LedgerErrors.DirtyMoneyForbidden, "Dirty money cannot be locked as contract deposit.");
            }
            if (sourceAccount == AccountType.Escrow)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "Cannot lock Escrow from Escrow.");
            }
            if (_balances[sourceAccount] < amount)
            {
                return LedgerResult.Failure(LedgerErrors.InsufficientFunds, "Insufficient balance in " + sourceAccount + ".");
            }

            _balances[sourceAccount] -= amount;
            _balances[AccountType.Escrow] += amount;

            var tx = CommitTransaction(
                TransactionType.EscrowLock,
                TransactionPurpose.ContractDeposit,
                sourceAccount,
                AccountType.Escrow,
                amount,
                0,
                amount,
                string.Empty,
                0,
                idempotencyKey,
                note,
                DomainEventType.LedgerEscrowLock);

            return LedgerResult.Success(tx);
        }

        public LedgerResult RefundEscrow(
            AccountType targetAccount,
            long amount,
            string idempotencyKey,
            string note = "")
        {
            LedgerResult keyCheck;
            if (!TryCheckIdempotency(idempotencyKey, out keyCheck))
            {
                return keyCheck;
            }
            if (amount <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Escrow refund amount must be > 0.");
            }
            if (targetAccount != AccountType.Cash && targetAccount != AccountType.Bank)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "Escrow can only be refunded to Cash or Bank.");
            }
            if (_balances[AccountType.Escrow] < amount)
            {
                return LedgerResult.Failure(LedgerErrors.InsufficientFunds, "Insufficient Escrow balance.");
            }

            _balances[AccountType.Escrow] -= amount;
            _balances[targetAccount] += amount;

            var tx = CommitTransaction(
                TransactionType.EscrowRefund,
                TransactionPurpose.ContractDepositRefund,
                AccountType.Escrow,
                targetAccount,
                amount,
                0,
                amount,
                string.Empty,
                0,
                idempotencyKey,
                note,
                DomainEventType.LedgerEscrowRefund);

            return LedgerResult.Success(tx);
        }

        public LedgerResult ForfeitEscrow(
            long amount,
            string idempotencyKey,
            string note = "")
        {
            LedgerResult keyCheck;
            if (!TryCheckIdempotency(idempotencyKey, out keyCheck))
            {
                return keyCheck;
            }
            if (amount <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Escrow forfeit amount must be > 0.");
            }
            if (_balances[AccountType.Escrow] < amount)
            {
                return LedgerResult.Failure(LedgerErrors.InsufficientFunds, "Insufficient Escrow balance.");
            }

            _balances[AccountType.Escrow] -= amount;

            var tx = CommitTransaction(
                TransactionType.EscrowForfeit,
                TransactionPurpose.ContractDepositForfeit,
                AccountType.Escrow,
                null,
                amount,
                0,
                amount,
                string.Empty,
                0,
                idempotencyKey,
                note,
                DomainEventType.LedgerEscrowForfeit);

            return LedgerResult.Success(tx);
        }

        public LedgerResult LaunderDirtyMoney(
            long grossAmount,
            int wantedLevel,
            string channelId,
            string idempotencyKey,
            string note = "",
            double alertFeeSurcharge = 0d)
        {
            LedgerResult keyCheck;
            if (!TryCheckIdempotency(idempotencyKey, out keyCheck))
            {
                return keyCheck;
            }
            if (grossAmount <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Launder amount must be > 0.");
            }

            LaunderChannelConfig channel = ResolveLaunderChannel(channelId);
            if (channel == null)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidChannel, "Unknown launder channel: " + channelId);
            }
            if (_balances[AccountType.Dirty] < grossAmount)
            {
                return LedgerResult.Failure(LedgerErrors.InsufficientFunds, "Insufficient Dirty balance.");
            }

            long fee = CalculateLaunderFee(grossAmount, wantedLevel, channelId, alertFeeSurcharge);
            long net = grossAmount - fee;

            _balances[AccountType.Dirty] -= grossAmount;
            _balances[channel.TargetAccount] += net;

            Dictionary<string, string> meta = null;
            if (alertFeeSurcharge != 0d)
            {
                meta = new Dictionary<string, string>
                {
                    { "alertFeeSurcharge", alertFeeSurcharge.ToString("R", CultureInfo.InvariantCulture) }
                };
            }

            var tx = CommitTransaction(
                TransactionType.Launder,
                TransactionPurpose.Launder,
                AccountType.Dirty,
                channel.TargetAccount,
                grossAmount,
                fee,
                net,
                channel.Id,
                wantedLevel,
                idempotencyKey,
                note,
                DomainEventType.LedgerLaunder,
                meta);

            return LedgerResult.Success(tx);
        }

        public LedgerConservationReport VerifyConservation()
        {
            long totalIncome = 0;
            long totalExpense = 0;
            long totalFees = 0;
            long totalForfeits = 0;

            for (int i = 0; i < _transactions.Count; i++)
            {
                LedgerTransaction tx = _transactions[i];
                switch (tx.Type)
                {
                    case TransactionType.Income:
                        totalIncome += tx.Amount;
                        break;
                    case TransactionType.Expense:
                        totalExpense += tx.Amount;
                        break;
                    case TransactionType.EscrowForfeit:
                        totalForfeits += tx.Amount;
                        break;
                    case TransactionType.Launder:
                        totalFees += tx.FeeAmount;
                        break;
                }
            }

            long expected = InitialTotalAssets + totalIncome - (totalExpense + totalFees + totalForfeits);
            long actual = Cash + Bank + Dirty + Escrow;
            long discrepancy = actual - expected;
            bool nonNegative = Cash >= 0 && Bank >= 0 && Dirty >= 0 && Escrow >= 0;

            return new LedgerConservationReport
            {
                IsValid = nonNegative && discrepancy == 0,
                InitialTotalAssets = InitialTotalAssets,
                TotalIncome = totalIncome,
                TotalExpense = totalExpense,
                TotalFees = totalFees,
                TotalForfeits = totalForfeits,
                ExpectedTotalAssets = expected,
                ActualTotalAssets = actual,
                Discrepancy = discrepancy,
                TransactionCount = _transactions.Count
            };
        }

        public static AccountLedger ReplayFromEvents(
            InitialEconomyConfig initial,
            IEnumerable<DomainEvent> events,
            ExternalConfigCatalog catalog = null)
        {
            var replayLog = new DomainEventLog();
            var ledger = new AccountLedger(initial, catalog, replayLog);
            if (events == null)
            {
                return ledger;
            }

            foreach (DomainEvent evt in events)
            {
                if (evt == null) continue;
                LedgerResult res = null;
                switch (evt.EventType)
                {
                    case DomainEventType.LedgerIncome:
                        if (evt.ToAccount.HasValue)
                        {
                            res = ledger.RecordIncome(evt.ToAccount.Value, evt.Amount, evt.Purpose, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerExpense:
                        if (evt.FromAccount.HasValue)
                        {
                            res = ledger.RecordExpense(evt.FromAccount.Value, evt.Amount, evt.Purpose, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerTransfer:
                        if (evt.FromAccount.HasValue && evt.ToAccount.HasValue)
                        {
                            res = ledger.Transfer(evt.FromAccount.Value, evt.ToAccount.Value, evt.Amount, evt.Purpose, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerEscrowLock:
                        if (evt.FromAccount.HasValue)
                        {
                            res = ledger.LockEscrow(evt.FromAccount.Value, evt.Amount, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerEscrowRefund:
                        if (evt.ToAccount.HasValue)
                        {
                            res = ledger.RefundEscrow(evt.ToAccount.Value, evt.Amount, evt.IdempotencyKey, evt.Reason);
                        }
                        break;
                    case DomainEventType.LedgerEscrowForfeit:
                        res = ledger.ForfeitEscrow(evt.Amount, evt.IdempotencyKey, evt.Reason);
                        break;
                    case DomainEventType.LedgerLaunder:
                        double surcharge = 0d;
                        if (evt.Metadata != null)
                        {
                            string surchargeStr;
                            if (evt.Metadata.TryGetValue("alertFeeSurcharge", out surchargeStr))
                            {
                                double.TryParse(surchargeStr, NumberStyles.Float, CultureInfo.InvariantCulture, out surcharge);
                            }
                        }
                        res = ledger.LaunderDirtyMoney(evt.Amount, evt.WantedLevel, evt.ChannelId, evt.IdempotencyKey, evt.Reason, surcharge);
                        break;
                }

                if (res != null && !res.Ok)
                {
                    throw new InvalidOperationException(
                        string.Format("Event replay failed at seq {0} ({1}): {2}", evt.SequenceNumber, evt.EventType, res.ErrorCode));
                }
            }

            return ledger;
        }

        private bool TryCheckIdempotency(string idempotencyKey, out LedgerResult result)
        {
            if (string.IsNullOrWhiteSpace(idempotencyKey))
            {
                result = LedgerResult.Failure(LedgerErrors.InvalidIdempotencyKey, "IdempotencyKey is required.");
                return false;
            }

            LedgerTransaction existing;
            if (_transactionsByKey.TryGetValue(idempotencyKey, out existing))
            {
                result = LedgerResult.Success(existing, true);
                return false;
            }

            result = null;
            return true;
        }

        private static bool IsDirtyMoneyForbiddenPurpose(TransactionPurpose purpose)
        {
            return purpose == TransactionPurpose.VehiclePurchase
                || purpose == TransactionPurpose.VehicleImpoundRedeem
                || purpose == TransactionPurpose.VehicleRepair
                || purpose == TransactionPurpose.VehicleUpgrade
                || purpose == TransactionPurpose.VehicleInsurancePremium
                || purpose == TransactionPurpose.ContractDeposit
                || purpose == TransactionPurpose.Fine;
        }

        private LaunderChannelConfig ResolveLaunderChannel(string channelId)
        {
            if (string.IsNullOrWhiteSpace(channelId))
            {
                return null;
            }
            if (_catalog != null)
            {
                LaunderChannelConfig cfg;
                return _catalog.TryGetLaunderChannel(channelId, out cfg) ? cfg : null;
            }

            if (string.Equals(channelId, "safehouse_terminal", StringComparison.Ordinal))
            {
                return new LaunderChannelConfig
                {
                    Id = "safehouse_terminal",
                    DisplayName = "安全屋洗钱终端",
                    MinFeeRate = 0.05,
                    BaseFeeRate = 0.15,
                    WantedSurchargePerStar = 0.04,
                    MaxFeeRate = 0.55,
                    TargetAccount = AccountType.Bank,
                    MinAmount = 100,
                    MaxAmount = 100000
                };
            }
            return null;
        }

        private LedgerTransaction CommitTransaction(
            TransactionType type,
            TransactionPurpose purpose,
            AccountType? fromAccount,
            AccountType? toAccount,
            long amount,
            long feeAmount,
            long netAmount,
            string channelId,
            int wantedLevel,
            string idempotencyKey,
            string note,
            DomainEventType eventType,
            Dictionary<string, string> metadata = null)
        {
            long seq = _nextSequenceNumber++;
            string timestamp = DateTime.UtcNow.ToString("O");
            var tx = new LedgerTransaction
            {
                SequenceNumber = seq,
                TransactionId = "tx_" + seq.ToString("D8"),
                IdempotencyKey = idempotencyKey,
                TimestampUtc = timestamp,
                Type = type,
                Purpose = purpose,
                FromAccount = fromAccount,
                ToAccount = toAccount,
                Amount = amount,
                FeeAmount = feeAmount,
                NetAmount = netAmount,
                ChannelId = channelId ?? string.Empty,
                WantedLevel = wantedLevel,
                Note = note ?? string.Empty,
                CashAfter = Cash,
                BankAfter = Bank,
                DirtyAfter = Dirty,
                EscrowAfter = Escrow
            };

            _transactions.Add(tx);
            _transactionsByKey[idempotencyKey] = tx;

            if (_eventLog != null)
            {
                _eventLog.Append(
                    eventType,
                    "ledger",
                    idempotencyKey,
                    fromAccount,
                    toAccount,
                    purpose,
                    amount,
                    feeAmount,
                    wantedLevel,
                    channelId,
                    note,
                    metadata,
                    timestamp);
            }

            return tx;
        }
    }
}
