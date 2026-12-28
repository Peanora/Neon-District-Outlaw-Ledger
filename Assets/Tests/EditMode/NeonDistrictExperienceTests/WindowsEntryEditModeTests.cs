using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NeonDistrict.Editor;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace NeonDistrict.Tests.Experience
{
    public class WindowsEntryEditModeTests
    {
        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        public void ExplicitOutputIsRequiredBeforeAnyBuildWork(string path)
        {
            Func<string, BuildReport> build = NeonDistrictBuildTool.BuildWindowsPlayer;
            Assert.AreEqual("OutputPathRequired", Assert.Throws<ArgumentException>(() => build(path)).Message);
        }

        [Test]
        public void WindowsPreflightUsesOnlyTheVerifiedDistrictAndPreservesBuildSettings()
        {
            // Exercise the same preflight without starting BuildPipeline.BuildPlayer.
            var method = typeof(NeonDistrictBuildTool).GetMethod("PrepareWindowsBuild",
                BindingFlags.NonPublic | BindingFlags.Static);
            var prepare = (Func<string, BuildPlayerOptions>)method.CreateDelegate(typeof(Func<string, BuildPlayerOptions>));
            const string scene = RealisticAssetPaths.SceneAssetPath;
            string[] Settings() => EditorBuildSettings.scenes.Select(s => $"{s.enabled} {s.path}").ToArray();
            var before = Settings();
            try
            {
                if (!File.Exists(scene) || !AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) ||
                    !File.ReadLines(scene).Any(line => line.StartsWith("  bakedWorld: {fileID: ") && !line.EndsWith(" 0}")))
                {
                    var error = Assert.Throws<InvalidOperationException>(() => prepare("Builds/Windows"));
                    Assert.AreEqual("PlayableEntrySceneMissing", error.Message);
                }
                else
                {
                    var options = prepare("Builds/Windows");
                    Assert.AreEqual(BuildTarget.StandaloneWindows64, options.target);
                    CollectionAssert.AreEqual(new[] { scene }, options.scenes);
                    Assert.AreEqual("Builds/Windows/NeonDistrict.exe", options.locationPathName);
                }
            }
            finally
            {
                CollectionAssert.AreEqual(before, Settings());
            }
        }
    }
}
