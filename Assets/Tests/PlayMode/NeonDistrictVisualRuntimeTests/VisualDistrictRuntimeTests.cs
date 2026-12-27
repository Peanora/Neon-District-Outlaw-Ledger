using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestRunner;

[assembly: TestRunCallback(typeof(NeonDistrict.Tests.PlayMode.VisualProofWriter))]

namespace NeonDistrict.Tests.PlayMode
{
    public class VisualDistrictRuntimeTests
    {
        private Keyboard keyboard;
        private Mouse mouse;
        private string saves;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            if (mouse != null) InputSystem.RemoveDevice(mouse);
            Time.timeScale = 1f;
            var district = SceneManager.GetSceneByPath(RealisticAssetPaths.SceneAssetPath);
            if (district.isLoaded)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("VisualTestCleanup"));
                yield return SceneManager.UnloadSceneAsync(district);
            }
            if (saves != null && Directory.Exists(saves)) Directory.Delete(saves, true);
        }

        [UnityTest]
        public IEnumerator ProductionSceneReusesWorldAndRespondsToMovementLookAndWeatherInput()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            // Observe automatic scene startup before the test coordinator can initialize it.
            var failures = new List<string>();
            var scene = SceneManager.GetActiveScene();
            var initialBoot = Object.FindFirstObjectByType<NeonDistrictBootstrap>();
            var initialWorld = initialBoot ? initialBoot.BakedWorld : null;
            if (scene.path != RealisticAssetPaths.SceneAssetPath || !initialBoot ||
                initialBoot.gameObject.scene != scene || !initialWorld || initialWorld.scene != scene ||
                initialBoot.WorldResult?.WorldRoot != initialWorld)
                failures.Add($"Automatic startup did not bind the baked world, scene={scene.path}, bootstrap={initialBoot}, baked={initialWorld}");
            TestContext.WriteLine($"EXP-06 PlayMode before coordinator: commit={System.Environment.GetEnvironmentVariable("TASKFLOW_CANDIDATE_COMMIT")}, " +
                $"execution={System.Environment.GetEnvironmentVariable("TASKFLOW_EXECUTION_ID")}, platform={Application.platform}, " +
                $"scene={scene.path}, bakedWorldId={initialWorld?.GetEntityId()}");
            saves = Path.Combine(Application.temporaryCachePath, "DistrictTest_" + System.Guid.NewGuid().ToString("N"));
            var runtime = GameRuntimeCoordinator.BootstrapForScene(saves, UiScreenState.MainMenu);
            yield return null;
            var boot = runtime.Bootstrap;
            var world = boot.WorldResult.WorldRoot;
            if (boot != initialBoot || world != initialWorld)
                failures.Add("Coordinator replaced the scene bootstrap or baked world");
            var weather = boot.WeatherController;
            var camera = Camera.main;
            if (!boot.BakedWorld || boot.BakedWorld != world || world.transform.parent ||
                world.scene.path != RealisticAssetPaths.SceneAssetPath)
                failures.Add($"Bootstrap did not reuse the serialized world in {RealisticAssetPaths.SceneAssetPath}");
            boot.InitializeIfNeeded();
            if (world != boot.WorldResult.WorldRoot || weather != world.GetComponent<DynamicWeatherLightingController>() ||
                Object.FindObjectsByType<DynamicWeatherLightingController>(FindObjectsSortMode.None).Length != 1 ||
                world.GetComponentsInChildren<ReflectionProbe>().Length != 3 ||
                world.GetComponentsInChildren<Volume>().Length != 1 || boot.WorldResult.SpawnedBuildingsCount < 40)
                failures.Add($"World reuse failed, buildings={boot.WorldResult.SpawnedBuildingsCount}");
            if (!camera.allowHDR || !camera.allowMSAA || !camera.GetComponent<UniversalAdditionalCameraData>().renderPostProcessing)
                failures.Add("Main camera HDR, MSAA or post-processing disabled");
            CheckSky(weather, boot.Catalog.duskHdriTexture, failures);
            CheckProbes(world, failures);
            var before = new VisualProofWriter.Before
            {
                scene = scene.path,
                worldId = initialWorld?.GetEntityId().ToString(),
                weather = weather.CurrentMode.ToString(),
                blend = weather.RainNightBlend
            };

            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            yield return ClickNewGameButton(runtime, failures);
            var rig = boot.PlayerRig;
            var start = rig.transform.position;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
            yield return null;
            bool forward = keyboard.wKey.isPressed;
            yield return new WaitForSecondsRealtime(.35f);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            float distance = Vector3.ProjectOnPlane(rig.transform.position - start, Vector3.up).magnitude;
            if (!forward || distance < .15f) failures.Add($"W received={forward}, distance={distance}");

            // Before turning the camera, WASD aligns with the world axes. Cross the
            // north-facing garage opening from the east avenue and retrace the route.
            var garage = boot.WorldResult.SafehouseInteriorPoint;
            yield return WalkTo(rig.transform, Key.W, Vector3.forward, -1.5f, failures);
            yield return WalkTo(rig.transform, Key.D, Vector3.right, garage.x, failures);
            var approach = rig.transform.position;
            yield return WalkTo(rig.transform, Key.S, Vector3.back, -garage.z - 2f, failures);
            var inside = rig.transform.position;
            yield return WalkTo(rig.transform, Key.W, Vector3.forward, -1.5f, failures);
            var outside = rig.transform.position;
            if (!boot.WorldResult.DistrictAnchors.ContainsKey(NeonDistrictWorldBuilder.AnchorSafehouse) ||
                !rig.Controller.enabled || !rig.Controller.detectCollisions ||
                Mathf.Abs(approach.z) >= NeonDistrictWorldBuilder.HalfRoadWidth ||
                Vector3.Distance(inside, garage) > 4f || Mathf.Abs(outside.x - garage.x) > 3f ||
                Mathf.Abs(outside.z) >= NeonDistrictWorldBuilder.HalfRoadWidth)
                failures.Add($"Garage round trip: approach={approach}, inside={inside}, return={outside}, target={garage}");
            yield return WalkTo(rig.transform, Key.A, Vector3.left, -1f, failures);
            yield return WalkTo(rig.transform, Key.S, Vector3.back, 25f, failures);
            // Return alongside the starter sedan while movement is still world-aligned.
            if (runtime.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var starter))
                yield return WalkTo(rig.transform, Key.W, Vector3.forward, starter.transform.position.z, failures);
            else
                failures.Add("New session did not spawn veh_sedan_01");

            var rotation = camera.transform.rotation;
            InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(220, 0));
            yield return null;
            float delta = mouse.delta.ReadValue().x;
            yield return new WaitForSecondsRealtime(.25f);
            float angle = Quaternion.Angle(rotation, camera.transform.rotation);
            if (delta < 100 || angle < 10) failures.Add($"Mouse delta={delta}, camera turn={angle}");

            int toggles = 0;
            runtime.UiController.OnWeatherToggleRequested += () => toggles++;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F6));
            yield return null;
            bool key = keyboard.f6Key.isPressed;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            float deadline = Time.realtimeSinceStartup + 8f;
            while (weather.IsTransitioning && Time.realtimeSinceStartup < deadline) yield return null;
            if (!key || toggles != 1 || weather.CurrentMode != WeatherMode.NeonRainyNight || weather.RainNightBlend < .99f)
                failures.Add($"F6 received={key}, events={toggles}, mode={weather.CurrentMode}, blend={weather.RainNightBlend}");
            CheckSky(weather, boot.Catalog.nightHdriTexture, failures);
            CheckProbes(world, failures);
            yield return DriveAvenue(runtime, failures);
            TestContext.WriteLine($"EXP-06 PlayMode after input: scene={world.scene.path}, worldId={world.GetEntityId()}, " +
                $"buildings={boot.WorldResult.SpawnedBuildingsCount}, W={forward}, meters={distance}, mouseX={delta}, turnDegrees={angle}, " +
                $"F6={key}, toggles={toggles}, weather={weather.CurrentMode}, blend={weather.RainNightBlend}, failures={failures.Count}");
            Assert.IsEmpty(failures, string.Join("\n", failures));
            VisualProofWriter.Record(new VisualProofWriter.Flow
            {
                id = "EXP-06",
                ok = true,
                before = before,
                after = new VisualProofWriter.After
                {
                    scene = world.scene.path,
                    worldId = world.GetEntityId().ToString(),
                    buildings = boot.WorldResult.SpawnedBuildingsCount,
                    forward = forward, meters = distance, mouseX = delta, turnDegrees = angle,
                    f6 = key, toggles = toggles, weather = weather.CurrentMode.ToString(), blend = weather.RainNightBlend
                },
                evidence = "PlayMode verified baked world reuse, New Game click, garage round trip, E mount and W/A/D driving, W movement, mouse camera rotation and F6 weather transition with HDRI switching."
            });
        }

        private static void CheckProbes(GameObject world, List<string> failures)
        {
            foreach (var probe in world.GetComponentsInChildren<ReflectionProbe>())
                if (probe.refreshMode != ReflectionProbeRefreshMode.ViaScripting ||
                    probe.timeSlicingMode != ReflectionProbeTimeSlicingMode.AllFacesAtOnce)
                    failures.Add($"{probe.name}: refresh={probe.refreshMode}, slicing={probe.timeSlicingMode}");
        }

        private IEnumerator ClickNewGameButton(GameRuntimeCoordinator runtime, List<string> failures)
        {
            var ui = runtime.UiController;
            var focus = runtime.Bootstrap.FocusState;
            void CheckFocus(UiScreenState state, bool playing)
            {
                var mode = playing ? CursorLockMode.Locked : CursorLockMode.None;
                if (ui.CurrentState != state || ui.GetVisibleScreenCount() != 1 || ui.IsAuditOverlayVisible ||
                    ui.MainMenu.IsVisible == playing || ui.GameplayHud.IsVisible != playing ||
                    ui.DesiredCursorLockMode != mode || focus.DesiredCursorLockMode != mode ||
                    focus.IsGameplayInputEnabled != playing || Cursor.visible == playing ||
                    !Mathf.Approximately(Time.timeScale, playing ? 1f : 0f))
                    failures.Add($"Expected {state}, got {ui.CurrentState}, HUD={ui.GameplayHud.IsVisible}, " +
                        $"lock={ui.DesiredCursorLockMode}/{focus.DesiredCursorLockMode}, cursor={Cursor.visible}, scale={Time.timeScale}");
            }

            CheckFocus(UiScreenState.MainMenu, false);
            Canvas.ForceUpdateCanvases();
            var button = ui.MainMenu.transform.Find("LeftMenuCard/Btn_NewGame") as RectTransform;
            if (button && button.gameObject.activeInHierarchy)
            {
                int requests = 0;
                void CountRequest() => requests++;
                ui.MainMenu.OnNewGameRequested += CountRequest;
                var point = RectTransformUtility.WorldToScreenPoint(null, button.TransformPoint(button.rect.center));
                var pointer = new MouseState { position = point };
                InputSystem.QueueStateEvent(mouse, pointer);
                yield return null;
                InputSystem.QueueStateEvent(mouse, pointer.WithButton(MouseButton.Left));
                yield return null;
                bool pressed = mouse.leftButton.isPressed;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
                yield return null;
                ui.MainMenu.OnNewGameRequested -= CountRequest;
                if (!pressed || mouse.leftButton.isPressed || requests != 1)
                    failures.Add($"NewGameButton point={point}, pressed={pressed}, requests={requests}");
            }
            else failures.Add("NewGameButton missing or inactive");
            CheckFocus(UiScreenState.GameplayHud, true);
        }

        private IEnumerator WalkTo(Transform player, Key key, Vector3 direction, float target, List<string> failures)
        {
            var start = player.position;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key, Key.LeftShift));
            yield return null;
            bool received = keyboard[key].isPressed;
            float deadline = Time.realtimeSinceStartup + 10f;
            bool sprinting = true;
            while (Time.timeScale > 0 && Time.realtimeSinceStartup < deadline &&
                   Vector3.Dot(player.position, direction) < target - .5f)
            {
                // FixedUpdate consumes the previous frame's input before key release.
                if (sprinting && target - Vector3.Dot(player.position, direction) < 6f)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    sprinting = false;
                }
                yield return null;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            if (!received || Mathf.Abs(Vector3.Dot(player.position, direction) - target) > 2.5f ||
                Vector3.Dot(player.position - start, direction) < 2f)
                failures.Add($"Walk {key} received={received}, from={start}, to={player.position}, target={direction * target}");
        }

        private IEnumerator DriveAvenue(GameRuntimeCoordinator runtime, List<string> failures)
        {
            // The new session registers the starter car. A second registration is rejected.
            const string id = "veh_sedan_01";
            bool registered = runtime.Session.Vehicles.TryGetVehicle(id, out var record) &&
                              record.State == VehicleState.StreetInUse;
            var mount = runtime.VehicleMount;
            mount.TryGetMountCandidate(out var candidate);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            yield return null;
            bool interact = keyboard.eKey.isPressed;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            var car = mount.CurrentVehicle;
            if (!registered || !interact || !mount.IsMounted || !car || car.VehicleId != id ||
                candidate.Root != car.gameObject ||
                !runtime.UiController.GameplayHud.DrivingPanelRoot.activeInHierarchy)
                failures.Add($"E received={interact}, registration={registered}, player={runtime.Bootstrap.PlayerRig.transform.position}, candidate={candidate.Root}, distance={candidate.Distance}, mounted={mount.IsMounted}, car={car}, rejection={mount.LastRejectionReason}");
            if (car)
            {
                var start = car.transform.position;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                yield return null;
                bool throttle = keyboard.wKey.isPressed;
                float deadline = Time.realtimeSinceStartup + 7f;
                while (Time.realtimeSinceStartup < deadline && car.transform.position.z < start.z + 18f)
                    yield return null;
                var end = car.transform.position;
                if (!throttle || !mount.IsMounted || end.z - start.z < 18f ||
                    Mathf.Abs(end.x) >= NeonDistrictWorldBuilder.HalfRoadWidth)
                    failures.Add($"Drive W received={throttle}, from={start}, to={end}, mounted={mount.IsMounted}");

                foreach (var key in new[] { Key.A, Key.D })
                {
                    float yaw = car.transform.eulerAngles.y;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, key));
                    yield return null;
                    bool received = keyboard[key].isPressed && keyboard.wKey.isPressed;
                    deadline = Time.realtimeSinceStartup + 1f;
                    float Turn() => Mathf.DeltaAngle(yaw, car.transform.eulerAngles.y) * (key == Key.A ? -1f : 1f);
                    while (Turn() < 2f && Time.realtimeSinceStartup < deadline) yield return null;
                    if (!received || Turn() < 2f || !mount.IsMounted)
                        failures.Add($"Steer {key} received={received}, signed turn={Turn()}, mounted={mount.IsMounted}");
                }
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                TestContext.WriteLine($"EXP-06 driving E={interact}, W={throttle}, from={start}, to={end}");
            }
        }

        private static void CheckSky(DynamicWeatherLightingController weather, Texture texture, List<string> failures)
        {
            var sky = RenderSettings.skybox;
            if (!sky || sky != weather.ActiveSkyboxMaterial || !sky.shader || sky.shader.name != "Skybox/Panoramic" ||
                !sky.HasFloat("_Exposure") || !Mathf.Approximately(sky.GetFloat("_Exposure"), weather.CurrentState.SkyboxExposure) ||
                !sky.HasTexture("_MainTex") || !(texture is Texture2D) || sky.GetTexture("_MainTex") != texture)
                failures.Add($"Invalid sky for {weather.CurrentMode}, shader={sky?.shader?.name}, expected HDRI={texture}");
        }
    }

    // The V2 suite rewrites the whole proof, so merge only after all fixtures finish.
    public sealed class VisualProofWriter : ITestRunCallback
    {
        [System.Serializable]
        internal class Before
        {
            public string scene, worldId, weather;
            public float blend;
        }

        [System.Serializable]
        internal sealed class After : Before
        {
            public int buildings, toggles;
            public bool forward, f6;
            public float meters, mouseX, turnDegrees;
        }

        [System.Serializable]
        internal sealed class Flow
        {
            public string id, evidence;
            public bool ok;
            public Before before;
            public After after;
        }

        [System.Serializable]
        private sealed class Proof
        {
            public string commitSha = null, executionId = null;
            public Flow[] flows = null;
        }

        private static string pending;
        internal static void Record(Flow flow) => pending = JsonUtility.ToJson(flow);
        public void RunStarted(ITest testsToRun) => pending = null;
        public void TestStarted(ITest test) { }
        public void TestFinished(ITestResult result) { }

        public void RunFinished(ITestResult testResults)
        {
            var entry = pending;
            pending = null;
            if (entry == null) return;
            var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "visual-qa", "runtime-proof.json");
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            var proof = JsonUtility.FromJson<Proof>(json);
            var commit = System.Environment.GetEnvironmentVariable("TASKFLOW_CANDIDATE_COMMIT")?.Trim();
            var execution = System.Environment.GetEnvironmentVariable("TASKFLOW_EXECUTION_ID")?.Trim();
            if ((!string.IsNullOrEmpty(commit) && proof.commitSha != commit) ||
                (!string.IsNullOrEmpty(execution) && proof.executionId != execution))
            {
                Debug.LogWarning("EXP-06 skipped because the existing proof belongs to another run.");
                return;
            }

            // V2 writes flows last. Preserve its heterogeneous evidence and metadata verbatim.
            if (proof.flows == null || System.Array.Exists(proof.flows, flow => flow.id == "EXP-06")) return;
            int end = json.LastIndexOf(']');
            var separator = proof.flows.Length == 0 ? "" : ",";
            File.WriteAllText(path, json.Insert(end, separator + "\n    " + entry + "\n  "), new UTF8Encoding(false));
        }
    }
}
