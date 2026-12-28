using System;
using System.IO;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NUnit.Framework;

namespace NeonDistrict.Core.Tests
{
    public class V22SaveContinuityEditModeTests
    {
        // Fixed schema-2 fixture and digest, independent of the current writer.
        private const string Slot = @"{""schemaVersion"":2,""slotIndex"":2,""savedAtUtc"":""2026-01-01T00:00:00.0000000Z"",
            ""sha256"":""4b58520bf8c65e0a4dcf3b3d72ae2fefbb9ed5c32c288166a7568f1302eead88"",
            ""payload"":{""slotIndex"":2,""label"":""V2.1"",""savedAtUtc"":""2026-01-01T00:00:00.0000000Z"",
            ""initialEconomy"":{""cash"":2947,""bank"":13500,""dirty"":340,""escrow"":0},
            ""accounts"":{""cash"":2947,""bank"":13500,""dirty"":340,""escrow"":0},
            ""player"":{""health"":78,""armor"":34,""wantedLevel"":2,""wantedCooldownRemaining"":8.5,""activeWeaponSlot"":1,
            ""weapons"":[{""slotIndex"":0,""weaponId"":""wpn_ak47"",""magazineAmmo"":23,""reserveAmmo"":40},{""slotIndex"":1,""weaponId"":""wpn_m9a1"",""magazineAmmo"":9,""reserveAmmo"":25}]},
            ""vehicles"":[{""vehicleId"":""veh_sedan_01"",""state"":""GarageParked"",""durability"":89,""maxDurability"":100,""nitroCapacity"":50,""purchasePrice"":8000,""isSpawnedInScene"":false}],
            ""factions"":[{""factionId"":""street_guild"",""reputation"":18}],
            ""activeContract"":null,""contractHistory"":[],""events"":[],
            ""cityAlert"":{""level"":""Medium"",""recentCrimeScore"":2,""peakWantedLevel"":2},
            ""vehicleUpgrades"":[{""vehicleId"":""veh_sedan_01"",""hasVehicleInsurance"":true}],
            ""weatherState"":{""mode"":""NeonRainyNight"",""targetMode"":""NeonRainyNight"",""rainNightBlend"":1,""transitionProgress"":1}}}";
        private string _directory;
        private string Primary => Path.Combine(_directory, "slot_02.save.json");
        private GameDomainSession Open() => new GameDomainSession(
            ExternalConfigCatalog.LoadFromFile("Assets/StreamingAssets/Config/game_catalog.json"), _directory);

        [SetUp]
        public void SeedSlot()
        {
            _directory = Path.Combine(Path.GetTempPath(), "nd_continuity_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Primary, Slot);
        }

        [TearDown]
        public void CleanUp() => Directory.Delete(_directory, true);

        private GameDomainSession OpenWithContract()
        {
            var game = Open();
            Assert.IsTrue(game.Contracts.AcceptContract("EncryptedConvoy", AccountType.Cash, "accept").Ok);
            return game;
        }

        [Test]
        public void SameRunRestoresEachSlotInBothOrdersAndAfterRestart()
        {
            var game = OpenWithContract();
            string run = game.Contracts.ActiveContract.RunId;
            Assert.IsTrue(game.SaveToSlot(1, "早期", 90.25f).Ok);
            Assert.IsTrue(game.SaveToSlot(2, "后期", 30f).Ok);

            foreach (var session in new[] { game, Open() })
            {
                foreach (int slot in new[] { 1, 2, 2, 1 })
                {
                    var load = session.LoadFromSlot(slot);
                    Assert.AreEqual(SaveLoadStatus.LoadedPrimary, load.Status, load.PrimaryError);
                    Assert.AreEqual(run, session.Contracts.ActiveContract.RunId);
                    float expected = slot == 1 ? 90.25f : 30f;
                    Assert.AreEqual(expected, load.Snapshot.ActiveContract.RemainingTimeSeconds);
                    Assert.AreEqual(expected, session.CaptureSnapshot(slot).ActiveContract.RemainingTimeSeconds);
                }
            }
        }

        [Test]
        public void OverwriteAndTimerTamperingRestoreTheSelectedGeneration()
        {
            var game = OpenWithContract();
            Assert.IsTrue(game.SaveToSlot(2, "备份", 30f).Ok);
            Assert.IsTrue(game.LoadFromSlot(2).LoadedSuccessfully);
            var overwrite = game.SaveToSlot(2, "最新", 12.5f);
            Assert.IsTrue(overwrite.Ok && overwrite.RotatedBackup, overwrite.ErrorMessage);
            Assert.IsTrue(game.SaveToSlot(1).Ok);
            var next = Open();
            Assert.AreEqual(12.5f, next.LoadFromSlot(1).Snapshot.ActiveContract.RemainingTimeSeconds);
            var latest = next.LoadFromSlot(2);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, latest.Status, latest.PrimaryError);
            Assert.AreEqual(12.5f, latest.Snapshot.ActiveContract.RemainingTimeSeconds);

            string json = File.ReadAllText(Primary);
            File.WriteAllText(Primary, json.Replace("\"remainingTimeSeconds\":12.5", "\"remainingTimeSeconds\":99"));
            var backup = next.LoadFromSlot(2);
            Assert.AreEqual(SaveLoadStatus.RolledBackToBackup, backup.Status);
            Assert.AreEqual("备份", backup.Snapshot.Label);
            Assert.AreEqual(30f, backup.Snapshot.ActiveContract.RemainingTimeSeconds);
            Assert.IsTrue(next.SaveToSlot(1).Ok);
            Assert.AreEqual(30f, Open().LoadFromSlot(1).Snapshot.ActiveContract.RemainingTimeSeconds);
        }

        [Test]
        public void MissingTimerKeepsLegacyContractActiveButZeroSettlesFailureOnce()
        {
            var game = OpenWithContract();
            long deposit = game.Ledger.Escrow;
            Assert.Greater(deposit, 0);
            Assert.IsTrue(game.SaveToSlot(1, "无计时字段").Ok);
            StringAssert.DoesNotContain("remainingTimeSeconds", File.ReadAllText(game.SaveStore.GetPrimaryPath(1)));
            Assert.IsTrue(game.SaveToSlot(2, "到期", 0f).Ok);

            var next = Open();
            Assert.IsTrue(next.LoadFromSlot(2).LoadedSuccessfully);
            Assert.IsFalse(next.Contracts.HasActiveContract);
            Assert.Zero(next.Ledger.Escrow);
            Assert.AreEqual(ContractStage.Failed, next.Contracts.History[0].Stage);
            Assert.AreEqual(deposit, next.Contracts.History[0].DepositForfeited);
            Assert.IsTrue(next.SaveToSlot(2).Ok);
            Assert.IsTrue(next.LoadFromSlot(2).LoadedSuccessfully);
            Assert.AreEqual(1, next.Contracts.History.Count);
            Assert.IsNull(next.CaptureSnapshot(2).ActiveContract);

            var legacy = next.LoadFromSlot(1);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, legacy.Status, legacy.PrimaryError);
            Assert.Zero(legacy.MigratedFromVersion);
            Assert.IsTrue(next.Contracts.HasActiveContract);
            Assert.IsNull(next.CaptureSnapshot(1).ActiveContract.RemainingTimeSeconds);
            Assert.AreEqual(deposit, next.Ledger.Escrow);
        }

        [Test]
        public void SchemaTwoProgressSurvivesPlaySaveAndFreshSession()
        {
            var game = Open();
            var load = game.LoadFromSlot(2);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, load.Status, load.PrimaryError);
            Assert.Zero(load.MigratedFromVersion);
            Assert.AreEqual("V2.1", load.Snapshot.Label);
            Assert.AreEqual(2, game.ActiveSaveSlot);
            Assert.AreEqual(2947, game.Ledger.Cash);
            Assert.AreEqual(13500, game.Ledger.Bank);
            Assert.AreEqual(340, game.Ledger.Dirty);
            Assert.AreEqual(78, game.Combat.Health);
            Assert.AreEqual(34, game.Combat.Armor);
            Assert.AreEqual(2, game.Combat.WantedLevel);
            Assert.AreEqual(8.5, game.Combat.WantedCooldownRemaining);
            Assert.AreEqual(1, game.Combat.ActiveSlot);
            Assert.AreEqual("wpn_m9a1", game.Combat.ActiveWeapon.WeaponId);
            Assert.AreEqual(9, game.Combat.ActiveWeapon.MagazineAmmo);
            Assert.AreEqual(25, game.Combat.ActiveWeapon.ReserveAmmo);
            Assert.AreEqual(WeatherMode.NeonRainyNight, game.GetWeatherLightingState().Mode);
            Assert.AreEqual(CityAlertLevel.Medium, game.GetCityAlertState().Level);
            Assert.IsTrue(game.Factions.TryGetStanding("street_guild", out var standing));
            Assert.AreEqual(18, standing.Reputation);
            var car = game.Vehicles.GetVehicle("veh_sedan_01");
            Assert.AreEqual(89, car.Durability);
            Assert.IsTrue(car.Upgrades.HasVehicleInsurance);

            Assert.IsTrue(game.Combat.FireActiveWeapon().Fired);
            game.Combat.TickWantedCooldown(2);
            Assert.IsTrue(game.Ledger.RecordIncome(AccountType.Bank, 250, TransactionPurpose.Bounty, "reward").Ok);
            Assert.AreEqual(Slot, File.ReadAllText(Primary));
            Assert.IsFalse(File.Exists(Primary + ".bak"));
            var write = game.SaveToSlot(2, "续玩");
            Assert.IsTrue(write.Ok && write.RotatedBackup, write.ErrorMessage);
            Assert.AreEqual(Slot, File.ReadAllText(Primary + ".bak"));
            Assert.IsFalse(File.Exists(Primary + ".tmp"));

            var next = Open();
            var resumed = next.LoadFromSlot(2);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, resumed.Status, resumed.PrimaryError);
            Assert.AreEqual(2, resumed.Envelope.SchemaVersion);
            Assert.AreEqual("续玩", resumed.Snapshot.Label);
            Assert.AreEqual(8, next.Combat.ActiveWeapon.MagazineAmmo);
            Assert.AreEqual(6.5, next.Combat.WantedCooldownRemaining);
            Assert.AreEqual(1, next.Combat.TickWantedCooldown(6.5));
            Assert.AreEqual(13750, next.Ledger.Bank);
            next.Ledger.RecordIncome(AccountType.Bank, 250, TransactionPurpose.Bounty, "reward");
            Assert.AreEqual(13750, next.Ledger.Bank, "重复事件不得再次结算");
        }

        [Test]
        public void FailedLoadLeavesSessionIntactAndRepairKeepsHealthyBackup()
        {
            var game = Open();
            Assert.IsTrue(game.LoadFromSlot(2).LoadedSuccessfully);
            Assert.IsTrue(game.SaveToSlot(2).Ok);
            File.WriteAllText(Primary, Slot.Replace("13500", "19500"));
            var next = Open();
            var rollback = next.LoadFromSlot(2);
            Assert.AreEqual(SaveLoadStatus.RolledBackToBackup, rollback.Status);
            Assert.AreEqual(Primary + ".bak", rollback.SourcePath);
            Assert.AreEqual(13500, next.Ledger.Bank);
            var repaired = next.SaveToSlot(2);
            Assert.IsTrue(repaired.Ok && !repaired.RotatedBackup, repaired.ErrorMessage);
            Assert.AreEqual(Slot, File.ReadAllText(Primary + ".bak"));
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, Open().LoadFromSlot(2).Status);

            // Valid bytes copied to the wrong slot must not replace live progress.
            File.WriteAllText(next.SaveStore.GetPrimaryPath(1), Slot);
            var combat = next.Combat;
            Assert.AreEqual(SaveLoadStatus.CorruptedNoBackup, next.LoadFromSlot(1).Status);
            Assert.AreSame(combat, next.Combat);
            Assert.AreEqual(2, next.ActiveSaveSlot);
        }
    }
}
