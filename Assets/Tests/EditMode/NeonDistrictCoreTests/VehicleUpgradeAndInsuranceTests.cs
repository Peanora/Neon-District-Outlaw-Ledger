using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;

namespace NeonDistrict.Core.Tests
{
    [TestFixture]
    public class VehicleUpgradeAndInsuranceTests
    {
        private static ExternalConfigCatalog LoadCatalog()
        {
            string path = Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets", "StreamingAssets", "Config", "game_catalog.json");
            return ExternalConfigCatalog.LoadFromFile(path);
        }

        [Test]
        public void PurchaseUpgrade_AllThreeUpgrades_EnforcesCleanFundsIdempotencyAndNoDuplicates()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(10000, 20000, 50000, 0, catalog, eventLog);
            var registry = new VehicleRegistry(catalog, ledger, eventLog);

            Assert.IsTrue(registry.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "buy_sedan_upg").Ok);

            VehicleUpgradeAndInsuranceState initial = registry.GetUpgradeAndInsuranceState("veh_sedan_01");
            Assert.IsFalse(initial.HasArmorReinforcement);
            Assert.IsFalse(initial.HasNitroExpansion);
            Assert.IsFalse(initial.HasVehicleInsurance);
            Assert.AreEqual(0, initial.ArmorUpgradeLevel);
            Assert.AreEqual(0, initial.NitroUpgradeLevel);
            Assert.AreEqual(0, initial.InsuranceClaimsUsed);
            Assert.AreEqual(0, initial.TotalInsuranceSaved);
            Assert.AreEqual(0.0, initial.BonusNitroCapacity, 0.0001);

            // Dirty money forbidden for both upgrades and insurance
            VehicleOperationResult dirtyArmor = registry.PurchaseUpgrade(
                "veh_sedan_01", VehicleUpgradeType.ArmorReinforcement, AccountType.Dirty, "upg_dirty_armor");
            Assert.IsFalse(dirtyArmor.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyArmor.ErrorCode);

            VehicleOperationResult dirtyIns = registry.PurchaseUpgrade(
                "veh_sedan_01", VehicleUpgradeType.VehicleInsurance, AccountType.Dirty, "upg_dirty_ins");
            Assert.IsFalse(dirtyIns.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyIns.ErrorCode);

            // Escrow forbidden
            VehicleOperationResult escrowUpg = registry.PurchaseUpgrade(
                "veh_sedan_01", VehicleUpgradeType.NitroExpansion, AccountType.Escrow, "upg_escrow");
            Assert.IsFalse(escrowUpg.Ok);
            Assert.AreEqual(LedgerErrors.InvalidAccount, escrowUpg.ErrorCode);

            // Purchase ArmorReinforcement with Bank (cost 3200)
            long bankBefore = ledger.Bank;
            VehicleOperationResult armorRes = registry.PurchaseUpgrade(
                "veh_sedan_01", VehicleUpgradeType.ArmorReinforcement, AccountType.Bank, "upg_armor_1");
            Assert.IsTrue(armorRes.Ok);
            Assert.IsFalse(armorRes.IsIdempotentReplay);
            Assert.AreEqual(3200, armorRes.GrossCost);
            Assert.AreEqual(0, armorRes.InsuranceClaimDiscount);
            Assert.AreEqual(3200, armorRes.NetPaid);
            Assert.AreEqual(bankBefore - 3200, ledger.Bank);
            Assert.IsTrue(armorRes.Vehicle.Upgrades.HasArmorReinforcement);
            Assert.Greater(armorRes.Vehicle.MaxDurability, 100);

            // Idempotent replay with same key
            VehicleOperationResult armorReplay = registry.PurchaseUpgrade(
                "veh_sedan_01", VehicleUpgradeType.ArmorReinforcement, AccountType.Bank, "upg_armor_1");
            Assert.IsTrue(armorReplay.Ok);
            Assert.IsTrue(armorReplay.IsIdempotentReplay);
            Assert.AreEqual(3200, armorReplay.GrossCost);
            Assert.AreEqual(3200, armorReplay.NetPaid);
            Assert.AreEqual(bankBefore - 3200, ledger.Bank);

            // Duplicate purchase with a new key is rejected
            VehicleOperationResult armorDup = registry.PurchaseUpgrade(
                "veh_sedan_01", VehicleUpgradeType.ArmorReinforcement, AccountType.Bank, "upg_armor_2");
            Assert.IsFalse(armorDup.Ok);
            Assert.AreEqual(VehicleErrors.UpgradeAlreadyPurchased, armorDup.ErrorCode);
            Assert.AreEqual(bankBefore - 3200, ledger.Bank);

            // Purchase NitroExpansion with Cash (cost 2600)
            long cashBefore = ledger.Cash;
            VehicleOperationResult nitroRes = registry.PurchaseUpgrade(
                "veh_sedan_01", VehicleUpgradeType.NitroExpansion, AccountType.Cash, "upg_nitro_1");
            Assert.IsTrue(nitroRes.Ok);
            Assert.AreEqual(cashBefore - 2600, ledger.Cash);
            Assert.IsTrue(nitroRes.Vehicle.Upgrades.HasNitroExpansion);
            Assert.Greater(nitroRes.Vehicle.Upgrades.BonusNitroCapacity, 0.0);
            Assert.Greater(nitroRes.Vehicle.NitroCapacity, 50.0);

            // Purchase VehicleInsurance with Bank (cost 2200)
            long bankBeforeIns = ledger.Bank;
            VehicleOperationResult insRes = registry.PurchaseUpgrade(
                "veh_sedan_01", VehicleUpgradeType.VehicleInsurance, AccountType.Bank, "upg_ins_1");
            Assert.IsTrue(insRes.Ok);
            Assert.AreEqual(bankBeforeIns - 2200, ledger.Bank);
            Assert.IsTrue(insRes.Vehicle.Upgrades.HasVehicleInsurance);
            Assert.AreEqual(TransactionPurpose.VehicleInsurancePremium, insRes.LedgerResult.Transaction.Purpose);

            Assert.AreEqual(3, eventLog.GetEventsByType(DomainEventType.VehicleUpgradePurchased).Count);
            Assert.IsTrue(registry.VerifyCompliance());
            Assert.IsTrue(ledger.VerifyConservation().IsValid);
            Assert.AreEqual(0, ledger.VerifyConservation().Discrepancy);
        }

        [Test]
        public void RepairAndRedeem_WithVehicleInsurance_AppliesClaimDiscountRecordsLedgerAndPreservesConservation()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            // Cash = 300 is intentionally less than GrossCost (600) but >= NetPaid (240)
            var ledger = new AccountLedger(300, 15000, 20000, 0, catalog, eventLog);
            var registry = new VehicleRegistry(catalog, ledger, eventLog);

            Assert.IsTrue(registry.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "buy_ins_v1").Ok);
            Assert.IsTrue(registry.PurchaseUpgrade("veh_sedan_01", VehicleUpgradeType.VehicleInsurance, AccountType.Bank, "ins_v1").Ok);

            Assert.IsTrue(registry.DeployToStreet("veh_sedan_01", "Patrol").Ok);
            Assert.IsTrue(registry.ApplyDamage("veh_sedan_01", 100, "Totaled").Ok);
            Assert.AreEqual(VehicleState.DamagedNeedsRepair, registry.GetVehicle("veh_sedan_01").State);

            // Dirty money repair still forbidden and must not mutate ledger or claim count
            VehicleOperationResult dirtyRepair = registry.RepairVehicle("veh_sedan_01", AccountType.Dirty, "rep_dirty_ins");
            Assert.IsFalse(dirtyRepair.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyRepair.ErrorCode);
            Assert.AreEqual(0, registry.GetUpgradeAndInsuranceState("veh_sedan_01").InsuranceClaimsUsed);

            // Insured repair: GrossCost=600, 60% discount => InsuranceClaimDiscount=360, NetPaid=240
            VehicleOperationResult repairRes = registry.RepairVehicle("veh_sedan_01", AccountType.Cash, "rep_ins_1");
            Assert.IsTrue(repairRes.Ok);
            Assert.AreEqual(600, repairRes.GrossCost);
            Assert.AreEqual(360, repairRes.InsuranceClaimDiscount);
            Assert.AreEqual(240, repairRes.NetPaid);
            Assert.AreEqual(repairRes.GrossCost - repairRes.InsuranceClaimDiscount, repairRes.NetPaid);
            Assert.AreEqual(60, ledger.Cash); // 300 - 240
            Assert.AreEqual(1, repairRes.Vehicle.Upgrades.InsuranceClaimsUsed);
            Assert.AreEqual(360, repairRes.Vehicle.Upgrades.TotalInsuranceSaved);

            // Idempotent replay preserves cost breakdown and does not double-claim
            VehicleOperationResult repairReplay = registry.RepairVehicle("veh_sedan_01", AccountType.Cash, "rep_ins_1");
            Assert.IsTrue(repairReplay.Ok);
            Assert.IsTrue(repairReplay.IsIdempotentReplay);
            Assert.AreEqual(600, repairReplay.GrossCost);
            Assert.AreEqual(360, repairReplay.InsuranceClaimDiscount);
            Assert.AreEqual(240, repairReplay.NetPaid);
            Assert.AreEqual(60, ledger.Cash);
            Assert.AreEqual(1, registry.GetUpgradeAndInsuranceState("veh_sedan_01").InsuranceClaimsUsed);

            // Impound and insured redeem: GrossCost=1200, 50% discount => Discount=600, NetPaid=600
            Assert.IsTrue(registry.DeployToStreet("veh_sedan_01", "Street").Ok);
            Assert.IsTrue(registry.ImpoundVehicle("veh_sedan_01", "Roadblock").Ok);

            long bankBeforeRedeem = ledger.Bank;
            VehicleOperationResult redeemRes = registry.RedeemImpoundedVehicle("veh_sedan_01", AccountType.Bank, "redeem_ins_1");
            Assert.IsTrue(redeemRes.Ok);
            Assert.AreEqual(1200, redeemRes.GrossCost);
            Assert.AreEqual(600, redeemRes.InsuranceClaimDiscount);
            Assert.AreEqual(600, redeemRes.NetPaid);
            Assert.AreEqual(bankBeforeRedeem - 600, ledger.Bank);
            Assert.AreEqual(2, redeemRes.Vehicle.Upgrades.InsuranceClaimsUsed);
            Assert.AreEqual(960, redeemRes.Vehicle.Upgrades.TotalInsuranceSaved);

            Assert.AreEqual(2, ledger.Transactions.Count(t => t.Purpose == TransactionPurpose.VehicleInsuranceClaim));
            Assert.AreEqual(2, eventLog.GetEventsByType(DomainEventType.VehicleInsuranceClaimed).Count);

            LedgerConservationReport conservation = ledger.VerifyConservation();
            Assert.IsTrue(conservation.IsValid);
            Assert.AreEqual(0, conservation.Discrepancy);
            Assert.IsTrue(registry.VerifyCompliance());
        }

        [Test]
        public void RepairAndRedeem_WithoutInsurance_ChargesFullCostWithZeroDiscount()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(5000, 15000, 0, 0, catalog, eventLog);
            var registry = new VehicleRegistry(catalog, ledger, eventLog);

            Assert.IsTrue(registry.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "buy_noins").Ok);
            Assert.IsTrue(registry.DeployToStreet("veh_sedan_01").Ok);
            Assert.IsTrue(registry.ApplyDamage("veh_sedan_01", 100).Ok);

            VehicleOperationResult repairRes = registry.RepairVehicle("veh_sedan_01", AccountType.Cash, "rep_noins");
            Assert.IsTrue(repairRes.Ok);
            Assert.AreEqual(600, repairRes.GrossCost);
            Assert.AreEqual(0, repairRes.InsuranceClaimDiscount);
            Assert.AreEqual(600, repairRes.NetPaid);
            Assert.AreEqual(4400, ledger.Cash);

            Assert.IsTrue(registry.DeployToStreet("veh_sedan_01").Ok);
            Assert.IsTrue(registry.ImpoundVehicle("veh_sedan_01").Ok);

            long bankBefore = ledger.Bank;
            VehicleOperationResult redeemRes = registry.RedeemImpoundedVehicle("veh_sedan_01", AccountType.Bank, "redeem_noins");
            Assert.IsTrue(redeemRes.Ok);
            Assert.AreEqual(1200, redeemRes.GrossCost);
            Assert.AreEqual(0, redeemRes.InsuranceClaimDiscount);
            Assert.AreEqual(1200, redeemRes.NetPaid);
            Assert.AreEqual(bankBefore - 1200, ledger.Bank);

            Assert.AreEqual(0, eventLog.GetEventsByType(DomainEventType.VehicleInsuranceClaimed).Count);
            Assert.IsTrue(ledger.VerifyConservation().IsValid);
        }

        [Test]
        public void DeterministicReplayEngine_ReplaysV2Events_AndDetectsUpgradeAlertWeatherDrift()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var initial = new InitialEconomyConfig { Cash = 6000, Bank = 25000, Dirty = 10000, Escrow = 0 };
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(initial, catalog, eventLog);
            var factions = new FactionReputationService(catalog, eventLog);
            var vehicles = new VehicleRegistry(catalog, ledger, eventLog, factions);
            var alertService = new CityAlertService(catalog, eventLog);

            // 1) CityAlertChanged
            alertService.RecordCrimeEvent(2, 3, "crime_v2_1");
            Assert.AreEqual(CityAlertLevel.High, alertService.CurrentLevel);

            // 2) Vehicle purchase + VehicleUpgradePurchased (Armor + Nitro + Insurance)
            Assert.IsTrue(vehicles.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "v2_buy").Ok);
            Assert.IsTrue(vehicles.PurchaseUpgrade("veh_sedan_01", VehicleUpgradeType.ArmorReinforcement, AccountType.Bank, "v2_upg_armor").Ok);
            Assert.IsTrue(vehicles.PurchaseUpgrade("veh_sedan_01", VehicleUpgradeType.NitroExpansion, AccountType.Cash, "v2_upg_nitro").Ok);
            Assert.IsTrue(vehicles.PurchaseUpgrade("veh_sedan_01", VehicleUpgradeType.VehicleInsurance, AccountType.Bank, "v2_upg_ins").Ok);

            // 3) VehicleInsuranceClaimed (repair + impound redeem)
            Assert.IsTrue(vehicles.DeployToStreet("veh_sedan_01").Ok);
            Assert.IsTrue(vehicles.MarkDamaged("veh_sedan_01", "Crash").Ok);
            Assert.IsTrue(vehicles.RepairVehicle("veh_sedan_01", AccountType.Cash, "v2_rep_1").Ok);
            Assert.IsTrue(vehicles.DeployToStreet("veh_sedan_01").Ok);
            Assert.IsTrue(vehicles.ImpoundVehicle("veh_sedan_01", "Police").Ok);
            Assert.IsTrue(vehicles.RedeemImpoundedVehicle("veh_sedan_01", AccountType.Bank, "v2_redeem_1").Ok);

            // 4) WeatherModeChanged
            WeatherMode currentWeather = WeatherMode.NeonRainyNight;
            eventLog.Append(
                DomainEventType.WeatherModeChanged,
                "weather",
                "v2_weather_1",
                null,
                null,
                TransactionPurpose.General,
                0,
                0,
                0,
                string.Empty,
                "Switch to NeonRainyNight",
                new Dictionary<string, string>
                {
                    { "fromMode", WeatherMode.ClearDusk.ToString() },
                    { "toMode", currentWeather.ToString() }
                });

            var engine = new DeterministicReplayEngine();
            ReplayAuditReport report = engine.Verify(
                catalog,
                initial,
                eventLog.Events,
                ledger.GetSnapshot(),
                vehicles.GetAllOwnedVehicles(),
                factions.GetAllStandings(),
                alertService.CurrentLevel,
                currentWeather);

            Assert.IsTrue(report.IsConsistent, string.Join("; ", report.MismatchDetails));
            Assert.IsTrue(report.AccountsMatch);
            Assert.IsTrue(report.VehiclesMatch);
            Assert.IsTrue(report.VehicleUpgradesMatch);
            Assert.IsTrue(report.FactionsMatch);
            Assert.IsTrue(report.CityAlertMatch);
            Assert.IsTrue(report.WeatherMatch);
            Assert.AreEqual(CityAlertLevel.High, report.ReplayedCityAlertLevel);
            Assert.AreEqual(WeatherMode.NeonRainyNight, report.ReplayedWeatherMode);
            Assert.AreEqual(1, report.ReplayedCityAlertEventCount);
            Assert.AreEqual(3, report.ReplayedVehicleUpgradeEventCount);
            Assert.AreEqual(2, report.ReplayedVehicleInsuranceClaimEventCount);
            Assert.AreEqual(1, report.ReplayedWeatherEventCount);
            Assert.IsEmpty(report.MismatchDetails);
            Assert.IsTrue(ledger.VerifyConservation().IsValid);

            // Verify upgrade state drift is detected
            var driftedVehicles = new List<VehicleRecord>(vehicles.GetAllOwnedVehicles());
            driftedVehicles[0].Upgrades.HasVehicleInsurance = false;
            ReplayAuditReport upgradeDrift = engine.Verify(
                catalog,
                initial,
                eventLog.Events,
                ledger.GetSnapshot(),
                driftedVehicles,
                factions.GetAllStandings(),
                alertService.CurrentLevel,
                currentWeather);
            Assert.IsFalse(upgradeDrift.IsConsistent);
            Assert.IsFalse(upgradeDrift.VehicleUpgradesMatch);
            Assert.IsFalse(upgradeDrift.VehiclesMatch);

            // Verify CityAlert drift is detected
            ReplayAuditReport alertDrift = engine.Verify(
                catalog,
                initial,
                eventLog.Events,
                ledger.GetSnapshot(),
                vehicles.GetAllOwnedVehicles(),
                factions.GetAllStandings(),
                CityAlertLevel.Low,
                currentWeather);
            Assert.IsFalse(alertDrift.IsConsistent);
            Assert.IsFalse(alertDrift.CityAlertMatch);

            // Verify Weather drift is detected
            ReplayAuditReport weatherDrift = engine.Verify(
                catalog,
                initial,
                eventLog.Events,
                ledger.GetSnapshot(),
                vehicles.GetAllOwnedVehicles(),
                factions.GetAllStandings(),
                alertService.CurrentLevel,
                WeatherMode.ClearDusk);
            Assert.IsFalse(weatherDrift.IsConsistent);
            Assert.IsFalse(weatherDrift.WeatherMatch);
        }
    }
}
