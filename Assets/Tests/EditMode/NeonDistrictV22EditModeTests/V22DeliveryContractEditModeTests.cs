using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build.Reporting;
using static NeonDistrict.World.RealisticAssetPaths;

namespace NeonDistrict.Tests.EditMode
{
    public class V22DeliveryContractEditModeTests
    {
        [Test]
        public void AnimationPreflightReportsMissingSourcesAndAcceptsFallbacks()
        {
            var tool = Type.GetType("NeonDistrict.Editor.NeonDistrictBuildTool, NeonDistrict.Editor", true);
            var method = tool.GetMethod("ValidateAnimationSources", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(method);
            var validate = (Action<Func<string, bool>>)method.CreateDelegate(typeof(Action<Func<string, bool>>));
            var sources = new HashSet<string>();
            var error = Assert.Throws<FileNotFoundException>(() => validate(sources.Contains));
            foreach (var path in new[] { Ual1Library, ClipRifleAimIdle, ClipRun, ClipRunFallback, ClipRifleFire, ClipRifleFireFallback })
                StringAssert.Contains(path, error.Message);

            sources.UnionWith(new[] { Ual1Library, ClipRifleAimIdle, ClipRunFallback, ClipRifleFireFallback });
            Assert.DoesNotThrow(() => validate(sources.Contains));
        }

        [Test]
        public void WindowsEntryBuildsDistrictAtRequestedExecutable()
        {
            var tool = Type.GetType("NeonDistrict.Editor.NeonDistrictBuildTool, NeonDistrict.Editor", true);
            Assert.AreEqual(typeof(void), tool.GetMethod("BuildWindows64", Type.EmptyTypes)?.ReturnType);
            var report = tool.GetMethod("BuildWindows64WithReport", new[] { typeof(string) });
            Assert.AreEqual(typeof(BuildReport), report?.ReturnType);
            Assert.IsTrue(report.GetParameters()[0].IsOptional);
            var factory = tool.GetMethod("CreateBuildOptions", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(factory);
            var defaults = (BuildPlayerOptions)factory.Invoke(null, new object[] { null });
            Assert.AreEqual("Build/Windows/Game.exe", defaults.locationPathName);
            var directory = (BuildPlayerOptions)factory.Invoke(null, new object[] { @"Build\Custom" });
            Assert.AreEqual("Build/Custom/Game.exe", directory.locationPathName);
            var options = (BuildPlayerOptions)factory.Invoke(null, new object[] { @"Build\Windows\Game.exe" });
            Assert.AreEqual(BuildTarget.StandaloneWindows64, options.target);
            Assert.AreEqual("Build/Windows/Game.exe", options.locationPathName);
            CollectionAssert.AreEqual(new[] { RealisticAssetPaths.SceneAssetPath }, options.scenes);
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(options.scenes[0]));
        }
    }
}
