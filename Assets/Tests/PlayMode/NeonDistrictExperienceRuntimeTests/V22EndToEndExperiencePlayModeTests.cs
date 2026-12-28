using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NeonDistrict.Core;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Persistence;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.UI.Core;
using NeonDistrict.World;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.TestRunner;
using UnityEngine.UI;

[assembly: TestRunCallback(typeof(NeonDistrict.Tests.Experience.V22EndToEndExperiencePlayModeTests.ProofRun))]

namespace NeonDistrict.Tests.Experience
{
    public class V22EndToEndExperiencePlayModeTests
    {
        private const string Sedan = "veh_sedan_01";
        private const string SportsCar = "veh_sports_01";
        private const string Convoy = "contract_convoy_heist";
        private const string Shot = "visual-qa/v22_shot_player_pie.png";
        private const string DrivingShot = "visual-qa/v22_driving.png";
        private const string Report = "visual-qa/runtime-proof.json";

        [Serializable] private class Reading
        {
            public int frame, slot, health, ammo;
            public long bank;
            public string screen;
            public Vector3 position, cameraForward;
            public bool driving;
        }

        [Serializable] private class Flow
        {
            public string id, evidence;
            public Reading before, after;
            public bool ok;
        }

        [Serializable] private class Experience
        {
            public bool pawnVisible, characterUprightVerified, cameraTurnVerified, hudCrisp;
            public string playerShotPath = Shot;
        }

        // The old flows have different before/after types, including a boolean "forward".
        [Serializable] private class LegacyFlow
        {
            public string id = null;
            public bool ok = false;
        }

        [Serializable] private class LegacyReport
        {
            public string commitSha = null, executionId = null, target = null;
            public bool bootOk = false, buildOk = false, ok = false;
            public List<string> blockingIssues = null;
            public LegacyFlow[] flows = null;
        }

        [Serializable] private class Proof
        {
            public int schemaVersion = 1;
            public string runtime = "unity", version = "V2.2", target, commitSha, executionId, generatedAt;
            public string bootScene, bootPlatform, buildEvidence;
            public bool bootOk, buildOk;
            public bool sameVersionOk, v21Ok;
            public string v21Source;
            public Reading v21Before, v21After;
            public List<string> blockingIssues = new List<string>();
            public List<Flow> flows = new List<Flow>();
            public Experience playerExperience = new Experience();
            public bool ok;
        }

        private static string Env(string name) => Environment.GetEnvironmentVariable(name)?.Trim() ?? "";

        private static Proof NewProof()
        {
            string sha = Env("HANSER_CANDIDATE_COMMIT"), run = Env("HANSER_EXECUTION_ID");
            string oldSha = Env("TASKFLOW_CANDIDATE_COMMIT"), oldRun = Env("TASKFLOW_EXECUTION_ID");
            string target = Env("HANSER_TARGET"), oldTarget = Env("TASKFLOW_TARGET");
            var proof = new Proof {
                target = target != "" ? target : oldTarget != "" ? oldTarget : RealisticAssetPaths.SceneAssetPath,
                bootPlatform = Application.platform.ToString()
            };
            // Never pair a commit from one provider with an execution from the other.
            if (sha == "" || run == "") (sha, run) = (oldSha, oldRun);
            proof.commitSha = sha;
            proof.executionId = run;
            return proof;
        }

        private static void TraceProof(string stage, Proof proof) =>
            Debug.Log($"V2.2 {stage} commit={proof.commitSha} execution={proof.executionId} " +
                $"flows={string.Join(",", proof.flows.Select(f => f.id))} boot={proof.bootOk} build={proof.buildOk} " +
                $"sameVersion={proof.sameVersionOk} v21={proof.v21Ok} ok={proof.ok}");

        private static bool VerifiedContinuity(Proof proof) =>
            proof.sameVersionOk && proof.v21Ok && !string.IsNullOrWhiteSpace(proof.v21Source) &&
            proof.v21Before != null && proof.v21After != null && proof.v21Before.slot == proof.v21After.slot &&
            proof.v21After.frame > proof.v21Before.frame && proof.v21After.ammo == proof.v21Before.ammo - 1;

        [Test]
        public void SameVersionSuccessCannotCertifyMissingV21Capture()
        {
            var proof = new Proof { sameVersionOk = true };
            Assert.IsFalse(VerifiedContinuity(proof));
            proof.v21Ok = true;
            Assert.IsFalse(VerifiedContinuity(JsonUtility.FromJson<Proof>(JsonUtility.ToJson(proof))));
        }

#if UNITY_EDITOR
        [Serializable] private class BuildStamp
        {
            public string commitSha, executionId, target, guid;
        }

        private static string BuildReceipt(Proof proof) =>
            $"visual-qa/v22-windows-{Hash128.Compute(proof.commitSha + "/" + proof.executionId)}.json";

        // Bind a real player build to its run. A preflight never receives this callback.
        public sealed class WindowsBuildWitness : UnityEditor.Build.IPostprocessBuildWithReport
        {
            public int callbackOrder => 0;

            public void OnPostprocessBuild(UnityEditor.Build.Reporting.BuildReport report)
            {
                var summary = report.summary;
                var run = NewProof();
                if (summary.platform != UnityEditor.BuildTarget.StandaloneWindows64 ||
                    (summary.options & UnityEditor.BuildOptions.IncludeTestAssemblies) != 0 ||
                    run.commitSha == "" || run.executionId == "") return;
                var stamp = new BuildStamp { commitSha = run.commitSha, executionId = run.executionId,
                    target = run.target, guid = summary.guid.ToString() };
                Directory.CreateDirectory("visual-qa");
                File.WriteAllText(BuildReceipt(run), JsonUtility.ToJson(stamp));
            }
        }
#endif

        private static bool VerifyBuild(Proof proof)
        {
            proof.buildEvidence = "缺少同次 Windows x64 成功构建及产物证据，编辑器启动和构建预检不能证明出包";
#if UNITY_EDITOR
            string receipt = BuildReceipt(proof);
            if (!File.Exists(receipt)) return false;
            try
            {
                var build = JsonUtility.FromJson<BuildStamp>(File.ReadAllText(receipt));
                if (build.commitSha != proof.commitSha || build.executionId != proof.executionId || build.target != proof.target)
                    return false;
                var report = UnityEditor.Build.Reporting.BuildReport.GetLatestReport();
                if (!report) return false;
                var summary = report.summary;
                string exe = summary.outputPath;
                if (summary.guid.ToString() != build.guid || summary.platform != UnityEditor.BuildTarget.StandaloneWindows64 ||
                    summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded || summary.totalErrors != 0 ||
                    !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(exe) || new FileInfo(exe).Length == 0 ||
                    !File.Exists(Path.Combine(Path.GetDirectoryName(exe), "UnityPlayer.dll")) ||
                    !File.Exists(Path.Combine(exe.Substring(0, exe.Length - 4) + "_Data", "globalgamemanagers"))) return false;
                proof.buildEvidence = $"StandaloneWindows64 {summary.guid} {Path.GetFileName(exe)} {summary.totalSize} bytes";
                return true;
            }
            catch (Exception error) { proof.buildEvidence += $"，核验失败 {error.Message}"; }
#endif
            return false;
        }

        // Full/V2 replace the entire file inside tests. VisualProofWriter only appends a
        // missing EXP-06 in RunFinished, so a complete V2.2 report is stable in either order.
        public sealed class ProofRun : ITestRunCallback
        {
            private static readonly Dictionary<(string commit, string execution), string> pending = new();
            private static string lastReport;
            private static readonly HashSet<string> issues = new HashSet<string>();
            private static readonly HashSet<string> failedIds = new HashSet<string>();

            public void RunStarted(ITest testsToRun)
            {
                pending.Clear();
                issues.Clear();
                failedIds.Clear();
                lastReport = File.Exists(Report) ? File.ReadAllText(Report) : null;
            }

            public void TestStarted(ITest test) { }
            public void TestFinished(ITestResult result) => ObserveWriter();

            internal static void Stage(string commit, string execution, string json)
            {
                if (!pending.TryAdd((commit, execution), json)) issues.Add("同次运行重复采集 V2.2 证明");
            }

            private static void ObserveWriter()
            {
                if (!File.Exists(Report)) return;
                var json = File.ReadAllText(Report);
                if (json == lastReport) return;
                lastReport = json;
                try
                {
                    var legacy = JsonUtility.FromJson<LegacyReport>(json);
                    var run = NewProof();
                    Debug.Log($"旧写入 commit={legacy.commitSha} execution={legacy.executionId} " +
                        $"flows={string.Join(",", legacy.flows.Select(f => f.id))} ok={legacy.ok}");
                    if (legacy.commitSha != run.commitSha || legacy.executionId != run.executionId || legacy.target != run.target)
                    {
                        issues.Add("旧写入与当前提交、执行或目标不一致，已拒绝合并");
                        return;
                    }
                    // Legacy IDs describe different checks. Retain their failures, never
                    // substitute their heterogeneous readings for missing V2.2 observations.
                    foreach (string issue in legacy.blockingIssues) issues.Add(issue);
                    if (!legacy.ok || !legacy.bootOk || !legacy.buildOk) issues.Add("同次旧版运行证明未通过");
                    var seen = new HashSet<string>();
                    foreach (var flow in legacy.flows)
                    {
                        if (!seen.Add(flow.id)) issues.Add($"旧报告流程重复 {flow.id}");
                        if (!flow.ok) failedIds.Add(flow.id);
                    }
                }
                catch (Exception error)
                {
                    issues.Add($"旧报告无法解析 {error.Message}");
                }
            }

            public void RunFinished(ITestResult testResults)
            {
                if (pending.Count == 0) return;
                ObserveWriter();
                var run = NewProof();
                if (pending.Count != 1 || !pending.TryGetValue((run.commitSha, run.executionId), out var staged))
                    throw new InvalidDataException("V2.2 采集批次与运行标识不一致，拒绝发布");
                pending.Clear();
                var proof = JsonUtility.FromJson<Proof>(staged);
                TraceProof("反序列化", proof);
                if (proof.commitSha != run.commitSha || proof.executionId != run.executionId || proof.target != run.target)
                    throw new InvalidDataException("V2.2 采集后运行标识改变，拒绝发布");
                if (new[] { "HANSER_", "TASKFLOW_" }.Any(prefix =>
                    Conflicts(prefix + "CANDIDATE_COMMIT", proof.commitSha) ||
                    Conflicts(prefix + "EXECUTION_ID", proof.executionId) || Conflicts(prefix + "TARGET", proof.target)))
                    issues.Add("HANSER 与 TASKFLOW 运行标识冲突");
                if (testResults.FailCount > 0) issues.Add($"PlayMode 失败 {testResults.FailCount} 项");
                var flows = new SortedDictionary<string, Flow>(StringComparer.Ordinal);
                foreach (var flow in proof.flows)
                {
                    if (flows.ContainsKey(flow.id)) issues.Add($"V2.2 流程重复 {flow.id}");
                    else flows.Add(flow.id, flow);
                    if (!flow.ok || flow.before == null || flow.after == null || string.IsNullOrWhiteSpace(flow.evidence))
                        failedIds.Add(flow.id);
                }
                for (int i = 1; i <= 8; i++)
                    if (!flows.ContainsKey($"EXP-{i:00}")) issues.Add($"缺少 V2.2 EXP-{i:00}");
                if (!VerifiedContinuity(proof)) failedIds.Add("EXP-08");
                foreach (var id in failedIds)
                {
                    if (flows.TryGetValue(id, out var flow)) flow.ok = false;
                    issues.Add($"同次运行流程失败 {id}");
                }
                proof.flows = flows.Values.ToList();
                var exp = proof.playerExperience;
                if (!exp.pawnVisible || !exp.characterUprightVerified || !exp.cameraTurnVerified ||
                    !exp.hudCrisp || !File.Exists(exp.playerShotPath)) issues.Add("玩家视角或界面验证不完整");
                if (!proof.bootOk) issues.Add("生产场景启动未验证");
                proof.buildOk = VerifyBuild(proof);
                if (!proof.buildOk) issues.Add(proof.buildEvidence);
                proof.blockingIssues.AddRange(issues);
                proof.ok = proof.ok && proof.bootOk && proof.buildOk && proof.blockingIssues.Count == 0 && flows.Count == 8;
                proof.generatedAt = DateTime.UtcNow.ToString("o");
                string json = JsonUtility.ToJson(proof, true);
                string temp = Report + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, json);
                    if (File.Exists(Report)) File.Replace(temp, Report, null);
                    else File.Move(temp, Report);
                    var saved = File.ReadAllText(Report);
                    if (saved != json) throw new IOException("V2.2 报告落盘校验失败");
                    TraceProof("最终落盘", JsonUtility.FromJson<Proof>(saved));
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }

            private static bool Conflicts(string key, string actual) => Env(key) != "" && Env(key) != actual;
        }

        private GameRuntimeCoordinator _game;
        private string _directory;
        private Proof _proof;
        private List<string> Failures => _proof.blockingIssues;

        private IEnumerator OpenMenu()
        {
#if UNITY_EDITOR
            var scene = UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                RealisticAssetPaths.SceneAssetPath, new LoadSceneParameters(LoadSceneMode.Single));
            for (int i = 0; i < 120 && !scene.isLoaded; i++) yield return null;
#else
            yield return SceneManager.LoadSceneAsync(NeonDistrictBootstrap.TargetSceneName);
#endif
            yield return null;
            _game = GameRuntimeCoordinator.BootstrapForScene(_directory);
            yield return null;
        }

        private IEnumerator ContinueV21(ExperienceInputProbe input, V21SaveFixture fixture)
        {
            int firstIssue = Failures.Count;
            int slot = fixture.Save.SlotIndex;
            yield return OpenMenu();
            if (!Ready()) yield break;
            var game = _game;
            var ui = game.UiController;
            var store = game.Session.SaveStore;
            string primary = store.GetPrimaryPath(slot);
            if (!Focus(UiScreenState.MainMenu)) Failures.Add("V2.1 首次读取前主菜单未获得焦点");
            yield return input.Click(ui.MainMenu.GetLoadSlotButton(slot), "读取 V2.1 原档副本");
            var before = _proof.v21Before = Read();
            fixture.Check(game.Session, 0, "V2.1 首读", Failures);
            if (!Focus(UiScreenState.GameplayHud)) Failures.Add($"V2.1 首读后界面={before.screen}");

            int shots = game.WeaponCombat.ShotsFiredCount;
            yield return FireOnce(Mouse.current, new MouseState());
            var progress = Read();
            if (game.WeaponCombat.ShotsFiredCount != shots + 1 || progress.ammo != before.ammo - 1)
                Failures.Add($"V2.1 续玩开火={game.WeaponCombat.ShotsFiredCount - shots} 余弹={before.ammo}->{progress.ammo}");
            yield return input.Tap(Key.Escape);
            if (!Focus(UiScreenState.PauseMenu) || !fixture.MatchesOriginal(primary))
                Failures.Add("V2.1 暂停菜单未获得焦点或保存前副本已被改写");
            yield return input.Click(ui.PauseMenu.GetSaveSlotButton(slot), "保存 V2.1 续玩进度");
            var health = store.InspectSlotHealth(slot);
            if (!health.PrimaryHealthy || !health.BackupHealthy || fixture.MatchesOriginal(primary) ||
                !fixture.MatchesOriginal(store.GetBackupPath(slot)))
                Failures.Add($"V2.1 保存或原档轮换失败 主档={health.PrimaryHealthy} 备份={health.BackupHealthy}");

            yield return OpenMenu();
            if (!Ready()) yield break;
            if (ReferenceEquals(game, _game) || !Focus(UiScreenState.MainMenu)) Failures.Add("V2.1 重载前未创建新菜单会话");
            yield return input.Click(_game.UiController.MainMenu.GetLoadSlotButton(slot), "重载 V2.1 续玩进度");
            var after = _proof.v21After = Read();
            fixture.Check(_game.Session, 1, "V2.1 重载", Failures);
            if (!Focus(UiScreenState.GameplayHud) || after.ammo != progress.ammo ||
                _game.UiController.GameplayHud.CurrentSnapshot.MagazineAmmo != after.ammo)
                Failures.Add($"V2.1 重载界面={after.screen} 保存/重载余弹={progress.ammo}/{after.ammo}");
            _proof.v21Ok = Failures.Count == firstIssue;
        }

        private bool Ready()
        {
            if (_game && _game.IsInitialized && _game.SaveDirectory == _directory && _game.UiController &&
                _game.Bootstrap.PlayerRig && _game.Bootstrap.PlayerRig.FollowCamera &&
                SceneManager.GetActiveScene().path == RealisticAssetPaths.SceneAssetPath) return true;
            Failures.Add($"生产场景或隔离存档未就绪，场景={SceneManager.GetActiveScene().path} 协调器={_game}");
            return false;
        }

        private Reading Read()
        {
            var rig = _game.Bootstrap.PlayerRig;
            var session = _game.Session;
            return new Reading {
                frame = Time.frameCount, slot = session.ActiveSaveSlot, screen = _game.UiController.CurrentState.ToString(),
                health = session.Combat.Health, ammo = session.Combat.ActiveWeapon?.MagazineAmmo ?? -1,
                bank = session.Ledger.Bank, position = rig.transform.position,
                cameraForward = rig.FollowCamera.transform.forward, driving = _game.VehicleMount.IsMounted
            };
        }

        private void Record(string id, Reading before, bool ok, string evidence)
        {
            var flow = new Flow { id = id, before = before, after = Read(), ok = ok, evidence = evidence };
            _proof.flows.Add(flow);
            if (!ok) Failures.Add(JsonUtility.ToJson(flow));
        }

        private bool Focus(UiScreenState screen)
        {
            bool play = screen == UiScreenState.GameplayHud;
            var ui = _game.UiController;
            return ui.CurrentState == screen && !ui.IsAuditOverlayVisible && ui.IsGameplayInputEnabled == play &&
                ui.DesiredCursorLockMode == (play ? CursorLockMode.Locked : CursorLockMode.None) &&
                Cursor.visible != play && Time.timeScale == (play ? 1f : 0f);
        }

        private bool CheckSavedProgress(string phase, GameSaveSnapshot expected)
        {
            var session = _game.Session;
            var ledger = session.Ledger;
            var combat = session.Combat;
            var history = session.Contracts.History;
            var run = history.FirstOrDefault();
            var original = expected.ContractHistory.FirstOrDefault();
            var faction = expected.Factions.Find(f => f.FactionId == "underground_crew");
            session.Vehicles.TryGetVehicle(SportsCar, out var car);
            session.Factions.TryGetStanding("underground_crew", out var crew);
            var weapon = expected.Player.Weapons[0];
            bool ok = session.LastLoadStatus == SaveLoadStatus.LoadedPrimary &&
                ledger.Cash == expected.Accounts.Cash && ledger.Dirty == expected.Accounts.Dirty &&
                ledger.Escrow == expected.Accounts.Escrow && combat.Armor == expected.Player.Armor &&
                combat.ActiveWeapon?.WeaponId == weapon.WeaponId && combat.ActiveWeapon?.ReserveAmmo == weapon.ReserveAmmo &&
                car?.State == VehicleState.GarageParked && car.Durability == 67 &&
                faction != null && crew?.Reputation == faction.Reputation &&
                !session.Contracts.HasActiveContract && history.Count == 1 && original != null &&
                run != null && run.RunId == original.RunId && run.ContractId == Convoy && run.Stage == ContractStage.Aborted &&
                run.EscrowSettled && run.DepositForfeited == original.DepositForfeited && run.DepositRefunded == original.DepositRefunded;
            if (!ok) Failures.Add($"{phase} {session.LastLoadStatus} 现金/黑钱/托管={ledger.Cash}/{ledger.Dirty}/{ledger.Escrow} " +
                $"护甲={combat.Armor} 武器={combat.ActiveWeapon?.WeaponId}/{combat.ActiveWeapon?.ReserveAmmo} " +
                $"跑车={car?.State}/{car?.Durability} 声望={crew?.Reputation} 历史={history.Count} " +
                $"合约={run?.RunId}/{run?.ContractId}/{run?.Stage} 扣除/退回={run?.DepositForfeited}/{run?.DepositRefunded}");
            return ok;
        }

        [UnityTest]
        public IEnumerator ContinueDriveFightSaveAndReloadFromProductionMenu()
        {
            _proof = NewProof();
            string root = Path.Combine(Path.GetTempPath(), "nd_v22_" + Guid.NewGuid().ToString("N"));
            _directory = Path.Combine(root, "current");
            var continuity = new Flow { id = "EXP-08" };
            var previous = Time.captureDeltaTime;
            using var input = new ExperienceInputProbe(Failures);
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                var seed = GameDomainSession.CreateFromCatalogFile(
                    Path.Combine(Application.streamingAssetsPath, "Config", "game_catalog.json"), _directory);
                var store = seed.SaveStore;
                // This seed exercises the current writer only. A version label cannot establish provenance.
                if (!seed.Vehicles.RegisterOwnedVehicle(SportsCar, VehicleState.GarageParked, 67).Ok ||
                    !seed.Contracts.AcceptContract(Convoy, AccountType.Cash, "seed-accept").Ok ||
                    !seed.Contracts.AbortOrFailContract(Convoy, "撤销", "seed-abort").Ok)
                    Failures.Add("同版存档准备失败，未能登记跑车或生成已结算的合约历史");
                var snapshot = seed.CaptureSnapshot(1, "同版读写回归");
                snapshot.Player.Health = 83;
                snapshot.Player.Armor = 34;
                snapshot.Player.Weapons[0].MagazineAmmo = 19;
                var write = store.SaveSlot(1, snapshot);
                var second = seed.SaveToSlot(2);
                if (!write.Ok || !second.Ok) Failures.Add($"同版存档写入失败 {write.ErrorMessage} {second.ErrorMessage}");
                yield return OpenMenu();
                _proof.bootScene = SceneManager.GetActiveScene().path;
                _proof.bootOk = Ready();
                if (_proof.bootOk && write.Ok)
                {
                    var original = File.ReadAllBytes(write.PrimaryPath);
                    var menu = Read();
                    var ui = _game.UiController;
                    bool initial = Focus(UiScreenState.MainMenu) && !_game.F9Panel.IsVisible;
                    _proof.bootOk = initial && _game.Session != null;
                    yield return input.Click(ui.MainMenu.GetLoadSlotButton(1), "读取同版存档");
                    yield return null;
                    var spawn = Read();
                    bool loaded = CheckSavedProgress("首次读档", snapshot) && spawn.bank == snapshot.Accounts.Bank &&
                        !_game.Session.Vehicles.IsOwned(Sedan);
                    var hud = ui.GameplayHud;
                    var hints = hud.OnboardingPanelRoot.GetComponentsInChildren<Text>();
                    string guide = string.Join(" ", hints.Select(t => t.text));
                    var experience = _proof.playerExperience;
                    experience.hudCrisp = ui.RootCanvas.pixelPerfect && hints.Any(t =>
                        t.font && t.font.dynamic && t.font.HasCharacter('车') && t.fontSize >= 14 && t.text.Contains("车"));
                    Record("EXP-01", menu, initial && Focus(UiScreenState.GameplayHud) && spawn.slot == 1 &&
                        spawn.health == 83 && spawn.ammo == 19 && guide.Contains("WASD") && guide.Contains("车库"),
                        $"主菜单读档，出生引导={guide}");

                    var game = _game;
                    var player = game.Bootstrap.PlayerRig;
                    var camera = player.FollowCamera;
                    var model = player.CharacterVisualRoot.Find("SwatOperator_Model");
                    var planes = GeometryUtility.CalculateFrustumPlanes(camera);
                    bool Visible(GameObject root) => root && root.GetComponentsInChildren<Renderer>().Any(r =>
                        r.enabled && r.bounds.size.sqrMagnitude > 0.01f && GeometryUtility.TestPlanesAABB(planes, r.bounds));
                    experience.pawnVisible = model && Visible(model.gameObject);
                    var bounds = model ? NeonDistrictWorldBuilder.ComputeCombinedBounds(model.gameObject) : default;
                    var animator = model ? model.GetComponentInChildren<Animator>() : null;
                    Transform Bone(HumanBodyBones id) => animator && animator.isHuman ? animator.GetBoneTransform(id) : null;
                    var head = Bone(HumanBodyBones.Head);
                    var foot = Bone(HumanBodyBones.LeftFoot);
                    experience.characterUprightVerified = head && foot && head.position.y > foot.position.y + 1f &&
                        bounds.size.y > Mathf.Max(bounds.size.x, bounds.size.z) && Mathf.Abs(bounds.min.y - player.GroundWorldY) < 0.3f;
                    bool traffic = game.TrafficManager.Agents.Any(a => Visible(a.Root));
                    int anchors = game.Bootstrap.WorldResult.DistrictAnchors.Count;
                    bool captured = Capture(Shot);
                    yield return input.Look(180f);
                    float turn = Vector3.Angle(spawn.cameraForward, camera.transform.forward);
                    for (int i = 0; i < 12; i++) yield return null;
                    float settled = Vector3.Angle(spawn.cameraForward, camera.transform.forward);
                    experience.cameraTurnVerified = turn > 8f && settled > turn && settled < 34f;
                    Record("EXP-03", spawn, experience.cameraTurnVerified, $"鼠标环视 {turn:F1}° -> {settled:F1}°");
                    Record("EXP-06", spawn, captured && traffic && anchors >= 4 && experience.pawnVisible,
                        $"{Shot} 地标={anchors} 可见车流={traffic} 人物={experience.pawnVisible}");
                    yield return input.Look(-180f);
                    yield return input.Tap(Key.G);
                    yield return input.Click(game.GaragePanel.GetPurchaseButton(Sedan), "购车");
                    yield return input.Click(game.GaragePanel.GetDeployButton(Sedan), "出库");
                    yield return input.Tap(Key.Escape);
                    game.VehicleSpawner.TryGetSpawnedVehicle(Sedan, out var car);
                    var start = Read();
                    yield return input.KeyDown(Key.W);
                    for (int i = 0; i < 90 && player.transform.position.z < start.position.z + 1.1f; i++) yield return null;
                    yield return input.Release();
                    yield return null;
                    var approach = Read();
                    Record("EXP-02", start, experience.characterUprightVerified && approach.position.z > start.position.z + 0.7f &&
                        player.TryGetWeaponMount(out var hand) && hand.IsChildOf(model),
                        $"W 接近车辆，包围盒={bounds}，直立={experience.characterUprightVerified}");
                    bool prompt = hud.DisplayedContextPrompt.Contains("驾驶");
                    yield return input.Tap(Key.E);
                    var mount = game.VehicleMount;
                    if (car && mount.CurrentVehicle == car)
                    {
                        var driveStart = car.transform.position;
                        var cameraStart = camera.transform.position;
                        bool drivingShot = false;
                        string sample = "未采集";
                        void SampleDrive()
                        {
                            if (!drivingShot && hud.DrivingPanelRoot.activeInHierarchy)
                                drivingShot = CaptureDrive(car, driveStart, cameraStart, out sample);
                        }
                        yield return input.KeyDown(Key.W);
                        for (int i = 0; i < 34; i++)
                        {
                            yield return null;
                            // Sample the preceding LateUpdate without extending the throttle or turn.
                            if (i == 24 || i == 33) SampleDrive();
                        }
                        float speed = car.DisplaySpeedKph;
                        float yaw = car.transform.eulerAngles.y;
                        yield return input.KeyDown(Key.D);
                        for (int i = 0; i < 10; i++) yield return null;
                        float steering = Mathf.DeltaAngle(yaw, car.transform.eulerAngles.y);
                        SampleDrive();
                        if (!drivingShot) Failures.Add($"{DrivingShot} 未获得可辨识的驾驶画面 {sample}");
                        bool dashboard = hud.DrivingPanelRoot.activeInHierarchy && drivingShot;
                        yield return input.KeyDown(Key.Space);
                        for (int i = 0; i < 45; i++) yield return null;
                        yield return input.Release();
                        float stopped = car.DisplaySpeedKph;

                        // Simulate a disk change after the pause menu has shown a healthy slot.
                        yield return input.Tap(Key.Escape);
                        File.WriteAllText(store.GetPrimaryPath(2), "{}");
                        yield return input.Click(ui.PauseMenu.GetLoadSlotButton(2), "读取已损坏槽位");
                        if (game.Session.LastLoadStatus != SaveLoadStatus.CorruptedNoBackup ||
                            game.Session.ActiveSaveSlot != 1 || mount.CurrentVehicle != car || !Focus(UiScreenState.PauseMenu))
                            Failures.Add($"拒绝读档后驾驶状态异常 {game.Session.LastLoadStatus} {mount.ActiveInputOwner}");
                        yield return input.Click(ui.PauseMenu.ResumeButton, "恢复驾驶");
                        yield return input.Tap(Key.E);
                        Record("EXP-05", approach, prompt && dashboard && speed > 1f && steering > 3f &&
                            stopped < 1f && !mount.IsMounted && player.enabled && !hud.DrivingPanelRoot.activeSelf,
                            $"E 上车，W {speed:F1} km/h，D {steering:F1}°，手刹 {stopped:F1} km/h，E 下车，{DrivingShot} {sample}");
                    }
                    else Record("EXP-05", approach, false, $"上车失败 {mount.LastRejectionReason}，车辆={car}");

                    yield return AimAndFire(input);
                    var progress = Read();
                    bool unchanged = File.ReadAllBytes(write.PrimaryPath).SequenceEqual(original);
                    yield return input.Tap(Key.Escape);
                    bool paused = Focus(UiScreenState.PauseMenu);
                    yield return input.Click(ui.PauseMenu.GetSaveSlotButton(1), "保存续玩进度");
                    var health = store.InspectSlotHealth(1);
                    Record("EXP-07", progress, experience.hudCrisp && paused && health.PrimaryHealthy &&
                        health.BackupHealthy && File.ReadAllBytes(write.BackupPath).SequenceEqual(original),
                        $"中文引导={experience.hudCrisp} 暂停={paused} 主档={health.PrimaryHealthy} 备份={health.BackupHealthy}");

                    yield return OpenMenu();
                    if (Ready())
                    {
                        yield return input.Click(_game.UiController.MainMenu.GetLoadSlotButton(1), "重进场景后读档");
                        var restored = Read();
                        bool resumed = CheckSavedProgress("续玩重载", snapshot);
                        continuity.before = spawn;
                        continuity.after = restored;
                        _proof.sameVersionOk = loaded && resumed && unchanged && !ReferenceEquals(game, _game) && Focus(UiScreenState.GameplayHud) &&
                            _game.Session.LastLoadStatus == SaveLoadStatus.LoadedPrimary && restored.slot == 1 &&
                            restored.bank == progress.bank && restored.bank < spawn.bank && _game.Session.Vehicles.IsOwned(Sedan) &&
                            restored.health == progress.health && restored.ammo == progress.ammo && restored.ammo == spawn.ammo - 1 &&
                            _game.UiController.GameplayHud.CurrentSnapshot.MagazineAmmo == restored.ammo;
                        continuity.evidence = $"同版回归={_proof.sameVersionOk} 首次读取={loaded} 重载={resumed} " +
                            $"原档未改={unchanged} 预期银行={progress.bank} 生命={progress.health} 弹药={progress.ammo}";
                    }
                }
                if (!_proof.sameVersionOk) Failures.Add("同版续玩失败 " + JsonUtility.ToJson(continuity));
                _directory = Path.Combine(root, "v21");
                V21SaveFixture historical = null;
                try { historical = V21SaveFixture.Stage(_directory, _proof.commitSha, out _proof.v21Source); }
                catch (Exception error)
                {
                    _proof.v21Source = "V2.1 采集验证失败 " + error.Message;
                    Failures.Add(_proof.v21Source);
                }
                if (historical != null) yield return ContinueV21(input, historical);
                continuity.evidence += $" V2.1 菜单读档、开火、保存、重进场景读档={_proof.v21Ok} {_proof.v21Source}";
                continuity.ok = VerifiedContinuity(_proof);
                _proof.flows.Add(continuity);
                _proof.ok = continuity.ok && Failures.Count == 0 && _proof.flows.Count == 8;
                if (historical == null && Failures.Count == 0)
                {
                    Failures.Add(_proof.v21Source);
                    Assert.Inconclusive(_proof.v21Source);
                }
                if (!continuity.ok) Failures.Add(JsonUtility.ToJson(continuity));
                Assert.IsEmpty(Failures, string.Join("\n", Failures));
            }
            finally
            {
                Time.captureDeltaTime = previous;
                TraceProof("采集", _proof);
                if (!string.IsNullOrWhiteSpace(_proof.commitSha) && !string.IsNullOrWhiteSpace(_proof.executionId))
                {
                    Directory.CreateDirectory("visual-qa");
                    ProofRun.Stage(_proof.commitSha, _proof.executionId, JsonUtility.ToJson(_proof));
                }
                else Debug.LogWarning("V2.2 缺少成对的提交和执行标识，无法发布运行证明");
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private IEnumerator FireOnce(Mouse mouse, MouseState state)
        {
            InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left));
            yield return null;
            if (!mouse.leftButton.wasPressedThisFrame) Failures.Add("左键开火事件未到达");
            InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left, false));
            yield return null;
        }

        private IEnumerator AimAndFire(ExperienceInputProbe input)
        {
            yield return input.Tap(Key.Digit1);
            var before = Read();
            var combat = _game.WeaponCombat;
            var mouse = Mouse.current;
            var aim = new MouseState().WithButton(MouseButton.Right);
            InputSystem.QueueStateEvent(mouse, aim);
            yield return null;
            if (!mouse.rightButton.wasPressedThisFrame) Failures.Add("右键瞄准事件未到达");
            for (int i = 0; i < 15; i++) yield return null;
            var camera = _game.Bootstrap.PlayerRig.FollowCamera.transform;
            var target = new GameObject("V22CombatTarget", typeof(BoxCollider));
            try
            {
                target.transform.position = camera.position + camera.forward * 4.5f;
                var actor = target.AddComponent<CombatTargetActor>();
                actor.Initialize("continuity", "Hostile", 100);
                Physics.SyncTransforms();
                int shots = combat.ShotsFiredCount;
                int hits = combat.HitsLandedCount;
                yield return FireOnce(mouse, aim);
                var feedback = _game.UiController.GameplayHud.DisplayedAttackFeedback;
                bool captured = Capture("visual-qa/v22_combat.png");
                Record("EXP-04", before, captured && combat.IsAiming && combat.ShotsFiredCount == shots + 1 &&
                    combat.HitsLandedCount == hits + 1 && actor.Health == 100 - combat.ActiveWeapon.Damage &&
                    combat.ActiveWeapon.MagazineAmmo == before.ammo - 1 && feedback == "命中",
                    $"瞄准={combat.IsAiming} 射击={combat.ShotsFiredCount - shots} 目标生命={actor.Health} 反馈={feedback}");
            }
            finally
            {
                InputSystem.QueueStateEvent(mouse, new MouseState());
                UnityEngine.Object.Destroy(target);
            }
            yield return null;
        }

        private bool CaptureDrive(RealisticVehicleController car, Vector3 start, Vector3 cameraStart, out string sample)
        {
            var mount = _game.VehicleMount;
            var rig = _game.Bootstrap.PlayerRig;
            var camera = rig.FollowCamera;
            sample = $"帧={Time.frameCount} 缺少跟随相机、车辆或车身碰撞体";
            if (!camera || !car || !car.TryGetComponent<BoxCollider>(out var body)) return false;
            var eye = camera.transform;
            var center = body.bounds.center;
            var viewport = camera.WorldToViewportPoint(center);
            float moved = Vector3.Distance(start, car.transform.position);
            sample = $"帧={Time.frameCount} 归属={mount.ActiveInputOwner} 位移={moved:F2} 车={center} " +
                $"镜头={eye.position} 朝向={eye.forward} 投影={viewport}";
            if (!mount.TryGetDrivenVehicle(out var driven) || driven != car || !camera.isActiveAndEnabled ||
                moved < 0.1f || car.DisplaySpeedKph <= 1f || Vector3.Distance(rig.transform.position, car.transform.position) > 0.3f ||
                Vector3.Distance(eye.position, cameraStart) < 0.1f || Vector3.Dot(eye.forward, car.transform.forward) < 0.85f ||
                viewport.z < 3f || viewport.x < 0.2f || viewport.x > 0.8f || viewport.y < 0.15f || viewport.y > 0.8f ||
                !Physics.Linecast(eye.position, center, out var hit, camera.cullingMask, QueryTriggerInteraction.Ignore) ||
                !hit.transform.IsChildOf(car.transform)) return false;

            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            var meshes = car.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && !r.forceRenderingOff &&
                (camera.cullingMask & (1 << r.gameObject.layer)) != 0 && r.bounds.size.sqrMagnitude > 1f &&
                GeometryUtility.TestPlanesAABB(planes, r.bounds)).ToArray();
            if (meshes.Length == 0) return false;
            int carEdges = 0, streetEdges = 0;
            bool saved = Capture(DrivingShot, (pixels, width, height) =>
            {
                var p = camera.WorldToViewportPoint(center);
                if (p.x < 0.1f || p.x > 0.9f || p.y < 0.1f || p.y > 0.9f) return false;
                // Inspect the vehicle silhouette and street on either side, away from HUD corners.
                int Edges(float x, float y)
                {
                    int count = 0;
                    for (int row = -48; row < 48; row += 3)
                    for (int col = -72; col < 72; col += 3)
                    {
                        int i = ((int)(y * height) + row) * width + (int)(x * width) + col;
                        float luma = ((Color)pixels[i]).grayscale;
                        if (Mathf.Abs(luma - ((Color)pixels[i + 3]).grayscale) > 0.05f ||
                            Mathf.Abs(luma - ((Color)pixels[i + 3 * width]).grayscale) > 0.05f) count++;
                    }
                    return count;
                }
                carEdges = Edges(p.x, p.y);
                streetEdges = Edges(0.21f, 0.5f) + Edges(0.79f, 0.5f);
                return meshes.Any(r => r.isVisible) && carEdges > 30 && streetEdges > 60;
            });
            sample += $" 车身/街景边缘={carEdges}/{streetEdges} 保存={saved}";
            Debug.Log(sample);
            return saved;
        }

        private bool Capture(string path, Func<Color32[], int, int, bool> validate = null)
        {
            var camera = _game.Bootstrap.PlayerRig.FollowCamera;
            var canvas = _game.UiController.RootCanvas;
            var previousMode = canvas.renderMode;
            var previousCamera = canvas.worldCamera;
            float distance = canvas.planeDistance;
            var previousTarget = camera.targetTexture;
            var active = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(1280, 720, 24);
            var texture = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = rt;
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = camera;
                canvas.planeDistance = camera.nearClipPlane + 0.05f;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = rt;
                texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                texture.Apply();
                var pixels = texture.GetPixels32();
                int different = 0;
                for (int i = 0; i < pixels.Length; i += 16)
                    if (Mathf.Abs(((Color)pixels[i]).grayscale - ((Color)pixels[0]).grayscale) > 0.05f) different++;
                if (different < pixels.Length / 320) throw new InvalidDataException("截图缺少可辨识画面");
                if (validate != null && !validate(pixels, rt.width, rt.height)) return false;
                Directory.CreateDirectory("visual-qa");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return true;
            }
            catch (Exception error)
            {
                Failures.Add($"{path} 截图失败 {error.Message}");
                return false;
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = active;
                canvas.planeDistance = distance;
                canvas.worldCamera = previousCamera;
                canvas.renderMode = previousMode;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.Destroy(texture);
            }
        }
    }
}
