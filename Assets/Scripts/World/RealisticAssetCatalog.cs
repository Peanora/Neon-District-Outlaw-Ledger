using System;
using System.Collections.Generic;
using UnityEngine;

namespace NeonDistrict.World
{
    public static class RealisticAssetPaths
    {
        public const string CatalogResourceName = "RealisticAssetCatalog";
        public const string CatalogAssetPath = "Assets/Resources/RealisticAssetCatalog.asset";
        public const string SceneAssetPath = "Assets/Scenes/NeonDistrict.unity";

        // Buildings
        public const string ModularApartment = "Assets/ExternalAssets/Realistic/Buildings/ModularApartment/Mega Moduler Apartment Building FBX/ModularApartment_Complete_LOD0.prefab";
        public static readonly string[] CommercialBuildings =
        {
            "Assets/ExternalAssets/Realistic/Buildings/WindridgeCity/StaticObjects/Prefabs/Buildings/prefab_Cine_Mark1_Building_geo.prefab",
            "Assets/ExternalAssets/Realistic/Buildings/WindridgeCity/StaticObjects/Prefabs/Buildings/prefab_Cine_Mark2_Building_geo.prefab",
            "Assets/ExternalAssets/Realistic/Buildings/WindridgeCity/StaticObjects/Prefabs/Buildings/prefab_FillerBuilding02_Lods.prefab",
            "Assets/ExternalAssets/Realistic/Buildings/WindridgeCity/StaticObjects/Prefabs/Buildings/prefab_FillerBuilding03.prefab",
            "Assets/ExternalAssets/Realistic/Buildings/WindridgeCity/StaticObjects/Prefabs/Buildings/prefab_Ruths_Lods.prefab"
        };
        public static readonly string[] DowntownBuildings =
        {
            "Assets/ExternalAssets/Realistic/Buildings/DowntownCity/Building_Large_2.fbx",
            "Assets/ExternalAssets/Realistic/Buildings/DowntownCity/Building_Medium_2_001.fbx",
            "Assets/ExternalAssets/Realistic/Buildings/DowntownCity/Building_Small_1.fbx",
            "Assets/ExternalAssets/Realistic/Buildings/StreetScapes_Complete/A23_Building10.fbx"
        };

        // Character & Animations
        public const string PlayerCharacter = "Assets/ExternalAssets/Realistic/Characters/Swat_TPose/swat@T-Pose.fbx";
        public const string LocomotionAvatar = "Assets/ExternalAssets/Realistic/Animations_UnityStarter/Armature.fbx";
        public const string ClipIdle = "Assets/ExternalAssets/Realistic/Animations_UnityStarter/unity_idle.fbx";
        public const string ClipWalk = "Assets/ExternalAssets/Realistic/Animations_UnityStarter/unity_walk.fbx";
        public const string ClipRun = "Assets/ExternalAssets/Realistic/Animations_UnityStarter/unity_run.fbx";
        public const string ClipJump = "Assets/ExternalAssets/Realistic/Animations_UnityStarter/unity_jump.fbx";
        public const string ClipInAir = "Assets/ExternalAssets/Realistic/Animations_UnityStarter/unity_inair.fbx";
        public const string ClipLand = "Assets/ExternalAssets/Realistic/Animations_UnityStarter/unity_run_land.fbx";
        public const string ClipCrouchIdle = "Assets/ExternalAssets/Realistic/Animations_Combat_Rifle/Crouch_Idle.fbx";
        public const string ClipCrouchWalk = "Assets/ExternalAssets/Realistic/Animations_Combat_Rifle/Crouch_Walk.fbx";
        public const string ClipRifleAimIdle = "Assets/ExternalAssets/Realistic/Animations_Combat_Rifle/Rifle_Aiming_Idle.fbx";
        public const string ClipRifleFire = "Assets/ExternalAssets/Realistic/Animations_Combat_Rifle/Rifle_Firing.fbx";
        public const string ClipRifleFireFallback = "Assets/ExternalAssets/Realistic/Animations_Combat_Rifle/Swat_Firing_Rifle.fbx";
        public const string ClipIdleFallback = "Assets/ExternalAssets/Realistic/Animations_Mixamo_Locomotion/idle.fbx";
        public const string ClipWalkFallback = "Assets/ExternalAssets/Realistic/Animations_Mixamo_Locomotion/walking.fbx";
        public const string ClipRunFallback = "Assets/ExternalAssets/Realistic/Animations_Mixamo_Locomotion/running.fbx";
        public const string ClipJumpFallback = "Assets/ExternalAssets/Realistic/Animations_Mixamo_Locomotion/jump.fbx";
        public const string Ual1Library = "Assets/ExternalAssets/Realistic/Animations_Combat_UAL1/UAL1.fbx";

        // Vehicles
        public const string VehicleSedan = "Assets/ExternalAssets/Realistic/Vehicles/Sedan/source/sedan_car_1.fbx";
        public const string VehicleSportsCoupe = "Assets/ExternalAssets/Realistic/Vehicles/SportsCoupe/Coupe#1Packed.fbx";
        public const string VehiclePoliceCar = "Assets/ExternalAssets/Realistic/Vehicles/PoliceCar/sentinel_pursuer.fbx";
        public const string VehicleArmoredPolice = "Assets/ExternalAssets/Realistic/Vehicles/ArmoredPolice/AMR Police Vechicle.fbx";
        public const string VehicleArmoredWheel = "Assets/ExternalAssets/Realistic/Vehicles/ArmoredPolice/AMR Wheel.fbx";

        // Weapons
        public const string WeaponRifle = "Assets/ExternalAssets/Realistic/Weapons/AK47_Tactical/FPS Guns 4K - Rifle 1/Models/Rifle 1.fbx";
        public const string WeaponPistol = "Assets/ExternalAssets/Realistic/Weapons/M9A1_Tactical/FPS Guns 4K - Pistol 2/Models/Pistol 2.fbx";
        public const string WeaponBat = "Assets/ExternalAssets/Realistic/Props_PolyHaven/baseball_bat/baseball_bat_2k.fbx";

        // Safehouse & Urban Props
        public const string SafehouseGarage = "Assets/ExternalAssets/Realistic/FabPackages/SimpleGarage/Simple Garage/Models/Garage.fbx";
        public const string PropStreetLamp = "Assets/ExternalAssets/Realistic/Props_PolyHaven/street_lamp_01/street_lamp_01_2k.fbx";
        public const string PropConcreteBarrier = "Assets/ExternalAssets/Realistic/Props_PolyHaven/concrete_road_barrier/concrete_road_barrier_2k.fbx";
        public const string PropFireHydrant = "Assets/ExternalAssets/Realistic/Props_PolyHaven/fire_hydrant/fire_hydrant_2k.fbx";
        public const string PropTrashCan = "Assets/ExternalAssets/Realistic/Props_PolyHaven/metal_trash_can/metal_trash_can_2k.fbx";
        public const string PropChainlinkFence = "Assets/ExternalAssets/Realistic/Props_PolyHaven/modular_chainlink_fence/modular_chainlink_fence_2k.fbx";
        public const string PropMilitaryCrate = "Assets/ExternalAssets/Realistic/Props_PolyHaven/old_military_crate/old_military_crate_2k.fbx";
        public const string PropAmmoBox = "Assets/ExternalAssets/Realistic/Props_PolyHaven/ammo_box/ammo_box_2k.fbx";
        public const string PropUtilityBox = "Assets/ExternalAssets/Realistic/Props_PolyHaven/utility_box_02/utility_box_02_2k.fbx";
        public const string PropToolCart = "Assets/ExternalAssets/Realistic/Props_PolyHaven/tool_cart/tool_cart_2k.fbx";
        public const string PropLocker = "Assets/ExternalAssets/Realistic/FabPackages/SimpleGarage/Simple Garage/Models/Locker.fbx";
        public const string PropBigShelf = "Assets/ExternalAssets/Realistic/FabPackages/SimpleGarage/Simple Garage/Models/Big shelf.fbx";
        public const string PropTable = "Assets/ExternalAssets/Realistic/FabPackages/SimpleGarage/Simple Garage/Models/Table.fbx";

        // HDRI & PBR
        public const string HdriDusk = "Assets/ExternalAssets/Realistic/HDRI/venice_sunset_2k.exr";
        public const string HdriNight = "Assets/ExternalAssets/Realistic/HDRI/shanghai_bund_2k.exr";

        public const string AsphaltDiff = "Assets/ExternalAssets/Realistic/Environment/PBR_Textures/asphalt_01/asphalt_01_Diffuse_2k.jpg";
        public const string AsphaltNor = "Assets/ExternalAssets/Realistic/Environment/PBR_Textures/asphalt_01/asphalt_01_nor_gl_2k.jpg";
        public const string AsphaltRough = "Assets/ExternalAssets/Realistic/Environment/PBR_Textures/asphalt_01/asphalt_01_Rough_2k.jpg";
        public const string AsphaltAo = "Assets/ExternalAssets/Realistic/Environment/PBR_Textures/asphalt_01/asphalt_01_AO_2k.jpg";

        public const string SidewalkDiff = "Assets/ExternalAssets/Realistic/PBR_Materials/concrete_pavement_02/concrete_pavement_02_diff_2k.png";
        public const string SidewalkNor = "Assets/ExternalAssets/Realistic/PBR_Materials/concrete_pavement_02/concrete_pavement_02_nor_gl_2k.png";
        public const string SidewalkRough = "Assets/ExternalAssets/Realistic/PBR_Materials/concrete_pavement_02/concrete_pavement_02_rough_2k.png";
        public const string SidewalkAo = "Assets/ExternalAssets/Realistic/PBR_Materials/concrete_pavement_02/concrete_pavement_02_ao_2k.png";

        public const string CurbDiff = "Assets/ExternalAssets/Realistic/PBR_Materials/painted_concrete_02/painted_concrete_02_diff_2k.png";
        public const string CurbNor = "Assets/ExternalAssets/Realistic/PBR_Materials/painted_concrete_02/painted_concrete_02_nor_gl_2k.png";
        public const string CurbRough = "Assets/ExternalAssets/Realistic/PBR_Materials/painted_concrete_02/painted_concrete_02_rough_2k.png";
        public const string CurbAo = "Assets/ExternalAssets/Realistic/PBR_Materials/painted_concrete_02/painted_concrete_02_ao_2k.png";

        public const string BrickDiff = "Assets/ExternalAssets/Realistic/PBR_Materials/red_brick_03/red_brick_03_diff_2k.png";
        public const string BrickNor = "Assets/ExternalAssets/Realistic/PBR_Materials/red_brick_03/red_brick_03_nor_gl_2k.png";
        public const string BrickRough = "Assets/ExternalAssets/Realistic/PBR_Materials/red_brick_03/red_brick_03_rough_2k.png";
        public const string BrickAo = "Assets/ExternalAssets/Realistic/PBR_Materials/red_brick_03/red_brick_03_ao_2k.png";

        // Audio
        public const string AudioCityAmbience = "Assets/ExternalAssets/Realistic/FabPackages/Ambience_SFX/Essential_Ambience_SK/City/Ambience_Downtown_2_Traffic.wav";
        public const string AudioCityAmbienceFallback = "Assets/ExternalAssets/Realistic/FabPackages/Ambience_SFX/Essential_Ambience_SK/City/Ambience_Downtown_1.wav";
        public const string AudioRainAmbience = "Assets/ExternalAssets/Realistic/FabPackages/Ambience_SFX/Essential_Ambience_SK/City/Ambience_Urban_Rain.wav";
        public static readonly string[] AudioFootsteps =
        {
            "Assets/ExternalAssets/Realistic/Audio/kenney_impactsounds/footstep_concrete_000.ogg",
            "Assets/ExternalAssets/Realistic/Audio/kenney_impactsounds/footstep_concrete_001.ogg",
            "Assets/ExternalAssets/Realistic/Audio/kenney_impactsounds/footstep_concrete_002.ogg",
            "Assets/ExternalAssets/Realistic/Audio/kenney_impactsounds/footstep_concrete_003.ogg",
            "Assets/ExternalAssets/Realistic/Audio/kenney_impactsounds/footstep_concrete_004.ogg"
        };
        public const string AudioInteract = "Assets/ExternalAssets/Realistic/Audio/kenney_interfacesounds/click_001.ogg";
        public const string AudioUiToggle = "Assets/ExternalAssets/Realistic/Audio/kenney_interfacesounds/bong_001.ogg";
        public const string AudioGunshot = "Assets/ExternalAssets/Realistic/FabPackages/ModernPistols_SFX/MW_Pistol_SK/Fire/01_Pistol_Type1_Fire.wav";
    }

    [Serializable]
    public struct PbrTextureSet
    {
        public Texture2D albedo;
        public Texture2D normal;
        public Texture2D roughness;
        public Texture2D occlusion;

        public bool HasAny => albedo != null || normal != null || roughness != null || occlusion != null;
    }

    [CreateAssetMenu(fileName = "RealisticAssetCatalog", menuName = "NeonDistrict/Realistic Asset Catalog")]
    public class RealisticAssetCatalog : ScriptableObject
    {
        [Header("Buildings")]
        public GameObject modularApartmentPrefab;
        public List<GameObject> commercialBuildingPrefabs = new List<GameObject>();
        public List<GameObject> downtownBuildingPrefabs = new List<GameObject>();

        [Header("Character & Animations")]
        public GameObject playerCharacterPrefab;
        public Avatar locomotionAvatar;
        public AnimationClip idleClip;
        public AnimationClip walkClip;
        public AnimationClip runClip;
        public AnimationClip jumpClip;
        public AnimationClip inAirClip;
        public AnimationClip landClip;
        public AnimationClip crouchIdleClip;
        public AnimationClip crouchWalkClip;
        public AnimationClip rifleAimIdleClip;
        public AnimationClip rifleFireClip;
        public AnimationClip pistolIdleClip;
        public AnimationClip pistolShootClip;
        public AnimationClip pistolReloadClip;
        public AnimationClip drivingLoopClip;

        [Header("Vehicles")]
        public GameObject sedanPrefab;
        public GameObject sportsCoupePrefab;
        public GameObject policeCarPrefab;
        public GameObject armoredPolicePrefab;
        public GameObject armoredPoliceWheelPrefab;

        [Header("Weapons")]
        public GameObject riflePrefab;
        public GameObject pistolPrefab;
        public GameObject meleeBatPrefab;

        [Header("Safehouse & Urban Props")]
        public GameObject safehouseGaragePrefab;
        public GameObject streetLampPrefab;
        public GameObject concreteBarrierPrefab;
        public GameObject fireHydrantPrefab;
        public GameObject trashCanPrefab;
        public GameObject chainlinkFencePrefab;
        public GameObject militaryCratePrefab;
        public GameObject ammoBoxPrefab;
        public GameObject utilityBoxPrefab;
        public GameObject toolCartPrefab;
        public GameObject lockerPrefab;
        public GameObject bigShelfPrefab;
        public GameObject tablePrefab;

        [Header("Environment & PBR")]
        public Texture duskHdriTexture;
        public Texture nightHdriTexture;
        public PbrTextureSet asphaltPbr;
        public PbrTextureSet sidewalkPbr;
        public PbrTextureSet curbPbr;
        public PbrTextureSet brickPbr;

        [Header("Shader & Material Templates")]
        public Shader urpLitShader;
        public Shader skyboxPanoramicShader;
        public Shader urpParticlesUnlitShader;
        public Material urpLitTemplateMaterial;
        public Material urpEmissiveTemplateMaterial;
        public Material skyboxPanoramicTemplateMaterial;
        public Material urpParticlesUnlitTemplateMaterial;

        [Header("Audio")]
        public AudioClip cityAmbienceClip;
        public AudioClip rainAmbienceClip;
        public List<AudioClip> footstepClips = new List<AudioClip>();
        public AudioClip interactClip;
        public AudioClip uiToggleClip;
        public AudioClip gunshotClip;

        private static RealisticAssetCatalog s_activeCatalog;

        private const string StepPrefix = "ConcreteStep_";

        // Short heel impact followed by a softer sole scuff for packs without concrete steps.
        private static AudioClip CreateFootstep(int variant)
        {
            const int rate = 22050;
            var samples = new float[rate / 5];
            var random = new System.Random(135 + variant);
            float grit = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate;
                grit = 0.72f * grit + 0.28f * (float)(random.NextDouble() * 2 - 1);
                float thud = Mathf.Sin(2 * Mathf.PI * (108 + 11 * variant) * t);
                samples[i] = (0.55f * thud + grit) * Mathf.Exp(-36f * t)
                    + 0.42f * grit * Mathf.Exp(-55f * Mathf.Abs(t - 0.065f));
            }
            var clip = AudioClip.Create(StepPrefix + variant, samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private void RestoreProceduralSteps()
        {
            // Unity persists the generated sub-asset's name but not AudioClip.Create's PCM.
            // Rebuild only our procedural variants, leaving imported audio untouched.
            for (int i = 0; footstepClips != null && i < footstepClips.Count; i++)
            {
                var step = footstepClips[i];
                if (step && step.samples == 0 && step.name.StartsWith(StepPrefix, StringComparison.Ordinal) &&
                    int.TryParse(step.name.Substring(StepPrefix.Length), out int variant))
                    footstepClips[i] = CreateFootstep(variant);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RestorePreloadedSteps()
        {
            // With scene reload disabled the catalog may already be resident in Edit Mode.
            if (s_activeCatalog) s_activeCatalog.RestoreProceduralSteps();
        }

        private void OnEnable()
        {
            if (Application.isPlaying) RestoreProceduralSteps();
            if (IsPopulated || s_activeCatalog == null)
            {
                s_activeCatalog = this;
            }
        }

        public bool HasCoreAnimationClips =>
            idleClip != null &&
            walkClip != null &&
            runClip != null &&
            jumpClip != null &&
            inAirClip != null &&
            landClip != null &&
            crouchIdleClip != null &&
            crouchWalkClip != null &&
            rifleAimIdleClip != null &&
            rifleFireClip != null;

        public bool HasAllAnimationClips =>
            HasCoreAnimationClips &&
            pistolIdleClip != null &&
            pistolShootClip != null &&
            pistolReloadClip != null &&
            drivingLoopClip != null;

        public int CountLoadedAnimationClips()
        {
            int count = 0;
            if (idleClip != null) count++;
            if (walkClip != null) count++;
            if (runClip != null) count++;
            if (jumpClip != null) count++;
            if (inAirClip != null) count++;
            if (landClip != null) count++;
            if (crouchIdleClip != null) count++;
            if (crouchWalkClip != null) count++;
            if (rifleAimIdleClip != null) count++;
            if (rifleFireClip != null) count++;
            if (pistolIdleClip != null) count++;
            if (pistolShootClip != null) count++;
            if (pistolReloadClip != null) count++;
            if (drivingLoopClip != null) count++;
            return count;
        }

        public bool IsPopulated =>
            playerCharacterPrefab != null &&
            footstepClips != null && footstepClips.Exists(step => step != null) &&
            HasCoreAnimationClips &&
            modularApartmentPrefab != null &&
            commercialBuildingPrefabs != null && commercialBuildingPrefabs.Count > 0 &&
            sedanPrefab != null && sportsCoupePrefab != null && policeCarPrefab != null;

        public bool HasShaderTemplates =>
            (urpLitTemplateMaterial != null || urpLitShader != null) &&
            (skyboxPanoramicTemplateMaterial != null || skyboxPanoramicShader != null);

        public bool HasCompleteBakedTemplates =>
            urpLitShader != null &&
            skyboxPanoramicShader != null &&
            urpParticlesUnlitShader != null &&
            urpLitTemplateMaterial != null &&
            urpLitTemplateMaterial.shader != null &&
            urpEmissiveTemplateMaterial != null &&
            urpEmissiveTemplateMaterial.shader != null &&
            skyboxPanoramicTemplateMaterial != null &&
            skyboxPanoramicTemplateMaterial.shader != null &&
            urpParticlesUnlitTemplateMaterial != null &&
            urpParticlesUnlitTemplateMaterial.shader != null;

        public int CountLoadedVehicles()
        {
            int count = 0;
            if (sedanPrefab != null) count++;
            if (sportsCoupePrefab != null) count++;
            if (policeCarPrefab != null) count++;
            if (armoredPolicePrefab != null) count++;
            return count;
        }

        public static RealisticAssetCatalog LoadOrCreateRuntime()
        {
            var catalog = Resources.Load<RealisticAssetCatalog>(RealisticAssetPaths.CatalogResourceName);
            if (catalog != null && catalog.IsPopulated)
            {
#if UNITY_EDITOR
                if (!catalog.HasCompleteBakedTemplates)
                {
                    catalog.PopulateShaderTemplatesInEditor();
                }
#endif
                s_activeCatalog = catalog;
                return catalog;
            }

            var runtimeCatalog = CreateInstance<RealisticAssetCatalog>();
            runtimeCatalog.name = "RealisticAssetCatalog_Runtime";
#if UNITY_EDITOR
            runtimeCatalog.PopulateFromEditorAssets();
#endif
            s_activeCatalog = runtimeCatalog;
            return runtimeCatalog;
        }

        private static RealisticAssetCatalog ResolveActiveCatalog(RealisticAssetCatalog explicitCatalog)
        {
            if (explicitCatalog != null)
            {
                s_activeCatalog = explicitCatalog;
                return explicitCatalog;
            }

            if (s_activeCatalog != null)
            {
                return s_activeCatalog;
            }

            var loaded = Resources.Load<RealisticAssetCatalog>(RealisticAssetPaths.CatalogResourceName);
            if (loaded != null)
            {
                s_activeCatalog = loaded;
            }
            return loaded;
        }

        public static Material CreateSkyboxMaterial(
            Texture hdriTexture,
            float exposure = 1.05f,
            float rotation = 115f,
            RealisticAssetCatalog catalog = null)
        {
            var activeCatalog = ResolveActiveCatalog(catalog);
            Material skyMat = null;

            if (activeCatalog != null && activeCatalog.skyboxPanoramicTemplateMaterial != null)
            {
                skyMat = new Material(activeCatalog.skyboxPanoramicTemplateMaterial)
                {
                    name = "Mat_NeonDistrict_Skybox"
                };
            }
            else if (activeCatalog != null && activeCatalog.skyboxPanoramicShader != null)
            {
                skyMat = new Material(activeCatalog.skyboxPanoramicShader)
                {
                    name = "Mat_NeonDistrict_Skybox"
                };
            }
            else
            {
                var skyShader = Shader.Find("Skybox/Panoramic");
                if (skyShader != null)
                {
                    skyMat = new Material(skyShader)
                    {
                        name = "Mat_NeonDistrict_Skybox"
                    };
                }
            }

            if (skyMat == null)
            {
                return null;
            }

            Texture resolvedTexture = hdriTexture != null
                ? hdriTexture
                : (activeCatalog != null ? activeCatalog.duskHdriTexture : null);
            if (resolvedTexture != null)
            {
                skyMat.SetTexture("_MainTex", resolvedTexture);
            }
            skyMat.SetFloat("_Exposure", exposure);
            skyMat.SetFloat("_Rotation", rotation);
            return skyMat;
        }

        public static Material CreateUrpPbrMaterial(
            string matName,
            PbrTextureSet set,
            Vector2 tiling,
            float smoothness,
            Color tint,
            float bumpScale = 1.0f,
            RealisticAssetCatalog catalog = null)
        {
            var activeCatalog = ResolveActiveCatalog(catalog);
            Material mat;
            if (activeCatalog != null && activeCatalog.urpLitTemplateMaterial != null)
            {
                mat = new Material(activeCatalog.urpLitTemplateMaterial) { name = matName };
            }
            else if (activeCatalog != null && activeCatalog.urpLitShader != null)
            {
                mat = new Material(activeCatalog.urpLitShader) { name = matName };
            }
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader == null) return null;
                mat = new Material(shader) { name = matName };
            }

            // Reset inherited template textures/keywords before applying this material's PBR maps
            mat.SetTexture("_BaseMap", null);
            mat.SetTexture("_BumpMap", null);
            mat.SetTexture("_OcclusionMap", null);
            mat.SetTexture("_MetallicGlossMap", null);
            mat.DisableKeyword("_NORMALMAP");
            mat.DisableKeyword("_METALLICSPECGLOSSMAP");
            mat.DisableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", Color.black);

            mat.SetColor("_BaseColor", tint);
            mat.SetFloat("_Metallic", 0.0f);
            mat.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));

            if (set.albedo != null)
            {
                mat.SetTexture("_BaseMap", set.albedo);
                mat.SetTextureScale("_BaseMap", tiling);
            }

            if (set.normal != null)
            {
                mat.SetTexture("_BumpMap", set.normal);
                mat.SetTextureScale("_BumpMap", tiling);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.EnableKeyword("_NORMALMAP");
            }

            if (set.occlusion != null)
            {
                mat.SetTexture("_OcclusionMap", set.occlusion);
                mat.SetTextureScale("_OcclusionMap", tiling);
                mat.SetFloat("_OcclusionStrength", 0.85f);
            }

            if (set.roughness != null && set.roughness.isReadable)
            {
                var gloss = BuildSmoothnessFromRoughness(set.roughness);
                if (gloss != null)
                {
                    mat.SetTexture("_MetallicGlossMap", gloss);
                    mat.SetTextureScale("_MetallicGlossMap", tiling);
                    mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                }
            }

            return mat;
        }

        public static Material CreateEmissiveMaterial(
            string matName,
            Color baseColor,
            Color emissionColor,
            float intensity,
            RealisticAssetCatalog catalog = null)
        {
            var activeCatalog = ResolveActiveCatalog(catalog);
            Material mat;
            if (activeCatalog != null && activeCatalog.urpEmissiveTemplateMaterial != null)
            {
                mat = new Material(activeCatalog.urpEmissiveTemplateMaterial) { name = matName };
            }
            else if (activeCatalog != null && activeCatalog.urpLitTemplateMaterial != null)
            {
                mat = new Material(activeCatalog.urpLitTemplateMaterial) { name = matName };
            }
            else if (activeCatalog != null && activeCatalog.urpLitShader != null)
            {
                mat = new Material(activeCatalog.urpLitShader) { name = matName };
            }
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader == null) return null;
                mat = new Material(shader) { name = matName };
            }

            mat.SetTexture("_BaseMap", null);
            mat.SetTexture("_BumpMap", null);
            mat.SetTexture("_OcclusionMap", null);
            mat.SetTexture("_MetallicGlossMap", null);
            mat.DisableKeyword("_NORMALMAP");
            mat.DisableKeyword("_METALLICSPECGLOSSMAP");

            mat.SetColor("_BaseColor", baseColor);
            mat.SetFloat("_Metallic", 0.0f);
            mat.SetFloat("_Smoothness", 0.65f);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emissionColor * Mathf.Max(2.5f, intensity));
            return mat;
        }

        public static Material CreateRainParticleMaterial(RealisticAssetCatalog catalog = null)
        {
            var activeCatalog = ResolveActiveCatalog(catalog);
            Material mat = null;

            if (activeCatalog != null && activeCatalog.urpParticlesUnlitTemplateMaterial != null)
            {
                mat = new Material(activeCatalog.urpParticlesUnlitTemplateMaterial)
                {
                    name = "Mat_NeonRain_Particles"
                };
            }
            else if (activeCatalog != null && activeCatalog.urpParticlesUnlitShader != null)
            {
                mat = new Material(activeCatalog.urpParticlesUnlitShader)
                {
                    name = "Mat_NeonRain_Particles"
                };
            }
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                    ?? Shader.Find("Particles/Standard Unlit")
                    ?? Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Universal Render Pipeline/Lit")
                    ?? Shader.Find("Standard");
                if (shader != null)
                {
                    mat = new Material(shader) { name = "Mat_NeonRain_Particles" };
                }
            }

            if (mat == null) return null;

            Color rainTint = new Color(0.72f, 0.88f, 1.0f, 0.42f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", rainTint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", rainTint);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", new Color(0.55f, 0.80f, 1.0f) * 1.4f);
            }
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return mat;
        }

        private static Texture2D BuildSmoothnessFromRoughness(Texture2D roughness)
        {
            try
            {
                int w = Mathf.Min(roughness.width, 512);
                int h = Mathf.Min(roughness.height, 512);
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, true);
                var pixels = new Color32[w * h];
                for (int y = 0; y < h; y++)
                {
                    float v = (y + 0.5f) / h;
                    for (int x = 0; x < w; x++)
                    {
                        float u = (x + 0.5f) / w;
                        float r = roughness.GetPixelBilinear(u, v).r;
                        byte smoothByte = (byte)Mathf.Clamp(Mathf.RoundToInt((1f - r) * 255f), 0, 255);
                        pixels[y * w + x] = new Color32(0, 0, 0, smoothByte);
                    }
                }
                tex.SetPixels32(pixels);
                tex.Apply(true, true);
                return tex;
            }
            catch
            {
                return null;
            }
        }

#if UNITY_EDITOR
        public void PopulateFromEditorAssets()
        {
            modularApartmentPrefab = LoadAsset<GameObject>(RealisticAssetPaths.ModularApartment);

            commercialBuildingPrefabs = new List<GameObject>();
            foreach (var p in RealisticAssetPaths.CommercialBuildings)
            {
                var go = LoadAsset<GameObject>(p);
                if (go != null) commercialBuildingPrefabs.Add(go);
            }

            downtownBuildingPrefabs = new List<GameObject>();
            foreach (var p in RealisticAssetPaths.DowntownBuildings)
            {
                var go = LoadAsset<GameObject>(p);
                if (go != null) downtownBuildingPrefabs.Add(go);
            }

            playerCharacterPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PlayerCharacter);
            locomotionAvatar = LoadAvatarFromAsset(RealisticAssetPaths.LocomotionAvatar)
                               ?? LoadAvatarFromAsset(RealisticAssetPaths.PlayerCharacter);

            idleClip = LoadFirstClip(RealisticAssetPaths.ClipIdle)
                       ?? LoadFirstClip(RealisticAssetPaths.ClipIdleFallback)
                       ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Idle_Loop");
            walkClip = LoadFirstClip(RealisticAssetPaths.ClipWalk)
                       ?? LoadFirstClip(RealisticAssetPaths.ClipWalkFallback)
                       ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Walk_Loop");
            runClip = LoadFirstClip(RealisticAssetPaths.ClipRun)
                      ?? LoadFirstClip(RealisticAssetPaths.ClipRunFallback);
            jumpClip = LoadFirstClip(RealisticAssetPaths.ClipJump)
                       ?? LoadFirstClip(RealisticAssetPaths.ClipJumpFallback)
                       ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Jump_Start");
            inAirClip = LoadFirstClip(RealisticAssetPaths.ClipInAir)
                        ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Jump_Loop");
            landClip = LoadFirstClip(RealisticAssetPaths.ClipLand)
                       ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Jump_Land");
            crouchIdleClip = LoadFirstClip(RealisticAssetPaths.ClipCrouchIdle)
                             ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Crouch_Idle_Loop");
            crouchWalkClip = LoadFirstClip(RealisticAssetPaths.ClipCrouchWalk)
                             ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Crouch_Fwd_Loop");
            rifleAimIdleClip = LoadFirstClip(RealisticAssetPaths.ClipRifleAimIdle);
            rifleFireClip = LoadFirstClip(RealisticAssetPaths.ClipRifleFire)
                            ?? LoadFirstClip(RealisticAssetPaths.ClipRifleFireFallback);

            pistolIdleClip = LoadNamedClip(RealisticAssetPaths.Ual1Library, "Pistol_Idle_Loop")
                             ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Pistol_Aim_Neutral");
            pistolShootClip = LoadNamedClip(RealisticAssetPaths.Ual1Library, "Pistol_Shoot");
            pistolReloadClip = LoadNamedClip(RealisticAssetPaths.Ual1Library, "Pistol_Reload");
            drivingLoopClip = LoadNamedClip(RealisticAssetPaths.Ual1Library, "Driving_Loop")
                              ?? LoadNamedClip(RealisticAssetPaths.Ual1Library, "Sitting_Idle02_Loop");

            if (!HasAllAnimationClips)
            {
                PopulateMissingFallbackClips();
            }

            sedanPrefab = LoadAsset<GameObject>(RealisticAssetPaths.VehicleSedan);
            sportsCoupePrefab = LoadAsset<GameObject>(RealisticAssetPaths.VehicleSportsCoupe);
            policeCarPrefab = LoadAsset<GameObject>(RealisticAssetPaths.VehiclePoliceCar);
            armoredPolicePrefab = LoadAsset<GameObject>(RealisticAssetPaths.VehicleArmoredPolice);
            armoredPoliceWheelPrefab = LoadAsset<GameObject>(RealisticAssetPaths.VehicleArmoredWheel);

            riflePrefab = LoadAsset<GameObject>(RealisticAssetPaths.WeaponRifle);
            pistolPrefab = LoadAsset<GameObject>(RealisticAssetPaths.WeaponPistol);
            meleeBatPrefab = LoadAsset<GameObject>(RealisticAssetPaths.WeaponBat);

            safehouseGaragePrefab = LoadAsset<GameObject>(RealisticAssetPaths.SafehouseGarage);
            streetLampPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropStreetLamp);
            concreteBarrierPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropConcreteBarrier);
            fireHydrantPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropFireHydrant);
            trashCanPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropTrashCan);
            chainlinkFencePrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropChainlinkFence);
            militaryCratePrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropMilitaryCrate);
            ammoBoxPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropAmmoBox);
            utilityBoxPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropUtilityBox);
            toolCartPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropToolCart);
            lockerPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropLocker);
            bigShelfPrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropBigShelf);
            tablePrefab = LoadAsset<GameObject>(RealisticAssetPaths.PropTable);

            duskHdriTexture = LoadAsset<Texture>(RealisticAssetPaths.HdriDusk);
            nightHdriTexture = LoadAsset<Texture>(RealisticAssetPaths.HdriNight);

            asphaltPbr = LoadPbrSet(RealisticAssetPaths.AsphaltDiff, RealisticAssetPaths.AsphaltNor, RealisticAssetPaths.AsphaltRough, RealisticAssetPaths.AsphaltAo);
            sidewalkPbr = LoadPbrSet(RealisticAssetPaths.SidewalkDiff, RealisticAssetPaths.SidewalkNor, RealisticAssetPaths.SidewalkRough, RealisticAssetPaths.SidewalkAo);
            curbPbr = LoadPbrSet(RealisticAssetPaths.CurbDiff, RealisticAssetPaths.CurbNor, RealisticAssetPaths.CurbRough, RealisticAssetPaths.CurbAo);
            brickPbr = LoadPbrSet(RealisticAssetPaths.BrickDiff, RealisticAssetPaths.BrickNor, RealisticAssetPaths.BrickRough, RealisticAssetPaths.BrickAo);

            cityAmbienceClip = LoadAsset<AudioClip>(RealisticAssetPaths.AudioCityAmbience)
                               ?? LoadAsset<AudioClip>(RealisticAssetPaths.AudioCityAmbienceFallback);
            rainAmbienceClip = LoadAsset<AudioClip>(RealisticAssetPaths.AudioRainAmbience);
            if (!rainAmbienceClip)
            {
                UnityEditor.AssetDatabase.ImportAsset(RealisticAssetPaths.AudioRainAmbience, UnityEditor.ImportAssetOptions.ForceSynchronousImport);
                rainAmbienceClip = LoadAsset<AudioClip>(RealisticAssetPaths.AudioRainAmbience);
            }
            var steps = new List<AudioClip>();
            foreach (var p in RealisticAssetPaths.AudioFootsteps)
            {
                var clip = LoadAsset<AudioClip>(p);
                if (clip != null) steps.Add(clip);
            }
            if (steps.Count == 0 && footstepClips != null)
                steps.AddRange(footstepClips.FindAll(clip => clip && UnityEditor.AssetDatabase.Contains(clip)));
            if (steps.Count == 0)
            {
                bool persistent = UnityEditor.AssetDatabase.Contains(this);
                var embedded = persistent
                    ? UnityEditor.AssetDatabase.LoadAllAssetsAtPath(UnityEditor.AssetDatabase.GetAssetPath(this))
                    : Array.Empty<UnityEngine.Object>();
                for (int i = 0; i < 2; i++)
                {
                    var step = Array.Find(embedded, asset => asset is AudioClip && asset.name == StepPrefix + i) as AudioClip;
                    if (!step)
                    {
                        step = CreateFootstep(i);
                        if (persistent) UnityEditor.AssetDatabase.AddObjectToAsset(step, this);
                    }
                    steps.Add(step);
                }
            }
            footstepClips = steps;
            interactClip = LoadAsset<AudioClip>(RealisticAssetPaths.AudioInteract);
            uiToggleClip = LoadAsset<AudioClip>(RealisticAssetPaths.AudioUiToggle);
            gunshotClip = LoadAsset<AudioClip>(RealisticAssetPaths.AudioGunshot);

            PopulateShaderTemplatesInEditor();
            s_activeCatalog = this;
        }

        public void PopulateShaderTemplatesInEditor()
        {
            urpLitShader = Shader.Find("Universal Render Pipeline/Lit")
                ?? UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader")
                ?? Shader.Find("Standard");
            skyboxPanoramicShader = Shader.Find("Skybox/Panoramic");
            if (skyboxPanoramicShader == null &&
                RenderSettings.skybox != null &&
                RenderSettings.skybox.shader != null &&
                string.Equals(RenderSettings.skybox.shader.name, "Skybox/Panoramic", StringComparison.Ordinal))
            {
                skyboxPanoramicShader = RenderSettings.skybox.shader;
            }
            urpParticlesUnlitShader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.unity.render-pipelines.universal/Shaders/Particles/ParticlesUnlit.shader")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? urpLitShader;

            bool isPersistentAsset = UnityEditor.AssetDatabase.Contains(this);
            string assetPath = isPersistentAsset ? UnityEditor.AssetDatabase.GetAssetPath(this) : null;

            if (urpLitShader != null)
            {
                urpLitTemplateMaterial = EnsureTemplateMaterial(
                    urpLitTemplateMaterial, "Template_URP_Lit", urpLitShader, isPersistentAsset, assetPath);
                if (urpLitTemplateMaterial != null)
                {
                    urpLitTemplateMaterial.SetColor("_BaseColor", Color.white);
                    urpLitTemplateMaterial.SetFloat("_Metallic", 0.0f);
                    urpLitTemplateMaterial.SetFloat("_Smoothness", 0.5f);
                    urpLitTemplateMaterial.SetFloat("_BumpScale", 1.0f);
                    if (asphaltPbr.normal != null)
                    {
                        urpLitTemplateMaterial.SetTexture("_BumpMap", asphaltPbr.normal);
                        urpLitTemplateMaterial.EnableKeyword("_NORMALMAP");
                    }
                    if (asphaltPbr.occlusion != null)
                    {
                        urpLitTemplateMaterial.SetTexture("_OcclusionMap", asphaltPbr.occlusion);
                        urpLitTemplateMaterial.SetFloat("_OcclusionStrength", 0.85f);
                    }
                    if (isPersistentAsset) UnityEditor.EditorUtility.SetDirty(urpLitTemplateMaterial);
                }

                urpEmissiveTemplateMaterial = EnsureTemplateMaterial(
                    urpEmissiveTemplateMaterial, "Template_URP_Emissive", urpLitShader, isPersistentAsset, assetPath);
                if (urpEmissiveTemplateMaterial != null)
                {
                    urpEmissiveTemplateMaterial.SetColor("_BaseColor", Color.white);
                    urpEmissiveTemplateMaterial.SetFloat("_Metallic", 0.0f);
                    urpEmissiveTemplateMaterial.SetFloat("_Smoothness", 0.65f);
                    urpEmissiveTemplateMaterial.EnableKeyword("_EMISSION");
                    urpEmissiveTemplateMaterial.SetColor("_EmissionColor", Color.white * 2.5f);
                    if (isPersistentAsset) UnityEditor.EditorUtility.SetDirty(urpEmissiveTemplateMaterial);
                }
            }

            if (skyboxPanoramicShader != null)
            {
                skyboxPanoramicTemplateMaterial = EnsureTemplateMaterial(
                    skyboxPanoramicTemplateMaterial, "Template_Skybox_Panoramic", skyboxPanoramicShader, isPersistentAsset, assetPath);
                if (skyboxPanoramicTemplateMaterial != null)
                {
                    if (duskHdriTexture != null)
                    {
                        skyboxPanoramicTemplateMaterial.SetTexture("_MainTex", duskHdriTexture);
                    }
                    skyboxPanoramicTemplateMaterial.SetFloat("_Exposure", 1.05f);
                    skyboxPanoramicTemplateMaterial.SetFloat("_Rotation", 115f);
                    if (isPersistentAsset) UnityEditor.EditorUtility.SetDirty(skyboxPanoramicTemplateMaterial);
                }
            }

            if (urpParticlesUnlitShader != null)
            {
                urpParticlesUnlitTemplateMaterial = EnsureTemplateMaterial(
                    urpParticlesUnlitTemplateMaterial, "Template_URP_Particle", urpParticlesUnlitShader, isPersistentAsset, assetPath);
                if (urpParticlesUnlitTemplateMaterial != null)
                {
                    Color rainTint = new Color(0.72f, 0.88f, 1.0f, 0.42f);
                    if (urpParticlesUnlitTemplateMaterial.HasProperty("_BaseColor"))
                        urpParticlesUnlitTemplateMaterial.SetColor("_BaseColor", rainTint);
                    if (urpParticlesUnlitTemplateMaterial.HasProperty("_Color"))
                        urpParticlesUnlitTemplateMaterial.SetColor("_Color", rainTint);
                    if (urpParticlesUnlitTemplateMaterial.HasProperty("_Surface"))
                        urpParticlesUnlitTemplateMaterial.SetFloat("_Surface", 1f);
                    if (urpParticlesUnlitTemplateMaterial.HasProperty("_Blend"))
                        urpParticlesUnlitTemplateMaterial.SetFloat("_Blend", 0f);
                    if (urpParticlesUnlitTemplateMaterial.HasProperty("_SrcBlend"))
                        urpParticlesUnlitTemplateMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    if (urpParticlesUnlitTemplateMaterial.HasProperty("_DstBlend"))
                        urpParticlesUnlitTemplateMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    if (urpParticlesUnlitTemplateMaterial.HasProperty("_ZWrite"))
                        urpParticlesUnlitTemplateMaterial.SetFloat("_ZWrite", 0f);
                    urpParticlesUnlitTemplateMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    urpParticlesUnlitTemplateMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                    if (isPersistentAsset) UnityEditor.EditorUtility.SetDirty(urpParticlesUnlitTemplateMaterial);
                }
            }
        }

        private Material EnsureTemplateMaterial(
            Material current,
            string templateName,
            Shader shader,
            bool isPersistentAsset,
            string assetPath)
        {
            if (shader == null) return current;

            Material mat = current;
            if (isPersistentAsset && !string.IsNullOrEmpty(assetPath))
            {
                if (mat == null || UnityEditor.AssetDatabase.GetAssetPath(mat) != assetPath)
                {
                    mat = null;
                    var subAssets = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(assetPath);
                    if (subAssets != null)
                    {
                        for (int i = 0; i < subAssets.Length; i++)
                        {
                            if (subAssets[i] is Material existingMat &&
                                string.Equals(existingMat.name, templateName, StringComparison.Ordinal))
                            {
                                mat = existingMat;
                                break;
                            }
                        }
                    }
                }
            }

            if (mat == null)
            {
                mat = new Material(shader) { name = templateName, hideFlags = HideFlags.None };
                if (isPersistentAsset)
                {
                    UnityEditor.AssetDatabase.AddObjectToAsset(mat, this);
                }
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            return mat;
        }

        // The curated mount omits Starter, Mixamo, Rifle and UAL1. Its Generic
        // FBXs target other skeletons, so use retargetable muscle curves on SWAT.
        private void PopulateMissingFallbackClips()
        {
            bool persistent = UnityEditor.AssetDatabase.Contains(this);
            var embedded = persistent
                ? UnityEditor.AssetDatabase.LoadAllAssetsAtPath(UnityEditor.AssetDatabase.GetAssetPath(this))
                : Array.Empty<UnityEngine.Object>();
            bool addedAny = false;

            void Motion(
                ref AnimationClip slot,
                string action,
                float duration,
                float stride = 0f,
                float bend = 0f,
                float lift = 0f,
                float leftArmDown = -1.06f,
                float rightArmDown = -0.96f,
                float leftArmFwd = 0.22f,
                float rightArmFwd = 0.42f,
                float leftElbow = 0.42f,
                float rightElbow = 0.08f,
                float leftSwingScale = 0.7f,
                float rightSwingScale = 0.25f,
                float recoil = 0f,
                bool gripRightHand = true)
            {
                if (slot) return;
                string clipName = "DistrictFallback_" + action;
                var clip = Array.Find(embedded, asset => asset is AnimationClip && asset.name == clipName) as AnimationClip;
                if (!clip)
                {
                    clip = new AnimationClip { name = clipName, frameRate = 60 };
                    if (persistent)
                    {
                        UnityEditor.AssetDatabase.AddObjectToAsset(clip, this);
                        addedAny = true;
                    }
                }
                clip.ClearCurves();
                void Muscle(string property, float start, float middle, float end)
                {
                    clip.SetCurve("", typeof(Animator), property, new AnimationCurve(
                        new Keyframe(0, start), new Keyframe(duration * .5f, middle), new Keyframe(duration, end)));
                }

                Muscle("Spine Front-Back", -bend * .3f, -bend * .3f - .035f + recoil * .35f, -bend * .3f);
                foreach (bool left in new[] { true, false })
                {
                    string side = left ? "Left " : "Right ";
                    float swing = left ? stride : -stride;
                    float thigh = bend + lift;
                    Muscle(side + "Upper Leg Front-Back", thigh + swing, thigh - swing, thigh + swing);
                    Muscle(side + "Lower Leg Stretch", -thigh - Mathf.Max(0, swing),
                        -thigh + Mathf.Min(0, swing), -thigh - Mathf.Max(0, swing));

                    float shoulderDown = left ? -0.65f : -0.60f;
                    float armDown = left ? leftArmDown : rightArmDown;
                    float armFwd = left ? leftArmFwd : rightArmFwd;
                    float armSwing = swing * (left ? leftSwingScale : rightSwingScale);
                    float elbow = left ? leftElbow : rightElbow;
                    float armRecoil = left ? recoil * 0.22f : recoil * 0.35f;
                    float breathe = stride == 0f && recoil == 0f ? 0.025f : 0f;

                    Muscle(side + "Shoulder Down-Up", shoulderDown, shoulderDown + breathe, shoulderDown);
                    Muscle(side + "Shoulder Front-Back", armFwd * 0.32f, armFwd * 0.32f, armFwd * 0.32f);
                    Muscle(side + "Arm Down-Up", armDown, Mathf.Min(-0.55f, armDown + breathe + armRecoil), armDown);
                    Muscle(side + "Arm Front-Back", armFwd - armSwing, armFwd + armSwing, armFwd - armSwing);
                    Muscle(side + "Forearm Stretch", elbow, elbow - Mathf.Abs(recoil) * 0.45f, elbow);
                }

                if (gripRightHand)
                {
                    foreach (string finger in new[] { "Index", "Middle", "Ring", "Little" })
                    {
                        Muscle("Right " + finger + " 1 Stretched", -0.65f, -0.65f, -0.65f);
                        Muscle("Right " + finger + " 2 Stretched", -0.65f, -0.65f, -0.65f);
                    }
                    Muscle("Right Thumb 1 Stretched", -0.25f, -0.25f, -0.25f);
                    Muscle("Right Thumb 2 Stretched", -0.25f, -0.25f, -0.25f);
                }

                if (persistent) UnityEditor.EditorUtility.SetDirty(clip);
                slot = clip;
            }

            Motion(ref idleClip, "Idle", 2f);
            Motion(ref walkClip, "Walk", 1f, stride: .28f,
                leftArmDown: -1.04f, rightArmDown: -0.94f, leftArmFwd: 0.24f, rightArmFwd: 0.44f, leftElbow: 0.35f, rightElbow: 0.05f);
            Motion(ref runClip, "Run", .65f, stride: .48f, bend: .12f,
                leftArmDown: -0.96f, rightArmDown: -0.90f, leftArmFwd: 0.34f, rightArmFwd: 0.48f, leftElbow: 0.05f, rightElbow: -0.05f);
            Motion(ref jumpClip, "Jump", .45f, stride: .22f, lift: .32f,
                leftArmDown: -0.86f, rightArmDown: -0.84f, leftArmFwd: 0.38f, rightArmFwd: 0.48f, leftElbow: 0.18f, rightElbow: 0.06f);
            Motion(ref inAirClip, "InAir", .4f, lift: .22f,
                leftArmDown: -0.82f, rightArmDown: -0.82f, leftArmFwd: 0.42f, rightArmFwd: 0.50f, leftElbow: 0.12f, rightElbow: 0.04f);
            Motion(ref landClip, "Land", .3f, bend: .28f,
                leftArmDown: -0.92f, rightArmDown: -0.88f, leftArmFwd: 0.36f, rightArmFwd: 0.48f, leftElbow: 0.16f, rightElbow: 0.04f, recoil: -.17f);
            Motion(ref crouchIdleClip, "CrouchIdle", 1.8f, bend: .55f,
                leftArmDown: -0.96f, rightArmDown: -0.92f, leftArmFwd: 0.38f, rightArmFwd: 0.52f, leftElbow: 0.15f, rightElbow: -0.02f);
            Motion(ref crouchWalkClip, "CrouchWalk", 1.2f, stride: .18f, bend: .55f,
                leftArmDown: -0.96f, rightArmDown: -0.92f, leftArmFwd: 0.38f, rightArmFwd: 0.52f, leftElbow: 0.15f, rightElbow: -0.02f);
            Motion(ref rifleAimIdleClip, "RifleAimIdle", 1.6f,
                leftArmDown: -0.78f, rightArmDown: -0.74f, leftArmFwd: 0.68f, rightArmFwd: 0.62f, leftElbow: 0.05f, rightElbow: -0.18f);
            Motion(ref rifleFireClip, "RifleFire", .15f,
                leftArmDown: -0.78f, rightArmDown: -0.74f, leftArmFwd: 0.68f, rightArmFwd: 0.62f, leftElbow: 0.05f, rightElbow: -0.18f, recoil: .14f);
            Motion(ref pistolIdleClip, "PistolIdle", 1.5f,
                leftArmDown: -0.82f, rightArmDown: -0.72f, leftArmFwd: 0.62f, rightArmFwd: 0.78f, leftElbow: 0.12f, rightElbow: 0.38f);
            Motion(ref pistolShootClip, "PistolShoot", .22f,
                leftArmDown: -0.82f, rightArmDown: -0.72f, leftArmFwd: 0.62f, rightArmFwd: 0.78f, leftElbow: 0.12f, rightElbow: 0.38f, recoil: .2f);
            Motion(ref pistolReloadClip, "PistolReload", 1.3f,
                leftArmDown: -0.88f, rightArmDown: -0.84f, leftArmFwd: 0.52f, rightArmFwd: 0.55f, leftElbow: 0.10f, rightElbow: -0.05f, recoil: -.4f);
            Motion(ref drivingLoopClip, "DrivingLoop", 2f, lift: .72f,
                leftArmDown: -0.82f, rightArmDown: -0.82f, leftArmFwd: 0.66f, rightArmFwd: 0.66f, leftElbow: 0.22f, rightElbow: 0.22f);

            if (persistent && addedAny)
            {
                UnityEditor.EditorUtility.SetDirty(this);
                UnityEditor.AssetDatabase.SaveAssets();
            }
        }

        private static T LoadAsset<T>(string path) where T : UnityEngine.Object
        {
            return UnityEditor.AssetDatabase.LoadAssetAtPath<T>(path);
        }

        private static PbrTextureSet LoadPbrSet(string diff, string nor, string rough, string ao)
        {
            return new PbrTextureSet
            {
                albedo = LoadAsset<Texture2D>(diff),
                normal = LoadAsset<Texture2D>(nor),
                roughness = LoadAsset<Texture2D>(rough),
                occlusion = LoadAsset<Texture2D>(ao)
            };
        }

        private static Avatar LoadAvatarFromAsset(string path)
        {
            var assets = UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path);
            if (assets == null) return null;
            foreach (var obj in assets)
            {
                if (obj is Avatar avatar) return avatar;
            }
            return null;
        }

        private static AnimationClip LoadFirstClip(string path)
        {
            var clip = FindFirstClip(UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path));
            if (clip != null) return clip;
            return FindFirstClip(UnityEditor.AssetDatabase.LoadAllAssetRepresentationsAtPath(path));
        }

        private static AnimationClip FindFirstClip(UnityEngine.Object[] assets)
        {
            if (assets == null) return null;
            foreach (var obj in assets)
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                {
                    return clip;
                }
            }
            return null;
        }

        private static AnimationClip LoadNamedClip(string path, string clipName)
        {
            var clip = FindNamedClip(UnityEditor.AssetDatabase.LoadAllAssetsAtPath(path), clipName);
            if (clip != null) return clip;
            return FindNamedClip(UnityEditor.AssetDatabase.LoadAllAssetRepresentationsAtPath(path), clipName);
        }

        private static AnimationClip FindNamedClip(UnityEngine.Object[] assets, string clipName)
        {
            if (assets == null || string.IsNullOrEmpty(clipName)) return null;
            AnimationClip partialMatch = null;
            string pipeSuffix = "|" + clipName;
            foreach (var obj in assets)
            {
                if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.Equals(clip.name, clipName, StringComparison.OrdinalIgnoreCase) ||
                        clip.name.EndsWith(pipeSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        return clip;
                    }
                    if (partialMatch == null &&
                        clip.name.IndexOf(clipName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        partialMatch = clip;
                    }
                }
            }
            return partialMatch;
        }
#endif
    }
}
