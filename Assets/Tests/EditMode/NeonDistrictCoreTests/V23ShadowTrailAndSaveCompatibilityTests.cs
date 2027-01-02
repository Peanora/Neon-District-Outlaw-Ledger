using System;
using System.IO;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NUnit.Framework;

namespace NeonDistrict.Core.Tests
{
    [TestFixture]
    public class V23ShadowTrailAndSaveCompatibilityTests
    {
        // Fixed V2.2 schema-2 save without any V2.3 fields (no tradePriceModifiers, no ecology multipliers, no shadowTrail).
        private const string LegacyV22SlotJson = @"{""schemaVersion"":2,""slotIndex"":2,""savedAtUtc"":""2026-01-01T00:00:00.0000000Z"",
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

        private string _tempDir;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "nd_v23_tests_" + Guid.NewGuid().ToString("N"));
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
        public void CityAlertEcologyMultipliers_ScaleMonotonicallyAcrossTiers()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            Assert.IsTrue(catalog.TryGetContract(ContractStateMachine.ShadowTrailContractId, out ContractConfig stContract));
            Assert.AreEqual("暗线追踪", stContract.Title);
            Assert.IsNotNull(catalog.Data.ShadowTrail);

            var alert = new CityAlertService(catalog);
            CityEcologyProfile low = alert.GetEcologyProfile();
            Assert.AreEqual(CityAlertLevel.Low, low.AlertLevel);

            alert.RecordCrimeEvent(2, 2, "eco_med");
            CityEcologyProfile med = alert.GetEcologyProfile();
            Assert.AreEqual(CityAlertLevel.Medium, med.AlertLevel);

            alert.RecordCrimeEvent(1, 3, "eco_high");
            CityEcologyProfile high = alert.GetEcologyProfile();
            Assert.AreEqual(CityAlertLevel.High, high.AlertLevel);

            alert.RecordCrimeEvent(2, 5, "eco_lock");
            CityEcologyProfile lockd = alert.GetEcologyProfile();
            Assert.AreEqual(CityAlertLevel.Lockdown, lockd.AlertLevel);

            Assert.Greater(low.PedestrianDensityMultiplier, med.PedestrianDensityMultiplier);
            Assert.Greater(med.PedestrianDensityMultiplier, high.PedestrianDensityMultiplier);
            Assert.Greater(high.PedestrianDensityMultiplier, lockd.PedestrianDensityMultiplier);

            Assert.Greater(low.TrafficDensityMultiplier, med.TrafficDensityMultiplier);
            Assert.Greater(med.TrafficDensityMultiplier, high.TrafficDensityMultiplier);
            Assert.Greater(high.TrafficDensityMultiplier, lockd.TrafficDensityMultiplier);

            Assert.Less(low.PatrolDensityMultiplier, med.PatrolDensityMultiplier);
            Assert.Less(med.PatrolDensityMultiplier, high.PatrolDensityMultiplier);
            Assert.Less(high.PatrolDensityMultiplier, lockd.PatrolDensityMultiplier);
        }

        [Test]
        public void ShadowTrailModel_DistanceSuspicionEvasionAndInvestigationSimulation()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            ShadowTrailConfig cfg = catalog.Data.ShadowTrail;

            var state = new ShadowTrailContractState { Stage = ShadowTrailStage.Tailing };

            // Too close raises suspicion and triggers evasive rerouting, then fleeing/failure
            ShadowTrailTailingStepResult close1 = ShadowTrailContractModel.EvaluateTailingStep(state, 6.0, 2.2, cfg);
            Assert.IsTrue(close1.TooClose);
            Assert.GreaterOrEqual(close1.Suspicion, cfg.EvasiveSuspicionThreshold);
            Assert.IsTrue(close1.TargetAlerted);
            Assert.AreEqual(ShadowTrailTargetBehavior.Rerouting, close1.TargetBehavior);

            // Optimal distance decays suspicion
            double suspicionBeforeDecay = state.Suspicion;
            ShadowTrailTailingStepResult optimal = ShadowTrailContractModel.EvaluateTailingStep(state, 30.0, 2.0, cfg);
            Assert.IsFalse(optimal.TooClose);
            Assert.IsFalse(optimal.TooFar);
            Assert.Less(optimal.Suspicion, suspicionBeforeDecay);

            // Too far accumulates lost target timer until lost
            ShadowTrailTailingStepResult far = ShadowTrailContractModel.EvaluateTailingStep(state, 100.0, cfg.LoseTargetSeconds, cfg);
            Assert.IsTrue(far.TooFar);
            Assert.IsTrue(far.FailedByLostTarget);
            Assert.AreEqual("TargetLost", state.FailReason);

            // Stealth investigation progress reaches 1.0 and acquires intel
            var invState = new ShadowTrailContractState { Stage = ShadowTrailStage.StealthInvestigate };
            Assert.IsFalse(ShadowTrailContractModel.EvaluateInvestigationStep(invState, true, cfg.InvestigationDurationSeconds * 0.5, cfg));
            Assert.IsTrue(ShadowTrailContractModel.EvaluateInvestigationStep(invState, true, cfg.InvestigationDurationSeconds * 0.6, cfg));
            Assert.IsTrue(invState.IntelAcquired);
            Assert.AreEqual(1.0, invState.InvestigationProgress, 0.0001);
        }

        [Test]
        public void ShadowTrailStateMachine_StrictTransitionsRejectIllegalJumps_AndIdempotentRunIdSettlement()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var session = new GameDomainSession(catalog, _tempDir);

            // Accept contract_shadow_trail
            ContractOperationResult acc = session.Contracts.AcceptContract(
                ContractStateMachine.ShadowTrailContractId, AccountType.Cash, "st_acc_1");
            Assert.IsTrue(acc.Ok, acc.ErrorMessage);
            Assert.AreEqual(ShadowTrailStage.Accepted, acc.Contract.ShadowTrailStage);
            string runId = acc.Contract.RunId;

            // Illegal jumps must fail with InvalidStageTransition
            Assert.AreEqual(ContractErrors.InvalidStageTransition,
                session.AdvanceShadowTrailStage(ShadowTrailStage.StealthInvestigate, "bad_1").ErrorCode);
            Assert.AreEqual(ContractErrors.InvalidStageTransition,
                session.AdvanceShadowTrailStage(ShadowTrailStage.IntelAcquired, "bad_2").ErrorCode);
            Assert.AreEqual(ContractErrors.InvalidStageTransition,
                session.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, "bad_3").ErrorCode);
            Assert.AreEqual(ContractErrors.InvalidStageTransition,
                session.AdvanceShadowTrailStage(ShadowTrailStage.Extracting, "bad_4", ShadowTrailDeliveryChoice.DeliverToEmployer).ErrorCode);
            Assert.AreEqual(ContractErrors.InvalidStageTransition,
                session.AdvanceShadowTrailStage(ShadowTrailStage.Completed, "bad_5").ErrorCode);

            // Strict sequential progression: Accepted -> Tailing -> StealthInvestigate -> IntelAcquired -> ChoicePending
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.Tailing, "st_s2").Ok);
            Assert.AreEqual(ContractErrors.InvalidStageTransition,
                session.AdvanceShadowTrailStage(ShadowTrailStage.IntelAcquired, "bad_6").ErrorCode);

            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.StealthInvestigate, "st_s3").Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.IntelAcquired, "st_s4").Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, "st_s5").Ok);

            // ChoicePending -> Extracting requires valid choice
            ContractOperationResult noChoice = session.ChooseShadowTrailDelivery(ShadowTrailDeliveryChoice.None, "bad_choice");
            Assert.IsFalse(noChoice.Ok);
            Assert.AreEqual(ContractErrors.InvalidApproach, noChoice.ErrorCode);

            // Choose DeliverToEmployer -> Extracting
            ContractOperationResult chosen = session.ChooseShadowTrailDelivery(ShadowTrailDeliveryChoice.DeliverToEmployer, "st_s6");
            Assert.IsTrue(chosen.Ok, chosen.ErrorMessage);
            Assert.AreEqual(ShadowTrailStage.Extracting, chosen.Contract.ShadowTrailStage);
            Assert.AreEqual(ShadowTrailDeliveryChoice.DeliverToEmployer, chosen.Contract.ShadowTrailChoice);

            long cashBefore = session.Ledger.Cash;
            long dirtyBefore = session.Ledger.Dirty;
            long escrowBefore = session.Ledger.Escrow;
            int txCountBefore = session.Ledger.Transactions.Count;

            // Settle Extracting -> Completed
            ContractOperationResult settled = session.SettleShadowTrailContract(runId, "st_settle_1");
            Assert.IsTrue(settled.Ok, settled.ErrorMessage);
            Assert.IsFalse(settled.IsIdempotentReplay);
            Assert.AreEqual(ShadowTrailStage.Completed, settled.Contract.ShadowTrailStage);
            Assert.IsFalse(session.Contracts.HasActiveContract);
            Assert.AreEqual(0, session.Ledger.Escrow);
            Assert.AreEqual(cashBefore + escrowBefore + catalog.Data.ShadowTrail.EmployerCleanReward, session.Ledger.Cash);
            Assert.AreEqual(dirtyBefore + catalog.Data.ShadowTrail.EmployerDirtyReward, session.Ledger.Dirty);

            long cashAfterFirstSettle = session.Ledger.Cash;
            long dirtyAfterFirstSettle = session.Ledger.Dirty;
            int txCountAfterFirstSettle = session.Ledger.Transactions.Count;
            Assert.Greater(txCountAfterFirstSettle, txCountBefore);

            // Repeat settlement with SAME RunId and DIFFERENT idempotencyKey -> IsIdempotentReplay=true, AccountLedger unchanged!
            ContractOperationResult replayDiffKey = session.SettleShadowTrailContract(runId, "st_settle_duplicate_key");
            Assert.IsTrue(replayDiffKey.Ok, replayDiffKey.ErrorMessage);
            Assert.IsTrue(replayDiffKey.IsIdempotentReplay);
            Assert.AreEqual(cashAfterFirstSettle, session.Ledger.Cash);
            Assert.AreEqual(dirtyAfterFirstSettle, session.Ledger.Dirty);
            Assert.AreEqual(txCountAfterFirstSettle, session.Ledger.Transactions.Count);
            Assert.IsTrue(session.Ledger.VerifyConservation().IsValid);
        }

        [Test]
        public void ShadowTrailBranches_DeliverToEmployerVsSellToRival_DivergeInPayoutRepAndTradePrices()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var employerSession = new GameDomainSession(catalog, Path.Combine(_tempDir, "emp"));
            var rivalSession = new GameDomainSession(catalog, Path.Combine(_tempDir, "riv"));

            long baseItemPrice = 10000;
            long baselineEmployerPrice = employerSession.CalculateTradePrice("street_guild", baseItemPrice);
            long baselineRivalPrice = employerSession.CalculateTradePrice("industrial_syndicate", baseItemPrice);

            RunFullShadowTrail(employerSession, ShadowTrailDeliveryChoice.DeliverToEmployer);
            RunFullShadowTrail(rivalSession, ShadowTrailDeliveryChoice.SellToRival);

            // Branch 1 (Employer) pays more clean cash; Branch 2 (Rival) pays more dirty money
            Assert.Greater(employerSession.Ledger.Cash, rivalSession.Ledger.Cash);
            Assert.Greater(rivalSession.Ledger.Dirty, employerSession.Ledger.Dirty);

            // Faction reputations diverge
            Assert.Greater(
                employerSession.Factions.GetReputation("street_guild"),
                rivalSession.Factions.GetReputation("street_guild"));
            Assert.Greater(
                rivalSession.Factions.GetReputation("industrial_syndicate"),
                employerSession.Factions.GetReputation("industrial_syndicate"));

            // Subsequent trade prices diverge according to choice
            long empAfterEmployerChoice = employerSession.CalculateTradePrice("street_guild", baseItemPrice);
            long empAfterRivalChoice = rivalSession.CalculateTradePrice("street_guild", baseItemPrice);
            long rivAfterEmployerChoice = employerSession.CalculateTradePrice("industrial_syndicate", baseItemPrice);
            long rivAfterRivalChoice = rivalSession.CalculateTradePrice("industrial_syndicate", baseItemPrice);

            Assert.Less(empAfterEmployerChoice, baselineEmployerPrice);
            Assert.Greater(empAfterRivalChoice, baselineEmployerPrice);
            Assert.Greater(rivAfterEmployerChoice, baselineRivalPrice);
            Assert.Less(rivAfterRivalChoice, baselineRivalPrice);

            Assert.IsTrue(employerSession.Ledger.VerifyConservation().IsValid);
            Assert.IsTrue(rivalSession.Ledger.VerifyConservation().IsValid);
        }

        [Test]
        public void V22Schema2Save_LoadsCleanlyWithSafeV23Defaults_AndRoundTripsV23StateLosslessly()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            string primaryPath = Path.Combine(_tempDir, "slot_02.save.json");
            File.WriteAllText(primaryPath, LegacyV22SlotJson);

            // Load legacy V2.2 save (missing V2.3 fields)
            var session = new GameDomainSession(catalog, _tempDir);
            SaveSlotLoadResult loadLegacy = session.LoadFromSlot(2);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, loadLegacy.Status, loadLegacy.PrimaryError);
            Assert.Zero(loadLegacy.MigratedFromVersion);
            Assert.AreEqual(2, loadLegacy.Envelope.SchemaVersion);
            Assert.AreEqual(2947, session.Ledger.Cash);
            Assert.AreEqual(13500, session.Ledger.Bank);
            Assert.AreEqual(0, session.TradePrices.GetAllModifiers().Count);
            Assert.AreEqual(0.75, session.GetCityAlertState().PedestrianDensityMultiplier, 0.001);
            Assert.AreEqual(0.80, session.GetCityAlertState().TrafficDensityMultiplier, 0.001);

            // Complete Shadow Trail (SellToRival) and save to slot 1
            string runId = RunFullShadowTrail(session, ShadowTrailDeliveryChoice.SellToRival);
            double expectedEmpMod = session.TradePrices.GetModifierDelta("street_guild");
            double expectedRivMod = session.TradePrices.GetModifierDelta("industrial_syndicate");
            long expectedEmpPrice = session.CalculateTradePrice("street_guild", 10000);
            long expectedRivPrice = session.CalculateTradePrice("industrial_syndicate", 10000);
            long expectedCash = session.Ledger.Cash;
            long expectedDirty = session.Ledger.Dirty;

            SaveSlotWriteResult writeV23 = session.SaveToSlot(1, "V2.3 暗线完成");
            Assert.IsTrue(writeV23.Ok, writeV23.ErrorMessage);

            // Reload in a fresh session and verify lossless round-trip + post-reload RunId idempotency
            var reloaded = new GameDomainSession(catalog, _tempDir);
            SaveSlotLoadResult loadV23 = reloaded.LoadFromSlot(1);
            Assert.AreEqual(SaveLoadStatus.LoadedPrimary, loadV23.Status, loadV23.PrimaryError);
            Assert.AreEqual(2, loadV23.Envelope.SchemaVersion);
            Assert.AreEqual(expectedCash, reloaded.Ledger.Cash);
            Assert.AreEqual(expectedDirty, reloaded.Ledger.Dirty);
            Assert.AreEqual(expectedEmpMod, reloaded.TradePrices.GetModifierDelta("street_guild"), 0.0001);
            Assert.AreEqual(expectedRivMod, reloaded.TradePrices.GetModifierDelta("industrial_syndicate"), 0.0001);
            Assert.AreEqual(expectedEmpPrice, reloaded.CalculateTradePrice("street_guild", 10000));
            Assert.AreEqual(expectedRivPrice, reloaded.CalculateTradePrice("industrial_syndicate", 10000));
            Assert.AreEqual(1, reloaded.Contracts.History.Count);
            Assert.AreEqual(ShadowTrailStage.Completed, reloaded.Contracts.History[0].ShadowTrailStage);
            Assert.AreEqual(ShadowTrailDeliveryChoice.SellToRival, reloaded.Contracts.History[0].ShadowTrailChoice);

            // Re-settling the same RunId after reload returns IsIdempotentReplay=true without double-crediting
            ContractOperationResult postReloadReplay = reloaded.SettleShadowTrailContract(runId, "post_reload_dup");
            Assert.IsTrue(postReloadReplay.Ok);
            Assert.IsTrue(postReloadReplay.IsIdempotentReplay);
            Assert.AreEqual(expectedCash, reloaded.Ledger.Cash);
            Assert.AreEqual(expectedDirty, reloaded.Ledger.Dirty);
            Assert.IsTrue(reloaded.Ledger.VerifyConservation().IsValid);
        }

        private static string RunFullShadowTrail(GameDomainSession session, ShadowTrailDeliveryChoice choice)
        {
            ContractOperationResult acc = session.Contracts.AcceptContract(
                ContractStateMachine.ShadowTrailContractId, AccountType.Cash, "acc_" + choice);
            Assert.IsTrue(acc.Ok, acc.ErrorMessage);
            string runId = acc.Contract.RunId;

            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.Tailing, "s2_" + choice).Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.StealthInvestigate, "s3_" + choice).Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.IntelAcquired, "s4_" + choice).Ok);
            Assert.IsTrue(session.AdvanceShadowTrailStage(ShadowTrailStage.ChoicePending, "s5_" + choice).Ok);
            Assert.IsTrue(session.ChooseShadowTrailDelivery(choice, "s6_" + choice).Ok);

            ContractOperationResult done = session.SettleShadowTrailContract(runId, "s7_" + choice);
            Assert.IsTrue(done.Ok, done.ErrorMessage);
            return runId;
        }
    }
}
