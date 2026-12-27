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
    public class V2FoundationAndLedgerTests
    {
        private static string GetCatalogPath()
        {
            return Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets", "StreamingAssets", "Config", "game_catalog.json");
        }

        [Test]
        public void CoreEnums_HaveExpectedV2DomainEventValues()
        {
            Assert.AreEqual(11, (int)DomainEventType.CityAlertChanged);
            Assert.AreEqual(12, (int)DomainEventType.VehicleUpgradePurchased);
            Assert.AreEqual(13, (int)DomainEventType.VehicleInsuranceClaimed);
            Assert.AreEqual(14, (int)DomainEventType.WeatherModeChanged);
            Assert.AreEqual(99, (int)DomainEventType.Custom);
        }

        [Test]
        public void ExternalConfigCatalog_LoadsV2SectionsAndGarageHeistContract()
        {
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(GetCatalogPath());

            ContractConfig garageHeist = catalog.GetContract("contract_garage_heist");
            Assert.AreEqual("黑市车库劫案", garageHeist.Title);
            Assert.AreEqual(4, garageHeist.Stages.Count);
            Assert.AreEqual("断电/干扰安保", garageHeist.Stages[0]);
            Assert.AreEqual("安全屋交车结算", garageHeist.Stages[3]);

            Assert.IsNotNull(catalog.Data.CityAlert);
            Assert.AreEqual(4, catalog.Data.CityAlert.Tiers.Count);
            CityAlertTierConfig low = catalog.GetCityAlertTier(CityAlertLevel.Low);
            CityAlertTierConfig high = catalog.GetCityAlertTier(CityAlertLevel.High);
            CityAlertTierConfig lockdown = catalog.GetCityAlertTier(CityAlertLevel.Lockdown);
            Assert.AreEqual(0.0, low.LaunderFeeSurcharge, 1e-6);
            Assert.Greater(high.LaunderFeeSurcharge, low.LaunderFeeSurcharge);
            Assert.Greater(lockdown.LaunderFeeSurcharge, high.LaunderFeeSurcharge);
            Assert.Greater(lockdown.RoadblockCount, high.RoadblockCount);
            Assert.Contains("wpn_ak47", high.RestrictedItemIds);
            Assert.Contains("veh_police_01", lockdown.RestrictedItemIds);

            VehicleUpgradeConfig armor = catalog.GetVehicleUpgradeByType(VehicleUpgradeType.ArmorReinforcement);
            VehicleUpgradeConfig nitro = catalog.GetVehicleUpgradeByType(VehicleUpgradeType.NitroExpansion);
            VehicleUpgradeConfig insurance = catalog.GetVehicleUpgradeByType(VehicleUpgradeType.VehicleInsurance);
            Assert.Greater(armor.Cost, 0);
            Assert.Greater(armor.DurabilityBonusRatio, 0.0);
            Assert.Greater(nitro.NitroCapacityBonusRatio, 0.0);
            Assert.Greater(insurance.RepairDiscountRate, 0.0);
            Assert.Greater(insurance.ImpoundDiscountRate, 0.0);

            WeatherPresetConfig dusk = catalog.GetWeatherPreset(WeatherMode.ClearDusk);
            WeatherPresetConfig rain = catalog.GetWeatherPreset(WeatherMode.NeonRainyNight);
            Assert.AreEqual("晴朗黄昏", dusk.DisplayName);
            Assert.AreEqual("霓虹雨夜", rain.DisplayName);
            Assert.Greater(rain.NeonEmissionMultiplier, dusk.NeonEmissionMultiplier);
            Assert.Greater(rain.RainParticleRate, dusk.RainParticleRate);
            Assert.Greater(rain.RoadWetnessSmoothness, dusk.RoadWetnessSmoothness);
        }

        [Test]
        public void ExternalConfigCatalog_V1JsonWithoutV2Sections_FallsBackToDefaults()
        {
            const string v1Json = @"{
  ""configVersion"": 1,
  ""initialEconomy"": { ""cash"": 2500, ""bank"": 12000, ""dirty"": 0, ""escrow"": 0 },
  ""limits"": { ""maxHealth"": 100, ""maxArmor"": 100, ""minWantedLevel"": 0, ""maxWantedLevel"": 5, ""minReputation"": -100, ""maxReputation"": 100, ""wantedDecaySecondsPerStar"": 25 },
  ""factions"": [
    { ""id"": ""street_guild"", ""displayName"": ""街区商会"" },
    { ""id"": ""underground_crew"", ""displayName"": ""地下车队"" },
    { ""id"": ""industrial_syndicate"", ""displayName"": ""工业武装"" }
  ],
  ""vehicles"": [
    { ""id"": ""veh_sedan_01"", ""displayName"": ""日常轿车"", ""vehicleClass"": ""Sedan"", ""price"": 8000, ""maxDurability"": 100 },
    { ""id"": ""veh_sports_01"", ""displayName"": ""高速跑车"", ""vehicleClass"": ""SportsCoupe"", ""price"": 28000, ""maxDurability"": 85 },
    { ""id"": ""veh_police_01"", ""displayName"": ""重装警车"", ""vehicleClass"": ""ArmoredPolice"", ""price"": 42000, ""maxDurability"": 180 }
  ],
  ""weapons"": [
    { ""id"": ""wpn_ak47"", ""displayName"": ""AK-47"", ""weaponType"": ""Rifle"", ""price"": 6500 },
    { ""id"": ""wpn_m9a1"", ""displayName"": ""M9A1"", ""weaponType"": ""Pistol"", ""price"": 1800 },
    { ""id"": ""wpn_bat"", ""displayName"": ""棒球棍"", ""weaponType"": ""Melee"", ""price"": 400 }
  ],
  ""contracts"": [
    { ""id"": ""contract_convoy_heist"", ""title"": ""C1"", ""factionId"": ""underground_crew"", ""timeLimitSeconds"": 300 },
    { ""id"": ""contract_dock_infiltration"", ""title"": ""C2"", ""factionId"": ""street_guild"", ""timeLimitSeconds"": 300 },
    { ""id"": ""contract_alley_intercept"", ""title"": ""C3"", ""factionId"": ""industrial_syndicate"", ""timeLimitSeconds"": 240 }
  ],
  ""launderChannels"": [
    { ""id"": ""safehouse_terminal"", ""displayName"": ""安全屋洗钱终端"", ""baseFeeRate"": 0.15, ""wantedSurchargePerStar"": 0.04, ""maxFeeRate"": 0.55, ""minAmount"": 100, ""maxAmount"": 100000, ""targetAccount"": ""Bank"" }
  ]
}";

            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromJson(v1Json);
            Assert.IsNotNull(catalog.Data.CityAlert);
            Assert.AreEqual(4, catalog.Data.CityAlert.Tiers.Count);
            Assert.AreEqual(CityAlertLevel.Lockdown, catalog.GetCityAlertTier(CityAlertLevel.Lockdown).Level);
            Assert.AreEqual(3, catalog.Data.VehicleUpgrades.Count);
            Assert.AreEqual(2, catalog.Data.WeatherPresets.Count);
            Assert.AreEqual(0.0, catalog.GetLaunderChannel("safehouse_terminal").MinFeeRate, 1e-6);
        }

        [Test]
        public void AccountLedger_LaunderWithAlertFeeSurcharge_ClampsToChannelBoundsAndConserves()
        {
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(GetCatalogPath());
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(1000, 5000, 30000, 0, catalog, eventLog);

            // Base 0.15 + wanted(1)*0.04 + alertSurcharge(0.10) = 0.29 -> fee 2900, net 7100
            LedgerResult normalRes = ledger.LaunderDirtyMoney(10000, 1, "safehouse_terminal", "v2_laun_01", "High alert", 0.10);
            Assert.IsTrue(normalRes.Ok);
            Assert.AreEqual(2900, normalRes.Transaction.FeeAmount);
            Assert.AreEqual(7100, normalRes.Transaction.NetAmount);

            // Exceeds MaxFeeRate (0.55) -> clamped to 0.55 -> fee 5500, net 4500
            LedgerResult capHighRes = ledger.LaunderDirtyMoney(10000, 5, "safehouse_terminal", "v2_laun_02", "Lockdown cap", 0.50);
            Assert.IsTrue(capHighRes.Ok);
            Assert.AreEqual(5500, capHighRes.Transaction.FeeAmount);
            Assert.AreEqual(4500, capHighRes.Transaction.NetAmount);

            // Below MinFeeRate (0.05) -> clamped to 0.05 -> fee 500, net 9500
            LedgerResult capLowRes = ledger.LaunderDirtyMoney(10000, 0, "safehouse_terminal", "v2_laun_03", "Negative surcharge clamp", -0.50);
            Assert.IsTrue(capLowRes.Ok);
            Assert.AreEqual(500, capLowRes.Transaction.FeeAmount);
            Assert.AreEqual(9500, capLowRes.Transaction.NetAmount);

            LedgerConservationReport report = ledger.VerifyConservation();
            Assert.IsTrue(report.IsValid);
            Assert.AreEqual(0, report.Discrepancy);
            Assert.AreEqual(8900, report.TotalFees);

            // Event log replay reproduces exact balances with alertFeeSurcharge preserved
            AccountLedger replayed = AccountLedger.ReplayFromEvents(
                new InitialEconomyConfig { Cash = 1000, Bank = 5000, Dirty = 30000, Escrow = 0 },
                eventLog.Events,
                catalog);
            Assert.AreEqual(ledger.Bank, replayed.Bank);
            Assert.AreEqual(ledger.Dirty, replayed.Dirty);
            Assert.IsTrue(replayed.VerifyConservation().IsValid);
        }

        [Test]
        public void AccountLedger_ForbidsDirtyMoneyForVehicleUpgradeAndInsurancePremium()
        {
            ExternalConfigCatalog catalog = ExternalConfigCatalog.LoadFromFile(GetCatalogPath());
            var ledger = new AccountLedger(5000, 10000, 50000, 0, catalog);

            LedgerResult dirtyUpgrade = ledger.RecordExpense(
                AccountType.Dirty, 3200, TransactionPurpose.VehicleUpgrade, "dirty_upg_01", "Armor upgrade");
            Assert.IsFalse(dirtyUpgrade.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyUpgrade.ErrorCode);

            LedgerResult dirtyInsurance = ledger.RecordExpense(
                AccountType.Dirty, 2200, TransactionPurpose.VehicleInsurancePremium, "dirty_ins_01", "Insurance premium");
            Assert.IsFalse(dirtyInsurance.Ok);
            Assert.AreEqual(LedgerErrors.DirtyMoneyForbidden, dirtyInsurance.ErrorCode);

            // Clean accounts succeed and preserve double-entry conservation
            LedgerResult cleanUpgrade = ledger.RecordExpense(
                AccountType.Bank, 3200, TransactionPurpose.VehicleUpgrade, "clean_upg_01", "Armor upgrade");
            LedgerResult cleanInsurance = ledger.RecordExpense(
                AccountType.Cash, 2200, TransactionPurpose.VehicleInsurancePremium, "clean_ins_01", "Insurance premium");
            Assert.IsTrue(cleanUpgrade.Ok);
            Assert.IsTrue(cleanInsurance.Ok);
            Assert.AreEqual(6800, ledger.Bank);
            Assert.AreEqual(2800, ledger.Cash);
            Assert.AreEqual(50000, ledger.Dirty);
            Assert.IsTrue(ledger.VerifyConservation().IsValid);
        }
    }
}
