using System;
using System.Collections.Generic;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;

namespace NeonDistrict.Core.Events
{
    public sealed class ReplayAuditReport
    {
        public bool IsConsistent { get; set; }
        public int EventCount { get; set; }
        public long LastSequenceNumber { get; set; }
        public bool IsSequenceMonotonic { get; set; }
        public bool AccountsMatch { get; set; }
        public bool VehiclesMatch { get; set; }
        public bool VehicleUpgradesMatch { get; set; }
        public bool FactionsMatch { get; set; }
        public bool CityAlertMatch { get; set; }
        public bool WeatherMatch { get; set; }
        public CityAlertLevel ReplayedCityAlertLevel { get; set; }
        public WeatherMode ReplayedWeatherMode { get; set; }
        public int ReplayedCityAlertEventCount { get; set; }
        public int ReplayedVehicleUpgradeEventCount { get; set; }
        public int ReplayedVehicleInsuranceClaimEventCount { get; set; }
        public int ReplayedWeatherEventCount { get; set; }
        public AccountSnapshot ReplayedAccounts { get; set; }
        public List<string> MismatchDetails { get; set; }

        public ReplayAuditReport()
        {
            MismatchDetails = new List<string>();
        }
    }

    public sealed class DeterministicReplayEngine
    {
        public ReplayAuditReport Verify(
            ExternalConfigCatalog catalog,
            InitialEconomyConfig initialEconomy,
            IEnumerable<DomainEvent> events,
            AccountSnapshot currentAccounts,
            IReadOnlyList<VehicleRecord> currentVehicles,
            IReadOnlyList<FactionStanding> currentFactions)
        {
            return Verify(
                catalog,
                initialEconomy,
                events,
                currentAccounts,
                currentVehicles,
                currentFactions,
                null,
                null);
        }

        public ReplayAuditReport Verify(
            ExternalConfigCatalog catalog,
            InitialEconomyConfig initialEconomy,
            IEnumerable<DomainEvent> events,
            AccountSnapshot currentAccounts,
            IReadOnlyList<VehicleRecord> currentVehicles,
            IReadOnlyList<FactionStanding> currentFactions,
            CityAlertLevel? currentCityAlert,
            WeatherMode? currentWeather)
        {
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (initialEconomy == null) throw new ArgumentNullException("initialEconomy");
            if (currentAccounts == null) throw new ArgumentNullException("currentAccounts");

            var report = new ReplayAuditReport();
            var rawList = new List<DomainEvent>();
            if (events != null)
            {
                foreach (DomainEvent evt in events)
                {
                    if (evt == null)
                    {
                        report.MismatchDetails.Add("Event log contains a null event entry.");
                        continue;
                    }
                    rawList.Add(evt);
                }
            }

            report.EventCount = rawList.Count;

            // Sort by SequenceNumber for deterministic replay while also checking strict 1..N monotonicity
            bool monotonic = true;
            for (int i = 0; i < rawList.Count; i++)
            {
                if (rawList[i].SequenceNumber != i + 1)
                {
                    monotonic = false;
                    break;
                }
            }

            var ordered = new List<DomainEvent>(rawList);
            ordered.Sort((a, b) => a.SequenceNumber.CompareTo(b.SequenceNumber));
            if (!monotonic)
            {
                report.MismatchDetails.Add("DomainEvent sequence numbers are not strictly monotonic 1..N.");
            }
            report.IsSequenceMonotonic = monotonic;
            report.LastSequenceNumber = ordered.Count > 0 ? ordered[ordered.Count - 1].SequenceNumber : 0;

            AccountLedger replayedLedger;
            try
            {
                replayedLedger = AccountLedger.ReplayFromEvents(initialEconomy, ordered, catalog);
            }
            catch (Exception ex)
            {
                report.AccountsMatch = false;
                report.VehiclesMatch = false;
                report.VehicleUpgradesMatch = false;
                report.FactionsMatch = false;
                report.CityAlertMatch = false;
                report.WeatherMatch = false;
                report.MismatchDetails.Add("Ledger replay exception: " + ex.Message);
                report.IsConsistent = false;
                return report;
            }

            report.ReplayedAccounts = replayedLedger.GetSnapshot();
            report.AccountsMatch = CompareAccounts(report.ReplayedAccounts, currentAccounts, report.MismatchDetails);

            VehicleRegistry replayedVehicles = VehicleRegistry.ReplayFromEvents(catalog, replayedLedger, ordered);
            bool upgradesMatch;
            report.VehiclesMatch = CompareVehicles(
                replayedVehicles.GetAllOwnedVehicles(),
                currentVehicles,
                report.MismatchDetails,
                out upgradesMatch);
            report.VehicleUpgradesMatch = upgradesMatch;

            FactionReputationService replayedFactions = FactionReputationService.ReplayFromEvents(catalog, ordered);
            report.FactionsMatch = CompareFactions(replayedFactions.GetAllStandings(), currentFactions, report.MismatchDetails);

            ReplayV2Events(ordered, currentCityAlert, currentWeather, report);

            report.IsConsistent = report.IsSequenceMonotonic
                && report.AccountsMatch
                && report.VehiclesMatch
                && report.VehicleUpgradesMatch
                && report.FactionsMatch
                && report.CityAlertMatch
                && report.WeatherMatch
                && report.MismatchDetails.Count == 0;

            return report;
        }

        private static bool CompareAccounts(AccountSnapshot replayed, AccountSnapshot current, List<string> mismatches)
        {
            bool ok = true;
            if (replayed.Cash != current.Cash)
            {
                mismatches.Add(string.Format("Account Cash mismatch: replayed={0}, current={1}.", replayed.Cash, current.Cash));
                ok = false;
            }
            if (replayed.Bank != current.Bank)
            {
                mismatches.Add(string.Format("Account Bank mismatch: replayed={0}, current={1}.", replayed.Bank, current.Bank));
                ok = false;
            }
            if (replayed.Dirty != current.Dirty)
            {
                mismatches.Add(string.Format("Account Dirty mismatch: replayed={0}, current={1}.", replayed.Dirty, current.Dirty));
                ok = false;
            }
            if (replayed.Escrow != current.Escrow)
            {
                mismatches.Add(string.Format("Account Escrow mismatch: replayed={0}, current={1}.", replayed.Escrow, current.Escrow));
                ok = false;
            }
            return ok;
        }

        private static bool CompareVehicles(
            IReadOnlyList<VehicleRecord> replayed,
            IReadOnlyList<VehicleRecord> current,
            List<string> mismatches,
            out bool upgradesMatch)
        {
            bool ok = true;
            upgradesMatch = true;
            var replayedMap = new Dictionary<string, VehicleRecord>(StringComparer.Ordinal);
            if (replayed != null)
            {
                for (int i = 0; i < replayed.Count; i++)
                {
                    if (replayed[i] != null && !string.IsNullOrEmpty(replayed[i].VehicleId))
                    {
                        replayedMap[replayed[i].VehicleId] = replayed[i];
                    }
                }
            }

            var currentMap = new Dictionary<string, VehicleRecord>(StringComparer.Ordinal);
            if (current != null)
            {
                for (int i = 0; i < current.Count; i++)
                {
                    if (current[i] != null && !string.IsNullOrEmpty(current[i].VehicleId))
                    {
                        currentMap[current[i].VehicleId] = current[i];
                    }
                }
            }

            foreach (var kv in currentMap)
            {
                VehicleRecord repRec;
                if (!replayedMap.TryGetValue(kv.Key, out repRec))
                {
                    mismatches.Add(string.Format("Vehicle {0} exists in memory ({1}) but missing in replay.", kv.Key, kv.Value.State));
                    ok = false;
                    upgradesMatch = false;
                }
                else
                {
                    if (repRec.State != kv.Value.State)
                    {
                        mismatches.Add(string.Format("Vehicle {0} state mismatch: replayed={1}, current={2}.", kv.Key, repRec.State, kv.Value.State));
                        ok = false;
                    }
                    if (!CompareVehicleUpgrades(kv.Key, repRec, kv.Value, mismatches))
                    {
                        ok = false;
                        upgradesMatch = false;
                    }
                }
            }

            foreach (var kv in replayedMap)
            {
                if (!currentMap.ContainsKey(kv.Key))
                {
                    mismatches.Add(string.Format("Vehicle {0} exists in replay ({1}) but missing in memory.", kv.Key, kv.Value.State));
                    ok = false;
                    upgradesMatch = false;
                }
            }

            return ok;
        }

        private static bool CompareVehicleUpgrades(
            string vehicleId,
            VehicleRecord replayed,
            VehicleRecord current,
            List<string> mismatches)
        {
            bool ok = true;
            VehicleUpgradeAndInsuranceState repUp = replayed.Upgrades ?? new VehicleUpgradeAndInsuranceState();
            VehicleUpgradeAndInsuranceState curUp = current.Upgrades ?? new VehicleUpgradeAndInsuranceState();

            if (repUp.HasArmorReinforcement != curUp.HasArmorReinforcement)
            {
                mismatches.Add(string.Format("Vehicle {0} ArmorReinforcement mismatch: replayed={1}, current={2}.",
                    vehicleId, repUp.HasArmorReinforcement, curUp.HasArmorReinforcement));
                ok = false;
            }
            if (repUp.HasNitroExpansion != curUp.HasNitroExpansion)
            {
                mismatches.Add(string.Format("Vehicle {0} NitroExpansion mismatch: replayed={1}, current={2}.",
                    vehicleId, repUp.HasNitroExpansion, curUp.HasNitroExpansion));
                ok = false;
            }
            if (repUp.HasVehicleInsurance != curUp.HasVehicleInsurance)
            {
                mismatches.Add(string.Format("Vehicle {0} VehicleInsurance mismatch: replayed={1}, current={2}.",
                    vehicleId, repUp.HasVehicleInsurance, curUp.HasVehicleInsurance));
                ok = false;
            }
            if (repUp.ArmorUpgradeLevel != curUp.ArmorUpgradeLevel)
            {
                mismatches.Add(string.Format("Vehicle {0} ArmorUpgradeLevel mismatch: replayed={1}, current={2}.",
                    vehicleId, repUp.ArmorUpgradeLevel, curUp.ArmorUpgradeLevel));
                ok = false;
            }
            if (repUp.NitroUpgradeLevel != curUp.NitroUpgradeLevel)
            {
                mismatches.Add(string.Format("Vehicle {0} NitroUpgradeLevel mismatch: replayed={1}, current={2}.",
                    vehicleId, repUp.NitroUpgradeLevel, curUp.NitroUpgradeLevel));
                ok = false;
            }
            if (repUp.InsuranceClaimsUsed != curUp.InsuranceClaimsUsed)
            {
                mismatches.Add(string.Format("Vehicle {0} InsuranceClaimsUsed mismatch: replayed={1}, current={2}.",
                    vehicleId, repUp.InsuranceClaimsUsed, curUp.InsuranceClaimsUsed));
                ok = false;
            }
            if (repUp.TotalInsuranceSaved != curUp.TotalInsuranceSaved)
            {
                mismatches.Add(string.Format("Vehicle {0} TotalInsuranceSaved mismatch: replayed={1}, current={2}.",
                    vehicleId, repUp.TotalInsuranceSaved, curUp.TotalInsuranceSaved));
                ok = false;
            }
            if (Math.Abs(repUp.BonusNitroCapacity - curUp.BonusNitroCapacity) > 0.001)
            {
                mismatches.Add(string.Format("Vehicle {0} BonusNitroCapacity mismatch: replayed={1}, current={2}.",
                    vehicleId, repUp.BonusNitroCapacity, curUp.BonusNitroCapacity));
                ok = false;
            }
            if (replayed.MaxDurability != current.MaxDurability)
            {
                mismatches.Add(string.Format("Vehicle {0} MaxDurability mismatch: replayed={1}, current={2}.",
                    vehicleId, replayed.MaxDurability, current.MaxDurability));
                ok = false;
            }
            return ok;
        }

        private static void ReplayV2Events(
            List<DomainEvent> ordered,
            CityAlertLevel? currentCityAlert,
            WeatherMode? currentWeather,
            ReplayAuditReport report)
        {
            CityAlertLevel replayedAlert = CityAlertLevel.Low;
            WeatherMode replayedWeather = WeatherMode.ClearDusk;
            bool alertOk = true;
            bool weatherOk = true;

            for (int i = 0; i < ordered.Count; i++)
            {
                DomainEvent evt = ordered[i];
                if (evt == null) continue;

                switch (evt.EventType)
                {
                    case DomainEventType.CityAlertChanged:
                        report.ReplayedCityAlertEventCount++;
                        CityAlertLevel parsedAlert;
                        if (TryParseMetadataEnum(evt.Metadata, out parsedAlert, "toLevel", "level"))
                        {
                            replayedAlert = parsedAlert;
                        }
                        else
                        {
                            report.MismatchDetails.Add(string.Format(
                                "Invalid CityAlertChanged event at seq {0}: missing or invalid toLevel.",
                                evt.SequenceNumber));
                            alertOk = false;
                        }
                        break;

                    case DomainEventType.VehicleUpgradePurchased:
                        report.ReplayedVehicleUpgradeEventCount++;
                        VehicleUpgradeType parsedUpgrade;
                        if (!TryParseMetadataEnum(evt.Metadata, out parsedUpgrade, "upgradeType"))
                        {
                            report.MismatchDetails.Add(string.Format(
                                "Invalid VehicleUpgradePurchased event at seq {0}: missing or invalid upgradeType.",
                                evt.SequenceNumber));
                            report.VehicleUpgradesMatch = false;
                            report.VehiclesMatch = false;
                        }
                        break;

                    case DomainEventType.VehicleInsuranceClaimed:
                        report.ReplayedVehicleInsuranceClaimEventCount++;
                        if (evt.Amount < 0)
                        {
                            report.MismatchDetails.Add(string.Format(
                                "Invalid VehicleInsuranceClaimed event at seq {0}: negative discount {1}.",
                                evt.SequenceNumber, evt.Amount));
                            report.VehicleUpgradesMatch = false;
                            report.VehiclesMatch = false;
                        }
                        break;

                    case DomainEventType.WeatherModeChanged:
                        report.ReplayedWeatherEventCount++;
                        WeatherMode parsedWeather;
                        if (TryParseMetadataEnum(evt.Metadata, out parsedWeather, "toMode", "weatherMode", "mode"))
                        {
                            replayedWeather = parsedWeather;
                        }
                        else
                        {
                            report.MismatchDetails.Add(string.Format(
                                "Invalid WeatherModeChanged event at seq {0}: missing or invalid weather mode.",
                                evt.SequenceNumber));
                            weatherOk = false;
                        }
                        break;
                }
            }

            report.ReplayedCityAlertLevel = replayedAlert;
            report.ReplayedWeatherMode = replayedWeather;

            if (currentCityAlert.HasValue && replayedAlert != currentCityAlert.Value)
            {
                report.MismatchDetails.Add(string.Format(
                    "CityAlertLevel mismatch: replayed={0}, current={1}.",
                    replayedAlert, currentCityAlert.Value));
                alertOk = false;
            }

            if (currentWeather.HasValue && replayedWeather != currentWeather.Value)
            {
                report.MismatchDetails.Add(string.Format(
                    "WeatherMode mismatch: replayed={0}, current={1}.",
                    replayedWeather, currentWeather.Value));
                weatherOk = false;
            }

            report.CityAlertMatch = alertOk;
            report.WeatherMatch = weatherOk;
        }

        private static bool TryParseMetadataEnum<TEnum>(
            Dictionary<string, string> metadata,
            out TEnum value,
            params string[] keys)
            where TEnum : struct
        {
            value = default(TEnum);
            if (metadata == null || keys == null)
            {
                return false;
            }

            for (int i = 0; i < keys.Length; i++)
            {
                string raw;
                if (metadata.TryGetValue(keys[i], out raw)
                    && !string.IsNullOrWhiteSpace(raw)
                    && Enum.TryParse(raw, true, out value))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool CompareFactions(
            IReadOnlyList<FactionStanding> replayed,
            IReadOnlyList<FactionStanding> current,
            List<string> mismatches)
        {
            bool ok = true;
            var replayedMap = new Dictionary<string, int>(StringComparer.Ordinal);
            if (replayed != null)
            {
                for (int i = 0; i < replayed.Count; i++)
                {
                    replayedMap[replayed[i].FactionId] = replayed[i].Reputation;
                }
            }

            var currentMap = new Dictionary<string, int>(StringComparer.Ordinal);
            if (current != null)
            {
                for (int i = 0; i < current.Count; i++)
                {
                    currentMap[current[i].FactionId] = current[i].Reputation;
                }
            }

            foreach (var kv in currentMap)
            {
                int repVal;
                if (!replayedMap.TryGetValue(kv.Key, out repVal))
                {
                    mismatches.Add(string.Format("Faction {0} exists in memory ({1}) but missing in replay.", kv.Key, kv.Value));
                    ok = false;
                }
                else if (repVal != kv.Value)
                {
                    mismatches.Add(string.Format("Faction {0} reputation mismatch: replayed={1}, current={2}.", kv.Key, repVal, kv.Value));
                    ok = false;
                }
            }

            foreach (var kv in replayedMap)
            {
                if (!currentMap.ContainsKey(kv.Key))
                {
                    mismatches.Add(string.Format("Faction {0} exists in replay ({1}) but missing in memory.", kv.Key, kv.Value));
                    ok = false;
                }
            }

            return ok;
        }
    }
}
