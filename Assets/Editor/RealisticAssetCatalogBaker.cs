using System.IO;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.World;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NeonDistrict.Editor
{
    [InitializeOnLoad]
    public static class RealisticAssetCatalogBaker
    {
        private static int s_autoBakeRetries;

        static RealisticAssetCatalogBaker()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            s_autoBakeRetries = 0;
            EditorApplication.delayCall += EnsureCatalogBakedIfNeeded;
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
            EnsureCatalogBakedIfNeededInternal(allowDuringPlayModeTransition: false);
        }

        private static void EnsureCatalogBakedIfNeededInternal(bool allowDuringPlayModeTransition)
        {
            if (!allowDuringPlayModeTransition && EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                if (!allowDuringPlayModeTransition && s_autoBakeRetries++ < 5)
                {
                    EditorApplication.delayCall += EnsureCatalogBakedIfNeeded;
                }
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

        [MenuItem("NeonDistrict/Bake Catalog And NeonDistrict Scene")]
        public static void BakeCatalogAndScene()
        {
            var catalog = BakeCatalog();
            EnsureDirectory("Assets/Scenes");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            scene.name = "NeonDistrict";

            var mainCam = Camera.main;
            if (mainCam != null)
            {
                mainCam.nearClipPlane = 0.15f;
                mainCam.farClipPlane = 450f;
                mainCam.transform.position = new Vector3(0f, 2.5f, -20f);
                mainCam.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            }

            var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            foreach (var l in lights)
            {
                if (l.type == LightType.Directional)
                {
                    l.color = new Color(1f, 0.87f, 0.74f);
                    l.intensity = 1.85f;
                    l.shadows = LightShadows.Soft;
                    l.transform.rotation = Quaternion.Euler(30f, -38f, 0f);
                }
            }

            var worldResult = NeonDistrictWorldBuilder.BuildWorld(catalog, destroyExisting: true);

            var bootstrapGo = new GameObject("NeonDistrictBootstrap");
            bootstrapGo.AddComponent<NeonDistrictBootstrap>();

            // Note: Do NOT modify ProjectSettings/EditorBuildSettings.asset per task constraints.
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, RealisticAssetPaths.SceneAssetPath);
            AssetDatabase.SaveAssets();

            Debug.Log($"[RealisticAssetCatalogBaker] Saved {RealisticAssetPaths.SceneAssetPath}={saved}, buildings={worldResult.SpawnedBuildingsCount}, vehicles={worldResult.SpawnedVehiclesCount}, props={worldResult.SpawnedPropsCount}");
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
