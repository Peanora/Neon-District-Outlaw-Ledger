using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class V22HumanoidAnimationTests
    {
        [UnityTest]
        public IEnumerator MountedDriverKeepsFootCapsuleOutOfMovingCar()
        {
            var failures = new List<string>();
            var root = new GameObject("DriverPhysics");
            var keyboard = InputSystem.AddDevice<Keyboard>();
            float scale = Time.timeScale;
            try
            {
                Time.timeScale = 1f;
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.transform.SetParent(root.transform);
                floor.transform.position = Vector3.up * 499.5f;
                floor.transform.localScale = new Vector3(60, 1, 60);
                var camera = new GameObject("Chase").AddComponent<Camera>();
                camera.transform.SetParent(root.transform);
                var rig = new GameObject("Driver").AddComponent<ThirdPersonPlayerRig>();
                rig.transform.SetParent(root.transform);
                rig.transform.position = new Vector3(-2.3f, 500.1f, 0);
                rig.Initialize(RealisticAssetCatalog.LoadOrCreateRuntime(), camera, null, null);
                var gear = new GameObject("HandGear").AddComponent<BoxCollider>();
                var hand = rig.AnimationDriver.RightHand;
                if (!hand) failures.Add("驾驶员缺少右手骨骼");
                gear.transform.SetParent(hand ? hand : rig.CharacterVisualRoot, false);
                gear.size = Vector3.one * .12f;
                var inactiveGear = gear.gameObject.AddComponent<SphereCollider>();
                inactiveGear.enabled = false;
                var car = new GameObject("TestCar").AddComponent<RealisticVehicleController>();
                car.transform.SetParent(root.transform);
                car.transform.position = Vector3.up * 500.06f;
                car.Initialize(null, null);
                var body = car.GetComponent<Rigidbody>();
                var mount = root.AddComponent<PlayerVehicleMountController>();
                mount.Initialize(rig, null, null);
                Physics.SyncTransforms();
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                yield return null;
                if (!keyboard.eKey.isPressed || mount.CurrentVehicle != car || !rig.AnimationDriver.IsDriving)
                    failures.Add($"上车 E={keyboard.eKey.isPressed} 车辆={mount.CurrentVehicle} 动作={rig.AnimationDriver.CurrentAction}");
                if (gear.enabled || !gear.gameObject.activeInHierarchy || !rig.AnimationDriver.Animator.isActiveAndEnabled)
                    failures.Add($"驾驶员装备碰撞={gear.enabled} 骨架激活={rig.AnimationDriver.Animator.isActiveAndEnabled}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;

                // Respawn and equipment changes after the mount has moved the skeleton.
                double mountedTime = rig.AnimationDriver.CurrentTime;
                rig.Controller.enabled = true;
                gear.enabled = true;
                if (!rig.SetDriving(true) || rig.Controller.enabled || gear.enabled ||
                    rig.AnimationDriver.CurrentTime != mountedTime)
                    failures.Add($"重复驾驶 胶囊={rig.Controller.enabled} 装备={gear.enabled} " +
                        $"动画时间={mountedTime}->{rig.AnimationDriver.CurrentTime}");

                // A later change without another mount notification must also be caught.
                rig.Controller.enabled = true;
                gear.enabled = true;
                var attachment = new GameObject("DriverAttachment").AddComponent<BoxCollider>();
                attachment.transform.SetParent(rig.transform, false);
                attachment.center = Vector3.up * .8f;
                var sensor = attachment.gameObject.AddComponent<SphereCollider>();
                sensor.isTrigger = true;
                double poseStart = rig.AnimationDriver.CurrentTime;
                float start = car.transform.position.z;
                float physicsStart = body.position.z;
                float nitro = car.NitroCurrent;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                yield return null;
                if (!keyboard.wKey.isPressed || !keyboard.leftShiftKey.isPressed)
                    failures.Add("驾驶 W+Shift 事件未到达");
                bool poseAdvanced = false;
                for (int i = 0; i < 30; i++)
                {
                    yield return new WaitForFixedUpdate();
                    if (i == 0 && (rig.Controller.enabled || gear.enabled || attachment.enabled))
                        failures.Add($"首个驾驶物理步 胶囊={rig.Controller.enabled} 装备={gear.enabled} 附件={attachment.enabled}");
                    poseAdvanced |= rig.AnimationDriver.CurrentTime != poseStart;
                }
                float advance = car.transform.position.z - start;
                float physicsAdvance = body.position.z - physicsStart;
                if (attachment.enabled || !sensor.enabled || inactiveGear.enabled)
                    failures.Add($"驾驶期间附件碰撞={attachment.enabled} 触发器={sensor.enabled} 原停用碰撞={inactiveGear.enabled}");
                if (!rig.AnimationDriver.Animator.isActiveAndEnabled || !poseAdvanced)
                    failures.Add($"真实驾驶动画未推进 {poseStart}->{rig.AnimationDriver.CurrentTime}");
                if (mount.CurrentVehicle != car || !car.IsNitroActive || physicsAdvance < 1.8f || gear.enabled)
                    failures.Add($"驾驶车辆={mount.CurrentVehicle} 氮气激活={car.IsNitroActive} 刚体位移={physicsAdvance} " +
                        $"显示位移={advance} 休眠={body.IsSleeping()} 装备碰撞={gear.enabled}");
                if (rig.Controller.enabled || !car.IsPlayerControlled || car.NitroCurrent >= nitro || advance < 1.8f)
                    failures.Add($"驾驶 碰撞体={rig.Controller.enabled} 控制权={car.IsPlayerControlled} " +
                        $"氮气={nitro}->{car.NitroCurrent} 速度={car.CurrentSpeedMps} 前进={advance}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                yield return null;
                if (!keyboard.eKey.isPressed || mount.IsMounted || !rig.Controller.enabled || rig.AnimationDriver.IsDriving)
                    failures.Add($"下车 E={keyboard.eKey.isPressed} 驾驶={mount.IsMounted} 碰撞体={rig.Controller.enabled}");
                if (!gear.enabled || inactiveGear.enabled)
                    failures.Add($"下车后装备碰撞状态错误 active={gear.enabled} inactive={inactiveGear.enabled}");
                if (!attachment.enabled || !sensor.enabled)
                    failures.Add($"下车后附件碰撞={attachment.enabled} 触发器={sensor.enabled}");
                Assert.IsEmpty(failures, string.Join("\n", failures));
            }
            finally
            {
                Time.timeScale = scale;
                InputSystem.RemoveDevice(keyboard);
                Object.Destroy(root);
            }
        }

        private static Bounds SkinBounds(SkinnedMeshRenderer skin, Mesh sample)
        {
            skin.BakeMesh(sample, false);
            var points = sample.vertices;
            var matrix = skin.transform.localToWorldMatrix;
            var range = new Bounds(matrix.MultiplyPoint3x4(points[0]), Vector3.zero);
            foreach (var point in points) range.Encapsulate(matrix.MultiplyPoint3x4(point));
            return range;
        }

        [UnityTest]
        public IEnumerator WalkingWrapsAndDrivingContinuesWithoutFootController()
        {
            var catalog = RealisticAssetCatalog.LoadOrCreateRuntime();
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var actor = new GameObject("WalkingTest");
            var camera = new GameObject("TestCamera").AddComponent<Camera>();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            float scale = Time.timeScale;
            var failures = new List<string>();
            var sample = new Mesh();
            try
            {
                Time.timeScale = 1f;
                floor.transform.position = new Vector3(0, 499.5f, 0);
                floor.transform.localScale = new Vector3(200, 1, 200);
                actor.transform.position = Vector3.up * 500;
                Physics.SyncTransforms();
                var rig = actor.AddComponent<ThirdPersonPlayerRig>();
                rig.Initialize(catalog, camera, null, null);
                var driver = rig.AnimationDriver;
                var animator = driver.Animator;
                Assert.AreSame(catalog.playerCharacterPrefab.GetComponentInChildren<Animator>().avatar, animator.avatar);
                Assert.AreSame(animator.GetBoneTransform(HumanBodyBones.RightHand), driver.RightHand);
                Assert.IsNotNull(driver.RightHand);
                var skins = rig.CharacterVisualRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var head = skins.First(s => s.name.Contains("Soldier_head"));
                var body = skins.First(s => s.name.Contains("Soldier_body"));
                var skull = animator.GetBoneTransform(HumanBodyBones.Head);
                var neck = animator.GetBoneTransform(HumanBodyBones.Neck);
                var leg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                if (animator.applyRootMotion || animator.cullingMode != AnimatorCullingMode.AlwaysAnimate ||
                    skins.Any(s => !s.updateWhenOffscreen)) failures.Add("骨架更新设置异常");

                void CheckPose()
                {
                    var offset = head.bounds.center - body.bounds.center;
                    offset.y = 0;
                    float gap = head.bounds.min.y - body.bounds.max.y;
                    float distance = Vector3.Distance(skull.position, neck.position);
                    if (distance >= .25f || gap > 0 || offset.magnitude >= .15f)
                        failures.Add($"{driver.CurrentAction} 头颈={distance} 间隙={gap} 横向={offset.magnitude}");
                }

                yield return null;
                var start = actor.transform.position;
                var view = camera.transform.rotation;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(160, 0));
                yield return null;
                var mouseDelta = mouse.delta.ReadValue();
                if (!keyboard.wKey.isPressed || mouseDelta.x < 100)
                    failures.Add($"输入未到达 W={keyboard.wKey.isPressed} delta={mouseDelta}");
                yield return null; // Allow LateUpdate to apply the sampled input.
                float initialTurn = Vector3.Angle(view * Vector3.forward, camera.transform.forward);
                if (initialTurn < 10f)
                    failures.Add($"鼠标输入后镜头响应不足 delta={mouseDelta} 转角={initialTurn} 帧间隔={Time.deltaTime}");
                yield return new WaitForSeconds(catalog.walkClip.length + .25f);
                var angle = Quaternion.Angle(view, camera.transform.rotation);
                if (driver.CurrentAction != "Walk" || Vector3.Distance(start, actor.transform.position) < .1f || angle < 5)
                    failures.Add($"移动={start}->{actor.transform.position} 观察={angle} 动作={driver.CurrentAction}");
                CheckPose();
                var before = leg.localRotation;
                float change = 0;
                for (int i = 0; i < 8; i++)
                {
                    yield return null;
                    change = Mathf.Max(change, Quaternion.Angle(before, leg.localRotation));
                }
                if (change < .1f || driver.CurrentTime >= catalog.walkClip.length)
                    failures.Add($"步行循环角度={change} 时间={driver.CurrentTime}/{catalog.walkClip.length}");

                // The driving pose can take ownership before the mount disables the foot rig.
                var parked = actor.transform.position;
                var parkedView = camera.transform.rotation;
                if (!rig.SetDriving(true)) failures.Add(driver.LastFailureReason);
                if (rig.Controller.enabled || rig.CurrentSpeed != 0f) failures.Add("进入驾驶未立即释放步行控制");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                InputSystem.QueueDeltaStateEvent(mouse.delta, new Vector2(120, 0));
                yield return null;
                if (!keyboard.wKey.isPressed || !keyboard.leftShiftKey.isPressed || mouse.delta.ReadValue().x < 100)
                    failures.Add("驾驶切换时 W+Shift 或鼠标事件未到达");
                yield return new WaitForFixedUpdate();
                yield return null;
                if (Vector3.Distance(parked, actor.transform.position) > .001f ||
                    Quaternion.Angle(parkedView, camera.transform.rotation) > .1f ||
                    rig.IsSprinting || rig.CurrentSpeed != 0f || !driver.IsDriving)
                    failures.Add($"驾驶期间步行控制未释放 位置={parked}->{actor.transform.position} " +
                        $"转角={Quaternion.Angle(parkedView, camera.transform.rotation)} 速度={rig.CurrentSpeed}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                rig.enabled = false;
                rig.SetDriving(false);
                if (!rig.Controller.enabled) failures.Add("退出驾驶未恢复步行碰撞体");
                foreach (string pose in new[] { "Idle", "Run", "CrouchIdle", "CrouchWalk", "RifleAimIdle", "PistolIdle" })
                {
                    if (!driver.TrySetLoop(pose)) failures.Add(driver.LastFailureReason);
                    yield return new WaitForSeconds(.3f);
                    CheckPose();
                }
                foreach (string shot in new[] { "RifleFire", "PistolShoot", "PistolReload" })
                {
                    if (!driver.TryPlayOneShot(shot) || driver.CurrentAction != shot) failures.Add(shot);
                    float deadline = Time.time + 10f;
                    while (driver.CurrentAction == shot && Time.time < deadline) yield return null;
                    if (driver.CurrentAction != "PistolIdle") failures.Add($"{shot} 未恢复手枪姿态");
                }
                driver.SetDriving(true);
                yield return new WaitForSeconds(.3f);
                CheckPose();
                double time = driver.CurrentTime;
                driver.SetDriving(true);
                if (driver.CurrentTime != time) failures.Add("重复驾驶重置时间");
                yield return null;
                if (!animator.isActiveAndEnabled || driver.CurrentAction != "DrivingLoop" || driver.CurrentTime == time)
                    failures.Add($"驾驶未推进 {time}->{driver.CurrentTime}");
                driver.SetDriving(false);
                if (driver.CurrentAction != "PistolIdle") failures.Add("下车未恢复姿态");

                // Freeze automatic updates only after the live input, wrap and driving checks.
                driver.enabled = false;
                string Components(Vector3 delta)
                {
                    var local = rig.CharacterVisualRoot.InverseTransformDirection(delta);
                    return $"左右={local.x:F4} 前后={local.z:F4}";
                }
                foreach (var pose in new[] {
                    ("Idle", catalog.idleClip), ("Run", catalog.runClip),
                    ("CrouchWalk", catalog.crouchWalkClip), ("DrivingLoop", catalog.drivingLoopClip) })
                {
                    if (!driver.TrySetLoop(pose.Item1) || !pose.Item2)
                    {
                        failures.Add($"无法对照 {pose.Item1}");
                        continue;
                    }
                    driver.EvaluatePose(pose.Item2.length * 1.5f);
                    double sampledTime = driver.CurrentTime;
                    var boneDelta = skull.position - neck.position;
                    var headRange = SkinBounds(head, sample);
                    var bodyRange = SkinBounds(body, sample);
                    var immediate = head.bounds.center - body.bounds.center;
                    yield return null;
                    var rendered = head.bounds.center - body.bounds.center;
                    var nextHead = SkinBounds(head, sample);
                    var nextBody = SkinBounds(body, sample);
                    var nextDelta = nextHead.center - nextBody.center;
                    var skinDelta = headRange.center - bodyRange.center;
                    string detail = $"{pose.Item1} 相位={driver.CurrentTime / pose.Item2.length:F3} " +
                        $"即时头颈={boneDelta.magnitude:F4} {Components(boneDelta)} " +
                        $"头颈={Vector3.Distance(skull.position, neck.position):F4} {Components(skull.position - neck.position)} " +
                        $"蒙皮={Components(skinDelta)} 头={headRange} 身={bodyRange} " +
                        $"下一帧蒙皮={Components(nextDelta)} 间隙={nextHead.min.y - nextBody.max.y:F4} " +
                        $"即时={Components(immediate)} 下一帧={Components(rendered)}";
                    Debug.Log(detail);
                    CheckPose();
                    nextDelta.y = 0;
                    if (driver.CurrentTime != sampledTime || boneDelta.magnitude >= .25f ||
                        nextDelta.magnitude >= .15f || nextHead.min.y > nextBody.max.y)
                        failures.Add($"跨帧姿态异常 t={sampledTime}->{driver.CurrentTime} {detail}");
                    skinDelta.y = 0;
                    if (skinDelta.magnitude >= .15f || headRange.min.y > bodyRange.max.y)
                        failures.Add(detail);
                }
                Assert.IsEmpty(failures, string.Join("\n", failures));
            }
            finally
            {
                Time.timeScale = scale;
                Object.Destroy(sample);
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keyboard);
                Object.Destroy(actor);
                Object.Destroy(camera.gameObject);
                Object.Destroy(floor);
            }
        }
    }
}
