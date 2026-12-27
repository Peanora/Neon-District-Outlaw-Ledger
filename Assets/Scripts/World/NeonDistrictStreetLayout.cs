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
            if (root.transform.Find("RoadAndSidewalks"))
            {
                RestoreDistrictVisuals(root.transform, catalog);
                return;
            }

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
            GroundDistrictBuildings(root.transform, catalog);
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

        public static void RestoreDistrictVisuals(Transform root, RealisticAssetCatalog catalog)
        {
            GroundDistrictBuildings(root, catalog);
            var road = root ? root.Find("RoadAndSidewalks") : null;
            if (!road) return;
            var bed = road.Find("AsphaltRoadbed_200x200");
            if (bed) ConfigureRoadbed(bed);
            // Baked paint must never become a second contact surface for wheels.
            foreach (Transform group in road)
                if (group.name.StartsWith("Markings_", StringComparison.Ordinal))
                    foreach (var collider in group.GetComponentsInChildren<Collider>(true))
                        collider.enabled = false;
        }

        public static void GroundDistrictBuildings(Transform root, RealisticAssetCatalog catalog)
        {
            if (!root) return;
            Material masonry = null;
            foreach (var lot in root.GetComponentsInChildren<Transform>(true))
            {
                bool perimeter = lot.parent && lot.parent.name == "PerimeterEnclosure" &&
                    lot.name.StartsWith("Perimeter_", StringComparison.Ordinal) &&
                    !lot.name.StartsWith("Perimeter_Roadblock_", StringComparison.Ordinal);
                // Some imported children also contain "_Building_" in their prefab names.
                if (!perimeter && !IsDistrictBuilding(lot)) continue;
                GroundBuilding(lot, perimeter ? 0f : SidewalkHeight, catalog, ref masonry);
            }
        }

        public static bool IsDistrictBuilding(Transform lot) =>
            lot && lot.parent && lot.parent.name.StartsWith("District_", StringComparison.Ordinal) &&
            lot.name.Contains("_Building_");

        public static bool EnsureBuildingGrounding(Transform buildingRoot, float groundY, RealisticAssetCatalog catalog = null)
        {
            Material masonry = null;
            return GroundBuilding(buildingRoot, groundY, catalog, ref masonry);
        }

        private static bool GroundBuilding(Transform root, float groundY, RealisticAssetCatalog catalog, ref Material masonry)
        {
            bool Invalid(string reason)
            {
                Debug.LogWarning($"Building grounding skipped ({root}): {reason}");
                return false;
            }

            if (!root) return Invalid("missing root");
            var core = root.Find("SolidCore");
            var plinth = root.Find("GroundBase");
            var shell = new Bounds();
            bool found = false;
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled || renderer.transform == core || renderer.transform == plinth ||
                    !renderer.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
                // Ignore rejected prefab branches even when the entire baked lot is inactive.
                var branch = renderer.transform;
                while (branch != root && branch.gameObject.activeSelf) branch = branch.parent;
                if (branch != root) continue;
                // Measure in lot space so yaw and non-uniform lot scaling are applied just once.
                var matrix = root.worldToLocalMatrix * renderer.localToWorldMatrix;
                var bounds = renderer.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = matrix.MultiplyPoint3x4(new Vector3(
                        (i & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (i & 4) == 0 ? bounds.min.z : bounds.max.z));
                    if (!float.IsFinite(corner.sqrMagnitude)) return Invalid("non-finite shell");
                    if (!found) shell = new Bounds(corner, Vector3.zero);
                    else shell.Encapsulate(corner);
                    found = true;
                }
            }

            float up = root.TransformVector(Vector3.up).y;
            var size = Vector3.Scale(shell.size, root.lossyScale);
            if (!found || !float.IsFinite(size.sqrMagnitude + groundY * groundY) ||
                Mathf.Min(size.x, size.y, size.z) < .01f || up <= .0001f)
                return Invalid("empty or degenerate bounds");

            float bottom = root.TransformPoint(shell.min).y;
            if (bottom + size.y <= groundY) return Invalid("shell below ground");
            // Clamp to a ground-relative target, never accumulate a sink on repeated collection.
            float sink = Mathf.Max(0, bottom - (groundY - .005f));
            if (sink > .0001f) root.position -= Vector3.up * sink;
            float floor = shell.min.y + (groundY - .005f - root.TransformPoint(shell.min).y) / up;
            float height = shell.max.y - floor;
            if (!masonry && core && core.TryGetComponent<MeshRenderer>(out var existing) &&
                existing.sharedMaterial && existing.sharedMaterial.renderQueue <= 2500 &&
                !existing.sharedMaterial.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"))
                masonry = existing.sharedMaterial;
            if (!masonry)
            {
                masonry = StreetMaterial(catalog, "SolidMasonry", catalog ? catalog.brickPbr : default,
                    new Color(.33f, .30f, .29f));
                masonry.SetFloat("_Surface", 0);
                masonry.SetFloat("_ZWrite", 1);
                masonry.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                masonry.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
            }
            FitSolid(root, core, "SolidCore", shell, floor, height * .97f, .94f, masonry);
            FitSolid(root, plinth, "GroundBase", shell, floor, Mathf.Min(height * .25f, 1.2f / up), .985f, masonry);
            if (IsDistrictBuilding(root)) EnsureLotCollision(root, shell);
            // The lot's distance cutoff may already have been baked before the solids existed.
            if (root.TryGetComponent<LODGroup>(out var group) && group.lodCount > 0)
            {
                var levels = group.GetLODs();
                var solid = root.Find("SolidCore").GetComponent<MeshRenderer>();
                var foundation = root.Find("GroundBase").GetComponent<MeshRenderer>();
                bool changed = false;
                for (int i = 0; i < levels.Length; i++)
                {
                    var renderers = new List<Renderer>(levels[i].renderers);
                    if (!renderers.Contains(solid)) renderers.Add(solid);
                    if (!renderers.Contains(foundation)) renderers.Add(foundation);
                    if (renderers.Count == levels[i].renderers.Length) continue;
                    levels[i].renderers = renderers.ToArray();
                    changed = true;
                }
                if (changed) group.SetLODs(levels);
                group.RecalculateBounds();
            }
            return true;
        }

        private static void EnsureLotCollision(Transform root, Bounds shell)
        {
            // A baked lot wall may still use world dimensions from before the facade was scaled.
            // Only refit the single lot box. Preserve compound walls and imported child shapes.
            BoxCollider wall = null;
            // Decorative cubes can still have disabled colliders until the end of the frame.
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
            {
                if (!collider.enabled || collider.isTrigger) continue;
                var branch = collider.transform;
                while (branch != root && branch.gameObject.activeSelf) branch = branch.parent;
                if (branch != root) continue;
                if (wall || collider.transform != root || !(collider is BoxCollider box)) return;
                wall = box;
            }
            if (!wall) wall = root.gameObject.AddComponent<BoxCollider>();
            wall.center = shell.center;
            wall.size = shell.size;
        }

        private static void FitSolid(Transform root, Transform part, string label, Bounds shell,
            float floor, float height, float inset, Material material)
        {
            if (!part)
            {
                CreateVisualBox(root, label, root.position, Vector3.one, material);
                part = root.Find(label);
            }
            part.localRotation = Quaternion.identity;
            part.localPosition = new Vector3(shell.center.x, floor + height * .5f, shell.center.z);
            part.localScale = new Vector3(shell.size.x * inset, height, shell.size.z * inset);
            part.gameObject.SetActive(true);
            if (!part.TryGetComponent<MeshFilter>(out var filter))
                filter = part.gameObject.AddComponent<MeshFilter>();
            if (!filter.sharedMesh) filter.sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            if (!part.TryGetComponent<MeshRenderer>(out var renderer))
                renderer = part.gameObject.AddComponent<MeshRenderer>();
            renderer.enabled = true;
            renderer.sharedMaterial = material;
            // Older baked primitives can retain their cube collider. The lot owns collision.
            foreach (var collider in part.GetComponents<Collider>()) collider.enabled = false;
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
