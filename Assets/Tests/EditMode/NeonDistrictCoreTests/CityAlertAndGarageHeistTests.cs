using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;

namespace NeonDistrict.Core.Tests
{
    [TestFixture]
    public class CityAlertAndGarageHeistTests
    {
        private static ExternalConfigCatalog LoadCatalog()
        {
            string path = Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets", "StreamingAssets", "Config", "game_catalog.json");
            return ExternalConfigCatalog.LoadFromFile(path);
        }

        [Test]
        public void CityAlertService_EscalationMonotonicMetricsRestrictionDecayAndRestore()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var alert = new CityAlertService(catalog, eventLog);

            // Low baseline
            CityAlertState low = alert.GetState();
            Assert.AreEqual(CityAlertLevel.Low, low.Level);
            double lowFee = alert.GetBlackMarketFeeSurcharge();
            int lowRoadblocks = alert.GetRoadblockDensity();
            double lowPatrol = alert.GetPatrolDensity();
            Assert.IsFalse(alert.IsEquipmentRestricted("wpn_ak47"));
            Assert.IsFalse(alert.IsEquipmentRestricted("armor_heavy"));

            // Low -> Medium
            CityAlertState medium = alert.RecordCrimeEvent(2, 2, "crime_med_1");
            Assert.AreEqual(CityAlertLevel.Medium, medium.Level);
            double medFee = alert.GetBlackMarketFeeSurcharge();
            int medRoadblocks = alert.GetRoadblockDensity();
            double medPatrol = alert.GetPatrolDensity();
            Assert.Greater(medFee, lowFee);
            Assert.Greater(medRoadblocks, lowRoadblocks);
            Assert.Greater(medPatrol, lowPatrol);
            Assert.IsFalse(alert.IsEquipmentRestricted("wpn_ak47"));

            // Idempotent duplicate crime event does not inflate score or emit extra event
            int eventsAfterMedium = eventLog.GetEventsByType(DomainEventType.CityAlertChanged).Count;
            CityAlertState replayMed = alert.RecordCrimeEvent(2, 2, "crime_med_1");
            Assert.AreEqual(medium.RecentCrimeScore, replayMed.RecentCrimeScore);
            Assert.AreEqual(eventsAfterMedium, eventLog.GetEventsByType(DomainEventType.CityAlertChanged).Count);

            // Medium -> High
            CityAlertState high = alert.RecordCrimeEvent(1, 3, "crime_high_1");
            Assert.AreEqual(CityAlertLevel.High, high.Level);
            double highFee = alert.GetBlackMarketFeeSurcharge();
            int highRoadblocks = alert.GetRoadblockDensity();
            double highPatrol = alert.GetPatrolDensity();
            Assert.Greater(highFee, medFee);
            Assert.Greater(highRoadblocks, medRoadblocks);
            Assert.Greater(highPatrol, medPatrol);
            Assert.IsTrue(alert.IsEquipmentRestricted("wpn_ak47"));
            Assert.IsTrue(alert.IsEquipmentRestricted("armor_heavy"));
            Assert.IsFalse(alert.IsEquipmentRestricted("wpn_m9a1"));

            // High -> Lockdown
            CityAlertState lockdown = alert.RecordCrimeEvent(2, 5, "crime_lockdown_1");
            Assert.AreEqual(CityAlertLevel.Lockdown, lockdown.Level);
            double lockFee = alert.GetBlackMarketFeeSurcharge();
            int lockRoadblocks = alert.GetRoadblockDensity();
            double lockPatrol = alert.GetPatrolDensity();
            Assert.Greater(lockFee, highFee);
            Assert.Greater(lockRoadblocks, highRoadblocks);
            Assert.Greater(lockPatrol, highPatrol);
            Assert.IsTrue(alert.IsEquipmentRestricted("wpn_ak47"));
            Assert.IsTrue(alert.IsEquipmentRestricted("armor_heavy"));

            // Verify CityAlertChanged domain events recorded for each tier transition
            List<DomainEvent> alertEvents = eventLog.GetEventsByType(DomainEventType.CityAlertChanged);
            Assert.AreEqual(3, alertEvents.Count);
            Assert.AreEqual("Medium", alertEvents[0].Metadata["toLevel"]);
            Assert.AreEqual("High", alertEvents[1].Metadata["toLevel"]);
            Assert.AreEqual("Lockdown", alertEvents[2].Metadata["toLevel"]);

            // Verify dynamic black market launder fee increases with city alert surcharge
            var ledger = new AccountLedger(0, 0, 20000, 0, catalog, eventLog);
            long feeAtLow = ledger.CalculateLaunderFee(10000, 1, "blackmarket_broker", lowFee);
            long feeAtLockdown = ledger.CalculateLaunderFee(10000, 1, "blackmarket_broker", lockFee);
            Assert.Greater(feeAtLockdown, feeAtLow);

            // Decay brings alert down cleanly
            CityAlertState afterDecay = alert.DecayAlert(90 * 6);
            Assert.AreEqual(CityAlertLevel.Low, afterDecay.Level);
            Assert.AreEqual(0, afterDecay.RecentCrimeScore);
            Assert.AreEqual(0, afterDecay.PeakWantedLevel);
            Assert.IsFalse(alert.IsEquipmentRestricted("wpn_ak47"));

            // RestoreState round-trips exact tier without spurious event
            int eventsBeforeRestore = eventLog.GetEventsByType(DomainEventType.CityAlertChanged).Count;
            alert.RestoreState(high);
            CityAlertState restored = alert.GetState();
            Assert.AreEqual(CityAlertLevel.High, restored.Level);
            Assert.AreEqual(high.RecentCrimeScore, restored.RecentCrimeScore);
            Assert.AreEqual(high.PeakWantedLevel, restored.PeakWantedLevel);
            Assert.IsTrue(alert.IsEquipmentRestricted("wpn_ak47"));
            Assert.AreEqual(eventsBeforeRestore, eventLog.GetEventsByType(DomainEventType.CityAlertChanged).Count);
        }

        [Test]
        public void GarageHeist_FourStageSequentialProgression_AndInvalidJumpRejected()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(5000, 15000, 0, 0, catalog, eventLog);
            var factions = new FactionReputationService(catalog, eventLog);
            var vehicles = new VehicleRegistry(catalog, ledger, eventLog, factions);
            vehicles.RegisterOwnedVehicle("veh_sedan_01", VehicleState.GarageParked);

            var sm = new ContractStateMachine(catalog, ledger, factions, vehicles, eventLog);

            ContractOperationResult accept = sm.AcceptContract("contract_garage_heist", AccountType.Cash, "gh_acc_1", "veh_sedan_01");
            Assert.IsTrue(accept.Ok);
            Assert.AreEqual("contract_garage_heist", accept.Contract.ContractId);
            Assert.AreEqual(ContractStage.Preparation, accept.Contract.Stage);
            Assert.AreEqual(GarageHeistStage.PowerSabotage, accept.Contract.GarageHeistStage);
            Assert.AreEqual(2500, ledger.Escrow);
            Assert.AreEqual(2500, ledger.Cash);

            // Illegal stage jumps must fail with InvalidStageTransition
            ContractOperationResult skipToBreakout = sm.AdvanceGarageHeistStage(GarageHeistStage.BreakoutRoadblock, "gh_bad_1");
            Assert.IsFalse(skipToBreakout.Ok);
            Assert.AreEqual(ContractErrors.InvalidStageTransition, skipToBreakout.ErrorCode);

            ContractOperationResult skipToComplete = sm.AdvanceGarageHeistStage(GarageHeistStage.Completed, "gh_bad_2");
            Assert.IsFalse(skipToComplete.Ok);
            Assert.AreEqual(ContractErrors.InvalidStageTransition, skipToComplete.ErrorCode);

            // Legal 4-stage progression: PowerSabotage -> BreachRollerDoor -> BreakoutRoadblock -> SafehouseDelivery -> Completed
            ContractOperationResult s2 = sm.AdvanceGarageHeistStage(GarageHeistStage.BreachRollerDoor, "gh_s2");
            Assert.IsTrue(s2.Ok);
            Assert.AreEqual(GarageHeistStage.BreachRollerDoor, s2.Contract.GarageHeistStage);
            Assert.AreEqual(ContractStage.Execution, s2.Contract.Stage);

            // Idempotent replay of stage transition
            ContractOperationResult s2Replay = sm.AdvanceGarageHeistStage(GarageHeistStage.BreachRollerDoor, "gh_s2");
            Assert.IsTrue(s2Replay.Ok);
            Assert.IsTrue(s2Replay.IsIdempotentReplay);

            // Jumping over BreakoutRoadblock is rejected
            ContractOperationResult skipToDelivery = sm.AdvanceGarageHeistStage(GarageHeistStage.SafehouseDelivery, "gh_bad_3");
            Assert.IsFalse(skipToDelivery.Ok);
            Assert.AreEqual(ContractErrors.InvalidStageTransition, skipToDelivery.ErrorCode);

            ContractOperationResult s3 = sm.AdvanceGarageHeistStage(GarageHeistStage.BreakoutRoadblock, "gh_s3");
            Assert.IsTrue(s3.Ok);
            Assert.AreEqual(GarageHeistStage.BreakoutRoadblock, s3.Contract.GarageHeistStage);
            Assert.AreEqual(ContractStage.Escape, s3.Contract.Stage);

            ContractOperationResult s4 = sm.AdvanceGarageHeistStage(GarageHeistStage.SafehouseDelivery, "gh_s4");
            Assert.IsTrue(s4.Ok);
            Assert.AreEqual(GarageHeistStage.SafehouseDelivery, s4.Contract.GarageHeistStage);
            Assert.AreEqual(ContractStage.Settlement, s4.Contract.Stage);

            int crewRepBefore = factions.GetReputation("underground_crew");
            int syndRepBefore = factions.GetReputation("industrial_syndicate");

            ContractOperationResult done = sm.AdvanceGarageHeistStage(GarageHeistStage.Completed, "gh_done");
            Assert.IsTrue(done.Ok);
            Assert.IsFalse(done.IsIdempotentReplay);
            Assert.AreEqual(ContractStage.Completed, done.Contract.Stage);
            Assert.AreEqual(GarageHeistStage.Completed, done.Contract.GarageHeistStage);
            Assert.IsFalse(sm.HasActiveContract);
            Assert.AreEqual(0, ledger.Escrow);
            Assert.AreEqual(16000, ledger.Dirty);
            Assert.AreEqual(7000, ledger.Cash); // 5000 initial - 2500 deposit + 2500 refund + 2000 clean bonus
            Assert.AreEqual(crewRepBefore + 22, factions.GetReputation("underground_crew"));
            Assert.AreEqual(syndRepBefore - 12, factions.GetReputation("industrial_syndicate"));

            // Idempotent replay of completion does not double-pay
            ContractOperationResult doneReplay = sm.AdvanceGarageHeistStage(GarageHeistStage.Completed, "gh_done");
            Assert.IsTrue(doneReplay.Ok);
            Assert.IsTrue(doneReplay.IsIdempotentReplay);
            Assert.AreEqual(16000, ledger.Dirty);
            Assert.AreEqual(7000, ledger.Cash);

            Assert.IsTrue(ledger.VerifyConservation().IsValid);
            Assert.IsTrue(vehicles.VerifyCompliance());
            Assert.IsTrue(factions.VerifyBounds());
        }

        [Test]
        public void GarageHeist_AbortAndVehicleDestroyedFailureBranches_ReuseEscrowRepVehiclePenaltiesIdempotently()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(10000, 15000, 0, 0, catalog, eventLog);
            var factions = new FactionReputationService(catalog, eventLog);
            var vehicles = new VehicleRegistry(catalog, ledger, eventLog, factions);
            vehicles.RegisterOwnedVehicle("veh_sedan_01", VehicleState.GarageParked);

            var sm = new ContractStateMachine(catalog, ledger, factions, vehicles, eventLog);

            // 1) Mid-mission abort via AbortOrFailContract: 60% of 2500 = 1500 forfeit, 1000 refund, vehicle damaged, rep -15
            int repBeforeAbort = factions.GetReputation("underground_crew");
            Assert.IsTrue(sm.AcceptContract("contract_garage_heist", AccountType.Bank, "gh_abort_acc", "veh_sedan_01").Ok);
            Assert.IsTrue(sm.AdvanceGarageHeistStage(GarageHeistStage.BreachRollerDoor, "gh_abort_s2").Ok);

            ContractOperationResult abortRes = sm.AbortOrFailContract("contract_garage_heist", "Aborted at roller door", "gh_abort_key", true);
            Assert.IsTrue(abortRes.Ok);
            Assert.AreEqual(ContractStage.Aborted, abortRes.Contract.Stage);
            Assert.AreEqual(GarageHeistStage.Aborted, abortRes.Contract.GarageHeistStage);
            Assert.AreEqual(1500, abortRes.DepositForfeited);
            Assert.AreEqual(1000, abortRes.DepositRefunded);
            Assert.AreEqual(0, ledger.Escrow);
            Assert.AreEqual(13500, ledger.Bank);
            Assert.AreEqual(VehicleState.DamagedNeedsRepair, vehicles.GetVehicle("veh_sedan_01").State);
            Assert.AreEqual(repBeforeAbort - 15, factions.GetReputation("underground_crew"));

            // Replay abort is idempotent
            ContractOperationResult abortReplay = sm.AbortOrFailContract("contract_garage_heist", "Retry abort", "gh_abort_key", true);
            Assert.IsTrue(abortReplay.Ok);
            Assert.IsTrue(abortReplay.IsIdempotentReplay);
            Assert.AreEqual(13500, ledger.Bank);
            Assert.AreEqual(repBeforeAbort - 15, factions.GetReputation("underground_crew"));

            // Repair vehicle and restore reputation above minReputation before next run
            Assert.IsTrue(vehicles.RepairVehicle("veh_sedan_01", AccountType.Cash, "gh_repair_1").Ok);
            factions.ApplyReputationDelta("underground_crew", 20, "TestRestoreRep");

            // 2) Vehicle destroyed failure via FailContractVehicleDestroyed: 100% forfeit (2500), vehicle DamagedNeedsRepair, rep -15
            int repBeforeDestroy = factions.GetReputation("underground_crew");
            long cashBeforeDestroy = ledger.Cash;
            Assert.IsTrue(sm.AcceptContract("contract_garage_heist", AccountType.Cash, "gh_fail_acc", "veh_sedan_01").Ok);
            Assert.IsTrue(sm.AdvanceGarageHeistStage(GarageHeistStage.BreachRollerDoor, "gh_fail_s2").Ok);
            Assert.IsTrue(sm.AdvanceGarageHeistStage(GarageHeistStage.BreakoutRoadblock, "gh_fail_s3").Ok);

            ContractOperationResult destroyRes = sm.FailContractVehicleDestroyed("veh_sedan_01", "gh_destroy_key");
            Assert.IsTrue(destroyRes.Ok);
            Assert.IsFalse(destroyRes.IsIdempotentReplay);
            Assert.AreEqual(ContractStage.Failed, destroyRes.Contract.Stage);
            Assert.AreEqual(GarageHeistStage.Failed, destroyRes.Contract.GarageHeistStage);
            Assert.AreEqual(2500, destroyRes.DepositForfeited);
            Assert.AreEqual(0, destroyRes.DepositRefunded);
            Assert.IsFalse(sm.HasActiveContract);
            Assert.AreEqual(0, ledger.Escrow);
            Assert.AreEqual(cashBeforeDestroy - 2500, ledger.Cash);
            Assert.AreEqual(VehicleState.DamagedNeedsRepair, vehicles.GetVehicle("veh_sedan_01").State);
            Assert.AreEqual(0, vehicles.GetVehicle("veh_sedan_01").Durability);
            Assert.AreEqual(repBeforeDestroy - 15, factions.GetReputation("underground_crew"));

            // Idempotent replay of FailContractVehicleDestroyed produces no duplicate forfeit or rep penalty
            ContractOperationResult destroyReplay = sm.FailContractVehicleDestroyed("veh_sedan_01", "gh_destroy_key");
            Assert.IsTrue(destroyReplay.Ok);
            Assert.IsTrue(destroyReplay.IsIdempotentReplay);
            Assert.AreEqual(cashBeforeDestroy - 2500, ledger.Cash);
            Assert.AreEqual(repBeforeDestroy - 15, factions.GetReputation("underground_crew"));

            Assert.IsTrue(ledger.VerifyConservation().IsValid);
            Assert.IsTrue(vehicles.VerifyCompliance());
            Assert.IsTrue(factions.VerifyBounds());
        }
    }
}
