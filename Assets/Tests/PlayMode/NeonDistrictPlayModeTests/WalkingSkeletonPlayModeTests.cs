using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class WalkingSkeletonPlayModeTests
    {
        private Keyboard _testKeyboard;
        private bool _createdKeyboard;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (_createdKeyboard && _testKeyboard != null)
            {
                InputSystem.RemoveDevice(_testKeyboard);
                _testKeyboard = null;
                _createdKeyboard = false;
            }
        }

        [Test]
        public void ResourcesLoad_BakedRealisticAssetCatalog_IsPopulatedWithCompleteTemplatesWithoutEditorFallback()
        {
#if UNITY_EDITOR
            var diskFailures = new List<string>();
            ValidateBakedCatalogAssetFileOnDisk(diskFailures);
            Assert.IsEmpty(diskFailures, "Disk RealisticAssetCatalog.asset validation failed:\n" + string.Join("\n", diskFailures));
#endif

            var directCatalog = Resources.Load<RealisticAssetCatalog>(RealisticAssetPaths.CatalogResourceName);
            Assert.IsNotNull(
                directCatalog,
                $"Resources.Load<RealisticAssetCatalog>(\"{RealisticAssetPaths.CatalogResourceName}\") returned null; Assets/Resources/RealisticAssetCatalog.asset must be baked with a valid m_Script reference.");
            Assert.IsTrue(
                directCatalog.IsPopulated,
                "Baked RealisticAssetCatalog loaded via Resources.Load must satisfy IsPopulated without Editor fallback.");
            Assert.IsTrue(
                directCatalog.HasCompleteBakedTemplates,
                $"Baked RealisticAssetCatalog loaded via Resources.Load must satisfy HasCompleteBakedTemplates (urpLitShader={directCatalog.urpLitShader != null}, skyboxShader={directCatalog.skyboxPanoramicShader != null}, urpLitMat={directCatalog.urpLitTemplateMaterial != null}, urpEmissiveMat={directCatalog.urpEmissiveTemplateMaterial != null}, skyboxMat={directCatalog.skyboxPanoramicTemplateMaterial != null}).");
            Assert.IsNotNull(directCatalog.modularApartmentPrefab, "Baked catalog must include modular apartment prefab.");
            Assert.Greater(directCatalog.commercialBuildingPrefabs.Count, 0, "Baked catalog must include commercial building prefabs.");
            Assert.Greater(directCatalog.downtownBuildingPrefabs.Count, 0, "Baked catalog must include downtown building prefabs.");
            Assert.IsNotNull(directCatalog.playerCharacterPrefab, "Baked catalog must include player character prefab.");
            Assert.IsTrue(
                directCatalog.HasCoreAnimationClips,
                $"Baked RealisticAssetCatalog must satisfy HasCoreAnimationClips ({directCatalog.CountLoadedAnimationClips()}/14 clips loaded).");
            Assert.IsTrue(
                directCatalog.HasAllAnimationClips,
                $"Baked RealisticAssetCatalog must serialize all 14 character animation clips ({directCatalog.CountLoadedAnimationClips()}/14 clips loaded).");
            Assert.IsNotNull(directCatalog.idleClip, "Baked catalog must include idleClip.");
            Assert.IsNotNull(directCatalog.walkClip, "Baked catalog must include walkClip.");
            Assert.IsNotNull(directCatalog.runClip, "Baked catalog must include runClip.");
            Assert.IsNotNull(directCatalog.jumpClip, "Baked catalog must include jumpClip.");
            Assert.IsNotNull(directCatalog.inAirClip, "Baked catalog must include inAirClip.");
            Assert.IsNotNull(directCatalog.landClip, "Baked catalog must include landClip.");
            Assert.IsNotNull(directCatalog.crouchIdleClip, "Baked catalog must include crouchIdleClip.");
            Assert.IsNotNull(directCatalog.crouchWalkClip, "Baked catalog must include crouchWalkClip.");
            Assert.IsNotNull(directCatalog.rifleAimIdleClip, "Baked catalog must include rifleAimIdleClip.");
            Assert.IsNotNull(directCatalog.rifleFireClip, "Baked catalog must include rifleFireClip.");
            Assert.IsNotNull(directCatalog.pistolIdleClip, "Baked catalog must include pistolIdleClip.");
            Assert.IsNotNull(directCatalog.pistolShootClip, "Baked catalog must include pistolShootClip.");
            Assert.IsNotNull(directCatalog.pistolReloadClip, "Baked catalog must include pistolReloadClip.");
            Assert.IsNotNull(directCatalog.drivingLoopClip, "Baked catalog must include drivingLoopClip.");
            Assert.GreaterOrEqual(directCatalog.CountLoadedVehicles(), 3, "Baked catalog must include at least 3 realistic vehicles.");
            Assert.IsNotNull(directCatalog.riflePrefab, "Baked catalog must include rifle weapon prefab.");
            Assert.IsNotNull(directCatalog.pistolPrefab, "Baked catalog must include pistol weapon prefab.");
            Assert.IsNotNull(directCatalog.duskHdriTexture, "Baked catalog must include dusk HDRI texture.");
            Assert.IsTrue(directCatalog.asphaltPbr.HasAny, "Baked catalog must include asphalt PBR textures.");
            Assert.IsTrue(directCatalog.sidewalkPbr.HasAny, "Baked catalog must include sidewalk PBR textures.");
            Assert.IsNotNull(directCatalog.cityAmbienceClip, "Baked catalog must include city ambience audio clip.");
            Assert.Greater(directCatalog.footstepClips.Count, 0, "Baked catalog must include footstep audio clips.");
            Assert.IsTrue(directCatalog.footstepClips.Exists(clip => clip != null),
                "All baked footstep references are unresolved in Resources.Load.");
            foreach (var step in directCatalog.footstepClips)
            {
                Assert.IsTrue(step && step.samples > 0, "Missing or empty baked footstep clip.");
                if (!step.name.StartsWith("ConcreteStep_")) continue;
                var samples = new float[step.samples];
                Assert.IsTrue(step.GetData(samples, 0) && System.Array.Exists(samples, value => Mathf.Abs(value) > 0.01f),
                    $"No audible samples in {step.name}.");
            }
            Assert.IsNotNull(directCatalog.urpLitShader, "Baked catalog must serialize URP/Lit shader reference.");
            Assert.IsNotNull(directCatalog.skyboxPanoramicShader, "Baked catalog must serialize Skybox/Panoramic shader reference.");
            Assert.IsTrue(
                directCatalog.urpLitShader.name == "Universal Render Pipeline/Lit" ||
                directCatalog.urpLitShader.name == "Standard",
                $"Unexpected URP Lit shader in baked catalog: {directCatalog.urpLitShader.name}");
            Assert.AreEqual(
                "Skybox/Panoramic",
                directCatalog.skyboxPanoramicShader.name,
                "Baked catalog skyboxPanoramicShader must reference Skybox/Panoramic.");
            Assert.AreEqual("Template_URP_Lit", directCatalog.urpLitTemplateMaterial.name);
            Assert.AreEqual("Template_URP_Emissive", directCatalog.urpEmissiveTemplateMaterial.name);
            Assert.AreEqual("Template_Skybox_Panoramic", directCatalog.skyboxPanoramicTemplateMaterial.name);
            Assert.IsNotNull(directCatalog.urpLitTemplateMaterial.shader, "Template_URP_Lit must retain a valid shader reference.");
            Assert.IsNotNull(directCatalog.urpEmissiveTemplateMaterial.shader, "Template_URP_Emissive must retain a valid shader reference.");
            Assert.AreEqual(
                "Skybox/Panoramic",
                directCatalog.skyboxPanoramicTemplateMaterial.shader.name,
                "Template_Skybox_Panoramic must retain Skybox/Panoramic shader.");
        }

        [UnityTest]
        public IEnumerator WalkingSkeleton_EndToEnd_WorldPlayerCameraFocusAudioAndScreenshots()
        {
            var failures = new List<string>();

            // 1. Load NeonDistrict.unity via EditorSceneManager.LoadSceneInPlayMode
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
                failures.Add("NeonDistrictBootstrap failed to initialize on NeonDistrict.unity.");
                Assert.IsEmpty(failures, string.Join("\n", failures));
                yield break;
            }

            // Verify idempotency
            bootstrap.InitializeIfNeeded();

            var catalog = bootstrap.Catalog;
            var world = bootstrap.WorldResult;
            var player = bootstrap.PlayerRig;
            var focus = bootstrap.FocusState;
            var audio = bootstrap.AudioController;

            // 2. Verify RealisticAssetCatalog (disk YAML + direct Resources.Load without Editor fallback) & 4-District World
#if UNITY_EDITOR
            ValidateBakedCatalogAssetFileOnDisk(failures);
#endif
            var directBakedCatalog = Resources.Load<RealisticAssetCatalog>(RealisticAssetPaths.CatalogResourceName);
            if (directBakedCatalog == null)
            {
                failures.Add($"Resources.Load<RealisticAssetCatalog>(\"{RealisticAssetPaths.CatalogResourceName}\") returned null (hollow or unbaked asset).");
            }
            else
            {
                if (!directBakedCatalog.IsPopulated)
                {
                    failures.Add("Direct Resources.Load<RealisticAssetCatalog> is not populated (IsPopulated == false without Editor fallback).");
                }
                if (!directBakedCatalog.HasCoreAnimationClips || !directBakedCatalog.HasAllAnimationClips)
                {
                    failures.Add(
                        $"Direct Resources.Load<RealisticAssetCatalog> missing baked character animation clips: core={directBakedCatalog.HasCoreAnimationClips}, all={directBakedCatalog.HasAllAnimationClips} ({directBakedCatalog.CountLoadedAnimationClips()}/14).");
                }
                if (!directBakedCatalog.HasCompleteBakedTemplates)
                {
                    failures.Add(
                        $"Direct Resources.Load<RealisticAssetCatalog> missing baked templates: urpLitShader={directBakedCatalog.urpLitShader != null}, skyboxShader={directBakedCatalog.skyboxPanoramicShader != null}, urpLitMat={directBakedCatalog.urpLitTemplateMaterial != null}, urpEmissiveMat={directBakedCatalog.urpEmissiveTemplateMaterial != null}, skyboxMat={directBakedCatalog.skyboxPanoramicTemplateMaterial != null}.");
                }
            }

            if (catalog == null || !catalog.IsPopulated)
            {
                failures.Add("RealisticAssetCatalog is null or not populated with realistic assets.");
            }
            else if (catalog.CountLoadedVehicles() < 3)
            {
                failures.Add($"Expected at least 3 realistic vehicle assets, got {catalog.CountLoadedVehicles()}.");
            }

            if (world == null || world.WorldRoot == null)
            {
                failures.Add("WorldBuildResult or WorldRoot is null.");
            }
            else
            {
                string[] requiredDistricts =
                {
                    NeonDistrictWorldBuilder.AnchorCommercial,
                    NeonDistrictWorldBuilder.AnchorResidential,
                    NeonDistrictWorldBuilder.AnchorIndustrial,
                    NeonDistrictWorldBuilder.AnchorSafehouse
                };
                foreach (var d in requiredDistricts)
                {
                    if (!world.DistrictAnchors.ContainsKey(d) || world.DistrictAnchors[d] == null)
                    {
                        failures.Add($"Missing required district anchor: {d}");
                    }
                }
                if (world.SpawnedBuildingsCount < 10)
                {
                    failures.Add($"Expected >= 10 realistic buildings, got {world.SpawnedBuildingsCount}.");
                }
                if (world.SpawnedVehiclesCount < 3)
                {
                    failures.Add($"Expected >= 3 realistic vehicles in world, got {world.SpawnedVehiclesCount}.");
                }
            }

            // 3. Verify Player upright & grounded
            if (player == null || player.CharacterVisualRoot == null)
            {
                failures.Add("ThirdPersonPlayerRig or CharacterVisualRoot is missing.");
            }
            else
            {
                float uprightDot = Vector3.Dot(player.CharacterVisualRoot.up, Vector3.up);
                if (uprightDot < 0.98f)
                {
                    failures.Add($"Player character is not upright: up dot = {uprightDot:F3}");
                }

                float feetDelta = Mathf.Abs(player.FeetWorldY - player.GroundWorldY);
                if (feetDelta > 0.30f)
                {
                    failures.Add($"Player feet not grounded: FeetWorldY={player.FeetWorldY:F3}, GroundWorldY={player.GroundWorldY:F3}, delta={feetDelta:F3}");
                }
            }

            // 4. Verify initial RuntimeFocusState & Ambience Audio
            if (focus == null)
            {
                failures.Add("RuntimeFocusState is missing.");
            }
            else if (!focus.IsCursorLocked || focus.DesiredCursorLockMode != CursorLockMode.Locked || Cursor.visible || !Mathf.Approximately(Time.timeScale, 1f))
            {
                failures.Add($"Initial gameplay focus mismatch: IsCursorLocked={focus.IsCursorLocked}, Desired={focus.DesiredCursorLockMode}, Cursor.visible={Cursor.visible}, timeScale={Time.timeScale}");
            }

            if (audio == null || audio.GetEventCount("Ambience") < 1)
            {
                failures.Add("UrbanAudioController did not record Ambience startup event.");
            }

            // Ensure Keyboard device for real InputSystem chain
            _testKeyboard = Keyboard.current;
            if (_testKeyboard == null)
            {
                _testKeyboard = InputSystem.AddDevice<Keyboard>();
                _createdKeyboard = true;
            }

            if (player != null && _testKeyboard != null)
            {
                // 5. Real Input: Move forward (W) -> displacement + footsteps
                Vector3 startPos = player.transform.position;
                int footstepsBefore = audio != null ? audio.GetEventCount("Footstep") : 0;
                yield return HoldKeyFixedFrames(_testKeyboard, Key.W, 28);
                float movedDist = Vector3.Distance(
                    new Vector3(startPos.x, 0f, startPos.z),
                    new Vector3(player.transform.position.x, 0f, player.transform.position.z));
                if (movedDist < 0.8f)
                {
                    failures.Add($"Real W-key input produced insufficient forward displacement: {movedDist:F3}m (start={startPos}, end={player.transform.position})");
                }
                int footstepsAfter = audio != null ? audio.GetEventCount("Footstep") : 0;
                if (footstepsAfter <= footstepsBefore)
                {
                    failures.Add($"Expected footstep audio trigger during movement (before={footstepsBefore}, after={footstepsAfter}).");
                }

                // 6. Real Input: Crouch toggle (C) -> crouching height, then back to standing
                float standHeight = player.Controller.height;
                yield return TapKey(_testKeyboard, Key.C);
                if (!player.IsCrouching || player.Controller.height >= standHeight - 0.1f)
                {
                    failures.Add($"Real C-key crouch failed: IsCrouching={player.IsCrouching}, height={player.Controller.height:F2} (standing={standHeight:F2})");
                }
                yield return TapKey(_testKeyboard, Key.C);
                if (player.IsCrouching || player.Controller.height < standHeight - 0.1f)
                {
                    failures.Add($"Real C-key uncrouch failed: IsCrouching={player.IsCrouching}, height={player.Controller.height:F2}");
                }

                // 7. Real Input: Jump (Space) -> rises and lands back grounded cleanly
                float baseY = player.transform.position.y;
                float peakY = baseY;
                InputSystem.QueueStateEvent(_testKeyboard, new KeyboardState(Key.Space));
                yield return null;
                yield return new WaitForFixedUpdate();
                InputSystem.QueueStateEvent(_testKeyboard, new KeyboardState());
                for (int i = 0; i < 45; i++)
                {
                    yield return new WaitForFixedUpdate();
                    if (player.transform.position.y > peakY)
                    {
                        peakY = player.transform.position.y;
                    }
                }
                float jumpRise = peakY - baseY;
                if (jumpRise < 0.25f || jumpRise > 2.2f)
                {
                    failures.Add($"Jump height out of realistic range: rise={jumpRise:F3}m (baseY={baseY:F3}, peakY={peakY:F3})");
                }
                if (!player.IsGrounded)
                {
                    failures.Add($"Player did not land back grounded after jump: y={player.transform.position.y:F3}, groundY={player.GroundWorldY:F3}");
                }

                // 8. Real Input: Interact (E) -> triggers interact event & audio
                int interactBefore = player.InteractCount;
                int interactAudioBefore = audio != null ? audio.GetEventCount("Interact") : 0;
                yield return TapKey(_testKeyboard, Key.E);
                if (player.InteractCount <= interactBefore || (audio != null && audio.GetEventCount("Interact") <= interactAudioBefore))
                {
                    failures.Add($"Real E-key interact failed: count={player.InteractCount}, audioCount={(audio != null ? audio.GetEventCount("Interact") : -1)}");
                }

                // 9. Camera wall avoidance check (place temporary wall behind player and verify pull-in)
                var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
                wall.name = "TestCameraBlockerWall";
                wall.transform.position = player.transform.position - player.FollowCamera.transform.forward * 1.4f + Vector3.up * 1.5f;
                wall.transform.localScale = new Vector3(4f, 4f, 0.5f);
                Physics.SyncTransforms();
                player.SnapCameraImmediate();
                yield return null;
                if (!player.CameraCollisionPulledIn || player.CurrentCameraDistance >= 3.5f)
                {
                    failures.Add($"Camera wall avoidance did not pull in: pulledIn={player.CameraCollisionPulledIn}, dist={player.CurrentCameraDistance:F2}");
                }
                UnityEngine.Object.Destroy(wall);
                yield return null;
                player.SnapCameraImmediate();
            }

            // 10. Real Input: ESC -> PauseMenu unlocks cursor & pauses time; ESC again -> restores Locked & timeScale=1
            if (focus != null && _testKeyboard != null)
            {
                yield return TapKey(_testKeyboard, Key.Escape);
                if (focus.IsCursorLocked || focus.DesiredCursorLockMode != CursorLockMode.None || !Cursor.visible || !Mathf.Approximately(Time.timeScale, 0f))
                {
                    failures.Add($"ESC pause focus failed: IsCursorLocked={focus.IsCursorLocked}, Desired={focus.DesiredCursorLockMode}, visible={Cursor.visible}, timeScale={Time.timeScale}");
                }

                yield return TapKey(_testKeyboard, Key.Escape);
                if (!focus.IsCursorLocked || focus.DesiredCursorLockMode != CursorLockMode.Locked || Cursor.visible || !Mathf.Approximately(Time.timeScale, 1f))
                {
                    failures.Add($"ESC resume focus failed: IsCursorLocked={focus.IsCursorLocked}, Desired={focus.DesiredCursorLockMode}, visible={Cursor.visible}, timeScale={Time.timeScale}");
                }
            }

            // 11. Synchronous RenderTexture.ReadPixels screenshots of all 4 districts + player view (NO WaitForEndOfFrame!)
            var mainCam = Camera.main;
            if (mainCam == null)
            {
                failures.Add("Main Camera missing for screenshot verification.");
            }
            else if (world != null)
            {
                CaptureAndValidateView(mainCam, "PlayerThirdPerson", mainCam.transform.position, mainCam.transform.rotation, failures);

                ValidateDistrictView(mainCam, world, NeonDistrictWorldBuilder.AnchorCommercial, new Vector3(-16f, 12f, -16f), failures);
                ValidateDistrictView(mainCam, world, NeonDistrictWorldBuilder.AnchorResidential, new Vector3(16f, 11f, -16f), failures);
                ValidateDistrictView(mainCam, world, NeonDistrictWorldBuilder.AnchorIndustrial, new Vector3(16f, 11f, 16f), failures);
                ValidateDistrictView(mainCam, world, NeonDistrictWorldBuilder.AnchorSafehouse, new Vector3(0f, 2.5f, 7.2f), failures, new Vector3(0f, 1.4f, -1.0f));
            }

            Assert.IsEmpty(failures, "WalkingSkeletonPlayModeTests failures:\n" + string.Join("\n", failures));
        }

#if UNITY_EDITOR
        private static void ValidateBakedCatalogAssetFileOnDisk(List<string> failures)
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? string.Empty;
            string catalogDiskPath = Path.Combine(projectRoot, RealisticAssetPaths.CatalogAssetPath);
            if (!File.Exists(catalogDiskPath))
            {
                failures.Add($"Missing baked catalog asset on disk: {RealisticAssetPaths.CatalogAssetPath}");
                return;
            }

            string rawYaml = File.ReadAllText(catalogDiskPath);
            if (string.IsNullOrWhiteSpace(rawYaml))
            {
                failures.Add($"{RealisticAssetPaths.CatalogAssetPath} is empty on disk.");
                return;
            }

            if (rawYaml.Contains("m_Script: {fileID: 0}"))
            {
                failures.Add($"{RealisticAssetPaths.CatalogAssetPath} is a hollow shell containing m_Script: {{fileID: 0}}.");
            }

            if (!rawYaml.Contains("m_Script: {fileID: 11500000, guid:"))
            {
                failures.Add($"{RealisticAssetPaths.CatalogAssetPath} does not contain a valid m_Script GUID reference.");
            }

            string catalogMetaPath = catalogDiskPath + ".meta";
            if (!File.Exists(catalogMetaPath))
            {
                failures.Add($"Missing catalog meta file on disk: {RealisticAssetPaths.CatalogAssetPath}.meta");
            }

            string scriptMetaPath = Path.Combine(projectRoot, "Assets/Scripts/World/RealisticAssetCatalog.cs.meta");
            if (!File.Exists(scriptMetaPath))
            {
                failures.Add("Missing script meta file on disk: Assets/Scripts/World/RealisticAssetCatalog.cs.meta");
            }
            else
            {
                bool foundGuid = false;
                foreach (string line in File.ReadAllLines(scriptMetaPath))
                {
                    if (line.StartsWith("guid:", StringComparison.Ordinal))
                    {
                        foundGuid = true;
                        string expectedGuid = line.Substring("guid:".Length).Trim();
                        if (!string.IsNullOrEmpty(expectedGuid) && !rawYaml.Contains($"guid: {expectedGuid}"))
                        {
                            failures.Add($"{RealisticAssetPaths.CatalogAssetPath} m_Script GUID does not match RealisticAssetCatalog.cs.meta ({expectedGuid}).");
                        }
                        break;
                    }
                }
                if (!foundGuid)
                {
                    failures.Add("Assets/Scripts/World/RealisticAssetCatalog.cs.meta does not declare a guid.");
                }
            }

            if (rawYaml.Contains("footstepClips: []") || !rawYaml.Contains("footstepClips:"))
                failures.Add($"{RealisticAssetPaths.CatalogAssetPath} has no serialized footstep clips on disk. Check audio imports before baking.");

            string[] requiredAnimationClipFields =
            {
                "idleClip",
                "walkClip",
                "runClip",
                "jumpClip",
                "inAirClip",
                "landClip",
                "crouchIdleClip",
                "crouchWalkClip",
                "rifleAimIdleClip",
                "rifleFireClip",
                "pistolIdleClip",
                "pistolShootClip",
                "pistolReloadClip",
                "drivingLoopClip"
            };
            foreach (string clipField in requiredAnimationClipFields)
            {
                if (rawYaml.Contains($"{clipField}: {{fileID: 0}}") || !rawYaml.Contains($"{clipField}: {{fileID:"))
                {
                    failures.Add($"{RealisticAssetPaths.CatalogAssetPath} on disk is missing serialized AnimationClip reference for '{clipField}'.");
                }
            }

            string[] requiredTemplates =
            {
                "Template_URP_Lit",
                "Template_URP_Emissive",
                "Template_Skybox_Panoramic"
            };
            foreach (string templateName in requiredTemplates)
            {
                if (!rawYaml.Contains(templateName))
                {
                    failures.Add($"{RealisticAssetPaths.CatalogAssetPath} on disk is missing serialized template material '{templateName}'.");
                }
            }
        }
#endif

        private static IEnumerator HoldKeyFixedFrames(Keyboard kb, Key key, int fixedFrames)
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

        private static void ValidateDistrictView(
            Camera cam,
            WorldBuildResult world,
            string anchorKey,
            Vector3 cameraOffset,
            List<string> failures,
            Vector3? lookTargetOffset = null)
        {
            if (!world.DistrictAnchors.TryGetValue(anchorKey, out var anchor) || anchor == null)
            {
                return;
            }

            Vector3 camPos = anchor.position + cameraOffset;
            Vector3 lookTarget = anchor.position + (lookTargetOffset ?? Vector3.up * 2.2f);
            Quaternion camRot = Quaternion.LookRotation((lookTarget - camPos).normalized, Vector3.up);
            CaptureAndValidateView(cam, anchorKey, camPos, camRot, failures);
        }

        private static void CaptureAndValidateView(
            Camera cam,
            string label,
            Vector3 position,
            Quaternion rotation,
            List<string> failures)
        {
            Vector3 prevPos = cam.transform.position;
            Quaternion prevRot = cam.transform.rotation;
            RenderTexture prevTarget = cam.targetTexture;
            RenderTexture prevActive = RenderTexture.active;

            const int width = 320;
            const int height = 180;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);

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
                int step = 4;
                int count = 0;
                for (int i = 0; i < pixels.Length; i += step)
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
                    failures.Add($"Screenshot [{label}] appears blank/black: meanLum={mean:F4}, stdDev={stdDev:F4}");
                }
                else if (stdDev < 0.015)
                {
                    failures.Add($"Screenshot [{label}] appears flat/solid void: meanLum={mean:F4}, stdDev={stdDev:F4}");
                }
            }
            catch (Exception ex)
            {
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
        }
    }
}
