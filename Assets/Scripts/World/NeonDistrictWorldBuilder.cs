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

    public static class NeonDistrictWorldBuilder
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

            ConfigureEnvironmentLighting(catalog);

            var asphaltMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_Asphalt_2K", catalog.asphaltPbr, new Vector2(28f, 28f), 0.28f, new Color(0.75f, 0.76f, 0.78f), catalog: catalog);
            var sidewalkMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_Sidewalk_2K", catalog.sidewalkPbr, new Vector2(18f, 18f), 0.30f, new Color(0.84f, 0.84f, 0.82f), catalog: catalog);
            var curbMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_Curb_2K", catalog.curbPbr, new Vector2(12f, 2f), 0.25f, new Color(0.82f, 0.82f, 0.80f), catalog: catalog);
            var laneMarkMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_LaneMarkings", new Color(0.92f, 0.86f, 0.62f), new Color(0.95f, 0.78f, 0.35f), 2.5f, catalog);
            var neonCyanMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_NeonCyan", new Color(0.15f, 0.85f, 1f), new Color(0.15f, 0.85f, 1f), 3.2f, catalog);
            var neonAmberMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_NeonAmber", new Color(1f, 0.52f, 0.12f), new Color(1f, 0.48f, 0.10f), 3.0f, catalog);

            result.AsphaltMaterial = asphaltMat;
            if (neonCyanMat != null) result.NeonEmissiveMaterials.Add(neonCyanMat);
            if (neonAmberMat != null) result.NeonEmissiveMaterials.Add(neonAmberMat);
            if (laneMarkMat != null) result.NeonEmissiveMaterials.Add(laneMarkMat);

            BuildRoadAndSidewalks(root.transform, asphaltMat, sidewalkMat, curbMat, laneMarkMat);
            BuildCommercialPlaza(root.transform, catalog, neonCyanMat, result);
            BuildResidentialAlleys(root.transform, catalog, result);
            BuildIndustrialDock(root.transform, catalog, neonAmberMat, result);
            BuildSafehouseGarage(root.transform, catalog, sidewalkMat, neonCyanMat, result);
            BuildStreetFurnitureAndVehicles(root.transform, catalog, result);
            BuildPerimeterEnclosure(root.transform, catalog, result);

            result.RainAnchor = CreateAnchor(root.transform, "Weather_RainAnchor", new Vector3(0f, 15f, 0f));
            var weatherController = root.AddComponent<DynamicWeatherLightingController>();
            weatherController.RegisterRoadMaterial(asphaltMat, 0.28f);
            weatherController.RegisterNeonMaterial(neonCyanMat, new Color(0.15f, 0.85f, 1f), 3.2f);
            weatherController.RegisterNeonMaterial(neonAmberMat, new Color(1f, 0.48f, 0.10f), 3.0f);
            weatherController.RegisterNeonMaterial(laneMarkMat, new Color(0.95f, 0.78f, 0.35f), 2.5f);
            for (int i = 0; i < result.StreetLights.Count; i++)
            {
                var streetLight = result.StreetLights[i];
                if (streetLight != null)
                {
                    weatherController.RegisterStreetlight(streetLight, streetLight.intensity);
                }
            }
            weatherController.Initialize(catalog, result.RainAnchor, WeatherMode.ClearDusk);
            result.WeatherController = weatherController;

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
            controller.AutoDiscoverWorldTargets(worldRoot);
            controller.Initialize(catalog, controller.RainAnchor, controller.CurrentMode);
            return controller;
        }

        public static void ConfigureEnvironmentLighting(RealisticAssetCatalog catalog)
        {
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
                    RenderSettings.skybox = skyMat;
                }
            }

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.28f, 0.31f, 0.40f);
            RenderSettings.ambientEquatorColor = new Color(0.19f, 0.19f, 0.22f);
            RenderSettings.ambientGroundColor = new Color(0.08f, 0.08f, 0.10f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.17f, 0.20f, 0.27f);
            RenderSettings.fogDensity = 0.0042f;
        }

        private static void BuildRoadAndSidewalks(
            Transform parent,
            Material asphaltMat,
            Material sidewalkMat,
            Material curbMat,
            Material laneMarkMat)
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

            // Road dashed centerlines (offset at y = 0.02 to prevent coplanar Z-fighting)
            for (float d = -84f; d <= 84f; d += 12f)
            {
                if (Mathf.Abs(d) < 11f) continue;
                CreateRoadStripe(infra, $"LaneNS_{d:0}", new Vector3(0f, 0.02f, d), new Vector3(0.28f, 0.01f, 5.2f), laneMarkMat);
                CreateRoadStripe(infra, $"LaneEW_{d:0}", new Vector3(d, 0.02f, 0f), new Vector3(5.2f, 0.01f, 0.28f), laneMarkMat);
            }
        }

        private static void CreateRoadStripe(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat)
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
                if (Application.isPlaying) Object.Destroy(col);
                else Object.DestroyImmediate(col);
            }
        }

        private static void BuildCommercialPlaza(
            Transform parent,
            RealisticAssetCatalog catalog,
            Material neonMat,
            WorldBuildResult result)
        {
            var group = CreateGroup(parent, "District_CommercialPlaza");
            var anchor = CreateAnchor(group, "Anchor_CommercialPlaza", new Vector3(36f, SidewalkHeight, 36f));
            result.DistrictAnchors[AnchorCommercial] = anchor;

            var commercial = catalog.commercialBuildingPrefabs;
            var downtown = catalog.downtownBuildingPrefabs;

            PlaceBuildingFromList(commercial, 0, group, "Commercial_CineMark1", new Vector3(28f, SidewalkHeight, 26f), 180f, 20f, result);
            PlaceBuildingFromList(commercial, 1, group, "Commercial_CineMark2", new Vector3(56f, SidewalkHeight, 26f), 180f, 20f, result);
            PlaceBuildingFromList(commercial, 4, group, "Commercial_RuthsPlaza", new Vector3(28f, SidewalkHeight, 58f), 90f, 22f, result);
            PlaceBuildingFromList(downtown, 0, group, "Commercial_TowerLarge", new Vector3(62f, SidewalkHeight, 62f), 270f, 28f, result);
            PlaceBuildingFromList(downtown, 1, group, "Commercial_TowerMedium", new Vector3(82f, SidewalkHeight, 38f), 270f, 22f, result);

            // Emissive landmark beacon strip in Commercial Plaza
            CreateLandmarkNeonSign(group, "Commercial_NeonBanner", new Vector3(20f, 7.5f, 18f), new Vector3(7.5f, 1.1f, 0.35f), neonMat);
            var plazaLight = CreatePointLight(group, "Commercial_PlazaLight", new Vector3(36f, 9f, 36f), new Color(0.55f, 0.85f, 1f), 28f, 34f);
            result.StreetLights.Add(plazaLight);
        }

        private static void BuildResidentialAlleys(
            Transform parent,
            RealisticAssetCatalog catalog,
            WorldBuildResult result)
        {
            var group = CreateGroup(parent, "District_ResidentialAlleys");
            var anchor = CreateAnchor(group, "Anchor_ResidentialAlleys", new Vector3(-38f, SidewalkHeight, 38f));
            result.DistrictAnchors[AnchorResidential] = anchor;

            // Hero Megascans Modular Apartment blocks arranged to create tactical alleys
            if (catalog.modularApartmentPrefab != null)
            {
                PlaceGroundedAsset(catalog.modularApartmentPrefab, group, "Residential_Apartment_A", new Vector3(-28f, SidewalkHeight, 26f), 180f, 18f, true, true, ref result.SpawnedBuildingsCount);
                PlaceGroundedAsset(catalog.modularApartmentPrefab, group, "Residential_Apartment_B", new Vector3(-56f, SidewalkHeight, 26f), 180f, 18f, true, true, ref result.SpawnedBuildingsCount);
                PlaceGroundedAsset(catalog.modularApartmentPrefab, group, "Residential_Apartment_C", new Vector3(-28f, SidewalkHeight, 58f), 0f, 18f, true, true, ref result.SpawnedBuildingsCount);
                PlaceGroundedAsset(catalog.modularApartmentPrefab, group, "Residential_Apartment_D", new Vector3(-60f, SidewalkHeight, 60f), 90f, 18f, true, true, ref result.SpawnedBuildingsCount);
            }

            PlaceBuildingFromList(catalog.commercialBuildingPrefabs, 2, group, "Residential_FillerBlock", new Vector3(-82f, SidewalkHeight, 42f), 90f, 18f, result);

            // Alley props & tactical cover
            PlaceGroundedAsset(catalog.utilityBoxPrefab, group, "Alley_UtilityBox_1", new Vector3(-41f, SidewalkHeight, 32f), 0f, 1.6f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.trashCanPrefab, group, "Alley_TrashCan_1", new Vector3(-43f, SidewalkHeight, 44f), 45f, 1.0f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.chainlinkFencePrefab, group, "Alley_Fence_1", new Vector3(-42f, SidewalkHeight, 52f), 90f, 4.0f, true, false, ref result.SpawnedPropsCount);
            var alleyLight = CreatePointLight(group, "Residential_AlleyLight", new Vector3(-42f, 6.5f, 42f), new Color(1f, 0.78f, 0.48f), 22f, 26f);
            result.StreetLights.Add(alleyLight);
        }

        private static void BuildIndustrialDock(
            Transform parent,
            RealisticAssetCatalog catalog,
            Material neonAmberMat,
            WorldBuildResult result)
        {
            var group = CreateGroup(parent, "District_IndustrialDock");
            var anchor = CreateAnchor(group, "Anchor_IndustrialDock", new Vector3(-42f, SidewalkHeight, -42f));
            result.DistrictAnchors[AnchorIndustrial] = anchor;

            PlaceBuildingFromList(catalog.downtownBuildingPrefabs, 3, group, "Industrial_Warehouse_Main", new Vector3(-62f, SidewalkHeight, -58f), 90f, 20f, result);
            PlaceBuildingFromList(catalog.downtownBuildingPrefabs, 2, group, "Industrial_ControlHouse", new Vector3(-28f, SidewalkHeight, -62f), 0f, 16f, result);
            PlaceBuildingFromList(catalog.commercialBuildingPrefabs, 3, group, "Industrial_DepotBlock", new Vector3(-78f, SidewalkHeight, -28f), 90f, 18f, result);

            // Tactical crates, barriers, ammo boxes & chainlink perimeter
            PlaceGroundedAsset(catalog.militaryCratePrefab, group, "Dock_Crate_1", new Vector3(-34f, SidewalkHeight, -30f), 15f, 2.2f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.militaryCratePrefab, group, "Dock_Crate_2", new Vector3(-37.5f, SidewalkHeight, -32f), -10f, 2.2f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.militaryCratePrefab, group, "Dock_Crate_3", new Vector3(-48f, SidewalkHeight, -40f), 40f, 2.4f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.ammoBoxPrefab, group, "Dock_AmmoBox_1", new Vector3(-35f, SidewalkHeight, -35f), 0f, 0.9f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.concreteBarrierPrefab, group, "Dock_Barrier_1", new Vector3(-22f, SidewalkHeight, -22f), 45f, 3.0f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.concreteBarrierPrefab, group, "Dock_Barrier_2", new Vector3(-26f, SidewalkHeight, -26f), 45f, 3.0f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.chainlinkFencePrefab, group, "Dock_Fence_1", new Vector3(-18f, SidewalkHeight, -44f), 0f, 4.5f, true, false, ref result.SpawnedPropsCount);

            CreateLandmarkNeonSign(group, "Industrial_AlarmBeacon", new Vector3(-30f, 6.2f, -54f), new Vector3(4.5f, 0.8f, 0.35f), neonAmberMat);
            var dockLight = CreatePointLight(group, "Industrial_DockLight", new Vector3(-40f, 8f, -38f), new Color(1f, 0.62f, 0.28f), 25f, 32f);
            result.StreetLights.Add(dockLight);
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
                "Mat_SafehouseShowroomFloor", catalog.sidewalkPbr, new Vector2(6f, 6f), 0.36f, new Color(0.48f, 0.49f, 0.51f), catalog: catalog);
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

            // Surrounding SE buildings behind safehouse to maintain urban density
            PlaceBuildingFromList(catalog.commercialBuildingPrefabs, 2, group, "Safehouse_RearBlock_1", new Vector3(68f, SidewalkHeight, -32f), 270f, 20f, result);
            PlaceBuildingFromList(catalog.downtownBuildingPrefabs, 1, group, "Safehouse_RearBlock_2", new Vector3(58f, SidewalkHeight, -68f), 0f, 22f, result);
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

            // Street lamps along main crossroads
            Vector3[] lampPositions =
            {
                new Vector3(9.5f, SidewalkHeight, 18f),
                new Vector3(-9.5f, SidewalkHeight, 18f),
                new Vector3(9.5f, SidewalkHeight, -18f),
                new Vector3(-9.5f, SidewalkHeight, -18f),
                new Vector3(24f, SidewalkHeight, 9.5f),
                new Vector3(-24f, SidewalkHeight, 9.5f),
                new Vector3(24f, SidewalkHeight, -9.5f),
                new Vector3(-24f, SidewalkHeight, -9.5f)
            };

            for (int i = 0; i < lampPositions.Length; i++)
            {
                float lampYaw = i * 90f;
                var lamp = PlaceGroundedAsset(catalog.streetLampPrefab, street, $"StreetLamp_{i + 1}", lampPositions[i], lampYaw, 6.2f, false, false, ref result.SpawnedPropsCount);
                var lampBounds = EnsureStreetLampUprightAndGrounded(lamp, catalog.streetLampPrefab, lampPositions[i], lampYaw);
                Vector3 lightPos = lamp != null && lampBounds.size.y > 0.5f
                    ? new Vector3(lampBounds.center.x, lampBounds.max.y - Mathf.Min(0.6f, lampBounds.size.y * 0.12f), lampBounds.center.z)
                    : lampPositions[i] + Vector3.up * 5.6f;
                var lampLight = CreatePointLight(street, $"StreetLampLight_{i + 1}", lightPos, new Color(1f, 0.82f, 0.56f), 14f, 18f);
                result.StreetLights.Add(lampLight);
            }

            PlaceGroundedAsset(catalog.fireHydrantPrefab, street, "Street_FireHydrant_1", new Vector3(10.2f, SidewalkHeight, 12.5f), 0f, 0.9f, true, false, ref result.SpawnedPropsCount);
            PlaceGroundedAsset(catalog.fireHydrantPrefab, street, "Street_FireHydrant_2", new Vector3(-10.2f, SidewalkHeight, -12.5f), 180f, 0.9f, true, false, ref result.SpawnedPropsCount);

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

        private static Bounds EnsureStreetLampUprightAndGrounded(
            GameObject lamp,
            GameObject prefab,
            Vector3 targetGroundPos,
            float yawDegrees)
        {
            if (lamp == null)
            {
                return new Bounds(targetGroundPos, Vector3.zero);
            }

            Bounds bounds = ComputeCombinedBounds(lamp);
            if (bounds.size.sqrMagnitude <= 0.0001f)
            {
                return bounds;
            }

            float maxHoriz = Mathf.Max(bounds.size.x, bounds.size.z);
            if (bounds.size.y <= maxHoriz * 1.5f)
            {
                if (prefab != null)
                {
                    lamp.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f) * prefab.transform.localRotation;
                    bounds = ComputeCombinedBounds(lamp);
                    maxHoriz = Mathf.Max(bounds.size.x, bounds.size.z);
                }

                if (bounds.size.y <= maxHoriz * 1.5f)
                {
                    Quaternion standUp = bounds.size.z >= bounds.size.x
                        ? Quaternion.Euler(-90f, 0f, 0f)
                        : Quaternion.Euler(0f, 0f, 90f);
                    lamp.transform.rotation = standUp * lamp.transform.rotation;
                    bounds = ComputeCombinedBounds(lamp);
                }
            }

            Vector3 groundOffset = new Vector3(
                targetGroundPos.x - bounds.center.x,
                targetGroundPos.y - bounds.min.y,
                targetGroundPos.z - bounds.center.z);
            if (!float.IsNaN(groundOffset.x) && !float.IsNaN(groundOffset.y) && !float.IsNaN(groundOffset.z))
            {
                lamp.transform.position += groundOffset;
                bounds = ComputeCombinedBounds(lamp);
            }

            if (lamp.GetComponentInChildren<Collider>() == null && bounds.size.sqrMagnitude > 0.0001f)
            {
                var box = lamp.AddComponent<BoxCollider>();
                box.center = lamp.transform.InverseTransformPoint(bounds.center);
                Vector3 localX = lamp.transform.InverseTransformVector(new Vector3(bounds.size.x, 0f, 0f));
                Vector3 localY = lamp.transform.InverseTransformVector(new Vector3(0f, bounds.size.y, 0f));
                Vector3 localZ = lamp.transform.InverseTransformVector(new Vector3(0f, 0f, bounds.size.z));
                box.size = new Vector3(
                    Mathf.Abs(localX.x) + Mathf.Abs(localY.x) + Mathf.Abs(localZ.x),
                    Mathf.Abs(localX.y) + Mathf.Abs(localY.y) + Mathf.Abs(localZ.y),
                    Mathf.Abs(localX.z) + Mathf.Abs(localY.z) + Mathf.Abs(localZ.z));
            }

            return bounds;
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
                        false,
                        ref result.SpawnedPropsCount);
                }
            }

            // Perimeter skyline buildings around all 4 edges (x=±92, z=±92)
            float[] edgeCoords = { -74f, -38f, 38f, 74f };
            int idx = 0;
            foreach (float c in edgeCoords)
            {
                PlaceBuildingFromList(catalog.downtownBuildingPrefabs, idx++, perimeter, $"Perimeter_North_{c:0}", new Vector3(c, SidewalkHeight, 90f), 180f, 24f, result);
                PlaceBuildingFromList(catalog.downtownBuildingPrefabs, idx++, perimeter, $"Perimeter_South_{c:0}", new Vector3(c, SidewalkHeight, -90f), 0f, 24f, result);
                PlaceBuildingFromList(catalog.commercialBuildingPrefabs, idx++, perimeter, $"Perimeter_East_{c:0}", new Vector3(90f, SidewalkHeight, c), 270f, 22f, result);
                PlaceBuildingFromList(catalog.commercialBuildingPrefabs, idx++, perimeter, $"Perimeter_West_{c:0}", new Vector3(-90f, SidewalkHeight, c), 90f, 22f, result);
            }

            // Invisible safety boundary colliders at ±98m
            CreateInvisibleWallCollider(perimeter, "WorldBound_N", new Vector3(0f, 15f, 98f), new Vector3(WorldSize, 30f, 2f));
            CreateInvisibleWallCollider(perimeter, "WorldBound_S", new Vector3(0f, 15f, -98f), new Vector3(WorldSize, 30f, 2f));
            CreateInvisibleWallCollider(perimeter, "WorldBound_E", new Vector3(98f, 15f, 0f), new Vector3(2f, 30f, WorldSize));
            CreateInvisibleWallCollider(perimeter, "WorldBound_W", new Vector3(-98f, 15f, 0f), new Vector3(2f, 30f, WorldSize));
        }

        private static void PlaceBuildingFromList(
            List<GameObject> prefabs,
            int index,
            Transform parent,
            string instanceName,
            Vector3 position,
            float yawDegrees,
            float targetMaxHorizontalOrHeight,
            WorldBuildResult result)
        {
            if (prefabs == null || prefabs.Count == 0) return;
            var prefab = prefabs[Mathf.Abs(index) % prefabs.Count];
            PlaceGroundedAsset(prefab, parent, instanceName, position, yawDegrees, targetMaxHorizontalOrHeight, true, true, ref result.SpawnedBuildingsCount);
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

            if (addLodCulling && instance.GetComponent<LODGroup>() == null)
            {
                var renderers = instance.GetComponentsInChildren<Renderer>();
                if (renderers != null && renderers.Length > 0)
                {
                    var lodGroup = instance.AddComponent<LODGroup>();
                    lodGroup.SetLODs(new[] { new LOD(0.015f, renderers) });
                    lodGroup.RecalculateBounds();
                }
            }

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
