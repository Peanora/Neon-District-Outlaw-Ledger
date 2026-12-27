using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using NeonDistrict.Core;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;

namespace NeonDistrict.Core.Tests
{
    [TestFixture]
    public class DeterministicReplayAndSessionTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "nd_session_tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }

        private static ExternalConfigCatalog LoadCatalog()
        {
            string path = Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets", "StreamingAssets", "Config", "game_catalog.json");
            return ExternalConfigCatalog.LoadFromFile(path);
        }

        [Test]
        public void GameDomainSession_FullCrossDomainFlow_AuditSummaryAndReplayAllPass()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir);

            // 1) Purchase sedan, deploy to street, damage, repair
            Assert.IsTrue(session.Vehicles.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "veh_buy_1").Ok);
            Assert.IsTrue(session.Vehicles.DeployToStreet("veh_sedan_01", "Drive out").Ok);
            Assert.IsTrue(session.Vehicles.ApplyDamage("veh_sedan_01", 100, "Totaled").Ok);
            Assert.IsTrue(session.Vehicles.RepairVehicle("veh_sedan_01", AccountType.Cash, "veh_rep_1").Ok);

            // 2) Complete multi-stage contract (Stealth)
            Assert.IsTrue(session.Contracts.AcceptContract("EncryptedConvoy", AccountType.Cash, "c_acc_1", "veh_sedan_01").Ok);
            Assert.IsTrue(session.Contracts.BeginExecution("EncryptedConvoy", ContractApproach.Stealth, "Silent").Ok);
            Assert.IsTrue(session.Contracts.AdvanceToEscape("EncryptedConvoy", "Escaping").Ok);
            Assert.IsTrue(session.Contracts.AdvanceToSettlement("EncryptedConvoy", "At safehouse").Ok);
            Assert.IsTrue(session.Contracts.SettleSuccess("EncryptedConvoy", "c_settle_1").Ok);

            // 3) Raise wanted level, launder dirty money with surcharge, decay wanted
            session.Combat.AddWantedHeat(2, "Police pursuit");
            Assert.IsTrue(session.Ledger.LaunderDirtyMoney(10000, session.Combat.WantedLevel, "safehouse_terminal", "laun_1").Ok);
            session.Combat.TickWantedCooldown(60.0, true);
            Assert.AreEqual(0, session.Combat.WantedLevel);

            // 4) Second contract aborted mid-execution (partial forfeit, vehicle damaged, rep loss)
            Assert.IsTrue(session.Contracts.AcceptContract("IndustrialStronghold", AccountType.Bank, "c_acc_2", "veh_sedan_01").Ok);
            Assert.IsTrue(session.Contracts.BeginExecution("IndustrialStronghold", ContractApproach.Assault).Ok);
            Assert.IsTrue(session.Contracts.AbortOrFailContract("IndustrialStronghold", "Hot zone", "c_abort_2", true).Ok);

            // 5) Save and inspect F9 audit summary
            Assert.IsTrue(session.SaveToSlot(1, "Post-Heist").Ok);

            DomainAuditSummary summary = session.GetAuditSummary();
            Assert.IsTrue(summary.AllChecksPassed, "Expected all audit checks to pass.");
            Assert.IsTrue(summary.LedgerReport.IsValid);
            Assert.AreEqual(0, summary.LedgerReport.Discrepancy);
            Assert.IsTrue(summary.ReplayReport.IsConsistent);
            Assert.IsEmpty(summary.ReplayReport.MismatchDetails);
            Assert.AreEqual(session.EventLog.Count, summary.ReplayReport.EventCount);
            Assert.IsTrue(summary.VehiclesCompliant);
            Assert.IsTrue(summary.FactionsInBounds);
            Assert.IsTrue(summary.CombatInBounds);
            Assert.IsTrue(summary.EventLogMonotonic);
            Assert.IsTrue(summary.SaveHealthOk);
            Assert.AreEqual(1, summary.OwnedVehicleCount);

            string f9Text = summary.FormatForF9Display();
            Assert.IsTrue(f9Text.Contains("PASS"));
            Assert.IsTrue(f9Text.Contains("总账守恒"));
            Assert.IsTrue(f9Text.Contains("事件重放"));
        }

        [Test]
        public void GameDomainSession_SaveAndReloadMidContract_PreservesReplayConsistencyAfterMoreActions()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir);

            Assert.IsTrue(session.Vehicles.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "buy_v1").Ok);
            Assert.IsTrue(session.Contracts.AcceptContract("EncryptedConvoy", AccountType.Cash, "acc_v1", "veh_sedan_01").Ok);
            Assert.IsTrue(session.Contracts.BeginExecution("EncryptedConvoy", ContractApproach.Assault, "Loud").Ok);
            session.Combat.TakeDamage(35);
            session.Combat.FireActiveWeapon();
            session.Combat.FireActiveWeapon();

            Assert.IsTrue(session.SaveToSlot(2, "Mid-Contract").Ok);

            // Load into a brand-new session instance
            var reloaded = new GameDomainSession(catalog, _tempDir);
            SaveSlotLoadResult loadRes = reloaded.LoadFromSlot(2);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, loadRes.Status);

            Assert.AreEqual(session.Ledger.Cash, reloaded.Ledger.Cash);
            Assert.AreEqual(session.Ledger.Bank, reloaded.Ledger.Bank);
            Assert.AreEqual(session.Ledger.Escrow, reloaded.Ledger.Escrow);
            Assert.AreEqual(session.Combat.Armor, reloaded.Combat.Armor);
            Assert.AreEqual(session.Combat.ActiveWeapon.MagazineAmmo, reloaded.Combat.ActiveWeapon.MagazineAmmo);
            Assert.IsTrue(reloaded.Contracts.HasActiveContract);
            Assert.AreEqual(ContractStage.Execution, reloaded.Contracts.ActiveContract.Stage);
            Assert.AreEqual(ContractApproach.Assault, reloaded.Contracts.ActiveContract.Approach);
            Assert.IsTrue(reloaded.GetAuditSummary().AllChecksPassed);

            // Continue gameplay after load: finish contract & launder money -> replay must still match 100%
            Assert.IsTrue(reloaded.Contracts.AdvanceToEscape("EncryptedConvoy").Ok);
            Assert.IsTrue(reloaded.Contracts.AdvanceToSettlement("EncryptedConvoy").Ok);
            Assert.IsTrue(reloaded.Contracts.SettleSuccess("EncryptedConvoy", "settle_post_load").Ok);
            Assert.IsTrue(reloaded.Ledger.LaunderDirtyMoney(5000, 1, "safehouse_terminal", "laun_post_load").Ok);

            DomainAuditSummary postSummary = reloaded.GetAuditSummary();
            Assert.IsTrue(postSummary.AllChecksPassed);
            Assert.IsTrue(postSummary.ReplayReport.IsConsistent);
            Assert.IsTrue(postSummary.LedgerReport.IsValid);
            Assert.IsTrue(postSummary.EventLogMonotonic);
        }

        [Test]
        public void DeterministicReplayEngine_DetectsAccountVehicleFactionAndSequenceMismatches()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir);

            Assert.IsTrue(session.Vehicles.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "buy_r1").Ok);
            Assert.IsTrue(session.Factions.ApplyReputationDelta("street_guild", 15, "Favor").Ok);

            var engine = new DeterministicReplayEngine();

            // 1) Baseline matches
            ReplayAuditReport okReport = engine.Verify(
                catalog,
                session.InitialEconomy,
                session.EventLog.Events,
                session.Ledger.GetSnapshot(),
                session.Vehicles.GetAllOwnedVehicles(),
                session.Factions.GetAllStandings());
            Assert.IsTrue(okReport.IsConsistent);
            Assert.IsEmpty(okReport.MismatchDetails);

            // 2) Account drift detected
            AccountSnapshot driftedAccounts = session.Ledger.GetSnapshot();
            driftedAccounts.Bank += 500;
            ReplayAuditReport accFail = engine.Verify(
                catalog,
                session.InitialEconomy,
                session.EventLog.Events,
                driftedAccounts,
                session.Vehicles.GetAllOwnedVehicles(),
                session.Factions.GetAllStandings());
            Assert.IsFalse(accFail.IsConsistent);
            Assert.IsFalse(accFail.AccountsMatch);
            Assert.Greater(accFail.MismatchDetails.Count, 0);

            // 3) Vehicle state drift detected
            var driftedVehicles = new List<NeonDistrict.Core.Vehicles.VehicleRecord>(session.Vehicles.GetAllOwnedVehicles());
            driftedVehicles.Clear();
            ReplayAuditReport vehFail = engine.Verify(
                catalog,
                session.InitialEconomy,
                session.EventLog.Events,
                session.Ledger.GetSnapshot(),
                driftedVehicles,
                session.Factions.GetAllStandings());
            Assert.IsFalse(vehFail.IsConsistent);
            Assert.IsFalse(vehFail.VehiclesMatch);
            Assert.Greater(vehFail.MismatchDetails.Count, 0);

            // 4) Non-monotonic sequence detected
            var badSeqEvents = new List<DomainEvent>();
            for (int i = 0; i < session.EventLog.Events.Count; i++)
            {
                DomainEvent src = session.EventLog.Events[i];
                badSeqEvents.Add(new DomainEvent
                {
                    SequenceNumber = src.SequenceNumber + 1,
                    EventId = src.EventId,
                    EventType = src.EventType,
                    AggregateId = src.AggregateId,
                    IdempotencyKey = src.IdempotencyKey,
                    FromAccount = src.FromAccount,
                    ToAccount = src.ToAccount,
                    Purpose = src.Purpose,
                    Amount = src.Amount,
                    FeeAmount = src.FeeAmount,
                    WantedLevel = src.WantedLevel,
                    ChannelId = src.ChannelId,
                    Reason = src.Reason,
                    Metadata = new Dictionary<string, string>(src.Metadata)
                });
            }
            ReplayAuditReport seqFail = engine.Verify(
                catalog,
                session.InitialEconomy,
                badSeqEvents,
                session.Ledger.GetSnapshot(),
                session.Vehicles.GetAllOwnedVehicles(),
                session.Factions.GetAllStandings());
            Assert.IsFalse(seqFail.IsConsistent);
            Assert.IsFalse(seqFail.IsSequenceMonotonic);
        }
    }
}
