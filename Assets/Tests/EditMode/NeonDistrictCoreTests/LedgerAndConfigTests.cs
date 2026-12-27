using System;
using System.IO;
using NUnit.Framework;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Tests
{
    [TestFixture]
    public class LedgerAndConfigTests
    {
        private static string GetCatalogPath()
        {
            return Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets", "StreamingAssets", "Config", "game_catalog.json");
        }

        [Test]
        public void ExternalConfigCatalog_LoadsGameCatalogJson_WithAllRequiredSections()
        {
            string path = GetCatalogPath();
            Assert.IsTrue(File.Exists(path), "Expected game_catalog.json at " + path);

            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(path);
            Assert.AreEqual(1, catalog.Data.ConfigVersion);
            Assert.GreaterOrEqual(catalog.Data.Factions.Count, 3);
            Assert.GreaterOrEqual(catalog.Data.Vehicles.Count, 3);
            Assert.GreaterOrEqual(catalog.Data.Weapons.Count, 3);
            Assert.GreaterOrEqual(catalog.Data.Contracts.Count, 3);
            Assert.GreaterOrEqual(catalog.Data.LaunderChannels.Count, 2);

            Assert.AreEqual("街区商会", catalog.GetFaction("street_guild").DisplayName);
            Assert.AreEqual("高速跑车", catalog.GetVehicle("veh_sports_01").DisplayName);
            Assert.AreEqual("战术突击步枪 AK-47", catalog.GetWeapon("wpn_ak47").DisplayName);
            Assert.AreEqual(AccountType.Bank, catalog.GetLaunderChannel("safehouse_terminal").TargetAccount);
        }

        [Test]
        public void ExternalConfigCatalog_RejectsMalformedOrInvalidConfig()
        {
            ExternalConfigCatalog catalog;
            string error;

            Assert.IsFalse(ExternalConfigCatalog.TryLoadFromJson("{ broken json", out catalog, out error));
            Assert.IsFalse(string.IsNullOrEmpty(error));

            string negativeBalanceJson = File.ReadAllText(GetCatalogPath()).Replace("\"cash\": 2500", "\"cash\": -50");
            Assert.Throws<ConfigValidationException>(() => ExternalConfigCatalog.LoadFromJson(negativeBalanceJson));
        }

        [Test]
        public void ExternalConfigCatalog_SupportsHotReloadFromDisk()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), "nd_catalog_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                string original = File.ReadAllText(GetCatalogPath());
                File.WriteAllText(tempFile, original);

                ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(tempFile);
                Assert.AreEqual(2500, catalog.Data.InitialEconomy.Cash);
                Assert.AreEqual(1, catalog.LoadCount);

                File.WriteAllText(tempFile, original.Replace("\"cash\": 2500", "\"cash\": 4200"));
                catalog.Reload();

                Assert.AreEqual(4200, catalog.Data.InitialEconomy.Cash);
                Assert.AreEqual(2, catalog.LoadCount);
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        [Test]
        public void AccountLedger_EnforcesIdempotency_WithoutDoubleCharge()
        {
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(GetCatalogPath());
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(catalog.Data.InitialEconomy, catalog, eventLog);

            LedgerResult first = ledger.RecordExpense(
                AccountType.Bank, 8000, TransactionPurpose.VehiclePurchase, "buy_sedan_001", "Buy sedan");
            Assert.IsTrue(first.Ok);
            Assert.IsFalse(first.IsIdempotentReplay);
            Assert.AreEqual(4000, ledger.Bank);
            Assert.AreEqual(1, ledger.Transactions.Count);
            Assert.AreEqual(1, eventLog.Count);

            LedgerResult replay = ledger.RecordExpense(
                AccountType.Bank, 8000, TransactionPurpose.VehiclePurchase, "buy_sedan_001", "Buy sedan retry");
            Assert.IsTrue(replay.Ok);
            Assert.IsTrue(replay.IsIdempotentReplay);
            Assert.AreEqual(first.Transaction.TransactionId, replay.Transaction.TransactionId);
            Assert.AreEqual(4000, ledger.Bank);
            Assert.AreEqual(1, ledger.Transactions.Count);
            Assert.AreEqual(1, eventLog.Count);

            Assert.IsTrue(ledger.VerifyConservation().IsValid);
        }

        [Test]
        public void AccountLedger_EnforcesErrorCodes_ForInvalidAmountInsufficientFundsAndDirtyMoney()
        {
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(GetCatalogPath());
            var ledger = new AccountLedger(1000, 2000, 50000, 0, catalog);

            LedgerResult zeroRes = ledger.RecordIncome(AccountType.Cash, 0, TransactionPurpose.Bounty, "inc_zero");
            Assert.IsFalse(zeroRes.Ok);
            Assert.AreEqual(LedgerErrors.InvalidAmount, zeroRes.ErrorCode);

            LedgerResult negRes = ledger.RecordExpense(AccountType.Cash, -100, TransactionPurpose.AmmoPurchase, "exp_neg");
            Assert.IsFalse(negRes.Ok);
            Assert.AreEqual(LedgerErrors.InvalidAmount, negRes.ErrorCode);

            LedgerResult insufficientRes = ledger.RecordExpense(
                AccountType.Cash, 1500, TransactionPurpose.WeaponPurchase, "exp_over");
            Assert.IsFalse(insufficientRes.Ok);
            Assert.AreEqual(LedgerErrors.InsufficientFunds, insufficientRes.ErrorCode);
            Assert.AreEqual(1000, ledger.Cash);

            LedgerResult dirtyCarRes = ledger.RecordExpense(
                AccountType.Dirty, 8000, TransactionPurpose.VehiclePurchase, "dirty_buy_car");
            Assert.IsFalse(dirtyCarRes.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyCarRes.ErrorCode);

            LedgerResult dirtyRedeemRes = ledger.RecordExpense(
                AccountType.Dirty, 1200, TransactionPurpose.VehicleImpoundRedeem, "dirty_redeem_car");
            Assert.IsFalse(dirtyRedeemRes.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyRedeemRes.ErrorCode);

            LedgerResult dirtyTransferRes = ledger.Transfer(
                AccountType.Dirty, AccountType.Bank, 1000, TransactionPurpose.AtmDeposit, "dirty_atm");
            Assert.IsFalse(dirtyTransferRes.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyTransferRes.ErrorCode);

            Assert.IsTrue(ledger.VerifyConservation().IsValid);
        }

        [Test]
        public void AccountLedger_CalculateLaunderFee_ScalesWithWantedLevelAndCapsAtMaxRate()
        {
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(GetCatalogPath());
            var ledger = new AccountLedger(catalog.Data.InitialEconomy, catalog);

            long fee0 = ledger.CalculateLaunderFee(10000, 0, "safehouse_terminal");
            long fee3 = ledger.CalculateLaunderFee(10000, 3, "safehouse_terminal");
            long fee5 = ledger.CalculateLaunderFee(10000, 5, "safehouse_terminal");

            Assert.AreEqual(1500, fee0);
            Assert.AreEqual(2700, fee3);
            Assert.AreEqual(3500, fee5);
            Assert.Greater(fee3, fee0);
            Assert.Greater(fee5, fee3);
        }

        [Test]
        public void AccountLedger_ConservationAndEventLogReplay_StayExactAcrossFullFlow()
        {
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(GetCatalogPath());
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(catalog.Data.InitialEconomy, catalog, eventLog);

            Assert.IsTrue(ledger.LockEscrow(AccountType.Cash, 1500, "dep_01", "Convoy deposit").Ok);
            Assert.IsTrue(ledger.RecordIncome(AccountType.Dirty, 11500, TransactionPurpose.ContractReward, "rew_01", "Convoy reward").Ok);
            Assert.IsTrue(ledger.RefundEscrow(AccountType.Cash, 1500, "ref_01", "Refund deposit").Ok);

            Assert.IsTrue(ledger.LockEscrow(AccountType.Bank, 2000, "dep_02", "Dock deposit").Ok);
            Assert.IsTrue(ledger.ForfeitEscrow(1200, "forf_02", "Abort forfeit").Ok);
            Assert.IsTrue(ledger.RefundEscrow(AccountType.Bank, 800, "ref_02", "Abort partial refund").Ok);

            LedgerResult launderRes = ledger.LaunderDirtyMoney(10000, 2, "safehouse_terminal", "laun_01", "Launder dirty");
            Assert.IsTrue(launderRes.Ok);
            Assert.AreEqual(2300, launderRes.Transaction.FeeAmount);
            Assert.AreEqual(7700, launderRes.Transaction.NetAmount);

            Assert.IsTrue(ledger.Transfer(AccountType.Cash, AccountType.Bank, 1000, TransactionPurpose.AtmDeposit, "atm_01").Ok);
            Assert.IsTrue(ledger.RecordExpense(AccountType.Bank, 8000, TransactionPurpose.VehiclePurchase, "veh_01").Ok);

            LedgerConservationReport report = ledger.VerifyConservation();
            Assert.IsTrue(report.IsValid);
            Assert.AreEqual(0, report.Discrepancy);
            Assert.AreEqual(11500, report.TotalIncome);
            Assert.AreEqual(8000, report.TotalExpense);
            Assert.AreEqual(2300, report.TotalFees);
            Assert.AreEqual(1200, report.TotalForfeits);
            Assert.AreEqual(ledger.TotalAssets, report.ExpectedTotalAssets);

            Assert.AreEqual(9, eventLog.Count);
            Assert.IsTrue(eventLog.VerifyMonotonicSequence());
            Assert.AreEqual(9, eventLog.LastSequenceNumber);

            AccountLedger replayed = AccountLedger.ReplayFromEvents(
                catalog.Data.InitialEconomy, eventLog.Events, catalog);
            Assert.AreEqual(ledger.Cash, replayed.Cash);
            Assert.AreEqual(ledger.Bank, replayed.Bank);
            Assert.AreEqual(ledger.Dirty, replayed.Dirty);
            Assert.AreEqual(ledger.Escrow, replayed.Escrow);
            Assert.IsTrue(replayed.VerifyConservation().IsValid);
        }

        [Test]
        public void DomainEventLog_RejectsNonMonotonicSequenceOnLoad()
        {
            var log = new DomainEventLog();
            var badEvents = new[]
            {
                new DomainEvent { SequenceNumber = 1, EventType = DomainEventType.Custom },
                new DomainEvent { SequenceNumber = 3, EventType = DomainEventType.Custom }
            };

            Assert.Throws<InvalidOperationException>(() => log.LoadEvents(badEvents));
        }
    }
}
