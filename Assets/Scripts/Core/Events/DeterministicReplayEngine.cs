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
        public bool FactionsMatch { get; set; }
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
                report.FactionsMatch = false;
                report.MismatchDetails.Add("Ledger replay exception: " + ex.Message);
                report.IsConsistent = false;
                return report;
            }

            report.ReplayedAccounts = replayedLedger.GetSnapshot();
            report.AccountsMatch = CompareAccounts(report.ReplayedAccounts, currentAccounts, report.MismatchDetails);

            VehicleRegistry replayedVehicles = VehicleRegistry.ReplayFromEvents(catalog, replayedLedger, ordered);
            report.VehiclesMatch = CompareVehicles(replayedVehicles.GetAllOwnedVehicles(), currentVehicles, report.MismatchDetails);

            FactionReputationService replayedFactions = FactionReputationService.ReplayFromEvents(catalog, ordered);
            report.FactionsMatch = CompareFactions(replayedFactions.GetAllStandings(), currentFactions, report.MismatchDetails);

            report.IsConsistent = report.IsSequenceMonotonic
                && report.AccountsMatch
                && report.VehiclesMatch
                && report.FactionsMatch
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
            List<string> mismatches)
        {
            bool ok = true;
            var replayedMap = new Dictionary<string, VehicleState>(StringComparer.Ordinal);
            if (replayed != null)
            {
                for (int i = 0; i < replayed.Count; i++)
                {
                    replayedMap[replayed[i].VehicleId] = replayed[i].State;
                }
            }

            var currentMap = new Dictionary<string, VehicleState>(StringComparer.Ordinal);
            if (current != null)
            {
                for (int i = 0; i < current.Count; i++)
                {
                    currentMap[current[i].VehicleId] = current[i].State;
                }
            }

            foreach (var kv in currentMap)
            {
                VehicleState repState;
                if (!replayedMap.TryGetValue(kv.Key, out repState))
                {
                    mismatches.Add(string.Format("Vehicle {0} exists in memory ({1}) but missing in replay.", kv.Key, kv.Value));
                    ok = false;
                }
                else if (repState != kv.Value)
                {
                    mismatches.Add(string.Format("Vehicle {0} state mismatch: replayed={1}, current={2}.", kv.Key, repState, kv.Value));
                    ok = false;
                }
            }

            foreach (var kv in replayedMap)
            {
                if (!currentMap.ContainsKey(kv.Key))
                {
                    mismatches.Add(string.Format("Vehicle {0} exists in replay ({1}) but missing in memory.", kv.Key, kv.Value));
                    ok = false;
                }
            }

            return ok;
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
