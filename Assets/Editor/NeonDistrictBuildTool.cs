using System;
using System.Collections.Generic;
using System.IO;
using NeonDistrict.World;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using static NeonDistrict.World.RealisticAssetPaths;

namespace NeonDistrict.Editor
{
    public static class NeonDistrictBuildTool
    {
        public const string DefaultOutputExePath = "Build/Windows/Game.exe";

        [MenuItem("NeonDistrict/Build Windows x64 Standalone")]
        public static void BuildWindows64()
        {
            string outputPath = ResolveOutputPathFromArgs();
            BuildWindows64WithReport(outputPath);
        }

        public static BuildReport BuildWindows64WithReport(string outputExePath = null)
        {
            var options = CreateBuildOptions(outputExePath);
            string resolvedOutput = options.locationPathName;

            // Baking replaces saved clip references even when the source mount is incomplete.
            ValidateAnimationSources(File.Exists);
            var catalog = RealisticAssetCatalogBaker.BakeCatalog();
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

            // Ensure entry scene exists without changing EditorBuildSettings.
            if (!File.Exists(RealisticAssetPaths.SceneAssetPath))
            {
                Debug.LogWarning($"[NeonDistrictBuildTool] {RealisticAssetPaths.SceneAssetPath} not found; baking scene first.");
                RealisticAssetCatalogBaker.BakeCatalogAndScene();
            }

            if (!File.Exists(RealisticAssetPaths.SceneAssetPath))
            {
                throw new FileNotFoundException($"[NeonDistrictBuildTool] Required entry scene missing: {RealisticAssetPaths.SceneAssetPath}");
            }

            string outputDir = Path.GetDirectoryName(resolvedOutput);
            if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            Debug.Log($"[NeonDistrictBuildTool] Starting StandaloneWindows64 build -> {resolvedOutput} (scene={RealisticAssetPaths.SceneAssetPath})");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log(
                $"[NeonDistrictBuildTool] Build finished: result={summary.result}, errors={summary.totalErrors}, warnings={summary.totalWarnings}, size={summary.totalSize} bytes, output={summary.outputPath}");

            if (summary.result != BuildResult.Succeeded)
            {
                throw new InvalidOperationException(
                    $"[NeonDistrictBuildTool] StandaloneWindows64 build failed: result={summary.result}, errors={summary.totalErrors}");
            }

            return report;
        }

        private static void ValidateAnimationSources(Func<string, bool> exists)
        {
            // UAL1 is required for pistol and driving clips and covers several locomotion clips.
            var missing = new List<string>();
            if (!exists(Ual1Library)) missing.Add(Ual1Library);
            if (!exists(ClipRifleAimIdle)) missing.Add(ClipRifleAimIdle);
            if (!exists(ClipRun) && !exists(ClipRunFallback))
                missing.Add($"{ClipRun} or {ClipRunFallback}");
            if (!exists(ClipRifleFire) && !exists(ClipRifleFireFallback))
                missing.Add($"{ClipRifleFire} or {ClipRifleFireFallback}");
            if (missing.Count > 0)
                throw new FileNotFoundException("Missing district animation sources:\n" + string.Join("\n", missing));
        }

        private static BuildPlayerOptions CreateBuildOptions(string path)
        {
            return new BuildPlayerOptions
            {
                scenes = new[] { RealisticAssetPaths.SceneAssetPath },
                locationPathName = NormalizeOutputExePath(path),
                target = BuildTarget.StandaloneWindows64,
                options = HasFlag("-developmentBuild") ? BuildOptions.Development : BuildOptions.None
            };
        }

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

            return DefaultOutputExePath;
        }

        private static string NormalizeOutputExePath(string rawPath)
        {
            string path = string.IsNullOrWhiteSpace(rawPath) ? DefaultOutputExePath : rawPath.Trim();
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                path = Path.Combine(path, Path.GetFileName(DefaultOutputExePath));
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
