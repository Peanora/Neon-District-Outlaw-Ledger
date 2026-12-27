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
    public class GarageHeistContractPlayModeTests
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
        public IEnumerator ColdStartBootstrap_DisableSceneReloadIdempotent_AssemblesV2SystemsAndRendersReadableFrame()
        {
            var failures = new List<string>();

            yield return LoadNeonDistrictScene();

            var bootstrap = NeonDistrictBootstrap.Instance ?? NeonDistrictBootstrap.TryBootstrapActiveScene();
            if (bootstrap == null || !bootstrap.IsInitialized)
            {
                failures.Add("NeonDistrictBootstrap failed to initialize on cold start.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            // Simulate EnterPlayModeOptions=3 (DisableSceneReload) repeated AfterSceneLoad + InitializeIfNeeded calls
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            bootstrap.InitializeIfNeeded();
            yield return null;

            if (Object.FindObjectsByType<NeonDistrictBootstrap>(FindObjectsSortMode.None).Length != 1)
            {
                failures.Add("Idempotent bootstrap created duplicate NeonDistrictBootstrap instances.");
            }
            if (bootstrap.WeatherController == null)
            {
                failures.Add("NeonDistrictBootstrap did not auto-assemble DynamicWeatherLightingController.");
            }
            if (bootstrap.RoadblockDirector == null)
            {
                failures.Add("NeonDistrictBootstrap did not auto-assemble CityRoadblockDirector.");
            }
            if (bootstrap.ContractOrchestrator == null)
            {
                failures.Add("NeonDistrictBootstrap did not auto-assemble ContractWorldOrchestrator.");
            }

            Camera mainCam = Camera.main;
            if (mainCam == null || !mainCam.enabled)
            {
                failures.Add("Main Camera missing or disabled after cold start.");
            }
            else
            {
                // Synchronous RenderTexture frame readability check (never WaitForEndOfFrame in batchmode)
                CaptureAndCheckNonBlackFrame(mainCam, failures);
            }

            Assert.IsEmpty(failures, "ColdStartBootstrap failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator GarageHeist_FourStagesSuccess_VehicleDestroyedFailure_AndMidMissionAbort_EndToEnd()
        {
            var failures = new List<string>();

            yield return LoadNeonDistrictScene();

            var bootstrap = NeonDistrictBootstrap.Instance ?? NeonDistrictBootstrap.TryBootstrapActiveScene();
            if (bootstrap == null || !bootstrap.IsInitialized || bootstrap.PlayerRig == null)
            {
                failures.Add("NeonDistrictBootstrap or PlayerRig failed to initialize.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            string configPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog configCatalog = ExternalConfigCatalog.LoadFromFile(configPath);
            var ledger = new AccountLedger(configCatalog.Data.InitialEconomy, configCatalog);
            var factionService = new FactionReputationService(configCatalog, ledger.EventLog);
            var vehicleRegistry = new VehicleRegistry(configCatalog, ledger, ledger.EventLog, factionService);
            var combatModel = new PlayerCombatModel(configCatalog, ledger, ledger.EventLog, equipDefaultWeapons: true);
            var contractStateMachine = new ContractStateMachine(configCatalog, ledger, factionService, vehicleRegistry, ledger.EventLog);

            _systemsRoot = new GameObject("TestGarageHeistSystems");
            Camera followCam = bootstrap.PlayerRig.FollowCamera ?? Camera.main;

            var combatController = _systemsRoot.AddComponent<WeaponCombatController>();
            combatController.Initialize(combatModel, bootstrap.PlayerRig, bootstrap.Catalog, bootstrap.FocusState, bootstrap.AudioController, followCam);

            var wantedDirector = _systemsRoot.AddComponent<WantedPursuitDirector>();
            wantedDirector.Initialize(combatModel, combatController, bootstrap.PlayerRig, bootstrap.Catalog, bootstrap.AudioController);

            var roadblockDirector = bootstrap.RoadblockDirector ?? _systemsRoot.AddComponent<CityRoadblockDirector>();
            roadblockDirector.Initialize(bootstrap.Catalog, bootstrap.AudioController, wantedDirector);
            roadblockDirector.ClearRoadblocks();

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
                roadblockDirector,
                vehicleMount);

            EnsureKeyboard();
            yield return null;
            yield return new WaitForFixedUpdate();

            // =========================================================================
            // FLOW A: Full 4-Stage Black-Market Garage Heist Success
            // =========================================================================
            long dirtyBefore = ledger.Dirty;
            long cashBefore = ledger.Cash;
            long bankBefore = ledger.Bank;

            var acceptRes = orchestrator.AcceptAndSpawnContract(
                ContractStateMachine.GarageHeistContractId,
                AccountType.Bank,
                "pm_heist_accept_1");
            if (!acceptRes.Ok || !orchestrator.IsGarageHeistActive || orchestrator.CurrentGarageHeistStage != GarageHeistStage.PowerSabotage)
            {
                failures.Add($"Stage 1 accept failed: ok={acceptRes.Ok}, err={acceptRes.ErrorCode}, stage={orchestrator.CurrentGarageHeistStage}.");
            }
            if (orchestrator.GaragePowerBoxObject == null || orchestrator.GarageRollerDoorObject == null || orchestrator.ActiveGuardCount < 2)
            {
                failures.Add($"Stage 1 entities incomplete: powerBox={orchestrator.GaragePowerBoxObject != null}, rollerDoor={orchestrator.GarageRollerDoorObject != null}, guards={orchestrator.ActiveGuardCount}.");
            }
            if (ledger.Escrow != 2500)
            {
                failures.Add($"Expected Escrow=2500 after accepting garage heist, got {ledger.Escrow}.");
            }

            // Stage 1 -> Stage 2 via real E-key at power box
            if (orchestrator.CurrentObjective != null)
            {
                PositionPlayer(bootstrap.PlayerRig, orchestrator.CurrentObjective.WorldPosition + new Vector3(1.0f, 0.05f, 0f), 270f);
                Physics.SyncTransforms();
                yield return TapKey(_testKeyboard, Key.E);
            }
            if (orchestrator.CurrentGarageHeistStage != GarageHeistStage.BreachRollerDoor)
            {
                failures.Add($"Real E-key at power box did not advance to BreachRollerDoor: got {orchestrator.CurrentGarageHeistStage}.");
            }

            // Stage 2 -> Stage 3 via real E-key at roller door
            if (orchestrator.CurrentObjective != null)
            {
                PositionPlayer(bootstrap.PlayerRig, orchestrator.CurrentObjective.WorldPosition + new Vector3(1.5f, 0.05f, 0f), 270f);
                Physics.SyncTransforms();
                yield return TapKey(_testKeyboard, Key.E);
            }
            yield return WaitFixedFrames(6);

            if (orchestrator.CurrentGarageHeistStage != GarageHeistStage.BreakoutRoadblock)
            {
                failures.Add($"Real E-key at roller door did not advance to BreakoutRoadblock: got {orchestrator.CurrentGarageHeistStage}.");
            }
            if (!orchestrator.IsRollerDoorBreached || orchestrator.RollerDoorBreachFeedbackCount < 1)
            {
                failures.Add($"Roller door breach feedback missing: breached={orchestrator.IsRollerDoorBreached}, count={orchestrator.RollerDoorBreachFeedbackCount}.");
            }
            if (orchestrator.HeistTargetVehicle == null)
            {
                failures.Add("Stage 3 did not spawn HeistTargetVehicle.");
            }
            if (roadblockDirector.ActiveRoadblockCount < 2)
            {
                failures.Add($"Stage 3 did not link CityRoadblockDirector to spawn >=2 roadblocks, got {roadblockDirector.ActiveRoadblockCount}.");
            }
            if (wantedDirector.CurrentWantedLevel < 3)
            {
                failures.Add($"Stage 3 expected wanted level >= 3, got {wantedDirector.CurrentWantedLevel}.");
            }

            // Mount target sports car via real E-key & drive through Roadblock_NorthAvenue with real W + Shift
            if (orchestrator.HeistTargetVehicle != null)
            {
                PositionPlayer(bootstrap.PlayerRig, orchestrator.HeistTargetVehicle.transform.position + new Vector3(2.2f, 0.05f, 0f), 270f);
                Physics.SyncTransforms();
                yield return TapKey(_testKeyboard, Key.E);

                if (!vehicleMount.IsMounted || vehicleMount.CurrentVehicle != orchestrator.HeistTargetVehicle)
                {
                    failures.Add($"Real E-key did not mount HeistTargetVehicle: mounted={vehicleMount.IsMounted}.");
                }

                // Align on North Avenue approaching Roadblock_NorthAvenue (0, 0, 44) and accelerate with real W + LeftShift
                orchestrator.HeistTargetVehicle.TeleportAndReset(new Vector3(0f, 0.06f, 22f), 0f);
                Physics.SyncTransforms();
                yield return HoldKeys(_testKeyboard, new[] { Key.W, Key.LeftShift }, fixedFrames: 75);

                if (!orchestrator.IsHeistRoadblockBreached || roadblockDirector.TotalBreakthroughCount < 1)
                {
                    failures.Add($"Driving HeistTargetVehicle did not breach roadblock: heistBreached={orchestrator.IsHeistRoadblockBreached}, directorCount={roadblockDirector.TotalBreakthroughCount}, speed={orchestrator.HeistTargetVehicle.CurrentSpeedMps:F1}, z={orchestrator.HeistTargetVehicle.transform.position.z:F1}.");
                }
                if (orchestrator.CurrentGarageHeistStage != GarageHeistStage.SafehouseDelivery)
                {
                    failures.Add($"Breaching roadblock did not advance to SafehouseDelivery: got {orchestrator.CurrentGarageHeistStage}.");
                }

                // Stage 4: Drive target vehicle into Safehouse delivery zone -> auto-settles
                if (orchestrator.CurrentObjective != null && orchestrator.HeistTargetVehicle != null)
                {
                    Vector3 delivPos = orchestrator.CurrentObjective.WorldPosition;
                    orchestrator.HeistTargetVehicle.TeleportAndReset(delivPos + new Vector3(0f, 0.06f, 1.0f), 180f);
                    Physics.SyncTransforms();
                    yield return null;
                    yield return new WaitForFixedUpdate();
                }
            }

            if (orchestrator.HasActiveWorldContract || ledger.Escrow != 0)
            {
                failures.Add($"Stage 4 delivery did not auto-settle contract: active={orchestrator.HasActiveWorldContract}, escrow={ledger.Escrow}.");
            }
            if (ledger.Bank != bankBefore || ledger.Dirty <= dirtyBefore || ledger.Cash <= cashBefore)
            {
                failures.Add($"Settlement payout/refund mismatch: bank={ledger.Bank} (expected {bankBefore}), dirty={ledger.Dirty} (before {dirtyBefore}), cash={ledger.Cash} (before {cashBefore}).");
            }
            if (orchestrator.ActiveSpawnedObjectCount != 0 || orchestrator.HeistTargetVehicle != null || vehicleMount.IsMounted)
            {
                failures.Add($"Post-settlement cleanup incomplete: objs={orchestrator.ActiveSpawnedObjectCount}, veh={orchestrator.HeistTargetVehicle != null}, mounted={vehicleMount.IsMounted}.");
            }

            wantedDirector.ForceClearWanted("ResetAfterHeistSuccess");

            // =========================================================================
            // FLOW B: Target Vehicle Destroyed Failure Branch
            // =========================================================================
            var acceptFail = orchestrator.AcceptAndSpawnContract(ContractStateMachine.GarageHeistContractId, AccountType.Bank, "pm_heist_accept_2");
            var execFail = orchestrator.BeginContractExecution(ContractApproach.Stealth, "FailTestPower");
            var breachFail = orchestrator.CompleteExecutionObjectiveAndBeginEscape("FailTestBreach");
            yield return null;

            if (!acceptFail.Ok || !execFail.Ok || !breachFail.Ok || orchestrator.HeistTargetVehicle == null)
            {
                failures.Add($"Flow B setup failed: accept={acceptFail.Ok}, exec={execFail.Ok}, breach={breachFail.Ok}, veh={orchestrator.HeistTargetVehicle != null}.");
            }
            else
            {
                orchestrator.TryMountHeistTargetVehicle();
                orchestrator.HeistTargetVehicle.ApplyImpactDamage(999, "TestFatalCrash");
                yield return null;
                yield return new WaitForFixedUpdate();

                if (orchestrator.HasActiveWorldContract || ledger.Escrow != 0)
                {
                    failures.Add($"Vehicle destroyed did not trigger FailContractVehicleDestroyed: active={orchestrator.HasActiveWorldContract}, escrow={ledger.Escrow}.");
                }
                if (contractStateMachine.History.Count == 0 || contractStateMachine.History[contractStateMachine.History.Count - 1].Stage != ContractStage.Failed)
                {
                    failures.Add("Last contract history entry should be Failed after vehicle destruction.");
                }
                if (orchestrator.ActiveSpawnedObjectCount != 0 || orchestrator.HeistTargetVehicle != null || vehicleMount.IsMounted)
                {
                    failures.Add($"Vehicle destroyed cleanup left remnants: objs={orchestrator.ActiveSpawnedObjectCount}, veh={orchestrator.HeistTargetVehicle != null}, mounted={vehicleMount.IsMounted}.");
                }
            }

            wantedDirector.ForceClearWanted("ResetAfterHeistFail");

            // =========================================================================
            // FLOW C: Mid-Mission Abort & Zero-Remnant Cleanup
            // =========================================================================
            var acceptAbort = orchestrator.AcceptAndSpawnContract(ContractStateMachine.GarageHeistContractId, AccountType.Bank, "pm_heist_accept_3");
            var execAbort = orchestrator.BeginContractExecution(ContractApproach.Assault, "AbortTestAssault");
            yield return null;

            var abortRes = orchestrator.AbortActiveContract("PlayerAbortedGarageHeist", "pm_heist_abort_3");
            if (!acceptAbort.Ok || !execAbort.Ok || !abortRes.Ok)
            {
                failures.Add($"Flow C abort failed: accept={acceptAbort.Ok}, exec={execAbort.Ok}, abort={abortRes.Ok}.");
            }
            if (orchestrator.HasActiveWorldContract || ledger.Escrow != 0 ||
                orchestrator.ActiveSpawnedObjectCount != 0 || orchestrator.ActiveGuardCount != 0 ||
                orchestrator.GaragePowerBoxObject != null || orchestrator.GarageRollerDoorObject != null)
            {
                failures.Add($"Flow C abort left remnants: active={orchestrator.HasActiveWorldContract}, escrow={ledger.Escrow}, objs={orchestrator.ActiveSpawnedObjectCount}, guards={orchestrator.ActiveGuardCount}.");
            }

            var conservation = ledger.VerifyConservation();
            if (!conservation.IsValid)
            {
                failures.Add($"Double-entry ledger conservation violated after Garage Heist flows: discrepancy={conservation.Discrepancy}.");
            }

            Assert.IsEmpty(failures, "GarageHeistContractPlayModeTests failures:\n" + string.Join("\n", failures));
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
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName, LoadSceneMode.Single);
#endif
            yield return null;
            yield return new WaitForFixedUpdate();
        }

        private static void CaptureAndCheckNonBlackFrame(Camera cam, List<string> failures)
        {
            const int width = 256;
            const int height = 144;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            try
            {
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();

                Color32[] pixels = tex.GetPixels32();
                double sumLum = 0.0;
                double sumLumSq = 0.0;
                for (int i = 0; i < pixels.Length; i++)
                {
                    double lum = (0.299 * pixels[i].r + 0.587 * pixels[i].g + 0.114 * pixels[i].b) / 255.0;
                    sumLum += lum;
                    sumLumSq += lum * lum;
                }
                double mean = sumLum / pixels.Length;
                double variance = (sumLumSq / pixels.Length) - (mean * mean);

                if (mean < 0.03 || variance < 0.001)
                {
                    failures.Add($"Cold-start Main Camera frame looks blank/black: meanLum={mean:F4}, variance={variance:F5}.");
                }
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                Object.Destroy(rt);
                Object.Destroy(tex);
            }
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

        private static void PositionPlayer(ThirdPersonPlayerRig playerRig, Vector3 pos, float yawDegrees)
        {
            if (playerRig == null) return;
            bool wasEnabled = playerRig.Controller != null && playerRig.Controller.enabled;
            if (playerRig.Controller != null) playerRig.Controller.enabled = false;
            playerRig.transform.position = pos;
            playerRig.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            if (playerRig.Controller != null) playerRig.Controller.enabled = wasEnabled;
            playerRig.SetCameraAngles(yawDegrees, 10f);
        }

        private static IEnumerator WaitFixedFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator TapKey(Keyboard kb, Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;
            yield return new WaitForFixedUpdate();
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            yield return new WaitForFixedUpdate();
        }

        private static IEnumerator HoldKeys(Keyboard kb, Key[] keys, int fixedFrames)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(keys));
            yield return null;
            for (int i = 0; i < fixedFrames; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            yield return new WaitForFixedUpdate();
        }
    }
}
