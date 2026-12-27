using System.Collections;
using System.Collections.Generic;
using System.IO;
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
    public class V22ChineseUiPlayModeTests
    {
        private Keyboard keyboard;
        private Mouse mouse;
        private string saves;
        private readonly List<string> failures = new List<string>();

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            if (mouse != null) InputSystem.RemoveDevice(mouse);
            Time.timeScale = 1f;
            yield return UnloadDistrict();
            if (saves != null && Directory.Exists(saves)) Directory.Delete(saves, true);
        }

        private static IEnumerator UnloadDistrict()
        {
            var scene = SceneManager.GetSceneByPath(RealisticAssetPaths.SceneAssetPath);
            if (scene.isLoaded)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("ChineseUiCleanup"));
                yield return SceneManager.UnloadSceneAsync(scene);
            }
        }

        [UnityTest]
        public IEnumerator BusinessScreensAfterNewSession()
        {
            failures.Clear();
#if UNITY_EDITOR
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            saves = Path.Combine(Application.temporaryCachePath, System.Guid.NewGuid().ToString("N"));
            var runtime = GameRuntimeCoordinator.BootstrapForScene(saves);
            var ui = runtime.UiController;
            keyboard = InputSystem.AddDevice<Keyboard>();
            mouse = InputSystem.AddDevice<Mouse>();
            yield return null;
            var session = runtime.Session;
            var start = ui.MainMenu.NewGameButton;
            int clicks = 0;
            start.onClick.AddListener(() => clicks++);
            Canvas.ForceUpdateCanvases();
            var canvasRect = ((RectTransform)ui.RootCanvas.transform).rect;
            if (canvasRect.width < 1919f || canvasRect.height < 1079f)
                failures.Add($"主菜单可用区域不足，屏幕={Screen.width}×{Screen.height}，画布={canvasRect}");
            if (ui.IsAuditOverlayVisible || runtime.F9Panel.gameObject.activeInHierarchy)
                failures.Add("主菜单默认显示了核查面板");
            var rect = (RectTransform)start.transform;
            var pointer = new MouseState { position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)) };
            InputSystem.QueueStateEvent(mouse, pointer);
            yield return null;
            InputSystem.QueueStateEvent(mouse, pointer.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer.position });
            yield return null;
            if (clicks != 1 || session == runtime.Session || ui.CurrentState != UiScreenState.GameplayHud)
                failures.Add($"新建游戏点击={clicks}，会话更新={session != runtime.Session}，界面={ui.CurrentState}");

            Canvas.ForceUpdateCanvases();
            var guide = (RectTransform)ui.GameplayHud.OnboardingPanelRoot.transform;
            var close = (RectTransform)ui.CloseOnboardingButton.transform;
            if (!guide.gameObject.activeInHierarchy || guide.rect.height + 1f < LayoutUtility.GetPreferredHeight(guide) ||
                close.offsetMin.y < -guide.rect.height || close.GetComponent<LayoutElement>().ignoreLayout)
                failures.Add($"引导布局异常，卡片高度={guide.rect.height}，按钮底边={close.offsetMin.y}");
            yield return Press(Key.H);
            if (guide.gameObject.activeSelf) failures.Add("H 未关闭引导");

            yield return Visit(Key.M, UiScreenState.TacticalMapAndContracts, runtime.TacticalPanel.gameObject);
            yield return Visit(Key.G, UiScreenState.GarageAndLoadout, runtime.GaragePanel.gameObject);
            yield return Press(Key.M);
            if (ui.CurrentState != UiScreenState.TacticalMapAndContracts) failures.Add("未能再次进入战术地图");
            if (!ui.TryGetPanel(UiScreenState.BlackMarketAndFactions, out var market) ||
                !ReferenceEquals(market, runtime.ArmoryPanel))
                failures.Add("黑市与势力声望未注册到当前军械库面板");
            yield return Visit(Key.B, UiScreenState.BlackMarketAndFactions, runtime.ArmoryPanel.gameObject);
            // 两个会话的初始声望相同，改变新会话的数据才能检出旧绑定。
            var factions = runtime.Session.Factions;
            var standings = factions.GetAllStandings();
            if (standings.Count == 0) failures.Add("新会话没有势力数据");
            else
            {
                var first = standings[0];
                int previous = first.Reputation;
                factions.ApplyReputationDelta(first.FactionId, previous > 0 ? -1 : 1, "黑市重开测试");
                if (factions.GetReputation(first.FactionId) == previous)
                    failures.Add($"新会话声望未变化，势力={first.FactionId}");
            }
            yield return Visit(Key.B, UiScreenState.BlackMarketAndFactions, runtime.ArmoryPanel.gameObject);
            yield return Visit(Key.Tab, UiScreenState.SafehouseTerminal, runtime.BankPanel.gameObject);
            yield return Visit(Key.F9, UiScreenState.GameplayHud, runtime.F9Panel.gameObject);
            var view = runtime.Bootstrap.PlayerRig.FollowCamera.transform;
            var before = view.forward;
            float sampled = 0f;
            for (int frame = 0; frame < 6; frame++)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(65f, -6f) });
                yield return null;
                sampled += mouse.delta.ReadValue().x;
            }
            InputSystem.QueueStateEvent(mouse, new MouseState());
            for (int frame = 0; frame < 4; frame++) yield return null;
            float turn = Vector3.Angle(before, view.forward);
            if (sampled < 389f || turn < 10f)
                failures.Add($"关闭界面后鼠标水平采样={sampled}/390，镜头转角={turn:F2}°，输入启用={runtime.Bootstrap.FocusState.IsGameplayInputEnabled}");

            if (runtime.VehicleSpawner.TryGetSpawnedVehicle("veh_sedan_01", out var sedan) && sedan)
            {
                var road = new Vector3(4f, .06f, -34f);
                foreach (var agent in runtime.TrafficManager.Agents)
                {
                    if (agent.Direction.z <= 0f) continue;
                    if (Mathf.Abs(agent.LaneStart.x - road.x) <= 4.6f || Mathf.Abs(agent.LaneEnd.x - road.x) <= 4.6f)
                        failures.Add($"北向车流可能抢占车门交互，车道={agent.LaneStart}->{agent.LaneEnd}");
                }
                var rig = runtime.Bootstrap.PlayerRig;
                sedan.TeleportAndReset(road, 0f);
                rig.Controller.enabled = false;
                rig.transform.SetPositionAndRotation(road + new Vector3(-2.3f, .05f, 0f), Quaternion.identity);
                rig.Controller.enabled = true;
                Physics.SyncTransforms();
                yield return null;
                if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
                // 物理步之后本帧仍可能处理动态输入，等 Update 结束再排入 E，确保 Press 在消费帧检查。
                yield return null;
                var mount = runtime.VehicleMount;
                if (!mount.TryGetMountCandidate(out var candidate) || candidate.Root != sedan.gameObject)
                    failures.Add($"E 上车前候选={candidate.Root}，距离={candidate.Distance:F2}，预期={sedan}");
                yield return Press(Key.E);
                yield return null;
                if (!mount.IsMounted || mount.CurrentVehicle != sedan)
                    failures.Add($"E 接管目标错误，实际={mount.CurrentVehicle}，预期={sedan}");
                else
                {
                    // Opening a map first would wake the rigidbody again and mask a failed start.
                    yield return Drive("上车后直接起步");
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
                    yield return null;
                    for (int i = 0; i < 60 && Time.timeScale > 0f && sedan.CurrentSpeedMps > .05f; i++)
                        yield return new WaitForFixedUpdate();
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return null;
                    if (sedan.CurrentSpeedMps > .1f) failures.Add($"打开地图前未停稳，车速={sedan.CurrentSpeedMps:F2}m/s");
                    yield return Visit(Key.F9, UiScreenState.GameplayHud, runtime.F9Panel.gameObject);
                    yield return Visit(Key.M, UiScreenState.TacticalMapAndContracts, runtime.TacticalPanel.gameObject);
                    yield return Drive("战术地图返回后");

                    // Add both parts after mount so the initial collision setup cannot cover them.
                    var gear = new GameObject("DriverGear");
                    gear.transform.SetParent(rig.transform, false);
                    var driverPart = gear.AddComponent<BoxCollider>();
                    driverPart.isTrigger = true;
                    var door = new GameObject("VehicleDoor");
                    door.transform.SetParent(sedan.transform, false);
                    var vehiclePart = door.AddComponent<BoxCollider>();
                    vehiclePart.isTrigger = true;
                    if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
                    if (!Physics.GetIgnoreCollision(vehiclePart, driverPart))
                        failures.Add("驾驶中新增的乘员与车辆子碰撞体未忽略碰撞");

                    mount.OnMountStateChanged += (mounted, vehicle) => failures.Add("卸载期间广播了上下车事件");
                    sedan.OnVehicleDisabled += (vehicle, state) => failures.Add("卸载期间广播了车辆停用事件");
                    yield return UnloadDistrict();
                }

                IEnumerator Drive(string stage)
                {
                    var origin = sedan.transform.position;
                    var body = sedan.GetComponent<Rigidbody>();
                    var physicsOrigin = body.position;
                    float nitro = sedan.NitroCurrent;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                    yield return null;
                    bool received = keyboard.wKey.isPressed && keyboard.leftShiftKey.isPressed;
                    string firstIssue = null;
                    float previousZ = physicsOrigin.z;
                    for (int i = 0; i < 30 && Time.timeScale > 0f; i++)
                    {
                        yield return new WaitForFixedUpdate();
                        bool held = Keyboard.current == keyboard && keyboard.wKey.isPressed && keyboard.leftShiftKey.isPressed;
                        bool enabled = ui.IsGameplayInputEnabled && runtime.Bootstrap.FocusState.IsGameplayInputEnabled;
                        if (firstIssue == null && (!held || !enabled || mount.CurrentVehicle != sedan ||
                            !sedan.IsPlayerControlled || !sedan.IsNitroActive || body.position.z <= previousZ))
                            firstIssue = $"物理帧 {i + 1}，按住={held}，焦点={enabled}，归属={mount.ActiveInputOwner}，" +
                                $"车辆={mount.CurrentVehicle}，氮气={sedan.IsNitroActive}，速度={body.linearVelocity}，" +
                                $"刚体Z={previousZ:F4}->{body.position.z:F4}，显示Z={sedan.transform.position.z:F4}";
                        previousZ = body.position.z;
                        if (i == 0 && (Keyboard.current != keyboard || !sedan.IsNitroActive))
                            failures.Add($"{stage} 首个物理帧 当前键盘={Keyboard.current == keyboard}，W+Shift={received}，" +
                                $"焦点={runtime.Bootstrap.FocusState.IsGameplayInputEnabled}，氮气={sedan.IsNitroActive}");
                    }
                    float meters = Vector3.ProjectOnPlane(sedan.transform.position - origin, Vector3.up).magnitude;
                    float advance = Vector3.Dot(body.position - physicsOrigin, Vector3.forward);
                    bool focused = ui.IsGameplayInputEnabled && runtime.Bootstrap.FocusState.IsGameplayInputEnabled;
                    if (!received || !focused || mount.CurrentVehicle != sedan || !sedan.IsPlayerControlled ||
                        !sedan.IsNitroActive || meters < 1.8f || advance < 1.8f || sedan.NitroCurrent >= nitro)
                    {
                        var hull = sedan.GetComponent<BoxCollider>();
                        var bounds = hull.bounds;
                        var blockers = new HashSet<string>();
                        var obstacles = new HashSet<string>();
                        foreach (var hit in Physics.OverlapBox(bounds.center, bounds.extents + Vector3.one * .05f,
                                     Quaternion.identity, Physics.AllLayers, QueryTriggerInteraction.Ignore))
                        {
                            if (hit.attachedRigidbody == body) continue;
                            obstacles.Add(hit.name);
                            if (!Physics.GetIgnoreCollision(hull, hit) &&
                                Physics.ComputePenetration(hull, body.position + Vector3.forward * .05f, body.rotation,
                                    hit, hit.transform.position, hit.transform.rotation, out var normal, out var depth) &&
                                normal.z < -.1f)
                                blockers.Add($"{hit.name} 法线={normal} 重叠={depth:F4}");
                        }
                        failures.Add($"{stage} W+Shift={received}，焦点={focused}，车辆={mount.CurrentVehicle}，控制={sedan.IsPlayerControlled}，" +
                            $"氮气={sedan.IsNitroActive} ({nitro}->{sedan.NitroCurrent})，速度={sedan.CurrentSpeedMps:F2}m/s，位移={meters:F2}m，" +
                            $"刚体前进={advance:F2}m，休眠={body.IsSleeping()}，碰撞模式={body.collisionDetectionMode}，" +
                            $"运动学={body.isKinematic}，约束={body.constraints}，附近碰撞体={string.Join("、", obstacles)}，" +
                            $"前方5厘米障碍={string.Join("、", blockers)}，首次异常={firstIssue}");
                    }
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return null;
                    if (Time.timeScale > 0f) yield return new WaitForFixedUpdate();
                    if (keyboard.wKey.isPressed || keyboard.leftShiftKey.isPressed || sedan.IsNitroActive)
                        failures.Add($"{stage} 松键后 W={keyboard.wKey.isPressed}，Shift={keyboard.leftShiftKey.isPressed}，氮气={sedan.IsNitroActive}");
                    float releasedMeters = Vector3.ProjectOnPlane(sedan.transform.position - origin, Vector3.up).magnitude;
                    float releasedAdvance = body.position.z - physicsOrigin.z;
                    if (releasedMeters < 1.8f || releasedAdvance < 1.8f)
                        failures.Add($"{stage} 松键前后显示={meters:F3}->{releasedMeters:F3}m，刚体前进={advance:F3}->{releasedAdvance:F3}m，" +
                            $"插值={body.interpolation}，首次异常={firstIssue}");
                }
            }
            else failures.Add("新会话缺少起始轿车");
            Assert.IsEmpty(failures, string.Join("\n", failures));

            IEnumerator Visit(Key key, UiScreenState expected, GameObject panel)
            {
                yield return Press(key);
                Canvas.ForceUpdateCanvases();
                if (!Cursor.visible || Time.timeScale != (expected == UiScreenState.GameplayHud ? 1f : 0f))
                    failures.Add($"{key} 打开后光标={Cursor.visible}，时间缩放={Time.timeScale}");
                if (!panel.activeInHierarchy || ui.CurrentState != expected || ui.IsGameplayInputEnabled ||
                    ui.IsCursorLocked || ui.GetVisibleScreenCount() != 1)
                    failures.Add($"{key} 期望={expected}，实际={ui.CurrentState}，可见={panel.activeInHierarchy}，锁定={ui.IsCursorLocked}");
                if (!runtime.VehicleMount.IsMounted)
                {
                    var player = runtime.Bootstrap.PlayerRig.transform;
                    var origin = player.position;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W));
                    yield return null;
                    yield return null;
                    float moved = Vector3.ProjectOnPlane(player.position - origin, Vector3.up).magnitude;
                    if (!keyboard.wKey.isPressed || runtime.Bootstrap.FocusState.IsGameplayInputEnabled || moved > .01f)
                        failures.Add($"步行界面 {key} 内 W={keyboard.wKey.isPressed}，焦点={runtime.Bootstrap.FocusState.IsGameplayInputEnabled}，水平位移={moved:F3}m");
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return null;
                }
                else
                {
                    var car = runtime.VehicleMount.CurrentVehicle;
                    float fuel = car.NitroCurrent;
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                    yield return null;
                    if (!keyboard.wKey.isPressed || !keyboard.leftShiftKey.isPressed ||
                        runtime.Bootstrap.FocusState.IsGameplayInputEnabled || car.IsNitroActive || car.NitroCurrent < fuel ||
                        runtime.VehicleMount.CurrentVehicle != car || !car.IsPlayerControlled)
                        failures.Add($"驾驶界面 {key} 内 W={keyboard.wKey.isPressed}，Shift={keyboard.leftShiftKey.isPressed}，" +
                            $"焦点={runtime.Bootstrap.FocusState.IsGameplayInputEnabled}，氮气={fuel}->{car.NitroCurrent}");
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    yield return null;
                }
                var lists = panel.GetComponentsInChildren<ScrollRect>();
                if (lists.Length == 0) failures.Add($"{key} 缺少滚动列表");
                foreach (var list in lists)
                {
                    if (!list.viewport.GetComponent<RectMask2D>() || list.viewport.rect.height <= 0 ||
                        list.content.childCount == 0 || list.content.rect.height + 1 < LayoutUtility.GetPreferredHeight(list.content))
                        failures.Add($"{key}/{list.name} 视口={list.viewport.rect}，内容={list.content.rect}");
                }
                var labels = panel.GetComponentsInChildren<Text>();
                bool hasReputation = false;
                foreach (var label in labels)
                {
                    if (label.name == "Info" && label.text.Contains("声望")) hasReputation = true;
                    if (label.rectTransform.rect.height + 2 < label.preferredHeight)
                        failures.Add($"{key}/{label.name} 高度={label.rectTransform.rect.height}，需要={label.preferredHeight}");
                }
                if (expected == UiScreenState.BlackMarketAndFactions && !hasReputation)
                    failures.Add("黑市缺少势力声望明细");
                if (expected == UiScreenState.BlackMarketAndFactions)
                {
                    foreach (var standing in runtime.Session.Factions.GetAllStandings())
                    {
                        if (!System.Array.Exists(labels, label => label.name == "Info" &&
                            label.transform.parent.name == $"Faction_{standing.FactionId}" &&
                            label.text.Contains(standing.DisplayName) &&
                            label.text.Contains($"声望 {standing.Reputation:+#;-#;0} ")))
                            failures.Add($"黑市声望与会话不一致，势力={standing.FactionId}");
                    }
                }
                yield return Press(Key.Escape);
                if (Cursor.visible || Time.timeScale != 1f)
                    failures.Add($"{key} 返回后光标={Cursor.visible}，时间缩放={Time.timeScale}");
                if (panel.activeSelf || ui.CurrentState != UiScreenState.GameplayHud || !ui.IsGameplayInputEnabled || !ui.IsCursorLocked)
                    failures.Add($"{key} 返回失败，界面={ui.CurrentState}，锁定={ui.IsCursorLocked}");
            }
        }

        private IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            if (!keyboard[key].isPressed) failures.Add($"{key} 输入未到达");
            if (key == Key.E && !PlayerVehicleMountController.WasInteractConsumedThisFrame)
                failures.Add($"E 到达但未消费，当前帧={Time.frameCount}，消费帧={PlayerVehicleMountController.LastInteractConsumedFrame}");
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }
    }
}
