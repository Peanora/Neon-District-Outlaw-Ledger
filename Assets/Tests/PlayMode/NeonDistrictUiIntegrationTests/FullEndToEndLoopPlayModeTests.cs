using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.World;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NeonDistrict.Tests.PlayMode.UI
{
    public class FullEndToEndLoopPlayModeTests
    {
        private string _tempSaveDir;
        private Keyboard _keyboard;
        private Mouse _mouse;
        private bool _createdKeyboard;
        private bool _createdMouse;
        private GameObject _dummyTargetGo;

        [SetUp]
        public void SetUp()
        {
            _tempSaveDir = Path.Combine(Path.GetTempPath(), "NeonDistrict_FullE2E_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempSaveDir);
        }

        [TearDown]
        public void TearDown()
        {
            if (_dummyTargetGo != null)
            {
                UnityEngine.Object.Destroy(_dummyTargetGo);
                _dummyTargetGo = null;
            }

            if (GameRuntimeCoordinator.Instance != null)
            {
                UnityEngine.Object.DestroyImmediate(GameRuntimeCoordinator.Instance.gameObject);
            }

            if (UiStateMachineController.Instance != null)
            {
                UnityEngine.Object.DestroyImmediate(UiStateMachineController.Instance.gameObject);
            }

            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (_createdKeyboard && _keyboard != null)
            {
                InputSystem.RemoveDevice(_keyboard);
                _keyboard = null;
                _createdKeyboard = false;
            }

            if (_createdMouse && _mouse != null)
            {
                InputSystem.RemoveDevice(_mouse);
                _mouse = null;
                _createdMouse = false;
            }

            try
            {
                if (!string.IsNullOrEmpty(_tempSaveDir) && Directory.Exists(_tempSaveDir))
                {
                    Directory.Delete(_tempSaveDir, true);
                }
            }
            catch
            {
                // Ignore temp cleanup contention
            }
        }

        private const string PlayerShotRelativePath = "visual-qa/shot_player_pie.png";

        [UnityTest]
        public IEnumerator FullEndToEndLoop_ColdStartToF9Audit_AllSystemsIntegrated()
        {
            var failures = new List<string>();
            var savedScreenshots = new List<string>();
            string projectRoot = ResolveProjectRoot();
            string visualQaDir = Path.Combine(projectRoot, "visual-qa");
            Directory.CreateDirectory(visualQaDir);

            bool buildOk = true;
            bool bootOk = false;
            bool exp01Ok = true;
            bool exp02Ok = true;
            bool exp03Ok = true;
            bool exp04Ok = true;

            bool pawnVisible = false;
            bool characterUprightVerified = false;
            bool cameraTurnVerified = false;
            bool hudCrisp = false;
            string verifiedPlayerShotPath = string.Empty;

            // Flow telemetry
            int districtAnchorCount = 0;
            int trafficCount = 0;
            int pedestrianCount = 0;
            int worldTerminalCount = 0;
            int activePlayerRenderers = 0;
            float uprightDot = 0f;
            float feetDelta = 0f;
            Vector3 charBoundsSize = Vector3.zero;

            float camYawBefore = 0f;
            float camYawAfter = 0f;
            float camYawDeltaDeg = 0f;
            float camForwardAngleDeg = 0f;
            float walkedMeters = 0f;
            bool crouchVerified = false;
            int shotsFired = 0;
            int hitsLanded = 0;
            bool reloadConserved = false;
            bool wantedCleared = false;
            float drivenMeters = 0f;

            int hudCrispTextCount = 0;
            bool worldTerminalOpened = false;
            bool f9ToggleVerified = false;

            long dirtyBeforeContract = 0;
            long dirtyAfterContract = 0;
            long bankBeforeLaunder = 0;
            long bankAfterLaunder = 0;
            long bankBeforeTamper = 0;
            long bankAfterRollback = 0;
            string tamperLoadStatus = "None";
            bool f9AllGreen = false;

            // =========================================================================
            // PHASE 0: Cold-Start NeonDistrict.unity & GameRuntimeCoordinator Bootstrap
            // =========================================================================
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

            var coord = GameRuntimeCoordinator.BootstrapForScene(_tempSaveDir, UiScreenState.MainMenu, equipDefaultWeapons: true);
            // Verify idempotent re-entry
            coord.InitializeIfNeeded(_tempSaveDir, UiScreenState.MainMenu, equipDefaultWeapons: true);
            yield return null;

            bootOk = coord != null && coord.IsInitialized && coord.Session != null && coord.UiController != null && coord.Bootstrap != null;
            if (!bootOk)
            {
                exp01Ok = false;
                exp02Ok = false;
                exp03Ok = false;
                exp04Ok = false;
                failures.Add("GameRuntimeCoordinator failed cold-start initialization.");
                WriteRuntimeProof(
                    projectRoot, visualQaDir, buildOk, bootOk, failures,
                    pawnVisible, characterUprightVerified, cameraTurnVerified, hudCrisp, verifiedPlayerShotPath,
                    savedScreenshots,
                    exp01Ok, exp02Ok, exp03Ok, exp04Ok,
                    districtAnchorCount, trafficCount, pedestrianCount, worldTerminalCount, activePlayerRenderers,
                    uprightDot, feetDelta, charBoundsSize,
                    camYawBefore, camYawAfter, camYawDeltaDeg, camForwardAngleDeg, walkedMeters, crouchVerified,
                    shotsFired, hitsLanded, reloadConserved, wantedCleared, drivenMeters,
                    hudCrispTextCount, worldTerminalOpened, f9ToggleVerified,
                    dirtyBeforeContract, dirtyAfterContract, bankBeforeLaunder, bankAfterLaunder,
                    bankBeforeTamper, bankAfterRollback, tamperLoadStatus, f9AllGreen);
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            EnsureInputDevices();

            var ui = coord.UiController;
            var bootstrap = coord.Bootstrap;
            var player = bootstrap.PlayerRig;
            var world = bootstrap.WorldResult;

            // Verify cold-start lands cleanly in MainMenu with F9 collapsed by default
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "ColdStart MainMenu", UiScreenState.MainMenu, false, false, 0f)) exp03Ok = false;
            if (coord.F9Panel == null || coord.F9Panel.IsVisible)
            {
                exp03Ok = false;
                failures.Add("F9AuditInspectorPanel must be collapsed by default on cold start.");
            }

            // ESC on MainMenu must not leak to GameplayHud
            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "MainMenu ESC guard", UiScreenState.MainMenu, false, false, 0f)) exp03Ok = false;

            // Start New Game via real pointer click on MainMenu button -> GameplayHud
            var initialSession = coord.Session;
            bool newGameClickOk = true;
            yield return ClickButton(_mouse, ui.MainMenu.NewGameButton, "新建游戏", failures, "MainMenu NewGame pointer click", ok => newGameClickOk = ok);
            yield return null;
            yield return new WaitForFixedUpdate();
            // Let the animation driver evaluate the new session pose before capturing it.
            yield return null;
            if (!newGameClickOk)
            {
                exp01Ok = false;
                exp03Ok = false;
            }
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "MainMenu -> NewGame -> GameplayHud", UiScreenState.GameplayHud, false, true, 1f))
            {
                exp01Ok = false;
                exp03Ok = false;
            }
            if (coord.Session == initialSession || ui.GameplayHud == null || !ui.GameplayHud.OnboardingPanelRoot.activeInHierarchy)
            {
                exp01Ok = false;
                exp03Ok = false;
                failures.Add("MainMenu NewGame pointer click did not create a fresh session or show Chinese onboarding guide.");
            }

            // Focus and dismiss Chinese onboarding guide via LeftAlt + real pointer click
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.LeftAlt));
            yield return null;
            if (!_keyboard.leftAltKey.isPressed)
            {
                exp01Ok = false;
                exp03Ok = false;
                failures.Add("LeftAlt key input did not arrive while focusing Chinese onboarding guide.");
            }
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Onboarding focus (LeftAlt)", UiScreenState.GameplayHud, false, false, 1f))
            {
                exp01Ok = false;
                exp03Ok = false;
            }
            bool closeGuideClickOk = true;
            yield return ClickButton(_mouse, ui.CloseOnboardingButton, "关闭引导", failures, "Close Chinese onboarding pointer click", ok => closeGuideClickOk = ok);
            if (!closeGuideClickOk)
            {
                exp01Ok = false;
                exp03Ok = false;
            }
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "After closing Chinese onboarding", UiScreenState.GameplayHud, false, true, 1f))
            {
                exp01Ok = false;
                exp03Ok = false;
            }
            if (ui.GameplayHud != null && ui.GameplayHud.OnboardingPanelRoot.activeSelf)
            {
                exp01Ok = false;
                exp03Ok = false;
                failures.Add("Chinese onboarding guide remained visible after real pointer click dismissal.");
            }

            // Verify modern UGUI Canvas + CanvasScaler + crisp Chinese dynamic font HUD (zero legacy OnGUI)
            if (ui.RootCanvas != null && ui.RootCanvas.isActiveAndEnabled && ui.GameplayHud != null && ui.GameplayHud.IsVisible)
            {
                var scaler = ui.RootCanvas.GetComponent<CanvasScaler>();
                var hudTexts = ui.GameplayHud.GetComponentsInChildren<Text>(false);
                if (hudTexts != null)
                {
                    for (int i = 0; i < hudTexts.Length; i++)
                    {
                        if (hudTexts[i] != null && hudTexts[i].font != null && hudTexts[i].fontSize >= 10 && !string.IsNullOrWhiteSpace(hudTexts[i].text))
                        {
                            hudCrispTextCount++;
                        }
                    }
                }
                hudCrisp = scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize && hudCrispTextCount >= 3;
            }
            if (!hudCrisp)
            {
                exp03Ok = false;
                failures.Add($"Modern UGUI Chinese HUD crispness check failed: texts={hudCrispTextCount}, canvasActive={ui.RootCanvas != null && ui.RootCanvas.isActiveAndEnabled}.");
            }

            // =========================================================================
            // PHASE 1: Four Districts + Safehouse Interior + Sync ReadPixels Screenshots
            // =========================================================================
            if (bootstrap.Catalog == null || !bootstrap.Catalog.IsPopulated || bootstrap.Catalog.CountLoadedVehicles() < 3)
            {
                exp01Ok = false;
                failures.Add("RealisticAssetCatalog is missing or incomplete.");
            }

            districtAnchorCount = world?.DistrictAnchors.Count ?? 0;
            if (world == null || districtAnchorCount < 4)
            {
                exp01Ok = false;
                failures.Add($"Expected 4 district anchors, got {districtAnchorCount}.");
            }

            trafficCount = coord.TrafficManager?.ActiveTrafficCount ?? 0;
            if (coord.TrafficManager == null || trafficCount < 4)
            {
                exp01Ok = false;
                failures.Add($"Expected >=4 AI traffic cars, got {trafficCount}.");
            }

            pedestrianCount = coord.PedestrianManager?.ActivePedestrianCount ?? 0;
            if (coord.PedestrianManager == null || pedestrianCount < 6)
            {
                exp01Ok = false;
                failures.Add($"Expected >=6 street pedestrians, got {pedestrianCount}.");
            }

            worldTerminalCount = coord.WorldTerminals.Count;
            if (worldTerminalCount < 5)
            {
                exp01Ok = false;
                failures.Add($"Expected 5 world interactable terminals, got {worldTerminalCount}.");
            }

            var mainCam = Camera.main;
            if (mainCam == null)
            {
                exp01Ok = false;
                failures.Add("Main Camera missing for synchronous ReadPixels screenshots.");
            }
            else if (world != null)
            {
                if (player != null)
                {
                    player.SnapCameraImmediate();
                    yield return null;
                }

                string playerShotFullPath = Path.Combine(visualQaDir, "shot_player_pie.png");
                bool playerShotOk = CaptureAndValidateView(
                    mainCam, "ColdStart_PlayerView", mainCam.transform.position, mainCam.transform.rotation,
                    failures, playerShotFullPath, 960, 540);
                if (playerShotOk)
                {
                    verifiedPlayerShotPath = PlayerShotRelativePath;
                    savedScreenshots.Add(PlayerShotRelativePath);
                }
                else
                {
                    exp01Ok = false;
                }

                if (!ValidateDistrictView(mainCam, world, NeonDistrictWorldBuilder.AnchorCommercial, new Vector3(-16f, 12f, -16f), failures, Path.Combine(visualQaDir, "shot_commercial.png"), "visual-qa/shot_commercial.png", savedScreenshots)) exp01Ok = false;
                if (!ValidateDistrictView(mainCam, world, NeonDistrictWorldBuilder.AnchorResidential, new Vector3(16f, 11f, -16f), failures, Path.Combine(visualQaDir, "shot_residential.png"), "visual-qa/shot_residential.png", savedScreenshots)) exp01Ok = false;
                if (!ValidateDistrictView(mainCam, world, NeonDistrictWorldBuilder.AnchorIndustrial, new Vector3(16f, 11f, 16f), failures, Path.Combine(visualQaDir, "shot_industrial.png"), "visual-qa/shot_industrial.png", savedScreenshots)) exp01Ok = false;
                if (!ValidateDistrictView(mainCam, world, NeonDistrictWorldBuilder.AnchorSafehouse, new Vector3(0f, 2.5f, 7.2f), failures, Path.Combine(visualQaDir, "shot_safehouse.png"), "visual-qa/shot_safehouse.png", savedScreenshots, new Vector3(0f, 1.4f, -1.0f))) exp01Ok = false;
            }

            // Evaluate player visibility and upright bounds right after camera render so SkinnedMeshRenderer bounds are fresh
            if (player == null || player.CharacterVisualRoot == null)
            {
                exp01Ok = false;
                failures.Add("ThirdPersonPlayerRig or CharacterVisualRoot missing.");
            }
            else
            {
                var renderers = player.CharacterVisualRoot.GetComponentsInChildren<Renderer>(false);
                if (renderers != null)
                {
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        if (renderers[i] != null && renderers[i].enabled && renderers[i].gameObject.activeInHierarchy)
                        {
                            activePlayerRenderers++;
                        }
                    }
                }

                Bounds charBounds = MeasureVisiblePose(renderers);
                charBoundsSize = charBounds.size;
                uprightDot = Vector3.Dot(player.CharacterVisualRoot.up, Vector3.up);
                feetDelta = Mathf.Abs(player.FeetWorldY - player.GroundWorldY);

                bool inCameraFrustum = false;
                if (mainCam != null && charBounds.size.sqrMagnitude > 0.01f)
                {
                    Vector3 vp = mainCam.WorldToViewportPoint(charBounds.center);
                    inCameraFrustum = vp.z > 0.2f && vp.x > 0.02f && vp.x < 0.98f && vp.y > 0.02f && vp.y < 0.98f;
                }

                pawnVisible = activePlayerRenderers > 0 && charBounds.size.sqrMagnitude > 0.05f && inCameraFrustum && !string.IsNullOrEmpty(verifiedPlayerShotPath);
                if (!pawnVisible)
                {
                    exp01Ok = false;
                    failures.Add($"Player pawn visibility check failed: renderers={activePlayerRenderers}, bounds={charBoundsSize}, inFrustum={inCameraFrustum}, shot={verifiedPlayerShotPath}");
                }

                // Check standing height, arm-span ratio and humanoid head-above-hips order.
                float minHoriz = Mathf.Min(charBounds.size.x, charBounds.size.z);
                float maxHoriz = Mathf.Max(charBounds.size.x, charBounds.size.z);
                bool boundsUpright = charBounds.size.y >= 1.2f
                    && charBounds.size.y > minHoriz
                    && charBounds.size.y >= maxHoriz * 0.75f
                    && charBounds.max.y > charBounds.min.y + 1.2f
                    && charBounds.min.y >= player.GroundWorldY - 0.35f;

                bool skeletonUpright = true;
                var playerAnimator = player.CharacterVisualRoot.GetComponentInChildren<Animator>();
                if (playerAnimator != null && playerAnimator.isHuman)
                {
                    Transform headBone = playerAnimator.GetBoneTransform(HumanBodyBones.Head);
                    Transform hipsBone = playerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                    if (headBone != null && hipsBone != null)
                    {
                        skeletonUpright = headBone.position.y > hipsBone.position.y + 0.20f;
                        if (!skeletonUpright)
                        {
                            exp01Ok = false;
                            failures.Add($"Player humanoid skeleton not upright: headY={headBone.position.y:F2}, hipsY={hipsBone.position.y:F2}");
                        }
                    }
                }

                if (uprightDot < 0.98f)
                {
                    exp01Ok = false;
                    failures.Add($"Player not upright: dot={uprightDot:F3}");
                }
                if (feetDelta > 0.30f)
                {
                    exp01Ok = false;
                    failures.Add($"Player feet not grounded: delta={feetDelta:F3}");
                }
                if (!boundsUpright)
                {
                    exp01Ok = false;
                    failures.Add($"Player bounds not upright: size=({charBounds.size.x:F2},{charBounds.size.y:F2},{charBounds.size.z:F2}), minY={charBounds.min.y:F2}, groundY={player.GroundWorldY:F2}");
                }
                characterUprightVerified = uprightDot >= 0.98f && feetDelta <= 0.30f && boundsUpright && skeletonUpright;
            }

            // =========================================================================
            // PHASE 2: Real Input Camera Turn, On-Foot Locomotion & 7-State Chinese Terminal Cycling
            // =========================================================================
            if (player != null && mainCam != null)
            {
                player.SnapCameraImmediate();
                yield return null;
                camYawBefore = mainCam.transform.eulerAngles.y;
                Vector3 camForwardBefore = mainCam.transform.forward;

                for (int f = 0; f < 6; f++)
                {
                    InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(65f, -6f) });
                    yield return null;
                }
                InputSystem.QueueStateEvent(_mouse, new MouseState { delta = Vector2.zero });
                for (int f = 0; f < 4; f++)
                {
                    yield return null;
                }

                camYawAfter = mainCam.transform.eulerAngles.y;
                camYawDeltaDeg = Mathf.Abs(Mathf.DeltaAngle(camYawBefore, camYawAfter));
                camForwardAngleDeg = Vector3.Angle(camForwardBefore, mainCam.transform.forward);
                cameraTurnVerified = camYawDeltaDeg >= 10f && camForwardAngleDeg >= 10f;
                if (!cameraTurnVerified)
                {
                    exp02Ok = false;
                    failures.Add($"Real mouse delta camera turn insufficient: yawDelta={camYawDeltaDeg:F2}deg, forwardAngle={camForwardAngleDeg:F2}deg");
                }

                // Restore neutral forward yaw so W-key avenue walk proceeds along the open main boulevard
                player.SetCameraAngles(0f, 14f);
                yield return null;
            }

            if (player != null)
            {
                Vector3 walkStart = player.transform.position;
                yield return HoldKeysFixedFrames(_keyboard, new[] { Key.W }, 22);
                walkedMeters = Vector3.Distance(new Vector3(walkStart.x, 0f, walkStart.z), new Vector3(player.transform.position.x, 0f, player.transform.position.z));
                if (walkedMeters < 0.6f)
                {
                    exp02Ok = false;
                    failures.Add($"Real W-key walking displacement too small: {walkedMeters:F2}m");
                }

                float standH = player.Controller.height;
                yield return TapKey(_keyboard, Key.C);
                bool crouchedOk = player.IsCrouching && player.Controller.height < standH - 0.1f;
                if (!crouchedOk)
                {
                    exp02Ok = false;
                    failures.Add($"Real C-key crouch failed: crouching={player.IsCrouching}, h={player.Controller.height:F2}");
                }
                yield return TapKey(_keyboard, Key.C);
                bool uncrouchedOk = !player.IsCrouching;
                if (!uncrouchedOk)
                {
                    exp02Ok = false;
                    failures.Add("Real C-key uncrouch failed.");
                }
                crouchVerified = crouchedOk && uncrouchedOk;
            }

            // Cycle all 7 UI states via real InputSystem keys + ESC returns,
            // including on-foot conflict input blocking & control/camera recovery.
            bool onFootFocusOk = true;
            yield return VerifyUiFocusConflictAndRecovery(coord, ui, bootstrap, failures, driving: false, "OnFoot TacticalMap Focus", ok => onFootFocusOk = ok);
            if (!onFootFocusOk)
            {
                exp01Ok = false;
                exp03Ok = false;
            }

            yield return TapKey(_keyboard, Key.Tab);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open SafehouseTerminal (Tab)", UiScreenState.SafehouseTerminal, false, false, 0f)) exp03Ok = false;
            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Close SafehouseTerminal (ESC)", UiScreenState.GameplayHud, false, true, 1f)) exp03Ok = false;

            yield return TapKey(_keyboard, Key.G);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open GarageAndLoadout (G)", UiScreenState.GarageAndLoadout, false, false, 0f)) exp03Ok = false;
            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Close GarageAndLoadout (ESC)", UiScreenState.GameplayHud, false, true, 1f)) exp03Ok = false;

            yield return TapKey(_keyboard, Key.B);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open BlackMarketAndFactions (B)", UiScreenState.BlackMarketAndFactions, false, false, 0f)) exp03Ok = false;
            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Close BlackMarketAndFactions (ESC)", UiScreenState.GameplayHud, false, true, 1f)) exp03Ok = false;

            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open PauseMenu (ESC)", UiScreenState.PauseMenu, false, false, 0f)) exp03Ok = false;
            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Close PauseMenu (ESC)", UiScreenState.GameplayHud, false, true, 1f)) exp03Ok = false;

            // World terminal E-key integration inside Safehouse
            InteractableTerminalTrigger launderTerm = null;
            for (int i = 0; i < coord.WorldTerminals.Count; i++)
            {
                if (coord.WorldTerminals[i].Kind == TerminalKind.LaunderTerminal)
                {
                    launderTerm = coord.WorldTerminals[i];
                    break;
                }
            }
            if (launderTerm != null && player != null)
            {
                PositionPlayer(player, launderTerm.transform.position + new Vector3(0f, 0.05f, 1.1f), 0f);
                Physics.SyncTransforms();
                yield return null;
                yield return TapKey(_keyboard, Key.E);
                worldTerminalOpened = VerifyFocus(failures, ui, bootstrap.FocusState, "World LaunderTerminal E-key open", UiScreenState.SafehouseTerminal, false, false, 0f);
                if (!worldTerminalOpened) exp03Ok = false;
                yield return TapKey(_keyboard, Key.Escape);
                if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Close World LaunderTerminal (ESC)", UiScreenState.GameplayHud, false, true, 1f)) exp03Ok = false;
            }

            // =========================================================================
            // PHASE 3: Multi-Stage Contract Chain (Full Stealth Completion + Assault Abort)
            // =========================================================================
            yield return TapKey(_keyboard, Key.M);
            dirtyBeforeContract = coord.Session.Ledger.Dirty;
            var acceptConvoyBtn = coord.TacticalPanel.GetAcceptButton("contract_convoy_heist");
            if (acceptConvoyBtn == null)
            {
                exp04Ok = false;
                failures.Add("Missing Accept button for contract_convoy_heist.");
            }
            else
            {
                // Double-click to verify burst idempotency
                acceptConvoyBtn.onClick.Invoke();
                acceptConvoyBtn.onClick.Invoke();
                yield return null;
            }
            yield return TapKey(_keyboard, Key.Escape);

            if (!coord.ContractOrchestrator.HasActiveWorldContract || coord.ContractOrchestrator.CurrentObjective == null)
            {
                exp04Ok = false;
                failures.Add("TacticalMapContractPanel accept did not spawn ContractWorldOrchestrator world objective.");
            }
            else if (player != null)
            {
                // Stage 1: Preparation -> Execution (Stealth)
                PositionPlayer(player, coord.ContractOrchestrator.CurrentObjective.WorldPosition + new Vector3(0.4f, 0.05f, 0f), 0f);
                Physics.SyncTransforms();
                yield return TapKey(_keyboard, Key.E);

                // Stage 2: Execution (Crouch Stealth Loot) -> Escape
                yield return TapKey(_keyboard, Key.C);
                PositionPlayer(player, coord.ContractOrchestrator.CurrentObjective.WorldPosition + new Vector3(0.4f, 0.05f, 0f), 0f);
                Physics.SyncTransforms();
                yield return TapKey(_keyboard, Key.E);
                yield return TapKey(_keyboard, Key.C);

                // Stage 3: Escape -> Settlement
                PositionPlayer(player, coord.ContractOrchestrator.CurrentObjective.WorldPosition + new Vector3(0.4f, 0.05f, 0f), 0f);
                Physics.SyncTransforms();
                yield return TapKey(_keyboard, Key.E);

                // Stage 4: Safehouse Drop-off -> Completed & Settled
                PositionPlayer(player, coord.ContractOrchestrator.CurrentObjective.WorldPosition + new Vector3(0.4f, 0.05f, 0f), 0f);
                Physics.SyncTransforms();
                yield return TapKey(_keyboard, Key.E);

                dirtyAfterContract = coord.Session.Ledger.Dirty;
                if (coord.Session.Contracts.HasActiveContract || coord.Session.Ledger.Escrow != 0 || dirtyAfterContract <= dirtyBeforeContract)
                {
                    exp04Ok = false;
                    failures.Add($"Contract completion settlement mismatch: active={coord.Session.Contracts.HasActiveContract}, escrow={coord.Session.Ledger.Escrow}, dirtyBefore={dirtyBeforeContract}, dirtyAfter={dirtyAfterContract}");
                }
                if (coord.ContractOrchestrator.ActiveSpawnedObjectCount != 0)
                {
                    exp04Ok = false;
                    failures.Add($"Contract left {coord.ContractOrchestrator.ActiveSpawnedObjectCount} world remnants after completion.");
                }
            }

            // Second contract: Assault alarm + UI Abort settlement + zero world remnants
            yield return TapKey(_keyboard, Key.M);
            coord.TacticalPanel.GetAcceptButton("contract_dock_infiltration")?.onClick.Invoke();
            yield return null;
            yield return TapKey(_keyboard, Key.Escape);

            coord.ContractOrchestrator.BeginContractExecution(ContractApproach.Assault, "E2EAssaultBranch");
            if (!coord.ContractOrchestrator.IsAlarmActive || coord.WantedDirector.CurrentWantedLevel < 2)
            {
                exp04Ok = false;
                failures.Add($"Assault branch did not trigger alarm/wanted: alarm={coord.ContractOrchestrator.IsAlarmActive}, wanted={coord.WantedDirector.CurrentWantedLevel}");
            }

            int streetGuildRepBeforeAbort = coord.Session.Factions.GetReputation("street_guild");
            yield return TapKey(_keyboard, Key.M);
            coord.TacticalPanel.AbortActiveContractButton.onClick.Invoke();
            yield return null;
            yield return TapKey(_keyboard, Key.Escape);

            if (coord.Session.Contracts.HasActiveContract || coord.Session.Ledger.Escrow != 0 || coord.ContractOrchestrator.ActiveSpawnedObjectCount != 0)
            {
                exp04Ok = false;
                failures.Add($"UI contract abort failed to settle/cleanup: active={coord.Session.Contracts.HasActiveContract}, escrow={coord.Session.Ledger.Escrow}, objs={coord.ContractOrchestrator.ActiveSpawnedObjectCount}");
            }
            if (coord.Session.Factions.GetReputation("street_guild") >= streetGuildRepBeforeAbort)
            {
                exp04Ok = false;
                failures.Add("Faction reputation did not decrease on contract abort.");
            }

            // =========================================================================
            // PHASE 4: Gunfight, Reload Conservation & Wanted Pursuit Escape
            // =========================================================================
            coord.WeaponCombat.SetReloadDuration(0.12f);
            PositionPlayer(player, new Vector3(0f, 0.05f, -14f), 0f);
            Physics.SyncTransforms();
            yield return null;

            yield return TapKey(_keyboard, Key.Digit2);
            yield return TapKey(_keyboard, Key.Digit1);
            if (coord.WeaponCombat.ActiveWeapon == null || coord.WeaponCombat.ActiveWeapon.WeaponId != "wpn_ak47")
            {
                exp02Ok = false;
                failures.Add($"Weapon switch to AK-47 failed: active={coord.WeaponCombat.ActiveWeapon?.WeaponId}");
            }

            Camera aimCam = player.FollowCamera ?? Camera.main;
            _dummyTargetGo = new GameObject("E2E_CombatTarget");
            _dummyTargetGo.transform.position = aimCam.transform.position + aimCam.transform.forward * 8.5f - Vector3.up * 1.1f;
            var cap = _dummyTargetGo.AddComponent<CapsuleCollider>();
            cap.height = 2.2f;
            cap.radius = 0.75f;
            cap.center = new Vector3(0f, 1.1f, 0f);
            var targetActor = _dummyTargetGo.AddComponent<CombatTargetActor>();
            targetActor.Initialize("e2e_target", "Hostile", 200, 1.1f);
            Physics.SyncTransforms();

            int magBefore = coord.WeaponCombat.ActiveWeapon.MagazineAmmo;
            int reserveBefore = coord.WeaponCombat.ActiveWeapon.ReserveAmmo;
            yield return HoldMouseButtons(_mouse, rightButton: true, leftButton: true, fixedFrames: 10);

            shotsFired = coord.WeaponCombat.ShotsFiredCount;
            hitsLanded = coord.WeaponCombat.HitsLandedCount;
            if (shotsFired < 1 || hitsLanded < 1 || coord.WeaponCombat.ActiveWeapon.MagazineAmmo >= magBefore)
            {
                exp02Ok = false;
                failures.Add($"Real mouse combat failed: shots={shotsFired}, hits={hitsLanded}, mag={coord.WeaponCombat.ActiveWeapon.MagazineAmmo}/{magBefore}");
            }

            yield return TapKey(_keyboard, Key.R);
            var reloadRes = coord.WeaponCombat.LastReloadResult;
            reloadConserved = reloadRes != null && reloadRes.Reloaded
                && reloadRes.LoadedIntoMag == reloadRes.DeductedFromReserve
                && coord.WeaponCombat.ActiveWeapon.ReserveAmmo == reserveBefore - reloadRes.DeductedFromReserve;
            if (!reloadConserved)
            {
                exp02Ok = false;
                failures.Add($"Real R-key reload conservation failed: reloaded={reloadRes?.Reloaded}, loaded={reloadRes?.LoadedIntoMag}, deducted={reloadRes?.DeductedFromReserve}");
            }

            UnityEngine.Object.Destroy(_dummyTargetGo);
            _dummyTargetGo = null;

            // Escape active wanted pursuit cleanly
            if (coord.WantedDirector.ActivePoliceVehicleCount < 1 || coord.WantedDirector.ActiveSwatCount < 1)
            {
                exp02Ok = false;
                failures.Add($"Expected active police pursuit units while wanted: cars={coord.WantedDirector.ActivePoliceVehicleCount}, swat={coord.WantedDirector.ActiveSwatCount}");
            }

            coord.WantedDirector.SetPoliceSightRange(10f);
            coord.WantedDirector.SetDecaySpeedMultiplier(140f);
            PositionPlayer(player, new Vector3(72f, NeonDistrictWorldBuilder.SidewalkHeight + 0.05f, -72f), 0f);
            Physics.SyncTransforms();

            int escapeFrames = 0;
            while (coord.WantedDirector.CurrentWantedLevel > 0 && escapeFrames < 140)
            {
                escapeFrames++;
                yield return new WaitForFixedUpdate();
            }
            wantedCleared = coord.WantedDirector.CurrentWantedLevel == 0 && coord.WantedDirector.ActivePoliceVehicleCount == 0;
            if (!wantedCleared)
            {
                exp02Ok = false;
                failures.Add($"Wanted escape did not clear pursuit: wanted={coord.WantedDirector.CurrentWantedLevel}, cars={coord.WantedDirector.ActivePoliceVehicleCount}");
            }
            coord.WantedDirector.SetPoliceSightRange(42f);
            coord.WantedDirector.SetDecaySpeedMultiplier(1f);

            // =========================================================================
            // PHASE 5: Black Money Laundering -> Vehicle Purchase -> Driving -> Repair & Redeem
            // =========================================================================
            yield return TapKey(_keyboard, Key.Tab);
            bankBeforeLaunder = coord.Session.Ledger.Bank;
            long dirtyBeforeLaunder = coord.Session.Ledger.Dirty;
            long launderAmt = Math.Min(5000, dirtyBeforeLaunder);
            if (launderAmt >= 100)
            {
                coord.BankPanel.SelectChannel("safehouse_terminal");
                coord.BankPanel.SetLaunderAmount(launderAmt);
                var quote = coord.BankPanel.GetCurrentLaunderQuote();
                coord.BankPanel.SubmitLaunderButton.onClick.Invoke();
                yield return null;

                bankAfterLaunder = coord.Session.Ledger.Bank;
                if (coord.Session.Ledger.Dirty != dirtyBeforeLaunder - launderAmt || bankAfterLaunder != bankBeforeLaunder + quote.EstimatedNet)
                {
                    exp04Ok = false;
                    failures.Add($"Launder mismatch: dirty={coord.Session.Ledger.Dirty}, bank={bankAfterLaunder}, expectedNet={quote.EstimatedNet}");
                }
            }
            else
            {
                exp04Ok = false;
                failures.Add($"Insufficient dirty money to test laundering: dirty={dirtyBeforeLaunder}");
            }
            yield return TapKey(_keyboard, Key.Escape);

            // Purchase & deploy veh_sedan_01 via GarageImpoundPanel (G)
            yield return TapKey(_keyboard, Key.G);
            var buySedanBtn = coord.GaragePanel.GetPurchaseButton("veh_sedan_01");
            buySedanBtn?.onClick.Invoke();
            buySedanBtn?.onClick.Invoke(); // burst idempotency
            yield return null;

            // The starter sedan can already be on the street or penalized by the earlier contract.
            if (coord.Session.Vehicles.TryGetVehicle("veh_sedan_01", out var starter))
            {
                if (starter.State == VehicleState.PoliceImpounded)
                    coord.GaragePanel.GetRedeemButton("veh_sedan_01")?.onClick.Invoke();
                else if (starter.State == VehicleState.DamagedNeedsRepair)
                    coord.GaragePanel.GetRepairButton("veh_sedan_01")?.onClick.Invoke();
                else if (starter.State == VehicleState.StreetInUse)
                    coord.GaragePanel.GetParkButton("veh_sedan_01")?.onClick.Invoke();
                yield return null;
            }
            coord.GaragePanel.GetDeployButton("veh_sedan_01")?.onClick.Invoke();
            yield return null;
            yield return TapKey(_keyboard, Key.Escape);

            if (!coord.VehicleSpawner.VerifyUniqueInstances() || !coord.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var sedan))
            {
                exp04Ok = false;
                failures.Add("veh_sedan_01 failed to spawn uniquely after UI purchase/deploy.");
            }
            else
            {
                Vector3 roadPos = new Vector3(4.0f, 0.06f, -34f);
                sedan.TeleportAndReset(roadPos, 0f);
                PositionPlayer(player, roadPos + new Vector3(-2.3f, 0.05f, 0f), 0f);
                Physics.SyncTransforms();
                yield return null;
                yield return new WaitForFixedUpdate();

                // Mount via real E key
                bool foundSedan = coord.VehicleMount.TryGetMountCandidate(out var candidate) && candidate.Root == sedan.gameObject;
                bool eReceived = false;
                yield return TapKey(_keyboard, Key.E, () => eReceived = Keyboard.current == _keyboard && _keyboard.eKey.isPressed);
                yield return null;
                if (!eReceived || !foundSedan || !coord.VehicleMount.IsMounted || coord.VehicleMount.CurrentVehicle != sedan ||
                    !ui.GameplayHud.DrivingPanelRoot.activeSelf)
                {
                    exp02Ok = false;
                    failures.Add($"Real E-key mount or HUD driving telemetry failed: E={eReceived}, candidate={candidate.Root}, " +
                        $"state={sedan.CurrentState}, durability={sedan.Durability}, distance={candidate.Distance:F2}, " +
                        $"ui={ui.CurrentState}, rejected={coord.VehicleMount.LastRejectionCode}, mounted={coord.VehicleMount.IsMounted}, " +
                        $"car={coord.VehicleMount.CurrentVehicle}, expected={sedan}, hudDriving={ui.GameplayHud.DrivingPanelRoot.activeSelf}");
                }

                // Drive forward with W + LeftShift (Nitro)
                Vector3 driveStart = sedan.transform.position;
                int inputSteps = 0, boostSteps = 0;
                float peakSpeed = 0f;
                yield return HoldKeysFixedFrames(_keyboard, new[] { Key.W, Key.LeftShift }, 30, () =>
                {
                    if (Keyboard.current == _keyboard && _keyboard.wKey.isPressed && _keyboard.leftShiftKey.isPressed)
                        inputSteps++;
                    if (sedan.IsNitroActive) boostSteps++;
                    peakSpeed = Mathf.Max(peakSpeed, sedan.CurrentSpeedMps);
                });
                drivenMeters = Vector3.Distance(new Vector3(driveStart.x, 0f, driveStart.z), new Vector3(sedan.transform.position.x, 0f, sedan.transform.position.z));
                if (inputSteps == 0 || boostSteps == 0 || drivenMeters < 1.8f)
                {
                    exp02Ok = false;
                    failures.Add($"Real W+Shift driving: input={inputSteps}/30, nitro={boostSteps}/30, controlled={sedan.IsPlayerControlled}, peak={peakSpeed:F2}m/s, displacement={drivenMeters:F2}m (minimum 1.8m)");
                }

                // Verify driving-state UI open/close blocks conflicting inputs and restores driving control & chase camera
                bool drivingFocusOk = true;
                yield return VerifyUiFocusConflictAndRecovery(coord, ui, bootstrap, failures, driving: true, "Driving TacticalMap Focus", ok => drivingFocusOk = ok);
                if (!drivingFocusOk)
                {
                    exp01Ok = false;
                    exp03Ok = false;
                }

                // Dismount via real E key
                yield return WaitFixedFrames(18);
                yield return TapKey(_keyboard, Key.E);
                if (coord.VehicleMount.IsMounted)
                {
                    exp02Ok = false;
                    failures.Add("Real E-key dismount failed.");
                }

                // Fatal damage -> DamagedNeedsRepair -> Repair via GarageImpoundPanel
                sedan.ApplyImpactDamage(sedan.MaxDurability + 10, "E2ECrash");
                coord.VehicleSpawner.SyncWithRegistry();
                yield return TapKey(_keyboard, Key.G);
                coord.GaragePanel.GetRepairButton("veh_sedan_01")?.onClick.Invoke();
                yield return null;
                if (!coord.Session.Vehicles.TryGetVehicle("veh_sedan_01", out var recAfterRepair) || recAfterRepair.State != VehicleState.GarageParked)
                {
                    exp04Ok = false;
                    failures.Add($"Vehicle repair via UI failed: state={recAfterRepair?.State}");
                }

                // Impound -> PoliceImpounded -> Redeem via GarageImpoundPanel
                coord.Session.Vehicles.ImpoundVehicle("veh_sedan_01", "E2EImpound");
                coord.VehicleSpawner.SyncWithRegistry();
                coord.GaragePanel.Refresh();
                coord.GaragePanel.GetRedeemButton("veh_sedan_01")?.onClick.Invoke();
                yield return null;
                if (!coord.Session.Vehicles.TryGetVehicle("veh_sedan_01", out var recAfterRedeem) || recAfterRedeem.State != VehicleState.GarageParked)
                {
                    exp04Ok = false;
                    failures.Add($"Vehicle redeem via UI failed: state={recAfterRedeem?.State}");
                }
                yield return TapKey(_keyboard, Key.Escape);
            }

            // =========================================================================
            // PHASE 6: Multi-Slot Save/Load, SHA-256 Tamper Rollback & F9 All-Green Audit
            // =========================================================================
            yield return TapKey(_keyboard, Key.Escape);
            if (!VerifyFocus(failures, ui, bootstrap.FocusState, "Open PauseMenu for Save/Load", UiScreenState.PauseMenu, false, false, 0f)) exp03Ok = false;

            // Save slot 1 twice so healthy .bak backup is rotated
            ui.PauseMenu.GetSaveSlotButton(1).onClick.Invoke();
            yield return null;
            ui.PauseMenu.GetSaveSlotButton(1).onClick.Invoke();
            yield return null;

            bankBeforeTamper = coord.Session.Ledger.Bank;
            string slot1Primary = coord.Session.SaveStore.GetPrimaryPath(1);
            if (!File.Exists(slot1Primary) || !File.Exists(coord.Session.SaveStore.GetBackupPath(1)))
            {
                exp04Ok = false;
                failures.Add("Slot 1 primary or rotated backup file missing after two saves.");
            }
            else
            {
                // Tamper primary save JSON -> Load via PauseMenu must roll back cleanly to healthy backup
                File.WriteAllText(slot1Primary, File.ReadAllText(slot1Primary).Replace("\"bank\":", "\"bank\":999999999, \"tampered\":"));
                coord.RefreshSaveSlotViews();
                ui.PauseMenu.GetLoadSlotButton(1).onClick.Invoke();
                yield return null;

                tamperLoadStatus = coord.Session.LastLoadStatus.ToString();
                bankAfterRollback = coord.Session.Ledger.Bank;
                if (coord.Session.LastLoadStatus != SaveLoadStatus.RolledBackToBackup)
                {
                    exp04Ok = false;
                    failures.Add($"Expected RolledBackToBackup on tampered Slot 1 load, got {coord.Session.LastLoadStatus}");
                }
                if (bankAfterRollback != bankBeforeTamper)
                {
                    exp04Ok = false;
                    failures.Add($"Tampered bank value leaked or backup mismatch: expected={bankBeforeTamper}, actual={bankAfterRollback}");
                }
            }

            // Save healthy Slot 2 and open F9 Audit Inspector via real F9 key
            if (ui.CurrentState != UiScreenState.GameplayHud)
            {
                yield return TapKey(_keyboard, Key.Escape);
            }
            coord.SaveToSlot(2, "E2E健康终档");

            yield return TapKey(_keyboard, Key.F9);
            bool f9OpenedOk = VerifyFocus(failures, ui, bootstrap.FocusState, "Open F9 Audit Inspector", UiScreenState.GameplayHud, true, false, 1f);
            if (!f9OpenedOk) exp03Ok = false;

            f9AllGreen = coord.F9Panel.IsVisible && coord.F9Panel.IsAllChecksGreen && coord.F9Panel.IsLedgerConservedGreen && coord.F9Panel.IsReplayConsistentGreen
                && coord.F9Panel.DisplayedLedgerText.Contains("差额 ¥0")
                && coord.F9Panel.DisplayedReplayText.Contains("重演完全一致");
            if (!coord.F9Panel.IsVisible || !coord.F9Panel.IsAllChecksGreen || !coord.F9Panel.IsLedgerConservedGreen || !coord.F9Panel.IsReplayConsistentGreen)
            {
                exp04Ok = false;
                failures.Add($"F9 Audit failed all-green check: visible={coord.F9Panel.IsVisible}, all={coord.F9Panel.IsAllChecksGreen}, ledger={coord.F9Panel.IsLedgerConservedGreen}, replay={coord.F9Panel.IsReplayConsistentGreen}");
            }
            if (!coord.F9Panel.DisplayedLedgerText.Contains("差额 ¥0") || !coord.F9Panel.DisplayedReplayText.Contains("重演完全一致"))
            {
                exp04Ok = false;
                failures.Add($"F9 display missing green badges.\nLedger: {coord.F9Panel.DisplayedLedgerText}\nReplay: {coord.F9Panel.DisplayedReplayText}");
            }

            // Collapse F9 via real F9 key
            yield return TapKey(_keyboard, Key.F9);
            bool f9ClosedOk = VerifyFocus(failures, ui, bootstrap.FocusState, "Collapse F9 Audit Inspector", UiScreenState.GameplayHud, false, true, 1f);
            if (!f9ClosedOk) exp03Ok = false;
            f9ToggleVerified = f9OpenedOk && f9ClosedOk;

            WriteRuntimeProof(
                projectRoot, visualQaDir, buildOk, bootOk, failures,
                pawnVisible, characterUprightVerified, cameraTurnVerified, hudCrisp, verifiedPlayerShotPath,
                savedScreenshots,
                exp01Ok, exp02Ok, exp03Ok, exp04Ok,
                districtAnchorCount, trafficCount, pedestrianCount, worldTerminalCount, activePlayerRenderers,
                uprightDot, feetDelta, charBoundsSize,
                camYawBefore, camYawAfter, camYawDeltaDeg, camForwardAngleDeg, walkedMeters, crouchVerified,
                shotsFired, hitsLanded, reloadConserved, wantedCleared, drivenMeters,
                hudCrispTextCount, worldTerminalOpened, f9ToggleVerified,
                dirtyBeforeContract, dirtyAfterContract, bankBeforeLaunder, bankAfterLaunder,
                bankBeforeTamper, bankAfterRollback, tamperLoadStatus, f9AllGreen);

            Assert.IsEmpty(failures, "FullEndToEndLoopPlayModeTests failures:\n" + string.Join("\n", failures));
        }

        private void EnsureInputDevices()
        {
            _keyboard = Keyboard.current;
            if (_keyboard == null)
            {
                _keyboard = InputSystem.AddDevice<Keyboard>();
                _createdKeyboard = true;
            }
            _keyboard.MakeCurrent();

            _mouse = Mouse.current;
            if (_mouse == null)
            {
                _mouse = InputSystem.AddDevice<Mouse>();
                _createdMouse = true;
            }
            _mouse.MakeCurrent();
        }

        private static bool VerifyFocus(
            List<string> failures,
            UiStateMachineController ui,
            RuntimeFocusState focus,
            string stage,
            UiScreenState expectedState,
            bool expectedAudit,
            bool expectedLocked,
            float expectedTimeScale)
        {
            int beforeCount = failures.Count;
            CursorLockMode expectedLock = expectedLocked ? CursorLockMode.Locked : CursorLockMode.None;
            bool expectedVisible = !expectedLocked;

            if (ui.CurrentState != expectedState)
            {
                failures.Add($"[{stage}] State mismatch: expected={expectedState}, actual={ui.CurrentState}");
            }
            if (ui.IsAuditOverlayVisible != expectedAudit)
            {
                failures.Add($"[{stage}] AuditOverlay mismatch: expected={expectedAudit}, actual={ui.IsAuditOverlayVisible}");
            }
            if (ui.GetVisibleScreenCount() != 1)
            {
                failures.Add($"[{stage}] Exclusive screen violation: visibleCount={ui.GetVisibleScreenCount()}");
            }
            if (ui.DesiredCursorLockMode != expectedLock || (focus != null && focus.DesiredCursorLockMode != expectedLock))
            {
                failures.Add($"[{stage}] CursorLockMode mismatch: expected={expectedLock}, ui={ui.DesiredCursorLockMode}, focus={focus?.DesiredCursorLockMode}");
            }
            if (ui.IsGameplayInputEnabled != expectedLocked || (focus != null && focus.IsGameplayInputEnabled != expectedLocked))
            {
                failures.Add($"[{stage}] IsGameplayInputEnabled mismatch: expected={expectedLocked}, ui={ui.IsGameplayInputEnabled}, focus={focus?.IsGameplayInputEnabled}");
            }
            if (Cursor.visible != expectedVisible)
            {
                failures.Add($"[{stage}] Cursor.visible mismatch: expected={expectedVisible}, actual={Cursor.visible}");
            }
            if (!Mathf.Approximately(Time.timeScale, expectedTimeScale))
            {
                failures.Add($"[{stage}] Time.timeScale mismatch: expected={expectedTimeScale}, actual={Time.timeScale}");
            }
            return failures.Count == beforeCount;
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

        private static Bounds MeasureVisiblePose(Renderer[] renderers)
        {
            // Culling bounds can lag the rig. Sample the posed vertices in world space.
            var bounds = new Bounds();
            bool initialized = false;
            var mesh = new Mesh();
            try
            {
                foreach (var renderer in renderers)
                {
                    if (!renderer || !renderer.enabled) continue;
                    Bounds part = renderer.bounds;
                    if (renderer is SkinnedMeshRenderer skin && skin.sharedMesh)
                    {
                        skin.BakeMesh(mesh, false);
                        var vertices = mesh.vertices;
                        if (vertices.Length == 0) continue;
                        var matrix = skin.transform.localToWorldMatrix;
                        part = new Bounds(matrix.MultiplyPoint3x4(vertices[0]), Vector3.zero);
                        for (int i = 1; i < vertices.Length; i++)
                            part.Encapsulate(matrix.MultiplyPoint3x4(vertices[i]));
                    }
                    if (initialized) bounds.Encapsulate(part);
                    else bounds = part;
                    initialized = true;
                }
                return bounds;
            }
            finally
            {
                UnityEngine.Object.Destroy(mesh);
            }
        }

        private static IEnumerator WaitFixedFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator ClickButton(
            Mouse mouse,
            Button button,
            string expectedLabel,
            List<string> failures,
            string stage,
            Action<bool> onResult = null)
        {
            if (button == null)
            {
                failures.Add($"[{stage}] Target button missing ({expectedLabel}).");
                onResult?.Invoke(false);
                yield break;
            }

            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)button.transform;
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            int clicks = 0;
            UnityEngine.Events.UnityAction onClick = () => clicks++;
            button.onClick.AddListener(onClick);
            try
            {
                var state = new MouseState { position = point };
                InputSystem.QueueStateEvent(mouse, state);
                yield return null;
                InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left));
                yield return null;
                bool pressed = mouse.leftButton.isPressed;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;

                var labelText = button.GetComponentInChildren<Text>(true);
                bool labelOk = labelText != null && !string.IsNullOrEmpty(labelText.text) && labelText.text.Contains(expectedLabel);
                bool ok = labelOk && pressed && !mouse.leftButton.isPressed && clicks == 1;
                if (!ok)
                {
                    failures.Add($"[{stage}] Real pointer click failed for '{expectedLabel}': label='{labelText?.text}', point={point}, pressed={pressed}, released={!mouse.leftButton.isPressed}, clicks={clicks}");
                }
                onResult?.Invoke(ok);
            }
            finally
            {
                if (button != null)
                {
                    button.onClick.RemoveListener(onClick);
                }
            }
        }

        private IEnumerator VerifyUiFocusConflictAndRecovery(
            GameRuntimeCoordinator coord,
            UiStateMachineController ui,
            NeonDistrictBootstrap bootstrap,
            List<string> failures,
            bool driving,
            string stagePrefix,
            Action<bool> onResult = null)
        {
            int beforeCount = failures.Count;
            var player = bootstrap?.PlayerRig;
            var car = coord?.VehicleMount?.CurrentVehicle;
            var cam = player != null && player.FollowCamera != null ? player.FollowCamera : Camera.main;
            if (player == null || cam == null || (driving && (!coord.VehicleMount.IsMounted || car == null)))
            {
                failures.Add($"[{stagePrefix}] Missing actor or camera for focus check (driving={driving}, mounted={coord?.VehicleMount?.IsMounted}, car={car}).");
                onResult?.Invoke(false);
                yield break;
            }

            Transform actor = driving ? car.transform : player.transform;
            Transform camTransform = cam.transform;

            yield return TapKey(_keyboard, Key.M);
            VerifyFocus(failures, ui, bootstrap.FocusState, $"{stagePrefix} Open TacticalMap (M)", UiScreenState.TacticalMapAndContracts, false, false, 0f);

            Vector3 blockedStartPos = actor.position;
            Quaternion blockedStartRot = camTransform.rotation;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.W, Key.E, Key.C));
            InputSystem.QueueDeltaStateEvent(_mouse.delta, new Vector2(180f, 0f));
            yield return null;
            if (!_keyboard.wKey.isPressed || !_keyboard.eKey.isPressed || !_keyboard.cKey.isPressed)
            {
                failures.Add($"[{stagePrefix}] Conflicting W/E/C input did not arrive while UI focused (driving={driving}).");
            }
            float blockedDelta = _mouse.delta.ReadValue().x;
            yield return new WaitForSecondsRealtime(0.15f);
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            if (blockedDelta < 100f ||
                Vector3.Distance(blockedStartPos, actor.position) > 0.01f ||
                Quaternion.Angle(blockedStartRot, camTransform.rotation) > 0.5f ||
                coord.VehicleMount.IsMounted != driving ||
                (!driving && player.IsCrouching))
            {
                failures.Add($"[{stagePrefix}] Conflicting input leaked while UI open (driving={driving}, delta={blockedDelta:F1}, moved={Vector3.Distance(blockedStartPos, actor.position):F3}m, angle={Quaternion.Angle(blockedStartRot, camTransform.rotation):F2}deg, mounted={coord.VehicleMount.IsMounted}, crouch={player.IsCrouching}).");
            }

            yield return TapKey(_keyboard, Key.Escape);
            VerifyFocus(failures, ui, bootstrap.FocusState, $"{stagePrefix} Close TacticalMap (ESC)", UiScreenState.GameplayHud, false, true, 1f);
            // Align back to Dynamic Update after TapKey's WaitForFixedUpdate so QueueDeltaStateEvent is sampled on the next Update.
            yield return null;

            Vector3 recoverStartPos = actor.position;
            Quaternion recoverStartRot = camTransform.rotation;
            Vector3 recoverStartCamPos = camTransform.position;
            InputSystem.QueueStateEvent(_keyboard, driving ? new KeyboardState(Key.W, Key.LeftShift) : new KeyboardState(Key.W));
            InputSystem.QueueDeltaStateEvent(_mouse.delta, new Vector2(160f, 0f));
            yield return null;
            if (!_keyboard.wKey.isPressed || (driving && !_keyboard.leftShiftKey.isPressed))
            {
                failures.Add($"[{stagePrefix}] Recovery input did not arrive after closing UI (driving={driving}, W={_keyboard.wKey.isPressed}, Shift={_keyboard.leftShiftKey.isPressed}).");
            }
            float recoverDelta = _mouse.delta.ReadValue().x;
            if (driving)
            {
                for (int i = 0; i < 30; i++)
                {
                    yield return new WaitForFixedUpdate();
                }
            }
            else
            {
                yield return new WaitForSecondsRealtime(0.45f);
            }
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();

            float movedMeters = Vector3.ProjectOnPlane(actor.position - recoverStartPos, Vector3.up).magnitude;
            float camTurnDeg = Quaternion.Angle(recoverStartRot, camTransform.rotation);
            float camFollowMeters = Vector3.Distance(recoverStartCamPos, camTransform.position);
            float minMove = driving ? 1.5f : 0.1f;
            if (recoverDelta < 100f ||
                movedMeters < minMove ||
                camFollowMeters < 0.05f ||
                (!driving && (camTurnDeg < 3f || player.IsCrouching)) ||
                coord.VehicleMount.IsMounted != driving ||
                player.enabled == driving ||
                (driving && (!car.IsPlayerControlled || coord.VehicleMount.CurrentVehicle != car)))
            {
                failures.Add($"[{stagePrefix}] Control/camera recovery failed (driving={driving}, delta={recoverDelta:F1}, moved={movedMeters:F2}m, camTurn={camTurnDeg:F2}deg, camFollow={camFollowMeters:F2}m, mounted={coord.VehicleMount.IsMounted}, rigEnabled={player.enabled}, controlled={car?.IsPlayerControlled}).");
            }

            onResult?.Invoke(failures.Count == beforeCount);
        }

        private static IEnumerator TapKey(Keyboard kb, Key key, Action sample = null)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(key));
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
            sample?.Invoke();
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
        }

        private static IEnumerator HoldKeysFixedFrames(Keyboard kb, Key[] keys, int fixedFrames, Action sample = null)
        {
            InputSystem.QueueStateEvent(kb, new KeyboardState(keys));
            yield return null;
            for (int i = 0; i < fixedFrames; i++)
            {
                yield return new WaitForFixedUpdate();
                sample?.Invoke();
            }
            InputSystem.QueueStateEvent(kb, new KeyboardState());
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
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
            InputSystem.QueueStateEvent(mouse, new MouseState());
            yield return null;
            if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
        }

        private static bool ValidateDistrictView(
            Camera cam,
            WorldBuildResult world,
            string anchorKey,
            Vector3 cameraOffset,
            List<string> failures,
            string outputPngPath,
            string relativePngPath,
            List<string> savedScreenshots,
            Vector3? lookTargetOffset = null)
        {
            if (!world.DistrictAnchors.TryGetValue(anchorKey, out var anchor) || anchor == null)
            {
                failures.Add($"District anchor [{anchorKey}] missing.");
                return false;
            }
            Vector3 camPos = anchor.position + cameraOffset;
            Vector3 lookTarget = anchor.position + (lookTargetOffset ?? Vector3.up * 2.2f);
            Quaternion camRot = Quaternion.LookRotation((lookTarget - camPos).normalized, Vector3.up);
            bool ok = CaptureAndValidateView(cam, anchorKey, camPos, camRot, failures, outputPngPath, 640, 360);
            if (ok && !string.IsNullOrEmpty(relativePngPath))
            {
                savedScreenshots.Add(relativePngPath);
            }
            return ok;
        }

        private static bool CaptureAndValidateView(
            Camera cam,
            string label,
            Vector3 position,
            Quaternion rotation,
            List<string> failures,
            string outputPngPath = null,
            int width = 640,
            int height = 360)
        {
            Vector3 prevPos = cam.transform.position;
            Quaternion prevRot = cam.transform.rotation;
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            bool ok = true;

            try
            {
                cam.transform.SetPositionAndRotation(position, rotation);
                cam.targetTexture = rt;
                cam.Render();

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();

                Color32[] pixels = tex.GetPixels32();
                double sumLum = 0;
                double sumSq = 0;
                int count = 0;
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    double lum = (0.2126 * pixels[i].r + 0.7152 * pixels[i].g + 0.0722 * pixels[i].b) / 255.0;
                    sumLum += lum;
                    sumSq += lum * lum;
                    count++;
                }

                double mean = count > 0 ? sumLum / count : 0;
                double variance = count > 0 ? Math.Max(0, (sumSq / count) - (mean * mean)) : 0;
                double stdDev = Math.Sqrt(variance);

                if (mean < 0.03)
                {
                    ok = false;
                    failures.Add($"Screenshot [{label}] appears black/blank: meanLum={mean:F4}, stdDev={stdDev:F4}");
                }
                else if (stdDev < 0.015)
                {
                    ok = false;
                    failures.Add($"Screenshot [{label}] appears flat/solid void: meanLum={mean:F4}, stdDev={stdDev:F4}");
                }

                if (!string.IsNullOrEmpty(outputPngPath))
                {
                    string dir = Path.GetDirectoryName(outputPngPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    byte[] pngBytes = ImageConversion.EncodeToPNG(tex);
                    if (pngBytes == null || pngBytes.Length == 0)
                    {
                        ok = false;
                        failures.Add($"Screenshot [{label}] PNG encoding returned empty bytes.");
                    }
                    else
                    {
                        File.WriteAllBytes(outputPngPath, pngBytes);
                    }
                }
            }
            catch (Exception ex)
            {
                ok = false;
                failures.Add($"Screenshot [{label}] threw exception: {ex.Message}");
            }
            finally
            {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                cam.transform.SetPositionAndRotation(prevPos, prevRot);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                UnityEngine.Object.Destroy(tex);
            }

            return ok;
        }

        private static string ResolveProjectRoot()
        {
            return Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        }

        private static void WriteRuntimeProof(
            string projectRoot,
            string visualQaDir,
            bool buildOk,
            bool bootOk,
            List<string> failures,
            bool pawnVisible,
            bool characterUprightVerified,
            bool cameraTurnVerified,
            bool hudCrisp,
            string playerShotPath,
            List<string> savedScreenshots,
            bool exp01Ok,
            bool exp02Ok,
            bool exp03Ok,
            bool exp04Ok,
            int districtAnchorCount,
            int trafficCount,
            int pedestrianCount,
            int worldTerminalCount,
            int activePlayerRenderers,
            float uprightDot,
            float feetDelta,
            Vector3 charBoundsSize,
            float camYawBefore,
            float camYawAfter,
            float camYawDeltaDeg,
            float camForwardAngleDeg,
            float walkedMeters,
            bool crouchVerified,
            int shotsFired,
            int hitsLanded,
            bool reloadConserved,
            bool wantedCleared,
            float drivenMeters,
            int hudCrispTextCount,
            bool worldTerminalOpened,
            bool f9ToggleVerified,
            long dirtyBeforeContract,
            long dirtyAfterContract,
            long bankBeforeLaunder,
            long bankAfterLaunder,
            long bankBeforeTamper,
            long bankAfterRollback,
            string tamperLoadStatus,
            bool f9AllGreen)
        {
            var flows = new List<RuntimeProofFlowEntry>
            {
                RuntimeProofMerger.CreateFlow(
                    "EXP-01",
                    exp01Ok,
                    "{ \"scene\": \"unloaded\", \"screenState\": \"MainMenu\", \"screenshotsSaved\": 0 }",
                    $"{{ \"districtAnchors\": {districtAnchorCount}, \"trafficCount\": {trafficCount}, \"pedestrianCount\": {pedestrianCount}, \"worldTerminals\": {worldTerminalCount}, \"playerRenderers\": {activePlayerRenderers}, \"uprightDot\": {RuntimeProofMerger.JsonFloat(uprightDot)}, \"feetDelta\": {RuntimeProofMerger.JsonFloat(feetDelta)}, \"boundsHeight\": {RuntimeProofMerger.JsonFloat(charBoundsSize.y)}, \"boundsWidth\": {RuntimeProofMerger.JsonFloat(charBoundsSize.x)}, \"boundsDepth\": {RuntimeProofMerger.JsonFloat(charBoundsSize.z)}, \"screenshotsSaved\": {savedScreenshots.Count} }}",
                    $"Cold-started NeonDistrict.unity with {districtAnchorCount} districts, {trafficCount} traffic cars, {pedestrianCount} pedestrians, upright player ({charBoundsSize.x:F2}x{charBoundsSize.y:F2}x{charBoundsSize.z:F2}m, dot={uprightDot:F3}, feetDelta={feetDelta:F3}m), and {savedScreenshots.Count} validated PNGs including {playerShotPath}."),
                RuntimeProofMerger.CreateFlow(
                    "EXP-02",
                    exp02Ok,
                    $"{{ \"camYawDeg\": {RuntimeProofMerger.JsonFloat(camYawBefore)}, \"walkedMeters\": 0, \"shotsFired\": 0, \"drivenMeters\": 0 }}",
                    $"{{ \"camYawDeg\": {RuntimeProofMerger.JsonFloat(camYawAfter)}, \"camYawDeltaDeg\": {RuntimeProofMerger.JsonFloat(camYawDeltaDeg)}, \"camForwardAngleDeg\": {RuntimeProofMerger.JsonFloat(camForwardAngleDeg)}, \"walkedMeters\": {RuntimeProofMerger.JsonFloat(walkedMeters)}, \"crouchVerified\": {RuntimeProofMerger.JsonBool(crouchVerified)}, \"shotsFired\": {shotsFired}, \"hitsLanded\": {hitsLanded}, \"reloadConserved\": {RuntimeProofMerger.JsonBool(reloadConserved)}, \"wantedCleared\": {RuntimeProofMerger.JsonBool(wantedCleared)}, \"drivenMeters\": {RuntimeProofMerger.JsonFloat(drivenMeters)} }}",
                    $"Verified real mouse delta camera turn ({camYawDeltaDeg:F1}deg yaw / {camForwardAngleDeg:F1}deg forward), W-key walk ({walkedMeters:F2}m), C-key crouch/uncrouch, AK-47 aim+fire ({shotsFired} shots, {hitsLanded} hits), R-key reload conservation, wanted escape, and E-key mount + W+Shift driving ({drivenMeters:F2}m)."),
                RuntimeProofMerger.CreateFlow(
                    "EXP-03",
                    exp03Ok,
                    "{ \"initialState\": \"MainMenu\", \"f9Visible\": false }",
                    $"{{ \"statesVerified\": 7, \"hudCrisp\": {RuntimeProofMerger.JsonBool(hudCrisp)}, \"hudCrispTextCount\": {hudCrispTextCount}, \"worldTerminalOpened\": {RuntimeProofMerger.JsonBool(worldTerminalOpened)}, \"f9ToggleVerified\": {RuntimeProofMerger.JsonBool(f9ToggleVerified)} }}",
                    $"Verified MainMenu ESC guard, NewGame->GameplayHud, modern UGUI Chinese HUD ({hudCrispTextCount} crisp dynamic-font texts), all 7 UI/terminal states via real M/Tab/G/B/ESC/E keys with exclusive focus/cursor/timeScale sync, and F9 open/collapse."),
                RuntimeProofMerger.CreateFlow(
                    "EXP-04",
                    exp04Ok,
                    $"{{ \"dirtyBeforeContract\": {dirtyBeforeContract}, \"bankBeforeLaunder\": {bankBeforeLaunder}, \"bankBeforeTamper\": {bankBeforeTamper} }}",
                    $"{{ \"dirtyAfterContract\": {dirtyAfterContract}, \"bankAfterLaunder\": {bankAfterLaunder}, \"tamperLoadStatus\": {RuntimeProofMerger.JsonString(tamperLoadStatus)}, \"bankAfterRollback\": {bankAfterRollback}, \"f9AllGreen\": {RuntimeProofMerger.JsonBool(f9AllGreen)} }}",
                    $"Verified stealth contract settlement (dirty {dirtyBeforeContract}->{dirtyAfterContract}, escrow=0), assault abort cleanup & rep drop, laundering (bank {bankBeforeLaunder}->{bankAfterLaunder}), sedan buy/deploy/repair/redeem, SHA-256 tamper rollback ({tamperLoadStatus}, bank={bankAfterRollback}), and F9 all-green audit.")
            };

            RuntimeProofMerger.WriteMergedProof(
                projectRoot,
                visualQaDir,
                buildOk,
                bootOk,
                failures,
                pawnVisible,
                characterUprightVerified,
                cameraTurnVerified,
                hudCrisp,
                playerShotPath,
                savedScreenshots,
                flows);
        }
    }

    internal sealed class RuntimeProofFlowEntry
    {
        public string Id;
        public bool Ok;
        public string RawJson;
    }

    internal static class RuntimeProofMerger
    {
        private static readonly string FallbackExecutionId =
            "unity-playmode-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture);

        [Serializable]
        private sealed class ExistingPlayerExperience
        {
            public bool pawnVisible;
            public bool characterUprightVerified;
            public bool cameraTurnVerified;
            public bool hudCrisp;
            public string playerShotPath;
        }

        [Serializable]
        private sealed class ExistingFlowHeader
        {
            public string id;
            public bool ok;
        }

        [Serializable]
        private sealed class ExistingProofHeader
        {
            public string commitSha;
            public string executionId;
            public bool buildOk;
            public bool bootOk;
            public bool ok;
            public string[] blockingIssues;
            public string[] screenshots;
            public ExistingPlayerExperience playerExperience;
        }

        internal static RuntimeProofFlowEntry CreateFlow(
            string id,
            bool ok,
            string beforeJson,
            string afterJson,
            string evidence)
        {
            var sb = new StringBuilder(512);
            sb.Append("{\n");
            sb.Append("      \"id\": ").Append(JsonString(id)).Append(",\n");
            sb.Append("      \"ok\": ").Append(JsonBool(ok)).Append(",\n");
            sb.Append("      \"before\": ").Append(beforeJson).Append(",\n");
            sb.Append("      \"after\": ").Append(afterJson).Append(",\n");
            sb.Append("      \"evidence\": ").Append(JsonString(evidence)).Append("\n");
            sb.Append("    }");
            return new RuntimeProofFlowEntry { Id = id, Ok = ok, RawJson = sb.ToString() };
        }

        internal static string ResolveCommitSha(string projectRoot)
        {
            string envSha = Environment.GetEnvironmentVariable("TASKFLOW_CANDIDATE_COMMIT");
            if (!string.IsNullOrWhiteSpace(envSha))
            {
                return envSha.Trim();
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = "rev-parse HEAD",
                    WorkingDirectory = projectRoot,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var proc = Process.Start(psi))
                {
                    if (proc != null)
                    {
                        string output = proc.StandardOutput.ReadToEnd()?.Trim();
                        proc.WaitForExit(3000);
                        if (proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(output))
                        {
                            return output;
                        }
                    }
                }
            }
            catch
            {
                // Fall back to reading .git/HEAD directly
            }

            try
            {
                string gitHeadPath = Path.Combine(projectRoot, ".git", "HEAD");
                if (File.Exists(gitHeadPath))
                {
                    string headContent = File.ReadAllText(gitHeadPath).Trim();
                    if (headContent.StartsWith("ref:", StringComparison.OrdinalIgnoreCase))
                    {
                        string refRel = headContent.Substring(4).Trim().Replace('/', Path.DirectorySeparatorChar);
                        string refPath = Path.Combine(projectRoot, ".git", refRel);
                        if (File.Exists(refPath))
                        {
                            string refSha = File.ReadAllText(refPath).Trim();
                            if (!string.IsNullOrWhiteSpace(refSha)) return refSha;
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(headContent))
                    {
                        return headContent;
                    }
                }
            }
            catch
            {
                // Ignore git metadata read errors
            }

            return "unknown";
        }

        internal static string ResolveExecutionId()
        {
            string envId = Environment.GetEnvironmentVariable("TASKFLOW_EXECUTION_ID");
            return !string.IsNullOrWhiteSpace(envId) ? envId.Trim() : FallbackExecutionId;
        }

        internal static string ResolveTarget()
        {
            string envTarget = Environment.GetEnvironmentVariable("TASKFLOW_TARGET");
            return !string.IsNullOrWhiteSpace(envTarget) ? envTarget.Trim() : RealisticAssetPaths.SceneAssetPath;
        }

        internal static void WriteMergedProof(
            string projectRoot,
            string visualQaDir,
            bool buildOk,
            bool bootOk,
            List<string> failures,
            bool pawnVisible,
            bool characterUprightVerified,
            bool cameraTurnVerified,
            bool hudCrisp,
            string playerShotPath,
            List<string> savedScreenshots,
            List<RuntimeProofFlowEntry> incomingFlows)
        {
            string commitSha = ResolveCommitSha(projectRoot);
            string executionId = ResolveExecutionId();
            string target = ResolveTarget();
            string proofPath = Path.Combine(visualQaDir, "runtime-proof.json");

            bool mergedBuildOk = buildOk;
            bool mergedBootOk = bootOk;
            bool mergedPawnVisible = pawnVisible;
            bool mergedUpright = characterUprightVerified;
            bool mergedCameraTurn = cameraTurnVerified;
            bool mergedHudCrisp = hudCrisp;
            string mergedPlayerShotPath = playerShotPath ?? string.Empty;

            var mergedIssues = new List<string>();
            var mergedScreenshots = new List<string>();
            var flowMap = new Dictionary<string, RuntimeProofFlowEntry>(StringComparer.Ordinal);

            if (File.Exists(proofPath))
            {
                try
                {
                    string existingJson = File.ReadAllText(proofPath);
                    var existing = JsonUtility.FromJson<ExistingProofHeader>(existingJson);
                    if (existing != null &&
                        string.Equals(existing.commitSha, commitSha, StringComparison.Ordinal) &&
                        string.Equals(existing.executionId, executionId, StringComparison.Ordinal))
                    {
                        mergedBuildOk &= existing.buildOk;
                        mergedBootOk &= existing.bootOk;
                        if (existing.playerExperience != null)
                        {
                            mergedPawnVisible &= existing.playerExperience.pawnVisible;
                            mergedUpright &= existing.playerExperience.characterUprightVerified;
                            mergedCameraTurn &= existing.playerExperience.cameraTurnVerified;
                            mergedHudCrisp &= existing.playerExperience.hudCrisp;
                            if (string.IsNullOrEmpty(mergedPlayerShotPath) &&
                                !string.IsNullOrEmpty(existing.playerExperience.playerShotPath))
                            {
                                mergedPlayerShotPath = existing.playerExperience.playerShotPath;
                            }
                        }
                        AppendUnique(mergedIssues, existing.blockingIssues);
                        AppendUnique(mergedScreenshots, existing.screenshots);

                        foreach (string rawFlow in ExtractFlowObjectJsonList(existingJson))
                        {
                            var meta = JsonUtility.FromJson<ExistingFlowHeader>(rawFlow);
                            if (meta != null && !string.IsNullOrEmpty(meta.id))
                            {
                                flowMap[meta.id] = new RuntimeProofFlowEntry
                                {
                                    Id = meta.id,
                                    Ok = meta.ok,
                                    RawJson = rawFlow
                                };
                            }
                        }
                    }
                }
                catch
                {
                    // Ignore unreadable or legacy proof files and regenerate cleanly.
                }
            }

            AppendUnique(mergedIssues, failures);
            AppendUnique(mergedScreenshots, savedScreenshots);

            if (incomingFlows != null)
            {
                for (int i = 0; i < incomingFlows.Count; i++)
                {
                    var entry = incomingFlows[i];
                    if (entry == null || string.IsNullOrEmpty(entry.Id)) continue;
                    flowMap[entry.Id] = entry;
                }
            }

            var orderedFlows = new List<RuntimeProofFlowEntry>(flowMap.Values);
            orderedFlows.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

            bool allFlowsOk = orderedFlows.Count > 0;
            for (int i = 0; i < orderedFlows.Count; i++)
            {
                if (!orderedFlows[i].Ok)
                {
                    allFlowsOk = false;
                    break;
                }
            }

            bool overallOk = mergedBuildOk && mergedBootOk && mergedIssues.Count == 0
                && allFlowsOk
                && mergedPawnVisible && mergedUpright && mergedCameraTurn && mergedHudCrisp
                && !string.IsNullOrEmpty(mergedPlayerShotPath);

            var sb = new StringBuilder(4096);
            sb.Append("{\n");
            sb.Append("  \"schemaVersion\": 1,\n");
            sb.Append("  \"runtime\": \"unity\",\n");
            sb.Append("  \"target\": ").Append(JsonString(target)).Append(",\n");
            sb.Append("  \"commitSha\": ").Append(JsonString(commitSha)).Append(",\n");
            sb.Append("  \"executionId\": ").Append(JsonString(executionId)).Append(",\n");
            sb.Append("  \"generatedAt\": ").Append(JsonString(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture))).Append(",\n");
            sb.Append("  \"buildOk\": ").Append(JsonBool(mergedBuildOk)).Append(",\n");
            sb.Append("  \"bootOk\": ").Append(JsonBool(mergedBootOk)).Append(",\n");
            sb.Append("  \"ok\": ").Append(JsonBool(overallOk)).Append(",\n");

            sb.Append("  \"blockingIssues\": [");
            for (int i = 0; i < mergedIssues.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(JsonString(mergedIssues[i]));
            }
            sb.Append("],\n");

            sb.Append("  \"playerExperience\": {\n");
            sb.Append("    \"pawnVisible\": ").Append(JsonBool(mergedPawnVisible)).Append(",\n");
            sb.Append("    \"characterUprightVerified\": ").Append(JsonBool(mergedUpright)).Append(",\n");
            sb.Append("    \"cameraTurnVerified\": ").Append(JsonBool(mergedCameraTurn)).Append(",\n");
            sb.Append("    \"hudCrisp\": ").Append(JsonBool(mergedHudCrisp)).Append(",\n");
            sb.Append("    \"playerShotPath\": ").Append(JsonString(mergedPlayerShotPath)).Append("\n");
            sb.Append("  },\n");

            sb.Append("  \"screenshots\": [");
            for (int i = 0; i < mergedScreenshots.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(JsonString(mergedScreenshots[i]));
            }
            sb.Append("],\n");

            // Keep flows as the final array so VisualProofWriter.RunFinished can append EXP-06 safely.
            sb.Append("  \"flows\": [\n");
            for (int i = 0; i < orderedFlows.Count; i++)
            {
                sb.Append("    ").Append(orderedFlows[i].RawJson);
                sb.Append(i < orderedFlows.Count - 1 ? ",\n" : "\n");
            }
            sb.Append("  ]\n");
            sb.Append("}\n");

            File.WriteAllText(proofPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        private static void AppendUnique(List<string> target, IEnumerable<string> items)
        {
            if (items == null) return;
            foreach (string item in items)
            {
                if (!string.IsNullOrEmpty(item) && !target.Contains(item))
                {
                    target.Add(item);
                }
            }
        }

        private static List<string> ExtractFlowObjectJsonList(string json)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(json)) return result;

            int depth = 0;
            bool inString = false;
            bool escaped = false;
            int arrayStart = -1;

            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (escaped) { escaped = false; continue; }
                    if (c == '\\') { escaped = true; continue; }
                    if (c == '"') { inString = false; }
                    continue;
                }

                if (c == '"')
                {
                    if (depth == 1 && i + 7 <= json.Length &&
                        string.CompareOrdinal(json, i, "\"flows\"", 0, 7) == 0)
                    {
                        int cursor = i + 7;
                        while (cursor < json.Length && char.IsWhiteSpace(json[cursor])) cursor++;
                        if (cursor < json.Length && json[cursor] == ':')
                        {
                            cursor++;
                            while (cursor < json.Length && char.IsWhiteSpace(json[cursor])) cursor++;
                            if (cursor < json.Length && json[cursor] == '[')
                            {
                                arrayStart = cursor + 1;
                                break;
                            }
                        }
                    }
                    inString = true;
                    continue;
                }

                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
            }

            if (arrayStart < 0) return result;

            int objDepth = 0;
            int objStart = -1;
            inString = false;
            escaped = false;

            for (int i = arrayStart; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    if (escaped) { escaped = false; continue; }
                    if (c == '\\') { escaped = true; continue; }
                    if (c == '"') { inString = false; }
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                    continue;
                }

                if (objDepth == 0)
                {
                    if (c == ']') break;
                    if (c == '{')
                    {
                        objStart = i;
                        objDepth = 1;
                    }
                }
                else
                {
                    if (c == '{') objDepth++;
                    else if (c == '}')
                    {
                        objDepth--;
                        if (objDepth == 0 && objStart >= 0)
                        {
                            result.Add(json.Substring(objStart, i - objStart + 1).Trim());
                            objStart = -1;
                        }
                    }
                }
            }

            return result;
        }

        internal static string JsonBool(bool value) => value ? "true" : "false";

        internal static string JsonFloat(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "0";
            return Math.Round(value, 4).ToString(CultureInfo.InvariantCulture);
        }

        internal static string JsonString(string value)
        {
            if (value == null) return "null";
            var sb = new StringBuilder(value.Length + 8);
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
