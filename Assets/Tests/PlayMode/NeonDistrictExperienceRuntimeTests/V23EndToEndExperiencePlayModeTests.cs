using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NeonDistrict.Core;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Gameplay.AI;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.Gameplay.Wanted;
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

namespace NeonDistrict.Tests.Experience
{
    public class V23EndToEndExperiencePlayModeTests
    {
        private const string SedanId = "veh_sedan_01";
        private const string SportsCarId = "veh_sports_01";
        private const string PlayerShotPath = "visual-qa/v23_shot_player_pie.png";
        private const string ShadowTrailShotPath = "visual-qa/v23_shadow_trail.png";
        private const string PursuitMinimapShotPath = "visual-qa/v23_pursuit_minimap.png";
        private const string V23ProofPath = "visual-qa/v23-runtime-proof.json";

        [Serializable]
        private sealed class StateReading
        {
            public int frame, slot, wantedLevel, pedestrians, traffic;
            public long cash, bank, dirty, escrow;
            public string screen, alertLevel, pursuitPhase, shadowTrailStage;
            public bool driving;
            public Vector3 position, cameraForward;
        }

        [Serializable]
        private sealed class FlowRecord
        {
            public string id, evidence;
            public StateReading before, after;
            public bool ok;
        }

        [Serializable]
        private sealed class PlayerExperienceRecord
        {
            public bool pawnVisible, characterUprightVerified, cameraTurnVerified, hudCrisp;
            public string playerShotPath = PlayerShotPath;
        }

        [Serializable]
        private sealed class V23ProofReport
        {
            public int schemaVersion = 1;
            public string runtime = "unity";
            public string version = "V2.3";
            public string target, commitSha, executionId, generatedAt, scene;
            public List<string> blockingIssues = new List<string>();
            public List<FlowRecord> flows = new List<FlowRecord>();
            public PlayerExperienceRecord playerExperience = new PlayerExperienceRecord();
            public bool ok;
        }

        private GameRuntimeCoordinator _game;
        private string _tempRoot;
        private string _saveDir;

        [TearDown]
        public void TearDown()
        {
            if (GameRuntimeCoordinator.Instance != null)
            {
                UnityEngine.Object.DestroyImmediate(GameRuntimeCoordinator.Instance.gameObject);
            }
            if (UiStateMachineController.Instance != null)
            {
                UnityEngine.Object.DestroyImmediate(UiStateMachineController.Instance.gameObject);
            }
            _game = null;
            Time.timeScale = 1f;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (!string.IsNullOrEmpty(_tempRoot) && Directory.Exists(_tempRoot))
            {
                try { Directory.Delete(_tempRoot, true); }
                catch { /* Ignore temp cleanup contention */ }
            }
            _tempRoot = null;
            _saveDir = null;
        }

        // =====================================================================
        // Stage Filter 1: EXP-01 City Dynamic Ecology & Alert Linkage
        // =====================================================================
        [UnityTest]
        public IEnumerator EcologyAndAlert_E2E()
        {
            var failures = new List<string>();
            float prevCaptureDelta = Time.captureDeltaTime;
            using var input = new ExperienceInputProbe(failures);
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                PrepareTempSaveDir("ecology");
                yield return BootProductionSceneAndStartNewGame(input, failures);
                if (IsSceneReady(failures))
                {
                    var exp = new PlayerExperienceRecord();
                    FlowRecord flow = null;
                    yield return RunEcologyAndAlertStage(input, failures, exp, f => flow = f);
                    if (flow == null || !flow.ok)
                    {
                        failures.Add($"EXP-01 未通过: {flow?.evidence}");
                    }
                }
            }
            finally
            {
                Time.captureDeltaTime = prevCaptureDelta;
            }
            Assert.IsEmpty(failures, "EcologyAndAlert_E2E 失败汇总:\n" + string.Join("\n", failures));
        }

        // =====================================================================
        // Stage Filter 2: EXP-02 Shadow Trail Contract & Dual Delivery Branches
        // =====================================================================
        [UnityTest]
        public IEnumerator ShadowTrailBranches_E2E()
        {
            var failures = new List<string>();
            float prevCaptureDelta = Time.captureDeltaTime;
            using var input = new ExperienceInputProbe(failures);
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                PrepareTempSaveDir("shadowtrail");
                yield return BootProductionSceneAndStartNewGame(input, failures);
                if (IsSceneReady(failures))
                {
                    FlowRecord flow = null;
                    yield return RunShadowTrailBranchesStage(input, failures, f => flow = f);
                    if (flow == null || !flow.ok)
                    {
                        failures.Add($"EXP-02 未通过: {flow?.evidence}");
                    }
                }
            }
            finally
            {
                Time.captureDeltaTime = prevCaptureDelta;
            }
            Assert.IsEmpty(failures, "ShadowTrailBranches_E2E 失败汇总:\n" + string.Join("\n", failures));
        }

        // =====================================================================
        // Stage Filter 3: EXP-03 Dynamic Pursuit & Three Escape Methods
        // =====================================================================
        [UnityTest]
        public IEnumerator DynamicPursuitThreeEscapes_E2E()
        {
            var failures = new List<string>();
            float prevCaptureDelta = Time.captureDeltaTime;
            using var input = new ExperienceInputProbe(failures);
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                PrepareTempSaveDir("pursuit");
                yield return BootProductionSceneAndStartNewGame(input, failures);
                if (IsSceneReady(failures))
                {
                    FlowRecord flow = null;
                    yield return RunDynamicPursuitThreeEscapesStage(input, failures, f => flow = f);
                    if (flow == null || !flow.ok)
                    {
                        failures.Add($"EXP-03 未通过: {flow?.evidence}");
                    }
                }
            }
            finally
            {
                Time.captureDeltaTime = prevCaptureDelta;
            }
            Assert.IsEmpty(failures, "DynamicPursuitThreeEscapes_E2E 失败汇总:\n" + string.Join("\n", failures));
        }

        // =====================================================================
        // Stage Filter 4: EXP-04 Tactical Minimap & EXP-05 V2.2 Save Compat
        // =====================================================================
        [UnityTest]
        public IEnumerator TacticalMinimapAndV22SaveCompat_E2E()
        {
            var failures = new List<string>();
            float prevCaptureDelta = Time.captureDeltaTime;
            using var input = new ExperienceInputProbe(failures);
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                PrepareTempSaveDir("minimap_save");
                yield return BootProductionSceneAndStartNewGame(input, failures);
                if (IsSceneReady(failures))
                {
                    FlowRecord exp04 = null;
                    FlowRecord exp05 = null;
                    yield return RunTacticalMinimapStage(input, failures, f => exp04 = f);
                    yield return RunV22SaveCompatAndAuditStage(input, failures, f => exp05 = f);
                    if (exp04 == null || !exp04.ok) failures.Add($"EXP-04 未通过: {exp04?.evidence}");
                    if (exp05 == null || !exp05.ok) failures.Add($"EXP-05 未通过: {exp05?.evidence}");
                }
            }
            finally
            {
                Time.captureDeltaTime = prevCaptureDelta;
            }
            Assert.IsEmpty(failures, "TacticalMinimapAndV22SaveCompat_E2E 失败汇总:\n" + string.Join("\n", failures));
        }

        // =====================================================================
        // Full V2.3 End-to-End Scenario: EXP-01 .. EXP-05 + Runtime Proof JSON
        // =====================================================================
        [UnityTest]
        public IEnumerator FullV23EndToEndExperience_E2E()
        {
            var proof = CreateProofReport();
            var failures = proof.blockingIssues;
            float prevCaptureDelta = Time.captureDeltaTime;
            using var input = new ExperienceInputProbe(failures);
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                PrepareTempSaveDir("full_e2e");
                yield return BootProductionSceneAndStartNewGame(input, failures);
                proof.scene = SceneManager.GetActiveScene().path;

                if (IsSceneReady(failures))
                {
                    FlowRecord f1 = null, f2 = null, f3 = null, f4 = null, f5 = null;

                    yield return RunEcologyAndAlertStage(input, failures, proof.playerExperience, f => f1 = f);
                    if (f1 != null) proof.flows.Add(f1);

                    // Reset alert to Low before Shadow Trail so traffic/pursuit start cleanly
                    ResetWorldBetweenStages();
                    yield return RunShadowTrailBranchesStage(input, failures, f => f2 = f);
                    if (f2 != null) proof.flows.Add(f2);

                    ResetWorldBetweenStages();
                    yield return RunDynamicPursuitThreeEscapesStage(input, failures, f => f3 = f);
                    if (f3 != null) proof.flows.Add(f3);

                    ResetWorldBetweenStages();
                    yield return RunTacticalMinimapStage(input, failures, f => f4 = f);
                    if (f4 != null) proof.flows.Add(f4);

                    ResetWorldBetweenStages();
                    yield return RunV22SaveCompatAndAuditStage(input, failures, f => f5 = f);
                    if (f5 != null) proof.flows.Add(f5);
                }

                proof.generatedAt = DateTime.UtcNow.ToString("o");
                proof.ok = failures.Count == 0
                    && proof.flows.Count == 5
                    && proof.flows.All(f => f.ok)
                    && proof.playerExperience.pawnVisible
                    && proof.playerExperience.characterUprightVerified
                    && proof.playerExperience.cameraTurnVerified
                    && proof.playerExperience.hudCrisp
                    && File.Exists(proof.playerExperience.playerShotPath);

                WriteV23ProofReport(proof);
            }
            finally
            {
                Time.captureDeltaTime = prevCaptureDelta;
            }

            Assert.IsEmpty(failures, "FullV23EndToEndExperience_E2E 失败汇总:\n" + string.Join("\n", failures));
        }

        // =====================================================================
        // Stage Implementations
        // =====================================================================
        private IEnumerator RunEcologyAndAlertStage(
            ExperienceInputProbe input,
            List<string> failures,
            PlayerExperienceRecord exp,
            Action<FlowRecord> onDone)
        {
            var before = CaptureReading();
            int startFailures = failures.Count;

            var ui = _game.UiController;
            var hud = ui.GameplayHud;
            var player = _game.Bootstrap.PlayerRig;
            var camera = player.FollowCamera;

            // 1. Verify character model visible & upright, HUD crisp Chinese, F9 collapsed
            if (_game.F9Panel.IsVisible || ui.IsAuditOverlayVisible)
            {
                failures.Add("EXP-01: F9 调试面板默认未收起。");
            }

            var model = player.CharacterVisualRoot != null ? player.CharacterVisualRoot.Find("SwatOperator_Model") : null;
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            bool IsVisible(GameObject go) => go != null && go.GetComponentsInChildren<Renderer>().Any(r =>
                r.enabled && r.bounds.size.sqrMagnitude > 0.01f && GeometryUtility.TestPlanesAABB(planes, r.bounds));

            exp.pawnVisible = model != null && IsVisible(model.gameObject);
            Bounds bounds = model != null ? NeonDistrictWorldBuilder.ComputeCombinedBounds(model.gameObject) : default;
            Animator animator = model != null ? model.GetComponentInChildren<Animator>() : null;
            Transform head = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
            Transform foot = animator != null && animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
            exp.characterUprightVerified = head != null && foot != null
                && head.position.y > foot.position.y + 1.0f
                && bounds.size.y > Mathf.Max(bounds.size.x, bounds.size.z)
                && Mathf.Abs(bounds.min.y - player.GroundWorldY) < 0.35f;

            var hudTexts = hud.RootObject.GetComponentsInChildren<Text>(true);
            exp.hudCrisp = ui.RootCanvas != null && ui.RootCanvas.pixelPerfect
                && hudTexts.Any(t => t.font != null && t.font.dynamic && t.font.HasCharacter('街') && t.fontSize >= 12);

            if (!exp.pawnVisible) failures.Add("EXP-01: 玩家角色模型不可见。");
            if (!exp.characterUprightVerified) failures.Add($"EXP-01: 玩家角色未保持直立姿态，bounds={bounds}。");
            if (!exp.hudCrisp) failures.Add("EXP-01: 中文 HUD 字体或像素对齐校验未通过。");

            // 2. Capture synchronous PIE screenshot (non-blank) + verify real mouse look camera turn
            bool pieShotOk = CaptureScreenshotSync(PlayerShotPath, failures);
            Vector3 forwardBeforeLook = camera.transform.forward;
            yield return input.Look(160f);
            float turnInitial = Vector3.Angle(forwardBeforeLook, camera.transform.forward);
            for (int i = 0; i < 10; i++) yield return null;
            float turnSettled = Vector3.Angle(forwardBeforeLook, camera.transform.forward);
            exp.cameraTurnVerified = turnInitial > 6f && turnSettled > turnInitial && turnSettled < 40f;
            if (!exp.cameraTurnVerified)
            {
                failures.Add($"EXP-01: 鼠标环视转动不足或阻尼异常 ({turnInitial:F1}° -> {turnSettled:F1}°)。");
            }
            yield return input.Look(-160f);

            // 3. Verify street pedestrians and civilian traffic flow
            yield return WaitFixedFrames(18);
            var pedMgr = _game.PedestrianManager;
            var trafficMgr = _game.TrafficManager;
            var ecology = _game.EcologyDirector;

            if (pedMgr == null || trafficMgr == null || ecology == null)
            {
                failures.Add("EXP-01: 缺少城市动态生态管理器 (Pedestrian/Traffic/Ecology)。");
            }
            else
            {
                int lowPeds = pedMgr.ActivePedestrianCount;
                int lowTraffic = trafficMgr.ActiveTrafficCount;
                int movingPeds = pedMgr.Agents.Count(a => a.DistanceTraveled > 0.2f);
                int movingCars = trafficMgr.Agents.Count(a => a.DistanceTraveled > 0.8f);
                if (lowPeds < 6 || movingPeds < 4)
                {
                    failures.Add($"EXP-01: 街道行人活跃/移动数量不足 active={lowPeds}, moving={movingPeds}。");
                }
                if (lowTraffic < 4 || movingCars < 2)
                {
                    failures.Add($"EXP-01: 社会车辆活跃/移动数量不足 active={lowTraffic}, moving={movingCars}。");
                }

                // 4. Gunshot panic via real InputSystem left mouse click
                if (pedMgr.Agents.Count >= 2)
                {
                    var ped0 = pedMgr.Agents[0];
                    PositionPlayer(player, ped0.Transform.position + new Vector3(0f, 0.05f, -4.5f), 0f);
                    Physics.SyncTransforms();
                    yield return null;

                    int gunBefore = ecology.GunshotThreatBroadcasts;
                    int panicBefore = pedMgr.TotalPanicEvents;
                    yield return FireLeftMouseOnce(failures);
                    yield return WaitFixedFrames(4);

                    if (ecology.GunshotThreatBroadcasts <= gunBefore || pedMgr.TotalPanicEvents <= panicBefore)
                    {
                        failures.Add($"EXP-01: 实机开火未触发行人惊慌逃离 gun={gunBefore}->{ecology.GunshotThreatBroadcasts}, panic={panicBefore}->{pedMgr.TotalPanicEvents}。");
                    }

                    // 5. Vehicle threat panic on another patrolling pedestrian
                    var ped1 = pedMgr.Agents.FirstOrDefault(a => a.State == PedestrianBehaviorState.Patrol);
                    if (ped1 != null)
                    {
                        int vehThreatBefore = ecology.VehicleThreatBroadcasts;
                        int affected = ecology.BroadcastVehicleThreat(
                            ped1.Transform.position + new Vector3(0f, 0f, -4f),
                            Vector3.forward * 18f,
                            15f,
                            "V23E2EVehicleThreat");
                        yield return WaitFixedFrames(4);
                        if (affected < 1 || ecology.VehicleThreatBroadcasts <= vehThreatBefore || ped1.State != PedestrianBehaviorState.Fleeing)
                        {
                            failures.Add($"EXP-01: 高速车辆冲撞威胁未触发行人逃离 affected={affected}, state={ped1.State}。");
                        }
                    }
                }

                // 6. City alert escalation linkage (pedestrian/traffic density drops, patrol & roadblocks rise)
                int lowPedTarget = ecology.TargetPedestrianCount;
                int lowTrafficTarget = ecology.TargetTrafficCount;
                _game.Session.RecordCrimeEvent(6, 4, "v23_e2e_alert_high");
                _game.SyncCityAlertToWorld(force: false);
                yield return WaitFixedFrames(12);

                var alert = _game.Session.GetCityAlertState();
                if (alert.Level < CityAlertLevel.High || ecology.CurrentAlertLevel != alert.Level)
                {
                    failures.Add($"EXP-01: 城市警戒等级未升级/未同步 session={alert.Level}, ecology={ecology.CurrentAlertLevel}。");
                }
                if (ecology.TargetPedestrianCount >= lowPedTarget || ecology.TargetTrafficCount >= lowTrafficTarget)
                {
                    failures.Add($"EXP-01: 高警戒下行人/车流目标未下降 peds={lowPedTarget}->{ecology.TargetPedestrianCount}, traffic={lowTrafficTarget}->{ecology.TargetTrafficCount}。");
                }
                if (_game.WantedDirector.PatrolDensityMultiplier <= 1.0f || _game.RoadblockDirector.ActiveRoadblockCount < 2)
                {
                    failures.Add($"EXP-01: 高警戒下警力巡逻/路障未提升 patrol={_game.WantedDirector.PatrolDensityMultiplier:F2}, roadblocks={_game.RoadblockDirector.ActiveRoadblockCount}。");
                }
            }

            bool ok = pieShotOk && failures.Count == startFailures;
            onDone?.Invoke(new FlowRecord
            {
                id = "EXP-01",
                before = before,
                after = CaptureReading(),
                ok = ok,
                evidence = $"截图={pieShotOk} 人物可见/直立={exp.pawnVisible}/{exp.characterUprightVerified} 环视={turnInitial:F1}°->{turnSettled:F1}° 警戒={_game.EcologyDirector?.CurrentAlertLevel} 路障={_game.RoadblockDirector?.ActiveRoadblockCount}"
            });
        }

        private IEnumerator RunShadowTrailBranchesStage(
            ExperienceInputProbe input,
            List<string> failures,
            Action<FlowRecord> onDone)
        {
            var before = CaptureReading();
            int startFailures = failures.Count;

            var ui = _game.UiController;
            var player = _game.Bootstrap.PlayerRig;
            var orch = _game.ContractOrchestrator;

            // 1. Accept Shadow Trail via real [M] -> Click Accept -> [ESC]
            yield return input.Tap(Key.M);
            VerifyFocus(failures, "EXP-02 打开战术地图", UiScreenState.TacticalMapAndContracts, false, false, 0f);
            var acceptBtn = _game.TacticalPanel.GetAcceptButton(ContractStateMachine.ShadowTrailContractId);
            yield return ScrollButtonIntoView(acceptBtn);
            yield return input.Click(acceptBtn, "接取暗线追踪合约(分支A)");
            yield return input.Tap(Key.Escape);
            VerifyFocus(failures, "EXP-02 关闭战术地图", UiScreenState.GameplayHud, false, true, 1f);

            if (!orch.IsShadowTrailActive || orch.ShadowTrailController == null || orch.ShadowTrailController.TargetVehicle == null)
            {
                failures.Add("EXP-02: 接取暗线追踪合约后目标车辆未生成。");
                onDone?.Invoke(new FlowRecord { id = "EXP-02", before = before, after = CaptureReading(), ok = false, evidence = "目标车辆未生成" });
                yield break;
            }

            var st = orch.ShadowTrailController;
            st.BeginTailing();

            // 2. Too-close suspicion -> Rerouting -> Fleeing -> Real [R] retry
            bool sawTooClose = false;
            bool sawRerouting = false;
            for (int i = 0; i < 45; i++)
            {
                PositionPlayer(player, st.TargetVehicle.Position - st.TargetVehicle.Forward * 5.0f, 0f);
                Physics.SyncTransforms();
                st.StepSimulation(0.1f);
                var snap = orch.GetShadowTrailSnapshot();
                if (snap.IsTooCloseWarning) sawTooClose = true;
                if (snap.TargetBehavior == ShadowTrailTargetBehavior.Rerouting)
                {
                    sawRerouting = true;
                    break;
                }
            }
            for (int i = 0; i < 45 && !st.IsTargetAlertedEscape; i++)
            {
                PositionPlayer(player, st.TargetVehicle.Position - st.TargetVehicle.Forward * 4.0f, 0f);
                Physics.SyncTransforms();
                st.StepSimulation(0.1f);
            }
            if (!sawTooClose || !sawRerouting || !st.IsTargetAlertedEscape)
            {
                failures.Add($"EXP-02: 近距怀疑/变线/逃离未完整触发 tooClose={sawTooClose}, rerouting={sawRerouting}, escape={st.IsTargetAlertedEscape}。");
            }
            yield return input.Tap(Key.R);
            if (st.IsTargetAlertedEscape || st.SuspicionMeter > 0.1f)
            {
                failures.Add($"EXP-02: 真实 R 键重开尾随失败 escape={st.IsTargetAlertedEscape}, suspicion={st.SuspicionMeter:F1}。");
            }

            // 3. Too-far lost contact -> Real [R] retry
            PositionPlayer(player, new Vector3(74f, 0.12f, 74f), 180f);
            Physics.SyncTransforms();
            bool sawTooFar = false;
            for (int i = 0; i < 40 && !st.IsTargetLost; i++)
            {
                st.StepSimulation(0.5f);
                if (orch.GetShadowTrailSnapshot().IsTooFarWarning) sawTooFar = true;
            }
            if (!sawTooFar || !st.IsTargetLost)
            {
                failures.Add($"EXP-02: 远距跟丢未触发 tooFar={sawTooFar}, lost={st.IsTargetLost}。");
            }
            yield return input.Tap(Key.R);

            // 4. Branch A: Stealth Investigate -> Real [1] DeliverToEmployer -> Real [E] Settle
            long cashBeforeA = _game.Session.Ledger.Cash;
            long dirtyBeforeA = _game.Session.Ledger.Dirty;
            int empRepBeforeA = _game.Session.Factions.GetReputation("street_guild");
            int rivalRepBeforeA = _game.Session.Factions.GetReputation("industrial_syndicate");
            double empPriceBeforeA = _game.Session.TradePrices.GetEffectiveMultiplier("street_guild");

            st.ForceArriveAtDealSiteAndStartInvestigation();
            Vector3 vantagePos = st.CoverAndLandmarks.GetLandmarkPosition(WorldLandmarkKind.ShadowTrailStealthVantage, new Vector3(-28f, 0.12f, -22f));
            PositionPlayer(player, vantagePos, 270f);
            Physics.SyncTransforms();
            for (int i = 0; i < 20 && st.CurrentStage == ShadowTrailStage.StealthInvestigate; i++)
            {
                st.StepSimulation(0.5f);
            }
            yield return null;
            bool shotOk = CaptureScreenshotSync(ShadowTrailShotPath, failures);

            yield return input.Tap(Key.Digit1);
            var snapA = orch.GetShadowTrailSnapshot();
            if (snapA.Stage != ShadowTrailStage.Extracting || snapA.DeliveryChoice != ShadowTrailDeliveryChoice.DeliverToEmployer)
            {
                failures.Add($"EXP-02: 分支A按 1 选择雇主失败 stage={snapA.Stage}, choice={snapA.DeliveryChoice}。");
            }
            PositionPlayer(player, snapA.ObjectivePosition + new Vector3(1.2f, 0.05f, 0f), 0f);
            Physics.SyncTransforms();
            yield return input.Tap(Key.E);
            yield return null;

            long empCleanDelta = _game.Session.Ledger.Cash - cashBeforeA;
            long empDirtyDelta = _game.Session.Ledger.Dirty - dirtyBeforeA;
            int empRepDeltaA = _game.Session.Factions.GetReputation("street_guild") - empRepBeforeA;
            int rivalRepDeltaA = _game.Session.Factions.GetReputation("industrial_syndicate") - rivalRepBeforeA;
            double empPriceAfterA = _game.Session.TradePrices.GetEffectiveMultiplier("street_guild");

            if (empCleanDelta != 6000 || empDirtyDelta != 4000 || empRepDeltaA <= 0 || rivalRepDeltaA >= 0 || empPriceAfterA >= empPriceBeforeA)
            {
                failures.Add($"EXP-02: 分支A(交付雇主)结算异常 clean={empCleanDelta}, dirty={empDirtyDelta}, rep={empRepDeltaA}/{rivalRepDeltaA}, price={empPriceBeforeA:F3}->{empPriceAfterA:F3}。");
            }

            // 5. Branch B: Re-accept via [M] -> Click Accept -> Stealth -> Real [2] SellToRival -> Real [E] Settle
            long cashBeforeB = _game.Session.Ledger.Cash;
            long dirtyBeforeB = _game.Session.Ledger.Dirty;
            int empRepBeforeB = _game.Session.Factions.GetReputation("street_guild");
            int rivalRepBeforeB = _game.Session.Factions.GetReputation("industrial_syndicate");
            double rivalPriceBeforeB = _game.Session.TradePrices.GetEffectiveMultiplier("industrial_syndicate");

            yield return input.Tap(Key.M);
            var acceptBtnB = _game.TacticalPanel.GetAcceptButton(ContractStateMachine.ShadowTrailContractId);
            yield return ScrollButtonIntoView(acceptBtnB);
            yield return input.Click(acceptBtnB, "接取暗线追踪合约(分支B)");
            yield return input.Tap(Key.Escape);

            st.BeginTailing();
            st.ForceArriveAtDealSiteAndStartInvestigation();
            PositionPlayer(player, vantagePos, 270f);
            Physics.SyncTransforms();
            for (int i = 0; i < 20 && st.CurrentStage == ShadowTrailStage.StealthInvestigate; i++)
            {
                st.StepSimulation(0.5f);
            }
            yield return input.Tap(Key.Digit2);
            var snapB = orch.GetShadowTrailSnapshot();
            if (snapB.Stage != ShadowTrailStage.Extracting || snapB.DeliveryChoice != ShadowTrailDeliveryChoice.SellToRival)
            {
                failures.Add($"EXP-02: 分支B按 2 出售敌对势力失败 stage={snapB.Stage}, choice={snapB.DeliveryChoice}。");
            }
            PositionPlayer(player, snapB.ObjectivePosition + new Vector3(1.2f, 0.05f, 0f), 0f);
            Physics.SyncTransforms();
            yield return input.Tap(Key.E);
            yield return null;

            long rivalCleanDelta = _game.Session.Ledger.Cash - cashBeforeB;
            long rivalDirtyDelta = _game.Session.Ledger.Dirty - dirtyBeforeB;
            int empRepDeltaB = _game.Session.Factions.GetReputation("street_guild") - empRepBeforeB;
            int rivalRepDeltaB = _game.Session.Factions.GetReputation("industrial_syndicate") - rivalRepBeforeB;
            double rivalPriceAfterB = _game.Session.TradePrices.GetEffectiveMultiplier("industrial_syndicate");

            if (rivalCleanDelta != 1500 || rivalDirtyDelta != 13500 || empRepDeltaB >= 0 || rivalRepDeltaB <= 0 || rivalPriceAfterB >= rivalPriceBeforeB)
            {
                failures.Add($"EXP-02: 分支B(出售敌对)结算异常 clean={rivalCleanDelta}, dirty={rivalDirtyDelta}, rep={empRepDeltaB}/{rivalRepDeltaB}, price={rivalPriceBeforeB:F3}->{rivalPriceAfterB:F3}。");
            }
            if (!_game.Session.Ledger.VerifyConservation().IsValid || _game.Session.Ledger.Escrow != 0)
            {
                failures.Add($"EXP-02: 双分支结算后账本守恒或托管异常 escrow={_game.Session.Ledger.Escrow}。");
            }

            bool ok = shotOk && failures.Count == startFailures;
            onDone?.Invoke(new FlowRecord
            {
                id = "EXP-02",
                before = before,
                after = CaptureReading(),
                ok = ok,
                evidence = $"雇主分支=+{empCleanDelta}/+{empDirtyDelta} 敌对分支=+{rivalCleanDelta}/+{rivalDirtyDelta} 价格系数={empPriceAfterA:F3}/{rivalPriceAfterB:F3} 截图={shotOk}"
            });
        }

        private IEnumerator RunDynamicPursuitThreeEscapesStage(
            ExperienceInputProbe input,
            List<string> failures,
            Action<FlowRecord> onDone)
        {
            var before = CaptureReading();
            int startFailures = failures.Count;

            var player = _game.Bootstrap.PlayerRig;
            var wanted = _game.WantedDirector;
            var mount = _game.VehicleMount;

            // Ensure player owns and deploys sedan + sports car for vehicle switch escape
            EnsureTwoOwnedVehiclesSpawned();
            _game.VehicleSpawner.TryGetSpawnedVehicle(SedanId, out var sedan);
            _game.VehicleSpawner.TryGetSpawnedVehicle(SportsCarId, out var sports);
            if (sedan == null || sports == null)
            {
                failures.Add("EXP-03: 无法生成双车用于追捕与换车脱战测试。");
                onDone?.Invoke(new FlowRecord { id = "EXP-03", before = before, after = CaptureReading(), ok = false, evidence = "车辆未生成" });
                yield break;
            }

            wanted.SetPoliceSightRange(22f);
            wanted.SetDecaySpeedMultiplier(1f);

            // --- Escape 1: Directional intercept + LOS loss -> AreaSearch + Vehicle Switch ---
            sedan.TeleportAndReset(new Vector3(0f, 0.08f, -18f), 0f);
            sports.TeleportAndReset(new Vector3(68f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -68f), 0f);
            PositionPlayer(player, new Vector3(-2.2f, 0.08f, -18f), 90f);
            Physics.SyncTransforms();

            yield return input.Tap(Key.E);
            if (!mount.IsMounted || mount.CurrentVehicle != sedan)
            {
                failures.Add($"EXP-03: 真实 E 键上车失败 mounted={mount.IsMounted}。");
            }
            yield return input.KeyDown(Key.W);
            yield return WaitFixedFrames(22);
            wanted.ReportSecurityAlarm(player.transform.position, starDelta: 2, reason: "V23E2E_Intercept");
            yield return WaitFixedFrames(10);
            yield return input.Release();

            Vector3 intercept = wanted.ComputeInterceptPoint(player.transform.position, mount.CurrentVelocity);
            bool hasInterceptor = wanted.PoliceVehicles.Any(u => u != null && u.IsIntercepting);
            if (intercept.z <= player.transform.position.z + 3f || !hasInterceptor)
            {
                failures.Add($"EXP-03: 警车未按行驶方向定向拦截 interceptZ={intercept.z:F1}, playerZ={player.transform.position.z:F1}, hasInterceptor={hasInterceptor}。");
            }

            // Break LOS near sports car -> AreaSearch -> Dismount [E] -> Mount sports car [E]
            sedan.TeleportAndReset(new Vector3(62f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -68f), 0f);
            player.transform.position = sedan.transform.position;
            Physics.SyncTransforms();
            for (int i = 0; i < 6; i++) yield return null;

            if (wanted.CurrentPursuitPhase != PursuitPhase.AreaSearch)
            {
                failures.Add($"EXP-03: 脱离视野后未进入区域搜索 phase={wanted.CurrentPursuitPhase}。");
            }
            yield return input.Tap(Key.E);
            yield return WaitFrames(20);
            PositionPlayer(player, sports.transform.position + new Vector3(-2.2f, 0.05f, 0f), 90f);
            Physics.SyncTransforms();
            yield return input.Tap(Key.E);
            yield return null;

            if (!wanted.IsVehicleDisguised || wanted.VehicleSwitchEvadeBonusCount < 1)
            {
                failures.Add($"EXP-03: 视野外换车未触发伪装脱战加成 disguised={wanted.IsVehicleDisguised}, bonus={wanted.VehicleSwitchEvadeBonusCount}。");
            }
            wanted.SetDecaySpeedMultiplier(50f);
            yield return WaitUntilEvaded(wanted, 120);
            wanted.SetDecaySpeedMultiplier(1f);
            string method1 = wanted.GetPursuitSnapshot().LastEvadeMethod;
            if (wanted.CurrentPursuitPhase != PursuitPhase.Evaded || method1 != "VehicleSwitch")
            {
                failures.Add($"EXP-03: 换车脱战未完成 phase={wanted.CurrentPursuitPhase}, method={method1}。");
            }
            if (mount.IsMounted)
            {
                yield return WaitFrames(20);
                yield return input.Tap(Key.E);
            }

            // --- Escape 2: On-foot Cover Spot Concealment ---
            var coverSpot = _game.CoverSpots != null && _game.CoverSpots.Count > 0 ? _game.CoverSpots[0] : null;
            if (coverSpot == null)
            {
                failures.Add("EXP-03: 正式场景缺少已绑定的 WorldCoverSpot。");
            }
            else
            {
                PositionPlayer(player, new Vector3(0f, 0.08f, -14f), 0f);
                Physics.SyncTransforms();
                wanted.ReportSecurityAlarm(player.transform.position, starDelta: 1, reason: "V23E2E_CoverEscape");
                yield return null;

                PositionPlayer(player, coverSpot.WorldPosition + new Vector3(0f, 0.02f, -2.0f), 0f);
                Physics.SyncTransforms();
                yield return input.KeyDown(Key.W);
                yield return WaitFixedFrames(20);
                yield return input.Release();

                if (!coverSpot.ContainsPoint(player.transform.position))
                {
                    PositionPlayer(player, coverSpot.WorldPosition, 0f);
                    Physics.SyncTransforms();
                }
                if (wanted.PoliceVehicles.Count > 0 && wanted.PoliceVehicles[0].RootObject != null)
                {
                    wanted.PoliceVehicles[0].RootObject.transform.position = coverSpot.WorldPosition + new Vector3(0f, 0f, 16f);
                }
                Physics.SyncTransforms();
                yield return null;
                yield return null;

                if (!wanted.IsPlayerInCover || wanted.IsPlayerInPoliceSight)
                {
                    failures.Add($"EXP-03: 掩体隐蔽未生效 inCover={wanted.IsPlayerInCover}, inSight={wanted.IsPlayerInPoliceSight}。");
                }
                wanted.SetDecaySpeedMultiplier(50f);
                yield return WaitUntilEvaded(wanted, 120);
                wanted.SetDecaySpeedMultiplier(1f);
                string method2 = wanted.GetPursuitSnapshot().LastEvadeMethod;
                if (wanted.CurrentPursuitPhase != PursuitPhase.Evaded || method2 != "CoverConcealment")
                {
                    failures.Add($"EXP-03: 掩体脱战未完成 phase={wanted.CurrentPursuitPhase}, method={method2}。");
                }
            }

            // --- Escape 3: Detour Around Blocks Outside Search Zone ---
            sedan.TeleportAndReset(new Vector3(0f, 0.08f, -16f), 0f);
            PositionPlayer(player, new Vector3(-2.2f, 0.08f, -16f), 90f);
            Physics.SyncTransforms();
            yield return input.Tap(Key.E);
            wanted.SetPoliceSightRange(18f);
            wanted.ReportSecurityAlarm(sedan.transform.position, starDelta: 2, reason: "V23E2E_DetourEscape");
            yield return null;

            sedan.TeleportAndReset(new Vector3(-76f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -76f), 180f);
            player.transform.position = sedan.transform.position;
            Physics.SyncTransforms();
            yield return input.KeyDown(Key.W);
            yield return WaitFixedFrames(10);
            yield return input.Release();

            wanted.SetDecaySpeedMultiplier(50f);
            yield return WaitUntilEvaded(wanted, 120);
            wanted.SetDecaySpeedMultiplier(1f);
            string method3 = wanted.GetPursuitSnapshot().LastEvadeMethod;
            if (wanted.CurrentPursuitPhase != PursuitPhase.Evaded || wanted.CurrentWantedLevel != 0 || method3 != "DetourExhaustSearch")
            {
                failures.Add($"EXP-03: 绕行街区脱战未完成 phase={wanted.CurrentPursuitPhase}, wanted={wanted.CurrentWantedLevel}, method={method3}。");
            }
            if (mount.IsMounted)
            {
                yield return WaitFrames(20);
                yield return input.Tap(Key.E);
                yield return WaitFrames(20);
            }

            bool ok = failures.Count == startFailures;
            onDone?.Invoke(new FlowRecord
            {
                id = "EXP-03",
                before = before,
                after = CaptureReading(),
                ok = ok,
                evidence = $"定向拦截={hasInterceptor} 脱战手段={method1}/{wanted.GetPursuitSnapshot().LastEvadeMethod} 最终通缉={wanted.CurrentWantedLevel}"
            });
        }

        private IEnumerator RunTacticalMinimapStage(
            ExperienceInputProbe input,
            List<string> failures,
            Action<FlowRecord> onDone)
        {
            var before = CaptureReading();
            int startFailures = failures.Count;

            var hud = _game.UiController.GameplayHud;
            var player = _game.Bootstrap.PlayerRig;
            var wanted = _game.WantedDirector;
            wanted.SetDecaySpeedMultiplier(1f);

            EnsureTwoOwnedVehiclesSpawned();
            _game.VehicleSpawner.TryGetSpawnedVehicle(SedanId, out var sedan);

            // 1. On-foot minimap zoom
            hud.StepMinimapZoom(1.0f, immediate: true);
            if (hud.IsDrivingZoomMode || !Mathf.Approximately(hud.TargetZoomRange, GameplayHudPanel.OnFootZoomRange) || !hud.DisplayedZoomRangeText.Contains("步行"))
            {
                failures.Add($"EXP-04: 步行态小地图范围异常 driving={hud.IsDrivingZoomMode}, target={hud.TargetZoomRange}, label='{hud.DisplayedZoomRangeText}'。");
            }

            // 2. Mount via real [E] -> Driving zoom auto-expansion
            if (sedan != null)
            {
                sedan.TeleportAndReset(new Vector3(4f, 0.06f, -20f), 0f);
                PositionPlayer(player, sedan.transform.position + new Vector3(2.0f, 0.05f, 0f), 270f);
                Physics.SyncTransforms();
                yield return WaitFrames(20);
                yield return input.Tap(Key.E);
                yield return null;
                hud.StepMinimapZoom(2.0f, immediate: false);

                if (!hud.IsDrivingZoomMode || !Mathf.Approximately(hud.TargetZoomRange, GameplayHudPanel.DrivingZoomRange)
                    || hud.CurrentZoomRange <= GameplayHudPanel.OnFootZoomRange + 40f || !hud.DisplayedZoomRangeText.Contains("驾驶"))
                {
                    failures.Add($"EXP-04: 驾驶态小地图未自动扩大 driving={hud.IsDrivingZoomMode}, current={hud.CurrentZoomRange:F1}, label='{hud.DisplayedZoomRangeText}'。");
                }
            }
            else
            {
                failures.Add("EXP-04: 缺少轿车用于驾驶态小地图缩放测试。");
            }

            // 3. Discovered police, roadblocks & search zone display
            _game.Session.RecordCrimeEvent(5, 3, "v23_e2e_minimap_alert");
            _game.SyncCityAlertToWorld(force: true);
            wanted.AddWantedStars(2, "V23E2EMinimapPursuit");
            yield return null;
            yield return new WaitForFixedUpdate();

            if (hud.ActiveRoadblockBlipCount <= 0 || hud.ActivePoliceBlipCount <= 0)
            {
                failures.Add($"EXP-04: 小地图未显示警车或道路封锁 police={hud.ActivePoliceBlipCount}, roadblocks={hud.ActiveRoadblockBlipCount}。");
            }
            bool minimapShotOk = CaptureScreenshotSync(PursuitMinimapShotPath, failures);

            // Dismount via real [E] after toggleCooldown (0.25s = 15 frames at 1/60s) -> return to on-foot zoom + trigger AreaSearch zone highlight
            if (_game.VehicleMount.IsMounted)
            {
                yield return WaitFrames(20);
                yield return input.Tap(Key.E);
                yield return null;
                hud.StepMinimapZoom(2.0f, immediate: false);
                if (hud.IsDrivingZoomMode || !Mathf.Approximately(hud.TargetZoomRange, GameplayHudPanel.OnFootZoomRange))
                {
                    failures.Add($"EXP-04: 下车后小地图未恢复步行缩放 driving={hud.IsDrivingZoomMode}, target={hud.TargetZoomRange}。");
                }
            }

            var coverSpot = _game.CoverSpots != null && _game.CoverSpots.Count > 0 ? _game.CoverSpots[0] : null;
            if (coverSpot != null)
            {
                foreach (var unit in wanted.PoliceVehicles)
                {
                    if (unit != null && unit.RootObject != null)
                    {
                        unit.RootObject.transform.position = coverSpot.WorldPosition + new Vector3(70f, 0f, 70f);
                    }
                }
                foreach (var swat in wanted.SwatUnits)
                {
                    if (swat != null && swat.RootObject != null)
                    {
                        swat.RootObject.transform.position = coverSpot.WorldPosition + new Vector3(70f, 0f, 70f);
                    }
                }
                PositionPlayer(player, coverSpot.WorldPosition, 0f);
                Physics.SyncTransforms();
                yield return null;
                yield return new WaitForFixedUpdate();
                yield return null;
                _game.RefreshAllPanels();

                if (!hud.IsSearchZoneHighlighted || hud.SearchZoneRadarDiameterPx <= 0f)
                {
                    failures.Add($"EXP-04: 区域搜索态小地图未高亮搜索圈 highlighted={hud.IsSearchZoneHighlighted}, diameter={hud.SearchZoneRadarDiameterPx:F1}。");
                }
            }

            wanted.ForceClearWanted("V23E2EMinimapCleanup");
            bool ok = minimapShotOk && failures.Count == startFailures;
            onDone?.Invoke(new FlowRecord
            {
                id = "EXP-04",
                before = before,
                after = CaptureReading(),
                ok = ok,
                evidence = $"小地图截图={minimapShotOk} 警车标记={hud.ActivePoliceBlipCount} 路障标记={hud.ActiveRoadblockBlipCount} 搜索圈高亮={hud.IsSearchZoneHighlighted}"
            });
        }

        private IEnumerator RunV22SaveCompatAndAuditStage(
            ExperienceInputProbe input,
            List<string> failures,
            Action<FlowRecord> onDone)
        {
            var before = CaptureReading();
            int startFailures = failures.Count;

            var ui = _game.UiController;

            // 1. Write V2.2 legacy save envelope (TradePriceModifiers = null) into slot 3
            var v22Seed = new GameDomainSession(_game.ConfigCatalog, _saveDir, equipDefaultWeapons: true);
            v22Seed.Ledger.RecordIncome(AccountType.Bank, 12000, TransactionPurpose.General, "v23_e2e_v22_income", "V2.2兼容测试收入");
            v22Seed.Vehicles.PurchaseVehicle(SedanId, AccountType.Bank, "v23_e2e_v22_car");
            v22Seed.RecordCrimeEvent(2, 2, "v23_e2e_v22_crime");
            v22Seed.SetWeatherLightingState(WeatherMode.NeonRainyNight, "v23_e2e_v22_weather", "V2.2雨夜");

            long expCash = v22Seed.Ledger.Cash;
            long expBank = v22Seed.Ledger.Bank;
            long expDirty = v22Seed.Ledger.Dirty;
            int expEvents = v22Seed.EventLog.Count;

            var v22Snap = v22Seed.CaptureSnapshot(3, "V2.2历史兼容档");
            v22Snap.TradePriceModifiers = null;
            var v22Env = SaveSlotEnvelope.Create(3, v22Snap);
            File.WriteAllText(_game.Session.SaveStore.GetPrimaryPath(3), v22Env.ToJson(), new UTF8Encoding(false));

            // 2. Load V2.2 save via real [ESC] -> PauseMenu Load Slot 3 button click
            yield return input.Tap(Key.Escape);
            VerifyFocus(failures, "EXP-05 打开暂停菜单读取V2.2档", UiScreenState.PauseMenu, false, false, 0f);
            yield return input.Click(ui.PauseMenu.GetLoadSlotButton(3), "读取V2.2历史存档");
            yield return null;

            bool v22Restored = _game.Session.LastLoadStatus == SaveLoadStatus.LoadedPrimary
                && _game.Session.Ledger.Cash == expCash
                && _game.Session.Ledger.Bank == expBank
                && _game.Session.Ledger.Dirty == expDirty
                && _game.Session.EventLog.Count == expEvents
                && _game.Session.Vehicles.IsOwned(SedanId)
                && _game.Session.GetWeatherLightingState().Mode == WeatherMode.NeonRainyNight;
            if (!v22Restored)
            {
                failures.Add($"EXP-05: V2.2 历史存档兼容恢复异常 status={_game.Session.LastLoadStatus}, bank={_game.Session.Ledger.Bank}/{expBank}, weather={_game.Session.GetWeatherLightingState().Mode}。");
            }
            VerifyFocus(failures, "EXP-05 读档后返回HUD", UiScreenState.GameplayHud, false, true, 1f);

            // 3. Save V2.3 state to slot 2 via PauseMenu and verify F9 ledger conservation & replay consistency
            yield return input.Tap(Key.Escape);
            yield return input.Click(ui.PauseMenu.GetSaveSlotButton(2), "保存V2.3存档槽2");
            yield return input.Click(ui.PauseMenu.ResumeButton, "恢复游戏");
            yield return null;

            var slot2Health = _game.Session.SaveStore.InspectSlotHealth(2);
            if (!slot2Health.PrimaryHealthy)
            {
                failures.Add("EXP-05: V2.3 槽位2存档写入后 SHA-256 校验未通过。");
            }

            yield return input.Tap(Key.F9);
            VerifyFocus(failures, "EXP-05 展开F9审计面板", UiScreenState.GameplayHud, true, false, 1f);
            bool f9Green = _game.F9Panel.IsAllChecksGreen && _game.F9Panel.IsLedgerConservedGreen && _game.F9Panel.IsReplayConsistentGreen;
            if (!f9Green)
            {
                failures.Add($"EXP-05: F9 账本/回放审计未全绿 all={_game.F9Panel.IsAllChecksGreen}, ledger={_game.F9Panel.IsLedgerConservedGreen}, replay={_game.F9Panel.IsReplayConsistentGreen}。");
            }
            yield return input.Tap(Key.F9);
            VerifyFocus(failures, "EXP-05 收起F9审计面板", UiScreenState.GameplayHud, false, true, 1f);

            if (!_game.Session.Ledger.VerifyConservation().IsValid)
            {
                failures.Add("EXP-05: 经济账本守恒校验失败。");
            }

            bool ok = failures.Count == startFailures;
            onDone?.Invoke(new FlowRecord
            {
                id = "EXP-05",
                before = before,
                after = CaptureReading(),
                ok = ok,
                evidence = $"V2.2兼容={v22Restored} V2.3存档健康={slot2Health.PrimaryHealthy} F9审计全绿={f9Green} 账本守恒={_game.Session.Ledger.VerifyConservation().IsValid}"
            });
        }

        // =====================================================================
        // Shared Helpers (Sync Camera Screenshot, Scene Boot, Focus, Proof IO)
        // =====================================================================
        private void PrepareTempSaveDir(string tag)
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), $"nd_v23_{tag}_{Guid.NewGuid():N}");
            _saveDir = Path.Combine(_tempRoot, "saves");
            Directory.CreateDirectory(_saveDir);
        }

        private IEnumerator BootProductionSceneAndStartNewGame(ExperienceInputProbe input, List<string> failures)
        {
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath,
                new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 120 && !scene.isLoaded; i++) yield return null;
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName, LoadSceneMode.Single);
#endif
            yield return null;
            yield return new WaitForFixedUpdate();

            _game = GameRuntimeCoordinator.BootstrapForScene(_saveDir, UiScreenState.MainMenu, equipDefaultWeapons: true);
            // Verify idempotency under DisableSceneReload
            NeonDistrictBootstrap.EnsureBootstrappedOnAfterSceneLoad();
            _game.InitializeIfNeeded(_saveDir, UiScreenState.MainMenu, equipDefaultWeapons: true);
            yield return null;

            if (!IsSceneReady(failures)) yield break;

            VerifyFocus(failures, "冷启动主菜单", UiScreenState.MainMenu, false, false, 0f);
            yield return input.Click(_game.UiController.MainMenu.NewGameButton, "主菜单新游戏");
            yield return null;
            yield return new WaitForFixedUpdate();
            yield return null;
            VerifyFocus(failures, "进入游戏HUD", UiScreenState.GameplayHud, false, true, 1f);
        }

        private bool IsSceneReady(List<string> failures)
        {
            if (_game != null && _game.IsInitialized && _game.UiController != null
                && _game.Bootstrap != null && _game.Bootstrap.PlayerRig != null
                && _game.Bootstrap.PlayerRig.FollowCamera != null
                && SceneManager.GetActiveScene().path == RealisticAssetPaths.SceneAssetPath)
            {
                return true;
            }
            failures.Add($"正式场景未就绪 scene={SceneManager.GetActiveScene().path}, coord={_game != null}");
            return false;
        }

        private void ResetWorldBetweenStages()
        {
            if (_game == null) return;
            _game.WantedDirector?.SetDecaySpeedMultiplier(1f);
            _game.WantedDirector?.ForceClearWanted("V23E2EStageReset");
            _game.Session?.CityAlert?.RestoreState(new CityAlertState { Level = CityAlertLevel.Low });
            _game.SyncCityAlertToWorld(force: true);
        }

        private void EnsureTwoOwnedVehiclesSpawned()
        {
            if (!_game.Session.Vehicles.IsOwned(SedanId))
            {
                _game.Session.Ledger.RecordIncome(AccountType.Bank, 30000, TransactionPurpose.General, "v23_e2e_seed_sedan", "测试购车资金");
                var sedanPurchase = _game.Session.Vehicles.PurchaseVehicle(SedanId, AccountType.Bank, "v23_e2e_buy_sedan");
                Assert.IsTrue(sedanPurchase.Ok, $"测试购入轿车失败: {sedanPurchase.ErrorCode} {sedanPurchase.ErrorMessage}");
            }
            if (!_game.Session.Vehicles.IsOwned(SportsCarId))
            {
                int crewRep = _game.Session.Factions.GetReputation("underground_crew");
                if (crewRep < 15)
                {
                    _game.Session.Factions.ApplyReputationDelta("underground_crew", 15 - crewRep, "v23_e2e_unlock_sports");
                }
                _game.Session.Ledger.RecordIncome(AccountType.Bank, 60000, TransactionPurpose.General, "v23_e2e_seed_sports", "测试购车资金");
                var sportsPurchase = _game.Session.Vehicles.PurchaseVehicle(SportsCarId, AccountType.Bank, "v23_e2e_buy_sports");
                Assert.IsTrue(sportsPurchase.Ok, $"测试购入跑车失败: {sportsPurchase.ErrorCode} {sportsPurchase.ErrorMessage}");
            }
            _game.VehicleSpawner.SyncWithRegistry();
            _game.RefreshAllPanels();
        }

        private IEnumerator FireLeftMouseOnce(List<string> failures)
        {
            var mouse = Mouse.current;
            if (mouse == null)
            {
                failures.Add("Mouse.current 不可用，无法执行左键开火。");
                yield break;
            }
            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left, true));
            yield return null;
            if (!mouse.leftButton.wasPressedThisFrame)
            {
                failures.Add("左键开火输入事件未到达。");
            }
            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left, false));
            yield return null;
        }

        private static IEnumerator WaitFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return null;
            }
        }

        private static IEnumerator ScrollButtonIntoView(Button button)
        {
            if (button == null) yield break;
            yield return null;
            Canvas.ForceUpdateCanvases();
            var scroll = button.GetComponentInParent<ScrollRect>();
            if (scroll != null && scroll.content != null)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
                var viewport = scroll.viewport != null ? scroll.viewport : (RectTransform)scroll.transform;
                float contentHeight = scroll.content.rect.height;
                float viewportHeight = viewport.rect.height;
                float scrollable = contentHeight - viewportHeight;
                if (scrollable > 1f)
                {
                    var btnRt = (RectTransform)button.transform;
                    Vector3 localCenter = scroll.content.InverseTransformPoint(btnRt.TransformPoint(btnRt.rect.center));
                    float targetTop = (-localCenter.y) - viewportHeight * 0.5f;
                    scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01(targetTop / scrollable);
                    Canvas.ForceUpdateCanvases();
                }
            }
            yield return null;
        }

        private static IEnumerator WaitFixedFrames(int count)
        {
            for (int i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator WaitUntilEvaded(WantedPursuitDirector wanted, int maxFixedFrames)
        {
            for (int i = 0; i < maxFixedFrames && wanted.CurrentPursuitPhase != PursuitPhase.Evaded; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static void PositionPlayer(ThirdPersonPlayerRig rig, Vector3 pos, float yawDeg)
        {
            if (rig == null) return;
            bool ccEnabled = rig.Controller != null && rig.Controller.enabled;
            if (rig.Controller != null) rig.Controller.enabled = false;
            rig.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yawDeg, 0f));
            if (rig.Controller != null) rig.Controller.enabled = ccEnabled;
            rig.SetCameraAngles(yawDeg, 10f);
        }

        private void VerifyFocus(
            List<string> failures,
            string stage,
            UiScreenState expectedScreen,
            bool expectedAudit,
            bool expectedLocked,
            float expectedTimeScale)
        {
            var ui = _game.UiController;
            var focus = _game.Bootstrap.FocusState;
            CursorLockMode expectedLock = expectedLocked ? CursorLockMode.Locked : CursorLockMode.None;

            if (ui.CurrentState != expectedScreen)
                failures.Add($"[{stage}] 界面状态异常 expected={expectedScreen}, actual={ui.CurrentState}");
            if (ui.IsAuditOverlayVisible != expectedAudit)
                failures.Add($"[{stage}] F9审计层状态异常 expected={expectedAudit}, actual={ui.IsAuditOverlayVisible}");
            if (ui.DesiredCursorLockMode != expectedLock || (focus != null && focus.DesiredCursorLockMode != expectedLock))
                failures.Add($"[{stage}] 光标锁定意图异常 expected={expectedLock}, ui={ui.DesiredCursorLockMode}, focus={focus?.DesiredCursorLockMode}");
            if (ui.IsCursorLocked != expectedLocked)
                failures.Add($"[{stage}] IsCursorLocked 异常 expected={expectedLocked}, actual={ui.IsCursorLocked}");
            if (Cursor.visible != !expectedLocked)
                failures.Add($"[{stage}] Cursor.visible 异常 expected={!expectedLocked}, actual={Cursor.visible}");
            if (!Mathf.Approximately(Time.timeScale, expectedTimeScale))
                failures.Add($"[{stage}] Time.timeScale 异常 expected={expectedTimeScale}, actual={Time.timeScale}");
        }

        private StateReading CaptureReading()
        {
            var rig = _game.Bootstrap.PlayerRig;
            var ledger = _game.Session.Ledger;
            return new StateReading
            {
                frame = Time.frameCount,
                slot = _game.Session.ActiveSaveSlot,
                wantedLevel = _game.WantedDirector != null ? _game.WantedDirector.CurrentWantedLevel : 0,
                pedestrians = _game.PedestrianManager != null ? _game.PedestrianManager.ActivePedestrianCount : 0,
                traffic = _game.TrafficManager != null ? _game.TrafficManager.ActiveTrafficCount : 0,
                cash = ledger.Cash,
                bank = ledger.Bank,
                dirty = ledger.Dirty,
                escrow = ledger.Escrow,
                screen = _game.UiController.CurrentState.ToString(),
                alertLevel = _game.EcologyDirector != null ? _game.EcologyDirector.CurrentAlertLevel.ToString() : "Unknown",
                pursuitPhase = _game.WantedDirector != null ? _game.WantedDirector.CurrentPursuitPhase.ToString() : "None",
                shadowTrailStage = _game.ContractOrchestrator != null ? _game.ContractOrchestrator.CurrentShadowTrailStage.ToString() : "None",
                driving = _game.VehicleMount != null && _game.VehicleMount.IsMounted,
                position = rig != null ? rig.transform.position : Vector3.zero,
                cameraForward = rig != null && rig.FollowCamera != null ? rig.FollowCamera.transform.forward : Vector3.forward
            };
        }

        // Synchronous camera RenderTexture capture (never WaitForEndOfFrame or ScreenCapture.CaptureScreenshot).
        private bool CaptureScreenshotSync(string path, List<string> failures)
        {
            var camera = _game.Bootstrap.PlayerRig.FollowCamera;
            var canvas = _game.UiController.RootCanvas;
            var prevMode = canvas.renderMode;
            var prevCamera = canvas.worldCamera;
            float prevPlaneDistance = canvas.planeDistance;
            var prevTarget = camera.targetTexture;
            var prevActive = RenderTexture.active;

            var rt = RenderTexture.GetTemporary(1280, 720, 24);
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = rt;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = camera.nearClipPlane + 0.05f;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();

                var pixels = tex.GetPixels32();
                int varied = 0;
                float refLuma = ((Color)pixels[0]).grayscale;
                for (int i = 0; i < pixels.Length; i += 16)
                {
                    if (Mathf.Abs(((Color)pixels[i]).grayscale - refLuma) > 0.05f) varied++;
                }
                if (varied < pixels.Length / 320)
                {
                    failures.Add($"{path} 截图为空白或黑屏 (varied={varied})。");
                    return false;
                }

                Directory.CreateDirectory("visual-qa");
                File.WriteAllBytes(path, tex.EncodeToPNG());
                return File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch (Exception error)
            {
                failures.Add($"{path} 同步截图失败: {error.Message}");
                return false;
            }
            finally
            {
                camera.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                canvas.planeDistance = prevPlaneDistance;
                canvas.worldCamera = prevCamera;
                canvas.renderMode = prevMode;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(tex);
            }
        }

        private static string Env(string key) => Environment.GetEnvironmentVariable(key)?.Trim() ?? string.Empty;

        private static V23ProofReport CreateProofReport()
        {
            string sha = Env("HANSER_CANDIDATE_COMMIT");
            string run = Env("HANSER_EXECUTION_ID");
            if (sha == string.Empty || run == string.Empty)
            {
                sha = Env("TASKFLOW_CANDIDATE_COMMIT");
                run = Env("TASKFLOW_EXECUTION_ID");
            }
            string target = Env("HANSER_TARGET");
            if (target == string.Empty) target = Env("TASKFLOW_TARGET");
            if (target == string.Empty) target = RealisticAssetPaths.SceneAssetPath;

            return new V23ProofReport
            {
                commitSha = sha,
                executionId = run,
                target = target,
                scene = RealisticAssetPaths.SceneAssetPath
            };
        }

        private static void WriteV23ProofReport(V23ProofReport proof)
        {
            Directory.CreateDirectory("visual-qa");
            string json = JsonUtility.ToJson(proof, true);
            File.WriteAllText(V23ProofPath, json, new UTF8Encoding(false));
        }
    }
}
