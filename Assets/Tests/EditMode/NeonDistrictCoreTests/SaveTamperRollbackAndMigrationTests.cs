using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using NeonDistrict.Core;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;

namespace NeonDistrict.Core.Tests
{
    [TestFixture]
    public class SaveTamperRollbackAndMigrationTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "nd_save_tests_" + Guid.NewGuid().ToString("N"));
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
        public void AtomicSaveSlotStore_MultiSlotSaveAndBackupRotation_MaintainsIsolation()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir);

            // Save slot 1 initial state
            SaveSlotWriteResult w1 = session.SaveToSlot(1, "Initial Save");
            Assert.IsTrue(w1.Ok);
            Assert.IsFalse(w1.RotatedBackup);
            Assert.IsTrue(File.Exists(session.SaveStore.GetPrimaryPath(1)));
            Assert.IsFalse(File.Exists(session.SaveStore.GetTempPath(1)));
            Assert.IsFalse(File.Exists(session.SaveStore.GetBackupPath(1)));

            // Perform income and save slot 2 independently
            Assert.IsTrue(session.Ledger.RecordIncome(AccountType.Cash, 3000, TransactionPurpose.Bounty, "bounty_s2").Ok);
            SaveSlotWriteResult w2 = session.SaveToSlot(2, "Slot Two");
            Assert.IsTrue(w2.Ok);
            Assert.AreEqual(5500, session.Ledger.Cash);

            // Second save to slot 1 rotates previous healthy primary into .bak
            SaveSlotWriteResult w1Second = session.SaveToSlot(1, "Updated Slot One");
            Assert.IsTrue(w1Second.Ok);
            Assert.IsTrue(w1Second.RotatedBackup);
            Assert.IsTrue(File.Exists(session.SaveStore.GetBackupPath(1)));
            Assert.IsFalse(File.Exists(session.SaveStore.GetTempPath(1)));

            // Slot 3 does not exist
            SaveSlotLoadResult notFound = session.SaveStore.LoadSlot(3);
            Assert.AreEqual(SaveLoadStatus.NotFound, notFound.Status);
            Assert.IsNull(notFound.Snapshot);

            // Primary of slot 1 has 5500 cash; slot 2 also loads cleanly
            SaveSlotLoadResult load1 = session.SaveStore.LoadSlot(1);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, load1.Status);
            Assert.AreEqual(5500, load1.Snapshot.Accounts.Cash);
            Assert.AreEqual("Updated Slot One", load1.Snapshot.Label);

            SaveSlotLoadResult load2 = session.SaveStore.LoadSlot(2);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, load2.Status);
            Assert.AreEqual(5500, load2.Snapshot.Accounts.Cash);
            Assert.AreEqual("Slot Two", load2.Snapshot.Label);
        }

        [Test]
        public void AtomicSaveSlotStore_TamperedOrTruncatedPrimary_RollsBackToHealthyBackup()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir);

            // First healthy save: Cash = 2500
            Assert.IsTrue(session.SaveToSlot(1, "Healthy V1").Ok);

            // Second healthy save: Cash = 4000 (rotates 2500 save into .bak)
            Assert.IsTrue(session.Ledger.RecordIncome(AccountType.Cash, 1500, TransactionPurpose.Bounty, "b_01").Ok);
            Assert.IsTrue(session.SaveToSlot(1, "Healthy V2").Ok);

            // Tamper primary file: inflate cash 4000 -> 999999
            string primaryPath = session.SaveStore.GetPrimaryPath(1);
            string raw = File.ReadAllText(primaryPath, Encoding.UTF8);
            string tampered = raw.Replace("\"cash\":4000", "\"cash\":999999");
            Assert.AreNotEqual(raw, tampered);
            File.WriteAllText(primaryPath, tampered, new UTF8Encoding(false));

            // Loading into a fresh session must reject tampered primary and roll back to healthy .bak (Cash = 2500)
            var freshSession = new GameDomainSession(catalog, _tempDir);
            SaveSlotLoadResult rollbackRes = freshSession.LoadFromSlot(1);
            Assert.AreEqual(SaveLoadStatus.RolledBackToBackup, rollbackRes.Status);
            Assert.IsTrue(rollbackRes.LoadedSuccessfully);
            Assert.IsFalse(string.IsNullOrEmpty(rollbackRes.PrimaryError));
            Assert.AreEqual(2500, freshSession.Ledger.Cash);
            Assert.AreEqual("Healthy V1", rollbackRes.Snapshot.Label);

            // Truncate primary file mid-JSON -> still rolls back cleanly to .bak
            File.WriteAllText(primaryPath, raw.Substring(0, raw.Length / 2), new UTF8Encoding(false));
            SaveSlotLoadResult truncRes = freshSession.LoadFromSlot(1);
            Assert.AreEqual(SaveLoadStatus.RolledBackToBackup, truncRes.Status);
            Assert.AreEqual(2500, truncRes.Snapshot.Accounts.Cash);

            // Saving a new healthy snapshot when primary is corrupted does NOT overwrite healthy .bak with corrupt primary
            Assert.IsTrue(freshSession.Ledger.RecordIncome(AccountType.Cash, 500, TransactionPurpose.Bounty, "b_02").Ok);
            SaveSlotWriteResult recoverWrite = freshSession.SaveToSlot(1, "Recovered");
            Assert.IsTrue(recoverWrite.Ok);
            Assert.IsFalse(recoverWrite.RotatedBackup);
            SaveSlotHealthReport health = freshSession.SaveStore.InspectSlotHealth(1);
            Assert.IsTrue(health.PrimaryHealthy);
            Assert.IsTrue(health.BackupHealthy);
        }

        [Test]
        public void AtomicSaveSlotStore_CorruptedPrimaryAndBackup_RejectsLoadWithoutMutatingSession()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir);
            Assert.IsTrue(session.Ledger.RecordIncome(AccountType.Cash, 777, TransactionPurpose.Bounty, "keep_me").Ok);
            Assert.IsTrue(session.SaveToSlot(0, "Save A").Ok);
            Assert.IsTrue(session.SaveToSlot(0, "Save B").Ok);

            // Corrupt both primary and backup
            File.WriteAllText(session.SaveStore.GetPrimaryPath(0), "{corrupt_primary", Encoding.UTF8);
            File.WriteAllText(session.SaveStore.GetBackupPath(0), "{corrupt_backup", Encoding.UTF8);

            long cashBefore = session.Ledger.Cash;
            SaveSlotLoadResult res = session.LoadFromSlot(0);
            Assert.AreEqual(SaveLoadStatus.CorruptedNoBackup, res.Status);
            Assert.IsFalse(res.LoadedSuccessfully);
            Assert.IsNull(res.Snapshot);
            Assert.IsFalse(string.IsNullOrEmpty(res.PrimaryError));
            Assert.IsFalse(string.IsNullOrEmpty(res.BackupError));

            // Session in-memory state must remain untouched
            Assert.AreEqual(cashBefore, session.Ledger.Cash);
            Assert.IsFalse(session.GetAuditSummary().SaveHealthOk);
        }

        [Test]
        public void SaveSlotEnvelope_MigratesValidV1SaveToV2_AndRejectsTamperedV1Save()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var store = new AtomicSaveSlotStore(_tempDir);

            // Build a legacy v1 payload: uses "dirtyMoney" instead of "dirty", legacy faction alias "DistrictChamber",
            // and omits v2 fields (label, initialEconomy, wantedCooldownRemaining, contractHistory)
            var v1Payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                {
                    "accounts", new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "cash", 3200L },
                        { "bank", 9800L },
                        { "dirtyMoney", 4500L }
                    }
                },
                {
                    "player", new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "health", 85 },
                        { "armor", 40 },
                        { "wantedLevel", 2 },
                        { "activeWeaponSlot", 0 },
                        { "weapons", new List<object>() }
                    }
                },
                {
                    "vehicles", new List<object>
                    {
                        new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            { "vehicleId", "veh_sedan_01" },
                            { "state", "GarageParked" },
                            { "durability", 100 },
                            { "purchasePrice", 8000L }
                        }
                    }
                },
                {
                    "factions", new List<object>
                    {
                        new Dictionary<string, object>(StringComparer.Ordinal)
                        {
                            { "factionId", "DistrictChamber" },
                            { "reputation", 35 }
                        }
                    }
                }
            };

            string v1Json = SaveSlotEnvelope.CreateLegacyV1Json(4, v1Payload, "2026-01-01T00:00:00.0000000Z");
            File.WriteAllText(store.GetPrimaryPath(4), v1Json, new UTF8Encoding(false));

            SaveSlotLoadResult loadRes = store.LoadSlot(4);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, loadRes.Status);
            Assert.AreEqual(1, loadRes.MigratedFromVersion);
            Assert.AreEqual(SaveSlotEnvelope.CurrentSchemaVersion, loadRes.Envelope.SchemaVersion);
            Assert.AreEqual(3200, loadRes.Snapshot.Accounts.Cash);
            Assert.AreEqual(9800, loadRes.Snapshot.Accounts.Bank);
            Assert.AreEqual(4500, loadRes.Snapshot.Accounts.Dirty);
            Assert.AreEqual(0, loadRes.Snapshot.Accounts.Escrow);
            Assert.AreEqual(1, loadRes.Snapshot.Factions.Count);
            Assert.AreEqual("street_guild", loadRes.Snapshot.Factions[0].FactionId);
            Assert.AreEqual(35, loadRes.Snapshot.Factions[0].Reputation);
            Assert.AreEqual(1, loadRes.Snapshot.Vehicles.Count);
            Assert.AreEqual("veh_sedan_01", loadRes.Snapshot.Vehicles[0].VehicleId);

            // Tampering v1 save must still fail SHA-256 verification
            string tamperedV1 = v1Json.Replace("\"cash\":3200", "\"cash\":99999");
            File.WriteAllText(store.GetPrimaryPath(4), tamperedV1, new UTF8Encoding(false));
            SaveSlotLoadResult badV1 = store.LoadSlot(4);
            Assert.AreEqual(SaveLoadStatus.CorruptedNoBackup, badV1.Status);
            Assert.IsNull(badV1.Snapshot);

            // Session can restore migrated v1 save cleanly
            File.WriteAllText(store.GetPrimaryPath(4), v1Json, new UTF8Encoding(false));
            var session = new GameDomainSession(catalog, store);
            SaveSlotLoadResult sessionLoad = session.LoadFromSlot(4);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, sessionLoad.Status);
            Assert.AreEqual(4500, session.Ledger.Dirty);
            Assert.AreEqual(35, session.Factions.GetReputation("street_guild"));
            Assert.IsTrue(session.Vehicles.IsOwned("veh_sedan_01"));
        }
    }
}
