using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace NeonDistrict.Tests.Experience
{
    public class OnboardingHudPlayModeTests
    {
        private readonly List<string> _failures = new List<string>();
        private ExperienceInputProbe _input;
        private GameRuntimeCoordinator _game;
        private float _delta;

        [UnitySetUp]
        public IEnumerator EnterGame()
        {
            _failures.Clear();
            _delta = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            _input = new ExperienceInputProbe(_failures);
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 120 && !scene.isLoaded; i++) yield return null;
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            GameRuntimeCoordinator.EnsureCoordinatedOnAfterSceneLoad();
            yield return null;
            _game = GameRuntimeCoordinator.Instance;
            Assert.IsTrue(_game && _game.IsInitialized && _game.UiController && _game.UiController.GameplayHud &&
                _game.Bootstrap.PlayerRig && _game.WeaponCombat && _game.VehicleMount,
                $"运行入口未就绪 {SceneManager.GetActiveScene().path}");
            yield return _input.Click(_game.UiController.MainMenu.NewGameButton, "新建游戏");
            yield return null;
        }

        [TearDown]
        public void Restore()
        {
            _input?.Dispose();
            Time.captureDeltaTime = _delta;
        }

        private string Guide()
        {
            var card = _game.UiController.GameplayHud.OnboardingPanelRoot;
            return card.activeInHierarchy
                ? string.Join(" ", card.GetComponentsInChildren<Text>().Select(t => t.text)) : "";
        }

        private void Check(bool ok, string stage)
        {
            if (ok) return;
            var hud = _game.UiController.GameplayHud;
            _failures.Add($"帧 {Time.frameCount} {stage}，界面={_game.UiController.CurrentState}，引导={Guide()}，" +
                $"交互={hud.DisplayedContextKey} {hud.DisplayedContextPrompt}，反馈={hud.DisplayedAttackFeedback}");
        }

        [UnityTest]
        public IEnumerator GuideTracksLookApproachDrivingAndExit()
        {
            var ui = _game.UiController;
            var hud = ui.GameplayHud;
            var player = _game.Bootstrap.PlayerRig;
            var mount = _game.VehicleMount;
            Check(!ui.IsAuditOverlayVisible && !hud.CurrentHints.CanEnter && !hud.ContextPromptRoot.activeSelf &&
                Guide().Contains("WASD") && Guide().Contains("鼠标") && Guide().Contains("G 车库"), "出生");
            var forward = player.FollowCamera.transform.forward;
            yield return _input.Look(160f);
            yield return null; // Observe the camera and HUD after LateUpdate.
            var angle = Vector3.Angle(forward, player.FollowCamera.transform.forward);
            Check(angle > 5f && !Guide().Contains("环视") && Guide().Contains("WASD"), $"环视 {angle}°");
            yield return _input.Look(-160f);

            const string id = "veh_sedan_01";
            yield return _input.Tap(Key.G);
            Check(!hud.isActiveAndEnabled && !ui.IsCursorLocked && Cursor.visible && Time.timeScale == 0, "车库");
            yield return _input.Click(_game.GaragePanel.GetPurchaseButton(id), "购车");
            yield return _input.Click(_game.GaragePanel.GetDeployButton(id), "出库");
            yield return _input.Tap(Key.Escape);
            yield return null;
            _game.VehicleSpawner.TryGetSpawnedVehicle(id, out var car);
            Check(car && ui.IsCursorLocked && !Cursor.visible && Time.timeScale == 1 && Guide().Contains("靠近") &&
                !Guide().Contains("环视") && !hud.CurrentHints.CanEnter, $"出库 {car?.transform.position}");

            var start = player.transform.position;
            yield return _input.KeyDown(Key.W);
            for (int i = 0; i < 90 && player.transform.position.z < start.z + 1.1f; i++) yield return null;
            yield return _input.Release();
            yield return null;
            Check(mount.TryGetEntryTarget(out var target) && target == car && hud.CurrentHints.CanEnter &&
                hud.DisplayedContextKey == "E" && hud.DisplayedContextPrompt.Contains("驾驶") &&
                !Guide().Contains("WASD"), $"接近 {start}->{player.transform.position}");
            yield return _input.Tap(Key.E);
            Check(mount.IsMounted && hud.CurrentHints.Driving && !hud.CurrentHints.CanEnter &&
                !hud.CurrentHints.Aiming && Guide().Contains("W 加速") && Guide().Contains("制动") &&
                !Guide().Contains("射击") && hud.DisplayedContextPrompt == "下车", $"上车 {mount.LastRejectionReason}");
            yield return _input.KeyDown(Key.W);
            for (int i = 0; i < 30; i++) yield return null;
            yield return _input.Release();
            var speed = mount.CurrentDashboard.SpeedKmh;
            Check(speed > 5f && Mathf.Abs(hud.CurrentHints.SpeedKph - speed) < 2f &&
                hud.DisplayedSpeedSummary == $"{Mathf.RoundToInt(hud.CurrentHints.SpeedKph)} KM/H" &&
                !Guide().Contains("W 加速"), $"加速 {speed}/{hud.DisplayedSpeedSummary}");
            yield return _input.KeyDown(Key.Space);
            for (int i = 0; i < 120 && mount.CurrentDashboard.SpeedKmh >= 1f; ++i) yield return null;
            yield return _input.Release();
            yield return null;
            Check(mount.IsMounted && mount.CurrentDashboard.SpeedKmh < 1f && !hud.OnboardingPanelRoot.activeSelf &&
                hud.DisplayedContextPrompt == "下车", $"停车 {mount.CurrentDashboard.SpeedKmh}");
            yield return _input.Tap(Key.E);
            Check(!mount.IsMounted && !hud.CurrentHints.Driving && hud.CurrentHints.SpeedKph == 0f &&
                !hud.DrivingPanelRoot.activeSelf && !hud.CurrentHints.CanEnter && !Guide().Contains("车库") &&
                !Guide().Contains("WASD"), $"下车冷却 {mount.ActiveInputOwner}");
            Assert.IsEmpty(_failures, string.Join("\n", _failures));
        }

        [UnityTest]
        public IEnumerator AimAndFeedbackDistinguishObstacleFromTarget()
        {
            var hud = _game.UiController.GameplayHud;
            var combat = _game.WeaponCombat;
            var camera = _game.Bootstrap.PlayerRig.FollowCamera.transform;
            var mouse = Mouse.current;
            var aim = new MouseState().WithButton(MouseButton.Right);
            yield return _input.Tap(Key.Digit1);
            InputSystem.QueueStateEvent(mouse, aim);
            yield return null;
            Check(Mouse.current == mouse && mouse.rightButton.wasPressedThisFrame, "右键事件未到达");
            for (int i = 0; i < 15; ++i) yield return null;
            Check(combat.IsAiming && hud.CurrentHints.Aiming && Guide().Contains("瞄准中") &&
                Guide().Contains("左键 射击") && hud.DisplayedAttackFeedback == "", "瞄准");

            var obstacle = new GameObject("HudTestObstacle", typeof(BoxCollider));
            try
            {
                for (int i = 0; i < 2; ++i)
                {
                    obstacle.transform.position = camera.position + camera.forward * 4.5f;
                    if (i == 1) obstacle.AddComponent<CombatTargetActor>().Initialize("hud", "Hostile", 100);
                    Physics.SyncTransforms();
                    InputSystem.QueueStateEvent(mouse, aim.WithButton(MouseButton.Left));
                    yield return null;
                    Check(Mouse.current == mouse && mouse.leftButton.wasPressedThisFrame, $"第 {i + 1} 次左键事件未到达");
                    InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
                    yield return null;
                    Check(combat.ShotsFiredCount == i + 1 && combat.HitsLandedCount == i &&
                        combat.LastHitInfo.HitCollider == obstacle.GetComponent<BoxCollider>() &&
                        hud.DisplayedAttackFeedback == (i == 0 ? "开火" : "命中"),
                        $"开火={combat.ShotsFiredCount} 命中={combat.HitsLandedCount} 碰撞={combat.LastHitInfo.HitCollider}");
                    for (int frame = 0; frame < 25; ++frame) yield return null;
                    Check(hud.DisplayedAttackFeedback == "", "反馈未收起");
                }
                InputSystem.QueueStateEvent(mouse, new MouseState());
                yield return null;
                yield return null;
                Check(!combat.IsAiming && !hud.CurrentHints.Aiming && !Guide().Contains("射击") &&
                    !Guide().Contains("瞄准") && Guide().Contains("WASD"), "已完成的战斗引导重复出现");
            }
            finally { Object.Destroy(obstacle); }
            Assert.IsEmpty(_failures, string.Join("\n", _failures));
        }
    }
}
