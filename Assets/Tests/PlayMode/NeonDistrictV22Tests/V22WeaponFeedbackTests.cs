using System.Collections;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Gameplay.Combat;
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
    public class V22WeaponFeedbackTests
    {
        [UnityTest]
        public IEnumerator MouseAndKeyboardDriveGripDamageAndReload()
        {
            var config = ExternalConfigCatalog.LoadFromFile(Path.Combine(Application.streamingAssetsPath,
                "Config", "game_catalog.json"));
            var ledger = new AccountLedger(config.Data.InitialEconomy, config);
            var model = new PlayerCombatModel(config, ledger, ledger.EventLog, equipDefaultWeapons: true);
            var catalog = RealisticAssetCatalog.LoadOrCreateRuntime();
            var actor = new GameObject("WeaponTest");
            var camera = new GameObject("WeaponCamera").AddComponent<Camera>();
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var enemy = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var sedanRoot = new GameObject("ArmedDriverSedan");
            var mouse = InputSystem.AddDevice<Mouse>();
            var keyboard = InputSystem.AddDevice<Keyboard>();
            float scale = Time.timeScale;
            var failures = new List<string>();
            try
            {
                Time.timeScale = 1;
                actor.transform.position = Vector3.up * 500;
                floor.transform.position = actor.transform.position - Vector3.up * .5f;
                floor.transform.localScale = new Vector3(40, 1, 40);
                enemy.transform.position = actor.transform.position + new Vector3(0, 1.5f, 6);
                enemy.transform.localScale = new Vector3(3, 3, 1);
                var target = enemy.AddComponent<CombatTargetActor>();
                target.Initialize("guard", "SyndicateGuard", 7);
                Physics.SyncTransforms();
                var rig = actor.AddComponent<ThirdPersonPlayerRig>();
                rig.Initialize(catalog, camera, null, null);
                rig.SetCameraAngles(0, 0);
                var controller = actor.AddComponent<WeaponCombatController>();
                controller.Initialize(model, rig, catalog, aimCamera: camera);
                // Rebinding while hidden must still calibrate every slot and restore one presenter.
                controller.enabled = false;
                controller.Initialize(model, rig, catalog, aimCamera: camera);
                controller.enabled = true;
                if (actor.GetComponents<WeaponFeedbackPresenter>().Length != 1)
                    failures.Add("重新绑定后武器反馈组件数量异常");
                var events = new List<CombatFeedback>();
                controller.FeedbackPublished += events.Add;
                int settledHits = 0;
                controller.OnTargetHit += _ => settledHits++;
                var driver = rig.AnimationDriver;
                yield return null;

                void CheckGrip(int slot)
                {
                    var visual = controller.ActiveWeaponVisual;
                    var hand = driver.RightHand;
                    if (controller.ActiveWeaponSlot != slot || !visual || !hand || !visual.transform.IsChildOf(hand) ||
                        Vector3.Distance(visual.transform.position, hand.position) >= .35f ||
                        !controller.Muzzle || (slot != 2 && Vector3.Dot(controller.Muzzle.forward, camera.transform.forward) <= .65f))
                        failures.Add($"持握异常 slot={slot} actual={controller.ActiveWeaponSlot} hand={hand} visual={visual}");
                }

                var aim = new MouseState().WithButton(MouseButton.Right);
                InputSystem.QueueStateEvent(mouse, aim);
                yield return null;
                yield return null;
                CheckGrip(0);
                if (!mouse.rightButton.isPressed || !controller.IsAiming || driver.CurrentAction != "RifleAimIdle")
                    failures.Add($"瞄准输入={mouse.rightButton.isPressed} 状态={controller.IsAiming} 动作={driver.CurrentAction}");
                InputSystem.QueueStateEvent(mouse, aim.WithButton(MouseButton.Left));
                yield return null;
                if (!mouse.leftButton.isPressed || events.Count != 1 || events[0].ActualDamage != 7 ||
                    !events[0].KnockedDown || target.HitCount != 1 || target.Health != 0 ||
                    driver.CurrentAction != "RifleFire" || controller.CurrentRecoil <= 0)
                    failures.Add($"开火输入={mouse.leftButton.isPressed} 事件={events.Count} HP={target.Health} 命中={target.HitCount} 动作={driver.CurrentAction}");
                var tracer = actor.transform.Find("BulletTracer");
                var flash = actor.transform.Find("MuzzleFlash");
                var spark = actor.transform.Find("ImpactSpark");
                if (!tracer || !tracer.GetComponent<LineRenderer>().enabled ||
                    !flash || !flash.GetComponent<Light>().enabled ||
                    !spark || !spark.GetComponent<LineRenderer>().enabled)
                    failures.Add("命中特效未启动");
                else if (events.Count > 0)
                {
                    var line = tracer.GetComponent<LineRenderer>();
                    var impact = spark.GetComponent<LineRenderer>();
                    if (events[0].HitNormal != controller.LastHitInfo.HitNormal ||
                        Vector3.Dot(impact.GetPosition(1) - impact.GetPosition(0), events[0].HitNormal) <= 0)
                        failures.Add($"火花未沿命中面向外飞出 法线={events[0].HitNormal}");
                    if (!line.useWorldSpace || line.GetPosition(0) != events[0].MuzzlePosition ||
                        line.GetPosition(1) != events[0].HitPoint || flash.position != events[0].MuzzlePosition)
                        failures.Add($"弹道起点={line.GetPosition(0)} 枪口={events[0].MuzzlePosition} 终点={line.GetPosition(1)} 命中点={events[0].HitPoint}");
                }
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R));
                yield return null;
                if (!keyboard.rKey.isPressed || events.Count != 2 || !events[1].IsReload ||
                    events[1].ActualDamage != 0 || driver.CurrentAction != "PistolReload" || controller.ReloadCount != 1)
                    failures.Add($"换弹输入={keyboard.rKey.isPressed} 事件={events.Count} 换弹={controller.ReloadCount} 动作={driver.CurrentAction}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                Time.timeScale = 0;
                yield return new WaitForSecondsRealtime(.2f);
                if ((flash && flash.GetComponent<Light>().enabled) ||
                    (tracer && tracer.GetComponent<LineRenderer>().enabled) ||
                    (spark && spark.GetComponent<LineRenderer>().enabled))
                    failures.Add("暂停后射击特效未按实时时间回收");
                Time.timeScale = 1;
                yield return new WaitForSeconds(.45f);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R));
                yield return null;
                if (!keyboard.rKey.isPressed || events.Count != 2 || controller.LastReloadResult?.Reloaded != false ||
                    (tracer && tracer.GetComponent<LineRenderer>().enabled))
                    failures.Add($"满弹匣拒绝或特效回收异常 事件={events.Count}");
                enemy.SetActive(false);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit2));
                yield return null;
                yield return new WaitForSeconds(.15f);
                CheckGrip(1);
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left).WithButton(MouseButton.Right));
                yield return null;
                if (!mouse.leftButton.isPressed || events.Count != 3 || events[2].DidHit || events[2].ActualDamage != 0 ||
                    events[2].KnockedDown || driver.CurrentAction != "PistolShoot")
                    failures.Add($"手枪射击输入={mouse.leftButton.isPressed} 事件={events.Count} 动作={driver.CurrentAction}");
                InputSystem.QueueStateEvent(mouse, new MouseState());
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return new WaitForSeconds(.5f);

                int beforeDriving = events.Count;
                int shotsBeforeDriving = controller.ShotsFiredCount;
                int reloadsBeforeDriving = controller.ReloadCount;
                var pistol = controller.ActiveWeaponVisual;
                if (!rig.SetDriving(true)) failures.Add(driver.LastFailureReason);
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left).WithButton(MouseButton.Right));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.R));
                yield return null;
                yield return null;
                if (!mouse.leftButton.isPressed || !mouse.rightButton.isPressed || !keyboard.rKey.isPressed ||
                    driver.CurrentAction != "DrivingLoop" || controller.IsAiming || events.Count != beforeDriving ||
                    controller.ShotsFiredCount != shotsBeforeDriving || controller.ReloadCount != reloadsBeforeDriving ||
                    !pistol || pistol.activeInHierarchy)
                    failures.Add($"驾驶时战斗输入隔离异常 动作={driver.CurrentAction} 事件={beforeDriving}->{events.Count} 武器可见={pistol && pistol.activeInHierarchy}");

                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                rig.SetDriving(false);
                yield return null;
                yield return null;
                if (!pistol || !pistol.activeInHierarchy || !controller.IsAiming || driver.CurrentAction != "PistolIdle")
                    failures.Add($"恢复步行后手枪或瞄准异常 动作={driver.CurrentAction} 瞄准={controller.IsAiming}");
                CheckGrip(1);
                // Keep the defeated collider in the ray to distinguish impact from damage.
                enemy.SetActive(true);
                Physics.SyncTransforms();
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left).WithButton(MouseButton.Right));
                yield return null;
                if (!mouse.leftButton.isPressed || events.Count != beforeDriving + 1 ||
                    controller.LastHitInfo.Target != target || !events[beforeDriving].DidHit ||
                    events[beforeDriving].HitEnemy || events[beforeDriving].ActualDamage != 0 ||
                    events[beforeDriving].KnockedDown || target.HitCount != 1 ||
                    settledHits != 1 || controller.HitsLandedCount != 1)
                    failures.Add($"重复命中输入={mouse.leftButton.isPressed} 事件={events.Count} 结算={settledHits} 命中={controller.HitsLandedCount} HP={target.Health}");
                InputSystem.QueueStateEvent(mouse, new MouseState());
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit3));
                yield return null;
                CheckGrip(2);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit1));
                yield return new WaitForSeconds(.2f);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
                if (!mouse.leftButton.isPressed || controller.ActiveWeaponSlot != 0 ||
                    !flash || !flash.GetComponent<Light>().enabled)
                    failures.Add($"切回步枪开火异常 输入={mouse.leftButton.isPressed} 武器={controller.ActiveWeaponSlot}");
                InputSystem.QueueStateEvent(mouse, new MouseState());
                if (!rig.SetDriving(true)) failures.Add(driver.LastFailureReason);
                yield return null;
                if ((flash && flash.GetComponent<Light>().enabled) ||
                    (tracer && tracer.GetComponent<LineRenderer>().enabled) ||
                    (spark && spark.GetComponent<LineRenderer>().enabled))
                    failures.Add("切入驾驶后仍残留步行射击特效");
                rig.SetDriving(false);
                enemy.SetActive(false);
                yield return null;
                if (!controller.ActiveWeaponVisual || !controller.ActiveWeaponVisual.activeInHierarchy)
                    failures.Add("恢复步行后步枪未显示");
                controller.enabled = false;
                if (controller.ActiveWeaponVisual && controller.ActiveWeaponVisual.activeInHierarchy)
                    failures.Add("禁用战斗组件后右手仍显示武器");
                controller.enabled = true;
                yield return null;

                // Exercise the actual mount, including reparenting the armed skeleton.
                sedanRoot.transform.position = actor.transform.position + Vector3.right * 2.3f;
                var sedan = sedanRoot.AddComponent<RealisticVehicleController>();
                if (!config.TryGetVehicle("veh_sedan_01", out var sedanConfig))
                    failures.Add("缺少 veh_sedan_01 配置");
                sedan.Initialize(sedanConfig, null);
                var mount = actor.AddComponent<PlayerVehicleMountController>();
                mount.Initialize(rig, null, null);
                Physics.SyncTransforms();
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
                yield return null;
                if (!mouse.rightButton.isPressed || !controller.IsAiming)
                    failures.Add($"上车前瞄准输入={mouse.rightButton.isPressed} 瞄准={controller.IsAiming}");
                int shots = controller.ShotsFiredCount;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right).WithButton(MouseButton.Left));
                yield return null;
                if (!keyboard.eKey.isPressed || mount.CurrentVehicle != sedan || !sedan.IsPlayerControlled)
                    failures.Add($"上车输入={keyboard.eKey.isPressed} 接管车辆={mount.CurrentVehicle} 驾驶权={sedan.IsPlayerControlled}");
                if (!mouse.leftButton.isPressed || controller.IsAiming || controller.ShotsFiredCount != shots ||
                    (controller.ActiveWeaponVisual && controller.ActiveWeaponVisual.activeInHierarchy))
                    failures.Add($"上车同帧开火输入={mouse.leftButton.isPressed} 瞄准={controller.IsAiming} 开火={controller.ShotsFiredCount - shots}");
                var start = sedanRoot.transform.position;
                float nitro = sedan.NitroCurrent;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
                yield return null;
                if (!keyboard.wKey.isPressed || !keyboard.leftShiftKey.isPressed || !mouse.leftButton.isPressed)
                    failures.Add($"驾驶输入 W={keyboard.wKey.isPressed} Shift={keyboard.leftShiftKey.isPressed} 开火={mouse.leftButton.isPressed}");
                for (int i = 0; i < 30; i++) yield return new WaitForFixedUpdate();
                float travel = sedanRoot.transform.position.z - start.z;
                if (mount.CurrentVehicle != sedan || !sedan.IsPlayerControlled || sedan.NitroCurrent >= nitro)
                    failures.Add($"驾驶车辆={mount.CurrentVehicle} 驾驶权={sedan.IsPlayerControlled} 氮气={nitro}->{sedan.NitroCurrent} 速度={sedan.CurrentSpeedMps}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(mouse, new MouseState());
                if (!sedan.IsNitroActive || travel < 1.8f || controller.ShotsFiredCount != shots ||
                    driver.CurrentAction != "DrivingLoop" || (controller.ActiveWeaponVisual && controller.ActiveWeaponVisual.activeInHierarchy))
                    failures.Add($"持枪上车后位移={travel:F2}m 速度={sedan.CurrentSpeedMps} 氮气={sedan.IsNitroActive} 动作={driver.CurrentAction} 开火={controller.ShotsFiredCount - shots}");
                yield return null;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
                yield return null;
                if (!keyboard.eKey.isPressed || mount.IsMounted || sedan.IsPlayerControlled || driver.IsDriving ||
                    controller.IsAiming || driver.CurrentAction == "RifleAimIdle" ||
                    !controller.ActiveWeaponVisual || !controller.ActiveWeaponVisual.activeInHierarchy)
                    failures.Add($"下车输入={keyboard.eKey.isPressed} 驾驶权={sedan.IsPlayerControlled} 动作={driver.CurrentAction} 瞄准={controller.IsAiming}");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return null;
                CheckGrip(0);
                Assert.IsEmpty(failures, string.Join("\n", failures));
            }
            finally
            {
                Time.timeScale = scale;
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keyboard);
                Object.Destroy(actor);
                Object.Destroy(sedanRoot);
                Object.Destroy(camera.gameObject);
                Object.Destroy(enemy);
                Object.Destroy(floor);
            }
        }
    }
}
