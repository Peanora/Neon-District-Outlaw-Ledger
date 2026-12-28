using UnityEngine;

namespace NeonDistrict.World
{
    public static partial class NeonDistrictWorldBuilder
    {
        private static Material StreetMaterial(RealisticAssetCatalog catalog, string label, PbrTextureSet textures, Color tint)
        {
            var material = RealisticAssetCatalog.CreateUrpPbrMaterial("ND21_" + label, textures,
                new Vector2(4, 4), .34f, tint, catalog: catalog);
            material.enableInstancing = true;
            return material;
        }

        // Use the original where affordable. The high-density scans have no low-poly tier.
        private static void PrepareStreetPatterns(Transform staging, RealisticAssetCatalog catalog,
            DistrictVisualRefinement refinement)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var cylinder = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cube.transform.SetParent(staging, false);
            cylinder.transform.SetParent(staging, false);
            Material Finish(string name, Color color) =>
                refinement.Own(StreetMaterial(catalog, name, catalog.curbPbr, color));
            var stone = Finish("BarrierStone", new Color(.73f, .72f, .68f));
            var paint = Finish("SafetyPaint", new Color(1, .35f, .08f));
            var iron = Finish("Iron", new Color(.28f, .32f, .36f));
            iron.SetFloat("_Metallic", .7f);
            void Part(Transform root, Vector3 position, Vector3 size, Material mat, bool round = false)
            {
                var part = CreateGroup(root, mat.name);
                part.localPosition = position;
                part.localScale = size;
                part.gameObject.AddComponent<MeshFilter>().sharedMesh =
                    (round ? cylinder : cube).GetComponent<MeshFilter>().sharedMesh;
                part.gameObject.AddComponent<MeshRenderer>().sharedMaterial = mat;
            }
            if (!DistrictVisualRefinement.Repeatable(catalog.concreteBarrierPrefab))
            {
                var barrier = CreateGroup(staging, "TrafficDivider");
                Part(barrier, Vector3.up * .14f, new Vector3(3, .28f, .62f), stone);
                Part(barrier, Vector3.up * .55f, new Vector3(2.94f, .54f, .28f), stone);
                for (int i = -1; i <= 1; i++)
                    Part(barrier, new Vector3(i, .6f, 0), new Vector3(.37f, .23f, .31f), paint);
                catalog.concreteBarrierPrefab = barrier.gameObject;
            }
            if (!DistrictVisualRefinement.Repeatable(catalog.fireHydrantPrefab))
            {
                var hydrant = CreateGroup(staging, "Hydrant");
                Part(hydrant, Vector3.up * .05f, new Vector3(.39f, .05f, .39f), iron, true);
                Part(hydrant, Vector3.up * .46f, new Vector3(.24f, .36f, .24f), paint, true);
                Part(hydrant, Vector3.up * .82f, new Vector3(.31f, .05f, .31f), iron, true);
                Part(hydrant, Vector3.up * .56f, new Vector3(.16f, .24f, .16f), iron, true);
                hydrant.GetChild(3).localRotation = Quaternion.Euler(0, 0, 90);
                catalog.fireHydrantPrefab = hydrant.gameObject;
            }
            if (!DistrictVisualRefinement.Repeatable(catalog.chainlinkFencePrefab))
            {
                var fence = CreateGroup(staging, "DockRailing");
                for (int i = -6; i <= 6; i++)
                    Part(fence, new Vector3(i * .31f, .95f, 0), new Vector3(.05f, 1.9f, .05f), iron);
                foreach (float y in new[] { .17f, 1.78f })
                    Part(fence, Vector3.up * y, new Vector3(3.9f, .09f, .1f), iron);
                catalog.chainlinkFencePrefab = fence.gameObject;
            }
        }

        private static void CullDetails(Transform root, float cutoff = .025f)
        {
            var authored = root.GetComponentsInChildren<LODGroup>(true);
            if (authored.Length > 0)
            {
                foreach (var lod in authored)
                {
                    var levels = lod.GetLODs();
                    int last = levels.Length - 1;
                    if (last < 0 || levels[last].screenRelativeTransitionHeight > 0) continue;
                    levels[last].screenRelativeTransitionHeight = last == 0 ? cutoff :
                        Mathf.Min(cutoff, levels[last - 1].screenRelativeTransitionHeight * .5f);
                    lod.SetLODs(levels);
                }
                return;
            }
            var group = root.gameObject.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(cutoff, root.GetComponentsInChildren<Renderer>()) });
            group.RecalculateBounds();
        }

        internal static void CullStreetModels(Transform district)
        {
            foreach (var area in new[] { "StreetFurnitureAndVehicles", "District_SafehouseGarage" })
            {
                var group = district.Find(area);
                if (!group) continue;
                foreach (Transform item in group)
                {
                    if (!item.GetComponentInChildren<MeshRenderer>(true)) continue;
                    if (item.name.StartsWith("Vehicle_")) CullDetails(item, .033f);
                    else if (item.name == "Safehouse_GarageBuilding") CullDetails(item, .06f);
                    else if (item.name.StartsWith("Safehouse_") && item.name != "Safehouse_ShowroomFloor")
                        CullDetails(item, .022f);
                }
            }
        }

        internal static void FrameGarage(Transform garage, Material steel)
        {
            var sign = garage.Find("Safehouse_EntranceSign");
            if (!sign.TryGetComponent<Renderer>(out var panel) || !panel.sharedMaterial) return;
            var cyan = panel.sharedMaterial;
            var portal = CreateGroup(garage, "GaragePortal");
            portal.localPosition = sign.localPosition;
            void Part(string label, Vector3 offset, Vector3 size, Material mat, float roll = 0)
            {
                var part = CreateVisualBox(portal, label, portal.TransformPoint(offset), size, mat);
                part.localRotation = Quaternion.Euler(0, 0, roll);
            }

            // Keep the original luminous rim. A dark face separates the inward pointing arrows.
            Part("Lintel", new Vector3(0, 0, -.28f), new Vector3(15.3f, .85f, .37f), steel);
            Part("Inset", new Vector3(0, 0, .17f), new Vector3(5.06f, .57f, .05f), steel);
            bool canopy = !garage.Find("Safehouse_GarageBuilding");
            if (canopy)
                Part("Roof", new Vector3(0, .47f, -8.15f), new Vector3(16, .22f, 16), steel);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 7.45f;
                Part("Pillar", new Vector3(x, -3.1f, -.25f), new Vector3(.38f, 6.2f, .42f), steel);
                Part("EdgeLight", new Vector3(x, -2.95f, 0), new Vector3(.09f, 5.3f, .1f), cyan);
                if (canopy)
                    Part("RearPillar", new Vector3(x, -2.9f, -15.65f), new Vector3(.38f, 6.5f, .42f), steel);
                for (int arrow = 0; arrow < 3; arrow++)
                for (int half = -1; half <= 1; half += 2)
                    Part("Chevron", new Vector3(side * (.72f + arrow * .65f), half * .1f, .23f),
                        new Vector3(.35f, .075f, .05f), cyan, side * half * 37);
            }
            CullDetails(portal, .056f);
        }

        private static void AddShopSign(Transform block, Material neon, WorldBuildResult result)
        {
            var sign = CreateAnchor(block.parent, "Commercial_NeonSign",
                block.position + block.forward * 7.5f + Vector3.up * 4.6f);
            sign.rotation = block.rotation;
            CreateVisualBox(sign, "Lightbox", sign.position + sign.forward * .15f, new Vector3(6, .72f, .3f), neon);
            CreateVisualBox(sign, "Underline", sign.position + sign.forward * .15f - Vector3.up * .62f,
                new Vector3(6, .09f, .3f), neon);
            CullDetails(sign);
            result.SpawnedPropsCount++;
        }

        private static void BuildStreetDetails(WorldBuildResult result)
        {
            var catalog = result.Catalog;
            var root = result.WorldRoot.transform;
            var street = root.Find("StreetFurnitureAndVehicles");
            var road = root.Find("RoadAndSidewalks");
            var white = StreetMaterial(catalog, "RoadWhite", default, new Color(.84f, .84f, .79f));
            var yellow = StreetMaterial(catalog, "RoadYellow", default, new Color(.95f, .62f, .06f));
            var metal = StreetMaterial(catalog, "Steel", default, new Color(.18f, .22f, .26f));
            metal.SetFloat("_Metallic", .72f);
            var head = RealisticAssetCatalog.CreateEmissiveMaterial("ND21_NeonLampHead", Color.white,
                new Color(1, .82f, .56f), 3, catalog);
            head.enableInstancing = true;
            result.NeonEmissiveMaterials.Add(head);
            var sedan = DistrictVisualRefinement.Repeatable(catalog.sedanPrefab) ? catalog.sedanPrefab : null;
            var parkedCoupe = DistrictVisualRefinement.Repeatable(catalog.sportsCoupePrefab)
                ? catalog.sportsCoupePrefab : sedan;
            int lamp = 0;
            for (int arm = 0; arm < 4; arm++)
            {
                var turn = Quaternion.Euler(0, arm * 90, 0);
                var markings = CreateGroup(road, "Markings_" + arm);
                markings.rotation = turn;
                for (int i = -7; i <= 7; i++)
                    CreateVisualBox(markings, $"Crosswalk_{i}", turn * new Vector3(i, .009f, 10),
                        new Vector3(.54f, .008f, 2.8f), white);
                CreateVisualBox(markings, "StopLine", turn * new Vector3(-4, .009f, 12.3f),
                    new Vector3(7.3f, .008f, .38f), white);
                for (int side = -1; side <= 1; side += 2)
                {
                    CreateVisualBox(markings, "DoubleYellow_" + side, turn * new Vector3(.18f * side, .009f, 52),
                        new Vector3(.14f, .008f, 80), yellow);
                    Vector3 Curb(float d) => turn * new Vector3(side * 9.35f, SidewalkHeight, d);
                    foreach (int d in new[] { 14, 26, 42, 54, 66, 78, 90 })
                        BuildLamp(result, street, ++lamp, Curb(d), turn * Quaternion.Euler(0, -90 * side, 0), metal, head);

                    string id = $"{arm}_{side}";
                    void Place(GameObject prefab, string label, float distance, float length)
                    {
                        PlaceGroundedAsset(prefab, street, $"Street_{label}_{id}", Curb(distance),
                            arm * 90, length, false, true, ref result.SpawnedPropsCount);
                    }
                    Place(catalog.fireHydrantPrefab, "FireHydrant", 18, .9f);
                    Place(catalog.trashCanPrefab, "TrashCan", 45, 1.05f);
                    Place(catalog.utilityBoxPrefab, "UtilityBox", 60, 1.5f);
                    Place(catalog.concreteBarrierPrefab, "Barrier", 84, 1.6f);
                    for (int i = 0; i < 2; i++)
                    {
                        var car = i == 0 && sedan ? sedan : parkedCoupe;
                        var spot = turn * new Vector3(side * 11, SidewalkHeight, 50 + i * 24);
                        var parked = PlaceGroundedAsset(car, street, $"Vehicle_Parked_{id}_{i}", spot,
                            arm * 90, 4.4f, false, true, ref result.SpawnedVehiclesCount);
                        if (parked) result.SpawnedPropsCount++;
                    }
                }
            }
            BuildFreightYard(result, metal);
        }

        private static void BuildLamp(WorldBuildResult result, Transform street, int id, Vector3 position,
            Quaternion facing, Material metal, Material head)
        {
            var pole = CreateAnchor(street, "StreetLamp_" + id, position);
            pole.rotation = facing;
            void Part(string label, float y, float z, Vector3 size, Material mat)
                => CreateVisualBox(pole, label, pole.TransformPoint(0, y, z), size, mat);
            Part("Foot", .24f, 0, new Vector3(.34f, .48f, .34f), metal);
            Part("Column", 3.24f, 0, new Vector3(.13f, 5.52f, .13f), metal);
            Part("Arm", 6.09f, .49f, new Vector3(.22f, .18f, 1.2f), metal);
            Part("LampHead", 5.94f, .72f, new Vector3(.37f, .12f, .74f), head);
            var collider = pole.gameObject.AddComponent<BoxCollider>();
            collider.center = Vector3.up * 3;
            collider.size = new Vector3(.28f, 6, .28f);
            result.StreetLights.Add(CreatePointLight(street, "StreetLampLight_" + id,
                pole.TransformPoint(0, 5.8f, .72f), new Color(1, .82f, .56f), 11, 12));
            CullDetails(pole);
            result.SpawnedPropsCount++;
        }

        private static void BuildFreightYard(WorldBuildResult result, Material metal)
        {
            var dock = result.DistrictAnchors[AnchorIndustrial].parent;
            var catalog = result.Catalog;
            var paint = StreetMaterial(catalog, "Container", catalog.curbPbr, new Color(.63f, .21f, .09f));
            for (int i = 0; i < 4; i++)
            {
                var pos = new Vector3(-57, SidewalkHeight, -32 - i * 4);
                var container = CreateAnchor(dock, "Dock_Container_" + i, pos);
                CreateVisualBox(container, "Shell", pos + Vector3.up * 1.3f, new Vector3(6, 2.6f, 2.4f), paint);
                for (int rib = -5; rib <= 5; rib++)
                    CreateVisualBox(container, "Rib", pos + new Vector3(rib * .55f, 1.3f, 0),
                        new Vector3(.09f, 2.56f, 2.47f), metal);
                var box = container.gameObject.AddComponent<BoxCollider>();
                box.center = Vector3.up * 1.3f;
                box.size = new Vector3(6, 2.6f, 2.47f);
                CullDetails(container);
                result.SpawnedPropsCount++;
                PlaceGroundedAsset(catalog.chainlinkFencePrefab, dock, "Dock_Fence_" + i,
                    pos + Vector3.left * 5, 90, 3.9f, true, true, ref result.SpawnedPropsCount);
                for (int j = 0; j < 3; j++)
                    PlaceGroundedAsset(catalog.militaryCratePrefab, dock, $"Dock_Crate_{i}_{j}",
                        new Vector3(-32 - i * 3, SidewalkHeight, -55 - j * 3), 0, 2, true, true, ref result.SpawnedPropsCount);
            }
        }
    }
}
