using System;
using System.Collections.Generic;
using UnityEngine;
using static NeonDistrict.World.NeonDistrictVisualSetup;

namespace NeonDistrict.World
{
    public static partial class NeonDistrictWorldBuilder
    {
        public static void BuildVisualDistrict(WorldBuildResult result)
        {
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (!result.WorldRoot || !result.Catalog)
                throw new InvalidOperationException("District world root and catalog are required.");

            var root = result.WorldRoot;
            var catalog = result.Catalog;
            if (root.transform.Find("RoadAndSidewalks")) return;

            var asphaltMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_Asphalt_2K", catalog.asphaltPbr, new Vector2(28f, 28f), 0.28f, new Color(0.75f, 0.76f, 0.78f), catalog: catalog);
            var sidewalkMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_Sidewalk_2K", catalog.sidewalkPbr, new Vector2(18f, 18f), 0.30f, new Color(0.84f, 0.84f, 0.82f), catalog: catalog);
            var curbMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                "Mat_Curb_2K", catalog.curbPbr, new Vector2(12f, 2f), 0.25f, new Color(0.82f, 0.82f, 0.80f), catalog: catalog);
            var neonCyanMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_NeonCyan", new Color(0.15f, 0.85f, 1f), new Color(0.15f, 0.85f, 1f), 3.2f, catalog);
            var neonAmberMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_NeonAmber", new Color(1f, 0.52f, 0.12f), new Color(1f, 0.48f, 0.10f), 3.0f, catalog);

            result.AsphaltMaterial = asphaltMat;
            if (neonCyanMat != null) result.NeonEmissiveMaterials.Add(neonCyanMat);
            if (neonAmberMat != null) result.NeonEmissiveMaterials.Add(neonAmberMat);
            BuildRoadAndSidewalks(root.transform, asphaltMat, sidewalkMat, curbMat);
            BuildSafehouseGarage(root.transform, catalog, sidewalkMat, neonCyanMat, result);
            BuildStreetFurnitureAndVehicles(root.transform, catalog, result);
            BuildPerimeterEnclosure(root.transform, catalog, result);
            BuildBlocks(result, neonCyanMat, neonAmberMat);
            BuildStreetDetails(result);
            EnsureReflectionProbe(root.transform, MainIntersection, new Vector3(0, 3, 0), new Vector3(48, 26, 48));
            EnsureReflectionProbe(root.transform, CommercialPlaza, new Vector3(36, 3, 36), new Vector3(64, 40, 64));
            EnsureReflectionProbe(root.transform, IndustrialDock, new Vector3(-42, 3, -42), new Vector3(72, 32, 72));
        }

        public static ReflectionProbe[] GetDistrictProbes(Transform worldRoot)
        {
            if (!worldRoot) throw new ArgumentNullException(nameof(worldRoot));
            var ordered = new ReflectionProbe[3];
            foreach (var probe in worldRoot.GetComponentsInChildren<ReflectionProbe>(true))
            {
                // The camera setup calls MainCrossroads "MainIntersection".
                int index = probe.name switch
                {
                    "ReflectionProbe_" + MainIntersection => 0,
                    "ReflectionProbe_MainCrossroads" => 0,
                    "ReflectionProbe_" + CommercialPlaza => 1,
                    "ReflectionProbe_" + IndustrialDock => 2,
                    _ => -1
                };
                if (index < 0) continue;
                if (ordered[index]) throw new InvalidOperationException("District reflection probes are incomplete.");
                ordered[index] = probe;
            }
            if (Array.Exists(ordered, p => !p))
                throw new InvalidOperationException("District reflection probes are incomplete.");
            return ordered;
        }

        private static void BuildBlocks(WorldBuildResult result, Material cyan, Material amber)
        {
            var root = result.WorldRoot.transform;
            var catalog = result.Catalog;
            var models = new List<GameObject>();
            foreach (var prefab in catalog.commercialBuildingPrefabs)
                if (SuitableModel(prefab)) models.Add(prefab);
            foreach (var prefab in catalog.downtownBuildingPrefabs)
                if (SuitableModel(prefab)) models.Add(prefab);
            if (SuitableModel(catalog.modularApartmentPrefab)) models.Add(catalog.modularApartmentPrefab);
            var masonry = StreetMaterial(catalog, "Facade", catalog.brickPbr, new Color(.64f, .57f, .54f));
            var glass = StreetMaterial(catalog, "Windows", default, new Color(.11f, .19f, .26f));
            glass.SetFloat("_Smoothness", .88f);
            string[] keys = { AnchorCommercial, AnchorResidential, AnchorIndustrial, AnchorSafehouse };
            string[] labels = { "Commercial", "Residential", "Industrial", "Safehouse" };
            int[] centers = { 36, 38, 42, 34 };
            for (int q = 0; q < 4; q++)
            {
                int sx = q == 1 || q == 2 ? -1 : 1;
                int sz = q < 2 ? 1 : -1;
                var group = result.DistrictAnchors.TryGetValue(keys[q], out var anchor)
                    ? anchor.parent : CreateGroup(root, "District_" + keys[q]);
                if (q != 3)
                {
                    var site = new Vector3(sx * centers[q], SidewalkHeight, sz * centers[q]);
                    result.DistrictAnchors[keys[q]] = CreateAnchor(group, "Anchor_" + keys[q], site);
                    result.StreetLights.Add(CreatePointLight(group, labels[q] + "_AreaLight", site + Vector3.up * 8,
                        q == 0 ? new Color(.55f, .85f, 1) : new Color(1, .72f, .41f), 24, 28));
                }

                // Two street fronts, rear wings and a clear courtyard around each contract anchor.
                for (int x = 0; x < 5; x++)
                for (int z = 0; z < 5; z++)
                {
                    if (x > 0 && z > 0 && x != 4 && z != 4 && (x != 3 || z != 3)) continue;
                    if (x == 0 && z == 0 && q != 0) continue;
                    if (q == 3 && ((x == 1 && z == 0) || (x == 0 && z == 1))) continue;
                    if (q == 2 && x == 1 && z == 0) continue;
                    int variant = x * 7 + z * 3 + q;
                    var position = new Vector3(sx * (21 + 17 * x), SidewalkHeight, sz * (21 + 17 * z));
                    float yaw = z == 0 ? (sz > 0 ? 180 : 0) : (sx > 0 ? -90 : 90);
                    float height = (q == 2 ? 9 : 15) + variant % 5 * (q == 0 ? 5 : 3);
                    var block = CreateAnchor(group, $"{labels[q]}_Building_{x}_{z}", position);
                    block.rotation = Quaternion.Euler(0, yaw, 0);
                    FitBlock(block, models, variant, 15, height, masonry, glass);
                    if (!block.GetComponentInChildren<Collider>())
                        block.gameObject.AddComponent<BoxCollider>().center = Vector3.up * .5f;
                    if (q == 0 && (x == 0 || z == 0))
                        AddShopSign(block, variant % 2 == 0 ? cyan : amber, result);
                    result.SpawnedBuildingsCount++;
                }
            }

            var edge = root.Find("PerimeterEnclosure");
            string[] sides = { "North", "East", "South", "West" };
            for (int side = 0; side < 4; side++)
            for (int i = -4; i <= 4; i++)
            {
                var turn = Quaternion.Euler(0, 90 * side, 0);
                var tower = CreateAnchor(edge, $"Perimeter_{sides[side]}_{i}", turn * new Vector3(22 * i, 0, 112));
                tower.rotation = turn * Quaternion.Euler(0, 180, 0);
                int variant = side * 9 + i + 4;
                FitBlock(tower, models, variant, 21.9f, 38 + variant * 13 % 39, masonry, glass);
                // A continuous plinth masks gaps under recessed or irregular tower bases.
                CreateVisualBox(edge, $"SkylineBase_{side}_{i}", turn * new Vector3(22 * i, 5, 124),
                    side % 2 == 0 ? new Vector3(22, 10, 2) : new Vector3(2, 10, 22), masonry);
            }
        }

        private static bool SuitableModel(GameObject prefab)
        {
            if (!prefab) return false;
            var meshes = prefab.GetComponentsInChildren<MeshRenderer>(true);
            int vertices = 0;
            foreach (var renderer in meshes)
            {
                if (!renderer.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh ||
                    filter.sharedMesh.vertexCount == 0 || renderer.sharedMaterials.Length == 0) return false;
                vertices += filter.sharedMesh.vertexCount;
                foreach (var mat in renderer.sharedMaterials)
                {
                    if (!mat || !mat.shader || mat.shader.name == "Hidden/InternalErrorShader") return false;
                    foreach (var key in mat.GetTexturePropertyNames())
                        if (mat.GetTexture(key) is Texture2D tex && Mathf.Max(tex.width, tex.height) > 2048 &&
                            !tex.streamingMipmaps) return false;
                }
            }
            return meshes.Length > 0 && (vertices <= 40000 || prefab.GetComponentInChildren<LODGroup>(true));
        }

        // Normalize the visible bounds before rotating the lot, independent of the source pivot.
        private static void FitBlock(Transform lot, List<GameObject> models, int variant, float width,
            float height, Material masonry, Material glass)
        {
            var rotation = lot.rotation;
            lot.rotation = Quaternion.identity;
            if (models.Count > 0)
            {
                var pivot = CreateGroup(lot, "Facade");
                var model = UnityEngine.Object.Instantiate(models[variant % models.Count], pivot, false);
                var bounds = ComputeCombinedBounds(model);
                var size = bounds.size;
                if (Mathf.Min(size.x, size.y, size.z) > .001f)
                {
                    model.transform.position += lot.position - new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                    pivot.localScale = new Vector3(1 / size.x, 1 / size.y, 1 / size.z);
                }
                else model.SetActive(false);
            }
            if (!lot.GetComponentInChildren<Renderer>())
            {
                CreateVisualBox(lot, "BrickCore", lot.position + Vector3.up * .5f, new Vector3(.98f, 1, .98f), masonry);
                int floors = Mathf.CeilToInt(height / 3.6f);
                for (int f = 0; f < floors; f++)
                    CreateVisualBox(lot, "WindowBand", lot.position + Vector3.up * ((f + .55f) / floors),
                        new Vector3(1, .46f / floors, 1), glass);
            }
            lot.localScale = new Vector3(width, height, width);
            lot.rotation = rotation;
            CullDetails(lot, .012f);
        }
    }
}
