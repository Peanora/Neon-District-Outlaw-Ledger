using System.IO;
using System.Linq;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.World;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace NeonDistrict.Editor
{
    [InitializeOnLoad]
    public static class RealisticAssetCatalogBaker
    {
        static RealisticAssetCatalogBaker()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            EditorApplication.update += EnsureCatalogBakedIfNeeded;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                EnsureCatalogBakedIfNeededInternal(allowDuringPlayModeTransition: true);
            }
        }

        private static void EnsureCatalogBakedIfNeeded()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            EditorApplication.update -= EnsureCatalogBakedIfNeeded;
            EnsureCatalogBakedIfNeededInternal(allowDuringPlayModeTransition: false);
        }

        private static void EnsureCatalogBakedIfNeededInternal(bool allowDuringPlayModeTransition)
        {
            if (!allowDuringPlayModeTransition && EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            // An imported catalog does not imply the production scene was baked.
            if (!allowDuringPlayModeTransition && NeedsSceneBake() && CanBakeScene())
            {
                BakeCatalogAndScene();
                return;
            }

            var existing = AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>(RealisticAssetPaths.CatalogAssetPath);
            if (existing == null ||
                !existing.IsPopulated ||
                !existing.HasAllAnimationClips ||
                !existing.HasCompleteBakedTemplates ||
                !HasExpectedTemplateShaders(existing) ||
                IsCatalogFileHollowShell(RealisticAssetPaths.CatalogAssetPath))
            {
                BakeCatalog();
            }
        }

        private static bool NeedsSceneBake()
        {
            const string path = RealisticAssetPaths.SceneAssetPath;
            if (!File.Exists(path)) return true;
            if (Application.isBatchMode)
                return !File.ReadLines(path).Any(line =>
                    line.StartsWith("  bakedWorld: {fileID: ") && !line.EndsWith(" 0}"));

            // Only migrate the untouched starter automatically in an interactive editor.
            return File.ReadLines(path).Where(line => line.StartsWith("  m_Name: ") && line.Length > 10)
                .Take(4)
                .OrderBy(line => line, System.StringComparer.Ordinal)
                .SequenceEqual(new[] { "  m_Name: Directional Light", "  m_Name: Global Volume", "  m_Name: Main Camera" });
        }

        private static bool HasExpectedTemplateShaders(RealisticAssetCatalog catalog)
        {
            if (catalog == null || !catalog.HasCompleteBakedTemplates) return false;
            bool urpOk =
                catalog.urpLitShader.name == "Universal Render Pipeline/Lit" ||
                catalog.urpLitShader.name == "Standard";
            bool skyOk =
                catalog.skyboxPanoramicShader.name == "Skybox/Panoramic" &&
                catalog.skyboxPanoramicTemplateMaterial.shader.name == "Skybox/Panoramic";
            bool litMatOk = catalog.urpLitTemplateMaterial.shader == catalog.urpLitShader;
            bool emMatOk = catalog.urpEmissiveTemplateMaterial.shader == catalog.urpLitShader;
            bool particleShaderOk =
                catalog.urpParticlesUnlitShader.name == "Universal Render Pipeline/Particles/Unlit" ||
                catalog.urpParticlesUnlitShader.name == "Particles/Standard Unlit" ||
                catalog.urpParticlesUnlitShader.name == "Universal Render Pipeline/Lit";
            bool particleMatOk = catalog.urpParticlesUnlitTemplateMaterial.shader == catalog.urpParticlesUnlitShader;
            bool rainAudioOk = catalog.rainAmbienceClip != null;
            return urpOk && skyOk && litMatOk && emMatOk && particleShaderOk && particleMatOk && rainAudioOk;
        }

        public static void BakeCatalogBatch()
        {
            if (NeedsSceneBake())
            {
                BakeCatalogAndScene();
                return;
            }
            var verified = BakeCatalog();
            if (verified == null ||
                !verified.IsPopulated ||
                !verified.HasAllAnimationClips ||
                !verified.HasCompleteBakedTemplates ||
                IsCatalogFileHollowShell(RealisticAssetPaths.CatalogAssetPath))
            {
                throw new System.InvalidOperationException(
                    "[RealisticAssetCatalogBaker] Batch bake failed animation/template verification.");
            }
        }

        [MenuItem("NeonDistrict/Bake Realistic Asset Catalog")]
        public static RealisticAssetCatalog BakeCatalog()
        {
            EnsureDirectory("Assets/Resources");

            var catalog = AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>(RealisticAssetPaths.CatalogAssetPath);
            bool needsRecreate = catalog == null || HasBrokenScriptReference(RealisticAssetPaths.CatalogAssetPath);
            if (needsRecreate)
            {
                if (File.Exists(RealisticAssetPaths.CatalogAssetPath))
                {
                    bool deletedViaDb = AssetDatabase.DeleteAsset(RealisticAssetPaths.CatalogAssetPath);
                    if (File.Exists(RealisticAssetPaths.CatalogAssetPath))
                    {
                        File.Delete(RealisticAssetPaths.CatalogAssetPath);
                        string metaPath = RealisticAssetPaths.CatalogAssetPath + ".meta";
                        if (File.Exists(metaPath))
                        {
                            File.Delete(metaPath);
                        }
                        deletedViaDb = false;
                    }

                    if (!deletedViaDb)
                    {
                        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    }
                }

                catalog = ScriptableObject.CreateInstance<RealisticAssetCatalog>();
                catalog.name = RealisticAssetPaths.CatalogResourceName;
                AssetDatabase.CreateAsset(catalog, RealisticAssetPaths.CatalogAssetPath);
            }

            catalog.PopulateFromEditorAssets();
            EditorUtility.SetDirty(catalog);
            if (catalog.urpLitTemplateMaterial != null) EditorUtility.SetDirty(catalog.urpLitTemplateMaterial);
            if (catalog.urpEmissiveTemplateMaterial != null) EditorUtility.SetDirty(catalog.urpEmissiveTemplateMaterial);
            if (catalog.skyboxPanoramicTemplateMaterial != null) EditorUtility.SetDirty(catalog.skyboxPanoramicTemplateMaterial);
            if (catalog.urpParticlesUnlitTemplateMaterial != null) EditorUtility.SetDirty(catalog.urpParticlesUnlitTemplateMaterial);

            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(RealisticAssetPaths.CatalogAssetPath, ImportAssetOptions.ForceUpdate);

            var verified = AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>(RealisticAssetPaths.CatalogAssetPath) ?? catalog;
            bool hollowAfterBake = IsCatalogFileHollowShell(RealisticAssetPaths.CatalogAssetPath);
            if (hollowAfterBake ||
                !verified.IsPopulated ||
                !verified.HasCoreAnimationClips ||
                !verified.HasAllAnimationClips ||
                !verified.HasCompleteBakedTemplates)
            {
                Debug.LogError(
                    $"[RealisticAssetCatalogBaker] Catalog bake verification failed: populated={verified.IsPopulated}, coreClips={verified.HasCoreAnimationClips}, allClips={verified.HasAllAnimationClips} ({verified.CountLoadedAnimationClips()}/14), templates={verified.HasCompleteBakedTemplates}, hollowShell={hollowAfterBake}");
            }
            else
            {
                Debug.Log(
                    $"[RealisticAssetCatalogBaker] Baked catalog: buildings={verified.commercialBuildingPrefabs.Count + verified.downtownBuildingPrefabs.Count + (verified.modularApartmentPrefab != null ? 1 : 0)}, vehicles={verified.CountLoadedVehicles()}, player={(verified.playerCharacterPrefab != null ? verified.playerCharacterPrefab.name : "MISSING")}, clips={verified.CountLoadedAnimationClips()}/14, templates={verified.HasCompleteBakedTemplates}, hollowShell={hollowAfterBake}");
            }
            return verified;
        }

        private static bool HasBrokenScriptReference(string assetPath)
        {
            if (!File.Exists(assetPath)) return true;
            try
            {
                string content = File.ReadAllText(assetPath);
                if (string.IsNullOrWhiteSpace(content)) return true;
                return content.Contains("m_Script: {fileID: 0}") || !content.Contains("m_Script: {fileID: 11500000, guid:");
            }
            catch
            {
                return true;
            }
        }

        private static readonly string[] RequiredAnimationClipYamlFields =
        {
            "idleClip",
            "walkClip",
            "runClip",
            "jumpClip",
            "inAirClip",
            "landClip",
            "crouchIdleClip",
            "crouchWalkClip",
            "rifleAimIdleClip",
            "rifleFireClip",
            "pistolIdleClip",
            "pistolShootClip",
            "pistolReloadClip",
            "drivingLoopClip"
        };

        internal static bool IsCatalogFileHollowShell(string assetPath)
        {
            if (!File.Exists(assetPath)) return true;
            try
            {
                string content = File.ReadAllText(assetPath);
                if (string.IsNullOrWhiteSpace(content)) return true;
                if (content.Contains("m_Script: {fileID: 0}") || !content.Contains("m_Script: {fileID: 11500000, guid:"))
                {
                    return true;
                }

                foreach (string field in RequiredAnimationClipYamlFields)
                {
                    if (content.Contains($"{field}: {{fileID: 0}}") || !content.Contains($"{field}: {{fileID:"))
                    {
                        return true;
                    }
                }

                return !content.Contains("Template_URP_Lit") ||
                       !content.Contains("Template_URP_Emissive") ||
                       !content.Contains("Template_Skybox_Panoramic") ||
                       !content.Contains("Template_URP_Particle");
            }
            catch
            {
                return true;
            }
        }

        private static bool CanBakeScene()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (string.IsNullOrEmpty(scene.path))
                    return SceneManager.sceneCount == 1 && !scene.isDirty && scene.rootCount == 0;
                if (scene.path == RealisticAssetPaths.SceneAssetPath && scene.isDirty) return false;
            }
            return true;
        }

        [MenuItem("NeonDistrict/Bake Catalog And NeonDistrict Scene")]
        public static void BakeCatalogAndScene()
        {
            const string path = RealisticAssetPaths.SceneAssetPath;
            var target = SceneManager.GetSceneByPath(path);
            if (!CanBakeScene())
                throw new BuildFailedException($"Save the untitled scene or unsaved changes in {path} before baking.");
            var catalog = BakeCatalog();
            if (!catalog || !catalog.IsPopulated || !catalog.HasAllAnimationClips || catalog.CountLoadedAnimationClips() != 14 ||
                !HasExpectedTemplateShaders(catalog) || IsCatalogFileHollowShell(RealisticAssetPaths.CatalogAssetPath))
                throw new BuildFailedException("Incomplete district catalog.");
            var dusk = LoadSky("Dusk", catalog.duskHdriTexture, catalog);
            var rain = LoadSky("Rain", catalog.nightHdriTexture, catalog);
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(NeonDistrictVisualSetup.ProfilePath);
            if (!profile) throw new BuildFailedException("Missing district volume profile.");
            EnsureDirectory("Assets/Scenes");

            var previous = SceneManager.GetActiveScene();
            bool blank = string.IsNullOrEmpty(previous.path);
            bool wasLoaded = target.isLoaded;
            bool single = blank || (wasLoaded && SceneManager.sceneCount == 1);
            Scene scene = default;
            try
            {
                scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                    single ? NewSceneMode.Single : NewSceneMode.Additive);
                if (SceneManager.GetActiveScene() != scene && !SceneManager.SetActiveScene(scene))
                    throw new BuildFailedException("Could not activate district bake scene.");
                if (!single && wasLoaded && !EditorSceneManager.CloseScene(target, true))
                    throw new BuildFailedException($"Could not close {path} before baking.");
                BakeDistrict(scene, catalog, profile, dusk, rain);
                if (single)
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                else if (!EditorSceneManager.CloseScene(scene, true))
                    throw new BuildFailedException($"Could not unload {path} for verification.");
                scene = EditorSceneManager.OpenScene(path, single ? OpenSceneMode.Single : OpenSceneMode.Additive);
                VerifyRoots(scene, "reopened");
            }
            finally
            {
                if (blank)
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                else
                {
                    if (!single && scene.isLoaded && (!wasLoaded || scene.path != path))
                        EditorSceneManager.CloseScene(scene, true);
                    var restored = SceneManager.GetSceneByPath(path);
                    if (wasLoaded && !restored.isLoaded)
                        restored = EditorSceneManager.OpenScene(path, single ? OpenSceneMode.Single : OpenSceneMode.Additive);
                    var active = previous == target ? restored : previous;
                    if (active.IsValid() && SceneManager.GetActiveScene() != active)
                        SceneManager.SetActiveScene(active);
                }
            }
        }

        private static Material LoadSky(string weather, Texture texture, RealisticAssetCatalog catalog)
        {
            string path = $"Assets/Settings/NeonDistrict{weather}Skybox.mat";
            var sky = AssetDatabase.LoadAssetAtPath<Material>(path);
            // Built-in shader IDs can differ. Preserve the authored properties on a persistent copy.
            if (sky && sky.shader != catalog.skyboxPanoramicShader)
            {
                string name = $"Baked_{weather}Skybox";
                var baked = AssetDatabase.LoadAllAssetsAtPath(RealisticAssetPaths.CatalogAssetPath)
                    .OfType<Material>().SingleOrDefault(material => material.name == name);
                if (!baked)
                {
                    baked = new Material(catalog.skyboxPanoramicShader) { name = name };
                    AssetDatabase.AddObjectToAsset(baked, catalog);
                }
                EditorUtility.CopySerialized(sky, baked);
                baked.name = name;
                baked.shader = catalog.skyboxPanoramicShader;
                EditorUtility.SetDirty(baked);
                sky = baked;
            }
            if (!sky || !sky.shader || sky.shader.name != "Skybox/Panoramic" ||
                !sky.HasFloat("_Exposure") || !sky.HasTexture("_MainTex") ||
                !(texture is Texture2D) || sky.GetTexture("_MainTex") != texture)
                throw new BuildFailedException($"Invalid panoramic HDRI binding at {path} ({sky?.shader?.name}).");
            return sky;
        }

        private static void BakeDistrict(Scene scene, RealisticAssetCatalog catalog, VolumeProfile profile,
            Material dusk, Material rain)
        {
            var mainCam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
            mainCam.tag = "MainCamera";
            mainCam.nearClipPlane = 0.15f;
            mainCam.farClipPlane = 450f;
            mainCam.clearFlags = CameraClearFlags.Skybox;
            mainCam.transform.position = new Vector3(0f, 2.5f, -20f);
            mainCam.transform.rotation = Quaternion.Euler(10f, 0f, 0f);

            var sun = new GameObject("Directional Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.87f, 0.74f);
            sun.intensity = 1.85f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(30f, -38f, 0f);
            RenderSettings.sun = sun;

            // Bake persistent targets only. Weather creates its particles, audio and sky copies at startup.
            var world = new GameObject(NeonDistrictWorldBuilder.WorldRootName);
            var worldResult = new WorldBuildResult { Catalog = catalog, WorldRoot = world };
            NeonDistrictWorldBuilder.BuildVisualDistrict(worldResult);
            VerifyRoots(scene, "generated");
            var volume = NeonDistrictVisualSetup.ConfigureCamera(mainCam, world.transform, profile);
            var anchor = new GameObject("Weather_RainAnchor").transform;
            anchor.SetParent(world.transform, false);
            anchor.localPosition = Vector3.up * 15f;
            var weather = world.AddComponent<DynamicWeatherLightingController>();
            weather.BindVisualEnvironment(volume, NeonDistrictWorldBuilder.GetDistrictProbes(world.transform), dusk, rain);
            RenderSettings.skybox = dusk;
            RenderSettings.ambientMode = AmbientMode.Skybox;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;

            var bootstrapGo = new GameObject("NeonDistrictBootstrap");
            bootstrapGo.AddComponent<NeonDistrictBootstrap>().BindBakedWorld(world);

            // Note: Do NOT modify ProjectSettings/EditorBuildSettings.asset per task constraints.
            EditorSceneManager.MarkSceneDirty(scene);
            VerifyRoots(scene, "before save");
            bool saved = EditorSceneManager.SaveScene(scene, RealisticAssetPaths.SceneAssetPath);
            if (!saved || scene.path != RealisticAssetPaths.SceneAssetPath)
                throw new BuildFailedException($"Could not save the baked NeonDistrict scene, path={scene.path}.");
            AssetDatabase.SaveAssets();

            Debug.Log($"[RealisticAssetCatalogBaker] Saved {RealisticAssetPaths.SceneAssetPath}={saved}, buildings={worldResult.SpawnedBuildingsCount}, vehicles={worldResult.SpawnedVehiclesCount}, props={worldResult.SpawnedPropsCount}");
        }

        private static void VerifyRoots(Scene scene, string stage)
        {
            var roots = scene.GetRootGameObjects();
            var worlds = roots.Where(go => go.name == NeonDistrictWorldBuilder.WorldRootName).ToArray();
            var cameras = roots.Where(go => go.CompareTag("MainCamera")).ToArray();
            string details = $"[District bake] {stage} path={scene.path} roots={string.Join(", ", roots.Select(go => go.name))}";
            if (worlds.Length != 1 || cameras.Length != 1 || cameras[0] == worlds[0] || !cameras[0].GetComponent<Camera>())
                throw new BuildFailedException(details);
            if (stage == "reopened" && (scene.path != RealisticAssetPaths.SceneAssetPath ||
                roots.Select(go => go.GetComponent<NeonDistrictBootstrap>()).SingleOrDefault(boot => boot)?.BakedWorld != worlds[0]))
                throw new BuildFailedException($"Invalid saved world binding. {details}");
            Debug.Log(details);
        }

        private static void EnsureDirectory(string assetDir)
        {
            if (!Directory.Exists(assetDir))
            {
                Directory.CreateDirectory(assetDir);
            }
        }
    }

    public sealed class RealisticAssetCatalogBuildPreprocessor : IPreprocessBuildWithReport
    {
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
            var catalog = RealisticAssetCatalogBaker.BakeCatalog();
            if (catalog == null ||
                !catalog.IsPopulated ||
                !catalog.HasCoreAnimationClips ||
                !catalog.HasAllAnimationClips ||
                !catalog.HasCompleteBakedTemplates ||
                RealisticAssetCatalogBaker.IsCatalogFileHollowShell(RealisticAssetPaths.CatalogAssetPath))
            {
                throw new BuildFailedException(
                    "[RealisticAssetCatalogBuildPreprocessor] Failed to bake RealisticAssetCatalog.asset with required realistic assets, character animation clips, and URP/Skybox shader templates.");
            }
        }
    }
}
