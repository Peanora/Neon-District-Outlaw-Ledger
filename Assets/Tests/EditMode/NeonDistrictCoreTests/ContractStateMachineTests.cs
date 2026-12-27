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
    public class ContractStateMachineTests
    {
        private static ExternalConfigCatalog LoadCatalog()
        {
            string path = Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets", "StreamingAssets", "Config", "game_catalog.json");
            return ExternalConfigCatalog.LoadFromFile(path);
        }

        [Test]
        public void ContractStateMachine_FullSuccessLifecycle_EnforcesTransitionsAndIdempotentReward()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(catalog.Data.InitialEconomy, catalog, eventLog);
            var factions = new FactionReputationService(catalog, eventLog);
            var vehicles = new VehicleRegistry(catalog, ledger, eventLog, factions);
            vehicles.RegisterOwnedVehicle("veh_sedan_01", VehicleState.GarageParked);

            var sm = new ContractStateMachine(catalog, ledger, factions, vehicles, eventLog);

            ContractOperationResult accept = sm.AcceptContract("EncryptedConvoy", AccountType.Cash, "acc_01", "veh_sedan_01");
            Assert.IsTrue(accept.Ok);
            Assert.AreEqual("contract_convoy_heist", accept.Contract.ContractId);
            Assert.AreEqual(ContractStage.Preparation, accept.Contract.Stage);
            Assert.AreEqual(1500, ledger.Escrow);
            Assert.AreEqual(1000, ledger.Cash);

            Assert.IsFalse(sm.AcceptContract("IndustrialStronghold", AccountType.Bank, "acc_02").Ok);
            Assert.IsFalse(sm.AdvanceToEscape("EncryptedConvoy").Ok);
            Assert.IsFalse(sm.SettleSuccess("EncryptedConvoy", "settle_early").Ok);
            Assert.IsFalse(sm.BeginExecution("EncryptedConvoy", ContractApproach.None).Ok);

            Assert.IsTrue(sm.BeginExecution("EncryptedConvoy", ContractApproach.Stealth, "Silent entry").Ok);
            Assert.AreEqual(ContractStage.Execution, sm.ActiveContract.Stage);
            Assert.AreEqual(ContractApproach.Stealth, sm.ActiveContract.Approach);

            Assert.IsTrue(sm.AdvanceToEscape("EncryptedConvoy", "Cargo secured").Ok);
            Assert.AreEqual(ContractStage.Escape, sm.ActiveContract.Stage);

            Assert.IsTrue(sm.AdvanceToSettlement("EncryptedConvoy", "Reached safehouse").Ok);
            Assert.AreEqual(ContractStage.Settlement, sm.ActiveContract.Stage);

            int crewRepBefore = factions.GetReputation("underground_crew");
            int guildRepBefore = factions.GetReputation("street_guild");

            ContractOperationResult settle = sm.SettleSuccess("EncryptedConvoy", "settle_01");
            Assert.IsTrue(settle.Ok);
            Assert.IsFalse(settle.IsIdempotentReplay);
            Assert.AreEqual(ContractStage.Completed, settle.Contract.Stage);
            Assert.IsTrue(settle.Contract.RewardClaimed);
            Assert.IsFalse(sm.HasActiveContract);
            Assert.AreEqual(0, ledger.Escrow);
            Assert.AreEqual(11500, ledger.Dirty);
            Assert.AreEqual(3500, ledger.Cash);
            Assert.AreEqual(crewRepBefore + 15, factions.GetReputation("underground_crew"));
            Assert.AreEqual(guildRepBefore - 8, factions.GetReputation("street_guild"));

            ContractOperationResult replaySettle = sm.SettleSuccess("EncryptedConvoy", "settle_01");
            Assert.IsTrue(replaySettle.Ok);
            Assert.IsTrue(replaySettle.IsIdempotentReplay);
            Assert.AreEqual(11500, ledger.Dirty);
            Assert.AreEqual(3500, ledger.Cash);

            ContractOperationResult duplicateNewKey = sm.SettleSuccess("EncryptedConvoy", "settle_01_dup");
            Assert.IsFalse(duplicateNewKey.Ok);
            Assert.AreEqual(ContractErrors.NoActiveContract, duplicateNewKey.ErrorCode);

            Assert.IsTrue(ledger.VerifyConservation().IsValid);
        }

        [Test]
        public void ContractStateMachine_AbortAndFail_PerformAtomicCleanupWithoutDeadlock()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(5000, 15000, 0, 0, catalog, eventLog);
            var factions = new FactionReputationService(catalog, eventLog);
            var vehicles = new VehicleRegistry(catalog, ledger, eventLog, factions);
            vehicles.RegisterOwnedVehicle("veh_sedan_01", VehicleState.GarageParked);

            var sm = new ContractStateMachine(catalog, ledger, factions, vehicles, eventLog);

            // 1) Abort during Execution: partial forfeit (60% of 2000 = 1200 forfeit, 800 refund), vehicle DamagedNeedsRepair
            int guildRepBefore = factions.GetReputation("street_guild");
            Assert.IsTrue(sm.AcceptContract("IndustrialStronghold", AccountType.Bank, "acc_dock_1", "veh_sedan_01").Ok);
            Assert.IsTrue(sm.BeginExecution("IndustrialStronghold", ContractApproach.Assault).Ok);

            ContractOperationResult abortRes = sm.AbortOrFailContract("IndustrialStronghold", "Player aborted", "abort_dock_1", true);
            Assert.IsTrue(abortRes.Ok);
            Assert.AreEqual(ContractStage.Aborted, abortRes.Contract.Stage);
            Assert.AreEqual(1200, abortRes.DepositForfeited);
            Assert.AreEqual(800, abortRes.DepositRefunded);
            Assert.IsFalse(sm.HasActiveContract);
            Assert.AreEqual(0, ledger.Escrow);
            Assert.AreEqual(13800, ledger.Bank);
            Assert.AreEqual(VehicleState.DamagedNeedsRepair, vehicles.GetVehicle("veh_sedan_01").State);
            Assert.IsFalse(vehicles.CanDrive("veh_sedan_01"));
            Assert.AreEqual(guildRepBefore - 12, factions.GetReputation("street_guild"));

            // Repair vehicle so we can run a second contract cleanly
            Assert.IsTrue(vehicles.RepairVehicle("veh_sedan_01", AccountType.Cash, "rep_after_abort").Ok);
            Assert.IsTrue(vehicles.CanDrive("veh_sedan_01"));

            // 2) Fail during Escape: 100% forfeit (1000), vehicle PoliceImpounded
            int syndicateRepBefore = factions.GetReputation("industrial_syndicate");
            Assert.IsTrue(sm.AcceptContract("HighWantedBreakout", AccountType.Cash, "acc_alley_1", "veh_sedan_01").Ok);
            Assert.IsTrue(sm.BeginExecution("HighWantedBreakout", ContractApproach.Assault).Ok);
            Assert.IsTrue(sm.AdvanceToEscape("HighWantedBreakout").Ok);

            ContractOperationResult failRes = sm.AbortOrFailContract("HighWantedBreakout", "Arrested during escape", "fail_alley_1", false);
            Assert.IsTrue(failRes.Ok);
            Assert.AreEqual(ContractStage.Failed, failRes.Contract.Stage);
            Assert.AreEqual(1000, failRes.DepositForfeited);
            Assert.AreEqual(0, failRes.DepositRefunded);
            Assert.IsFalse(sm.HasActiveContract);
            Assert.AreEqual(0, ledger.Escrow);
            Assert.AreEqual(VehicleState.PoliceImpounded, vehicles.GetVehicle("veh_sedan_01").State);
            Assert.IsFalse(vehicles.CanDrive("veh_sedan_01"));
            Assert.AreEqual(syndicateRepBefore - 8, factions.GetReputation("industrial_syndicate"));

            // Idempotent replay of fail produces no duplicate penalty
            ContractOperationResult failReplay = sm.AbortOrFailContract("HighWantedBreakout", "Retry", "fail_alley_1", false);
            Assert.IsTrue(failReplay.Ok);
            Assert.IsTrue(failReplay.IsIdempotentReplay);
            Assert.AreEqual(syndicateRepBefore - 8, factions.GetReputation("industrial_syndicate"));

            Assert.IsTrue(ledger.VerifyConservation().IsValid);
            Assert.IsTrue(vehicles.VerifyCompliance());
            Assert.IsTrue(factions.VerifyBounds());
        }
    }
}
