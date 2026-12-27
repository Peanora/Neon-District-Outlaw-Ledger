using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.Gameplay.AI;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.Gameplay.World;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace NeonDistrict.Tests.PlayMode
{
    public class V22VehicleTakeoverTests
    {
        [UnityTest]
        public IEnumerator StarterAndTrafficUseTheSameInteractionAndRestoreWalking()
        {
            var failures = new List<string>();
            var root = new GameObject("VehicleTakeover");
            var keyboard = InputSystem.AddDevice<Keyboard>();
            float scale = Time.timeScale;
            try
            {
                Time.timeScale = 1f;
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.transform.SetParent(root.transform);
                floor.transform.position = Vector3.down * .5f;
                floor.transform.localScale = new Vector3(200, 1, 200);
                Physics.SyncTransforms();
                var config = ExternalConfigCatalog.LoadFromFile(
                    Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json"));
                var registry = new VehicleRegistry(config, new AccountLedger(config.Data.InitialEconomy, config));
                var catalog = RealisticAssetCatalog.LoadOrCreateRuntime();
                var actor = new GameObject("Driver");
                actor.transform.SetParent(root.transform);
                actor.transform.position = new Vector3(0, .05f, -14);
                var rig = actor.AddComponent<ThirdPersonPlayerRig>();
                var camera = new GameObject("Chase").AddComponent<Camera>();
                camera.transform.SetParent(root.transform);
                rig.Initialize(catalog, camera, null, null);
                var terminal = new GameObject("Terminal").AddComponent<InteractableTerminalTrigger>();
                terminal.transform.SetParent(root.transform);
                terminal.transform.position = actor.transform.position;
                terminal.Initialize(TerminalKind.GarageTerminal, "garage", "车库", "GarageAndLoadout", actor.transform);
                var spawner = root.AddComponent<VehicleWorldSpawner>();
                spawner.Initialize(registry, config, catalog, hideStaticShowroomPlaceholders: false);
                var mount = root.AddComponent<PlayerVehicleMountController>();
                mount.Initialize(rig, registry, spawner);
                var traffic = root.AddComponent<CityTrafficManager>();
                traffic.Initialize(catalog, actor.transform, 1);
                var driver = rig.AnimationDriver;
                int enters = 0, exits = 0;
                mount.OnMountStateChanged += (mounted, car) => { if (mounted) enters++; else exits++; };
                yield return null;

                IEnumerator Press(Key key)
                {
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    yield return null;
                    if (!keyboard[key].isPressed) failures.Add($"输入未到达 {key}");
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return null;
                }

                if (!spawner.TryGetSpawnedVehicle("veh_sedan_01", out var sedan) ||
                    sedan.CurrentState != VehicleState.StreetInUse ||
                    !mount.TryGetMountCandidate(out var first) || first.Root != sedan.gameObject ||
                    first.IsTraffic || first.Distance < 5 || first.Distance > 5.5f)
                    failures.Add($"起始车不可用 player={actor.transform.position}, sedan={sedan}");
                if (traffic.Agents.Count > 0)
                {
                    var passing = traffic.Agents[0].Transform;
                    var lanePosition = passing.position;
                    passing.position = actor.transform.position + Vector3.right * 2f;
                    if (!mount.TryGetMountCandidate(out var preferred) || preferred.IsTraffic ||
                        !sedan || preferred.Root != sedan.gameObject)
                        failures.Add($"近处交通车抢占起始车目标 root={preferred.Root}");
                    passing.position = lanePosition;
                }
                var driverPart = new GameObject("DriverPart").AddComponent<SphereCollider>();
                driverPart.transform.SetParent(driver.Animator.transform, false);
                driverPart.isTrigger = true;
                BoxCollider hullPart = null;
                var parkedBody = sedan ? sedan.GetComponent<Rigidbody>() : null;
                float parkedSleep = parkedBody ? parkedBody.sleepThreshold : 0f;
                var detectionMode = parkedBody ? parkedBody.collisionDetectionMode : CollisionDetectionMode.Discrete;
                if (sedan)
                {
                    hullPart = new GameObject("HullPart").AddComponent<BoxCollider>();
                    hullPart.transform.SetParent(sedan.transform, false);
                    hullPart.isTrigger = true;
                    parkedBody.collisionDetectionMode = CollisionDetectionMode.Discrete;
                    parkedBody.isKinematic = true;
                }
                yield return Press(Key.E);
                if (parkedBody && parkedBody.isKinematic)
                    failures.Add("接管后起始车仍为运动学刚体");
                else if (parkedBody) parkedBody.collisionDetectionMode = detectionMode;
                if (hullPart && !Physics.GetIgnoreCollision(hullPart, driverPart))
                    failures.Add("驾驶员骨骼与车身子碰撞体未隔离");
                var lateGear = actor.AddComponent<SphereCollider>();
                lateGear.isTrigger = true;
                var lateDoor = sedan ? sedan.gameObject.AddComponent<BoxCollider>() : null;
                if (lateDoor) lateDoor.isTrigger = true;
                if (!mount.IsMounted || mount.CurrentVehicle != sedan || terminal.OpenTriggerCount != 0 ||
                    enters != 1 || mount.TryGetMountCandidate(out _))
                    failures.Add($"起始车交互异常 car={mount.CurrentVehicle}, terminal={terminal.OpenTriggerCount}, enters={enters}");
                double time = driver.CurrentTime;
                var start = actor.transform.position;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                yield return null;
                if (!keyboard.wKey.isPressed) failures.Add("油门输入未到达");
                yield return new WaitForSeconds(.45f);
                if (lateDoor && (!Physics.GetIgnoreCollision(lateDoor, lateGear) ||
                    !Physics.GetIgnoreCollision(lateDoor, driverPart) ||
                    !Physics.GetIgnoreCollision(hullPart, lateGear)))
                    failures.Add("驾驶中新增的车门和装备未与已有及新增碰撞体隔离");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                if (!driver.IsDriving || !driver.Animator.isActiveAndEnabled || driver.CurrentTime == time ||
                    rig.Controller.enabled || rig.enabled || actor.transform.position.z <= start.z + .1f)
                    failures.Add($"驾驶状态异常 action={driver.CurrentAction}, time={time}->{driver.CurrentTime}, pos={start}->{actor.transform.position}");

                if (sedan && traffic.Agents.Count > 0)
                {
                    // Queue a stopped car on its actual lane just ahead of the launch point.
                    var queued = traffic.Agents[0].Transform;
                    var original = queued.position;
                    traffic.IsPaused = true;
                    var launch = new Vector3(4f, .06f, -34f);
                    sedan.TeleportAndReset(launch, 0f);
                    queued.position = new Vector3(original.x, original.y, launch.z + 5f);
                    Physics.SyncTransforms();
                    var body = sedan.GetComponent<Rigidbody>();
                    yield return new WaitForSeconds(.75f);
                    var restingPosition = body.position;
                    var restingSpeed = sedan.CurrentSpeedMps;
                    if (restingSpeed > .1f || Mathf.Abs(restingPosition.z - launch.z) > .1f)
                        failures.Add($"松开油门后未停稳 pos={restingPosition}, speed={restingSpeed}");
                    var nitro = sedan.NitroCurrent;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                    yield return null;
                    if (Keyboard.current != keyboard || !keyboard.wKey.isPressed || !keyboard.leftShiftKey.isPressed)
                        failures.Add("W + Shift 输入未到达");
                    yield return new WaitForFixedUpdate();
                    if (!sedan.IsNitroActive || sedan.NitroCurrent >= nitro || body.IsSleeping())
                        failures.Add($"起步首个物理帧异常 mode={InputSystem.settings.updateMode}, " +
                            $"nitro={nitro}->{sedan.NitroCurrent}, sleeping={body.IsSleeping()}, speed={sedan.CurrentSpeedMps}");
                    int boostedTicks = sedan.IsNitroActive ? 1 : 0;
                    for (int i = 1; i < 30; i++)
                    {
                        yield return new WaitForFixedUpdate();
                        if (sedan.IsNitroActive) boostedTicks++;
                        if (i == 4 && (body.position.z <= restingPosition.z || body.linearVelocity.z <= 0f))
                            failures.Add($"起步五帧后刚体未向前行驶 W={keyboard.wKey.isPressed}, Shift={keyboard.leftShiftKey.isPressed}, " +
                                $"boost={boostedTicks}/5, pos={restingPosition:F4}->{body.position:F4}, velocity={body.linearVelocity:F4}, " +
                                $"constraints={body.constraints}, mode={body.collisionDetectionMode}");
                    }
                    if (boostedTicks != 30)
                        failures.Add($"持续油门中断 mode={InputSystem.settings.updateMode}, ticks={boostedTicks}/30, " +
                            $"W={keyboard.wKey.isPressed}, Shift={keyboard.leftShiftKey.isPressed}, nitro={sedan.NitroCurrent}");
                    float advance = sedan.transform.position.z - launch.z;
                    if (mount.CurrentVehicle != sedan || !sedan.IsPlayerControlled || !sedan.IsNitroActive ||
                        sedan.NitroCurrent >= nitro || advance < 1.8f || body.position.z - launch.z < 1.8f ||
                        body.position.z - restingPosition.z < 1.8f)
                        failures.Add($"并行起步异常 car={mount.CurrentVehicle}, controlled={sedan.IsPlayerControlled}, " +
                            $"nitro={nitro}->{sedan.NitroCurrent}, advance={advance}, body={body.position}, " +
                            $"speed={sedan.CurrentSpeedMps}, sleeping={body.IsSleeping()}, traffic={queued.position}");
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    queued.position = original;
                    traffic.IsPaused = false;
                    yield return null;
                    yield return new WaitForFixedUpdate();
                    float released = sedan.transform.position.z - restingPosition.z;
                    if (keyboard.wKey.isPressed || keyboard.leftShiftKey.isPressed || sedan.IsNitroActive || released < 1.8f)
                        failures.Add($"松键后驾驶异常 W={keyboard.wKey.isPressed}, Shift={keyboard.leftShiftKey.isPressed}, " +
                            $"boost={sedan.IsNitroActive}, advance={released}, body={body.position}");
                }
                yield return Press(Key.E);
                if (mount.IsMounted || driver.IsDriving || !rig.Controller.enabled || !rig.enabled || exits != 1)
                    failures.Add($"下车恢复异常 exits={exits}, driving={driver.IsDriving}");
                if (hullPart && Physics.GetIgnoreCollision(hullPart, driverPart))
                    failures.Add("下车后未恢复驾驶员与车身碰撞");
                if (lateDoor && (Physics.GetIgnoreCollision(lateDoor, lateGear) ||
                    Physics.GetIgnoreCollision(lateDoor, driverPart) ||
                    Physics.GetIgnoreCollision(hullPart, lateGear)))
                    failures.Add("下车后未恢复新增车门和装备碰撞");
                if (parkedBody && !Mathf.Approximately(parkedSleep, parkedBody.sleepThreshold))
                    failures.Add($"下车后休眠阈值未恢复 {parkedSleep}->{parkedBody.sleepThreshold}");
                yield return new WaitForSeconds(.3f);

                if (traffic.Agents.Count == 0) failures.Add("未生成交通车");
                else
                {
                    var agent = traffic.Agents[0];
                    rig.Controller.enabled = false;
                    actor.transform.position = agent.Transform.position - Vector3.right * 2.5f;
                    rig.Controller.enabled = true;
                    if (!mount.TryGetMountCandidate(out var street) || !street.IsTraffic ||
                        street.Root != agent.Root || agent.Root.GetComponent<RealisticVehicleController>())
                        failures.Add($"交通车查询异常 root={street.Root}, distance={street.Distance}");
                    yield return Press(Key.E);
                    float distance = agent.DistanceTraveled;
                    yield return new WaitForSeconds(.3f);
                    if (!mount.CurrentVehicle || mount.CurrentVehicle.gameObject != agent.Root ||
                        !agent.IsPlayerControlled || distance != agent.DistanceTraveled ||
                        registry.OwnedCount != 1 || enters != 2)
                        failures.Add($"交通接管异常 car={mount.CurrentVehicle}, lane={distance}->{agent.DistanceTraveled}, owned={registry.OwnedCount}");
                    var origin = agent.Transform.position;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                    yield return null;
                    if (!keyboard.wKey.isPressed || !keyboard.leftShiftKey.isPressed)
                        failures.Add("交通车 W + Shift 输入未到达");
                    for (int i = 0; i < 30; i++) yield return new WaitForFixedUpdate();
                    float travel = Vector3.Dot(agent.Transform.position - origin, agent.Direction);
                    if (!mount.CurrentVehicle || !mount.CurrentVehicle.IsNitroActive ||
                        agent.DistanceTraveled != distance || travel < 1.8f)
                        failures.Add($"交通车驾驶异常 car={mount.CurrentVehicle}, travel={travel}, lane={distance}->{agent.DistanceTraveled}");
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    var streetCar = mount.CurrentVehicle;
                    agent.Root.SetActive(false);
                    yield return null;
                    if (mount.IsMounted || agent.IsPlayerControlled || !rig.enabled || !rig.Controller.enabled ||
                        driver.IsDriving || !driver.Animator.isActiveAndEnabled || exits != 2)
                        failures.Add($"失效恢复异常 owner={mount.ActiveInputOwner}, exits={exits}, action={driver.CurrentAction}");

                    yield return new WaitForSeconds(.3f);
                    agent.Root.SetActive(true);
                    if (!mount.TryGetMountCandidate(out var parked) || !parked.IsTraffic || parked.Root != agent.Root)
                        failures.Add($"停放交通车未恢复交互 root={parked.Root}, distance={parked.Distance}");
                    yield return Press(Key.E);
                    double resumed = driver.CurrentTime;
                    yield return new WaitForSeconds(.3f);
                    if (!streetCar || mount.CurrentVehicle != streetCar || !agent.IsPlayerControlled ||
                        !driver.IsDriving || driver.CurrentTime == resumed || enters != 3 || registry.OwnedCount != 1)
                        failures.Add($"再次接管异常 car={mount.CurrentVehicle}, enters={enters}, time={resumed}->{driver.CurrentTime}");
                    yield return Press(Key.E);
                    if (mount.IsMounted || agent.IsPlayerControlled || agent.DistanceTraveled != distance ||
                        driver.IsDriving || !driver.Animator.isActiveAndEnabled || !rig.enabled || !rig.Controller.enabled || exits != 3)
                        failures.Add($"主动离车恢复异常 exits={exits}, lane={distance}->{agent.DistanceTraveled}, action={driver.CurrentAction}");
                }
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                Object.Destroy(root);
                Time.timeScale = scale;
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }
    }
}
