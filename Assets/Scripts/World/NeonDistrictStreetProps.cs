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

        private static void CullDetails(Transform root, float cutoff = .025f)
        {
            if (root.GetComponentInChildren<LODGroup>(true)) return;
            var group = root.gameObject.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(cutoff, root.GetComponentsInChildren<Renderer>()) });
            group.RecalculateBounds();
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
                        var car = i == 0 ? catalog.sedanPrefab : catalog.sportsCoupePrefab;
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
                        new Vector3(.09f, 2.6f, 2.47f), metal);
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
