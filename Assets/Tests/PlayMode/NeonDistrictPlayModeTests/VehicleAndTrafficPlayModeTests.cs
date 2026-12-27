using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.Gameplay.AI;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class VehicleAndTrafficPlayModeTests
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
        public IEnumerator VehiclesMountDriveDamageRejectAndUrbanAiEcosystem_EndToEnd()
        {
            var failures = new List<string>();

            // 1. Load NeonDistrict.unity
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

            var bootstrap = NeonDistrictBootstrap.Instance ?? NeonDistrictBootstrap.TryBootstrapActiveScene();
            if (bootstrap == null || !bootstrap.IsInitialized)
            {
                failures.Add("NeonDistrictBootstrap failed to initialize.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            // 2. Load external config & initialize VehicleRegistry with all 3 realistic vehicle classes
            string configPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog configCatalog = ExternalConfigCatalog.LoadFromFile(configPath);
            var ledger = new AccountLedger(configCatalog.Data.InitialEconomy, configCatalog);
            var registry = new VehicleRegistry(configCatalog, ledger);

            registry.RegisterOwnedVehicle("veh_sedan_01", VehicleState.GarageParked);
            registry.RegisterOwnedVehicle("veh_sports_01", VehicleState.GarageParked);
            registry.RegisterOwnedVehicle("veh_police_01", VehicleState.GarageParked);

            _systemsRoot = new GameObject("TestVehicleAndAiSystems");
            var spawner = _systemsRoot.AddComponent<VehicleWorldSpawner>();
            spawner.Initialize(registry, configCatalog, bootstrap.Catalog, bootstrap.AudioController);

            var mountController = _systemsRoot.AddComponent<PlayerVehicleMountController>();
            mountController.Initialize(
                bootstrap.PlayerRig,
                registry,
                spawner,
                bootstrap.FocusState,
                bootstrap.AudioController,
                bootstrap.PlayerRig != null ? bootstrap.PlayerRig.FollowCamera : Camera.main);

            var trafficManager = _systemsRoot.AddComponent<CityTrafficManager>();
            trafficManager.Initialize(bootstrap.Catalog, bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null, vehicleCountOverride: 6);

            var pedestrianManager = _systemsRoot.AddComponent<CityPedestrianManager>();
            pedestrianManager.Initialize(bootstrap.Catalog, bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null, countOverride: 8);

            yield return null;
            yield return new WaitForFixedUpdate();

            // 3. Verify VehicleWorldSpawner single-instance guarantee & differentiated 3-class specs
            if (spawner.ActiveVehicleCount != 3)
            {
                failures.Add($"Expected 3 spawned vehicles in showroom, got {spawner.ActiveVehicleCount}.");
            }
            if (!spawner.VerifyUniqueInstances())
            {
                failures.Add("VehicleWorldSpawner.VerifyUniqueInstances() failed.");
            }
            if (spawner.TrySpawnOwnedVehicle("veh_sedan_01", Vector3.zero, 0f, out _))
            {
                failures.Add("Duplicate spawn for veh_sedan_01 should have been blocked.");
            }

            if (!spawner.TryGetSpawnedVehicle("veh_sedan_01", out var sedan) ||
                !spawner.TryGetSpawnedVehicle("veh_sports_01", out var sports) ||
                !spawner.TryGetSpawnedVehicle("veh_police_01", out var police))
            {
                failures.Add("Missing one or more of the 3 required vehicle classes (sedan, sports, police).");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            if (!(sports.TopSpeed > police.TopSpeed && police.TopSpeed > sedan.TopSpeed))
            {
                failures.Add($"Expected differentiated TopSpeed (Sports > Police > Sedan), got Sports={sports.TopSpeed}, Police={police.TopSpeed}, Sedan={sedan.TopSpeed}.");
            }
            if (!(police.MaxDurability > sedan.MaxDurability && sedan.MaxDurability > sports.MaxDurability))
            {
                failures.Add($"Expected differentiated MaxDurability (Police > Sedan > Sports), got Police={police.MaxDurability}, Sedan={sedan.MaxDurability}, Sports={sports.MaxDurability}.");
            }
            if (sedan.GetComponentsInChildren<Renderer>().Length == 0 ||
                sports.GetComponentsInChildren<Renderer>().Length == 0 ||
                police.GetComponentsInChildren<Renderer>().Length == 0)
            {
                failures.Add("One or more vehicles missing realistic mesh renderers.");
            }

            // Ensure Keyboard device for real InputSystem chain
            _testKeyboard = Keyboard.current;
            if (_testKeyboard == null)
            {
                _testKeyboard = InputSystem.AddDevice<Keyboard>();
                _createdKeyboard = true;
            }

            // 4. Deploy sedan onto open avenue & mount via real InputSystem E key
            Vector3 avenueStart = new Vector3(4.0f, 0.06f, -36f);
            sedan.TeleportAndReset(avenueStart, 0f);
            PositionPlayerNear(bootstrap.PlayerRig, avenueStart + new Vector3(-2.4f, 0.05f, 0f));
            Physics.SyncTransforms();
            yield return null;
            yield return new WaitForFixedUpdate();

            yield return TapKey(_testKeyboard, Key.E);

            if (!mountController.IsMounted || mountController.CurrentVehicle != sedan)
            {
                failures.Add($"Real E-key mount failed: IsMounted={mountController.IsMounted}, CurrentVehicle={mountController.CurrentVehicle?.VehicleId ?? "null"}, Rejected={mountController.LastMountRejected} ({mountController.LastRejectionReason})");
            }
            if (mountController.ActiveInputOwner != InputOwnerMode.VehicleDriver)
            {
                failures.Add($"Expected ActiveInputOwner=VehicleDriver after mount, got {mountController.ActiveInputOwner}.");
            }
            if (!mountController.IsDashboardVisible)
            {
                failures.Add("Expected driving dashboard to be visible while mounted.");
            }
            if (bootstrap.PlayerRig.CharacterVisualRoot != null && bootstrap.PlayerRig.CharacterVisualRoot.gameObject.activeSelf)
            {
                failures.Add("Player character visual should be hidden while driving.");
            }
            if (!registry.TryGetVehicle("veh_sedan_01", out var sedanRec) || sedanRec.State != VehicleState.StreetInUse)
            {
                failures.Add($"Expected veh_sedan_01 state StreetInUse after mount, got {sedanRec?.State.ToString() ?? "missing"}.");
            }

            // 5. Drive forward with real W + LeftShift (Nitro) -> displacement + nitro drain
            Vector3 driveStartPos = sedan.transform.position;
            float nitroBefore = sedan.NitroCurrent;
            yield return HoldKeysFixedFrames(_testKeyboard, new[] { Key.W, Key.LeftShift }, 35);

            float drivenDist = Vector3.Distance(
                new Vector3(driveStartPos.x, 0f, driveStartPos.z),
                new Vector3(sedan.transform.position.x, 0f, sedan.transform.position.z));
            if (drivenDist < 2.0f)
            {
                failures.Add($"Real W+LeftShift driving produced insufficient displacement: {drivenDist:F2}m (start={driveStartPos}, end={sedan.transform.position}).");
            }
            if (sedan.NitroCurrent >= nitroBefore - 0.5f || sedan.NitroFeedbackCount < 1)
            {
                failures.Add($"Nitro did not activate/consume under LeftShift: before={nitroBefore:F1}, after={sedan.NitroCurrent:F1}, feedback={sedan.NitroFeedbackCount}.");
            }

            // 6. Handbrake drift with real W + D + Space -> heading yaw change + drift feedback
            float yawBefore = sedan.transform.eulerAngles.y;
            yield return HoldKeysFixedFrames(_testKeyboard, new[] { Key.W, Key.D, Key.Space }, 22);
            float yawDelta = Mathf.Abs(Mathf.DeltaAngle(yawBefore, sedan.transform.eulerAngles.y));
            if (yawDelta < 4.0f || sedan.DriftFeedbackCount < 1)
            {
                failures.Add($"Handbrake drift did not steer/trigger feedback: yawDelta={yawDelta:F2}deg, driftFeedback={sedan.DriftFeedbackCount}.");
            }

            // 7. Dismount via real InputSystem E key (wait past toggle cooldown)
            yield return WaitFixedFrames(18);
            yield return TapKey(_testKeyboard, Key.E);

            if (mountController.IsMounted || mountController.ActiveInputOwner != InputOwnerMode.PlayerOnFoot)
            {
                failures.Add($"Real E-key dismount failed: IsMounted={mountController.IsMounted}, Owner={mountController.ActiveInputOwner}.");
            }
            if (mountController.IsDashboardVisible)
            {
                failures.Add("Dashboard should hide after dismount.");
            }
            if (bootstrap.PlayerRig.CharacterVisualRoot != null && !bootstrap.PlayerRig.CharacterVisualRoot.gameObject.activeSelf)
            {
                failures.Add("Player character visual should be visible again after dismount.");
            }

            // 8. Damage vehicle to 0 durability -> DamagedNeedsRepair -> real E key MUST reject entry
            sedan.ApplyImpactDamage(sedan.MaxDurability + 10, "TestFatalCrash");
            spawner.SyncWithRegistry();
            if (sedan.CurrentState != VehicleState.DamagedNeedsRepair || sedan.CanBeDriven)
            {
                failures.Add($"Expected DamagedNeedsRepair & non-drivable after fatal damage, got state={sedan.CurrentState}, canDrive={sedan.CanBeDriven}.");
            }

            PositionPlayerNear(bootstrap.PlayerRig, sedan.transform.position + new Vector3(-2.3f, 0.05f, 0f));
            yield return WaitFixedFrames(18);
            yield return TapKey(_testKeyboard, Key.E);

            if (mountController.IsMounted || !mountController.LastMountRejected || string.IsNullOrEmpty(mountController.LastRejectionReason))
            {
                failures.Add($"Damaged vehicle mount should be rejected with reason: IsMounted={mountController.IsMounted}, Rejected={mountController.LastMountRejected}, Reason='{mountController.LastRejectionReason}'.");
            }

            // 9. Impound sports car -> PoliceImpounded -> real E key MUST reject entry
            registry.ImpoundVehicle("veh_sports_01", "TestPoliceImpound");
            spawner.SyncWithRegistry();
            if (sports.CurrentState != VehicleState.PoliceImpounded || sports.CanBeDriven)
            {
                failures.Add($"Expected PoliceImpounded & non-drivable, got state={sports.CurrentState}, canDrive={sports.CanBeDriven}.");
            }

            PositionPlayerNear(bootstrap.PlayerRig, sports.transform.position + new Vector3(0f, 0.05f, 2.5f));
            yield return WaitFixedFrames(18);
            yield return TapKey(_testKeyboard, Key.E);

            if (mountController.IsMounted || !mountController.LastMountRejected || string.IsNullOrEmpty(mountController.LastRejectionReason))
            {
                failures.Add($"Impounded vehicle mount should be rejected with reason: IsMounted={mountController.IsMounted}, Rejected={mountController.LastMountRejected}, Reason='{mountController.LastRejectionReason}'.");
            }

            // 10. Verify CityTrafficManager & CityPedestrianManager cruising & avoidance
            yield return WaitFixedFrames(25);

            if (trafficManager.ActiveTrafficCount < 4)
            {
                failures.Add($"Expected >= 4 AI traffic vehicles, got {trafficManager.ActiveTrafficCount}.");
            }
            else
            {
                int movingCars = 0;
                for (int i = 0; i < trafficManager.Agents.Count; i++)
                {
                    if (trafficManager.Agents[i].DistanceTraveled > 1.0f) movingCars++;
                }
                if (movingCars < 2)
                {
                    failures.Add($"Expected >= 2 AI traffic cars cruising along avenues, got {movingCars}.");
                }

                // Place player directly in front of first traffic car to verify yielding/avoidance
                var targetCar = trafficManager.Agents[0];
                PositionPlayerNear(bootstrap.PlayerRig, targetCar.Transform.position + targetCar.Direction * 4.0f);
                Physics.SyncTransforms();
                yield return WaitFixedFrames(12);
                if (!targetCar.IsYielding && trafficManager.TotalYieldEvents < 1)
                {
                    failures.Add($"Expected AI traffic car to yield for player ahead: isYielding={targetCar.IsYielding}, speed={targetCar.CurrentSpeed:F2}, yieldEvents={trafficManager.TotalYieldEvents}.");
                }
            }

            if (pedestrianManager.ActivePedestrianCount < 6)
            {
                failures.Add($"Expected >= 6 street pedestrians, got {pedestrianManager.ActivePedestrianCount}.");
            }
            else
            {
                int walkingPeds = 0;
                int uprightPeds = 0;
                for (int i = 0; i < pedestrianManager.Agents.Count; i++)
                {
                    var p = pedestrianManager.Agents[i];
                    if (p.DistanceTraveled > 0.35f) walkingPeds++;
                    if (Vector3.Dot(p.Transform.up, Vector3.up) > 0.98f) uprightPeds++;
                }
                if (walkingPeds < 4)
                {
                    failures.Add($"Expected >= 4 pedestrians walking on sidewalks, got {walkingPeds}.");
                }
                if (uprightPeds != pedestrianManager.ActivePedestrianCount)
                {
                    failures.Add($"Not all pedestrians are upright: {uprightPeds}/{pedestrianManager.ActivePedestrianCount}.");
                }
            }

            if (!spawner.VerifyUniqueInstances() || !registry.VerifyCompliance())
            {
                failures.Add($"Final invariant check failed: uniqueInstances={spawner.VerifyUniqueInstances()}, registryCompliance={registry.VerifyCompliance()}.");
            }

            Assert.IsEmpty(failures, "VehicleAndTrafficPlayModeTests failures:\n" + string.Join("\n", failures));
        }

        private static void PositionPlayerNear(ThirdPersonPlayerRig playerRig, Vector3 pos)
        {
            if (playerRig == null) return;
            bool wasEnabled = playerRig.Controller != null && playerRig.Controller.enabled;
            if (playerRig.Controller != null) playerRig.Controller.enabled = false;
            playerRig.transform.position = pos;
            if (playerRig.Controller != null) playerRig.Controller.enabled = wasEnabled;
        }

        private static IEnumerator WaitFixedFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator HoldKeysFixedFrames(Keyboard kb, Key[] keys, int fixedFrames)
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

        private static IEnumerator TapKey(Keyboard kb, Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;
            yield return new WaitForFixedUpdate();
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            yield return new WaitForFixedUpdate();
        }
    }
}
