using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.AI;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class V23CityEcologyPlayModeTests
    {
        private GameObject _systemsRoot;
        private readonly List<GameObject> _tempObjects = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            for (int i = 0; i < _tempObjects.Count; i++)
            {
                if (_tempObjects[i] != null)
                {
                    Object.Destroy(_tempObjects[i]);
                }
            }
            _tempObjects.Clear();

            if (_systemsRoot != null)
            {
                Object.Destroy(_systemsRoot);
                _systemsRoot = null;
            }
        }

        [UnityTest]
        public IEnumerator PedestrianAndTraffic_BasicFlowAvoidanceAndSwappableMarkers()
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

            _systemsRoot = new GameObject("TestV23Ecology_FlowAvoidance");
            var pedManager = _systemsRoot.AddComponent<CityPedestrianManager>();
            pedManager.Initialize(bootstrap.Catalog, bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null, countOverride: 8);

            var trafficManager = _systemsRoot.AddComponent<CityTrafficManager>();
            trafficManager.Initialize(bootstrap.Catalog, bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null, vehicleCountOverride: 6);

            var roadblockDirector = _systemsRoot.AddComponent<CityRoadblockDirector>();
            roadblockDirector.Initialize(bootstrap.Catalog, bootstrap.AudioController);

            var director = _systemsRoot.AddComponent<CityEcologyDirector>();
            director.Initialize(pedManager, trafficManager, alertService: null, roadblockDirector: roadblockDirector, basePedestrians: 8, baseTraffic: 6);
            director.SetPlayerTransform(bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null);

            yield return WaitFixedFrames(25);

            // 1. Verify pedestrians walk upright with two-tone variants
            if (pedManager.ActivePedestrianCount != 8)
            {
                failures.Add($"Expected 8 active pedestrians, got {pedManager.ActivePedestrianCount}.");
            }

            int walkingPeds = 0;
            int uprightPeds = 0;
            var distinctVariants = new HashSet<int>();
            for (int i = 0; i < pedManager.Agents.Count; i++)
            {
                var p = pedManager.Agents[i];
                if (p.DistanceTraveled > 0.35f) walkingPeds++;
                if (Vector3.Dot(p.Transform.up, Vector3.up) > 0.98f) uprightPeds++;
                distinctVariants.Add(p.VariantIndex);
            }

            if (walkingPeds < 5)
            {
                failures.Add($"Expected >= 5 patrolling pedestrians moving on sidewalks, got {walkingPeds}.");
            }
            if (uprightPeds != pedManager.ActivePedestrianCount)
            {
                failures.Add($"Expected all pedestrians upright, got {uprightPeds}/{pedManager.ActivePedestrianCount}.");
            }
            if (distinctVariants.Count < 2)
            {
                failures.Add($"Expected >= 2 two-tone district pedestrian variants, got {distinctVariants.Count}.");
            }

            // 2. Place a static obstacle ahead of pedestrian 0 to verify obstacle avoidance
            if (pedManager.Agents.Count > 0)
            {
                var ped0 = pedManager.Agents[0];
                int avoidBefore = pedManager.TotalAvoidanceEvents;
                var blocker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                blocker.name = "TestSidewalkObstacle";
                blocker.transform.position = ped0.Transform.position + ped0.MoveDirection * 1.4f + Vector3.up * 0.9f;
                blocker.transform.localScale = new Vector3(1.2f, 1.8f, 1.2f);
                _tempObjects.Add(blocker);
                Physics.SyncTransforms();

                yield return WaitFixedFrames(15);

                if (pedManager.TotalAvoidanceEvents <= avoidBefore)
                {
                    failures.Add($"Expected pedestrian obstacle avoidance event when blocked, before={avoidBefore}, after={pedManager.TotalAvoidanceEvents}.");
                }
            }

            // 3. Verify civilian traffic cruising and IsPlayerSwappable markers
            if (trafficManager.ActiveTrafficCount != 6)
            {
                failures.Add($"Expected 6 active traffic vehicles, got {trafficManager.ActiveTrafficCount}.");
            }
            if (trafficManager.SwappableVehicleCount < 6)
            {
                failures.Add($"Expected all 6 civilian traffic cars to be marked IsPlayerSwappable, got {trafficManager.SwappableVehicleCount}.");
            }

            int movingCars = 0;
            for (int i = 0; i < trafficManager.Agents.Count; i++)
            {
                var car = trafficManager.Agents[i];
                if (car.DistanceTraveled > 1.0f) movingCars++;
                if (car.Marker == null || !car.Marker.IsPlayerSwappable)
                {
                    failures.Add($"Traffic car {car.Root.name} missing TrafficVehicleMarker.IsPlayerSwappable.");
                }
            }
            if (movingCars < 3)
            {
                failures.Add($"Expected >= 3 civilian traffic vehicles cruising, got {movingCars}.");
            }

            if (trafficManager.Agents.Count > 0)
            {
                Vector3 queryPos = trafficManager.Agents[0].Transform.position + Vector3.right * 2f;
                if (!trafficManager.TryFindNearestSwappableVehicle(queryPos, 10f, out var found) || found == null)
                {
                    failures.Add("TryFindNearestSwappableVehicle failed to locate nearby civilian traffic car.");
                }
            }

            // 4. Verify roadblock stop & detour behavior
            roadblockDirector.ApplyAlertLevel(CityAlertLevel.High, 2f, 1.75f);
            Physics.SyncTransforms();
            if (trafficManager.Agents.Count > 0 && roadblockDirector.ActiveRoadblockCount > 0)
            {
                var car0 = trafficManager.Agents[0];
                // Place car0 on northbound lane (x=4, +Z) approaching Roadblock_NorthAvenue at (0, 0, 44)
                car0.LaneIndex = 0;
                car0.LaneStart = new Vector3(4.0f, 0.04f, -76f);
                car0.LaneEnd = new Vector3(4.0f, 0.04f, 76f);
                car0.Direction = Vector3.forward;
                car0.BlockedDuration = 0f;
                car0.DetourCooldown = 0f;
                car0.Transform.SetPositionAndRotation(new Vector3(4.0f, 0.04f, 34f), Quaternion.identity);
                Physics.SyncTransforms();

                int rbYieldBefore = trafficManager.TotalRoadblockYieldEvents;
                int detourBefore = trafficManager.TotalDetourEvents;
                yield return WaitFixedFrames(45);

                if (trafficManager.TotalRoadblockYieldEvents <= rbYieldBefore)
                {
                    failures.Add($"Expected traffic vehicle to yield for Roadblock_NorthAvenue: before={rbYieldBefore}, after={trafficManager.TotalRoadblockYieldEvents}.");
                }
                if (trafficManager.TotalDetourEvents <= detourBefore)
                {
                    failures.Add($"Expected traffic vehicle to detour onto opposite lane after roadblock stop: before={detourBefore}, after={trafficManager.TotalDetourEvents}.");
                }
            }

            Assert.IsEmpty(failures, "PedestrianAndTraffic_BasicFlowAvoidanceAndSwappableMarkers failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator PedestrianPanic_GunshotAndHighSpeedVehicleThreat_FleeAndRecover()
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

            string configPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog configCatalog = ExternalConfigCatalog.LoadFromFile(configPath);
            var combatModel = new PlayerCombatModel(configCatalog, equipDefaultWeapons: true);

            _systemsRoot = new GameObject("TestV23Ecology_PanicAndRecover");
            var pedManager = _systemsRoot.AddComponent<CityPedestrianManager>();
            pedManager.Initialize(bootstrap.Catalog, bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null, countOverride: 8);

            var trafficManager = _systemsRoot.AddComponent<CityTrafficManager>();
            trafficManager.Initialize(bootstrap.Catalog, bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null, vehicleCountOverride: 4);

            var weaponCombat = _systemsRoot.AddComponent<WeaponCombatController>();
            weaponCombat.Initialize(
                combatModel,
                bootstrap.PlayerRig,
                bootstrap.Catalog,
                bootstrap.FocusState,
                bootstrap.AudioController,
                bootstrap.PlayerRig != null ? bootstrap.PlayerRig.FollowCamera : Camera.main);

            var director = _systemsRoot.AddComponent<CityEcologyDirector>();
            director.Initialize(pedManager, trafficManager, basePedestrians: 8, baseTraffic: 4);
            director.SetPlayerTransform(bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null);
            director.BindWeaponCombat(weaponCombat);

            yield return WaitFixedFrames(10);

            if (pedManager.Agents.Count < 2)
            {
                failures.Add($"Expected >= 2 pedestrians for panic test, got {pedManager.Agents.Count}.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            // 1. Gunshot threat via WeaponCombatController -> CityEcologyDirector -> CityPedestrianManager
            var ped0 = pedManager.Agents[0];
            Vector3 fleeAxis = ped0.MoveDirection;
            fleeAxis.y = 0f;
            if (fleeAxis.sqrMagnitude < 0.01f)
            {
                fleeAxis = ped0.WaypointB - ped0.WaypointA;
                fleeAxis.y = 0f;
            }
            fleeAxis = fleeAxis.sqrMagnitude > 0.01f ? fleeAxis.normalized : Vector3.forward;
            Vector3 shotOrigin = ped0.Transform.position - fleeAxis * 3.5f;
            PositionPlayer(bootstrap.PlayerRig, shotOrigin);
            Physics.SyncTransforms();

            float distBeforeShot = HorizontalDistance(ped0.Transform.position, shotOrigin);
            var fireRes = weaponCombat.TryFire(Vector3.forward);
            if (!fireRes.Fired)
            {
                failures.Add($"WeaponCombatController.TryFire failed: {fireRes.ErrorCode}");
            }

            yield return WaitFixedFrames(3);

            if (director.GunshotThreatBroadcasts < 1)
            {
                failures.Add($"Expected CityEcologyDirector.GunshotThreatBroadcasts >= 1 after weapon fire, got {director.GunshotThreatBroadcasts}.");
            }
            if (ped0.State != PedestrianBehaviorState.Fleeing)
            {
                failures.Add($"Expected pedestrian 0 to enter Fleeing state on gunshot, got {ped0.State}.");
            }
            if (pedManager.TotalPanicEvents < 1)
            {
                failures.Add($"Expected TotalPanicEvents >= 1, got {pedManager.TotalPanicEvents}.");
            }

            yield return WaitFixedFrames(35);

            float distAfterFlee = HorizontalDistance(ped0.Transform.position, shotOrigin);
            if (distAfterFlee <= distBeforeShot + 1.5f)
            {
                failures.Add($"Expected fleeing pedestrian to move away from gunshot: before={distBeforeShot:F2}m, after={distAfterFlee:F2}m.");
            }
            if (ped0.State == PedestrianBehaviorState.Fleeing && ped0.RunWeight < 0.9f)
            {
                failures.Add($"Expected fleeing pedestrian RunWeight >= 0.9, got {ped0.RunWeight:F2}.");
            }

            // 2. High-speed vehicle ramming threat on another patrolling pedestrian
            PedestrianAgent ped1 = null;
            for (int i = 1; i < pedManager.Agents.Count; i++)
            {
                if (pedManager.Agents[i].State == PedestrianBehaviorState.Patrol)
                {
                    ped1 = pedManager.Agents[i];
                    break;
                }
            }

            if (ped1 != null)
            {
                Vector3 carThreatPos = ped1.Transform.position + new Vector3(0f, 0f, -4.0f);
                int affected = director.BroadcastVehicleThreat(carThreatPos, Vector3.forward * 18f, 15f, "HighSpeedVehicleApproach");
                yield return WaitFixedFrames(4);

                if (affected < 1 || director.VehicleThreatBroadcasts < 1)
                {
                    failures.Add($"Expected BroadcastVehicleThreat to affect >= 1 pedestrian: affected={affected}, broadcasts={director.VehicleThreatBroadcasts}.");
                }
                if (ped1.State != PedestrianBehaviorState.Fleeing)
                {
                    failures.Add($"Expected pedestrian 1 to enter Fleeing state on vehicle threat, got {ped1.State}.");
                }
            }
            else
            {
                failures.Add("Could not find a second patrolling pedestrian for vehicle threat test.");
            }

            // 3. Recovery to Patrol once threat clears & safe distance reached
            ped0.FleeTimer = 0.05f;
            ped0.SafeFleeDistance = 2.0f;
            yield return WaitFixedFrames(10);

            if (ped0.State != PedestrianBehaviorState.Patrol)
            {
                failures.Add($"Expected fleeing pedestrian 0 to recover to Patrol after safe distance & timer expiry, got {ped0.State}.");
            }
            if (pedManager.TotalRecoveryEvents < 1)
            {
                failures.Add($"Expected TotalRecoveryEvents >= 1 after recovery, got {pedManager.TotalRecoveryEvents}.");
            }

            Assert.IsEmpty(failures, "PedestrianPanic_GunshotAndHighSpeedVehicleThreat_FleeAndRecover failures:\n" + string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator CityAlertLevelLinkage_AdjustsPedestrianTrafficAndPatrolFrequency()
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

            string configPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog configCatalog = ExternalConfigCatalog.LoadFromFile(configPath);
            var alertService = new CityAlertService(configCatalog);

            _systemsRoot = new GameObject("TestV23Ecology_AlertLinkage");
            var pedManager = _systemsRoot.AddComponent<CityPedestrianManager>();
            pedManager.Initialize(bootstrap.Catalog, bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null, countOverride: 8);

            var trafficManager = _systemsRoot.AddComponent<CityTrafficManager>();
            trafficManager.Initialize(bootstrap.Catalog, bootstrap.PlayerRig != null ? bootstrap.PlayerRig.transform : null, vehicleCountOverride: 6);

            var director = _systemsRoot.AddComponent<CityEcologyDirector>();
            director.Initialize(pedManager, trafficManager, alertService: alertService, basePedestrians: 8, baseTraffic: 6);

            yield return WaitFixedFrames(5);

            // 1. Low alert baseline
            int lowPeds = pedManager.ActivePedestrianCount;
            int lowTraffic = trafficManager.ActiveTrafficCount;
            float lowPatrol = director.PatrolFrequencyMultiplier;

            if (lowPeds != 8 || lowTraffic != 6 || Mathf.Abs(lowPatrol - 1.0f) > 0.05f)
            {
                failures.Add($"Low alert baseline mismatch: peds={lowPeds} (exp 8), traffic={lowTraffic} (exp 6), patrol={lowPatrol:F2} (exp 1.0).");
            }

            // 2. Escalate to High alert
            alertService.RecordCrimeEvent(crimeWeight: 3, currentWantedLevel: 3, idempotencyKey: "test_high_alert");
            director.SyncFromAlertService(immediate: false);
            yield return WaitFixedFrames(25);

            int highPeds = pedManager.ActivePedestrianCount;
            int highTraffic = trafficManager.ActiveTrafficCount;
            float highPatrol = director.PatrolFrequencyMultiplier;

            if (director.CurrentAlertLevel < CityAlertLevel.High)
            {
                failures.Add($"Expected alert level >= High after crime escalation, got {director.CurrentAlertLevel}.");
            }
            if (!(highPeds < lowPeds))
            {
                failures.Add($"Expected pedestrian count to drop under High alert: low={lowPeds}, high={highPeds}.");
            }
            if (!(highTraffic < lowTraffic))
            {
                failures.Add($"Expected traffic count to drop under High alert: low={lowTraffic}, high={highTraffic}.");
            }
            if (!(highPatrol > lowPatrol + 0.3f))
            {
                failures.Add($"Expected patrol frequency multiplier to increase under High alert: low={lowPatrol:F2}, high={highPatrol:F2}.");
            }

            // 3. Escalate to Lockdown
            alertService.RecordCrimeEvent(crimeWeight: 5, currentWantedLevel: 5, idempotencyKey: "test_lockdown");
            director.SyncFromAlertService(immediate: false);
            yield return WaitFixedFrames(25);

            int lockdownPeds = pedManager.ActivePedestrianCount;
            int lockdownTraffic = trafficManager.ActiveTrafficCount;
            float lockdownPatrol = director.PatrolFrequencyMultiplier;

            if (director.CurrentAlertLevel != CityAlertLevel.Lockdown)
            {
                failures.Add($"Expected Lockdown alert level, got {director.CurrentAlertLevel}.");
            }
            if (!(lockdownPeds <= highPeds && lockdownPeds <= 2))
            {
                failures.Add($"Expected pedestrian count <= 2 under Lockdown, got {lockdownPeds} (high was {highPeds}).");
            }
            if (!(lockdownTraffic <= highTraffic && lockdownTraffic <= 2))
            {
                failures.Add($"Expected traffic count <= 2 under Lockdown, got {lockdownTraffic} (high was {highTraffic}).");
            }
            if (!(lockdownPatrol >= 2.0f))
            {
                failures.Add($"Expected patrol frequency >= 2.0 under Lockdown, got {lockdownPatrol:F2}.");
            }
            if (pedManager.PooledPedestrianCount < 1 || trafficManager.PooledTrafficCount < 1)
            {
                failures.Add($"Expected object pooling during Lockdown reduction: pedPool={pedManager.PooledPedestrianCount}, trafficPool={trafficManager.PooledTrafficCount}.");
            }

            // 4. Restore back to Low alert and verify smooth pool reactivation
            alertService.RestoreState(new CityAlertState { Level = CityAlertLevel.Low });
            director.SyncFromAlertService(immediate: false);
            yield return WaitFixedFrames(10);

            if (pedManager.ActivePedestrianCount != lowPeds || trafficManager.ActiveTrafficCount != lowTraffic)
            {
                failures.Add($"Expected pool reactivation back to Low baseline ({lowPeds}/{lowTraffic}), got {pedManager.ActivePedestrianCount}/{trafficManager.ActiveTrafficCount}.");
            }

            Assert.IsEmpty(failures, "CityAlertLevelLinkage_AdjustsPedestrianTrafficAndPatrolFrequency failures:\n" + string.Join("\n", failures));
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

        private static void PositionPlayer(ThirdPersonPlayerRig playerRig, Vector3 pos)
        {
            if (playerRig == null) return;
            bool wasEnabled = playerRig.Controller != null && playerRig.Controller.enabled;
            if (playerRig.Controller != null) playerRig.Controller.enabled = false;
            playerRig.transform.position = pos;
            if (playerRig.Controller != null) playerRig.Controller.enabled = wasEnabled;
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            return Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
        }

        private static IEnumerator WaitFixedFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }
    }
}
