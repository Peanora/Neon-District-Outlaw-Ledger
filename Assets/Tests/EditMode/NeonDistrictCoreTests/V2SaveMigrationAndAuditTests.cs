using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using NeonDistrict.Core;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Core.Vehicles;

namespace NeonDistrict.Core.Tests
{
    [TestFixture]
    public class V2SaveMigrationAndAuditTests
    {
        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "nd_v2_save_tests_" + Guid.NewGuid().ToString("N"));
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
        public void V1Schema1Save_MigratesLosslesslyToV2_AndRejectsTamperedPayloadWithChineseReason()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var store = new AtomicSaveSlotStore(_tempDir);

            var v1Payload = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                {
                    "accounts", new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "cash", 4100L },
                        { "bank", 11200L },
                        { "dirtyMoney", 6300L }
                    }
                },
                {
                    "player", new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        { "health", 90 },
                        { "armor", 60 },
                        { "wantedLevel", 1 },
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
                            { "durability", 95 },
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
                            { "reputation", 28 }
                        }
                    }
                }
            };

            string v1Json = SaveSlotEnvelope.CreateLegacyV1Json(3, v1Payload, "2026-02-01T08:00:00.0000000Z");
            File.WriteAllText(store.GetPrimaryPath(3), v1Json, new UTF8Encoding(false));

            SaveSlotLoadResult loadRes = store.LoadSlot(3);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, loadRes.Status);
            Assert.AreEqual(1, loadRes.MigratedFromVersion);
            Assert.AreEqual(SaveSlotEnvelope.CurrentSchemaVersion, loadRes.Envelope.SchemaVersion);

            // V1 data preserved 100%
            Assert.AreEqual(4100, loadRes.Snapshot.Accounts.Cash);
            Assert.AreEqual(11200, loadRes.Snapshot.Accounts.Bank);
            Assert.AreEqual(6300, loadRes.Snapshot.Accounts.Dirty);
            Assert.AreEqual(0, loadRes.Snapshot.Accounts.Escrow);
            Assert.AreEqual("street_guild", loadRes.Snapshot.Factions[0].FactionId);
            Assert.AreEqual(28, loadRes.Snapshot.Factions[0].Reputation);
            Assert.AreEqual(1, loadRes.Snapshot.Vehicles.Count);
            Assert.AreEqual("veh_sedan_01", loadRes.Snapshot.Vehicles[0].VehicleId);

            // V2 defaults backfilled
            Assert.IsNotNull(loadRes.Snapshot.CityAlert);
            Assert.AreEqual(CityAlertLevel.Low, loadRes.Snapshot.CityAlert.Level);
            Assert.IsNotNull(loadRes.Snapshot.WeatherState);
            Assert.AreEqual(WeatherMode.ClearDusk, loadRes.Snapshot.WeatherState.Mode);
            Assert.IsNotNull(loadRes.Snapshot.VehicleUpgrades);
            Assert.AreEqual(1, loadRes.Snapshot.VehicleUpgrades.Count);
            Assert.IsFalse(loadRes.Snapshot.VehicleUpgrades[0].HasArmorReinforcement);
            Assert.IsFalse(loadRes.Snapshot.VehicleUpgrades[0].HasNitroExpansion);
            Assert.IsFalse(loadRes.Snapshot.VehicleUpgrades[0].HasVehicleInsurance);

            // Tampered V1 save must be rejected with clear Chinese error reason
            string tamperedJson = v1Json.Replace("\"cash\":4100", "\"cash\":999999");
            Assert.AreNotEqual(v1Json, tamperedJson);
            SaveEnvelopeParseResult tamperedParse = SaveSlotEnvelope.TryParseAndVerify(tamperedJson, 3);
            Assert.IsFalse(tamperedParse.Ok);
            Assert.IsNull(tamperedParse.Snapshot);
            Assert.IsTrue(tamperedParse.ErrorMessage.Contains("SHA-256"), tamperedParse.ErrorMessage);
            Assert.IsTrue(tamperedParse.ErrorMessage.Contains("篡改"), tamperedParse.ErrorMessage);
        }

        [Test]
        public void V1FormatSchema2SaveWithoutV2Fields_MigratesCleanlyPassesFullAudit_AndRejectsTampering()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var v1Session = new GameDomainSession(catalog, _tempDir);

            // Simulate a V1 gameplay session (only V1 operations, no V2 events)
            Assert.IsTrue(v1Session.Vehicles.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "v1_buy_sedan").Ok);
            Assert.IsTrue(v1Session.Contracts.AcceptContract("EncryptedConvoy", AccountType.Cash, "v1_c_acc", "veh_sedan_01").Ok);
            Assert.IsTrue(v1Session.Contracts.BeginExecution("EncryptedConvoy", ContractApproach.Stealth, "Silent").Ok);
            Assert.IsTrue(v1Session.Contracts.AdvanceToEscape("EncryptedConvoy", "Escape").Ok);
            Assert.IsTrue(v1Session.Contracts.AdvanceToSettlement("EncryptedConvoy", "Settle").Ok);
            Assert.IsTrue(v1Session.Contracts.SettleSuccess("EncryptedConvoy", "v1_c_done").Ok);
            Assert.IsTrue(v1Session.Ledger.LaunderDirtyMoney(5000, 0, "safehouse_terminal", "v1_laun_1").Ok);

            // Export snapshot without V2 fields and signed with schemaVersion == 2 (exact V1 save format)
            string legacySchema2Json = SaveSlotEnvelope.CreateLegacyV1Schema2Json(
                5,
                v1Session.CaptureSnapshot(5, "Legacy V1 Format"),
                "2026-02-01T08:30:00.0000000Z");

            File.WriteAllText(v1Session.SaveStore.GetPrimaryPath(5), legacySchema2Json, new UTF8Encoding(false));

            // Load into a brand-new V2 session
            var v2Session = new GameDomainSession(catalog, _tempDir);
            SaveSlotLoadResult loadRes = v2Session.LoadFromSlot(5);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, loadRes.Status);
            Assert.IsTrue(loadRes.LoadedSuccessfully);
            Assert.AreEqual(1, loadRes.MigratedFromVersion);

            // Balances, vehicles, factions, and event log preserved 100%
            Assert.AreEqual(v1Session.Ledger.Cash, v2Session.Ledger.Cash);
            Assert.AreEqual(v1Session.Ledger.Bank, v2Session.Ledger.Bank);
            Assert.AreEqual(v1Session.Ledger.Dirty, v2Session.Ledger.Dirty);
            Assert.AreEqual(v1Session.Ledger.Escrow, v2Session.Ledger.Escrow);
            Assert.AreEqual(v1Session.EventLog.Count, v2Session.EventLog.Count);
            Assert.IsTrue(v2Session.Vehicles.IsOwned("veh_sedan_01"));
            Assert.AreEqual(v1Session.Factions.GetReputation("underground_crew"), v2Session.Factions.GetReputation("underground_crew"));

            // V2 defaults applied
            Assert.AreEqual(CityAlertLevel.Low, v2Session.GetCityAlertState().Level);
            Assert.AreEqual(WeatherMode.ClearDusk, v2Session.GetWeatherLightingState().Mode);
            VehicleUpgradeAndInsuranceState up = v2Session.Vehicles.GetUpgradeAndInsuranceState("veh_sedan_01");
            Assert.IsFalse(up.HasArmorReinforcement);
            Assert.IsFalse(up.HasNitroExpansion);
            Assert.IsFalse(up.HasVehicleInsurance);

            // Full audit passes on migrated V1 save
            DomainAuditSummary audit = v2Session.GetAuditSummary();
            Assert.IsTrue(audit.AllChecksPassed, string.Join("; ", audit.ReplayReport.MismatchDetails));
            Assert.IsTrue(audit.LedgerReport.IsValid);
            Assert.AreEqual(0, audit.LedgerReport.Discrepancy);
            Assert.IsTrue(audit.ReplayReport.IsConsistent);

            // Tampering with V1-format schemaVersion==2 save must be rejected with Chinese message
            string tamperedLegacy = legacySchema2Json.Replace(
                "\"cash\":" + v1Session.Ledger.Cash,
                "\"cash\":" + (v1Session.Ledger.Cash + 50000));
            File.WriteAllText(v2Session.SaveStore.GetPrimaryPath(5), tamperedLegacy, new UTF8Encoding(false));

            long cashBeforeRejectedLoad = v2Session.Ledger.Cash;
            SaveSlotLoadResult badRes = v2Session.LoadFromSlot(5);
            Assert.AreEqual(SaveLoadStatus.CorruptedNoBackup, badRes.Status);
            Assert.IsFalse(badRes.LoadedSuccessfully);
            Assert.IsTrue(badRes.PrimaryError.Contains("篡改"), badRes.PrimaryError);
            Assert.AreEqual(cashBeforeRejectedLoad, v2Session.Ledger.Cash);
        }

        [Test]
        public void GameDomainSession_HighAlertRestrictsStoreEquipment_AndAppliesDynamicBlackMarketFee()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir, equipDefaultWeapons: false);
            Assert.IsTrue(session.Ledger.RecordIncome(AccountType.Cash, 20000, TransactionPurpose.Bounty, "seed_cash").Ok);
            Assert.IsTrue(session.Ledger.RecordIncome(AccountType.Dirty, 30000, TransactionPurpose.ContractReward, "seed_dirty").Ok);

            // Low alert baseline
            Assert.AreEqual(CityAlertLevel.Low, session.GetCityAlertState().Level);
            Assert.IsFalse(session.IsStoreEquipmentRestricted("wpn_ak47"));
            Assert.IsFalse(session.IsStoreEquipmentRestricted("armor_heavy"));
            double lowRate = session.GetEffectiveBlackMarketFeeRate("blackmarket_broker");

            // Launder 10000 at Low alert
            LedgerResult lowLaunder = session.LaunderDirtyMoney(10000, "blackmarket_broker", "laun_low");
            Assert.IsTrue(lowLaunder.Ok);
            long lowFee = lowLaunder.Transaction.FeeAmount;

            // Escalate to High alert
            CityAlertState highState = session.RecordCrimeEvent(3, 3, "crime_to_high");
            Assert.AreEqual(CityAlertLevel.High, highState.Level);
            Assert.IsTrue(session.IsStoreEquipmentRestricted("wpn_ak47"));
            Assert.IsTrue(session.IsStoreEquipmentRestricted("armor_heavy"));
            Assert.IsFalse(session.IsStoreEquipmentRestricted("wpn_m9a1"));
            Assert.IsFalse(session.IsStoreEquipmentRestricted("armor_light"));

            double highRate = session.GetEffectiveBlackMarketFeeRate("blackmarket_broker");
            Assert.Greater(highRate, lowRate);

            // Restricted weapon & heavy armor purchases are blocked without deducting funds
            long cashBeforeBlocked = session.Ledger.Cash;
            LedgerResult blockedWeapon = session.PurchaseWeapon("wpn_ak47", AccountType.Cash, "buy_ak_blocked");
            Assert.IsFalse(blockedWeapon.Ok);
            Assert.AreEqual(GameDomainSession.StoreEquipmentRestrictedError, blockedWeapon.ErrorCode);
            Assert.AreEqual(cashBeforeBlocked, session.Ledger.Cash);

            LedgerResult blockedArmor = session.PurchaseArmor("armor_heavy", AccountType.Cash, "buy_heavy_blocked");
            Assert.IsFalse(blockedArmor.Ok);
            Assert.AreEqual(GameDomainSession.StoreEquipmentRestrictedError, blockedArmor.ErrorCode);
            Assert.AreEqual(cashBeforeBlocked, session.Ledger.Cash);

            // Non-restricted pistol & light armor remain purchasable
            LedgerResult okPistol = session.PurchaseWeapon("wpn_m9a1", AccountType.Cash, "buy_m9_ok");
            Assert.IsTrue(okPistol.Ok);
            LedgerResult okLightArmor = session.PurchaseArmor("armor_light", AccountType.Cash, "buy_light_ok");
            Assert.IsTrue(okLightArmor.Ok);

            // Launder 10000 at High alert automatically applies dynamic surcharge
            LedgerResult highLaunder = session.LaunderDirtyMoney(10000, "blackmarket_broker", "laun_high");
            Assert.IsTrue(highLaunder.Ok);
            Assert.Greater(highLaunder.Transaction.FeeAmount, lowFee);

            DomainAuditSummary summary = session.GetAuditSummary();
            Assert.IsTrue(summary.AllChecksPassed, string.Join("; ", summary.ReplayReport.MismatchDetails));
            Assert.IsTrue(summary.LedgerReport.IsValid);
        }

        [Test]
        public void GameDomainSession_V2FullFlowSaveReloadAndContinue_PassesAllAudits()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir);

            // Seed clean bank funds for upgrades & contracts
            Assert.IsTrue(session.Ledger.RecordIncome(AccountType.Bank, 25000, TransactionPurpose.Bounty, "v2_seed_bank").Ok);

            // 1) Purchase vehicle and all 3 V2 upgrades/insurance
            Assert.IsTrue(session.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "v2_buy_veh").Ok);
            Assert.IsTrue(session.PurchaseVehicleUpgrade("veh_sedan_01", VehicleUpgradeType.ArmorReinforcement, AccountType.Bank, "v2_up_armor").Ok);
            Assert.IsTrue(session.PurchaseVehicleUpgrade("veh_sedan_01", VehicleUpgradeType.NitroExpansion, AccountType.Bank, "v2_up_nitro").Ok);
            Assert.IsTrue(session.PurchaseVehicleUpgrade("veh_sedan_01", VehicleUpgradeType.VehicleInsurance, AccountType.Bank, "v2_up_ins").Ok);

            // 2) Run 4-stage Garage Heist to completion
            Assert.IsTrue(session.Contracts.AcceptContract("contract_garage_heist", AccountType.Bank, "v2_gh_acc", "veh_sedan_01").Ok);
            Assert.IsTrue(session.AdvanceGarageHeistStage(GarageHeistStage.BreachRollerDoor, "v2_gh_s2").Ok);
            Assert.IsTrue(session.AdvanceGarageHeistStage(GarageHeistStage.BreakoutRoadblock, "v2_gh_s3").Ok);
            Assert.IsTrue(session.AdvanceGarageHeistStage(GarageHeistStage.SafehouseDelivery, "v2_gh_s4").Ok);
            Assert.IsTrue(session.AdvanceGarageHeistStage(GarageHeistStage.Completed, "v2_gh_done").Ok);

            // 3) Run second Garage Heist and trigger target vehicle destroyed failure branch + insured repair
            Assert.IsTrue(session.Contracts.AcceptContract("contract_garage_heist", AccountType.Bank, "v2_gh2_acc", "veh_sedan_01").Ok);
            Assert.IsTrue(session.AdvanceGarageHeistStage(GarageHeistStage.BreachRollerDoor, "v2_gh2_s2").Ok);
            ContractOperationResult failRes = session.FailGarageHeistVehicleDestroyed("veh_sedan_01", "v2_gh2_fail");
            Assert.IsTrue(failRes.Ok);
            Assert.AreEqual(ContractStage.Failed, failRes.Contract.Stage);
            Assert.AreEqual(VehicleState.DamagedNeedsRepair, session.Vehicles.GetVehicle("veh_sedan_01").State);

            VehicleOperationResult insuredRepair = session.Vehicles.RepairVehicle("veh_sedan_01", AccountType.Cash, "v2_ins_rep");
            Assert.IsTrue(insuredRepair.Ok);
            Assert.Greater(insuredRepair.InsuranceClaimDiscount, 0);

            // 4) Raise City Alert, launder with dynamic surcharge, switch weather to NeonRainyNight
            session.RecordCrimeEvent(3, 3, "v2_crime_high");
            Assert.AreEqual(CityAlertLevel.High, session.GetCityAlertState().Level);
            Assert.IsTrue(session.LaunderDirtyMoney(8000, "blackmarket_broker", "v2_laun_high").Ok);

            WeatherLightingState rainState = session.SetWeatherLightingState(WeatherMode.NeonRainyNight, "v2_weather_rain", "Enter rainy night");
            Assert.AreEqual(WeatherMode.NeonRainyNight, rainState.Mode);

            // 5) Save to slot 2 and verify pre-save audit
            SaveSlotWriteResult writeRes = session.SaveToSlot(2, "V2 Full State");
            Assert.IsTrue(writeRes.Ok);
            DomainAuditSummary preAudit = session.GetAuditSummary();
            Assert.IsTrue(preAudit.AllChecksPassed, string.Join("; ", preAudit.ReplayReport.MismatchDetails));

            // 6) Reload into a brand-new session and verify exact V2 state + audit pass
            var reloaded = new GameDomainSession(catalog, _tempDir);
            SaveSlotLoadResult loadRes = reloaded.LoadFromSlot(2);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, loadRes.Status);
            Assert.AreEqual(0, loadRes.MigratedFromVersion);

            Assert.AreEqual(session.Ledger.Cash, reloaded.Ledger.Cash);
            Assert.AreEqual(session.Ledger.Bank, reloaded.Ledger.Bank);
            Assert.AreEqual(session.Ledger.Dirty, reloaded.Ledger.Dirty);
            Assert.AreEqual(session.Ledger.Escrow, reloaded.Ledger.Escrow);
            Assert.AreEqual(CityAlertLevel.High, reloaded.GetCityAlertState().Level);
            Assert.AreEqual(WeatherMode.NeonRainyNight, reloaded.GetWeatherLightingState().Mode);
            Assert.IsTrue(reloaded.IsStoreEquipmentRestricted("wpn_ak47"));

            VehicleRecord reloadedVeh = reloaded.Vehicles.GetVehicle("veh_sedan_01");
            Assert.IsTrue(reloadedVeh.Upgrades.HasArmorReinforcement);
            Assert.IsTrue(reloadedVeh.Upgrades.HasNitroExpansion);
            Assert.IsTrue(reloadedVeh.Upgrades.HasVehicleInsurance);
            Assert.AreEqual(1, reloadedVeh.Upgrades.InsuranceClaimsUsed);
            Assert.AreEqual(insuredRepair.InsuranceClaimDiscount, reloadedVeh.Upgrades.TotalInsuranceSaved);
            Assert.AreEqual(session.Vehicles.GetVehicle("veh_sedan_01").MaxDurability, reloadedVeh.MaxDurability);
            Assert.AreEqual(session.Vehicles.GetVehicle("veh_sedan_01").NitroCapacity, reloadedVeh.NitroCapacity, 0.001);

            DomainAuditSummary reloadedAudit = reloaded.GetAuditSummary();
            Assert.IsTrue(reloadedAudit.AllChecksPassed, string.Join("; ", reloadedAudit.ReplayReport.MismatchDetails));
            Assert.IsTrue(reloadedAudit.ReplayReport.CityAlertMatch);
            Assert.IsTrue(reloadedAudit.ReplayReport.WeatherMatch);
            Assert.IsTrue(reloadedAudit.ReplayReport.VehicleUpgradesMatch);
            Assert.AreEqual(CityAlertLevel.High, reloadedAudit.CurrentCityAlert);
            Assert.AreEqual(WeatherMode.NeonRainyNight, reloadedAudit.CurrentWeatherMode);

            // 7) Continue V2 operations after reload (decay alert + switch weather + launder) -> audit remains valid
            reloaded.DecayCityAlert(90 * 6);
            Assert.AreEqual(CityAlertLevel.Low, reloaded.GetCityAlertState().Level);
            reloaded.SetWeatherLightingState(WeatherMode.ClearDusk, "v2_weather_dusk", "Morning clear");
            Assert.IsTrue(reloaded.LaunderDirtyMoney(4000, "safehouse_terminal", "v2_laun_after_load").Ok);

            DomainAuditSummary postContinueAudit = reloaded.GetAuditSummary();
            Assert.IsTrue(postContinueAudit.AllChecksPassed, string.Join("; ", postContinueAudit.ReplayReport.MismatchDetails));
            Assert.IsTrue(postContinueAudit.LedgerReport.IsValid);
            Assert.AreEqual(0, postContinueAudit.LedgerReport.Discrepancy);
        }
    }
}
