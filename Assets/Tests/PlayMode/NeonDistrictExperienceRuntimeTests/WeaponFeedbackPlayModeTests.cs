using System.Collections;
using System.Collections.Generic;
using NeonDistrict.Core.Combat;
using NeonDistrict.Gameplay.Combat;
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

namespace NeonDistrict.Tests.Experience
{
    public class WeaponFeedbackPlayModeTests
    {
        private static IEnumerator LoadCombatScene()
        {
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 120 && !scene.isLoaded; i++) yield return null;
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            // The coordinator deliberately skips sceneLoaded under -runTests.
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            GameRuntimeCoordinator.EnsureCoordinatedOnAfterSceneLoad();
            yield return null;
        }

        [UnityTest]
        public IEnumerator AimFireAndSwitchReflectOnlyAcceptedShotsAndTargetHits()
        {
            var failures = new List<string>();
            void Check(bool ok, string detail)
            {
                if (!ok) failures.Add($"帧 {Time.frameCount} {detail}");
            }

            using var input = new ExperienceInputProbe(failures);
            float previous = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            GameObject target = null;
            try
            {
                yield return LoadCombatScene();
                var game = GameRuntimeCoordinator.Instance;
                if (!game || !game.IsInitialized || !game.UiController)
                    failures.Add($"战斗入口未就绪 {SceneManager.GetActiveScene().path}");
                else
                {
                    yield return input.Click(game.UiController.MainMenu.NewGameButton, "新建游戏");
                    var combat = game.WeaponCombat;
                    var player = game.Bootstrap.PlayerRig;
                    var camera = player.FollowCamera.transform;
                    var mouse = Mouse.current;
                    var aim = new MouseState().WithButton(MouseButton.Right);
                    var fire = new MouseState().WithButton(MouseButton.Right).WithButton(MouseButton.Left);
                    int shots = 0, hits = 0, fired = 0, landed = 0;
                    void Shot() => shots++;
                    void Hit() => hits++;
                    void Fired(FireWeaponResult result, WeaponHitInfo info) => fired++;
                    void Landed(WeaponHitInfo info) => landed++;
                    combat.ShotAccepted += Shot;
                    combat.HitConfirmed += Hit;
                    combat.OnWeaponFired += Fired;
                    combat.OnTargetHit += Landed;
                    try
                    {
                        yield return input.Tap(Key.Digit1);
                        Check(combat.ActiveWeaponSlot == 0 && !combat.IsAiming, $"步枪槽 {combat.ActiveWeaponSlot}");
                        InputSystem.QueueStateEvent(mouse, aim);
                        yield return null;
                        Check(Mouse.current == mouse && mouse.rightButton.wasPressedThisFrame, "右键瞄准事件未到达");
                        // Update reads input. Allow LateUpdate to settle the hand and camera before sampling.
                        for (int i = 0; i < 15; i++) yield return null;
                        bool pose = combat.TryGetWeaponPose(out var grip, out var support, out var aiming);
                        Check(pose && grip && support && aiming && combat.IsAiming,
                            $"步枪握点 {grip}/{support} 瞄准 {aiming}/{combat.IsAiming}");
                        var muzzle = grip ? grip.Find("MuzzleTip") : null;
                        var stock = grip ? grip.Find("Buttstock") : null;
                        Check(grip && player.TryGetWeaponMount(out var hand) &&
                            Vector3.Distance(hand.position, grip.position) < 0.07f &&
                            Vector3.Dot(grip.forward, camera.forward) > 0.99f, "瞄准偏离右手或镜头");
                        Check(muzzle && stock && support && stock.localPosition.z < 0 &&
                            support.localPosition.z > 0.2f && muzzle.localPosition.z > support.localPosition.z,
                            $"装配 枪托={stock?.localPosition} 前握={support?.localPosition} 枪口={muzzle?.localPosition}");

                        target = new GameObject("WeaponFeedbackTarget");
                        target.transform.position = camera.position + camera.forward * 4.5f;
                        var body = new GameObject("Body").AddComponent<BoxCollider>();
                        body.transform.SetParent(target.transform, false);
                        var actor = body.gameObject.AddComponent<CombatTargetActor>();
                        actor.Initialize("feedback", "Hostile", 100);
                        Physics.SyncTransforms();
                        var before = combat.ActiveWeapon;
                        InputSystem.QueueStateEvent(mouse, fire);
                        yield return null;
                        Check(Mouse.current == mouse && mouse.leftButton.wasPressedThisFrame, "左键开火事件未到达");
                        yield return null; // Hold through cooldown and inspect the previous LateUpdate.
                        var flash = combat.transform.Find("MuzzleFlash")?.GetComponent<LineRenderer>();
                        var marker = combat.transform.Find("HitSlash")?.GetComponent<LineRenderer>();
                        Check(shots == 1 && hits == 1 && fired == shots && landed == hits &&
                            combat.ShotsFiredCount == shots && combat.HitsLandedCount == hits,
                            $"冷却期内 开火={shots}/{fired}/{combat.ShotsFiredCount} 命中={hits}/{landed}/{combat.HitsLandedCount}");
                        Check(actor.HitCount == 1 && actor.Health == 100 - before.Damage &&
                            combat.ActiveWeapon.MagazineAmmo == before.MagazineAmmo - 1 &&
                            combat.LastHitInfo.Target == actor, $"生命={actor.Health} 命中次数={actor.HitCount} 余弹={combat.ActiveWeapon.MagazineAmmo}");
                        Check(flash && flash.enabled && muzzle && Vector3.Distance(flash.GetPosition(0), muzzle.position) < 0.01f &&
                            marker && marker.enabled && grip && Vector3.Angle(grip.forward, camera.forward) > 1f,
                            $"枪口={flash?.enabled} 命中标记={marker?.enabled} 后坐={combat.CurrentRecoilPitch}");
                        InputSystem.QueueStateEvent(mouse, aim);
                        for (int i = 0; i < 14; i++) yield return null;
                        Check(flash && !flash.enabled && marker && !marker.enabled && grip &&
                            Vector3.Angle(grip.forward, camera.forward) < 1f, "枪口、命中标记或后坐未恢复");

                        // A non-target obstruction has DidHit=true, but must not confirm a combat hit.
                        body.enabled = false;
                        var obstacle = target.AddComponent<BoxCollider>();
                        Physics.SyncTransforms();
                        InputSystem.QueueStateEvent(mouse, fire);
                        yield return null;
                        Check(mouse.leftButton.wasPressedThisFrame, "第二次左键事件未到达");
                        InputSystem.QueueStateEvent(mouse, new MouseState());
                        yield return null;
                        Check(combat.LastHitInfo.HitCollider == obstacle && shots == 2 && hits == 1 &&
                            fired == shots && landed == hits && marker && !marker.enabled && flash && flash.enabled,
                            $"遮挡={combat.LastHitInfo.HitCollider} 开火={shots}/{fired} 命中={hits}/{landed}");
                        yield return input.Tap(Key.Digit2);
                        Check(combat.ActiveWeaponSlot == 1 && combat.TryGetWeaponPose(out var pistol, out var off, out var ads)
                            && pistol && !off && !ads && pistol != grip && grip && !grip.gameObject.activeSelf,
                            $"手枪切换 槽={combat.ActiveWeaponSlot} 瞄准={combat.IsAiming}");
                    }
                    finally
                    {
                        combat.ShotAccepted -= Shot;
                        combat.HitConfirmed -= Hit;
                        combat.OnWeaponFired -= Fired;
                        combat.OnTargetHit -= Landed;
                    }
                }
            }
            finally
            {
                if (target) Object.Destroy(target);
                Time.captureDeltaTime = previous;
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [UnityTest]
        public IEnumerator ManagedVehicleBlocksFireAndOnlyLethalShotConfirmsOnRetainedCollider()
        {
            var failures = new List<string>();
            using var input = new ExperienceInputProbe(failures);
            float previous = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            try
            {
                yield return LoadCombatScene();
                var game = GameRuntimeCoordinator.Instance;
                if (!game || !game.IsInitialized || !game.UiController)
                    failures.Add($"战斗入口未就绪 {SceneManager.GetActiveScene().path}");
                else
                {
                    const string id = "veh_sedan_01";
                    yield return input.Click(game.UiController.MainMenu.NewGameButton, "新建游戏");
                    yield return input.Tap(Key.G);
                    yield return input.Click(game.GaragePanel.GetPurchaseButton(id), "购车");
                    yield return input.Click(game.GaragePanel.GetDeployButton(id), "出库");
                    yield return input.Tap(Key.Escape);
                    yield return input.Tap(Key.Digit1);
                    if (!game.WeaponCombat.ActiveWeaponVisual)
                        failures.Add("步枪模型未就绪，无法验证武器自身过滤");
                    else if (!game.VehicleSpawner.TryGetSpawnedVehicle(id, out var car) ||
                        !car.TryGetComponent<BoxCollider>(out var box) || !car.CanBeDriven ||
                        !car.transform.IsChildOf(game.WeaponCombat.transform))
                        failures.Add($"未找到与战斗控制器共用宿主的出库车辆 {car}");
                    else
                        yield return CheckShots(game, car, box, failures);
                }
            }
            finally { Time.captureDeltaTime = previous; }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        private static IEnumerator CheckShots(GameRuntimeCoordinator game,
            RealisticVehicleController car, BoxCollider box, List<string> failures)
        {
            var combat = game.WeaponCombat;
            var player = game.Bootstrap.PlayerRig;
            var camera = player.FollowCamera.transform;
            var mouse = Mouse.current;
            var aim = new MouseState().WithButton(MouseButton.Right);
            var fire = new MouseState().WithButton(MouseButton.Right).WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(mouse, aim);
            yield return null;
            if (!mouse.rightButton.wasPressedThisFrame || !combat.IsAiming) failures.Add("右键瞄准未生效");
            for (int i = 0; i < 30; ++i) yield return null;

            var ray = new Ray(camera.position, camera.forward);
            var body = new GameObject("RetainedTarget").AddComponent<BoxCollider>();
            body.transform.position = ray.GetPoint(6.5f);
            var actor = body.gameObject.AddComponent<CombatTargetActor>();
            actor.Initialize("retained", "Hostile", 1);
            var marker = combat.transform.Find("HitSlash")?.GetComponent<LineRenderer>();
            var start = car.transform.position;
            float yaw = car.transform.eulerAngles.y;
            int confirmed = 0, landed = 0;
            void Confirm() => confirmed++;
            void Land(WeaponHitInfo info) => landed++;
            combat.HitConfirmed += Confirm;
            combat.OnTargetHit += Land;
            var self = new GameObject("PlayerCollider").AddComponent<BoxCollider>();
            var gun = new GameObject("WeaponCollider").AddComponent<BoxCollider>();
            try
            {
                self.transform.SetParent(player.transform, false);
                gun.transform.SetParent(combat.ActiveWeaponVisual.transform, false);
                self.size = gun.size = Vector3.one * 0.3f;
                self.transform.position = ray.GetPoint(0.7f);
                gun.transform.position = ray.GetPoint(1.3f);
                float across = camera.eulerAngles.y + 90f;
                car.TeleportAndReset(ray.GetPoint(4.5f) - Quaternion.Euler(0, across, 0) * box.center, across);
                Physics.SyncTransforms();
                if (!self.Raycast(ray, out _, 2f) || !gun.Raycast(ray, out _, 2f) ||
                    !body.Raycast(ray, out _, 7f)) failures.Add("射线未穿过玩家、武器和后方目标");
                if (!box.Raycast(ray, out var entry, 6f)) failures.Add($"车身未挡住射线 {box.bounds}");

                int shots = combat.ShotsFiredCount, hits = combat.HitsLandedCount;
                for (int i = 0; i < 4; i++)
                {
                    if (i == 1)
                    {
                        car.TeleportAndReset(player.transform.position - camera.right * 2f + Vector3.forward * 5f, 0f);
                        Physics.SyncTransforms();
                    }
                    InputSystem.QueueStateEvent(mouse, fire);
                    yield return null;
                    if (Mouse.current != mouse || !mouse.leftButton.wasPressedThisFrame)
                        failures.Add($"第 {i + 1} 枪左键事件未到达，帧 {Time.frameCount}");
                    InputSystem.QueueStateEvent(mouse, aim);
                    yield return null; // Observe the marker after LateUpdate.
                    if (!mouse.leftButton.wasReleasedThisFrame)
                        failures.Add($"第 {i + 1} 枪左键未释放，帧 {Time.frameCount}");
                    var hit = combat.LastHitInfo;
                    bool lethal = i == 1;
                    int count = i == 0 ? 0 : 1;
                    var hud = game.UiController.GameplayHud.DisplayedAttackFeedback;
                    if (combat.ShotsFiredCount != shots + i + 1 || !hit.DidHit ||
                        hit.HitCollider != (i == 0 ? box : body) ||
                        (i == 0 && Vector3.Distance(hit.HitPoint, entry.point) > 0.15f) ||
                        hit.DamageDealt != (lethal ? 1 : 0) || actor.Health != 1 - count || actor.HitCount != count ||
                        combat.HitsLandedCount != hits + count || confirmed != count || landed != count ||
                        hud != (lethal ? "命中" : "开火") || !marker || marker.enabled != lethal)
                        failures.Add($"第 {i + 1} 枪 开火={combat.ShotsFiredCount - shots} 碰撞={hit.HitCollider} " +
                            $"落点={hit.HitPoint} 车面={entry.point} 伤害={hit.DamageDealt} 生命={actor.Health} " +
                            $"命中={combat.HitsLandedCount - hits}/{confirmed}/{landed} HUD={hud} 标记={marker?.enabled}");
                    // At 60 Hz the rifle is ready again before the 0.17 s hit marker expires.
                    for (int frame = 0; frame < 6; frame++) yield return null;
                }
            }
            finally
            {
                combat.HitConfirmed -= Confirm;
                combat.OnTargetHit -= Land;
                car.TeleportAndReset(start, yaw);
                Object.Destroy(self.gameObject);
                Object.Destroy(gun.gameObject);
                Object.Destroy(body.gameObject);
            }
        }
    }
}
