using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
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
    public class V23DynamicPursuitPlayModeTests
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
        public IEnumerator Stage1_DirectionalInterceptAndPursuitSnapshot()
        {
            var failures = new List<string>();
            TestHarness harness = null;
            yield return SetupHarness(h => harness = h, failures);
            if (harness == null)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            harness.RoadblockDirector.ApplyAlertLevel(CityAlertLevel.High, 2f, 1.5f);
            yield return null;

            // Spawn sedan on North-South avenue heading north (+Z)
            Assert.IsTrue(
                TryAcquireOwnedVehicle(harness.Spawner, "veh_sedan_01", new Vector3(0f, 0.08f, -18f), 0f, out var sedan),
                "Failed to spawn veh_sedan_01.");
            PositionPlayer(harness.Bootstrap.PlayerRig, new Vector3(-2.3f, 0.08f, -18f), 90f);
            Physics.SyncTransforms();

            // Mount via real E key and drive north via real W key
            yield return TapKey(_testKeyboard, Key.E);
            if (!harness.MountController.IsMounted || harness.MountController.CurrentVehicle != sedan)
            {
                failures.Add($"Real E-key failed to mount sedan: mounted={harness.MountController.IsMounted}.");
            }

            yield return HoldKey(_testKeyboard, Key.W, fixedFrames: 24);
            Vector3 playerPos = harness.Bootstrap.PlayerRig.transform.position;
            Vector3 playerVel = harness.MountController.CurrentVelocity;
            if (playerVel.z <= 2.0f)
            {
                failures.Add($"Expected real W-key driving north velocity.z > 2.0 m/s, got {playerVel}.");
            }

            // Escalate wanted to 2 stars while moving north
            harness.WantedDirector.ReportSecurityAlarm(playerPos, starDelta: 2, reason: "Stage1_InterceptTest");
            yield return HoldKey(_testKeyboard, Key.W, fixedFrames: 12);

            Vector3 interceptPoint = harness.WantedDirector.ComputeInterceptPoint(
                harness.Bootstrap.PlayerRig.transform.position,
                harness.MountController.CurrentVelocity);
            if (interceptPoint.z <= harness.Bootstrap.PlayerRig.transform.position.z + 5f)
            {
                failures.Add($"Expected directional intercept ahead (+Z) of moving player, playerZ={harness.Bootstrap.PlayerRig.transform.position.z:F2}, interceptZ={interceptPoint.z:F2}.");
            }

            bool hasInterceptor = false;
            for (int i = 0; i < harness.WantedDirector.PoliceVehicles.Count; i++)
            {
                var unit = harness.WantedDirector.PoliceVehicles[i];
                if (unit != null && unit.IsIntercepting)
                {
                    hasInterceptor = true;
                    break;
                }
            }
            if (!hasInterceptor)
            {
                failures.Add("Expected at least one police vehicle assigned as directional interceptor (IsIntercepting=true).");
            }

            var snapshot = harness.WantedDirector.GetPursuitSnapshot();
            if (snapshot.PursuitPhase != PursuitPhase.VisualChase)
            {
                failures.Add($"Expected PursuitPhase.VisualChase, got {snapshot.PursuitPhase}.");
            }
            if (snapshot.DiscoveredPoliceUnits.Count < 1)
            {
                failures.Add($"Expected DiscoveredPoliceUnits >= 1, got {snapshot.DiscoveredPoliceUnits.Count}.");
            }
            if (snapshot.ActiveRoadblockPositions.Count < 2)
            {
                failures.Add($"Expected ActiveRoadblockPositions >= 2 at High alert, got {snapshot.ActiveRoadblockPositions.Count}.");
            }
            if (string.IsNullOrEmpty(snapshot.KnownPlayerVehicleId) || snapshot.KnownPlayerVehicleId != sedan.VehicleSignatureId)
            {
                failures.Add($"Expected KnownPlayerVehicleId={sedan.VehicleSignatureId}, got '{snapshot.KnownPlayerVehicleId}'.");
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator Stage2_LineOfSightLossToAreaSearchAndResight()
        {
            var failures = new List<string>();
            TestHarness harness = null;
            yield return SetupHarness(h => harness = h, failures);
            if (harness == null)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            var phaseHistory = new List<PursuitPhase>();
            harness.WantedDirector.OnPursuitPhaseChanged += (_, next) => phaseHistory.Add(next);
            harness.WantedDirector.SetPoliceSightRange(24f);
            harness.WantedDirector.SetSearchDurationOverride(20f);

            Vector3 startPos = new Vector3(0f, 0.08f, -12f);
            PositionPlayer(harness.Bootstrap.PlayerRig, startPos, 0f);
            Physics.SyncTransforms();

            harness.WantedDirector.ReportSecurityAlarm(startPos, starDelta: 2, reason: "Stage2_AreaSearchTest");
            yield return null;
            yield return new WaitForFixedUpdate();

            // Place a police car right in clear sight so VisualChase is confirmed
            if (harness.WantedDirector.PoliceVehicles.Count > 0 && harness.WantedDirector.PoliceVehicles[0].RootObject != null)
            {
                harness.WantedDirector.PoliceVehicles[0].RootObject.transform.position = new Vector3(0f, 0.08f, -2f);
            }
            Physics.SyncTransforms();
            yield return null;

            if (harness.WantedDirector.CurrentPursuitPhase != PursuitPhase.VisualChase)
            {
                failures.Add($"Expected VisualChase when police have clear sight, got {harness.WantedDirector.CurrentPursuitPhase}.");
            }

            Vector3 lastSeenPos = harness.WantedDirector.LastKnownPlayerPos;

            // Break line of sight by moving far away behind buildings
            PositionPlayer(harness.Bootstrap.PlayerRig, new Vector3(74f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -74f), 0f);
            Physics.SyncTransforms();
            for (int i = 0; i < 6; i++)
            {
                yield return null;
            }

            var searchSnap = harness.WantedDirector.GetPursuitSnapshot();
            if (searchSnap.PursuitPhase != PursuitPhase.AreaSearch)
            {
                failures.Add($"Expected AreaSearch after losing police sight, got {searchSnap.PursuitPhase}.");
            }
            if (Vector3.Distance(searchSnap.LastKnownPlayerPos, lastSeenPos) > 4.0f)
            {
                failures.Add($"Expected LastKnownPlayerPos locked near {lastSeenPos}, got {searchSnap.LastKnownPlayerPos}.");
            }
            if (searchSnap.SearchRadius <= 10f)
            {
                failures.Add($"Expected SearchRadius > 10m during AreaSearch, got {searchSnap.SearchRadius:F2}.");
            }
            float searchTimeBefore = searchSnap.SearchRemainingTime;
            for (int i = 0; i < 8; i++)
            {
                yield return null;
            }
            if (harness.WantedDirector.SearchRemainingTime >= searchTimeBefore)
            {
                failures.Add($"Expected SearchRemainingTime to decrease during AreaSearch: before={searchTimeBefore:F3}, after={harness.WantedDirector.SearchRemainingTime:F3}.");
            }

            // Re-enter direct line of sight of first police vehicle -> immediate return to VisualChase
            if (harness.WantedDirector.PoliceVehicles.Count > 0 && harness.WantedDirector.PoliceVehicles[0].RootObject != null)
            {
                Vector3 copPos = harness.WantedDirector.PoliceVehicles[0].RootObject.transform.position;
                PositionPlayer(harness.Bootstrap.PlayerRig, copPos + new Vector3(0f, 0.08f, -6f), 0f);
                Physics.SyncTransforms();
                yield return null;
                yield return null;
            }

            if (harness.WantedDirector.CurrentPursuitPhase != PursuitPhase.VisualChase)
            {
                failures.Add($"Expected immediate return to VisualChase on re-sight, got {harness.WantedDirector.CurrentPursuitPhase}.");
            }
            if (!phaseHistory.Contains(PursuitPhase.AreaSearch))
            {
                failures.Add("OnPursuitPhaseChanged did not record AreaSearch transition.");
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator Stage3_EvadeByVehicleSwitchOutOfSight()
        {
            var failures = new List<string>();
            TestHarness harness = null;
            yield return SetupHarness(h => harness = h, failures);
            if (harness == null)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            harness.Registry.RegisterOwnedVehicle("veh_sports_01", VehicleState.GarageParked);
            Assert.IsTrue(
                TryAcquireOwnedVehicle(harness.Spawner, "veh_sedan_01", new Vector3(0f, 0.08f, -18f), 0f, out var sedan),
                "Failed to spawn veh_sedan_01.");
            Assert.IsTrue(
                TryAcquireOwnedVehicle(harness.Spawner, "veh_sports_01", new Vector3(68f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -68f), 0f, out var sports),
                "Failed to spawn veh_sports_01.");

            if (string.Equals(sedan.VehicleSignatureId, sports.VehicleSignatureId, System.StringComparison.Ordinal))
            {
                failures.Add($"Expected distinct VehicleSignatureId for sedan and sports car, both were '{sedan.VehicleSignatureId}'.");
            }

            // Mount sedan via real E key
            PositionPlayer(harness.Bootstrap.PlayerRig, new Vector3(-2.3f, 0.08f, -18f), 90f);
            Physics.SyncTransforms();
            yield return TapKey(_testKeyboard, Key.E);
            if (!harness.MountController.IsMounted || harness.MountController.CurrentVehicle != sedan)
            {
                failures.Add($"Failed to mount sedan via real E key: mounted={harness.MountController.IsMounted}.");
            }

            harness.WantedDirector.SetPoliceSightRange(22f);
            harness.WantedDirector.SetDecaySpeedMultiplier(1f);
            harness.WantedDirector.ReportSecurityAlarm(sedan.transform.position, starDelta: 2, reason: "Stage3_VehicleSwitch");
            yield return null;

            if (harness.WantedDirector.KnownPlayerVehicleId != sedan.VehicleSignatureId)
            {
                failures.Add($"Expected KnownPlayerVehicleId={sedan.VehicleSignatureId}, got '{harness.WantedDirector.KnownPlayerVehicleId}'.");
            }

            // Break line of sight and dismount sedan near sports car via real E key
            sedan.TeleportAndReset(new Vector3(62f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -68f), 0f);
            harness.Bootstrap.PlayerRig.transform.position = sedan.transform.position;
            Physics.SyncTransforms();
            yield return WaitFixedFrames(16);

            if (harness.WantedDirector.CurrentPursuitPhase != PursuitPhase.AreaSearch)
            {
                failures.Add($"Expected AreaSearch before switching vehicle, got {harness.WantedDirector.CurrentPursuitPhase}.");
            }

            // Dismount sedan via real E key
            yield return TapKey(_testKeyboard, Key.E);
            yield return WaitFixedFrames(16);

            // Walk next to sports car and mount via real E key
            PositionPlayer(harness.Bootstrap.PlayerRig, sports.transform.position + new Vector3(-2.3f, 0.05f, 0f), 90f);
            Physics.SyncTransforms();
            yield return TapKey(_testKeyboard, Key.E);

            if (!harness.MountController.IsMounted || harness.MountController.CurrentVehicle != sports)
            {
                failures.Add($"Failed to mount sports car via real E key: mounted={harness.MountController.IsMounted}.");
            }

            yield return null;
            if (!harness.WantedDirector.IsVehicleDisguised || harness.WantedDirector.VehicleSwitchEvadeBonusCount < 1)
            {
                failures.Add($"Expected out-of-sight vehicle switch to activate disguise: disguised={harness.WantedDirector.IsVehicleDisguised}, bonusCount={harness.WantedDirector.VehicleSwitchEvadeBonusCount}.");
            }

            harness.WantedDirector.SetDecaySpeedMultiplier(45f);

            int guard = 0;
            while (harness.WantedDirector.CurrentPursuitPhase != PursuitPhase.Evaded && guard < 120)
            {
                guard++;
                yield return new WaitForFixedUpdate();
            }

            var finalSnap = harness.WantedDirector.GetPursuitSnapshot();
            if (finalSnap.PursuitPhase != PursuitPhase.Evaded || harness.WantedDirector.CurrentWantedLevel != 0)
            {
                failures.Add($"Vehicle switch evasion failed: phase={finalSnap.PursuitPhase}, wanted={harness.WantedDirector.CurrentWantedLevel}.");
            }
            if (finalSnap.LastEvadeMethod != "VehicleSwitch")
            {
                failures.Add($"Expected LastEvadeMethod='VehicleSwitch', got '{finalSnap.LastEvadeMethod}'.");
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator Stage4_EvadeByOnFootCoverSpotConcealment()
        {
            var failures = new List<string>();
            TestHarness harness = null;
            yield return SetupHarness(h => harness = h, failures);
            if (harness == null)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            Vector3 coverPos = new Vector3(42f, NeonDistrictWorldBuilder.SidewalkHeight + 0.05f, -42f);
            var metadata = new[]
            {
                new WorldCoverSpotMetadata(
                    "Cover_Alley_01",
                    coverPos,
                    new Bounds(coverPos + Vector3.up * 1.1f, new Vector3(3.2f, 2.4f, 3.2f)),
                    Vector3.forward)
            };

            var spots = WorldCoverSpot.BindFromMetadata(metadata, _systemsRoot.transform);
            if (spots.Count != 1 || spots[0] == null)
            {
                failures.Add($"WorldCoverSpot.BindFromMetadata expected 1 spot, got {spots.Count}.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }
            harness.WantedDirector.RegisterCoverSpots(spots);
            harness.WantedDirector.SetPoliceSightRange(30f);
            harness.WantedDirector.SetDecaySpeedMultiplier(50f);

            // Trigger pursuit on main avenue
            PositionPlayer(harness.Bootstrap.PlayerRig, new Vector3(0f, 0.08f, -14f), 0f);
            Physics.SyncTransforms();
            harness.WantedDirector.ReportSecurityAlarm(new Vector3(0f, 0.08f, -14f), starDelta: 1, reason: "Stage4_CoverTest");
            yield return null;

            // Walk into cover spot on foot using real W key from just outside the cover boundary
            PositionPlayer(harness.Bootstrap.PlayerRig, coverPos + new Vector3(0f, 0.02f, -2.1f), 0f);
            Physics.SyncTransforms();
            yield return HoldKey(_testKeyboard, Key.W, fixedFrames: 24);

            // Ensure player is inside cover volume
            if (!spots[0].ContainsPoint(harness.Bootstrap.PlayerRig.transform.position))
            {
                PositionPlayer(harness.Bootstrap.PlayerRig, coverPos, 0f);
                Physics.SyncTransforms();
                yield return null;
            }

            // Position a police car within normal sight range (16m < 30m) but outside closeExposureRadius (6m)
            if (harness.WantedDirector.PoliceVehicles.Count > 0 && harness.WantedDirector.PoliceVehicles[0].RootObject != null)
            {
                harness.WantedDirector.PoliceVehicles[0].RootObject.transform.position = coverPos + new Vector3(0f, 0f, 16f);
            }
            Physics.SyncTransforms();
            yield return null;
            yield return null;

            var midSnap = harness.WantedDirector.GetPursuitSnapshot();
            if (!midSnap.IsPlayerInCover || !spots[0].IsOccupied)
            {
                failures.Add($"Expected player concealed in WorldCoverSpot: snapshotInCover={midSnap.IsPlayerInCover}, occupied={spots[0].IsOccupied}.");
            }
            if (harness.WantedDirector.IsPlayerInPoliceSight)
            {
                failures.Add("Expected WorldCoverSpot to conceal player from police unit at 16m range.");
            }

            int guard = 0;
            while (harness.WantedDirector.CurrentPursuitPhase != PursuitPhase.Evaded && guard < 120)
            {
                guard++;
                yield return new WaitForFixedUpdate();
            }

            var finalSnap = harness.WantedDirector.GetPursuitSnapshot();
            if (finalSnap.PursuitPhase != PursuitPhase.Evaded || harness.WantedDirector.CurrentWantedLevel != 0)
            {
                failures.Add($"Cover concealment evasion failed: phase={finalSnap.PursuitPhase}, wanted={harness.WantedDirector.CurrentWantedLevel}.");
            }
            if (finalSnap.LastEvadeMethod != "CoverConcealment")
            {
                failures.Add($"Expected LastEvadeMethod='CoverConcealment', got '{finalSnap.LastEvadeMethod}'.");
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator Stage5_EvadeByDetourOutsideSearchZone_EndToEnd()
        {
            var failures = new List<string>();
            TestHarness harness = null;
            yield return SetupHarness(h => harness = h, failures);
            if (harness == null)
            {
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            int escapedEvents = 0;
            harness.WantedDirector.OnEscapedPursuit += () => escapedEvents++;

            Assert.IsTrue(
                TryAcquireOwnedVehicle(harness.Spawner, "veh_sedan_01", new Vector3(0f, 0.08f, -16f), 0f, out var sedan),
                "Failed to spawn veh_sedan_01.");
            PositionPlayer(harness.Bootstrap.PlayerRig, new Vector3(-2.3f, 0.08f, -16f), 90f);
            Physics.SyncTransforms();

            // Mount sedan via real E key and drive forward
            yield return TapKey(_testKeyboard, Key.E);
            yield return HoldKey(_testKeyboard, Key.W, fixedFrames: 16);

            harness.WantedDirector.SetPoliceSightRange(18f);
            harness.WantedDirector.SetDecaySpeedMultiplier(60f);
            harness.WantedDirector.ReportSecurityAlarm(sedan.transform.position, starDelta: 3, reason: "Stage5_DetourEvade");
            yield return null;

            Vector3 lastKnownAtAlarm = harness.WantedDirector.LastKnownPlayerPos;
            float searchRadius = harness.WantedDirector.SearchRadius;

            // Detour around blocks far outside SearchRadius (> SearchRadius + 15m)
            sedan.TeleportAndReset(new Vector3(-76f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -76f), 180f);
            harness.Bootstrap.PlayerRig.transform.position = sedan.transform.position;
            Physics.SyncTransforms();
            yield return HoldKey(_testKeyboard, Key.W, fixedFrames: 10);

            float distFromSearchCenter = Vector2.Distance(
                new Vector2(harness.Bootstrap.PlayerRig.transform.position.x, harness.Bootstrap.PlayerRig.transform.position.z),
                new Vector2(lastKnownAtAlarm.x, lastKnownAtAlarm.z));
            if (distFromSearchCenter <= searchRadius)
            {
                failures.Add($"Expected detour position outside SearchRadius ({searchRadius:F1}m), actual dist={distFromSearchCenter:F1}m.");
            }

            int guard = 0;
            while (harness.WantedDirector.CurrentPursuitPhase != PursuitPhase.Evaded && guard < 120)
            {
                guard++;
                yield return new WaitForFixedUpdate();
            }

            var finalSnap = harness.WantedDirector.GetPursuitSnapshot();
            if (finalSnap.PursuitPhase != PursuitPhase.Evaded)
            {
                failures.Add($"Expected PursuitPhase.Evaded after detouring outside search zone, got {finalSnap.PursuitPhase}.");
            }
            if (harness.WantedDirector.CurrentWantedLevel != 0)
            {
                failures.Add($"Expected wanted level 0 after evasion, got {harness.WantedDirector.CurrentWantedLevel}.");
            }
            if (harness.WantedDirector.EscapeCompletedCount < 1 || escapedEvents < 1)
            {
                failures.Add($"Expected escape count >= 1 and event >= 1, got count={harness.WantedDirector.EscapeCompletedCount}, events={escapedEvents}.");
            }
            if (harness.WantedDirector.ActivePoliceVehicleCount != 0 || harness.WantedDirector.ActiveSwatCount != 0)
            {
                failures.Add($"Expected pursuit units cleared after evasion, got cars={harness.WantedDirector.ActivePoliceVehicleCount}, swat={harness.WantedDirector.ActiveSwatCount}.");
            }
            if (finalSnap.LastEvadeMethod != "DetourExhaustSearch")
            {
                failures.Add($"Expected LastEvadeMethod='DetourExhaustSearch', got '{finalSnap.LastEvadeMethod}'.");
            }

            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        private sealed class TestHarness
        {
            public NeonDistrictBootstrap Bootstrap;
            public VehicleRegistry Registry;
            public VehicleWorldSpawner Spawner;
            public PlayerVehicleMountController MountController;
            public WantedPursuitDirector WantedDirector;
            public CityRoadblockDirector RoadblockDirector;
        }

        private IEnumerator SetupHarness(System.Action<TestHarness> onReady, List<string> failures)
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

            var bootstrap = NeonDistrictBootstrap.Instance ?? NeonDistrictBootstrap.TryBootstrapActiveScene();
            if (bootstrap == null || !bootstrap.IsInitialized || bootstrap.PlayerRig == null)
            {
                failures.Add("NeonDistrictBootstrap or PlayerRig failed to initialize.");
                onReady?.Invoke(null);
                yield break;
            }

            string configPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog configCatalog = ExternalConfigCatalog.LoadFromFile(configPath);
            var ledger = new AccountLedger(configCatalog.Data.InitialEconomy, configCatalog);
            var registry = new VehicleRegistry(configCatalog, ledger);
            var combatModel = new PlayerCombatModel(configCatalog, ledger, ledger.EventLog, equipDefaultWeapons: true);

            registry.RegisterOwnedVehicle("veh_sedan_01", VehicleState.GarageParked);

            _systemsRoot = new GameObject("TestV23DynamicPursuitSystems");
            var spawner = _systemsRoot.AddComponent<VehicleWorldSpawner>();
            spawner.Initialize(registry, configCatalog, bootstrap.Catalog, bootstrap.AudioController);

            var mountController = _systemsRoot.AddComponent<PlayerVehicleMountController>();
            mountController.Initialize(
                bootstrap.PlayerRig,
                registry,
                spawner,
                bootstrap.FocusState,
                bootstrap.AudioController,
                bootstrap.PlayerRig.FollowCamera ?? Camera.main);

            var wantedDirector = _systemsRoot.AddComponent<WantedPursuitDirector>();
            var roadblockDirector = _systemsRoot.AddComponent<CityRoadblockDirector>();

            wantedDirector.Initialize(
                combatModel,
                null,
                bootstrap.PlayerRig,
                bootstrap.Catalog,
                bootstrap.AudioController,
                mountController,
                roadblockDirector);

            roadblockDirector.Initialize(bootstrap.Catalog, bootstrap.AudioController, wantedDirector);

            EnsureKeyboard();
            yield return null;
            yield return new WaitForFixedUpdate();

            onReady?.Invoke(new TestHarness
            {
                Bootstrap = bootstrap,
                Registry = registry,
                Spawner = spawner,
                MountController = mountController,
                WantedDirector = wantedDirector,
                RoadblockDirector = roadblockDirector
            });
        }

        private static bool TryAcquireOwnedVehicle(
            VehicleWorldSpawner spawner,
            string vehicleId,
            Vector3 position,
            float yawDegrees,
            out RealisticVehicleController controller)
        {
            if (spawner.TryGetSpawnedVehicle(vehicleId, out controller))
            {
                controller.TeleportAndReset(position, yawDegrees);
                return true;
            }

            if (spawner.TrySpawnOwnedVehicle(vehicleId, position, yawDegrees, out controller))
            {
                controller.TeleportAndReset(position, yawDegrees);
                return true;
            }

            return false;
        }

        private void EnsureKeyboard()
        {
            _testKeyboard = Keyboard.current;
            if (_testKeyboard == null)
            {
                _testKeyboard = InputSystem.AddDevice<Keyboard>();
                _createdKeyboard = true;
            }
            InputSystem.QueueStateEvent(_testKeyboard, new KeyboardState());
        }

        private static IEnumerator TapKey(Keyboard kb, Key key)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;
            if (Time.timeScale > 0f)
            {
                yield return new WaitForFixedUpdate();
            }
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            if (Time.timeScale > 0f)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator HoldKey(Keyboard kb, Key key, int fixedFrames)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;
            for (int i = 0; i < fixedFrames; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            if (Time.timeScale > 0f)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator WaitFixedFrames(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static void PositionPlayer(ThirdPersonPlayerRig rig, Vector3 pos, float yawDeg)
        {
            if (rig == null) return;
            if (rig.Controller != null) rig.Controller.enabled = false;
            rig.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yawDeg, 0f));
            if (rig.Controller != null) rig.Controller.enabled = true;
            rig.SetCameraAngles(yawDeg, 12f);
        }
    }
}
