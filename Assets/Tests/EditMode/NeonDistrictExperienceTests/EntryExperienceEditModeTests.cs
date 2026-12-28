using System;
using System.IO;
using System.Linq;
using NeonDistrict.Editor;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace NeonDistrict.Tests.Experience
{
    public class EntryExperienceEditModeTests
    {
        [Test]
        public void MissingHandDoesNotCreateAnArtificialMount()
        {
            var player = new GameObject("TestPlayer");
            try
            {
                var rig = player.AddComponent<ThirdPersonPlayerRig>();
                Assert.IsFalse(rig.TryGetWeaponMount(out var mount));
                Assert.IsNull(mount);
                Assert.Zero(player.transform.childCount);
            }
            finally { UnityEngine.Object.DestroyImmediate(player); }
        }

        [Test]
        public void PersistentCatalogRejectsPopulationBeforeMutatingTemplates()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>(RealisticAssetPaths.CatalogAssetPath);
            Assert.IsNotNull(catalog);
            var before = EditorJsonUtility.ToJson(catalog);
            Assert.Throws<InvalidOperationException>(catalog.PopulateFromEditorAssets);
            Assert.Throws<InvalidOperationException>(catalog.PopulateShaderTemplatesInEditor);
            Assert.AreEqual(before, EditorJsonUtility.ToJson(catalog));
        }

        [Test]
        public void BakeEntrypointsProtectCatalogSceneAndMetadata()
        {
            const string catalog = RealisticAssetPaths.CatalogAssetPath;
            const string scene = RealisticAssetPaths.SceneAssetPath;
            var paths = new[] { catalog, scene, NeonDistrictVisualSetup.ProfilePath,
                "Assets/Settings/NeonDistrictDuskSkybox.mat", "Assets/Settings/NeonDistrictRainSkybox.mat" }
                .SelectMany(path => new[] { path, path + ".meta" }).ToArray();
            string Read(string path) => File.Exists(path) ? File.ReadAllText(path) : null;
            var before = paths.Select(Read).ToArray();
            var original = AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>(catalog);
            bool incomplete = !original || !original.IsPopulated || !original.HasAllAnimationClips ||
                !original.HasCompleteBakedTemplates || !File.Exists(scene) ||
                !File.ReadLines(scene).Any(line => line.StartsWith("  bakedWorld: {fileID: ") && !line.EndsWith(" 0}"));

            foreach (TestDelegate bake in new TestDelegate[] {
                () => RealisticAssetCatalogBaker.BakeCatalog(), RealisticAssetCatalogBaker.BakeCatalogAndScene,
                RealisticAssetCatalogBaker.BakeCatalogBatch,
                () => new RealisticAssetCatalogBuildPreprocessor().OnPreprocessBuild(null) })
            {
                try
                {
                    bake();
                    Assert.IsFalse(incomplete, "An incomplete district was accepted for build.");
                }
                catch (BuildFailedException error)
                {
                    StringAssert.Contains(catalog, error.Message);
                    StringAssert.Contains(scene, error.Message);
                    StringAssert.Contains("写入授权", error.Message);
                }
                finally
                {
                    CollectionAssert.AreEqual(before, paths.Select(Read).ToArray());
                    Assert.AreSame(original, AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>(catalog));
                }
            }
        }
    }
}
