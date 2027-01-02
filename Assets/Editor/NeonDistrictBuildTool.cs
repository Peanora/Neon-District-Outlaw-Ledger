using System;
using System.IO;
using System.Linq;
using NeonDistrict.World;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NeonDistrict.Editor
{
    public static class NeonDistrictBuildTool
    {
        public const string BuildVersion = "V2.3";
        public const string DefaultOutputExePath = "E:/NeonDistrictBuild/NeonDistrict.exe";

        public static string GetV23ReceiptPath(string commitSha, string executionId) =>
            $"visual-qa/v23-windows-{Hash128.Compute(commitSha + "/" + executionId)}.json";

        // Keep V2.2 receipt compatibility while emitting the V2.3 build receipt.
        [Serializable]
        private sealed class WindowsReceipt
        {
            public string version = BuildVersion;
            public string commitSha, executionId, target, guid, generatedAt;
            public string scene = RealisticAssetPaths.SceneAssetPath;
            public string platform, outputPath, result, failure;
            public int totalErrors;
            public ulong totalSize;
            public long exeBytes, playerDllBytes, globalGameManagersBytes;
            public bool catalogPopulated, catalogAllAnimationClips, catalogCompleteBakedTemplates, artifactsVerified;

            public static WindowsReceipt ForCurrentRun()
            {
                string Env(string key) => Environment.GetEnvironmentVariable(key)?.Trim() ?? "";
                var receipt = new WindowsReceipt {
                    commitSha = Env("HANSER_CANDIDATE_COMMIT"), executionId = Env("HANSER_EXECUTION_ID"),
                    target = Env("HANSER_TARGET")
                };
                if (receipt.commitSha == "" || receipt.executionId == "")
                {
                    receipt.commitSha = Env("TASKFLOW_CANDIDATE_COMMIT");
                    receipt.executionId = Env("TASKFLOW_EXECUTION_ID");
                }
                if (receipt.target == "") receipt.target = Env("TASKFLOW_TARGET");
                if (receipt.target == "") receipt.target = receipt.scene;
                return receipt;
            }

            public void Save()
            {
                generatedAt = DateTime.UtcNow.ToString("o");
                Directory.CreateDirectory("visual-qa");
                string json = JsonUtility.ToJson(this, true);
                if (commitSha == "" || executionId == "")
                {
                    const string latestPath = "visual-qa/v23-windows-latest.json";
                    File.WriteAllText(latestPath, json);
                    Debug.Log($"[NeonDistrictBuildTool] version={version} receipt={latestPath} guid={guid} output={outputPath}");
                    return;
                }

                string hash = Hash128.Compute(commitSha + "/" + executionId).ToString();
                string v23Path = $"visual-qa/v23-windows-{hash}.json";
                string v22Path = $"visual-qa/v22-windows-{hash}.json";
                File.WriteAllText(v23Path, json);
                File.WriteAllText(v22Path, json);
                Debug.Log($"[NeonDistrictBuildTool] version={version} receipt={v23Path} guid={guid} output={outputPath} exe={exeBytes} dll={playerDllBytes} ggm={globalGameManagersBytes}");
            }
        }

        [MenuItem("NeonDistrict/Build Windows x64 Standalone")]
        public static void BuildWindows64()
        {
            string outputPath = ResolveOutputPathFromArgs();
            BuildWindows64WithReport(outputPath);
        }

        public static BuildReport BuildWindows64WithReport(string outputExePath = null)
        {
            if (string.IsNullOrWhiteSpace(outputExePath))
                outputExePath = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HANSER_UNITY_ISOLATED_PROJECT"))
                    ? DefaultOutputExePath : "Builds/Windows/NeonDistrict.exe";
            return BuildWindowsPlayer(outputExePath);
        }

        public static BuildReport BuildWindowsPlayer(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("OutputPathRequired");

            var receipt = WindowsReceipt.ForCurrentRun();
            receipt.outputPath = NormalizeOutputExePath(outputPath);
            Debug.Log($"[NeonDistrictBuildTool] Preflight commit={receipt.commitSha} execution={receipt.executionId} target={receipt.target} output={receipt.outputPath}");
            try
            {
                // Batch -executeMethod can run before the baker's first idle update.
                ResetTransientDirtyUntitledBatchScene();
                RealisticAssetCatalogBaker.PrepareIsolatedProject();
                var report = BuildAndVerifyWindowsPlayer(receipt);
                receipt.Save();
                return report;
            }
            catch (Exception error)
            {
                // Invalidate any provisional postprocess stamp. VerifyBuild requires a matching GUID.
                receipt.guid = "";
                receipt.failure = error.Message;
                try { receipt.Save(); }
                catch (Exception writeError) { Debug.LogWarning($"[NeonDistrictBuildTool] Receipt failed: {writeError.Message}"); }
                throw;
            }
        }

        private static BuildReport BuildAndVerifyWindowsPlayer(WindowsReceipt receipt)
        {
            var options = PrepareWindowsBuild(receipt.outputPath);
            receipt.catalogPopulated = true;
            receipt.catalogAllAnimationClips = true;
            receipt.catalogCompleteBakedTemplates = true;

            string outputDir = Path.GetDirectoryName(options.locationPathName);
            if (!string.IsNullOrEmpty(outputDir))
                Directory.CreateDirectory(outputDir);

            Debug.Log($"[NeonDistrictBuildTool] Starting StandaloneWindows64 {BuildVersion} build -> {options.locationPathName} (scene={options.scenes[0]})");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (!report) throw new InvalidOperationException("WindowsBuildReportMissing");
            BuildSummary summary = report.summary;
            receipt.platform = summary.platform.ToString();
            receipt.result = summary.result.ToString();
            receipt.totalErrors = summary.totalErrors;
            receipt.totalSize = summary.totalSize;
            receipt.outputPath = summary.outputPath;

            Debug.Log(
                $"[NeonDistrictBuildTool] Build finished: result={summary.result}, errors={summary.totalErrors}, warnings={summary.totalWarnings}, size={summary.totalSize} bytes, output={summary.outputPath}");

            if (summary.result != BuildResult.Succeeded || summary.totalErrors != 0 ||
                summary.platform != BuildTarget.StandaloneWindows64 ||
                (summary.options & BuildOptions.IncludeTestAssemblies) != 0)
            {
                throw new InvalidOperationException(
                    $"[NeonDistrictBuildTool] StandaloneWindows64 build failed: platform={summary.platform}, options={summary.options}, result={summary.result}, errors={summary.totalErrors}");
            }

            string exe = Path.GetFullPath(summary.outputPath);
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(exe, Path.GetFullPath(options.locationPathName), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unexpected Windows player output: {exe}");

            receipt.exeBytes = RequireArtifact(exe);
            receipt.playerDllBytes = RequireArtifact(Path.Combine(Path.GetDirectoryName(exe), "UnityPlayer.dll"));
            receipt.globalGameManagersBytes = RequireArtifact(Path.Combine(Path.ChangeExtension(exe, null) + "_Data", "globalgamemanagers"));
            receipt.artifactsVerified = true;
            receipt.guid = summary.guid.ToString();
            return report;
        }

        private static long RequireArtifact(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length == 0)
                throw new InvalidDataException($"Missing or empty Windows player artifact: {path}");
            return file.Length;
        }

        private static BuildPlayerOptions PrepareWindowsBuild(string outputPath)
        {
            if (string.IsNullOrWhiteSpace(outputPath))
                throw new ArgumentException("OutputPathRequired");

            const string scene = RealisticAssetPaths.SceneAssetPath;
            if (!File.Exists(scene) || !AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) || !HasSavedBakedWorld(scene))
                throw new InvalidOperationException("PlayableEntrySceneMissing");

            // Earlier batch EditMode UI tests can leave the untitled startup scene marked dirty after destroying temp canvases.
            ResetTransientDirtyUntitledBatchScene();

            // The baker validates the saved world and its dependencies without repairing assets.
            RealisticAssetCatalog catalog;
            try
            {
                catalog = RealisticAssetCatalogBaker.BakeCatalog();
            }
            catch (BuildFailedException error) when (!HasSavedBakedWorld(scene))
            {
                throw new InvalidOperationException("PlayableEntrySceneMissing", error);
            }
            bool isHollow = RealisticAssetCatalogBaker.IsCatalogFileHollowShell(RealisticAssetPaths.CatalogAssetPath);
            if (catalog == null ||
                isHollow ||
                !catalog.IsPopulated ||
                !catalog.HasCoreAnimationClips ||
                !catalog.HasAllAnimationClips ||
                !catalog.HasCompleteBakedTemplates)
            {
                throw new InvalidOperationException(
                    $"[NeonDistrictBuildTool] RealisticAssetCatalog.asset verification failed: null={catalog == null}, hollow={isHollow}, populated={catalog?.IsPopulated ?? false}, allClips={catalog?.HasAllAnimationClips ?? false}, templates={catalog?.HasCompleteBakedTemplates ?? false}.");
            }

            BuildOptions buildOptions = HasFlag("-developmentBuild") ? BuildOptions.Development : BuildOptions.None;

            // Specify scenes directly on BuildPlayerOptions; never mutate EditorBuildSettings.scenes or ProjectSettings/*
            return new BuildPlayerOptions
            {
                scenes = new[] { scene },
                locationPathName = NormalizeOutputExePath(outputPath),
                target = BuildTarget.StandaloneWindows64,
                options = buildOptions
            };
        }

        private static void ResetTransientDirtyUntitledBatchScene()
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.sceneCount != 1)
                return;

            Scene active = SceneManager.GetActiveScene();
            if (!active.IsValid() || !string.IsNullOrEmpty(active.path) || !active.isDirty)
                return;

            foreach (GameObject root in active.GetRootGameObjects())
            {
                if (root == null) continue;
                string name = root.name;
                if (name != "Main Camera" && name != "Directional Light" && name != "Global Volume")
                    return;
            }

            NewSceneSetup setup = active.rootCount == 0
                ? NewSceneSetup.EmptyScene
                : NewSceneSetup.DefaultGameObjects;
            EditorSceneManager.NewScene(setup, NewSceneMode.Single);
        }

        private static bool HasSavedBakedWorld(string scenePath) =>
            File.ReadLines(scenePath).Any(line =>
                line.StartsWith("  bakedWorld: {fileID: ", StringComparison.Ordinal) &&
                !line.EndsWith(" 0}", StringComparison.Ordinal));

        private static string ResolveOutputPathFromArgs()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "-buildOutput", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(args[i], "-outputPath", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(args[i], "-neonOutput", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        return args[i + 1];
                    }
                }
            }

            return null;
        }

        private static string NormalizeOutputExePath(string rawPath)
        {
            string path = rawPath.Trim();
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                path = Path.Combine(path, "NeonDistrict.exe");
            }
            return path.Replace('\\', '/');
        }

        private static bool HasFlag(string flag)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
