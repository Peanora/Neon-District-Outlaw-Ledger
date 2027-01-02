using System.Collections.Generic;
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
    // -executeMethod may run before the first editor update. Wait for imported dependencies.
    internal sealed class DistrictImportProcessor : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved,
            string[] movedFrom, bool didDomainReload)
        {
            if (didDomainReload) RealisticAssetCatalogBaker.PrepareIsolatedProject();
        }
    }

    [InitializeOnLoad]
    public static class RealisticAssetCatalogBaker
    {
        private const string CatalogPath = RealisticAssetPaths.CatalogAssetPath;
        private const string ScenePath = RealisticAssetPaths.SceneAssetPath;
        private const string DuskPath = "Assets/Settings/NeonDistrictDuskSkybox.mat";
        private const string RainPath = "Assets/Settings/NeonDistrictRainSkybox.mat";
        private const int MaxPrepareRetries = 5;
        private static bool preparing;
        private static int prepareRetries;
        private static bool hasStartupSceneSnapshot;
        private static Scene startupScene;
        private static bool startupSceneWasEmpty;
        private static readonly HashSet<EntityId> startupRootEntityIds = new HashSet<EntityId>();

        static RealisticAssetCatalogBaker()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess()) return;
            EditorApplication.update += EnsureCatalogBakedIfNeeded;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            if (Application.isBatchMode)
            {
                EditorApplication.update -= MaintainCleanBatchStartupScene;
                EditorApplication.update += MaintainCleanBatchStartupScene;
                EditorApplication.hierarchyChanged -= MaintainCleanBatchStartupScene;
                EditorApplication.hierarchyChanged += MaintainCleanBatchStartupScene;
                try { CaptureStartupSceneIfClean(); }
                catch (System.Exception) { }
            }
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
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!IsIsolatedProject())
            {
                EditorApplication.update -= EnsureCatalogBakedIfNeeded;
                EnsureCatalogBakedIfNeededInternal(allowDuringPlayModeTransition: false);
                return;
            }
            if (PrepareIsolatedProject() || ++prepareRetries >= MaxPrepareRetries)
            {
                EditorApplication.update -= EnsureCatalogBakedIfNeeded;
                EnsureCatalogBakedIfNeededInternal(allowDuringPlayModeTransition: false);
            }
        }

        private static void EnsureCatalogBakedIfNeededInternal(bool allowDuringPlayModeTransition)
        {
            if (!allowDuringPlayModeTransition && EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            try
            {
                PrepareIsolatedProject();
                BakeCatalog();
            }
            catch (BuildFailedException error)
            {
                // The editor may still preview the runtime district. Builds fail closed.
                Debug.LogWarning(error.Message);
            }
        }

        private static bool IsIsolatedProject()
        {
            if (!Application.isBatchMode || EditorApplication.isPlaying || AssetDatabase.IsAssetImportWorkerProcess())
                return false;
            string root = System.Environment.GetEnvironmentVariable("HANSER_UNITY_ISOLATED_PROJECT")?.Trim();
            if (string.IsNullOrWhiteSpace(root))
                root = System.Environment.GetEnvironmentVariable("TASKFLOW_UNITY_ISOLATED_PROJECT")?.Trim();
            if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)) return false;
            var comparison = Application.platform == RuntimePlatform.WindowsEditor
                ? System.StringComparison.OrdinalIgnoreCase : System.StringComparison.Ordinal;
            string expected = Path.GetFullPath(Path.Combine(root, "Assets"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string actual = Path.GetFullPath(Application.dataPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(expected, actual, comparison);
        }

        internal static bool PrepareIsolatedProject()
        {
            if (preparing) return false;
            preparing = true;
            try
            {
                CaptureStartupSceneIfClean();
                CleanStaleUntitledStartupScene();
                if (!IsIsolatedProject() || !CanBakeScene()) return false;
                var errors = new List<string>();
                var catalog = ReadAsset<RealisticAssetCatalog>(CatalogPath, errors);
                ReadAsset<SceneAsset>(ScenePath, errors);
                var profile = ReadAsset<VolumeProfile>(NeonDistrictVisualSetup.ProfilePath, errors);
                var dusk = ReadAsset<Material>(DuskPath, errors);
                var rain = ReadAsset<Material>(RainPath, errors);
                if (errors.Count != 0) throw new BuildFailedException(string.Join("\n", errors));
                foreach (var path in new[] { "Assets", "Assets/Resources", "Assets/Scenes", "Assets/Settings",
                    CatalogPath, ScenePath, DuskPath, RainPath })
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new BuildFailedException($"拒绝通过链接写入 {path}");

                ValidateCatalog(catalog, errors);
                if (errors.Count != 0)
                {
                    PopulateCatalog(catalog);
                    errors.Clear();
                    ValidateCatalog(catalog, errors);
                    if (errors.Count != 0) throw new BuildFailedException(string.Join("\n", errors));
                }

                ConfigureSky(dusk, catalog.skyboxPanoramicShader, catalog.duskHdriTexture, 1.08f, 115f);
                ConfigureSky(rain, catalog.skyboxPanoramicShader, catalog.nightHdriTexture, .9f, 152f);
                bool needsSceneBake = !HasSavedBinding();
                if (!needsSceneBake)
                {
                    try { VerifyScene(profile, dusk, rain); }
                    catch (System.Exception) { needsSceneBake = true; }
                }
                if (needsSceneBake)
                {
                    BakeDistrict(catalog, profile, dusk, rain);
                    VerifyScene(profile, dusk, rain);
                }
                CleanStaleUntitledStartupScene();
                return true;
            }
            catch (System.Exception error)
            {
                // Import may not have finished yet. Retry on the first idle update, then validate before build.
                Debug.LogWarning($"[District bake] {error}");
                return false;
            }
            finally { preparing = false; }
        }

        private static bool HasSavedBinding() => File.ReadLines(ScenePath).Any(line =>
            line.StartsWith("  bakedWorld: {fileID: ") && !line.EndsWith(" 0}"));

        private static void PopulateCatalog(RealisticAssetCatalog catalog)
        {
            // Population deliberately rejects persistent objects. Stage on a new catalog, then
            // update the existing subassets in place to preserve their local file IDs.
            var draft = ScriptableObject.CreateInstance<RealisticAssetCatalog>();
            var embedded = AssetDatabase.LoadAllAssetsAtPath(CatalogPath);
            var temporary = new List<Object> { draft };
            T Embed<T>(T source) where T : Object
            {
                if (EditorUtility.IsPersistent(source)) return source;
                var target = embedded.OfType<T>().SingleOrDefault(item => item.name == source.name);
                source.hideFlags = HideFlags.None;
                if (!target)
                {
                    AssetDatabase.AddObjectToAsset(source, catalog);
                    return source;
                }
                EditorUtility.CopySerialized(source, target);
                EditorUtility.SetDirty(target);
                return target;
            }

            try
            {
                if (embedded.Any(item => item && EditorUtility.IsDirty(item)))
                    throw new BuildFailedException($"{CatalogPath} 存在未保存的子资源");
                draft.name = catalog.name;
                draft.PopulateFromEditorAssets();
                temporary.AddRange(new[] { draft.urpLitTemplateMaterial, draft.urpEmissiveTemplateMaterial,
                    draft.skyboxPanoramicTemplateMaterial, draft.urpParticlesUnlitTemplateMaterial });
                BindAvailableClips(draft, temporary);
                var errors = new List<string>();
                ValidateCatalog(draft, errors, staged: true);
                if (errors.Count != 0) throw new BuildFailedException(string.Join("\n", errors));

                draft.urpLitTemplateMaterial = Embed(draft.urpLitTemplateMaterial);
                draft.urpEmissiveTemplateMaterial = Embed(draft.urpEmissiveTemplateMaterial);
                draft.skyboxPanoramicTemplateMaterial = Embed(draft.skyboxPanoramicTemplateMaterial);
                draft.urpParticlesUnlitTemplateMaterial = Embed(draft.urpParticlesUnlitTemplateMaterial);
                draft.landClip = Embed(draft.landClip);
                draft.rifleFireClip = Embed(draft.rifleFireClip);
                draft.pistolShootClip = Embed(draft.pistolShootClip);
                draft.pistolReloadClip = Embed(draft.pistolReloadClip);
                draft.drivingLoopClip = Embed(draft.drivingLoopClip);
                EditorUtility.CopySerialized(draft, catalog);
                EditorUtility.SetDirty(catalog);
                AssetDatabase.SaveAssetIfDirty(catalog);
                AssetDatabase.SaveAssets();
            }
            finally
            {
                foreach (var item in temporary)
                    if (item && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
            }
        }

        private static void BindAvailableClips(RealisticAssetCatalog draft, List<Object> temporary)
        {
            const string root = "Assets/ExternalAssets/Realistic/";
            const string locomotion = "Animations_Locomotion/locomotion/";
            const string combat = "Animations_Combat/GaspFix/_Fixed";
            AnimationClip Clip(string file) => AssetDatabase.LoadAllAssetsAtPath(root + "Characters/" + file)
                .OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__") && c.length > 0);

            // The mounted packs use different paths from UnityStarter, Mixamo and UAL1.
            draft.idleClip ??= Clip("Animations_Locomotion/idle/M_Standing_Idle_001.fbx");
            draft.walkClip ??= Clip(combat + "Pistol/Walk/M_Neutral_Walk_Loop_F_Pistol.FBX");
            draft.runClip ??= Clip(locomotion + "F_Jog_001.fbx");
            draft.jumpClip ??= Clip(locomotion + "F_Jog_Jump_Small_001.fbx");
            draft.inAirClip ??= Clip(locomotion + "F_Falling_Idle_000.fbx");
            draft.crouchWalkClip ??= Clip(locomotion + "F_Crouch_Walk_001.fbx");
            draft.crouchIdleClip ??= Clip(combat + "Rifle/Idle/M_Neutral_Crouch_Idle_Loop_Rifle.FBX");
            draft.rifleAimIdleClip ??= Clip(combat + "Rifle/Idle/M_Neutral_Stand_Idle_Loop_Rifle.FBX");
            draft.pistolIdleClip ??= Clip(combat + "Pistol/Idle/M_Neutral_Stand_Idle_Loop_Pistol.FBX");

            // Author short humanoid action templates for motions absent from the mounted loops.
            AnimationClip Action(string name, float duration, params (string muscle, float rest, float peak)[] pose)
            {
                var clip = new AnimationClip { name = "Template_" + name };
                temporary.Add(clip);
                foreach (var (muscle, rest, peak) in pose)
                    clip.SetCurve("", typeof(Animator), muscle, new AnimationCurve(new Keyframe(0, rest),
                        new Keyframe(duration * .35f, peak), new Keyframe(duration, rest)));
                return clip;
            }
            draft.landClip ??= Action("Land", .16f, ("Left Upper Leg Front-Back", 0, .22f),
                ("Right Upper Leg Front-Back", 0, .22f), ("Left Lower Leg Stretch", 0, -.32f),
                ("Right Lower Leg Stretch", 0, -.32f), ("Spine Front-Back", 0, .12f));
            draft.rifleFireClip ??= Action("RifleFire", .13f, ("Right Arm Front-Back", .7f, .59f),
                ("Left Arm Front-Back", .82f, .75f), ("Chest Front-Back", .08f, -.06f));
            draft.pistolShootClip ??= Action("PistolShoot", .2f, ("Right Arm Front-Back", .84f, .78f),
                ("Right Hand Down-Up", 0, .24f), ("Right Forearm Stretch", .1f, -.1f));
            draft.pistolReloadClip ??= Action("PistolReload", 1.1f, ("Right Forearm Stretch", .1f, -.68f),
                ("Left Arm Front-Back", .25f, .82f), ("Left Forearm Stretch", 0, -.7f));
            draft.drivingLoopClip ??= Action("Driving", 2f, ("Left Upper Leg Front-Back", .72f, .72f),
                ("Right Upper Leg Front-Back", .72f, .72f), ("Left Lower Leg Stretch", -.55f, -.55f),
                ("Right Lower Leg Stretch", -.55f, -.55f), ("Left Arm Front-Back", .72f, .75f),
                ("Right Arm Front-Back", .75f, .72f), ("Chest Twist Left-Right", -.03f, .03f));

            // Use short equipment impacts for the equipped character when the Kenney pack is absent.
            AudioClip Impact(string file) => AssetDatabase.LoadAssetAtPath<AudioClip>(
                root + "FabPackages/ModernPistols_SFX/MW_Pistol_SK/Reload/" + file + ".wav");
            if (draft.footstepClips.Count == 0)
            {
                draft.footstepClips.Add(Impact("Type_4/Pistol_Reload_Type_4_Eject_Mag"));
                draft.footstepClips.Add(Impact("Type_5/Pistol_Reload_Type_5_Eject_Mag"));
            }
            draft.interactClip ??= Impact("Type_3/Pistol_Reload_Type_3_Slide_1");
            draft.uiToggleClip ??= Impact("Type_5/Pistol_Reload_Type_5_Slide_3");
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

        public static void BakeCatalogBatch() => BakeCatalog();

        [MenuItem("NeonDistrict/Bake Catalog And NeonDistrict Scene")]
        public static void BakeCatalogAndScene() => BakeCatalog();

        // Public menu, batch and build preflight calls always validate the saved data read-only.
        [MenuItem("NeonDistrict/Bake Realistic Asset Catalog")]
        public static RealisticAssetCatalog BakeCatalog()
        {
            CleanStaleUntitledStartupScene();
            const string catalogPath = RealisticAssetPaths.CatalogAssetPath;
            const string scenePath = RealisticAssetPaths.SceneAssetPath;
            var errors = new List<string>();
            RealisticAssetCatalog catalog = null;
            try
            {
                catalog = ReadAsset<RealisticAssetCatalog>(catalogPath, errors);
                var scene = ReadAsset<SceneAsset>(scenePath, errors);
                var profile = ReadAsset<VolumeProfile>(NeonDistrictVisualSetup.ProfilePath, errors);
                if (scene && !HasSavedBinding())
                    errors.Add($"{scenePath} 缺少 bakedWorld 绑定");
                if (!CanBakeScene()) errors.Add($"{scenePath} 有未保存的场景更改，无法验证磁盘版本");
                if (catalog)
                {
                    ValidateCatalog(catalog, errors);
                    var dusk = ReadSky("Dusk", catalog.duskHdriTexture, catalog, errors);
                    var rain = ReadSky("Rain", catalog.nightHdriTexture, catalog, errors);
                    if (errors.Count == 0) VerifyScene(profile, dusk, rain);
                }
            }
            catch (System.Exception error)
            {
                errors.Add(error.Message);
            }

            if (errors.Count > 0)
                throw new BuildFailedException($"[RealisticAssetCatalogBaker] {catalogPath} / {scenePath} 只读校验失败。"
                    + "校验入口没有写入授权，已停止烘焙或构建。\n"
                    + string.Join("\n", errors));
            return catalog;
        }

        private static bool ValidIdentity(string path, List<string> errors)
        {
            if (!File.Exists(path))
                errors.Add($"{path} 缺少文件");
            else if (!File.Exists(path + ".meta"))
                errors.Add($"{path}.meta 缺失");
            else
            {
                var guid = AssetDatabase.AssetPathToGUID(path);
                var ids = File.ReadLines(path + ".meta").Where(l => l.StartsWith("guid: ")).ToArray();
                if (ids.Length == 1 && ids[0] == "guid: " + guid &&
                    System.Guid.TryParseExact(guid, "N", out var id) && id != System.Guid.Empty &&
                    AssetDatabase.GUIDToAssetPath(guid) == path)
                    return true;
                errors.Add($"{path}.meta GUID 与资源路径不一致 ({guid})");
            }
            return false;
        }

        private static T ReadAsset<T>(string path, List<string> errors) where T : Object
        {
            if (!ValidIdentity(path, errors)) return null;
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset || EditorUtility.IsDirty(asset))
            {
                errors.Add($"{path} 无法加载为 {typeof(T).Name} 或尚未保存");
                return null;
            }
            return asset;
        }

        private static void ValidateCatalog(RealisticAssetCatalog catalog, List<string> errors, bool staged = false)
        {
            const string path = RealisticAssetPaths.CatalogAssetPath;
            if ((!staged && IsCatalogFileHollowShell(path)) || !catalog.IsPopulated || !catalog.HasCoreAnimationClips ||
                catalog.downtownBuildingPrefabs.Count == 0 || catalog.footstepClips.Count == 0 ||
                !catalog.HasAllAnimationClips || catalog.CountLoadedAnimationClips() != 14 ||
                !catalog.HasCompleteBakedTemplates || !HasExpectedTemplateShaders(catalog))
                errors.Add($"{path} 目录、动画 ({catalog.CountLoadedAnimationClips()}/14)、着色器或模板不完整");

            if (catalog.playerCharacterPrefab && AssetDatabase.GetAssetPath(catalog.playerCharacterPrefab) != RealisticAssetPaths.PlayerCharacter)
                errors.Add($"{path} 玩家模型应指向 {RealisticAssetPaths.PlayerCharacter}");
            if (!catalog.HasAllAnimationClips)
                errors.Add($"{path} 请核对动画来源 {RealisticAssetPaths.ClipIdle}、{RealisticAssetPaths.ClipRifleAimIdle}、{RealisticAssetPaths.Ual1Library}");

            var checkedPaths = new HashSet<string>();
            using var data = new SerializedObject(catalog);
            var field = data.GetIterator();
            while (field.NextVisible(true))
            {
                if (field.propertyType != SerializedPropertyType.ObjectReference) continue;
                var value = field.objectReferenceValue;
                if (!value)
                {
                    errors.Add($"{path} 缺失引用 {field.propertyPath}");
                    continue;
                }
                string source = AssetDatabase.GetAssetPath(value);
                if (source.StartsWith("Assets/") && checkedPaths.Add(source))
                    ValidIdentity(source, errors);
                if (value is AnimationClip clip && clip.length <= 0f)
                    errors.Add($"{source} 空动画 {field.propertyPath}");
            }

            if (staged) return;

            void CheckTemplate(Material material, string name)
            {
                if (!material || material.name != name || !AssetDatabase.IsSubAsset(material) ||
                    AssetDatabase.GetAssetPath(material) != path || EditorUtility.IsDirty(material))
                    errors.Add($"{path} 模板子资源无效 {name}");
            }

            CheckTemplate(catalog.urpLitTemplateMaterial, "Template_URP_Lit");
            CheckTemplate(catalog.urpEmissiveTemplateMaterial, "Template_URP_Emissive");
            CheckTemplate(catalog.skyboxPanoramicTemplateMaterial, "Template_Skybox_Panoramic");
            CheckTemplate(catalog.urpParticlesUnlitTemplateMaterial, "Template_URP_Particle");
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

        private static void MaintainCleanBatchStartupScene()
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode ||
                EditorApplication.isCompiling || EditorApplication.isUpdating || preparing)
                return;
            CaptureStartupSceneIfClean();
            CleanStaleUntitledStartupScene();
        }

        private static void CaptureStartupSceneIfClean()
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (hasStartupSceneSnapshot && startupScene.IsValid() && startupScene.isLoaded) return;
            if (SceneManager.sceneCount != 1) return;
            var scene = SceneManager.GetSceneAt(0);
            if (!scene.IsValid() || !scene.isLoaded || !string.IsNullOrEmpty(scene.path) || scene.isDirty) return;
            RecordStartupScene(scene);
        }

        private static void RecordStartupScene(Scene scene)
        {
            startupScene = scene;
            startupRootEntityIds.Clear();
            foreach (var root in scene.GetRootGameObjects())
                startupRootEntityIds.Add(root.GetEntityId());
            startupSceneWasEmpty = startupRootEntityIds.Count == 0;
            hasStartupSceneSnapshot = true;
        }

        private static void CleanStaleUntitledStartupScene()
        {
            if (!Application.isBatchMode || EditorApplication.isPlayingOrWillChangePlaymode || !hasStartupSceneSnapshot)
                return;
            if (SceneManager.sceneCount != 1) return;
            var scene = SceneManager.GetSceneAt(0);
            if (scene != startupScene || !scene.IsValid() || !scene.isLoaded ||
                !string.IsNullOrEmpty(scene.path) || !scene.isDirty)
                return;
            var roots = scene.GetRootGameObjects();
            if (roots.Length != startupRootEntityIds.Count) return;
            for (int i = 0; i < roots.Length; i++)
                if (!startupRootEntityIds.Contains(roots[i].GetEntityId()))
                    return;

            var clean = EditorSceneManager.NewScene(
                startupSceneWasEmpty ? NewSceneSetup.EmptyScene : NewSceneSetup.DefaultGameObjects,
                NewSceneMode.Single);
            RecordStartupScene(clean);
        }

        private static bool CanBakeScene()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (string.IsNullOrEmpty(scene.path))
                    return SceneManager.sceneCount == 1 && !scene.isDirty && (Application.isBatchMode || scene.rootCount == 0);
                if (scene.path == RealisticAssetPaths.SceneAssetPath && scene.isDirty) return false;
            }
            return true;
        }

        private static void ConfigureSky(Material sky, Shader shader, Texture texture, float exposure, float rotation)
        {
            if (!(texture is Texture2D)) throw new BuildFailedException($"缺少 {sky.name} 的全景贴图");
            if (sky.shader == shader && sky.GetTexture("_MainTex") == texture &&
                Mathf.Approximately(sky.GetFloat("_Exposure"), exposure) &&
                Mathf.Approximately(sky.GetFloat("_Rotation"), rotation)) return;
            sky.shader = shader;
            sky.SetTexture("_MainTex", texture);
            sky.SetFloat("_Exposure", exposure);
            sky.SetFloat("_Rotation", rotation);
            EditorUtility.SetDirty(sky);
            AssetDatabase.SaveAssetIfDirty(sky);
        }

        private static void BakeDistrict(RealisticAssetCatalog catalog, VolumeProfile profile, Material dusk, Material rain)
        {
            var previous = SceneManager.GetActiveScene();
            var scene = SceneManager.GetSceneByPath(ScenePath);
            bool alreadyOpen = scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                if (scene.path != ScenePath || scene.isDirty || !SceneManager.SetActiveScene(scene))
                    throw new BuildFailedException($"无法安全烘焙 {ScenePath}");
                var roots = scene.GetRootGameObjects();
                var camera = roots.Single(go => go.CompareTag("MainCamera")).GetComponent<Camera>();
                foreach (var existing in roots.Where(go => go.name == NeonDistrictWorldBuilder.WorldRootName))
                    Object.DestroyImmediate(existing);

                var result = NeonDistrictWorldBuilder.BuildWorld(catalog, destroyExisting: false);
                var world = result.WorldRoot;
                // Initialize creates transient effects. The controller recreates them on startup.
                var particles = result.WeatherController.RainParticleSystem;
                if (particles) Object.DestroyImmediate(particles.gameObject);
                foreach (var source in world.GetComponents<AudioSource>()) Object.DestroyImmediate(source);

                var global = roots.SingleOrDefault(go => go && go.name == NeonDistrictVisualSetup.GlobalVolumeName);
                if (global && global.GetComponent<Volume>()) global.transform.SetParent(world.transform, true);
                var volume = NeonDistrictVisualSetup.ConfigureCamera(camera, world.transform, profile);
                var weather = world.GetComponent<DynamicWeatherLightingController>();
                weather.BindVisualEnvironment(volume, NeonDistrictWorldBuilder.GetDistrictProbes(world.transform), dusk, rain);
                RenderSettings.skybox = dusk;

                var boot = roots.Where(go => go).Select(go => go.GetComponent<NeonDistrictBootstrap>()).SingleOrDefault(b => b);
                if (!boot) boot = new GameObject(nameof(NeonDistrictBootstrap)).AddComponent<NeonDistrictBootstrap>();
                boot.BindBakedWorld(world);
                EditorUtility.SetDirty(volume);
                EditorUtility.SetDirty(weather);
                EditorUtility.SetDirty(boot);
                VerifyRoots(scene, "before save");
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene) || !HasSavedBinding())
                    throw new BuildFailedException($"无法保存 {ScenePath} 的街区绑定");
            }
            finally
            {
                if (previous.isLoaded && previous != scene) SceneManager.SetActiveScene(previous);
                if (!alreadyOpen && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static Material ReadSky(string weather, Texture texture, RealisticAssetCatalog catalog, List<string> errors)
        {
            string path = $"Assets/Settings/NeonDistrict{weather}Skybox.mat";
            var sky = ReadAsset<Material>(path, errors);
            if (!sky) return null;
            if (sky.shader != catalog.skyboxPanoramicShader)
            {
                sky = AssetDatabase.LoadAllAssetsAtPath(RealisticAssetPaths.CatalogAssetPath)
                    .OfType<Material>().SingleOrDefault(m => m.name == $"Baked_{weather}Skybox");
            }
            if (!sky || EditorUtility.IsDirty(sky) || !sky.shader || sky.shader.name != "Skybox/Panoramic" ||
                !sky.HasFloat("_Exposure") || !sky.HasTexture("_MainTex") ||
                !(texture is Texture2D) || sky.GetTexture("_MainTex") != texture)
                errors.Add($"{path} 或 Baked_{weather}Skybox 的全景 HDRI 绑定无效");
            return sky;
        }

        private static void VerifyScene(VolumeProfile profile, Material dusk, Material rain)
        {
            const string path = RealisticAssetPaths.SceneAssetPath;
            var scene = SceneManager.GetSceneByPath(path);
            bool alreadyOpen = scene.isLoaded;
            if (!alreadyOpen) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try
            {
                VerifyRoots(scene, "reopened");
                var world = scene.GetRootGameObjects().Single(go => go.name == NeonDistrictWorldBuilder.WorldRootName);
                var weather = world.GetComponent<DynamicWeatherLightingController>();
                var volume = world.GetComponentsInChildren<Volume>(true).SingleOrDefault(v => v.isGlobal);
                if (!weather || !volume || !volume.isGlobal || volume.sharedProfile != profile)
                    throw new BuildFailedException($"{path} 天气或 {NeonDistrictVisualSetup.ProfilePath} 绑定无效");
                using var data = new SerializedObject(weather);
                if (data.FindProperty("duskSkybox").objectReferenceValue != dusk ||
                    data.FindProperty("rainSkybox").objectReferenceValue != rain)
                    throw new BuildFailedException($"{path} 天空盒引用不一致");
                NeonDistrictWorldBuilder.GetDistrictProbes(world.transform);
            }
            finally
            {
                if (!alreadyOpen && scene.isLoaded) EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void VerifyRoots(Scene scene, string stage)
        {
            var roots = scene.GetRootGameObjects();
            var worlds = roots.Where(go => go.name == NeonDistrictWorldBuilder.WorldRootName).ToArray();
            var cameras = roots.Where(go => go.CompareTag("MainCamera")).ToArray();
            string details = $"[District bake] {stage} path={scene.path} roots={string.Join(", ", roots.Select(go => go.name))}";
            if (worlds.Length != 1 || cameras.Length != 1 || cameras[0] == worlds[0] || !cameras[0].GetComponent<Camera>())
                throw new BuildFailedException(details);
            if (scene.path != RealisticAssetPaths.SceneAssetPath ||
                roots.Select(go => go.GetComponent<NeonDistrictBootstrap>()).SingleOrDefault(boot => boot)?.BakedWorld != worlds[0])
                throw new BuildFailedException($"Invalid saved world binding. {details}");
        }
    }

    public sealed class RealisticAssetCatalogBuildPreprocessor : BuildPlayerProcessor
    {
        // Validate the saved profile before URP fills in missing overrides during build preprocessing.
        public override int callbackOrder => int.MinValue;

        public override void PrepareForBuild(BuildPlayerContext buildPlayerContext) => ValidateBuild();

        public void OnPreprocessBuild(BuildReport report) => ValidateBuild();

        private static void ValidateBuild()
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
