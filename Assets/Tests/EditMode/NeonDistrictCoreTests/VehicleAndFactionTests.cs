using System;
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
    public class VehicleAndFactionTests
    {
        private static ExternalConfigCatalog LoadCatalog()
        {
            string path = Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets", "StreamingAssets", "Config", "game_catalog.json");
            return ExternalConfigCatalog.LoadFromFile(path);
        }

        [Test]
        public void VehicleRegistry_PurchaseAndSell_EnforcesUniquenessIdempotencyAndCleanFunds()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(5000, 20000, 50000, 0, catalog, eventLog);
            var registry = new VehicleRegistry(catalog, ledger, eventLog);

            VehicleOperationResult dirtyBuy = registry.PurchaseVehicle("veh_sedan_01", AccountType.Dirty, "buy_dirty_1");
            Assert.IsFalse(dirtyBuy.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyBuy.ErrorCode);
            Assert.IsFalse(registry.IsOwned("veh_sedan_01"));

            VehicleOperationResult buy1 = registry.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "buy_sedan_1");
            Assert.IsTrue(buy1.Ok);
            Assert.IsFalse(buy1.IsIdempotentReplay);
            Assert.AreEqual(VehicleState.GarageParked, buy1.Vehicle.State);
            Assert.AreEqual(12000, ledger.Bank);

            VehicleOperationResult replayBuy = registry.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "buy_sedan_1");
            Assert.IsTrue(replayBuy.Ok);
            Assert.IsTrue(replayBuy.IsIdempotentReplay);
            Assert.AreEqual(12000, ledger.Bank);

            VehicleOperationResult dupBuy = registry.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "buy_sedan_2");
            Assert.IsFalse(dupBuy.Ok);
            Assert.AreEqual(VehicleErrors.AlreadyOwned, dupBuy.ErrorCode);

            VehicleOperationResult sell1 = registry.SellVehicle("veh_sedan_01", AccountType.Bank, "sell_sedan_1");
            Assert.IsTrue(sell1.Ok);
            Assert.IsFalse(registry.IsOwned("veh_sedan_01"));
            Assert.AreEqual(16000, ledger.Bank);

            VehicleOperationResult sellDup = registry.SellVehicle("veh_sedan_01", AccountType.Bank, "sell_sedan_2");
            Assert.IsFalse(sellDup.Ok);
            Assert.AreEqual(VehicleErrors.AlreadySold, sellDup.ErrorCode);

            Assert.IsTrue(registry.VerifyCompliance());
            Assert.IsTrue(ledger.VerifyConservation().IsValid);
        }

        [Test]
        public void VehicleRegistry_FourStateLifecycle_BlocksDrivingUntilRepairedOrRedeemed()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(5000, 30000, 20000, 0, catalog, eventLog);
            var registry = new VehicleRegistry(catalog, ledger, eventLog);

            Assert.IsTrue(registry.PurchaseVehicle("veh_sedan_01", AccountType.Bank, "veh_buy_01").Ok);
            Assert.IsTrue(registry.CanDrive("veh_sedan_01"));

            VehicleOperationResult deploy = registry.DeployToStreet("veh_sedan_01", "Leave garage");
            Assert.IsTrue(deploy.Ok);
            Assert.AreEqual(VehicleState.StreetInUse, deploy.Vehicle.State);
            Assert.IsTrue(deploy.Vehicle.IsSpawnedInScene);

            VehicleOperationResult dupSpawn = registry.DeployToStreet("veh_sedan_01", "Duplicate spawn");
            Assert.IsFalse(dupSpawn.Ok);
            Assert.AreEqual(VehicleErrors.DuplicateSpawnBlocked, dupSpawn.ErrorCode);

            VehicleOperationResult damage = registry.ApplyDamage("veh_sedan_01", 100, "Heavy crash");
            Assert.IsTrue(damage.Ok);
            Assert.AreEqual(VehicleState.DamagedNeedsRepair, damage.Vehicle.State);
            Assert.IsFalse(registry.CanDrive("veh_sedan_01"));
            Assert.IsFalse(registry.DeployToStreet("veh_sedan_01").Ok);

            VehicleOperationResult dirtyRepair = registry.RepairVehicle("veh_sedan_01", AccountType.Dirty, "rep_dirty");
            Assert.IsFalse(dirtyRepair.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyRepair.ErrorCode);

            VehicleOperationResult cleanRepair = registry.RepairVehicle("veh_sedan_01", AccountType.Cash, "rep_clean_1");
            Assert.IsTrue(cleanRepair.Ok);
            Assert.AreEqual(VehicleState.GarageParked, cleanRepair.Vehicle.State);
            Assert.AreEqual(100, cleanRepair.Vehicle.Durability);
            Assert.IsTrue(registry.CanDrive("veh_sedan_01"));

            Assert.IsTrue(registry.DeployToStreet("veh_sedan_01", "Street patrol").Ok);
            Assert.IsTrue(registry.ImpoundVehicle("veh_sedan_01", "Arrested").Ok);
            Assert.AreEqual(VehicleState.PoliceImpounded, registry.GetVehicle("veh_sedan_01").State);
            Assert.IsFalse(registry.CanDrive("veh_sedan_01"));
            Assert.IsFalse(registry.DeployToStreet("veh_sedan_01").Ok);
            Assert.IsFalse(registry.SellVehicle("veh_sedan_01", AccountType.Bank, "sell_impounded").Ok);

            VehicleOperationResult dirtyRedeem = registry.RedeemImpoundedVehicle("veh_sedan_01", AccountType.Dirty, "redeem_dirty");
            Assert.IsFalse(dirtyRedeem.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyRedeem.ErrorCode);

            VehicleOperationResult cleanRedeem = registry.RedeemImpoundedVehicle("veh_sedan_01", AccountType.Bank, "redeem_clean_1");
            Assert.IsTrue(cleanRedeem.Ok);
            Assert.AreEqual(VehicleState.GarageParked, cleanRedeem.Vehicle.State);
            Assert.IsTrue(registry.CanDrive("veh_sedan_01"));

            Assert.IsTrue(registry.VerifyCompliance());
            Assert.IsTrue(ledger.VerifyConservation().IsValid);

            AccountLedger replayedLedger = AccountLedger.ReplayFromEvents(
                new InitialEconomyConfig { Cash = 5000, Bank = 30000, Dirty = 20000, Escrow = 0 },
                eventLog.Events,
                catalog);
            VehicleRegistry replayedRegistry = VehicleRegistry.ReplayFromEvents(catalog, replayedLedger, eventLog.Events);
            Assert.IsTrue(replayedRegistry.IsOwned("veh_sedan_01"));
            Assert.AreEqual(registry.GetVehicle("veh_sedan_01").State, replayedRegistry.GetVehicle("veh_sedan_01").State);
            Assert.AreEqual(registry.GetVehicle("veh_sedan_01").Durability, replayedRegistry.GetVehicle("veh_sedan_01").Durability);
        }

        [Test]
        public void FactionReputationService_ClampsBoundsRecalculatesPricingHostilityUnlocksAndReplays()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var service = new FactionReputationService(catalog, eventLog);

            Assert.AreEqual(3, service.GetAllStandings().Count);
            Assert.AreEqual(10, service.GetReputation("DistrictChamber"));
            Assert.AreEqual(5, service.GetReputation("UndergroundCrew"));
            Assert.AreEqual(0, service.GetReputation("IndustrialSyndicate"));

            ReputationChangeResult boost = service.ApplyReputationDelta("DistrictChamber", 200, "Major contract");
            Assert.IsTrue(boost.Ok);
            Assert.AreEqual("street_guild", boost.FactionId);
            Assert.AreEqual(100, boost.NewReputation);
            Assert.AreEqual(0.20, boost.Standing.DiscountRate, 0.0001);
            Assert.AreEqual(0.80, boost.Standing.BlackMarketPriceMultiplier, 0.0001);
            Assert.AreEqual(FactionHostilityLevel.Allied, boost.Standing.HostilityLevel);
            Assert.IsTrue(boost.Standing.UnlockedContractIds.Contains("contract_dock_infiltration"));
            Assert.AreEqual(8000, service.CalculateAdjustedPrice("street_guild", 10000));

            ReputationChangeResult tank = service.ApplyReputationDelta("street_guild", -250, "Betrayed chamber");
            Assert.IsTrue(tank.Ok);
            Assert.AreEqual(-100, tank.NewReputation);
            Assert.AreEqual(0.0, tank.Standing.DiscountRate, 0.0001);
            Assert.AreEqual(1.35, tank.Standing.BlackMarketPriceMultiplier, 0.0001);
            Assert.AreEqual(FactionHostilityLevel.Hostile, tank.Standing.HostilityLevel);
            Assert.IsFalse(tank.Standing.UnlockedContractIds.Contains("contract_dock_infiltration"));
            Assert.AreEqual(13500, service.CalculateAdjustedPrice("DistrictChamber", 10000));

            Assert.IsTrue(service.VerifyBounds());
            Assert.AreEqual(2, eventLog.GetEventsByType(DomainEventType.FactionReputationChanged).Count);

            FactionReputationService replayed = FactionReputationService.ReplayFromEvents(catalog, eventLog.Events);
            Assert.AreEqual(service.GetReputation("street_guild"), replayed.GetReputation("street_guild"));
            Assert.AreEqual(service.GetStanding("street_guild").HostilityLevel, replayed.GetStanding("street_guild").HostilityLevel);
            Assert.AreEqual(service.GetStanding("street_guild").BlackMarketPriceMultiplier, replayed.GetStanding("street_guild").BlackMarketPriceMultiplier, 0.0001);
        }
    }
}
