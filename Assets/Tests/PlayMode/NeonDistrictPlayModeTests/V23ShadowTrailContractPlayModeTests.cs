using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Factions;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Contracts;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class V23ShadowTrailContractPlayModeTests
    {
        private Keyboard _testKeyboard;
        private bool _createdKeyboard;
        private GameObject _systemsRoot;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (_systemsRoot != null)
            {
                Object.Destroy(_systemsRoot);
                _systemsRoot = null;
            }

            if (_createdKeyboard && _testKeyboard != null)
            {
                InputSystem.RemoveDevice(_testKeyboard);
                _testKeyboard = null;
                _createdKeyboard = false;
            }
        }

        [UnityTest]
        public IEnumerator ShadowTrail_CoverAndLandmarks_PureWorldDecoupledAndReusable()
        {
            var failures = new List<string>();
            yield return LoadNeonDistrictScene();

            var bootstrap = NeonDistrictBootstrap.Instance ?? NeonDistrictBootstrap.TryBootstrapActiveScene();
            if (bootstrap == null || !bootstrap.IsInitialized)
            {
                failures.Add("NeonDistrictBootstrap failed to initialize.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            var coverAndLandmarks = NeonDistrictCoverAndLandmarks.EnsureInWorld(null, bootstrap.Catalog);
            yield return null;

            if (coverAndLandmarks == null || !coverAndLandmarks.IsBuilt)
            {
                failures.Add("NeonDistrictCoverAndLandmarks failed to build.");
            }
            else
            {
                if (coverAndLandmarks.CoverSpots.Count < 6)
                {
                    failures.Add($"Expected >=6 cover spots, got {coverAndLandmarks.CoverSpots.Count}.");
                }
                if (!coverAndLandmarks.TryGetLandmark(WorldLandmarkKind.ShadowTrailDealSite, out var dealLm))
                {
                    failures.Add("Missing ShadowTrailDealSite landmark.");
                }
                if (!coverAndLandmarks.TryGetLandmark(WorldLandmarkKind.ShadowTrailEmployerDropoff, out var empLm))
                {
                    failures.Add("Missing ShadowTrailEmployerDropoff landmark.");
                }
                if (!coverAndLandmarks.TryGetLandmark(WorldLandmarkKind.ShadowTrailRivalDropoff, out var rivalLm))
                {
                    failures.Add("Missing ShadowTrailRivalDropoff landmark.");
                }
                if (empLm != null && rivalLm != null && Vector3.Distance(empLm.WorldPosition, rivalLm.WorldPosition) < 25f)
                {
                    failures.Add("Employer and Rival dropoff landmarks should be distinct city locations.");
                }
                if (coverAndLandmarks.PrimaryShadowTrailRoute.Count < 4 || coverAndLandmarks.EvasiveShadowTrailRoute.Count < 4)
                {
                    failures.Add("ShadowTrail primary/evasive routes have insufficient waypoints.");
                }

                var nearest = coverAndLandmarks.FindNearestCoverSpot(new Vector3(-28f, 0.12f, -22f), 5f);
                if (nearest == null || !coverAndLandmarks.IsPointInCover(nearest.WorldPosition, 1.5f))
                {
                    failures.Add("FindNearestCoverSpot / IsPointInCover failed near deal vantage.");
                }

                // Verify idempotent EnsureInWorld does not duplicate
                var second = NeonDistrictCoverAndLandmarks.EnsureInWorld(null, bootstrap.Catalog);
                if (second != coverAndLandmarks)
                {
                    failures.Add("NeonDistrictCoverAndLandmarks.EnsureInWorld was not idempotent.");
                }
            }

            Assert.IsEmpty(failures, "ShadowTrail_CoverAndLandmarks failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator ShadowTrail_TooCloseSuspicion_TriggersReroutingAndEvading()
        {
            var failures = new List<string>();
            yield return LoadNeonDistrictScene();

            var harness = BuildHarness(failures);
            if (harness == null)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            EnsureKeyboard();
            yield return null;

            var accept = harness.Orchestrator.AcceptAndSpawnContract(
                ContractStateMachine.ShadowTrailContractId,
                AccountType.Bank,
                "st_close_accept_1");
            if (!accept.Ok || !harness.Orchestrator.IsShadowTrailActive)
            {
                failures.Add($"Failed to accept contract_shadow_trail: ok={accept.Ok}, err={accept.ErrorCode}.");
            }

            var st = harness.Orchestrator.ShadowTrailController;
            if (st == null || st.TargetVehicle == null)
            {
                failures.Add("ShadowTrailController or TargetVehicle was not spawned.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            var beginRes = st.BeginTailing();
            if (!beginRes.Ok || st.CurrentStage != ShadowTrailStage.Tailing)
            {
                failures.Add($"BeginTailing failed: ok={beginRes.Ok}, stage={st.CurrentStage}.");
            }

            // Place player dangerously close (< 12m) and step simulation until Rerouting triggers (>= 65 suspicion)
            bool sawTooClose = false;
            bool sawRerouting = false;
            for (int i = 0; i < 45; i++)
            {
                PositionPlayer(harness.PlayerRig, st.TargetVehicle.Position - st.TargetVehicle.Forward * 5.0f, 0f);
                Physics.SyncTransforms();
                st.StepSimulation(0.1f);
                var snap = harness.Orchestrator.GetShadowTrailSnapshot();
                if (snap.IsTooCloseWarning) sawTooClose = true;
                if (snap.TargetBehavior == ShadowTrailTargetBehavior.Rerouting)
                {
                    sawRerouting = true;
                    break;
                }
            }

            if (!sawTooClose)
            {
                failures.Add("Too-close proximity did not raise IsTooCloseWarning.");
            }
            if (!sawRerouting || !st.TargetVehicle.HasRerouted || st.TargetVehicle.ActiveRouteName != "EvasiveRoute")
            {
                failures.Add($"Expected Rerouting anti-tailing behavior: sawRerouting={sawRerouting}, hasRerouted={st.TargetVehicle.HasRerouted}, route={st.TargetVehicle.ActiveRouteName}, suspicion={st.SuspicionMeter:F1}.");
            }

            // Continue crowding until suspicion hits alert fail threshold (100) -> Fleeing / Evading + Retryable
            for (int i = 0; i < 45 && !st.IsTargetAlertedEscape; i++)
            {
                PositionPlayer(harness.PlayerRig, st.TargetVehicle.Position - st.TargetVehicle.Forward * 4.0f, 0f);
                Physics.SyncTransforms();
                st.StepSimulation(0.1f);
            }

            var alertedSnap = harness.Orchestrator.GetShadowTrailSnapshot();
            if (!alertedSnap.IsTargetAlertedEscape || alertedSnap.TargetBehavior != ShadowTrailTargetBehavior.Fleeing || !alertedSnap.CanRetryTailing)
            {
                failures.Add($"Expected Fleeing/Evading state on max suspicion: alerted={alertedSnap.IsTargetAlertedEscape}, behavior={alertedSnap.TargetBehavior}, canRetry={alertedSnap.CanRetryTailing}, suspicion={alertedSnap.SuspicionMeter:F1}.");
            }

            // Real R key retry resets suspicion and target route
            yield return TapKey(_testKeyboard, Key.R);
            var afterRetrySnap = harness.Orchestrator.GetShadowTrailSnapshot();
            if (afterRetrySnap.IsTargetAlertedEscape || afterRetrySnap.SuspicionMeter > 0.1f || afterRetrySnap.RetryCount < 1)
            {
                failures.Add($"Real R-key retry did not reset tailing state: alerted={afterRetrySnap.IsTargetAlertedEscape}, suspicion={afterRetrySnap.SuspicionMeter:F1}, retries={afterRetrySnap.RetryCount}.");
            }

            harness.Orchestrator.AbortActiveContract("CleanupAfterTooCloseTest", "st_close_abort_1");
            Assert.IsEmpty(failures, "ShadowTrail_TooCloseSuspicion failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator ShadowTrail_TooFarLostContact_TriggersCountdownAndSupportsRetry()
        {
            var failures = new List<string>();
            yield return LoadNeonDistrictScene();

            var harness = BuildHarness(failures);
            if (harness == null)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            EnsureKeyboard();
            yield return null;

            harness.Orchestrator.AcceptAndSpawnContract(ContractStateMachine.ShadowTrailContractId, AccountType.Bank, "st_far_accept_1");
            var st = harness.Orchestrator.ShadowTrailController;
            st.BeginTailing();

            // Move player far away (> 70m) so LostContactTimer counts up to LoseTargetSeconds (15s)
            PositionPlayer(harness.PlayerRig, new Vector3(72f, 0.12f, 72f), 180f);
            Physics.SyncTransforms();

            bool sawTooFar = false;
            float midTimer = 0f;
            for (int i = 0; i < 40; i++)
            {
                st.StepSimulation(0.5f);
                var snap = harness.Orchestrator.GetShadowTrailSnapshot();
                if (snap.IsTooFarWarning) sawTooFar = true;
                if (i == 5) midTimer = snap.LostContactTimer;
                if (snap.IsTargetLost) break;
            }

            var lostSnap = harness.Orchestrator.GetShadowTrailSnapshot();
            if (!sawTooFar || midTimer <= 0.1f)
            {
                failures.Add($"Expected too-far warning and lost-contact countdown: sawTooFar={sawTooFar}, midTimer={midTimer:F2}.");
            }
            if (!lostSnap.IsTargetLost || !lostSnap.CanRetryTailing)
            {
                failures.Add($"Expected IsTargetLost and CanRetryTailing after exceeding LoseTargetSeconds: lost={lostSnap.IsTargetLost}, timer={lostSnap.LostContactTimer:F1}, dist={lostSnap.DistanceToTargetMeters:F1}.");
            }

            // Retry via real R key
            yield return TapKey(_testKeyboard, Key.R);
            var retriedSnap = harness.Orchestrator.GetShadowTrailSnapshot();
            if (retriedSnap.IsTargetLost || retriedSnap.LostContactTimer > 0.01f || retriedSnap.RetryCount < 1)
            {
                failures.Add($"Retry after lost target failed: lost={retriedSnap.IsTargetLost}, timer={retriedSnap.LostContactTimer:F2}, retries={retriedSnap.RetryCount}.");
            }

            harness.Orchestrator.AbortActiveContract("CleanupAfterTooFarTest", "st_far_abort_1");
            Assert.IsEmpty(failures, "ShadowTrail_TooFarLostContact failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator ShadowTrail_EndToEnd_EmployerAndRivalBranches_VerifyRewardsRepAndTradePrices()
        {
            var failures = new List<string>();
            yield return LoadNeonDistrictScene();

            var harness = BuildHarness(failures);
            if (harness == null)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            EnsureKeyboard();
            yield return null;
            yield return new WaitForFixedUpdate();

            // =========================================================================
            // BRANCH A: Deliver to Employer (street_guild) via real InputSystem [1] + [E]
            // =========================================================================
            long cashBeforeA = harness.Ledger.Cash;
            long dirtyBeforeA = harness.Ledger.Dirty;
            long bankBeforeA = harness.Ledger.Bank;
            int empRepBeforeA = harness.Factions.GetReputation("street_guild");
            int rivalRepBeforeA = harness.Factions.GetReputation("industrial_syndicate");
            double empMultBeforeA = harness.TradePrices.GetEffectiveMultiplier("street_guild");

            var acceptA = harness.Orchestrator.AcceptAndSpawnContract(
                ContractStateMachine.ShadowTrailContractId,
                AccountType.Bank,
                "st_e2e_emp_accept");
            if (!acceptA.Ok)
            {
                failures.Add($"Branch A accept failed: {acceptA.ErrorCode} {acceptA.ErrorMessage}");
            }

            var st = harness.Orchestrator.ShadowTrailController;
            st.BeginTailing();

            // Maintain optimal distance for a few ticks, then arrive at deal site
            for (int i = 0; i < 6; i++)
            {
                PositionPlayer(harness.PlayerRig, st.TargetVehicle.Position - st.TargetVehicle.Forward * 26f, 0f);
                Physics.SyncTransforms();
                st.StepSimulation(0.25f);
            }
            st.ForceArriveAtDealSiteAndStartInvestigation();

            if (st.CurrentStage != ShadowTrailStage.StealthInvestigate)
            {
                failures.Add($"Branch A did not enter StealthInvestigate: got {st.CurrentStage}.");
            }

            // Position player at Stealth Vantage cover spot and complete stealth investigation
            Vector3 vantagePos = st.CoverAndLandmarks.GetLandmarkPosition(WorldLandmarkKind.ShadowTrailStealthVantage, new Vector3(-28f, 0.12f, -22f));
            PositionPlayer(harness.PlayerRig, vantagePos, 270f);
            Physics.SyncTransforms();

            for (int i = 0; i < 20 && st.CurrentStage == ShadowTrailStage.StealthInvestigate; i++)
            {
                st.StepSimulation(0.5f);
            }

            var choiceSnapA = harness.Orchestrator.GetShadowTrailSnapshot();
            if (!choiceSnapA.IsChoicePending || choiceSnapA.Stage != ShadowTrailStage.ChoicePending)
            {
                failures.Add($"Branch A stealth investigation did not reach ChoicePending: stage={choiceSnapA.Stage}, progress={choiceSnapA.InvestigationProgress:F2}, inCover={choiceSnapA.IsInCoverSpot}.");
            }

            // Choose Employer via real Digit1 key
            yield return TapKey(_testKeyboard, Key.Digit1);
            var extractingSnapA = harness.Orchestrator.GetShadowTrailSnapshot();
            if (extractingSnapA.Stage != ShadowTrailStage.Extracting || extractingSnapA.DeliveryChoice != ShadowTrailDeliveryChoice.DeliverToEmployer)
            {
                failures.Add($"Real Digit1 did not select DeliverToEmployer: stage={extractingSnapA.Stage}, choice={extractingSnapA.DeliveryChoice}.");
            }

            // Move to Employer dropoff and press real E key to settle
            PositionPlayer(harness.PlayerRig, extractingSnapA.ObjectivePosition + new Vector3(1.2f, 0.05f, 0f), 0f);
            Physics.SyncTransforms();
            yield return TapKey(_testKeyboard, Key.E);

            long empCleanDelta = harness.Ledger.Cash - cashBeforeA;
            long empDirtyDelta = harness.Ledger.Dirty - dirtyBeforeA;
            int empRepDeltaA = harness.Factions.GetReputation("street_guild") - empRepBeforeA;
            int rivalRepDeltaA = harness.Factions.GetReputation("industrial_syndicate") - rivalRepBeforeA;
            double empMultAfterA = harness.TradePrices.GetEffectiveMultiplier("street_guild");

            if (harness.Orchestrator.HasActiveWorldContract || harness.Ledger.Escrow != 0 || harness.Ledger.Bank != bankBeforeA)
            {
                failures.Add($"Branch A settlement incomplete: active={harness.Orchestrator.HasActiveWorldContract}, escrow={harness.Ledger.Escrow}, bank={harness.Ledger.Bank} (expected {bankBeforeA}).");
            }
            if (empCleanDelta != 6000 || empDirtyDelta != 4000)
            {
                failures.Add($"Branch A reward mismatch: cleanDelta={empCleanDelta} (expected 6000), dirtyDelta={empDirtyDelta} (expected 4000).");
            }
            if (empRepDeltaA <= 0 || rivalRepDeltaA >= 0)
            {
                failures.Add($"Branch A reputation deltas invalid: employer={empRepDeltaA}, rival={rivalRepDeltaA}.");
            }
            if (empMultAfterA >= empMultBeforeA)
            {
                failures.Add($"Branch A employer trade price multiplier should decrease (discount): before={empMultBeforeA:F4}, after={empMultAfterA:F4}.");
            }
            if (st.SpawnedObjectCount != 0)
            {
                failures.Add($"Branch A left spawned ShadowTrail entities: count={st.SpawnedObjectCount}.");
            }

            // =========================================================================
            // BRANCH B: Sell to Rival Faction (industrial_syndicate) via real InputSystem [2] + [E]
            // =========================================================================
            long cashBeforeB = harness.Ledger.Cash;
            long dirtyBeforeB = harness.Ledger.Dirty;
            int empRepBeforeB = harness.Factions.GetReputation("street_guild");
            int rivalRepBeforeB = harness.Factions.GetReputation("industrial_syndicate");
            double rivalMultBeforeB = harness.TradePrices.GetEffectiveMultiplier("industrial_syndicate");

            var acceptB = harness.Orchestrator.AcceptAndSpawnContract(
                ContractStateMachine.ShadowTrailContractId,
                AccountType.Bank,
                "st_e2e_rival_accept");
            if (!acceptB.Ok)
            {
                failures.Add($"Branch B accept failed: {acceptB.ErrorCode} {acceptB.ErrorMessage}");
            }

            st.BeginTailing();
            st.ForceArriveAtDealSiteAndStartInvestigation();

            PositionPlayer(harness.PlayerRig, vantagePos, 270f);
            Physics.SyncTransforms();
            for (int i = 0; i < 20 && st.CurrentStage == ShadowTrailStage.StealthInvestigate; i++)
            {
                st.StepSimulation(0.5f);
            }

            // Choose Rival via real Digit2 key
            yield return TapKey(_testKeyboard, Key.Digit2);
            var extractingSnapB = harness.Orchestrator.GetShadowTrailSnapshot();
            if (extractingSnapB.Stage != ShadowTrailStage.Extracting || extractingSnapB.DeliveryChoice != ShadowTrailDeliveryChoice.SellToRival)
            {
                failures.Add($"Real Digit2 did not select SellToRival: stage={extractingSnapB.Stage}, choice={extractingSnapB.DeliveryChoice}.");
            }

            // Move to Rival dropoff and press real E key to settle
            PositionPlayer(harness.PlayerRig, extractingSnapB.ObjectivePosition + new Vector3(1.2f, 0.05f, 0f), 0f);
            Physics.SyncTransforms();
            yield return TapKey(_testKeyboard, Key.E);

            long rivalCleanDelta = harness.Ledger.Cash - cashBeforeB;
            long rivalDirtyDelta = harness.Ledger.Dirty - dirtyBeforeB;
            int empRepDeltaB = harness.Factions.GetReputation("street_guild") - empRepBeforeB;
            int rivalRepDeltaB = harness.Factions.GetReputation("industrial_syndicate") - rivalRepBeforeB;
            double rivalMultAfterB = harness.TradePrices.GetEffectiveMultiplier("industrial_syndicate");

            if (harness.Orchestrator.HasActiveWorldContract || harness.Ledger.Escrow != 0)
            {
                failures.Add($"Branch B settlement incomplete: active={harness.Orchestrator.HasActiveWorldContract}, escrow={harness.Ledger.Escrow}.");
            }
            if (rivalCleanDelta != 1500 || rivalDirtyDelta != 13500)
            {
                failures.Add($"Branch B reward mismatch: cleanDelta={rivalCleanDelta} (expected 1500), dirtyDelta={rivalDirtyDelta} (expected 13500).");
            }
            if (empRepDeltaB >= 0 || rivalRepDeltaB <= 0)
            {
                failures.Add($"Branch B reputation deltas invalid: employer={empRepDeltaB}, rival={rivalRepDeltaB}.");
            }
            if (rivalMultAfterB >= rivalMultBeforeB)
            {
                failures.Add($"Branch B rival trade price multiplier should decrease (discount): before={rivalMultBeforeB:F4}, after={rivalMultAfterB:F4}.");
            }
            if (rivalDirtyDelta <= empDirtyDelta || empCleanDelta <= rivalCleanDelta)
            {
                failures.Add("Employer and Rival branches did not produce differentiated Clean/Dirty reward profiles.");
            }
            if (st.SpawnedObjectCount != 0)
            {
                failures.Add($"Branch B left spawned ShadowTrail entities: count={st.SpawnedObjectCount}.");
            }

            var conservation = harness.Ledger.VerifyConservation();
            if (!conservation.IsValid)
            {
                failures.Add($"Double-entry ledger conservation violated: discrepancy={conservation.Discrepancy}.");
            }

            Assert.IsEmpty(failures, "ShadowTrail_EndToEnd failures:\n" + string.Join("\n", failures));
        }

        private sealed class TestHarness
        {
            public ThirdPersonPlayerRig PlayerRig;
            public AccountLedger Ledger;
            public FactionReputationService Factions;
            public TradePriceModifierService TradePrices;
            public ContractWorldOrchestrator Orchestrator;
        }

        private TestHarness BuildHarness(List<string> failures)
        {
            var bootstrap = NeonDistrictBootstrap.Instance ?? NeonDistrictBootstrap.TryBootstrapActiveScene();
            if (bootstrap == null || !bootstrap.IsInitialized || bootstrap.PlayerRig == null)
            {
                failures.Add("NeonDistrictBootstrap or PlayerRig failed to initialize.");
                return null;
            }

            string configPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog configCatalog = ExternalConfigCatalog.LoadFromFile(configPath);
            var ledger = new AccountLedger(configCatalog.Data.InitialEconomy, configCatalog);
            var factionService = new FactionReputationService(configCatalog, ledger.EventLog);
            var tradePrices = new TradePriceModifierService(factionService, ledger.EventLog);
            var vehicleRegistry = new VehicleRegistry(configCatalog, ledger, ledger.EventLog, factionService);
            var combatModel = new PlayerCombatModel(configCatalog, ledger, ledger.EventLog, equipDefaultWeapons: true);
            var contractStateMachine = new ContractStateMachine(
                configCatalog,
                ledger,
                factionService,
                vehicleRegistry,
                ledger.EventLog,
                tradePrices);

            _systemsRoot = new GameObject("TestShadowTrailSystems");
            Camera followCam = bootstrap.PlayerRig.FollowCamera ?? Camera.main;

            var combatController = _systemsRoot.AddComponent<WeaponCombatController>();
            combatController.Initialize(combatModel, bootstrap.PlayerRig, bootstrap.Catalog, bootstrap.FocusState, bootstrap.AudioController, followCam);

            var wantedDirector = _systemsRoot.AddComponent<WantedPursuitDirector>();
            wantedDirector.Initialize(combatModel, combatController, bootstrap.PlayerRig, bootstrap.Catalog, bootstrap.AudioController);

            var vehicleMount = _systemsRoot.AddComponent<PlayerVehicleMountController>();
            vehicleMount.Initialize(bootstrap.PlayerRig, vehicleRegistry, spawner: null, bootstrap.FocusState, bootstrap.AudioController, followCam);

            var orchestrator = bootstrap.ContractOrchestrator ?? _systemsRoot.AddComponent<ContractWorldOrchestrator>();
            orchestrator.Initialize(
                contractStateMachine,
                configCatalog,
                combatModel,
                wantedDirector,
                bootstrap.PlayerRig,
                bootstrap.Catalog,
                bootstrap.FocusState,
                bootstrap.AudioController,
                bootstrap.RoadblockDirector,
                vehicleMount);

            bootstrap.FocusState?.CloseAllPanels();

            return new TestHarness
            {
                PlayerRig = bootstrap.PlayerRig,
                Ledger = ledger,
                Factions = factionService,
                TradePrices = tradePrices,
                Orchestrator = orchestrator
            };
        }

        private static IEnumerator LoadNeonDistrictScene()
        {
#if UNITY_EDITOR
            var loadedScene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath,
                new LoadSceneParameters(LoadSceneMode.Single));
            int waitFrames = 0;
            while (!loadedScene.isLoaded && waitFrames < 120)
            {
                waitFrames++;
                yield return null;
            }
            yield return null;
            yield return new WaitForFixedUpdate();
#else
            SceneManager.LoadScene("NeonDistrict", LoadSceneMode.Single);
            yield return null;
            yield return new WaitForFixedUpdate();
#endif
        }

        private void EnsureKeyboard()
        {
            _testKeyboard = Keyboard.current;
            if (_testKeyboard == null)
            {
                _testKeyboard = InputSystem.AddDevice<Keyboard>();
                _createdKeyboard = true;
            }
        }

        private static void PositionPlayer(ThirdPersonPlayerRig rig, Vector3 pos, float yaw)
        {
            var cc = rig.Controller;
            if (cc != null) cc.enabled = false;
            rig.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            if (cc != null) cc.enabled = true;
        }

        private static IEnumerator TapKey(Keyboard kb, Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;

            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
        }
    }
}
