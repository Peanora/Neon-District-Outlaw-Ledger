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
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.Gameplay.World;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class CombatWantedAndContractPlayModeTests
    {
        private Keyboard _testKeyboard;
        private Mouse _testMouse;
        private bool _createdKeyboard;
        private bool _createdMouse;
        private GameObject _systemsRoot;
        private GameObject _dummyTargetGo;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (_dummyTargetGo != null)
            {
                Object.Destroy(_dummyTargetGo);
                _dummyTargetGo = null;
            }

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

            if (_createdMouse && _testMouse != null)
            {
                InputSystem.RemoveDevice(_testMouse);
                _testMouse = null;
                _createdMouse = false;
            }
        }

        [UnityTest]
        public IEnumerator CombatWantedContractsAndTerminals_EndToEnd()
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
            if (bootstrap == null || !bootstrap.IsInitialized || bootstrap.PlayerRig == null)
            {
                failures.Add("NeonDistrictBootstrap or PlayerRig failed to initialize.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            // 2. Initialize Core Domain & Gameplay Systems
            string configPath = Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json");
            ExternalConfigCatalog configCatalog = ExternalConfigCatalog.LoadFromFile(configPath);
            var ledger = new AccountLedger(configCatalog.Data.InitialEconomy, configCatalog);
            var factionService = new FactionReputationService(configCatalog, ledger.EventLog);
            var vehicleRegistry = new VehicleRegistry(configCatalog, ledger, ledger.EventLog, factionService);
            var combatModel = new PlayerCombatModel(configCatalog, ledger, ledger.EventLog, equipDefaultWeapons: true);
            var contractStateMachine = new ContractStateMachine(configCatalog, ledger, factionService, vehicleRegistry, ledger.EventLog);

            _systemsRoot = new GameObject("TestCombatWantedContractSystems");

            var combatController = _systemsRoot.AddComponent<WeaponCombatController>();
            combatController.Initialize(
                combatModel,
                bootstrap.PlayerRig,
                bootstrap.Catalog,
                bootstrap.FocusState,
                bootstrap.AudioController,
                bootstrap.PlayerRig.FollowCamera);
            combatController.SetReloadDuration(0.15f);

            var wantedDirector = _systemsRoot.AddComponent<WantedPursuitDirector>();
            wantedDirector.Initialize(
                combatModel,
                combatController,
                bootstrap.PlayerRig,
                bootstrap.Catalog,
                bootstrap.AudioController);

            var contractOrchestrator = _systemsRoot.AddComponent<ContractWorldOrchestrator>();
            contractOrchestrator.Initialize(
                contractStateMachine,
                configCatalog,
                combatModel,
                wantedDirector,
                bootstrap.PlayerRig,
                bootstrap.Catalog,
                bootstrap.FocusState,
                bootstrap.AudioController);

            var terminals = InteractableTerminalTrigger.SpawnDefaultWorldTerminals(
                _systemsRoot.transform,
                bootstrap.Catalog,
                bootstrap.PlayerRig.transform,
                bootstrap.FocusState,
                bootstrap.AudioController);

            EnsureInputDevices();
            yield return null;
            yield return new WaitForFixedUpdate();

            // =========================================================================
            // PHASE 1: Multi-Weapon Combat, Aiming, Hit Detection & Reload Conservation
            // =========================================================================
            int weaponFiredEvents = 0;
            int weaponHitEvents = 0;
            int reloadEvents = 0;
            int playerDamagedEvents = 0;
            combatController.OnWeaponFired += (r, h) => weaponFiredEvents++;
            combatController.OnTargetHit += h => weaponHitEvents++;
            combatController.OnWeaponReloaded += r => reloadEvents++;
            combatController.OnPlayerDamaged += (d, p, s) => playerDamagedEvents++;

            // Position player on open avenue facing North (+Z)
            PositionPlayer(bootstrap.PlayerRig, new Vector3(0f, 0.05f, -14f), 0f);
            Physics.SyncTransforms();
            yield return null;

            // Real Keyboard 1 / 2 / 3 weapon switching
            yield return TapKey(_testKeyboard, Key.Digit2);
            if (combatController.ActiveWeapon == null || combatController.ActiveWeapon.WeaponId != "wpn_m9a1")
            {
                failures.Add($"Key 2 should select pistol wpn_m9a1, got {combatController.ActiveWeapon?.WeaponId ?? "null"}.");
            }
            yield return TapKey(_testKeyboard, Key.Digit3);
            if (combatController.ActiveWeapon == null || combatController.ActiveWeapon.WeaponId != "wpn_bat")
            {
                failures.Add($"Key 3 should select melee wpn_bat, got {combatController.ActiveWeapon?.WeaponId ?? "null"}.");
            }
            yield return TapKey(_testKeyboard, Key.Digit1);
            if (combatController.ActiveWeapon == null || combatController.ActiveWeapon.WeaponId != "wpn_ak47")
            {
                failures.Add($"Key 1 should select rifle wpn_ak47, got {combatController.ActiveWeapon?.WeaponId ?? "null"}.");
            }
            if (combatController.ActiveWeaponVisual == null || combatController.ActiveWeaponVisual.GetComponentsInChildren<Renderer>().Length == 0)
            {
                failures.Add("Active rifle 3D visual model missing or has no Renderer.");
            }

            // Spawn shootable target directly along camera sightline
            Camera cam = bootstrap.PlayerRig.FollowCamera ?? Camera.main;
            _dummyTargetGo = new GameObject("TestShootingTarget");
            _dummyTargetGo.transform.position = cam.transform.position + cam.transform.forward * 9.0f - Vector3.up * 1.1f;
            var targetCap = _dummyTargetGo.AddComponent<CapsuleCollider>();
            targetCap.height = 2.2f;
            targetCap.radius = 0.75f;
            targetCap.center = new Vector3(0f, 1.1f, 0f);
            var targetActor = _dummyTargetGo.AddComponent<CombatTargetActor>();
            targetActor.Initialize("test_target_01", "Hostile", 200, 1.1f);
            Physics.SyncTransforms();
            yield return null;

            int magBeforeFire = combatController.ActiveWeapon.MagazineAmmo;
            int reserveBeforeFire = combatController.ActiveWeapon.ReserveAmmo;
            int hpBeforeFire = targetActor.Health;

            // Real Mouse right-button aim + left-button fire
            yield return HoldMouseButtons(_testMouse, rightButton: true, leftButton: true, fixedFrames: 10);

            int magAfterFire = combatController.ActiveWeapon.MagazineAmmo;
            if (combatController.ShotsFiredCount < 1 || weaponFiredEvents < 1)
            {
                failures.Add($"Real mouse fire did not trigger weapon fire: shots={combatController.ShotsFiredCount}, events={weaponFiredEvents}.");
            }
            if (magAfterFire >= magBeforeFire)
            {
                failures.Add($"Magazine ammo did not decrease after firing: before={magBeforeFire}, after={magAfterFire}.");
            }
            if (combatController.HitsLandedCount < 1 || weaponHitEvents < 1 || targetActor.Health >= hpBeforeFire)
            {
                failures.Add($"Ballistic hitscan failed to hit target: hits={combatController.HitsLandedCount}, events={weaponHitEvents}, hpBefore={hpBeforeFire}, hpAfter={targetActor.Health}.");
            }
            if (combatController.GunshotFeedbackCount < 1)
            {
                failures.Add("Gunshot audio/visual feedback count did not increment.");
            }

            // Real Keyboard R key reload + strict conservation check
            yield return TapKey(_testKeyboard, Key.R);
            var reloadRes = combatController.LastReloadResult;
            if (reloadRes == null || !reloadRes.Reloaded || reloadEvents < 1)
            {
                failures.Add($"Real R-key reload failed: reloaded={reloadRes?.Reloaded}, reason={reloadRes?.Reason}, events={reloadEvents}.");
            }
            else
            {
                if (reloadRes.LoadedIntoMag != reloadRes.DeductedFromReserve)
                {
                    failures.Add($"Reload conservation violated: LoadedIntoMag={reloadRes.LoadedIntoMag} != DeductedFromReserve={reloadRes.DeductedFromReserve}.");
                }
                int expectedReserve = reserveBeforeFire - reloadRes.DeductedFromReserve;
                if (combatController.ActiveWeapon.ReserveAmmo != expectedReserve)
                {
                    failures.Add($"Reserve ammo mismatch after reload: expected={expectedReserve}, actual={combatController.ActiveWeapon.ReserveAmmo}.");
                }
            }

            // Wait past reload cooldown, test melee attack with Key 3
            yield return WaitFixedFrames(12);
            yield return TapKey(_testKeyboard, Key.Digit3);
            _dummyTargetGo.transform.position = bootstrap.PlayerRig.transform.position + bootstrap.PlayerRig.transform.forward * 1.4f;
            Physics.SyncTransforms();
            int hpBeforeMelee = targetActor.Health;
            yield return HoldMouseButtons(_testMouse, rightButton: false, leftButton: true, fixedFrames: 8);
            if (targetActor.Health >= hpBeforeMelee)
            {
                failures.Add($"Melee weapon attack did not damage close target: hpBefore={hpBeforeMelee}, hpAfter={targetActor.Health}.");
            }

            // Verify player armor & health damage feedback
            int armorBefore = combatModel.Armor;
            var dmgRes = combatController.ApplyDamageToPlayer(30, Vector3.zero, "TestEnemy");
            if (dmgRes.ArmorAbsorbed <= 0 || combatModel.Armor >= armorBefore || playerDamagedEvents < 1 || combatController.PlayerDamageFeedbackCount < 1)
            {
                failures.Add($"Player armor/health damage feedback failed: absorbed={dmgRes.ArmorAbsorbed}, armorBefore={armorBefore}, armorAfter={combatModel.Armor}, events={playerDamagedEvents}.");
            }
            if (!combatModel.VerifyBounds())
            {
                failures.Add("PlayerCombatModel.VerifyBounds() failed after combat phase.");
            }

            Object.Destroy(_dummyTargetGo);
            _dummyTargetGo = null;

            // =========================================================================
            // PHASE 2: 1~5 Star Wanted Pursuit & Out-of-Sight Cooldown Escape
            // =========================================================================
            int escapedEvents = 0;
            wantedDirector.OnEscapedPursuit += () => escapedEvents++;

            // Escalate wanted to 3 stars (spawns patrol cars + armored police + SWAT operators)
            wantedDirector.ReportSecurityAlarm(bootstrap.PlayerRig.transform.position, starDelta: 3, reason: "TestHighWantedAlarm");
            yield return null;
            yield return new WaitForFixedUpdate();

            if (wantedDirector.CurrentWantedLevel < 3)
            {
                failures.Add($"Expected wanted level >= 3 after alarm, got {wantedDirector.CurrentWantedLevel}.");
            }
            if (wantedDirector.ActivePoliceVehicleCount < 2 || wantedDirector.ActiveSwatCount < 2)
            {
                failures.Add($"Expected police cars (>=2) and SWAT (>=2) at 3+ stars, got cars={wantedDirector.ActivePoliceVehicleCount}, swat={wantedDirector.ActiveSwatCount}.");
            }

            // Verify SWAT units are upright and have renderers
            for (int i = 0; i < wantedDirector.SwatUnits.Count; i++)
            {
                var swat = wantedDirector.SwatUnits[i];
                if (swat.RootObject == null || Vector3.Dot(swat.RootObject.transform.up, Vector3.up) < 0.98f)
                {
                    failures.Add($"SWAT unit {swat.UnitId} is not upright.");
                }
                if (swat.RootObject != null && swat.RootObject.GetComponentsInChildren<Renderer>().Length == 0)
                {
                    failures.Add($"SWAT unit {swat.UnitId} missing realistic mesh renderers.");
                }
            }

            // Move player far away behind Safehouse to break line of sight & accelerate cooldown decay
            wantedDirector.SetPoliceSightRange(12f);
            wantedDirector.SetDecaySpeedMultiplier(120f);
            PositionPlayer(bootstrap.PlayerRig, new Vector3(72f, NeonDistrictWorldBuilder.SidewalkHeight + 0.05f, -72f), 0f);
            Physics.SyncTransforms();

            int escapeGuardFrames = 0;
            while (wantedDirector.CurrentWantedLevel > 0 && escapeGuardFrames < 120)
            {
                escapeGuardFrames++;
                yield return new WaitForFixedUpdate();
            }

            if (wantedDirector.CurrentWantedLevel != 0 || wantedDirector.EscapeCompletedCount < 1 || escapedEvents < 1)
            {
                failures.Add($"Wanted escape cooldown did not clear stars: wanted={wantedDirector.CurrentWantedLevel}, inSight={wantedDirector.IsPlayerInPoliceSight}, escapeCount={wantedDirector.EscapeCompletedCount}, events={escapedEvents}.");
            }
            if (wantedDirector.ActivePoliceVehicleCount != 0 || wantedDirector.ActiveSwatCount != 0)
            {
                failures.Add($"Pursuit units were not cleaned up after escape: cars={wantedDirector.ActivePoliceVehicleCount}, swat={wantedDirector.ActiveSwatCount}.");
            }

            // Restore normal decay settings for contract tests
            wantedDirector.SetPoliceSightRange(42f);
            wantedDirector.SetDecaySpeedMultiplier(1f);

            // =========================================================================
            // PHASE 3: Three Multi-Stage Branch Contracts & Zero-Remnant Cleanup
            // =========================================================================

            // Contract 1: EncryptedConvoy (Stealth full completion via real E-key interactions)
            long dirtyBeforeConvoy = ledger.Dirty;
            var accept1 = contractOrchestrator.AcceptAndSpawnContract("EncryptedConvoy", AccountType.Cash, "pm_accept_convoy_1");
            if (!accept1.Ok || !contractOrchestrator.HasActiveWorldContract || contractOrchestrator.CurrentStage != ContractStage.Preparation)
            {
                failures.Add($"EncryptedConvoy accept failed: ok={accept1.Ok}, err={accept1.ErrorCode}, stage={contractOrchestrator.CurrentStage}.");
            }
            if (contractOrchestrator.ActiveSpawnedObjectCount < 2 || contractOrchestrator.CurrentObjective == null)
            {
                failures.Add($"EncryptedConvoy did not spawn world objects/objective: count={contractOrchestrator.ActiveSpawnedObjectCount}.");
            }
            if (ledger.Escrow <= 0)
            {
                failures.Add($"Expected Escrow > 0 after accepting contract, got {ledger.Escrow}.");
            }

            // Interact at Preparation objective via real E key -> Execution (Stealth)
            PositionPlayer(bootstrap.PlayerRig, contractOrchestrator.CurrentObjective.WorldPosition + new Vector3(0.5f, 0.05f, 0f), 0f);
            Physics.SyncTransforms();
            yield return TapKey(_testKeyboard, Key.E);
            if (contractOrchestrator.CurrentStage != ContractStage.Execution || contractOrchestrator.CurrentApproach != ContractApproach.Stealth)
            {
                failures.Add($"Real E-key at recon did not advance to Execution(Stealth): stage={contractOrchestrator.CurrentStage}, approach={contractOrchestrator.CurrentApproach}.");
            }

            // Crouch into Execution loot crate & press real E key -> Escape (stealth without tripping alarm)
            yield return TapKey(_testKeyboard, Key.C);
            PositionPlayer(bootstrap.PlayerRig, contractOrchestrator.CurrentObjective.WorldPosition + new Vector3(0.4f, 0.05f, 0f), 0f);
            Physics.SyncTransforms();
            yield return TapKey(_testKeyboard, Key.E);
            yield return TapKey(_testKeyboard, Key.C);
            if (contractOrchestrator.CurrentStage != ContractStage.Escape || !contractOrchestrator.IsLootCollected)
            {
                failures.Add($"Real E-key at loot crate did not advance to Escape: stage={contractOrchestrator.CurrentStage}, lootCollected={contractOrchestrator.IsLootCollected}.");
            }

            // Interact at Escape waypoint via real E key -> Settlement
            PositionPlayer(bootstrap.PlayerRig, contractOrchestrator.CurrentObjective.WorldPosition + new Vector3(0.4f, 0.05f, 0f), 0f);
            Physics.SyncTransforms();
            yield return TapKey(_testKeyboard, Key.E);
            if (contractOrchestrator.CurrentStage != ContractStage.Settlement)
            {
                failures.Add($"Real E-key at escape waypoint did not advance to Settlement: stage={contractOrchestrator.CurrentStage}.");
            }

            // Interact at Safehouse drop-off via real E key -> Completed & Settled
            PositionPlayer(bootstrap.PlayerRig, contractOrchestrator.CurrentObjective.WorldPosition + new Vector3(0.4f, 0.05f, 0f), 0f);
            Physics.SyncTransforms();
            yield return TapKey(_testKeyboard, Key.E);

            if (contractOrchestrator.HasActiveWorldContract || ledger.Escrow != 0 || ledger.Dirty <= dirtyBeforeConvoy)
            {
                failures.Add($"EncryptedConvoy settlement state invalid: active={contractOrchestrator.HasActiveWorldContract}, escrow={ledger.Escrow}, dirtyBefore={dirtyBeforeConvoy}, dirtyAfter={ledger.Dirty}.");
            }
            if (contractOrchestrator.ActiveSpawnedObjectCount != 0 || contractOrchestrator.IsAlarmActive)
            {
                failures.Add($"EncryptedConvoy left world remnants after completion: objs={contractOrchestrator.ActiveSpawnedObjectCount}, alarm={contractOrchestrator.IsAlarmActive}.");
            }

            // Contract 2: IndustrialStronghold (Assault branch -> Alarm + Wanted -> Abort -> Zero Remnants)
            int alarmEvents = 0;
            contractOrchestrator.OnSecurityAlarmTriggered += (r, p) => alarmEvents++;
            var accept2 = contractOrchestrator.AcceptAndSpawnContract("IndustrialStronghold", AccountType.Bank, "pm_accept_dock_2");
            var exec2 = contractOrchestrator.BeginContractExecution(ContractApproach.Assault, "TestAssault");
            if (!accept2.Ok || !exec2.Ok || !contractOrchestrator.IsAlarmActive || alarmEvents < 1 || wantedDirector.CurrentWantedLevel < 2)
            {
                failures.Add($"IndustrialStronghold assault alarm/wanted failed: accept={accept2.Ok}, exec={exec2.Ok}, alarm={contractOrchestrator.IsAlarmActive}, alarmEvents={alarmEvents}, wanted={wantedDirector.CurrentWantedLevel}.");
            }

            var abort2 = contractOrchestrator.AbortActiveContract("TestMidMissionAbort", "pm_abort_dock_2");
            if (!abort2.Ok || contractOrchestrator.HasActiveWorldContract || ledger.Escrow != 0)
            {
                failures.Add($"IndustrialStronghold abort failed: ok={abort2.Ok}, active={contractOrchestrator.HasActiveWorldContract}, escrow={ledger.Escrow}.");
            }
            if (contractOrchestrator.ActiveSpawnedObjectCount != 0 || contractOrchestrator.ActiveGuardCount != 0 || contractOrchestrator.ActiveAlertZoneCount != 0 || contractOrchestrator.IsAlarmActive)
            {
                failures.Add($"IndustrialStronghold abort left remnants: objs={contractOrchestrator.ActiveSpawnedObjectCount}, guards={contractOrchestrator.ActiveGuardCount}, zones={contractOrchestrator.ActiveAlertZoneCount}, alarm={contractOrchestrator.IsAlarmActive}.");
            }

            wantedDirector.ForceClearWanted("ResetBetweenContracts");

            // Contract 3: HighWantedBreakout (Execution -> High-Wanted Escape -> Timeout Failure -> Zero Remnants)
            var accept3 = contractOrchestrator.AcceptAndSpawnContract("HighWantedBreakout", AccountType.Bank, "pm_accept_breakout_3");
            var exec3 = contractOrchestrator.BeginContractExecution(ContractApproach.Stealth, "TestBreakoutExec");
            var esc3 = contractOrchestrator.CompleteExecutionObjectiveAndBeginEscape("TestBreakoutEscape");
            if (!accept3.Ok || !exec3.Ok || !esc3.Ok || wantedDirector.CurrentWantedLevel < 3)
            {
                failures.Add($"HighWantedBreakout high-wanted trigger failed: accept={accept3.Ok}, exec={exec3.Ok}, esc={esc3.Ok}, wanted={wantedDirector.CurrentWantedLevel}.");
            }

            contractOrchestrator.SimulateTimeElapsed(999f);
            if (contractOrchestrator.HasActiveWorldContract || ledger.Escrow != 0 || contractOrchestrator.ActiveSpawnedObjectCount != 0 || contractOrchestrator.IsAlarmActive)
            {
                failures.Add($"HighWantedBreakout timeout cleanup failed: active={contractOrchestrator.HasActiveWorldContract}, escrow={ledger.Escrow}, objs={contractOrchestrator.ActiveSpawnedObjectCount}, alarm={contractOrchestrator.IsAlarmActive}.");
            }

            wantedDirector.ForceClearWanted("ResetBeforeTerminals");

            // Verify ledger double-entry conservation after all 3 contracts
            var conservation = ledger.VerifyConservation();
            if (!conservation.IsValid)
            {
                failures.Add($"Ledger conservation failed after contract cycles: discrepancy={conservation.Discrepancy}.");
            }

            // =========================================================================
            // PHASE 4: InteractableTerminalTrigger (5 Terminals, Highlight, Real E-Key)
            // =========================================================================
            if (terminals.Count != 5)
            {
                failures.Add($"Expected 5 default world terminals, got {terminals.Count}.");
            }

            var receivedTerminalOpens = new List<TerminalOpenRequest>();
            System.Action<TerminalOpenRequest> terminalHandler = req => receivedTerminalOpens.Add(req);
            InteractableTerminalTrigger.OnAnyTerminalOpened += terminalHandler;

            try
            {
                // Verify all 5 terminals have visible 3D renderers
                for (int i = 0; i < terminals.Count; i++)
                {
                    if (terminals[i].GetComponentsInChildren<Renderer>().Length == 0)
                    {
                        failures.Add($"Terminal {terminals[i].TerminalId} has no visible 3D Renderer.");
                    }
                }

                // Move player next to LaunderTerminal & StreetAtm and trigger with real E key
                InteractableTerminalTrigger launderTerm = terminals.Find(t => t.Kind == TerminalKind.LaunderTerminal);
                InteractableTerminalTrigger atmTerm = terminals.Find(t => t.Kind == TerminalKind.StreetAtm);
                InteractableTerminalTrigger boardTerm = terminals.Find(t => t.Kind == TerminalKind.ContractBoard);

                if (launderTerm == null || atmTerm == null || boardTerm == null)
                {
                    failures.Add("Missing required terminal types (LaunderTerminal / StreetAtm / ContractBoard).");
                }
                else
                {
                    // Check far-away unhighlighted state for StreetAtm
                    PositionPlayer(bootstrap.PlayerRig, launderTerm.transform.position + new Vector3(0f, 0.05f, 1.2f), 0f);
                    yield return null;

                    if (!launderTerm.IsHighlighted || !launderTerm.IsPlayerInRange)
                    {
                        failures.Add($"LaunderTerminal should be highlighted & in-range when player is near: highlighted={launderTerm.IsHighlighted}, inRange={launderTerm.IsPlayerInRange}.");
                    }
                    if (atmTerm.IsHighlighted)
                    {
                        failures.Add("StreetAtm should NOT be highlighted while player is inside safehouse.");
                    }

                    yield return TapKey(_testKeyboard, Key.E);
                    if (launderTerm.OpenTriggerCount < 1 || !receivedTerminalOpens.Exists(r => r.Kind == TerminalKind.LaunderTerminal))
                    {
                        failures.Add($"Real E-key did not emit LaunderTerminal open event: count={launderTerm.OpenTriggerCount}, received={receivedTerminalOpens.Count}.");
                    }

                    // Move to StreetAtm and trigger with real E key
                    PositionPlayer(bootstrap.PlayerRig, atmTerm.transform.position + new Vector3(0f, 0.05f, -1.2f), 0f);
                    yield return null;
                    yield return TapKey(_testKeyboard, Key.E);

                    if (atmTerm.OpenTriggerCount < 1 || !receivedTerminalOpens.Exists(r => r.Kind == TerminalKind.StreetAtm))
                    {
                        failures.Add($"Real E-key did not emit StreetAtm open event: count={atmTerm.OpenTriggerCount}, received={receivedTerminalOpens.Count}.");
                    }
                }
            }
            finally
            {
                InteractableTerminalTrigger.OnAnyTerminalOpened -= terminalHandler;
            }

            Assert.IsEmpty(failures, "CombatWantedAndContractPlayModeTests failures:\n" + string.Join("\n", failures));
        }

        private void EnsureInputDevices()
        {
            _testKeyboard = Keyboard.current;
            if (_testKeyboard == null)
            {
                _testKeyboard = InputSystem.AddDevice<Keyboard>();
                _createdKeyboard = true;
            }

            _testMouse = Mouse.current;
            if (_testMouse == null)
            {
                _testMouse = InputSystem.AddDevice<Mouse>();
                _createdMouse = true;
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

        private static IEnumerator HoldMouseButtons(Mouse mouse, bool rightButton, bool leftButton, int fixedFrames)
        {
            var pressed = new MouseState();
            pressed = pressed.WithButton(MouseButton.Right, rightButton);
            pressed = pressed.WithButton(MouseButton.Left, leftButton);
            InputSystem.QueueStateEvent(mouse, pressed);
            yield return null;
            for (int i = 0; i < fixedFrames; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            var released = new MouseState();
            InputSystem.QueueStateEvent(mouse, released);
            yield return null;
            yield return new WaitForFixedUpdate();
        }
    }
}
