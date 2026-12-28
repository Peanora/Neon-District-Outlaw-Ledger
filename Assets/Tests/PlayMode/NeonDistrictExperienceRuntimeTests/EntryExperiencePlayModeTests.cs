using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NeonDistrict.Tests.Experience
{
    public class EntryExperiencePlayModeTests
    {
        private float _previousCaptureDeltaTime;

        [SetUp]
        public void UseStableFrameTime()
        {
            _previousCaptureDeltaTime = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
        }

        [TearDown]
        public void RestoreFrameTime() => Time.captureDeltaTime = _previousCaptureDeltaTime;

        [UnityTest]
        public IEnumerator ProductionEntryAcceptsPointerMovementLookAndVehicleInput()
        {
            var failures = new List<string>();
            using var input = new ExperienceInputProbe(failures);
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 120 && !scene.isLoaded; ++i) yield return null;
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            // Exercise the same entry used when sceneLoaded is absent, twice.
            for (int i = 0; i < 2; ++i)
            {
                NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
                GameRuntimeCoordinator.EnsureCoordinatedOnAfterSceneLoad();
            }
            yield return null;
            var game = GameRuntimeCoordinator.Instance;
            var player = game?.Bootstrap?.PlayerRig;
            var ui = game?.UiController;
            if (game == null || !game.IsInitialized || !player || !ui || !player.FollowCamera)
                failures.Add($"入口 {SceneManager.GetActiveScene().path} 协调器={game} 玩家={player} UI={ui} 相机={Camera.main}");
            else
            {
                void Check(bool ok, string detail)
                {
                    if (!ok) failures.Add($"帧 {Time.frameCount} {detail}");
                }
                void Focus(UiScreenState screen, bool locked, float scale)
                {
                    var focus = game.Bootstrap.FocusState;
                    var expected = locked ? CursorLockMode.Locked : CursorLockMode.None;
                    Check(ui.CurrentState == screen && ui.DesiredCursorLockMode == expected &&
                        game.DesiredCursorLockMode == expected && focus.DesiredCursorLockMode == expected &&
                        focus.IsGameplayInputEnabled == locked && Cursor.visible != locked && Time.timeScale == scale,
                        $"预期 {screen}，实际 {ui.CurrentState}，锁定 {ui.DesiredCursorLockMode}/{focus.DesiredCursorLockMode} " +
                        $"可见={Cursor.visible} 时间={Time.timeScale}");
                }
                Check(Object.FindObjectsByType<ThirdPersonPlayerRig>(FindObjectsSortMode.None).Length == 1 &&
                    Object.FindObjectsByType<NeonDistrictBootstrap>(FindObjectsSortMode.None).Length == 1 &&
                    Object.FindObjectsByType<GameRuntimeCoordinator>(FindObjectsSortMode.None).Length == 1 &&
                    Object.FindObjectsByType<UiStateMachineController>(FindObjectsSortMode.None).Length == 1,
                    "重复入口生成了重复的玩家、引导器、协调器或 UI");
                Focus(UiScreenState.MainMenu, false, 0f);
                Check(!ui.IsAuditOverlayVisible && !ui.AuditOverlayRoot.activeSelf, "F9 核查面板默认展开");
                var initial = game.Session;
                yield return input.Click(ui.MainMenu.NewGameButton, "新建游戏");
                Focus(UiScreenState.GameplayHud, true, 1f);
                Check(initial != game.Session && game.WeaponCombat.ShotsFiredCount == 0, "新游戏未创建会话或点击穿透射击");
                var guide = ui.GameplayHud.OnboardingPanelRoot;
                string hints = string.Join(" ", guide.GetComponentsInChildren<Text>().Select(t => t.text));
                Check(guide.activeInHierarchy && hints.Contains("WASD") && hints.Contains("车库") && hints.Contains("驾驶"),
                    $"徒步引导 {hints}");
                var camera = player.FollowCamera;
                InspectPlayer(player, camera, failures);
                Check(game.Bootstrap.WorldResult.DistrictAnchors.Count >= 4 &&
                    game.TrafficManager.Agents.Any(a => Visible(a.Root, camera)), "出生视野缺少可见车辆或街区地标");

                yield return input.Tap(Key.Escape);
                Focus(UiScreenState.PauseMenu, false, 0f);
                var paused = player.transform.position;
                yield return input.Tap(Key.W);
                yield return input.Click(ui.PauseMenu.ResumeButton, "继续游戏");
                Focus(UiScreenState.GameplayHud, true, 1f);
                Check(Vector3.Distance(paused, player.transform.position) < 0.15f, "暂停输入造成位移");
                var before = camera.transform.forward;
                yield return input.Look(180f);
                float turn = Vector3.Angle(before, camera.transform.forward);
                Check(turn > 12f, $"鼠标环视仅转动 {turn:F1} 度");
                yield return input.Look(-180f);

                const string sedanId = "veh_sedan_01";
                yield return input.Tap(Key.G);
                Focus(UiScreenState.GarageAndLoadout, false, 0f);
                var bank = game.Session.Ledger.Bank;
                yield return input.Click(game.GaragePanel.GetPurchaseButton(sedanId), "轿车购入");
                Check(game.Session.Vehicles.IsOwned(sedanId) && bank > game.Session.Ledger.Bank,
                    $"车辆归属或扣款异常，银行 {bank}->{game.Session.Ledger.Bank}");
                yield return input.Click(game.GaragePanel.GetDeployButton(sedanId), "轿车出库");
                yield return input.Tap(Key.Escape);
                Focus(UiScreenState.GameplayHud, true, 1f);
                game.VehicleSpawner.TryGetSpawnedVehicle(sedanId, out var car);
                Check(car && car.CanBeDriven && Visible(car.gameObject, camera), $"出库车辆不可见或不可驾驶 {car}");
                var start = player.transform.position;
                float motionStart = Time.fixedTime;
                yield return input.KeyDown(Key.W);
                for (int i = 0; i < 120 && player.transform.position.z - start.z < 1.1f; i++) yield return null;
                yield return input.Release();
                yield return null;
                Check(player.transform.position.z - start.z > 0.7f, $"W 位移 {start}->{player.transform.position} 物理耗时={Time.fixedTime-motionStart:F3} 速度={player.CurrentSpeed}");
                Check(ui.GameplayHud.DisplayedContextPrompt.Contains("驾驶"),
                    $"靠近车辆的提示为 {ui.GameplayHud.DisplayedContextPrompt}，车位 {car?.transform.position}");
                yield return input.Tap(Key.E);
                var mount = game.VehicleMount;
                Check(mount.IsMounted && mount.CurrentVehicle == car && !player.enabled &&
                    mount.ActiveInputOwner == InputOwnerMode.VehicleDriver && ui.GameplayHud.DrivingPanelRoot.activeInHierarchy,
                    $"E 上车状态 {mount.ActiveInputOwner}，拒绝原因 {mount.LastRejectionReason}");
                if (mount.IsMounted && car)
                {
                    var driveStart = car.transform.position;
                    yield return input.KeyDown(Key.W);
                    for (int i = 0; i < 120 && Vector3.Distance(car.transform.position, driveStart) < 1f; i++) yield return null;
                    yield return input.Release();
                    Check(car.transform.position.z - driveStart.z > 0.5f, $"驾驶位移 {driveStart}->{car.transform.position}");
                    yield return input.Tap(Key.E);
                    Check(!mount.IsMounted && player.enabled && player.CharacterVisualRoot.gameObject.activeInHierarchy &&
                        mount.ActiveInputOwner == InputOwnerMode.PlayerOnFoot, $"E 下车状态 {mount.ActiveInputOwner}");
                }
            }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        private static bool Visible(GameObject root, Camera camera)
        {
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            return root.GetComponentsInChildren<Renderer>().Any(r => r.enabled &&
                r.bounds.size.sqrMagnitude > 0.01f && GeometryUtility.TestPlanesAABB(planes, r.bounds));
        }

        private static void InspectPlayer(ThirdPersonPlayerRig player, Camera camera, List<string> failures)
        {
            var model = player.CharacterVisualRoot.Find("SwatOperator_Model");
            if (!model || !Visible(model.gameObject, camera))
                failures.Add("玩家模型缺失或不在相机视野内");
            if (!model) return;
            var animator = model.GetComponentInChildren<Animator>();
            var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model.gameObject);
            if (bounds.size.y < 1.2f || bounds.size.y <= Mathf.Max(bounds.size.x, bounds.size.z) ||
                Mathf.Abs(bounds.min.y - player.GroundWorldY) > 0.3f)
                failures.Add($"玩家包围盒 {bounds}，地面高度 {player.GroundWorldY}");
            if (!animator || !animator.isHuman ||
                animator.GetBoneTransform(HumanBodyBones.Head).position.y <=
                animator.GetBoneTransform(HumanBodyBones.LeftFoot).position.y + 1f)
                failures.Add("头脚高度异常或人形骨骼缺失");
            if (!player.TryGetWeaponMount(out var hand) || !hand.IsChildOf(model))
                failures.Add("武器挂点未绑定角色骨骼");
        }
    }
}
