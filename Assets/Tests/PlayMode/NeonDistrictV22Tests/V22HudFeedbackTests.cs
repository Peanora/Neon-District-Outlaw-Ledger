using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.UI.Core;
using NeonDistrict.UI.Screens;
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
    public class V22DrivingHudTests
    {
        private Keyboard keyboard;
        private string saves;

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            Time.timeScale = 1f;
            var scene = SceneManager.GetSceneByPath(RealisticAssetPaths.SceneAssetPath);
            if (scene.isLoaded)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("DrivingHudCleanup"));
                yield return SceneManager.UnloadSceneAsync(scene);
            }
            if (saves != null && Directory.Exists(saves)) Directory.Delete(saves, true);
        }

        private GameRuntimeCoordinator game;

        [UnitySetUp]
        public IEnumerator LoadDrivingScene()
        {
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            saves = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString("N"));
            game = GameRuntimeCoordinator.BootstrapForScene(saves, UiScreenState.GameplayHud);
            keyboard = InputSystem.AddDevice<Keyboard>();
        }

        [UnityTest]
        public IEnumerator UnloadingWhileDrivingDoesNotBroadcastDismount()
        {
            yield return null;
            Assert.IsTrue(game.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var car));
            var rig = game.Bootstrap.PlayerRig;
            var road = new Vector3(4f, .06f, -34f);
            car.TeleportAndReset(road, 0f);
            rig.Controller.enabled = false;
            rig.transform.SetPositionAndRotation(road + new Vector3(-2.3f, .05f, 0), Quaternion.identity);
            rig.Controller.enabled = true;
            Physics.SyncTransforms();
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
            yield return null;
            Assert.IsTrue(keyboard.eKey.isPressed);
            Assert.AreEqual(car, game.VehicleMount.CurrentVehicle);
            int callbacks = 0;
            game.VehicleMount.OnMountStateChanged += (mounted, vehicle) => callbacks++;
            car.OnVehicleDisabled += (vehicle, state) => callbacks++;
            var scene = car.gameObject.scene;
            SceneManager.SetActiveScene(SceneManager.CreateScene("MountedCleanup"));
            yield return SceneManager.UnloadSceneAsync(scene);
            Assert.AreEqual(0, callbacks, "卸载场景时触发了车辆停用或乘降事件");
        }

        [UnityTest]
        public IEnumerator DriverEquipmentDoesNotBlockThePromptedCar()
        {
            var hud = game.UiController.GameplayHud;
            var rig = game.Bootstrap.PlayerRig;
            var gear = new GameObject("DriverEquipment").AddComponent<BoxCollider>();
            gear.transform.SetParent(rig.transform, false);
            gear.center = Vector3.up + Vector3.forward;
            gear.size = Vector3.one * .3f;
            // Driving suspends solid equipment, while active sensors need pairwise isolation.
            gear.isTrigger = true;
            var solidGear = gear.gameObject.AddComponent<BoxCollider>();
            solidGear.center = gear.center;
            solidGear.size = gear.size;
            var failures = new List<string>();
            yield return null;
            if (!game.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var car))
                failures.Add("缺少初始轿车");
            else
            {
                var hull = car.GetComponent<BoxCollider>();
                var body = car.GetComponent<Rigidbody>();
                var interpolation = body.interpolation;
                var detection = body.collisionDetectionMode;
                var childHull = new GameObject("DoorCollider").AddComponent<BoxCollider>();
                childHull.transform.SetParent(car.transform, false);
                childHull.center = hull.center;
                childHull.size = hull.size * .5f;
                var parkedMaterial = hull.sharedMaterial;
                var doorMaterial = childHull.sharedMaterial;
                childHull.gameObject.SetActive(false);
                var road = new Vector3(4f, .06f, -34f);
                car.TeleportAndReset(road, 0f);
                rig.Controller.enabled = false;
                rig.transform.SetPositionAndRotation(road + new Vector3(-2.3f, .05f, 0), Quaternion.identity);
                rig.Controller.enabled = true;
                Physics.SyncTransforms();
                yield return null;
                if (hud.DisplayedContextKey != "E" || hud.DisplayedContextPrompt != $"驾驶 {car.DisplayName}")
                    failures.Add($"上车提示={hud.DisplayedContextKey} {hud.DisplayedContextPrompt}");
                var mount = game.VehicleMount;
                if (!solidGear.enabled || !gear.enabled || Physics.GetIgnoreCollision(hull, gear))
                    failures.Add("上车前装备碰撞体未启用或已忽略车身");
                int consumed = PlayerVehicleMountController.LastInteractConsumedFrame;
                if (!mount.TryGetMountCandidate(out var candidate) || candidate.Root != car.gameObject ||
                    PlayerVehicleMountController.LastInteractConsumedFrame != consumed)
                    failures.Add($"E 前候选={candidate.Root} 距离={candidate.Distance} 消费帧={consumed}->{PlayerVehicleMountController.LastInteractConsumedFrame}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                yield return null;
                if (PlayerVehicleMountController.LastInteractConsumedFrame == consumed ||
                    !game.UiController.IsGameplayInputEnabled || !game.Bootstrap.FocusState.IsGameplayInputEnabled)
                    failures.Add($"E 消费帧={consumed}->{PlayerVehicleMountController.LastInteractConsumedFrame} 归属={mount.ActiveInputOwner} UI={game.UiController.CurrentState} 焦点={game.Bootstrap.FocusState.ActiveTopPanel}");
                if (!keyboard.eKey.isPressed || game.VehicleMount.CurrentVehicle != car ||
                    !Physics.GetIgnoreCollision(hull, gear) || hud.DisplayedContextPrompt != "下车")
                    failures.Add($"E={keyboard.eKey.isPressed} 车辆={game.VehicleMount.CurrentVehicle} 提示={hud.DisplayedContextPrompt} 忽略装备={Physics.GetIgnoreCollision(hull, gear)}");
                if (!hud.ContextPromptRoot.activeInHierarchy || hud.DisplayedContextKey != "E")
                    failures.Add($"下车提示可见={hud.ContextPromptRoot.activeInHierarchy} 按键={hud.DisplayedContextKey}");
                if (solidGear.enabled || !gear.enabled)
                    failures.Add($"上车后实体装备启用={solidGear.enabled} 触发器启用={gear.enabled}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
                if (keyboard.eKey.isPressed || game.VehicleMount.CurrentVehicle != car)
                    failures.Add($"松开 E 后按键={keyboard.eKey.isPressed} 车辆={game.VehicleMount.CurrentVehicle}");
                var start = body.position;
                float displayStart = car.transform.position.z;
                float nitro = car.NitroCurrent;
                var lateGear = gear.gameObject.AddComponent<SphereCollider>();
                lateGear.center = Vector3.up + Vector3.forward * hull.size.z * .5f;
                lateGear.radius = .2f;
                lateGear.isTrigger = true;
                var lateSolidGear = gear.gameObject.AddComponent<SphereCollider>();
                lateSolidGear.center = lateGear.center;
                lateSolidGear.radius = lateGear.radius;
                childHull.gameObject.SetActive(true);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                yield return null;
                bool received = keyboard.wKey.isPressed && keyboard.leftShiftKey.isPressed;
                string SampleDrive() =>
                    $"帧={Time.frameCount} 物理时间={Time.fixedTime:F3} 当前键盘={Keyboard.current == keyboard} " +
                    $"W/Shift={keyboard.wKey.isPressed}/{keyboard.leftShiftKey.isPressed} 焦点={game.UiController.IsGameplayInputEnabled}/{game.Bootstrap.FocusState.IsGameplayInputEnabled} " +
                    $"目标一致={mount.CurrentVehicle == car} 控制={car.IsPlayerControlled} 氮气={car.IsNitroActive} " +
                    $"运动学={body.isKinematic} 速度={body.linearVelocity.z:F3} 刚体Z={body.position.z:F3} 显示Z={car.transform.position.z:F3}";
                var sampled = SampleDrive();
                string firstStep = null, lastStep = null;
                int boosted = 0;
                for (int i = 0; i < 30 && Time.timeScale > 0; i++)
                {
                    yield return new WaitForFixedUpdate();
                    if (solidGear.enabled || lateSolidGear.enabled || !gear.enabled || !lateGear.enabled)
                        failures.Add($"驾驶第{i + 1}步实体启用={solidGear.enabled}/{lateSolidGear.enabled} 触发器启用={gear.enabled}/{lateGear.enabled}");
                    if (car.IsNitroActive) boosted++;
                    if (i == 0) firstStep = SampleDrive();
                    if (i == 29) lastStep = SampleDrive();
                }
                yield return null;
                float advance = body.position.z - start.z;
                float displayAdvance = car.transform.position.z - displayStart;
                if (!Physics.GetIgnoreCollision(childHull, gear) || !Physics.GetIgnoreCollision(childHull, lateGear))
                    failures.Add($"车门隔离原装备={Physics.GetIgnoreCollision(childHull, gear)} 后挂装备={Physics.GetIgnoreCollision(childHull, lateGear)} 装备激活={gear.gameObject.activeInHierarchy} 车门激活={childHull.gameObject.activeInHierarchy}");
                if (!hull.sharedMaterial || childHull.sharedMaterial != hull.sharedMaterial ||
                    hull.sharedMaterial.staticFriction != 0f || hull.sharedMaterial.dynamicFriction != 0f)
                    failures.Add("驾驶时车身与后启用的车门未共用零摩擦材质");
                if (advance < 1.8f)
                {
                    var bounds = hull.bounds;
                    foreach (var other in Physics.OverlapBox(bounds.center, bounds.extents + Vector3.one * .02f,
                                 Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Ignore))
                    {
                        if (other.attachedRigidbody == body || Physics.GetIgnoreCollision(hull, other)) continue;
                        failures.Add($"起步位移不足时车身附近碰撞体={other.name} 范围={other.bounds}");
                    }
                }
                if (!Physics.GetIgnoreCollision(hull, lateGear) || game.VehicleMount.CurrentVehicle != car ||
                    car.NitroCurrent >= nitro || displayAdvance < 1.8f)
                    failures.Add($"后挂装备隔离={Physics.GetIgnoreCollision(hull, lateGear)} 车辆={game.VehicleMount.CurrentVehicle} 氮气={nitro}->{car.NitroCurrent} 刚体={advance:F2}m 显示={displayAdvance:F2}m 休眠={body.IsSleeping()}");
                if (!received || !car.IsPlayerControlled || !car.IsNitroActive || advance < 1.8f ||
                    !hud.DrivingPanelRoot.activeSelf || hud.CurrentSnapshot.SpeedKmh <= 0)
                    failures.Add($"W+Shift={received} 焦点={game.Bootstrap.FocusState.IsGameplayInputEnabled} 控制={car.IsPlayerControlled} 氮气={car.IsNitroActive} 位移={advance:F2}m 速度={car.CurrentSpeedMps} HUD={hud.DisplayedSpeedSummary}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
                float released = car.transform.position.z - displayStart;
                if (keyboard.wKey.isPressed || keyboard.leftShiftKey.isPressed || car.IsNitroActive ||
                    released < 1.8f || body.interpolation != interpolation || body.collisionDetectionMode != detection)
                    failures.Add($"松键后显示={released:F2}m 刚体={body.position.z - start.z:F2}m 氮气={car.IsNitroActive} 插值={body.interpolation} 碰撞={body.collisionDetectionMode}");
                if (failures.Count > 0)
                    failures.Add($"起点Z={start.z:F3}/{displayStart:F3} 增压步数={boosted}/30 采样[{sampled}] 首步[{firstStep}] 末步[{lastStep}] 松键[{SampleDrive()}]");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                yield return null;
                if (!keyboard.eKey.isPressed || game.VehicleMount.IsMounted ||
                    Physics.GetIgnoreCollision(hull, gear) || hud.DrivingPanelRoot.activeSelf)
                    failures.Add($"下车后驾驶={game.VehicleMount.IsMounted} 忽略装备={Physics.GetIgnoreCollision(hull, gear)} HUD={hud.DrivingPanelRoot.activeSelf}");
                if (Physics.GetIgnoreCollision(hull, lateGear) || !rig.Controller.enabled)
                    failures.Add("下车后未恢复后挂装备碰撞或步行控制器");
                if (!solidGear.enabled || !lateSolidGear.enabled || !gear.enabled || !lateGear.enabled ||
                    Physics.GetIgnoreCollision(hull, solidGear) || Physics.GetIgnoreCollision(hull, lateSolidGear) ||
                    Physics.GetIgnoreCollision(childHull, solidGear) || Physics.GetIgnoreCollision(childHull, lateSolidGear))
                    failures.Add("下车后原装备或后挂装备未恢复启用及车身、车门碰撞");
                if (Physics.GetIgnoreCollision(childHull, gear) || Physics.GetIgnoreCollision(childHull, lateGear))
                    failures.Add("下车后未恢复车门与乘员装备碰撞");
                if (hull.sharedMaterial != parkedMaterial || childHull.sharedMaterial != doorMaterial)
                    failures.Add("下车后未分别恢复车身与车门的原始材质");
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }
    }

    public class V22HudFeedbackTests
    {
        [Test]
        public void DamagePoolRejectsInvalidHitsWithoutDisturbingVisibleDamage()
        {
            var root = new GameObject("DamageCanvas", typeof(RectTransform), typeof(Canvas));
            var camera = new GameObject("ProjectionCamera").AddComponent<Camera>();
            try
            {
                root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var presenter = root.AddComponent<FloatingDamagePresenter>();
                var target = root.AddComponent<CombatTargetActor>();
                target.Initialize("guard", "Hostile", 80);
                var point = camera.ViewportToWorldPoint(new Vector3(.25f, .65f, 6));
                CombatFeedback Hit(Vector3 position, int damage, bool reload = false) =>
                    new CombatFeedback("rifle", Vector3.zero, new WeaponHitInfo(true, position,
                        Vector3.back, "rifle", damage, target, null), isReload: reload);
                int applied = target.ApplyCombatDamage(12, point, Vector3.back, "rifle");
                var valid = Hit(point, applied);
                Assert.IsTrue(presenter.TryShow(valid, camera));
                Assert.AreEqual(1, presenter.ActiveCount);
                var label = root.transform.Find("FloatingDamage").GetComponent<Text>();
                Assert.AreEqual("-12", label.text);
                Assert.IsTrue(RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    (RectTransform)root.transform, camera.WorldToScreenPoint(point), null, out var expected));
                Assert.Less(Vector2.Distance(expected, label.rectTransform.anchoredPosition), .1f);

                void Reject(CombatFeedback feedback, Camera projection, string reason)
                {
                    Assert.IsFalse(presenter.TryShow(feedback, projection), reason);
                    Assert.AreEqual(1, presenter.ActiveCount, reason);
                    Assert.AreEqual(1, root.transform.childCount, reason);
                    Assert.IsTrue(label.gameObject.activeSelf, reason);
                    Assert.AreEqual("-12", label.text, reason);
                }
                Reject(valid, null, "无相机");
                Reject(Hit(Vector3.back, applied), camera, "相机背后");
                Reject(Hit(camera.ViewportToWorldPoint(new Vector3(1.2f, .5f, 6)), applied), camera, "视口外");
                Reject(Hit(Vector3.forward * (camera.farClipPlane + 1), applied), camera, "远裁剪面外");
                Reject(Hit(Vector3.forward * (camera.nearClipPlane * .5f), applied), camera, "近裁剪面内");
                Reject(Hit(point, 0), camera, "零伤害");
                Reject(Hit(point, applied, true), camera, "换弹");
                Reject(new CombatFeedback("rifle", Vector3.zero), camera, "未命中");
                target.Initialize("civilian", "Civilian", 80);
                Reject(Hit(point, applied), camera, "非敌人");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(camera.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator MouseShotShowsOneDamageNumberAndRecyclesIt()
        {
            var config = ExternalConfigCatalog.LoadFromFile(Path.Combine(Application.streamingAssetsPath,
                "Config", "game_catalog.json"));
            var ledger = new AccountLedger(config.Data.InitialEconomy, config);
            var model = new PlayerCombatModel(config, ledger, ledger.EventLog, equipDefaultWeapons: true);
            var root = new GameObject("HudCanvas", typeof(RectTransform), typeof(Canvas));
            var actor = new GameObject("Shooter");
            var enemy = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var mouse = InputSystem.AddDevice<Mouse>();
            var failures = new List<string>();
            float scale = Time.timeScale;
            try
            {
                Time.timeScale = 1;
                root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var hud = new GameObject("Hud", typeof(RectTransform)).AddComponent<GameplayHudPanel>();
                hud.Initialize(root.transform);
                actor.transform.position = Vector3.up * 500;
                var camera = actor.AddComponent<Camera>();
                enemy.transform.position = actor.transform.position + Vector3.forward * 6;
                enemy.transform.localScale = new Vector3(3, 3, 1);
                var target = enemy.AddComponent<CombatTargetActor>();
                target.Initialize("guard", "Hostile", 7);
                Physics.SyncTransforms();
                var combat = actor.AddComponent<WeaponCombatController>();
                combat.Initialize(model, null, null, aimCamera: camera);
                var events = new List<CombatFeedback>();
                combat.FeedbackPublished += events.Add;
                hud.BindCombatFeedback(combat, camera);
                hud.BindCombatFeedback(combat, camera);
                var presenter = hud.GetComponent<FloatingDamagePresenter>();
                var marker = hud.transform.Find("HitMarker").GetComponent<Text>();
                var arm = (RectTransform)hud.transform.Find("CrosshairArm0");
                yield return null;
                float rest = arm.anchoredPosition.magnitude;
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
                if (!mouse.leftButton.isPressed || events.Count != 1 || events[0].ActualDamage != 7 ||
                    !events[0].KnockedDown || target.Health != 0)
                    failures.Add($"开火={mouse.leftButton.isPressed} 事件={events.Count} 生命={target.Health}");
                var label = hud.transform.Find("FloatingDamage")?.GetComponent<Text>();
                var border = label ? label.GetComponent<Outline>() : null;
                if (!border || border.effectColor.r <= border.effectColor.g ||
                    label.GetComponents<Shadow>().Length < 2 || label.color.r <= label.color.b ||
                    label.color.g <= label.color.b)
                    failures.Add("击倒跳字缺少金色文字、红色描边或独立阴影");
                if (marker.color.r <= marker.color.g || marker.color.r <= marker.color.b)
                    failures.Add($"命中标记未显示红色 颜色={marker.color}");
                if (!label || label.text != "-7" || label.color.b >= .5f || presenter.ActiveCount != 1 ||
                    !marker.gameObject.activeSelf || marker.text != "×")
                    failures.Add($"跳字={label?.text} 数量={presenter.ActiveCount} 命中标记={marker.gameObject.activeSelf}");
                float start = label ? label.rectTransform.anchoredPosition.y : 0;
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return null;
                if (arm.anchoredPosition.magnitude <= rest)
                    failures.Add($"准星未扩散 初始={rest} 当前={arm.anchoredPosition.magnitude}");
                var directions = new[] { Vector2.left, Vector2.right, Vector2.up, Vector2.down };
                for (int i = 0; i < directions.Length; i++)
                {
                    var part = (RectTransform)hud.transform.Find($"CrosshairArm{i}");
                    if (!part || !part.gameObject.activeInHierarchy ||
                        Vector2.Distance(part.anchoredPosition, directions[i] * arm.anchoredPosition.magnitude) > .1f)
                        failures.Add($"准星臂{i}未对称扩散 位置={part?.anchoredPosition} 后坐力={combat.CurrentRecoil}");
                }
                yield return new WaitForSecondsRealtime(.25f);
                if (!label || label.rectTransform.anchoredPosition.y <= start || label.color.a >= 1 ||
                    marker.gameObject.activeSelf) failures.Add("上飘、淡出或命中标记时长异常");
                yield return new WaitForSecondsRealtime(.65f);
                if (presenter.ActiveCount != 0 || !label || label.gameObject.activeSelf)
                    failures.Add($"跳字未回收 数量={presenter.ActiveCount}");
                if (events.Count > 0 && presenter.TryShow(events[0], camera))
                {
                    if (!label || !label.gameObject.activeSelf)
                        failures.Add("回收后的跳字未复用原文本对象");
                    hud.BindCombatFeedback(combat, camera);
                    if (presenter.ActiveCount != 1) failures.Add("重复绑定清除了当前跳字");
                    hud.BindCombatFeedback(combat, null);
                    if (presenter.ActiveCount != 0) failures.Add("移除投影相机后仍残留旧跳字");
                    hud.BindCombatFeedback(combat, camera);
                    if (!presenter.TryShow(events[0], camera)) failures.Add("恢复相机后无法复用跳字");
                    var snapshot = hud.CurrentSnapshot;
                    snapshot.IsDriving = true;
                    snapshot.ContextPromptKey = "E";
                    snapshot.ContextPromptAction = "下车";
                    hud.ApplySnapshot(snapshot);
                    if (!hud.DrivingPanelRoot.activeSelf || hud.DisplayedContextKey != "E" ||
                        hud.DisplayedContextPrompt != "下车" || presenter.ActiveCount != 0 ||
                        !label || label.gameObject.activeSelf)
                        failures.Add($"驾驶提示={hud.DisplayedContextKey} {hud.DisplayedContextPrompt} 残留跳字={presenter.ActiveCount}");
                    snapshot.IsDriving = false;
                    snapshot.ContextPromptAction = string.Empty;
                    hud.ApplySnapshot(snapshot);
                    if (hud.DrivingPanelRoot.activeSelf || hud.ContextPromptRoot.activeSelf)
                        failures.Add("下车后仍显示驾驶面板或下车提示");
                }
                else failures.Add("真实命中跳字回收后无法复用");
                hud.BindCombatFeedback(null, null);
                target.Initialize("guard", "Hostile", 7);
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
                if (!mouse.leftButton.isPressed || events.Count != 2 || target.Health != 0 ||
                    presenter.ActiveCount != 0 || marker.gameObject.activeSelf)
                    failures.Add($"解绑后事件={events.Count} 生命={target.Health} 跳字={presenter.ActiveCount}");
            }
            finally
            {
                Time.timeScale = scale;
                InputSystem.RemoveDevice(mouse);
                Object.Destroy(root);
                Object.Destroy(actor);
                Object.Destroy(enemy);
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }
    }
}
