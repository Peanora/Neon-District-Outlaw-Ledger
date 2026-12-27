using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using static NeonDistrict.World.NeonDistrictWorldBuilder;

namespace NeonDistrict.World.Tests
{
    public class BakedDistrictEditModeTests
    {
        [Test]
        public void SavedDistrictContainsCameraGradingWeatherAndStreetGeometry()
        {
            // Batch tests can run before the editor's first automatic bake update.
            var baker = System.Type.GetType("NeonDistrict.Editor.RealisticAssetCatalogBaker, NeonDistrict.Editor", true);
            var bake = baker.GetMethod("BakeCatalogAndScene", System.Type.EmptyTypes);
            Assert.IsNotNull(bake);
            var original = SceneManager.GetActiveScene();
            var setup = EditorSceneManager.GetSceneManagerSetup();
            var initial = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray();
            Debug.Log($"[District test] batch={Application.isBatchMode} scenes={initial.Length} active={original.name} path='{original.path}'");
            foreach (var current in initial)
            {
                var roots = current.isLoaded
                    ? string.Join(", ", current.GetRootGameObjects().Select(root => root.name))
                    : "<unloaded>";
                Debug.Log($"[District test] path='{current.path}' active={current == original} dirty={current.isDirty} roots=[{roots}]");
            }

            // A clean batch startup scene may contain Unity's default camera, lights and volume.
            foreach (var current in initial)
            {
                Assert.IsFalse(current.isDirty, $"Save changes in {current.name} before running the bake test.");
                if (!Application.isBatchMode && string.IsNullOrEmpty(current.path))
                    Assert.IsTrue(initial.Length == 1 && current.rootCount == 0,
                        "Save the untitled scene before running the bake test.");
            }
            var untitled = initial.Where(scene => string.IsNullOrEmpty(scene.path))
                .Select(scene => (active: scene == original, empty: scene.rootCount == 0)).ToArray();

            try
            {
                var scratch = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var unsaved = new GameObject("Unsaved test object");
                EditorSceneManager.MarkSceneDirty(scratch);
                var error = Assert.Throws<System.Reflection.TargetInvocationException>(() => bake.Invoke(null, null));
                Assert.IsInstanceOf<UnityEditor.Build.BuildFailedException>(error.InnerException);
                Assert.AreEqual(scratch, SceneManager.GetActiveScene());
                Assert.IsTrue(scratch.isDirty && unsaved && unsaved.scene == scratch);

                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                bake.Invoke(null, null);
                Assert.AreEqual(1, SceneManager.sceneCount);
                Assert.IsEmpty(SceneManager.GetActiveScene().path);
                Assert.AreEqual(0, SceneManager.GetActiveScene().rootCount);
                CheckSavedDistrict();
                Debug.Log("[District test] CheckSavedDistrict passed after baking from an empty scene.");

                // Repeat with the saved district already open and active.
                bake.Invoke(null, null);
                Assert.AreEqual(1, SceneManager.sceneCount);
                Assert.AreEqual(RealisticAssetPaths.SceneAssetPath, SceneManager.GetActiveScene().path);
                CheckSavedDistrict();
                Debug.Log("[District test] CheckSavedDistrict passed after rebaking the open district.");
            }
            finally
            {
                // RestoreSceneManagerSetup cannot reopen pathless startup scenes.
                var saved = setup.Where(entry => !string.IsNullOrEmpty(entry.path)).ToArray();
                bool hasLoaded = saved.Any(entry => entry.isLoaded);
                if (hasLoaded)
                {
                    if (!saved.Any(entry => entry.isActive))
                        saved.First(entry => entry.isLoaded).isActive = true;
                    EditorSceneManager.RestoreSceneManagerSetup(saved);
                }
                var active = SceneManager.GetActiveScene();
                foreach (var startup in untitled)
                {
                    var restored = EditorSceneManager.NewScene(
                        startup.empty ? NewSceneSetup.EmptyScene : NewSceneSetup.DefaultGameObjects,
                        hasLoaded ? NewSceneMode.Additive : NewSceneMode.Single);
                    hasLoaded = true;
                    if (startup.active) active = restored;
                }
                if (active.IsValid() && SceneManager.GetActiveScene() != active)
                    SceneManager.SetActiveScene(active);
            }
        }

        private static void CheckSavedDistrict()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>(RealisticAssetPaths.CatalogAssetPath);
            Assert.IsTrue(catalog && catalog.HasCompleteBakedTemplates && catalog.HasAllAnimationClips);
            Assert.AreEqual(14, catalog.CountLoadedAnimationClips());
            var scene = EditorSceneManager.OpenScene(RealisticAssetPaths.SceneAssetPath, OpenSceneMode.Single);
            var roots = scene.GetRootGameObjects();
            string names = $"{scene.path} roots={string.Join(", ", roots.Select(go => go.name))}";
            Assert.AreEqual(1, roots.Count(go => go.name == WorldRootName), names);
            Assert.AreEqual(1, roots.Count(go => go.CompareTag("MainCamera")), names);
            var world = roots.Single(go => go.name == WorldRootName);
            var camera = roots.Single(go => go.CompareTag("MainCamera")).GetComponent<Camera>();
            Assert.AreNotSame(world, camera.gameObject);
            Assert.IsTrue(camera.allowHDR && camera.allowMSAA);
            Assert.IsTrue(camera.GetComponent<UniversalAdditionalCameraData>().renderPostProcessing);
            var volume = world.GetComponentsInChildren<Volume>().Single(v => v.isGlobal);
            Assert.IsTrue(volume.sharedProfile.TryGet(out Tonemapping tone));
            Assert.AreEqual(TonemappingMode.ACES, tone.mode.value);
            Assert.IsTrue(volume.sharedProfile.TryGet(out Bloom bloom));
            Assert.IsTrue(bloom.active && bloom.intensity.value > 0);
            Assert.AreEqual(3, world.GetComponentsInChildren<ReflectionProbe>().Length);
            foreach (var probe in world.GetComponentsInChildren<ReflectionProbe>())
                Assert.AreEqual(ReflectionProbeMode.Realtime, probe.mode);
            foreach (var probe in GetDistrictProbes(world.transform))
                Assert.AreEqual(ReflectionProbeMode.Realtime, probe.mode);

            var weather = new SerializedObject(world.GetComponent<DynamicWeatherLightingController>());
            CheckSky(weather, "duskSkybox", catalog.duskHdriTexture, 1.08f);
            CheckSky(weather, "rainSkybox", catalog.nightHdriTexture, .9f);
            var all = world.GetComponentsInChildren<Transform>();
            Assert.GreaterOrEqual(all.Count(t => t.name.Contains("_Building_")), 40);
            var lamps = all.Where(t => t.name.StartsWith("StreetLamp_")).ToArray();
            Assert.GreaterOrEqual(lamps.Length, 40);
            foreach (var lamp in lamps)
            {
                var bounds = ComputeCombinedBounds(lamp.gameObject);
                Assert.AreEqual(SidewalkHeight, bounds.min.y, .01f, lamp.name);
                Assert.Greater(bounds.size.y, 3 * Mathf.Max(bounds.size.x, bounds.size.z), lamp.name);
                Assert.Greater(lamp.Find("LampHead").position.y, bounds.max.y - .5f, lamp.name);
            }
        }

        private static void CheckSky(SerializedObject weather, string field, Texture texture, float exposure)
        {
            var sky = weather.FindProperty(field).objectReferenceValue as Material;
            Assert.IsTrue(sky && sky.shader, field);
            Assert.AreEqual("Skybox/Panoramic", sky.shader.name, field);
            Assert.IsTrue(sky.HasFloat("_Exposure") && sky.HasTexture("_MainTex"), field);
            Assert.AreEqual(exposure, sky.GetFloat("_Exposure"), .0001f, field);
            Assert.IsInstanceOf<Texture2D>(texture, field);
            Assert.AreSame(texture, sky.GetTexture("_MainTex"), field);
        }
    }
}
