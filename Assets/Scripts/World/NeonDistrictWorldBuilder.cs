using System.Collections.Generic;
using NeonDistrict.Core.Models;
using UnityEngine;

namespace NeonDistrict.World
{
    public sealed class WorldBuildResult
    {
        public GameObject WorldRoot;
        public RealisticAssetCatalog Catalog;
        public Vector3 PlayerSpawnPoint;
        public Vector3 SafehouseInteriorPoint;
        public Dictionary<string, Transform> DistrictAnchors = new Dictionary<string, Transform>();
        public int SpawnedBuildingsCount;
        public int SpawnedVehiclesCount;
        public int SpawnedPropsCount;
        public Bounds WorldBounds;
        public DynamicWeatherLightingController WeatherController;
        public Material AsphaltMaterial;
        public List<Material> NeonEmissiveMaterials = new List<Material>();
        public List<Light> StreetLights = new List<Light>();
        public Transform RainAnchor;
    }

    public static partial class NeonDistrictWorldBuilder
    {
        public const string WorldRootName = "NeonDistrict_World";
        public const float WorldSize = 200f;
        public const float HalfWorldSize = 100f;
        public const float RoadWidth = 16f;
        public const float HalfRoadWidth = 8f;
        public const float SidewalkHeight = 0.12f;

        public const string AnchorCommercial = "CommercialPlaza";
        public const string AnchorResidential = "ResidentialAlleys";
        public const string AnchorIndustrial = "IndustrialDock";
        public const string AnchorSafehouse = "SafehouseGarage";

        public static WorldBuildResult BuildWorld(RealisticAssetCatalog catalog, bool destroyExisting = true)
        {
            if (catalog == null)
            {
                catalog = RealisticAssetCatalog.LoadOrCreateRuntime();
            }

            if (destroyExisting)
            {
                var existing = GameObject.Find(WorldRootName);
                if (existing != null)
                {
                    if (Application.isPlaying)
                        Object.Destroy(existing);
                    else
                        Object.DestroyImmediate(existing);
                }
            }

            var root = new GameObject(WorldRootName);
            var result = new WorldBuildResult
            {
                WorldRoot = root,
                Catalog = catalog,
                PlayerSpawnPoint = new Vector3(0f, 0.05f, -14f),
                SafehouseInteriorPoint = new Vector3(34f, SidewalkHeight + 0.08f, -30f),
                WorldBounds = new Bounds(Vector3.zero, new Vector3(WorldSize, 60f, WorldSize))
            };

            // Layout uses the catalog's PBR sets directly. Keep its selection local to this build.
            var refinement = root.AddComponent<DistrictVisualRefinement>();
            var streetCatalog = refinement.StreetCatalog(catalog);
            var patterns = new GameObject("StreetPatterns");
            patterns.SetActive(false);
            try
            {
                PrepareStreetPatterns(patterns.transform, streetCatalog, refinement);
                result.Catalog = streetCatalog;
                BuildVisualDistrict(result);
                result.AsphaltMaterial.enableInstancing = true;
                foreach (var neon in result.NeonEmissiveMaterials) neon.enableInstancing = true;
            }
            finally
            {
                result.Catalog = catalog;
                if (Application.isPlaying)
                {
                    Object.Destroy(patterns);
                    Object.Destroy(streetCatalog);
                }
                else
                {
                    Object.DestroyImmediate(patterns);
                    Object.DestroyImmediate(streetCatalog);
                }
            }
            DistrictVisualRefinement.TryApply(root, catalog, out _);
            result.RainAnchor = CreateAnchor(root.transform, "Weather_RainAnchor", new Vector3(0f, 15f, 0f));
            var weatherController = root.AddComponent<DynamicWeatherLightingController>();
            weatherController.AutoDiscoverWorldTargets(root);
            weatherController.Initialize(catalog, result.RainAnchor, WeatherMode.ClearDusk);
            result.WeatherController = weatherController;
            ConfigureEnvironmentLighting(catalog);

            return result;
        }

        public static DynamicWeatherLightingController EnsureWeatherController(
            GameObject worldRoot,
            RealisticAssetCatalog catalog)
        {
            if (worldRoot == null) return null;
            var controller = worldRoot.GetComponent<DynamicWeatherLightingController>()
                             ?? worldRoot.GetComponentInChildren<DynamicWeatherLightingController>(true);
            if (controller == null)
            {
                controller = worldRoot.AddComponent<DynamicWeatherLightingController>();
            }
            DistrictVisualRefinement.TryApply(worldRoot, catalog, out _);
            controller.AutoDiscoverWorldTargets(worldRoot);
            controller.Initialize(catalog, controller.RainAnchor, controller.CurrentMode);
            ConfigureEnvironmentLighting(catalog);
            return controller;
        }

        public static void ConfigureEnvironmentLighting(RealisticAssetCatalog catalog)
        {
            var weather = DynamicWeatherLightingController.Instance;
            if (weather && weather.ActiveSkyboxMaterial && RenderSettings.skybox == weather.ActiveSkyboxMaterial)
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
                return;
            }
            if (catalog == null)
            {
                catalog = RealisticAssetCatalog.LoadOrCreateRuntime();
            }

            if (catalog != null && (catalog.duskHdriTexture != null || catalog.skyboxPanoramicTemplateMaterial != null))
            {
                var skyMat = RealisticAssetCatalog.CreateSkyboxMaterial(
                    catalog.duskHdriTexture,
                    exposure: 1.05f,
                    rotation: 115f,
                    catalog: catalog);
                if (skyMat != null)
                {
                    if (!DistrictVisualRefinement.Usable(skyMat.GetTexture("_MainTex")))
                        skyMat.SetTexture("_MainTex", DistrictVisualRefinement.Usable(catalog.nightHdriTexture)
                            ? catalog.nightHdriTexture : null);
                    RenderSettings.skybox = skyMat;
                    DynamicGI.UpdateEnvironment();
                }
            }

            if (RenderSettings.skybox) RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.17f, 0.20f, 0.27f);
            RenderSettings.fogDensity = 0.0042f;
        }

        private static void BuildRoadAndSidewalks(
            Transform parent,
            Material asphaltMat,
            Material sidewalkMat,
            Material curbMat)
        {
            var infra = CreateGroup(parent, "RoadAndSidewalks");

            // Main 200m x 200m asphalt roadbed with top surface at y = 0.0
            var roadBase = GameObject.CreatePrimitive(PrimitiveType.Cube);
            roadBase.name = "AsphaltRoadbed_200x200";
            roadBase.transform.SetParent(infra, false);
            roadBase.transform.position = new Vector3(0f, -0.5f, 0f);
            roadBase.transform.localScale = new Vector3(WorldSize, 1f, WorldSize);
            roadBase.GetComponent<Renderer>().sharedMaterial = asphaltMat;

            // 4 quadrant raised sidewalk slabs (y top = SidewalkHeight, clean separation from y=0 asphalt per G3D-19)
            float quadSpan = HalfWorldSize - HalfRoadWidth;
            float quadCenter = HalfRoadWidth + quadSpan * 0.5f;
            Vector2[] signs =
            {
                new Vector2(1f, 1f),   // NE Commercial
                new Vector2(-1f, 1f),  // NW Residential
                new Vector2(-1f, -1f), // SW Industrial
                new Vector2(1f, -1f)   // SE Safehouse
            };
            string[] names = { "Sidewalk_NE_Commercial", "Sidewalk_NW_Residential", "Sidewalk_SW_Industrial", "Sidewalk_SE_Safehouse" };

            for (int i = 0; i < 4; i++)
            {
                var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                slab.name = names[i];
                slab.transform.SetParent(infra, false);
                slab.transform.position = new Vector3(signs[i].x * quadCenter, SidewalkHeight * 0.5f, signs[i].y * quadCenter);
                slab.transform.localScale = new Vector3(quadSpan, SidewalkHeight, quadSpan);
                slab.GetComponent<Renderer>().sharedMaterial = sidewalkMat;

                // Curb strip along avenue edges (raised slightly offset to prevent Z-fighting)
                var curbX = GameObject.CreatePrimitive(PrimitiveType.Cube);
                curbX.name = names[i] + "_CurbNS";
                curbX.transform.SetParent(infra, false);
                curbX.transform.position = new Vector3(signs[i].x * (HalfRoadWidth + 0.25f), SidewalkHeight * 0.5f + 0.01f, signs[i].y * quadCenter);
                curbX.transform.localScale = new Vector3(0.5f, SidewalkHeight + 0.02f, quadSpan);
                curbX.GetComponent<Renderer>().sharedMaterial = curbMat;

                var curbZ = GameObject.CreatePrimitive(PrimitiveType.Cube);
                curbZ.name = names[i] + "_CurbEW";
                curbZ.transform.SetParent(infra, false);
                curbZ.transform.position = new Vector3(signs[i].x * quadCenter, SidewalkHeight * 0.5f + 0.01f, signs[i].y * (HalfRoadWidth + 0.25f));
                curbZ.transform.localScale = new Vector3(quadSpan, SidewalkHeight + 0.02f, 0.5f);
                curbZ.GetComponent<Renderer>().sharedMaterial = curbMat;
            }

        }

        private static Transform CreateVisualBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat)
        {
            var stripe = GameObject.CreatePrimitive(PrimitiveType.Cube);
            stripe.name = name;
            stripe.transform.SetParent(parent, false);
            stripe.transform.position = pos;
            stripe.transform.localScale = scale;
            stripe.GetComponent<Renderer>().sharedMaterial = mat;
            var col = stripe.GetComponent<Collider>();
            if (col != null)
            {
                col.enabled = false;
                if (Application.isPlaying) Object.Destroy(col);
                else Object.DestroyImmediate(col);
            }
            return stripe.transform;
        }

        private static void BuildSafehouseGarage(
            Transform parent,
            RealisticAssetCatalog catalog,
            Material floorMat,
            Material neonCyanMat,
            WorldBuildResult result)
        {
            var group = CreateGroup(parent, "District_SafehouseGarage");
            Vector3 garagePos = new Vector3(34f, SidewalkHeight, -30f);
            var anchor = CreateAnchor(group, "Anchor_SafehouseGarage", garagePos);
            result.DistrictAnchors[AnchorSafehouse] = anchor;
            result.SafehouseInteriorPoint = garagePos + new Vector3(0f, 0.08f, 0f);

            // Walk-in Realistic Garage (no blocking solid box collider over the interior!)
            if (catalog.safehouseGaragePrefab != null)
            {
                var garageGo = PlaceGroundedAsset(
                    catalog.safehouseGaragePrefab,
                    group,
                    "Safehouse_GarageBuilding",
                    garagePos,
                    0f,
                    16f,
                    addBoxCollider: false,
                    addLodCulling: false,
                    ref result.SpawnedBuildingsCount);

                if (garageGo != null)
                {
                    OpenGarageEntrance(garageGo);
                    AddWalkInGarageWallColliders(garageGo.transform, garagePos, 15f, 15f, 5.5f);
                }
            }

            // Clean interior showroom floor slab with realistic mid-gray concrete finish
            var showroomFloorMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_SafehouseShowroomFloor", catalog.sidewalkPbr, new Vector2(6f, 6f), 0.36f, new Color(0.72f, 0.74f, 0.76f), catalog: catalog);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Safehouse_ShowroomFloor";
            floor.transform.SetParent(group, false);
            floor.transform.position = new Vector3(garagePos.x, SidewalkHeight + 0.02f, garagePos.z);
            floor.transform.localScale = new Vector3(16f, 0.04f, 16f);
            floor.GetComponent<Renderer>().sharedMaterial = showroomFloorMat != null ? showroomFloorMat : floorMat;

            // Interior props & interactive station anchors
            PlaceGroundedAsset(catalog.toolCartPrefab, group, "Safehouse_ToolCart", garagePos + new Vector3(-5.2f, 0.04f, -3.5f), 45f, 1.3f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.lockerPrefab, group, "Safehouse_ArmoryLocker", garagePos + new Vector3(-5.8f, 0.04f, 2.2f), 90f, 2.1f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.bigShelfPrefab, group, "Safehouse_SupplyShelf", garagePos + new Vector3(5.6f, 0.04f, -4.0f), 270f, 2.2f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.tablePrefab, group, "Safehouse_TerminalDesk", garagePos + new Vector3(5.2f, 0.04f, 2.5f), 270f, 1.4f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.ammoBoxPrefab, group, "Safehouse_AmmoCrate", garagePos + new Vector3(-4.2f, 0.04f, 3.0f), 15f, 0.8f, true, false, ref result.SpawnedPropsCount);

            CreateAnchor(group, "Station_VehicleShowroom", garagePos + new Vector3(0f, 0.1f, -1.5f));
            CreateAnchor(group, "Station_ArmoryBench", garagePos + new Vector3(-5.0f, 0.1f, 2.2f));
            CreateAnchor(group, "Station_ContractLaunderTerminal", garagePos + new Vector3(4.8f, 0.1f, 2.5f));
            CreateAnchor(group, "Station_SaveTerminal", garagePos + new Vector3(4.8f, 0.1f, -1.5f));

            // Mount entrance neon sign above the 5.77m doorway fascia so the +Z opening stays unobstructed
            CreateLandmarkNeonSign(group, "Safehouse_EntranceSign", garagePos + new Vector3(0f, 6.2f, 8.15f), new Vector3(5.2f, 0.7f, 0.3f), neonCyanMat);

            // Overhead emissive showroom light strips (no colliders)
            var showroomLightMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_SafehouseCeilingLight", new Color(0.92f, 0.90f, 0.86f), new Color(1f, 0.97f, 0.90f), 1.6f, catalog);
            if (showroomLightMat != null)
            {
                showroomLightMat.SetColor("_EmissionColor", new Color(1f, 0.97f, 0.90f) * 1.6f);
            }
            CreateEmissiveFixture(group, "Safehouse_CeilingLightStrip_Front", garagePos + new Vector3(0f, 5.45f, 3.8f), new Vector3(6.4f, 0.14f, 0.45f), showroomLightMat);
            CreateEmissiveFixture(group, "Safehouse_CeilingLightStrip_Center", garagePos + new Vector3(0f, 5.45f, -0.5f), new Vector3(6.4f, 0.14f, 0.45f), showroomLightMat);
            CreateEmissiveFixture(group, "Safehouse_CeilingLightStrip_Rear", garagePos + new Vector3(0f, 5.45f, -4.4f), new Vector3(6.4f, 0.14f, 0.45f), showroomLightMat);

            // 4 balanced interior point lights (within URP AdditionalLightsPerObjectLimit=4) tuned to avoid enclosed overexposure
            CreatePointLight(group, "Safehouse_InteriorLight_Main", garagePos + new Vector3(0f, 4.6f, 0.5f), new Color(1.0f, 0.97f, 0.92f), 16f, 18f);
            CreatePointLight(group, "Safehouse_InteriorLight_Entrance", garagePos + new Vector3(0f, 4.4f, 5.2f), new Color(0.96f, 0.98f, 1.0f), 14f, 15f);
            CreatePointLight(group, "Safehouse_InteriorLight_Terminal", garagePos + new Vector3(4.5f, 3.8f, 1.2f), new Color(0.70f, 0.94f, 1.0f), 12f, 12f);
            CreatePointLight(group, "Safehouse_InteriorLight_ArmoryRear", garagePos + new Vector3(-3.8f, 3.8f, -3.2f), new Color(1.0f, 0.92f, 0.80f), 13f, 14f);
        }

        private static void OpenGarageEntrance(GameObject garageRoot)
        {
            if (garageRoot == null) return;
            var children = garageRoot.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < children.Length; i++)
            {
                var t = children[i];
                if (t == null || t.gameObject == garageRoot) continue;
                string lower = t.name.ToLowerInvariant();
                if (lower.Contains("garage door") || lower.Contains("shutter") || lower == "door")
                {
                    var renderers = t.GetComponentsInChildren<Renderer>(true);
                    for (int r = 0; r < renderers.Length; r++)
                    {
                        if (renderers[r] != null) renderers[r].enabled = false;
                    }
                    var colliders = t.GetComponentsInChildren<Collider>(true);
                    for (int c = 0; c < colliders.Length; c++)
                    {
                        if (colliders[c] != null) colliders[c].enabled = false;
                    }
                    t.gameObject.SetActive(false);
                }
            }
        }

        private static void CreateEmissiveFixture(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat)
        {
            var fixture = GameObject.CreatePrimitive(PrimitiveType.Cube);
            fixture.name = name;
            fixture.transform.SetParent(parent, false);
            fixture.transform.position = pos;
            fixture.transform.localScale = scale;
            fixture.GetComponent<Renderer>().sharedMaterial = mat;
            var col = fixture.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Object.Destroy(col);
                else Object.DestroyImmediate(col);
            }
        }

        private static void AddWalkInGarageWallColliders(Transform parent, Vector3 center, float width, float depth, float height)
        {
            // Back wall (-Z), Left wall (-X), Right wall (+X), leaving Front (+Z facing road) open for walk-in
            CreateInvisibleWallCollider(parent, "GarageCol_Back", center + new Vector3(0f, height * 0.5f, -depth * 0.5f), new Vector3(width, height, 0.45f));
            CreateInvisibleWallCollider(parent, "GarageCol_Left", center + new Vector3(-width * 0.5f, height * 0.5f, 0f), new Vector3(0.45f, height, depth));
            CreateInvisibleWallCollider(parent, "GarageCol_Right", center + new Vector3(width * 0.5f, height * 0.5f, 0f), new Vector3(0.45f, height, depth));
        }

        private static void CreateInvisibleWallCollider(Transform parent, string name, Vector3 pos, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, true);
            go.transform.position = pos;
            var col = go.AddComponent<BoxCollider>();
            col.size = size;
        }

        private static void BuildStreetFurnitureAndVehicles(
            Transform parent,
            RealisticAssetCatalog catalog,
            WorldBuildResult result)
        {
            var street = CreateGroup(parent, "StreetFurnitureAndVehicles");

            // Showcase all 4 realistic vehicles (grounded cleanly on road / safehouse showroom)
            PlaceGroundedAsset(catalog.sedanPrefab, street, "Vehicle_Sedan_Showroom", new Vector3(31.5f, SidewalkHeight + 0.04f, -31.0f), 15f, 4.6f, true, false, ref result.SpawnedVehiclesCount);
            PlaceGroundedAsset(catalog.sportsCoupePrefab, street, "Vehicle_SportsCoupe_Showroom", new Vector3(36.8f, SidewalkHeight + 0.04f, -31.0f), -15f, 4.6f, true, false, ref result.SpawnedVehiclesCount);
            PlaceGroundedAsset(catalog.policeCarPrefab, street, "Vehicle_PoliceCar_Avenue", new Vector3(-4.2f, 0f, 22f), 180f, 4.9f, true, false, ref result.SpawnedVehiclesCount);

            var armored = PlaceGroundedAsset(catalog.armoredPolicePrefab, street, "Vehicle_ArmoredPolice_Dock", new Vector3(-20f, SidewalkHeight, -15f), 90f, 6.2f, true, false, ref result.SpawnedVehiclesCount);
            if (armored != null && catalog.armoredPoliceWheelPrefab != null)
            {
                MountArmoredWheels(armored, catalog.armoredPoliceWheelPrefab);
            }
        }

        private static void MountArmoredWheels(GameObject armoredRoot, GameObject wheelPrefab)
        {
            var bounds = ComputeCombinedBounds(armoredRoot);
            if (bounds.size.sqrMagnitude < 0.01f) return;

            float halfX = bounds.extents.x * 0.82f;
            float halfZ = bounds.extents.z * 0.62f;
            float wheelY = bounds.min.y + 0.45f;
            Vector3[] offsets =
            {
                new Vector3(-halfX, wheelY, halfZ),
                new Vector3(halfX, wheelY, halfZ),
                new Vector3(-halfX, wheelY, -halfZ),
                new Vector3(halfX, wheelY, -halfZ)
            };

            for (int i = 0; i < offsets.Length; i++)
            {
                var wheel = Object.Instantiate(wheelPrefab, armoredRoot.transform);
                wheel.name = $"AMR_Wheel_{i + 1}";
                wheel.transform.position = new Vector3(bounds.center.x + offsets[i].x, offsets[i].y, bounds.center.z + offsets[i].z);
                wheel.transform.localScale = Vector3.one * 0.9f;
            }
        }

        private static void BuildPerimeterEnclosure(
            Transform parent,
            RealisticAssetCatalog catalog,
            WorldBuildResult result)
        {
            var perimeter = CreateGroup(parent, "PerimeterEnclosure");

            // Concrete roadblocks at the 4 main avenue ends so player cannot walk into void
            Vector3[] roadEnds =
            {
                new Vector3(0f, 0f, 94f),
                new Vector3(0f, 0f, -94f),
                new Vector3(94f, 0f, 0f),
                new Vector3(-94f, 0f, 0f)
            };
            float[] roadEndYaws = { 0f, 180f, 90f, 270f };

            for (int i = 0; i < 4; i++)
            {
                Vector3 right = Quaternion.Euler(0f, roadEndYaws[i], 0f) * Vector3.right;
                for (int b = -2; b <= 2; b++)
                {
                    PlaceGroundedAsset(
                        catalog.concreteBarrierPrefab,
                        perimeter,
                        $"Perimeter_Roadblock_{i}_{b + 2}",
                        roadEnds[i] + right * (b * 3.1f),
                        roadEndYaws[i],
                        3.0f,
                        true,
                        true,
                        ref result.SpawnedPropsCount);
                }
            }

            // Invisible safety boundary colliders at ±98m
            CreateInvisibleWallCollider(perimeter, "WorldBound_N", new Vector3(0f, 15f, 98f), new Vector3(WorldSize, 30f, 2f));
            CreateInvisibleWallCollider(perimeter, "WorldBound_S", new Vector3(0f, 15f, -98f), new Vector3(WorldSize, 30f, 2f));
            CreateInvisibleWallCollider(perimeter, "WorldBound_E", new Vector3(98f, 15f, 0f), new Vector3(2f, 30f, WorldSize));
            CreateInvisibleWallCollider(perimeter, "WorldBound_W", new Vector3(-98f, 15f, 0f), new Vector3(2f, 30f, WorldSize));
        }

        public static GameObject PlaceGroundedAsset(
            GameObject prefab,
            Transform parent,
            string instanceName,
            Vector3 targetGroundPos,
            float yawDegrees,
            float targetMaxDimension,
            bool addBoxCollider,
            bool addLodCulling,
            ref int counter)
        {
            if (prefab == null) return null;

            var instance = Object.Instantiate(prefab, parent);
            instance.name = instanceName;
            instance.transform.position = targetGroundPos;
            instance.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);

            var bounds = ComputeCombinedBounds(instance);
            if (bounds.size.sqrMagnitude > 0.0001f && targetMaxDimension > 0.01f)
            {
                float maxDim = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                if (maxDim > 0.001f)
                {
                    float scaleFactor = targetMaxDimension / maxDim;
                    scaleFactor = Mathf.Clamp(scaleFactor, 0.01f, 50f);
                    instance.transform.localScale *= scaleFactor;
                    bounds = ComputeCombinedBounds(instance);
                }

                // Shift so horizontal center aligns and bottom rests cleanly on targetGroundPos.y
                Vector3 offset = new Vector3(
                    targetGroundPos.x - bounds.center.x,
                    targetGroundPos.y - bounds.min.y,
                    targetGroundPos.z - bounds.center.z);
                if (!float.IsNaN(offset.x) && !float.IsNaN(offset.y) && !float.IsNaN(offset.z))
                {
                    instance.transform.position += offset;
                    bounds = ComputeCombinedBounds(instance);
                }
            }

            if (addBoxCollider && instance.GetComponentInChildren<Collider>() == null && bounds.size.sqrMagnitude > 0.0001f)
            {
                var box = instance.AddComponent<BoxCollider>();
                box.center = instance.transform.InverseTransformPoint(bounds.center);
                Vector3 lossy = instance.transform.lossyScale;
                box.size = new Vector3(
                    Mathf.Abs(lossy.x) > 0.0001f ? bounds.size.x / Mathf.Abs(lossy.x) : bounds.size.x,
                    Mathf.Abs(lossy.y) > 0.0001f ? bounds.size.y / Mathf.Abs(lossy.y) : bounds.size.y,
                    Mathf.Abs(lossy.z) > 0.0001f ? bounds.size.z / Mathf.Abs(lossy.z) : bounds.size.z);
            }

            if (addLodCulling && instance.GetComponentInChildren<Renderer>())
                CullDetails(instance.transform, Mathf.Clamp(targetMaxDimension / 125f, .012f, .05f));

            counter++;
            return instance;
        }

        public static Bounds ComputeCombinedBounds(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>();
            if (renderers == null || renderers.Length == 0)
            {
                return new Bounds(root.transform.position, Vector3.zero);
            }

            Bounds combined = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                combined.Encapsulate(renderers[i].bounds);
            }
            return combined;
        }

        private static Transform CreateGroup(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static Transform CreateAnchor(Transform parent, string name, Vector3 worldPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = worldPos;
            return go.transform;
        }

        private static void CreateLandmarkNeonSign(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat)
        {
            var sign = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sign.name = name;
            sign.transform.SetParent(parent, false);
            sign.transform.position = pos;
            sign.transform.localScale = scale;
            sign.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private static Light CreatePointLight(Transform parent, string name, Vector3 pos, Color color, float range, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
            return light;
        }
    }
}
