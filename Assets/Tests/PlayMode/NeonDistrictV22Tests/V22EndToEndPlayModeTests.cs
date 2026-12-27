using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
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
    public class V22EndToEndPlayModeTests : V22InputRoute
    {
        [UnityTest]
        public IEnumerator FromMenuToDrivingAndBack()
        {
            yield return RunRoute();
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator RoadsideSedanAcceleratesImmediatelyAfterMount()
        {
            yield return StartNewGame();
            yield return CheckRoadsideLaunch();
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator RoadsideSedanAcceleratesAfterGarageFocusReturns()
        {
            yield return StartNewGame();
            yield return VisitGarage();
            yield return CheckRoadsideLaunch();
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }
    }

    public abstract class V22InputRoute
    {
        protected readonly List<string> failures = new List<string>();
        private Keyboard keyboard;
        private Mouse mouse;
        private Keyboard previousKeyboard;
        private Mouse previousMouse;
        private GameRuntimeCoordinator game;
        private string saves;
        private Camera View => game.Bootstrap.PlayerRig.FollowCamera;

        protected virtual void Capture(string stage, Camera camera) { }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (keyboard != null && keyboard.added)
            {
                InputSystem.ResetDevice(keyboard);
                InputSystem.RemoveDevice(keyboard);
                if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
            }
            if (mouse != null && mouse.added)
            {
                InputSystem.ResetDevice(mouse);
                InputSystem.RemoveDevice(mouse);
                if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
            }
            keyboard = previousKeyboard = null;
            mouse = previousMouse = null;
            Time.timeScale = 1;
            var scene = SceneManager.GetSceneByPath(RealisticAssetPaths.SceneAssetPath);
            if (saves != null && scene.isLoaded)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("V22RouteCleanup"));
                yield return SceneManager.UnloadSceneAsync(scene);
            }
            if (saves != null && Directory.Exists(saves)) Directory.Delete(saves, true);
            saves = null;
            game = null;
        }

        protected IEnumerator StartNewGame()
        {
            failures.Clear();
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            if (!NeonDistrictBootstrap.Instance || !NeonDistrictBootstrap.Instance.IsInitialized)
                failures.Add("街区未自动启动");
            saves = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString("N"));
            game = GameRuntimeCoordinator.BootstrapForScene(saves);
            previousKeyboard = Keyboard.current;
            previousMouse = Mouse.current;
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            keyboard.MakeCurrent();
            mouse.MakeCurrent();
            yield return null;
            var ui = game.UiController;
            Focus(UiScreenState.MainMenu);
            if (game.F9Panel.IsVisible || ui.IsAuditOverlayVisible) failures.Add("调试面板默认展开");
            Capture("main_menu", View);
            var session = game.Session;
            yield return Click(ui.MainMenu.NewGameButton, "新建游戏");
            if (session == game.Session || !ui.GameplayHud.OnboardingPanelRoot.activeInHierarchy)
                failures.Add("新建游戏未更新会话或未显示引导");
            yield return Keys(Key.LeftAlt);
            Capture("onboarding", View);
            yield return Click(ui.CloseOnboardingButton, "关闭引导");
            yield return Keys();
            Focus(UiScreenState.GameplayHud);
            if (ui.GameplayHud.OnboardingPanelRoot.activeSelf) failures.Add("引导未关闭");
            yield return new WaitForSecondsRealtime(.35f);
            Capture("hud", View);
        }

        protected IEnumerator RunRoute()
        {
            yield return StartNewGame();
            var ui = game.UiController;
            yield return Map(false);
            var rig = game.Bootstrap.PlayerRig;
            yield return ToggleCrouch(true);
            yield return ToggleCrouch(false);

            var rotation = View.transform.rotation;
            var eye = View.transform.position;
            InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(80, 80));
            yield return null;
            var delta = mouse.delta.ReadValue();
            yield return null;
            var first = View.transform.position;
            bool pulledIn = rig.CameraCollisionPulledIn;
            yield return new WaitForSecondsRealtime(.4f);
            float turn = Quaternion.Angle(rotation, View.transform.rotation);
            float travel = Vector3.Distance(eye, View.transform.position);
            float remaining = Vector3.Distance(first, View.transform.position);
            if (delta.x < 70 || turn < 5 || travel < .1f || (!pulledIn && remaining < .001f))
                failures.Add($"观察输入={delta} 转角={turn} 镜头位移={travel} 首帧后跟随={remaining}");
            Capture("clear_dusk", View);
            yield return Keys(Key.F6);
            yield return Keys();
            var weather = game.WeatherController;
            float deadline = Time.realtimeSinceStartup + 12;
            while (weather.IsTransitioning && Time.realtimeSinceStartup < deadline) yield return null;
            if (ui.CurrentWeatherMode != WeatherMode.NeonRainyNight ||
                weather.CurrentMode != WeatherMode.NeonRainyNight || weather.IsTransitioning)
                failures.Add($"F6 界面={ui.CurrentWeatherMode} 场景={weather.CurrentMode} 进度={weather.TransitionProgress}");
            Capture("neon_rainy_night", View);
            yield return Combat();
            yield return Drive();
        }

        private IEnumerator ToggleCrouch(bool expected)
        {
            yield return Keys(Key.C);
            // Update queues C. Only a subsequent FixedUpdate consumes the toggle.
            double sampled = Time.fixedTimeAsDouble;
            yield return Keys();
            if (Time.timeScale > 0 && Time.fixedTimeAsDouble == sampled)
            {
                yield return new WaitForFixedUpdate();
                yield return null;
            }
            var rig = game.Bootstrap.PlayerRig;
            if (rig.IsCrouching != expected || Time.fixedTimeAsDouble == sampled)
                failures.Add($"C 期望蹲下={expected} 实际={rig.IsCrouching} 控制器={rig.Controller.enabled} " +
                    $"输入={game.UiController.IsGameplayInputEnabled} 物理时间={sampled}->{Time.fixedTimeAsDouble}");
        }

        private IEnumerator Combat()
        {
            var rig = game.Bootstrap.PlayerRig;
            var combat = game.WeaponCombat;
            var driver = rig.AnimationDriver;
            var aim = new MouseState().WithButton(MouseButton.Right);
            InputSystem.QueueStateEvent(mouse, aim);
            yield return null;
            yield return new WaitForSecondsRealtime(.4f);
            if (!mouse.rightButton.isPressed || !combat.IsAiming || driver.CurrentAction != "RifleAimIdle" ||
                !combat.Muzzle || Vector3.Dot(combat.Muzzle.forward, View.transform.forward) <= .65f)
                failures.Add($"瞄准输入={mouse.rightButton.isPressed} 响应={combat.IsAiming} 动作={driver.CurrentAction}");
            Capture("character_closeup", View);

            // Place a damageable guard on the sight line. Only the production raycast applies damage.
            var guard = new GameObject("V22Guard");
            var point = View.transform.position + View.transform.forward * (rig.CurrentCameraDistance + 4);
            point.y = rig.FeetWorldY;
            guard.transform.position = point;
            guard.transform.forward = Vector3.ProjectOnPlane(-View.transform.forward, Vector3.up).normalized;
            var box = guard.AddComponent<BoxCollider>();
            box.size = new Vector3(1, 2, .6f);
            box.center = Vector3.up;
            var target = guard.AddComponent<CombatTargetActor>();
            target.Initialize("v22_guard", "SyndicateGuard", 100);
            var catalog = game.Bootstrap.Catalog;
            var model = Object.Instantiate(catalog.playerCharacterPrefab, guard.transform);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            var playerModel = rig.CharacterVisualRoot.Find("SwatOperator_Model");
            if (playerModel) model.transform.localScale = playerModel.localScale;
            else failures.Add("未找到玩家模型");
            guard.AddComponent<HumanoidRuntimeAnimationDriver>().Initialize(guard.transform, catalog);
            Physics.SyncTransforms();
            int shots = combat.ShotsFiredCount, reloads = combat.ReloadCount;
            InputSystem.QueueStateEvent(mouse, aim.WithButton(MouseButton.Left));
            yield return null;
            var hud = game.UiController.GameplayHud.transform;
            var label = hud.Find("FloatingDamage")?.GetComponent<Text>();
            var marker = hud.Find("HitMarker")?.GetComponent<Text>();
            if (!mouse.leftButton.isPressed || combat.ShotsFiredCount != shots + 1 || target.Health >= 100 ||
                driver.CurrentAction != "RifleFire" || !label || !label.isActiveAndEnabled ||
                label.text != $"-{100 - target.Health}" || !marker || !marker.isActiveAndEnabled || marker.text != "×")
                failures.Add($"开火={mouse.leftButton.isPressed} 发射={combat.ShotsFiredCount - shots} HP={target.Health} 动作={driver.CurrentAction} 跳字={label?.text} 标记={marker?.text}");
            Capture("combat_hit", View);
            Object.Destroy(guard);
            InputSystem.QueueStateEvent(mouse, new MouseState());
            yield return Keys(Key.R);
            if (combat.ReloadCount != reloads + 1 || driver.CurrentAction != "PistolReload")
                failures.Add($"换弹次数={combat.ReloadCount - reloads} 动作={driver.CurrentAction}");
            yield return Keys();
            // The combat timer and the animation clip finish independently.
            float length = catalog.pistolReloadClip ? catalog.pistolReloadClip.length : 0f;
            float started = Time.realtimeSinceStartup;
            double releasedAt = driver.CurrentTime;
            while ((combat.IsReloading || driver.CurrentAction != "Idle") &&
                   Time.realtimeSinceStartup - started < length + 2f)
                yield return null;
            if (combat.IsReloading || driver.CurrentAction != "Idle" || combat.ReloadCount != reloads + 1 ||
                keyboard.rKey.isPressed || mouse.leftButton.isPressed || mouse.rightButton.isPressed)
                failures.Add($"换弹恢复失败 R={keyboard.rKey.isPressed} 左右键={mouse.leftButton.isPressed}/{mouse.rightButton.isPressed} " +
                    $"次数={combat.ReloadCount - reloads} 计时中={combat.IsReloading} 动作={driver.CurrentAction} " +
                    $"播放时间={releasedAt:F3}->{driver.CurrentTime:F3} 片长={length:F3} 时间倍率={Time.timeScale}");
        }

        protected IEnumerator VisitGarage()
        {
            yield return Keys(Key.G);
            yield return Keys();
            Focus(UiScreenState.GarageAndLoadout);
            // The starter sedan can already be on the street.
            var deploy = game.GaragePanel.GetDeployButton("veh_sedan_01");
            if (deploy && deploy.isActiveAndEnabled && deploy.IsInteractable())
                yield return Click(deploy, "出库");
            yield return Keys(Key.Escape);
            yield return Keys();
            Focus(UiScreenState.GameplayHud);
            if (!game.VehicleSpawner.VerifyUniqueInstances())
                failures.Add("退出车库后车辆实例重复或登记不一致");
        }

        protected IEnumerator CheckRoadsideLaunch()
        {
            var rig = game.Bootstrap.PlayerRig;
            var mount = game.VehicleMount;
            if (!game.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var sedan) || !sedan)
            {
                failures.Add("路边起步缺少 veh_sedan_01");
                yield break;
            }

            // Match the legacy route's road fixture before sending any driving input.
            var road = new Vector3(4f, .06f, -34f);
            sedan.TeleportAndReset(road, 0f);
            bool enabled = rig.Controller.enabled;
            rig.Controller.enabled = false;
            rig.transform.SetPositionAndRotation(road + new Vector3(-2.3f, .05f, 0f), Quaternion.identity);
            rig.Controller.enabled = enabled;
            rig.SetCameraAngles(0f, 10f);
            Physics.SyncTransforms();
            yield return null;
            if (Time.timeScale > 0) yield return new WaitForFixedUpdate();

            bool found = mount.TryGetMountCandidate(out var candidate);
            var body = sedan.GetComponent<Rigidbody>();
            var trace = new List<string> { $"E前 候选实例={EntityLabel(candidate.Root)} {DriveSample(sedan, body)}" };
            // Match TapKey's physics boundaries on both edges of E.
            yield return Keys(Key.E);
            if (Time.timeScale > 0) yield return new WaitForFixedUpdate();
            trace.Add("E按下 " + DriveSample(sedan, body));
            yield return Keys();
            if (Time.timeScale > 0) yield return new WaitForFixedUpdate();
            yield return null;
            trace.Add("E释放 " + DriveSample(sedan, body));
            bool hud = game.UiController.GameplayHud.DrivingPanelRoot.activeSelf;
            if (!found || candidate.Root != sedan.gameObject || !mount.IsMounted ||
                mount.CurrentVehicle != sedan || !sedan.IsPlayerControlled || !hud)
                failures.Add($"路边 E 候选={candidate.Root} 距离={candidate.Distance} 交通车={candidate.IsTraffic} " +
                    $"接管={mount.CurrentVehicle} 目标={sedan} HUD={hud} 拒绝={mount.LastRejectionCode}");
            yield return CheckBoost(sedan, "路边上车后", trace);
            // Leave this route mounted for scene unload. Drive covers normal E dismount.
            if (failures.Count > 0) failures.Add(string.Join("\n", trace));
        }

        private IEnumerator Drive()
        {
            var rig = game.Bootstrap.PlayerRig;
            var mount = game.VehicleMount;
            var start = rig.transform.position;
            game.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var sedan);
            float distance = sedan ? Vector3.Distance(start, sedan.transform.position) : -1;
            if (distance < 5 || distance > 7) failures.Add($"起始车距离={distance} 出生点={start}");
            int reloads = game.WeaponCombat.ReloadCount;
            yield return Keys(Key.W, Key.D);
            yield return new WaitForSecondsRealtime(.35f);
            float moved = Vector3.Distance(start, rig.transform.position);
            if (moved < .2f || rig.CurrentSpeed < .2f || rig.AnimationDriver.CurrentAction != "Walk" ||
                game.WeaponCombat.ReloadCount != reloads || keyboard.rKey.isPressed)
                failures.Add($"步行位移={moved} 速度={rig.CurrentSpeed} 动作={rig.AnimationDriver.CurrentAction} " +
                    $"播放时间={rig.AnimationDriver.CurrentTime:F3} R={keyboard.rKey.isPressed} 新增换弹={game.WeaponCombat.ReloadCount - reloads}");
            yield return Keys();
            int mounts = mount.MountCount, exits = mount.DismountCount;
            if (!mount.TryGetMountCandidate(out var candidate) || !sedan ||
                candidate.Root != sedan.gameObject || candidate.IsTraffic)
                failures.Add($"E 前候选={candidate.Root} 距离={candidate.Distance} 交通车={candidate.IsTraffic} 起始车={sedan}");
            yield return Keys(Key.E);
            yield return Keys();
            var car = mount.CurrentVehicle;
            if (!mount.IsMounted || !car || car != sedan || !car.IsPlayerControlled ||
                rig.enabled || !rig.AnimationDriver.IsDriving || mount.MountCount != mounts + 1)
                failures.Add($"上车={car} 次数={mount.MountCount - mounts} 输入归属={mount.ActiveInputOwner} 拒绝={mount.LastRejectionCode} 位置={rig.transform.position}");
            yield return Map(true);
            var actor = car ? car.transform : rig.transform;
            start = actor.position;
            var eye = View.transform.position;
            yield return CheckBoost(car, "地图关闭后");
            var body = car ? car.GetComponent<Rigidbody>() : null;
            string physics = DriveSample(car, body);
            yield return Keys(Key.W);
            moved = actor ? Vector3.ProjectOnPlane(actor.position - start, Vector3.up).magnitude : 0;
            float follow = Vector3.Distance(eye, View.transform.position);
            if (!mount.IsMounted || moved < .1f || follow < .05f || rig.AnimationDriver.CurrentAction != "DrivingLoop")
                failures.Add($"驾驶位移={moved} 镜头={follow} 动作={rig.AnimationDriver.CurrentAction} 物理后[{physics}] 跟随后[{DriveSample(car, body)}]");
            Capture("driving", View);
            float yaw = body ? body.rotation.eulerAngles.y : 0;
            yield return Keys(Key.W, Key.D);
            string steering = DriveSample(car, body);
            for (int i = 0; i < 10 && Time.timeScale > 0; i++)
                yield return new WaitForFixedUpdate();
            float turn = body ? Mathf.DeltaAngle(yaw, body.rotation.eulerAngles.y) : 0;
            yield return null;
            if (!car || mount.CurrentVehicle != car || !car.IsPlayerControlled || turn < 1f)
                failures.Add($"W+D 右转={turn} 输入归属={mount.ActiveInputOwner} 采样[{steering}] 转向后[{DriveSample(car, body)}]");
            yield return Keys();
            yield return Keys(Key.E);
            yield return Keys();
            if (mount.IsMounted || !rig.enabled || !rig.Controller.enabled || rig.AnimationDriver.IsDriving ||
                mount.ActiveInputOwner != InputOwnerMode.PlayerOnFoot || mount.DismountCount != exits + 1 ||
                (car && car.IsPlayerControlled))
                failures.Add($"下车后输入归属={mount.ActiveInputOwner} 下车次数={mount.DismountCount - exits} 动作={rig.AnimationDriver.CurrentAction}");
        }

        private IEnumerator CheckBoost(RealisticVehicleController car, string stage, List<string> roadside = null)
        {
            var mount = game.VehicleMount;
            var actor = car ? car.transform : game.Bootstrap.PlayerRig.transform;
            var start = actor.position;
            float nitro = car ? car.NitroCurrent : 0f;
            int collisions = car ? car.CollisionFeedbackCount : 0;
            var body = car ? car.GetComponent<Rigidbody>() : null;
            var origin = body ? body.position : start;
            var forward = body ? Vector3.ProjectOnPlane(body.rotation * Vector3.forward, Vector3.up).normalized : Vector3.zero;
            float peakTravel = 0, peakSpeed = 0;
            yield return Keys(Key.W, Key.LeftShift);
            roadside?.Add("W+Shift按下 " + DriveSample(car, body));
            string throttle = null;
            double fixedStart = Time.fixedTimeAsDouble;
            double previousTime = fixedStart;
            float previousTravel = 0;
            string firstIssue = !car || mount.CurrentVehicle != car || !car.IsPlayerControlled ? "起步前接管异常" :
                Keyboard.current != keyboard || !keyboard.wKey.isPressed || !keyboard.leftShiftKey.isPressed ? "按下帧输入未到达" : null;
            int ticks = 0, heldTicks = 0;
            while (ticks < 30 && Time.timeScale > 0f)
            {
                yield return new WaitForFixedUpdate();
                ticks++;
                bool held = Keyboard.current == keyboard && keyboard.wKey.isPressed && keyboard.leftShiftKey.isPressed;
                if (held) heldTicks++;
                if (ticks == 1 || (roadside != null && ticks % 10 == 0))
                {
                    string sample = DriveSample(car, body);
                    if (ticks == 1) throttle = sample;
                    roadside?.Add($"#{ticks} {sample}");
                }
                float travel = body ? Vector3.ProjectOnPlane(body.position - origin, Vector3.up).magnitude : 0;
                if (firstIssue == null)
                {
                    string issue = !car || mount.CurrentVehicle != car || !car.IsPlayerControlled ? "接管对象或控制权变化" :
                        !game.UiController.IsGameplayInputEnabled || !game.Bootstrap.FocusState.IsGameplayInputEnabled ? "界面门控" :
                        !held ? "键盘采样丢失" :
                        Time.fixedTimeAsDouble <= previousTime ? "物理时钟未推进" :
                        !body || body.isKinematic ? "无动态刚体" :
                        ReadControl(car, "_throttleInput") is float input && input <= 0f ? "W已按下但油门未生效" :
                        ReadControl(car, "_handbrakeHeld") is true ? "手刹未释放" :
                        !car.IsNitroActive ? "氮气未激活" :
                        travel + .0001f < previousTravel ? "刚体位移回退，核对碰撞和位置回写" :
                        travel == previousTravel ? "物理时钟推进但水平位移不变" : null;
                    if (issue != null)
                        firstIssue = $"#{ticks} {issue} {DriveSample(car, body)} {NearbyColliders(body)}";
                }
                previousTravel = travel;
                previousTime = Time.fixedTimeAsDouble;
                if (!body || !car) continue;
                peakTravel = Mathf.Max(peakTravel, travel);
                peakSpeed = Mathf.Max(peakSpeed, car.CurrentSpeedMps);
            }
            float bodyAdvance = body ? Vector3.ProjectOnPlane(body.position - origin, Vector3.up).magnitude : 0;
            float forwardAdvance = body ? Vector3.Dot(body.position - origin, forward) : 0;
            string physics = DriveSample(car, body);
            double fixedEnd = Time.fixedTimeAsDouble;
            bool boosted = car && car.IsNitroActive && car.NitroCurrent < nitro;
            // The interpolated Transform is published in the render loop, after the physics sample.
            if (roadside != null) yield return Keys();
            else yield return null;
            float advance = actor ? Vector3.ProjectOnPlane(actor.position - start, Vector3.up).magnitude : 0;
            if (roadside != null)
            {
                roadside.Add("松键后 " + DriveSample(car, body));
                if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
                float released = actor ? Vector3.ProjectOnPlane(actor.position - start, Vector3.up).magnitude : 0;
                float releasedBody = body ? Vector3.ProjectOnPlane(body.position - origin, Vector3.up).magnitude : 0;
                game.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var registered);
                roadside.Add($"松键后物理帧 登记={EntityLabel(registered)} 刚体位移={releasedBody:F3}m " + DriveSample(car, body));
                if (!car || registered != car || mount.CurrentVehicle != car || !car.IsPlayerControlled ||
                    car.IsNitroActive || keyboard.wKey.isPressed || keyboard.leftShiftKey.isPressed ||
                    !(releasedBody >= 1.8f))
                    failures.Add($"路边松键后接管或物理响应异常 登记={EntityLabel(registered)} 刚体位移={releasedBody:F3}m");
                if (released < 1.8f) failures.Add($"路边松键后位移={released:F3}m");
                if (firstIssue == null && ticks < 30) firstIssue = $"#{ticks + 1} 物理采样中止";
                if (firstIssue == null && bodyAdvance >= 1.8f && (advance < 1.8f || released < 1.8f))
                    firstIssue = "松键后显示位移不足，核对刚体插值和位置回写";
                if (released < 1.8f) roadside.Insert(0, $"首次异常={firstIssue ?? "未定位"}");
            }
            if (ticks != 30 || heldTicks != ticks || fixedEnd <= fixedStart || !body || !car ||
                mount.CurrentVehicle != car || !car.IsPlayerControlled || !boosted || bodyAdvance < 1.8f || advance < 1.8f ||
                !(forwardAdvance >= 1.8f))
                failures.Add($"{stage} W={keyboard.wKey.isPressed} Shift={keyboard.leftShiftKey.isPressed} " +
                    $"接管={mount.CurrentVehicle} 焦点={game.UiController.IsGameplayInputEnabled} 时间倍率={Time.timeScale} " +
                    $"输入归属={mount.ActiveInputOwner} 按住帧/物理帧={heldTicks}/{ticks} 时间={fixedStart}->{fixedEnd} 氮气={nitro}->{car?.NitroCurrent} " +
                    $"峰值速度={peakSpeed} 刚体最大位移={peakTravel} 碰撞={collisions}->{car?.CollisionFeedbackCount} 位移={advance:F2}m " +
                    $"刚体净位移={bodyAdvance:F2}m 前进={forwardAdvance:F2}m 首次异常={firstIssue ?? "未定位"} " +
                    $"首个物理帧[{throttle}] 物理后[{physics}] {NearbyColliders(body)}");
        }

        private static string NearbyColliders(Rigidbody body)
        {
            if (!body || !body.TryGetComponent<BoxCollider>(out var box)) return "无车身碰撞盒";
            // Use the physics pose even when the interpolated Transform is a frame behind.
            var scale = body.transform.lossyScale;
            var center = body.position + body.rotation * Vector3.Scale(box.center, scale);
            var half = Vector3.Scale(box.size, scale) * .5f + Vector3.one * .05f;
            var nearby = new List<string>();
            foreach (var hit in Physics.OverlapBox(center, half, body.rotation, Physics.AllLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.attachedRigidbody == body || Physics.GetIgnoreCollision(box, hit)) continue;
                nearby.Add($"{hit.name}({EntityLabel(hit)})@{hit.bounds.center:F2}");
            }
            return $"车身周边5cm=[{string.Join(", ", nearby)}]";
        }

        private static object ReadControl(RealisticVehicleController car, string name) =>
            typeof(RealisticVehicleController).GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(car);

        private string DriveSample(RealisticVehicleController car, Rigidbody body)
        {
            var mount = game.VehicleMount;
            var actual = mount.CurrentVehicle;
            string state = $"帧={Time.frameCount} fixed={Time.fixedTimeAsDouble:F4} timeScale={Time.timeScale} " +
                $"观察={EntityLabel(car)} 接管={EntityLabel(actual)} 归属={mount.ActiveInputOwner} " +
                $"UI={game.UiController.CurrentState} 门控={game.UiController.IsGameplayInputEnabled}/{game.Bootstrap.FocusState.IsGameplayInputEnabled} " +
                $"当前键盘={Keyboard.current == keyboard} W={keyboard.wKey.isPressed} Shift={keyboard.leftShiftKey.isPressed}";
            if (!car || !body) return $"{state} 车辆={car} 刚体={body}";
            // Read the controls consumed by FixedUpdate for diagnostics only.
            object Read(string name) => ReadControl(car, name);
            return $"{state} 车辆={car.VehicleId} 对象={EntityLabel(car.gameObject)} 玩家控制={car.IsPlayerControlled} 可驾驶={car.CanBeDriven} " +
                $"油门={Read("_throttleInput")} 转向={Read("_steerInput")} 氮气键={Read("_nitroHeld")} 手刹={Read("_handbrakeHeld")} " +
                $"运动学={body.isKinematic} 约束={body.constraints} 休眠={body.IsSleeping()} 碰撞={car.CollisionFeedbackCount} " +
                $"速度={body.linearVelocity:F4} 刚体={body.position:F4} Transform={car.transform.position:F4}";
        }

        static string EntityLabel(UnityEngine.Object target) => target ? target.GetEntityId().ToString() : "0";

        private IEnumerator Map(bool driving)
        {
            yield return Keys(Key.M);
            yield return Keys();
            Focus(UiScreenState.TacticalMapAndContracts);
            if (!driving) Capture("tactical_map", View);
            var mount = game.VehicleMount;
            var rig = game.Bootstrap.PlayerRig;
            var vehicle = mount.CurrentVehicle;
            var actor = vehicle ? vehicle.transform : rig.transform;
            var owner = mount.ActiveInputOwner;
            int interactions = rig.InteractCount;
            var start = actor.position;
            var rotation = View.transform.rotation;
            int shots = game.WeaponCombat.ShotsFiredCount;
            var pointer = new MouseState { position = new Vector2(1, 1), delta = new Vector2(140, 0) };
            InputSystem.QueueStateEvent(mouse, pointer.WithButton(MouseButton.Left));
            yield return Keys(Key.W, Key.C, Key.E);
            var delta = mouse.delta.ReadValue();
            if (!mouse.leftButton.isPressed || delta.x < 100) failures.Add($"地图鼠标输入={delta} 左键={mouse.leftButton.isPressed}");
            InputSystem.QueueStateEvent(mouse, new MouseState());
            yield return Keys();
            float moved = actor ? Vector3.Distance(start, actor.position) : float.PositiveInfinity;
            float turn = Quaternion.Angle(rotation, View.transform.rotation);
            if (mount.IsMounted != driving || mount.CurrentVehicle != vehicle || owner != mount.ActiveInputOwner ||
                rig.InteractCount != interactions || moved > .01f || turn > .5f || rig.IsCrouching ||
                game.WeaponCombat.ShotsFiredCount != shots)
                failures.Add($"地图冲突 驾驶={driving} 位移={moved} 转角={turn} 输入归属={owner}->{mount.ActiveInputOwner} " +
                    $"交互={rig.InteractCount - interactions} 射击={game.WeaponCombat.ShotsFiredCount - shots} 蹲下={rig.IsCrouching}");
            yield return Keys(Key.Escape);
            yield return Keys();
            Focus(UiScreenState.GameplayHud);
            if (mount.CurrentVehicle != vehicle || mount.ActiveInputOwner != owner ||
                (driving ? !vehicle || !vehicle.IsPlayerControlled : !rig.enabled || !rig.Controller.enabled))
                failures.Add($"地图关闭后控制未恢复 驾驶={driving} 输入归属={owner}->{mount.ActiveInputOwner} 车辆={mount.CurrentVehicle}");
        }

        private void Focus(UiScreenState expected)
        {
            var ui = game.UiController;
            bool play = expected == UiScreenState.GameplayHud;
            var mode = play ? CursorLockMode.Locked : CursorLockMode.None;
            Canvas.ForceUpdateCanvases();
            if (ui.CurrentState != expected || ui.GetVisibleScreenCount() != 1 ||
                ui.IsGameplayInputEnabled != play || ui.DesiredCursorLockMode != mode ||
                game.Bootstrap.FocusState.DesiredCursorLockMode != mode ||
                Cursor.visible == play || Time.timeScale != (play ? 1 : 0))
                failures.Add($"期望={expected} 实际={ui.CurrentState} 锁定={ui.DesiredCursorLockMode} 可见={Cursor.visible} 时间={Time.timeScale}");
            foreach (var label in ui.RootCanvas.GetComponentsInChildren<Text>())
                if (label.enabled && label.horizontalOverflow == HorizontalWrapMode.Wrap &&
                    label.verticalOverflow == VerticalWrapMode.Truncate &&
                    label.preferredHeight > label.rectTransform.rect.height + 2 && !label.resizeTextForBestFit)
                    failures.Add($"{expected} 文本裁切 {label.name} {label.preferredHeight}/{label.rectTransform.rect.height}");
        }

        private IEnumerator Keys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            if (Time.timeScale > 0f && InputSystem.settings.updateMode == InputSettings.UpdateMode.ProcessEventsInFixedUpdate)
                yield return new WaitForFixedUpdate();
            yield return null;
            if (Keyboard.current != keyboard || (keys.Length == 0 && keyboard.anyKey.isPressed))
                failures.Add($"{game.UiController.CurrentState} 当前键盘={Keyboard.current?.deviceId} 注入={keyboard.deviceId} " +
                    $"期望=[{string.Join(",", keys)}] 按住={keyboard.anyKey.isPressed} 帧={Time.frameCount}");
            foreach (var key in keys)
                if (!keyboard[key].isPressed) failures.Add($"{game.UiController.CurrentState} 按键未到达 {key}");
        }

        private IEnumerator Click(Button button, string caption)
        {
            Canvas.ForceUpdateCanvases();
            var rect = (RectTransform)button.transform;
            var pos = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            int clicks = 0;
            void Count() => clicks++;
            button.onClick.AddListener(Count);
            bool pressed;
            try
            {
                var pointer = new MouseState { position = pos };
                InputSystem.QueueStateEvent(mouse, pointer);
                yield return null;
                InputSystem.QueueStateEvent(mouse, pointer.WithButton(MouseButton.Left));
                yield return null;
                pressed = Mouse.current == mouse && mouse.leftButton.isPressed;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = pos });
                yield return null;
            }
            finally
            {
                if (button) button.onClick.RemoveListener(Count);
            }
            if (!button || !pressed || mouse.leftButton.isPressed || clicks != 1 ||
                !button.GetComponentInChildren<Text>(true).text.Contains(caption))
                failures.Add($"{caption} 坐标={pos} 按下={pressed} 点击={clicks}");
        }
    }
}
