using System.Collections;
using System.Collections.Generic;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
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
    public class PlayerMotionExperiencePlayModeTests
    {
        [UnityTest]
        public IEnumerator WalkSprintJumpLookAndFireMoveTheProductionSkeleton()
        {
            var failures = new List<string>();
            void Check(bool ok, string message)
            {
                if (!ok) failures.Add($"帧 {Time.frameCount} 物理时间 {Time.fixedTime:F3} {message}");
            }

            using var input = new ExperienceInputProbe(failures);
            float previous = Time.captureDeltaTime;
            Time.captureDeltaTime = 1f / 60f;
            try
            {
#if UNITY_EDITOR
                var scene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
                for (int i = 0; i < 120 && !scene.isLoaded; i++) yield return null;
#else
                yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
                NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
                GameRuntimeCoordinator.EnsureCoordinatedOnAfterSceneLoad();
                yield return null;
                var game = GameRuntimeCoordinator.Instance;
                var player = game?.Bootstrap?.PlayerRig;
                if (!game || !game.IsInitialized || !game.UiController || !player || !player.FollowCamera)
                    failures.Add($"入口异常 {SceneManager.GetActiveScene().path} 玩家={player} 相机={Camera.main}");
                else
                {
                    yield return input.Click(game.UiController.MainMenu.NewGameButton, "新建游戏");
                    var camera = player.FollowCamera.transform;
                    var body = player.CharacterVisualRoot;
                    var animator = body.GetComponentInChildren<Animator>();
                    Check(body.GetComponent<PlayerMotionPresentation>() && camera.GetComponent<ThirdPersonCameraFollow>(),
                        "玩家动作或镜头组件未接入");
                    Transform Bone(HumanBodyBones id) => animator && animator.isHuman ? animator.GetBoneTransform(id) : null;
                    var foot = Bone(HumanBodyBones.LeftFoot);
                    var thigh = Bone(HumanBodyBones.LeftUpperLeg);
                    var head = Bone(HumanBodyBones.Head);
                    var left = Bone(HumanBodyBones.LeftHand);
                    var right = Bone(HumanBodyBones.RightHand);
                    Check(head && foot && thigh && left && right && head.position.y > foot.position.y + 1f,
                        $"人形骨骼异常 头={head?.position} 脚={foot?.position} 双手={left}/{right}");
                    float length = foot ? foot.localPosition.magnitude : 0f;
                    var start = player.transform.position;
                    var cameraStart = camera.position;
                    var idle = thigh ? thigh.localRotation : Quaternion.identity;
                    yield return input.KeyDown(Key.W);
                    float swing = 0f;
                    for (int i = 0; i < 18; i++)
                    {
                        yield return null;
                        if (thigh) swing = Mathf.Max(swing, Quaternion.Angle(idle, thigh.localRotation));
                    }
                    float walk = player.CurrentSpeed;
                    Check(walk > 2f && Vector3.Distance(start, player.transform.position) > 0.6f && swing > 5f,
                        $"行走 {start}->{player.transform.position} 速度={walk} 大腿摆幅={swing}");
                    Check(Vector3.Distance(cameraStart, camera.position) > 0.3f, $"跟随 {cameraStart}->{camera.position}");

                    var keyboard = Keyboard.current;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                    yield return null;
                    Check(keyboard.wKey.isPressed && keyboard.leftShiftKey.wasPressedThisFrame, "W+Shift 事件未到达");
                    for (int i = 0; i < 12; i++) yield return null;
                    Check(player.IsSprinting && player.CurrentSpeed > walk + 1f,
                        $"疾跑={player.IsSprinting} 速度={walk}->{player.CurrentSpeed}");
                    yield return input.Release();
                    for (int i = 0; i < 12; i++) yield return null;
                    Check(player.CurrentSpeed < 0.2f && !player.IsSprinting, $"松键速度={player.CurrentSpeed}");

                    float ground = player.transform.position.y;
                    float peak = ground, bend = 0f;
                    var rest = thigh ? thigh.localRotation : Quaternion.identity;
                    yield return input.Tap(Key.Space);
                    for (int i = 0; i < 56; i++)
                    {
                        yield return null;
                        if (!player.IsGrounded && thigh) bend = Mathf.Max(bend, Quaternion.Angle(rest, thigh.localRotation));
                        peak = Mathf.Max(peak, player.transform.position.y);
                    }
                    Check(peak > ground + 0.3f && bend > 5f && player.IsGrounded &&
                        Mathf.Abs(player.transform.position.y - ground) < 0.18f,
                        $"跳跃 {ground}->{peak}->{player.transform.position.y} 屈腿={bend} 着地={player.IsGrounded}");
                    Check(foot && Mathf.Abs(foot.localPosition.magnitude - length) < 0.002f,
                        $"小腿长度 {length}->{foot?.localPosition.magnitude}");

                    var forward = camera.forward;
                    yield return input.Look(180f);
                    float turn = Vector3.Angle(forward, camera.forward);
                    for (int i = 0; i < 12; ++i) yield return null;
                    float settled = Vector3.Angle(forward, camera.forward);
                    Check(turn > 8f && settled > turn && settled < 34f, $"转向首帧={turn} 稳定后={settled}");

                    var combat = game.WeaponCombat;
                    yield return input.Tap(Key.Digit1);
                    var mouse = Mouse.current;
                    var aim = new MouseState().WithButton(MouseButton.Right);
                    InputSystem.QueueStateEvent(mouse, aim);
                    yield return null;
                    Check(mouse.rightButton.wasPressedThisFrame, "瞄准事件未到达");
                    for (int i = 0; i < 18; i++) yield return null;
                    bool present = combat.TryGetWeaponPose(out var grip, out var support, out bool aiming);
                    Check(present && aiming && player.IsAiming && left && right && grip && support &&
                        Vector3.Distance(left.position, support.position) < 0.09f &&
                        Vector3.Distance(right.position, grip.position) < 0.07f,
                        $"瞄准={aiming} 右手={right?.position}/{grip?.position} 左手={left?.position}/{support?.position}");
                    var wrist = right ? body.InverseTransformPoint(right.position) : Vector3.zero;
                    int shots = combat.ShotsFiredCount;
                    InputSystem.QueueStateEvent(mouse, aim.WithButton(MouseButton.Left));
                    yield return null;
                    Check(mouse.leftButton.wasPressedThisFrame, "射击事件未到达");
                    InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Right));
                    yield return null;
                    float kick = right ? Vector3.Distance(wrist, body.InverseTransformPoint(right.position)) : 0f;
                    for (int i = 0; i < 15; i++) yield return null;
                    float residual = right ? Vector3.Distance(wrist, body.InverseTransformPoint(right.position)) : 0f;
                    Check(combat.ShotsFiredCount == shots + 1 && kick > 0.01f && residual < kick,
                        $"开火={shots}->{combat.ShotsFiredCount} 手腕后坐={kick} 恢复后={residual}");
                    InputSystem.QueueStateEvent(mouse, new MouseState());
                    yield return null;
                }
            }
            finally { Time.captureDeltaTime = previous; }
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }
    }
}
