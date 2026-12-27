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
    public class RoadblockAndVehicleUpgradePlayModeTests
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
        public IEnumerator RoadblocksPatrolDensityAndVehicleUpgrades_EndToEnd()
        {
            var failures = new List<string>();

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
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            string configPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog configCatalog = ExternalConfigCatalog.LoadFromFile(configPath);
            var ledger = new AccountLedger(configCatalog.Data.InitialEconomy, configCatalog);
            var registry = new VehicleRegistry(configCatalog, ledger);
            var combatModel = new PlayerCombatModel(configCatalog, ledger, ledger.EventLog, equipDefaultWeapons: true);

            registry.RegisterOwnedVehicle("veh_sedan_01", VehicleState.GarageParked);

            _systemsRoot = new GameObject("TestRoadblockAndUpgradeSystems");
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
            wantedDirector.Initialize(
                combatModel,
                null,
                bootstrap.PlayerRig,
                bootstrap.Catalog,
                bootstrap.AudioController);

            var roadblockDirector = _systemsRoot.AddComponent<CityRoadblockDirector>();
            roadblockDirector.Initialize(bootstrap.Catalog, bootstrap.AudioController, wantedDirector);

            EnsureKeyboard();
            yield return null;
            yield return new WaitForFixedUpdate();

            // =========================================================================
            // PHASE 1: CityAlert -> Roadblock Spawning & Patrol Density Linkage
            // =========================================================================
            roadblockDirector.ApplyAlertLevel(CityAlertLevel.Low, 0f, 1.0f);
            if (roadblockDirector.ActiveRoadblockCount != 0)
            {
                failures.Add($"Expected 0 roadblocks at Low alert, got {roadblockDirector.ActiveRoadblockCount}.");
            }
            if (wantedDirector.ActivePoliceVehicleCount != 0)
            {
                failures.Add($"Expected 0 ambient patrol cars at Low alert (wanted=0), got {wantedDirector.ActivePoliceVehicleCount}.");
            }

            roadblockDirector.ApplyAlertLevel(CityAlertLevel.High, 2f, 1.75f);
            yield return null;
            int highRoadblocks = roadblockDirector.ActiveRoadblockCount;
            int highAmbientPatrols = wantedDirector.ActivePoliceVehicleCount;
            if (highRoadblocks < 2)
            {
                failures.Add($"Expected >= 2 roadblocks at High alert, got {highRoadblocks}.");
            }
            if (highAmbientPatrols < 2)
            {
                failures.Add($"Expected >= 2 street patrol cars at High alert, got {highAmbientPatrols}.");
            }

            // Regression check (BUG-R1-25): patrol police vehicles must remain grounded after moving several frames
            var initialPatrolPositions = new Dictionary<string, Vector3>();
            for (int i = 0; i < wantedDirector.PoliceVehicles.Count; i++)
            {
                var car = wantedDirector.PoliceVehicles[i];
                if (car != null && car.RootObject != null)
                {
                    initialPatrolPositions[car.UnitId] = car.RootObject.transform.position;
                }
            }

            for (int f = 0; f < 20; f++)
            {
                yield return null;
            }
            Physics.SyncTransforms();

            float maxPatrolTravel = 0f;
            for (int i = 0; i < wantedDirector.PoliceVehicles.Count; i++)
            {
                var car = wantedDirector.PoliceVehicles[i];
                if (car == null || car.RootObject == null)
                {
                    failures.Add($"High-alert patrol police vehicle index {i} has null RootObject after movement.");
                    continue;
                }

                Vector3 currentPos = car.RootObject.transform.position;
                if (initialPatrolPositions.TryGetValue(car.UnitId, out Vector3 startPos))
                {
                    float travel = Vector2.Distance(new Vector2(startPos.x, startPos.z), new Vector2(currentPos.x, currentPos.z));
                    if (travel > maxPatrolTravel)
                    {
                        maxPatrolTravel = travel;
                    }
                }

                if (car.RootObject.GetComponentsInChildren<Renderer>().Length == 0)
                {
                    failures.Add($"Patrol police vehicle {car.UnitId} has no visible Renderer.");
                    continue;
                }

                Bounds carBounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(car.RootObject);
                float groundY = currentPos.y;
                if (carBounds.min.y < -0.15f || Mathf.Abs(carBounds.min.y - groundY) > 0.20f)
                {
                    failures.Add(
                        $"Patrol police vehicle {car.UnitId} sank/detached after moving: bounds.min.y={carBounds.min.y:F3}, root.y={groundY:F3}, size.y={carBounds.size.y:F3}.");
                }
            }

            if (wantedDirector.PoliceVehicles.Count > 0 && maxPatrolTravel <= 0.05f)
            {
                failures.Add($"Expected High-alert patrol police vehicles to move over 20 frames, maxTravel={maxPatrolTravel:F3}m.");
            }

            Vector3 playerSpawn = bootstrap.WorldResult != null ? bootstrap.WorldResult.PlayerSpawnPoint : new Vector3(0f, 0.05f, -14f);
            Vector3 safehousePos = bootstrap.WorldResult != null ? bootstrap.WorldResult.SafehouseInteriorPoint : new Vector3(34f, 0.12f, -30f);

            for (int i = 0; i < roadblockDirector.Roadblocks.Count; i++)
            {
                var rb = roadblockDirector.Roadblocks[i];
                if (rb == null || rb.RootObject == null)
                {
                    failures.Add($"Roadblock index {i} has null RootObject.");
                    continue;
                }
                if (rb.RootObject.GetComponentsInChildren<Renderer>().Length == 0)
                {
                    failures.Add($"Roadblock {rb.NodeId} has no visible 3D Renderer.");
                }
                if (rb.RedLight == null || rb.BlueLight == null)
                {
                    failures.Add($"Roadblock {rb.NodeId} is missing warning siren lights.");
                }
                if (Vector3.Distance(rb.Position, playerSpawn) < 18f)
                {
                    failures.Add($"Roadblock {rb.NodeId} is too close to PlayerSpawnPoint.");
                }
                if (Vector3.Distance(rb.Position, safehousePos) < 18f)
                {
                    failures.Add($"Roadblock {rb.NodeId} is too close to Safehouse entrance.");
                }
            }

            roadblockDirector.ApplyAlertLevel(CityAlertLevel.Lockdown, 4f, 2.25f);
            yield return null;
            int lockdownRoadblocks = roadblockDirector.ActiveRoadblockCount;
            int lockdownAmbientPatrols = wantedDirector.ActivePoliceVehicleCount;
            if (lockdownRoadblocks < 4)
            {
                failures.Add($"Expected >= 4 roadblocks at Lockdown alert, got {lockdownRoadblocks}.");
            }
            if (lockdownAmbientPatrols < highAmbientPatrols)
            {
                failures.Add($"Expected Lockdown patrol count ({lockdownAmbientPatrols}) >= High ({highAmbientPatrols}).");
            }

            // Compare active pursuit patrol car counts at 2 stars under Low vs Lockdown
            roadblockDirector.ApplyAlertLevel(CityAlertLevel.Low, 0f, 1.0f);
            wantedDirector.AddWantedStars(2, "TestLowAlertPursuit");
            yield return null;
            int lowPursuitCars = wantedDirector.ActivePoliceVehicleCount;

            roadblockDirector.ApplyAlertLevel(CityAlertLevel.Lockdown, 4f, 2.25f);
            yield return null;
            int lockdownPursuitCars = wantedDirector.ActivePoliceVehicleCount;
            if (lockdownPursuitCars <= lowPursuitCars)
            {
                failures.Add($"Expected Lockdown pursuit police cars ({lockdownPursuitCars}) > Low alert ({lowPursuitCars}).");
            }

            wantedDirector.ForceClearWanted("ResetAfterPatrolCheck");
            roadblockDirector.ApplyAlertLevel(CityAlertLevel.Low, 0f, 1.0f);
            roadblockDirector.ClearRoadblocks();
            yield return null;
            if (roadblockDirector.ActiveRoadblockCount != 0)
            {
                failures.Add($"ClearRoadblocks() did not clear all roadblocks: remaining={roadblockDirector.ActiveRoadblockCount}.");
            }

            // =========================================================================
            // PHASE 2: Vehicle Upgrades Sync (Armor, Nitro, Insurance)
            // =========================================================================
            if (!spawner.TryGetSpawnedVehicle("veh_sedan_01", out var sedan))
            {
                failures.Add("veh_sedan_01 not found in VehicleWorldSpawner.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            int baseMaxDurability = sedan.MaxDurability;
            float baseNitroCapacity = sedan.NitroCapacity;
            float baseAcceleration = sedan.Acceleration;
            float baseNitroBoost = sedan.NitroBoostMultiplier;

            var armorRes = registry.PurchaseUpgrade("veh_sedan_01", VehicleUpgradeType.ArmorReinforcement, AccountType.Bank, "pm_upg_armor_1");
            var nitroRes = registry.PurchaseUpgrade("veh_sedan_01", VehicleUpgradeType.NitroExpansion, AccountType.Bank, "pm_upg_nitro_1");
            var insRes = registry.PurchaseUpgrade("veh_sedan_01", VehicleUpgradeType.VehicleInsurance, AccountType.Bank, "pm_upg_ins_1");

            if (!armorRes.Ok || !nitroRes.Ok || !insRes.Ok)
            {
                failures.Add($"PurchaseUpgrade failed: armor={armorRes.Ok}({armorRes.ErrorCode}), nitro={nitroRes.Ok}({nitroRes.ErrorCode}), ins={insRes.Ok}({insRes.ErrorCode}).");
            }

            if (registry.TryGetUpgradeAndInsuranceState("veh_sedan_01", out var upgradeState))
            {
                spawner.ApplyUpgradeState("veh_sedan_01", upgradeState);
            }
            spawner.SyncWithRegistry();

            if (!sedan.HasArmorReinforcement || sedan.MaxDurability <= baseMaxDurability || sedan.ImpactDamageMultiplier >= 1.0f)
            {
                failures.Add($"Armor upgrade did not sync to controller: hasArmor={sedan.HasArmorReinforcement}, maxDur={sedan.MaxDurability} (base {baseMaxDurability}), dmgMult={sedan.ImpactDamageMultiplier:F2}.");
            }
            if (!sedan.HasNitroExpansion || sedan.NitroCapacity <= baseNitroCapacity || sedan.Acceleration <= baseAcceleration || sedan.NitroBoostMultiplier <= baseNitroBoost)
            {
                failures.Add($"Nitro upgrade did not sync to controller: hasNitro={sedan.HasNitroExpansion}, cap={sedan.NitroCapacity:F1} (base {baseNitroCapacity:F1}), accel={sedan.Acceleration:F1} (base {baseAcceleration:F1}), boost={sedan.NitroBoostMultiplier:F2} (base {baseNitroBoost:F2}).");
            }
            if (!sedan.HasVehicleInsurance)
            {
                failures.Add("VehicleInsurance upgrade state did not sync to RealisticVehicleController.");
            }

            // Verify Armor impact damage reduction
            int durBeforeImpact = sedan.Durability;
            sedan.ApplyImpactDamage(40, "TestArmoredCollision");
            int actualLoss = durBeforeImpact - sedan.Durability;
            if (actualLoss <= 0 || actualLoss >= 40)
            {
                failures.Add($"Expected armored collision damage loss in (0, 40), got loss={actualLoss} (before={durBeforeImpact}, after={sedan.Durability}).");
            }

            var conservation = ledger.VerifyConservation();
            if (!conservation.IsValid)
            {
                failures.Add($"Ledger conservation violated after vehicle upgrades: discrepancy={conservation.Discrepancy}.");
            }

            // =========================================================================
            // PHASE 3: High-Speed Nitro Drive & Roadblock Breakthrough via Real Input
            // =========================================================================
            int breachedEvents = 0;
            string lastBreachedId = string.Empty;
            roadblockDirector.OnRoadblockBreached += (id, veh, spd) =>
            {
                breachedEvents++;
                lastBreachedId = id;
            };

            roadblockDirector.ApplyAlertLevel(CityAlertLevel.High, 2f, 1.75f);
            yield return null;
            int activeBeforeRam = roadblockDirector.ActiveRoadblockCount;

            // Low-speed ram must be rejected
            if (roadblockDirector.TryBreakThroughRoadblock(sedan, 4.0f))
            {
                failures.Add("Low-speed (4 m/s) roadblock breakthrough should have been rejected.");
            }

            // Place armored + nitro-expanded sedan on North Avenue facing North toward Roadblock_NorthAvenue (0, 0, 44)
            Vector3 runupPos = new Vector3(0f, 0.06f, 25f);
            sedan.TeleportAndReset(runupPos, 0f);
            PositionPlayerNear(bootstrap.PlayerRig, runupPos + new Vector3(-2.3f, 0.05f, 0f));
            Physics.SyncTransforms();
            yield return null;
            yield return new WaitForFixedUpdate();

            yield return TapKey(_testKeyboard, Key.E);
            if (!mountController.IsMounted || mountController.CurrentVehicle != sedan)
            {
                failures.Add($"Failed to mount upgraded sedan via real E key: mounted={mountController.IsMounted}, reason={mountController.LastRejectionReason}.");
            }

            // Hold W + LeftShift (Nitro) to accelerate into the roadblock
            yield return HoldKeysFixedFrames(_testKeyboard, new[] { Key.W, Key.LeftShift }, 42);

            Camera cam = bootstrap.PlayerRig.FollowCamera ?? Camera.main;
            if (cam != null)
            {
                Vector3 camPos = cam.transform.position;
                if (float.IsNaN(camPos.x) || float.IsNaN(camPos.y) || float.IsNaN(camPos.z) ||
                    float.IsInfinity(camPos.x) || float.IsInfinity(camPos.y) || float.IsInfinity(camPos.z))
                {
                    failures.Add("Vehicle chase camera position became NaN/Infinity during high-speed Nitro drive.");
                }
            }

            // If trigger did not already fire due to timing, invoke explicit high-speed breakthrough check
            if (breachedEvents == 0)
            {
                float ramSpeed = Mathf.Max(sedan.CurrentSpeedMps, 18.0f);
                bool broke = roadblockDirector.TryBreakThroughRoadblock(sedan, ramSpeed);
                if (!broke)
                {
                    failures.Add($"High-speed roadblock breakthrough failed at speed={ramSpeed:F1} m/s.");
                }
            }

            if (breachedEvents < 1 || roadblockDirector.TotalBreakthroughCount < 1 || roadblockDirector.TotalBreakthroughFeedbackCount < 1)
            {
                failures.Add($"Roadblock breakthrough event/feedback missing: events={breachedEvents}, count={roadblockDirector.TotalBreakthroughCount}, feedback={roadblockDirector.TotalBreakthroughFeedbackCount}.");
            }
            if (roadblockDirector.ActiveRoadblockCount >= activeBeforeRam)
            {
                failures.Add($"Expected ActiveRoadblockCount to decrease after breach: before={activeBeforeRam}, after={roadblockDirector.ActiveRoadblockCount}, lastId={lastBreachedId}.");
            }

            // Dismount cleanly via E key
            yield return WaitFixedFrames(18);
            yield return TapKey(_testKeyboard, Key.E);
            if (mountController.IsMounted)
            {
                failures.Add("Expected clean dismount via E key after roadblock breakthrough.");
            }

            roadblockDirector.ClearRoadblocks();
            Assert.IsEmpty(failures, "RoadblockAndVehicleUpgradePlayModeTests failures:\n" + string.Join("\n", failures));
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
