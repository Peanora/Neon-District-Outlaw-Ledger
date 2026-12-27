using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NeonDistrict.Tests.PlayMode
{
    public class V22EntryAndFocusTests
    {
        private Keyboard keyboard;
        private Mouse mouse;
        private GameRuntimeCoordinator runtime;
        private string saves;
        private readonly List<string> failures = new List<string>();

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            if (mouse != null) InputSystem.RemoveDevice(mouse);
            Time.timeScale = 1f;
            var scene = SceneManager.GetSceneByPath(RealisticAssetPaths.SceneAssetPath);
            if (scene.isLoaded)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("V22Cleanup"));
                yield return SceneManager.UnloadSceneAsync(scene);
            }
            if (saves != null && Directory.Exists(saves)) Directory.Delete(saves, true);
        }

        [UnityTest]
        public IEnumerator ChineseEntryAndFocusRoundTrip()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            var boot = NeonDistrictBootstrap.Instance;
            if (!boot || !boot.IsInitialized) failures.Add("场景未自动启动");
            saves = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString("N"));
            runtime = GameRuntimeCoordinator.BootstrapForScene(saves);
            var ui = runtime.UiController;
            var rig = runtime.Bootstrap.PlayerRig;
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            if (boot != runtime.Bootstrap || GameRuntimeCoordinator.TryAutoCoordinateActiveScene() != runtime ||
                runtime.Bootstrap.PlayerRig != rig || runtime.UiController != ui)
                failures.Add("重复启动替换了场景实例");
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            yield return null;

            CheckFocus(UiScreenState.MainMenu);
            if (runtime.F9Panel.IsVisible || ui.AuditOverlayRoot.activeSelf) failures.Add("审计面板默认展开");
            var initialSession = runtime.Session;
            yield return Click(ui.MainMenu.NewGameButton, "新建游戏");
            CheckFocus(UiScreenState.GameplayHud);
            if (runtime.Session == initialSession || !ui.GameplayHud.OnboardingPanelRoot.activeInHierarchy)
                failures.Add("新建游戏未重建会话或未显示引导");
            yield return Keys(Key.LeftAlt);
            CheckFocus(UiScreenState.GameplayHud, guide:true);
            yield return Click(ui.CloseOnboardingButton, "关闭引导");
            yield return Keys();
            CheckFocus(UiScreenState.GameplayHud);
            if (ui.GameplayHud.OnboardingPanelRoot.activeSelf) failures.Add("引导关闭后重新出现");

            var camera = rig.FollowCamera;
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            bool InView(Renderer r) => r.enabled && r.bounds.size.y > .1f &&
                GeometryUtility.TestPlanesAABB(planes, r.bounds);
            if (!camera.isActiveAndEnabled || !rig.CharacterVisualRoot ||
                !rig.CharacterVisualRoot.GetComponentsInChildren<Renderer>().Any(InView))
                failures.Add("镜头内缺少角色网格");
            var world = runtime.Bootstrap.WorldResult;
            if (world.SpawnedBuildingsCount < 1 ||
                !world.WorldRoot.GetComponentsInChildren<Renderer>().Any(r => r.bounds.size.y > 3f && InView(r)))
                failures.Add($"街区建筑不可见，建筑数={world.SpawnedBuildingsCount}");

            // A standalone focus handler must not pause again after the UI consumes Escape.
            var standalone = ui.gameObject.AddComponent<RuntimeFocusState>();
            standalone.Initialize(null);
            yield return Keys(Key.B);
            CheckFocus(UiScreenState.BlackMarketAndFactions);
            // A second focus component must leave the active menu in control throughout its lifetime.
            var transient = ui.gameObject.AddComponent<RuntimeFocusState>();
            transient.Initialize(null);
            CheckFocus(UiScreenState.BlackMarketAndFactions);
            Object.Destroy(transient);
            yield return null;
            CheckFocus(UiScreenState.BlackMarketAndFactions);
            yield return Keys(Key.Escape);
            yield return Keys();
            CheckFocus(UiScreenState.GameplayHud);
            if (standalone.ActivePanels.Count != 0)
                failures.Add($"关闭军械库时重复处理 ESC，额外面板={standalone.ActiveTopPanel}");
            Object.Destroy(standalone);

            yield return CheckControl(false);
            yield return CheckDriving();
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        private IEnumerator CheckDriving()
        {
            var rig = runtime.Bootstrap.PlayerRig;
            // Use the same northbound launch point as the full driving loop.
            const string id = "veh_sedan_01";
            runtime.Session.Vehicles.RegisterOwnedVehicle(id, VehicleState.StreetInUse);
            runtime.VehicleSpawner.SyncWithRegistry();
            foreach (float doorX in new[] { 2.3f, -2.3f })
            {
                if (!runtime.VehicleSpawner.TryGetSpawnedVehicle(id, out var car) || !car)
                {
                    failures.Add($"未生成驾驶测试车辆 {id}");
                    break;
                }
                var road = new Vector3(4f, .06f, -34f);
                car.TeleportAndReset(road, 0f);
                var body = car.GetComponent<Rigidbody>();
                var hull = car.GetComponent<BoxCollider>();
                var parkedMaterial = hull.sharedMaterial;
                float parkedThreshold = body.sleepThreshold;
                var parkedDetection = body.collisionDetectionMode;
                var carPart = AddCollisionProbe(car.transform);
                var driverPart = AddCollisionProbe(rig.transform);
                bool enabled = rig.Controller.enabled;
                rig.Controller.enabled = false;
                rig.transform.SetPositionAndRotation(road + new Vector3(doorX, .05f, 0f), Quaternion.identity);
                rig.Controller.enabled = enabled;
                Physics.SyncTransforms();
                yield return null;
                if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
                var mount = runtime.VehicleMount;
                if (!mount.TryGetMountCandidate(out var candidate) || candidate.Root != car.gameObject)
                    failures.Add($"上车前候选异常，侧距={doorX}，候选={candidate.Root}，玩家={rig.transform.position}，车={body.position}");
                int previousInteraction = PlayerVehicleMountController.LastInteractConsumedFrame;
                yield return Keys(Key.E);
                if (PlayerVehicleMountController.LastInteractConsumedFrame == previousInteraction ||
                    mount.CurrentVehicle != car || !runtime.Bootstrap.FocusState.IsGameplayInputEnabled)
                    failures.Add($"E 交互异常，侧距={doorX}，消费帧={previousInteraction}->{PlayerVehicleMountController.LastInteractConsumedFrame}，" +
                        $"焦点={runtime.Bootstrap.FocusState.ActiveTopPanel}，控制={mount.ActiveInputOwner}，车={mount.CurrentVehicle}");
                yield return Keys();
                if (runtime.VehicleMount.CurrentVehicle == car &&
                    (body.isKinematic || !Physics.GetIgnoreCollision(carPart, driverPart)))
                    failures.Add($"上车物理状态异常，运动学={body.isKinematic}，忽略子碰撞={Physics.GetIgnoreCollision(carPart, driverPart)}");
                if (mount.CurrentVehicle == car && parkedMaterial &&
                    (!hull.sharedMaterial || hull.sharedMaterial.staticFriction != 0f || hull.sharedMaterial == parkedMaterial))
                    failures.Add($"上车后车身仍使用驻车摩擦，侧距={doorX}");
                if (!runtime.VehicleMount.IsMounted || runtime.VehicleMount.CurrentVehicle != car)
                    failures.Add($"E 上车失败，侧距={doorX}，预期={car}，实际={runtime.VehicleMount.CurrentVehicle}，玩家={rig.transform.position}");
                else if (doorX > 0)
                    yield return CheckControl(true);
                else if (Time.timeScale <= 0f)
                    failures.Add("上车后时间仍为暂停状态");
                else
                {
                    CheckFocus(UiScreenState.GameplayHud);
                    var start = car.transform.position;
                    float startZ = body.position.z;
                    float nitro = car.NitroCurrent;
                    yield return Keys(Key.W, Key.LeftShift);
                    yield return new WaitForFixedUpdate();
                    string firstTick = DescribeLaunch(body, startZ);
                    if (Keyboard.current != keyboard || !keyboard.wKey.isPressed ||
                        !keyboard.leftShiftKey.isPressed || !car.IsNitroActive)
                        failures.Add($"起步首个物理帧 键盘={Keyboard.current == keyboard}, W={keyboard.wKey.isPressed}, " +
                            $"Shift={keyboard.leftShiftKey.isPressed}, 氮气={car.IsNitroActive}, 焦点={runtime.Bootstrap.FocusState.ActiveTopPanel}");
                    for (int i = 1; i < 30; i++) yield return new WaitForFixedUpdate();
                    float advance = car.transform.position.z - start.z;
                    float physicsAdvance = body.position.z - startZ;
                    if (runtime.VehicleMount.CurrentVehicle != car || !car.IsPlayerControlled ||
                        !car.IsNitroActive || car.NitroCurrent >= nitro || advance < 1.8f || physicsAdvance < 1.8f)
                        failures.Add($"直接起步 owner={runtime.VehicleMount.ActiveInputOwner}, focus={runtime.Bootstrap.FocusState.IsGameplayInputEnabled}, " +
                            $"W={keyboard.wKey.isPressed}, Shift={keyboard.leftShiftKey.isPressed}, nitro={nitro}->{car.NitroCurrent}, " +
                            $"advance={advance:F2}m, physics={physicsAdvance:F2}m, sleeping={body.IsSleeping()}, " +
                            $"speed={car.CurrentSpeedMps:F2}, collisions={car.CollisionFeedbackCount}, {firstTick}");
                    yield return Keys();
                    yield return new WaitForFixedUpdate();
                    float released = car.transform.position.z - start.z;
                    if (released < 1.8f || car.IsNitroActive || body.collisionDetectionMode != parkedDetection)
                        failures.Add($"松键后显示位移={released:F2}m, 刚体位移={body.position.z - startZ:F2}m, " +
                            $"氮气={car.IsNitroActive}, 碰撞模式={body.collisionDetectionMode}");
                }
                if (!runtime.VehicleMount.IsMounted) continue;
                yield return new WaitForSecondsRealtime(.35f);
                yield return Keys(Key.E);
                yield return Keys();
                if (runtime.VehicleMount.IsMounted)
                {
                    failures.Add($"E 下车失败，侧距={doorX}");
                    break;
                }
                if (!Mathf.Approximately(body.sleepThreshold, parkedThreshold))
                    failures.Add($"下车未恢复车辆休眠阈值 {parkedThreshold}->{body.sleepThreshold}");
                if (hull.sharedMaterial != parkedMaterial)
                    failures.Add($"下车未恢复车辆原碰撞材质，侧距={doorX}");
                if (body.collisionDetectionMode != parkedDetection)
                    failures.Add($"下车未恢复碰撞模式 {parkedDetection}->{body.collisionDetectionMode}");
                if (Physics.GetIgnoreCollision(carPart, driverPart))
                    failures.Add("下车未恢复车辆与玩家子碰撞体的碰撞");
                Object.Destroy(carPart.gameObject);
                Object.Destroy(driverPart.gameObject);
                if (doorX > 0) yield return new WaitForSecondsRealtime(.35f);
            }
        }

        private static SphereCollider AddCollisionProbe(Transform parent)
        {
            var probe = new GameObject("CollisionProbe");
            probe.transform.SetParent(parent, false);
            var collider = probe.AddComponent<SphereCollider>();
            collider.radius = .01f;
            collider.isTrigger = true;
            return collider;
        }

        private static string DescribeLaunch(Rigidbody body, float startZ)
        {
            var hull = body.GetComponent<BoxCollider>();
            var nearby = Physics.OverlapBox(body.position + body.rotation * hull.center,
                hull.size * .5f + Vector3.one * .02f, body.rotation, Physics.AllLayers, QueryTriggerInteraction.Ignore)
                .Where(c => c.attachedRigidbody != body && !Physics.GetIgnoreCollision(hull, c))
                .Select(c => c.name);
            return $"首个物理帧 刚体位移={body.position.z - startZ:F4}，显示Z={body.transform.position.z:F4}，" +
                $"车身附近碰撞体=[{string.Join(", ", nearby)}]，静摩擦={hull.sharedMaterial?.staticFriction}，" +
                $"速度={body.linearVelocity}，休眠={body.IsSleeping()}，约束={body.constraints}，" +
                $"插值={body.interpolation}，碰撞={body.collisionDetectionMode}";
        }

        private IEnumerator CheckControl(bool driving)
        {
            var rig = runtime.Bootstrap.PlayerRig;
            var car = runtime.VehicleMount.CurrentVehicle;
            var actor = driving ? car.transform : rig.transform;
            var camera = rig.FollowCamera.transform;
            yield return Keys(Key.M);
            yield return Keys();
            CheckFocus(UiScreenState.TacticalMapAndContracts);
            var door = driving ? AddCollisionProbe(actor) : null;
            var gear = driving ? AddCollisionProbe(rig.transform) : null;
            yield return Keys(Key.F9);
            CheckFocus(UiScreenState.TacticalMapAndContracts, audit:true);
            if (driving)
            {
                if (!Physics.GetIgnoreCollision(door, gear))
                    failures.Add("暂停换装后新车门与装备未隔离");
                Object.Destroy(door.gameObject);
                Object.Destroy(gear.gameObject);
            }
            yield return Keys(Key.Escape);
            CheckFocus(UiScreenState.TacticalMapAndContracts);
            yield return Keys();
            var start = actor.position;
            var view = camera.rotation;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.E, Key.C));
            InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(180, 0));
            yield return null;
            if (!keyboard.wKey.isPressed || !keyboard.eKey.isPressed || !keyboard.cKey.isPressed)
                failures.Add($"聚焦期间 W/E/C 输入未到达 driving={driving}");
            float blockedDelta = mouse.delta.ReadValue().x;
            yield return new WaitForSecondsRealtime(.15f);
            yield return Keys();
            if (blockedDelta < 100 || Vector3.Distance(start, actor.position) > .01f ||
                Quaternion.Angle(view, camera.rotation) > .5f || runtime.VehicleMount.IsMounted != driving)
                failures.Add($"聚焦冲突 driving={driving}, delta={blockedDelta}, pos={start}->{actor.position}, angle={Quaternion.Angle(view, camera.rotation)}");
            yield return Keys(Key.Escape);
            CheckFocus(UiScreenState.GameplayHud);
            yield return Keys();
            var eye = camera.position;
            InputSystem.QueueStateEvent(keyboard, driving
                ? new KeyboardState(Key.W, Key.LeftShift) : new KeyboardState(Key.W));
            InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(160, 0));
            yield return null;
            if (!keyboard.wKey.isPressed) failures.Add($"恢复后 W 输入未到达 driving={driving}");
            float delta = mouse.delta.ReadValue().x;
            if (driving && Time.timeScale > 0f)
            {
                if (!keyboard.leftShiftKey.isPressed) failures.Add("恢复驾驶后 Shift 输入未到达");
                var body = car.GetComponent<Rigidbody>();
                float startZ = body.position.z;
                yield return new WaitForFixedUpdate();
                string firstTick = DescribeLaunch(body, startZ);
                for (int i = 1; i < 30; i++) yield return new WaitForFixedUpdate();
                float distance = Vector3.ProjectOnPlane(actor.position - start, Vector3.up).magnitude;
                if (!car.IsNitroActive || distance < 1.8f)
                    failures.Add($"恢复驾驶 30 帧位移={distance:F2}m, 氮气={car.IsNitroActive}, 速度={car.CurrentSpeedMps:F2}m/s, 碰撞={car.CollisionFeedbackCount}, " +
                        $"刚体位移={body.position.z - startZ:F2}m, {firstTick}");
            }
            else
                yield return new WaitForSecondsRealtime(.55f);
            yield return Keys();
            float movement = Vector3.ProjectOnPlane(actor.position - start, Vector3.up).magnitude;
            float turn = Quaternion.Angle(view, camera.rotation);
            float follow = Vector3.Distance(eye, camera.position);
            if (delta < 100 || movement < .1f || follow < .05f || (!driving && (turn < 3 || rig.IsCrouching)) ||
                runtime.VehicleMount.IsMounted != driving || rig.enabled == driving ||
                (driving && (!car.IsPlayerControlled || runtime.VehicleMount.CurrentVehicle != car)))
                failures.Add($"恢复控制 driving={driving}, delta={delta}, move={movement}, turn={turn}, follow={follow}, owner={runtime.VehicleMount.ActiveInputOwner}");
        }

        private void CheckFocus(UiScreenState expected, bool audit = false, bool guide = false)
        {
            var ui = runtime.UiController;
            var focus = runtime.Bootstrap.FocusState;
            bool hud = expected == UiScreenState.GameplayHud;
            bool playing = hud && !audit && !guide;
            var mode = playing ? CursorLockMode.Locked : CursorLockMode.None;
            if (ui.CurrentState != expected || ui.IsAuditOverlayVisible != audit || ui.GetVisibleScreenCount() != 1 ||
                ui.DesiredCursorLockMode != mode || focus.DesiredCursorLockMode != mode ||
                ui.IsGameplayInputEnabled != playing || focus.IsGameplayInputEnabled != playing ||
                Cursor.visible == playing || Time.timeScale != (hud ? 1f : 0f))
                failures.Add($"期望={expected}/{mode}, 实际={ui.CurrentState}, audit={ui.IsAuditOverlayVisible}, lock={ui.DesiredCursorLockMode}/{focus.DesiredCursorLockMode}, cursor={Cursor.visible}, time={Time.timeScale}");
        }

        private IEnumerator Keys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            yield return null;
            foreach (var key in keys)
                if (!keyboard[key].isPressed) failures.Add($"按键未到达 {key}");
        }

        private IEnumerator Click(Button button, string label)
        {
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)button.transform;
            var point = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            int clicks = 0;
            button.onClick.AddListener(() => clicks++);
            var state = new MouseState { position = point };
            InputSystem.QueueStateEvent(mouse, state);
            yield return null;
            InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left));
            yield return null;
            bool pressed = mouse.leftButton.isPressed;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = point });
            yield return null;
            if (!button.GetComponentInChildren<Text>(true).text.Contains(label) ||
                !pressed || mouse.leftButton.isPressed || clicks != 1)
                failures.Add($"{label} point={point}, pressed={pressed}, clicks={clicks}");
        }
    }
}
