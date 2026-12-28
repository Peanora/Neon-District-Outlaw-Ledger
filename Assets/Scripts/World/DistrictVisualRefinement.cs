using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeonDistrict.World
{
    [DisallowMultipleComponent]
    public sealed class DistrictVisualRefinement : MonoBehaviour
    {
        private readonly List<Object> owned = new();
        private Texture2D asphalt, paving, concrete;
        private bool applied;

        public static bool TryApply(GameObject districtRoot, RealisticAssetCatalog catalog, out string reason)
        {
            if (!districtRoot) { reason = "MissingDistrictRoot"; return false; }
            if (!catalog) { reason = "MissingAssetCatalog"; return false; }
            reason = string.Empty;
            if (!districtRoot.TryGetComponent<DistrictVisualRefinement>(out var pass))
                pass = districtRoot.AddComponent<DistrictVisualRefinement>();
            if (pass.applied) return true;

            pass.RefineMaterials(catalog);
            pass.TrimCurbCorners();
            NeonDistrictWorldBuilder.CullStreetModels(districtRoot.transform);
            var garage = districtRoot.transform.Find("District_SafehouseGarage");
            if (garage && garage.Find("Safehouse_EntranceSign") && !garage.Find("GaragePortal"))
            {
                var steel = pass.Surface(catalog, "Portal_BrushedSteel", pass.Concrete, new Vector2(6, 1));
                steel.SetColor("_BaseColor", new Color(.16f, .21f, .27f));
                steel.SetFloat("_Metallic", .65f);
                NeonDistrictWorldBuilder.FrameGarage(garage, steel);
            }
            pass.applied = true;
            return true;
        }

        // The four legacy catalog sets refer to texture-only kits. Never edit the catalog asset.
        internal RealisticAssetCatalog StreetCatalog(RealisticAssetCatalog source)
        {
            var copy = Instantiate(source);
            copy.asphaltPbr = new PbrTextureSet { albedo = Asphalt };
            copy.sidewalkPbr = new PbrTextureSet { albedo = Paving };
            copy.curbPbr = copy.brickPbr = new PbrTextureSet { albedo = Concrete };
            copy.commercialBuildingPrefabs.RemoveAll(model => !Repeatable(model));
            copy.downtownBuildingPrefabs.RemoveAll(model => !Repeatable(model));
            if (!Repeatable(copy.modularApartmentPrefab)) copy.modularApartmentPrefab = null;
            return copy;
        }

        internal static bool Repeatable(GameObject model)
        {
            if (!model) return false;
            int vertices = 0;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh) vertices += filter.sharedMesh.vertexCount;
            return vertices > 0 && vertices <= 40000;
        }

        internal static bool Usable(Texture texture)
        {
            if (!texture || texture.width > 2048 || texture.height > 2048) return false;
            string name = texture.name;
            foreach (string prefix in excluded)
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private static readonly string[] excluded =
        {
            "asphalt_05", "asphalt_01", "concrete_pavement", "painted_concrete_02",
            "red_brick_03", "brick_wall_001", "concrete_wall_001", "Sidewalk_Corner_A"
        };

        private void RefineMaterials(RealisticAssetCatalog catalog)
        {
            var shared = new Dictionary<Material, Material>();
            Material missing = null;
            foreach (var renderer in GetComponentsInChildren<MeshRenderer>(true))
            {
                var slots = renderer.sharedMaterials;
                bool changed = slots.Length == 0;
                if (changed) slots = new Material[1];
                for (int i = 0; i < slots.Length; i++)
                {
                    var source = slots[i];
                    Material replacement;
                    if (!source || !source.shader || source.shader.name == "Hidden/InternalErrorShader")
                    {
                        if (!missing) missing = Surface(catalog, "District_Concrete", Concrete, Vector2.one);
                        replacement = missing;
                    }
                    else if (!shared.TryGetValue(source, out replacement))
                    {
                        replacement = Resolve(catalog, source);
                        shared.Add(source, replacement);
                    }
                    if (source == replacement) continue;
                    slots[i] = replacement;
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = slots;
            }
        }

        private Material Resolve(RealisticAssetCatalog catalog, Material source)
        {
            // Reuse authored maps and shader settings. Only clone once per shared material.
            Material copy = null;
            foreach (string key in source.GetTexturePropertyNames())
            {
                var texture = source.GetTexture(key);
                if (!texture || Usable(texture)) continue;
                if (!copy) copy = Own(new Material(source) { name = source.name });
                copy.SetTexture(key, null);
                if (key == "_BumpMap") copy.DisableKeyword("_NORMALMAP");
                if (key == "_MetallicGlossMap") copy.DisableKeyword("_METALLICSPECGLOSSMAP");
            }

            var result = copy ? copy : source;
            if (source.shader.name == "Standard" || source.shader.name == "Standard (Specular setup)")
            {
                var lit = Surface(catalog, source.name, result.mainTexture ? result.mainTexture : Concrete,
                    source.mainTextureScale);
                lit.mainTextureOffset = source.mainTextureOffset;
                lit.SetColor("_BaseColor", source.color);
                lit.SetFloat("_Smoothness", source.GetFloat("_Glossiness"));
                if (source.HasFloat("_Metallic")) lit.SetFloat("_Metallic", source.GetFloat("_Metallic"));
                return lit;
            }
            if (result.HasTexture("_BaseMap") && !result.GetTexture("_BaseMap"))
            {
                switch (source.name)
                {
                    case "Mat_Asphalt_2K": return Surface(catalog, source.name, Asphalt, Vector2.one * 28);
                    case "Mat_Sidewalk_2K": return Surface(catalog, source.name, Paving, Vector2.one * 18);
                    case "Mat_SafehouseShowroomFloor": return Surface(catalog, source.name, Paving, Vector2.one * 6);
                    case "Mat_Curb_2K": return Surface(catalog, source.name, Concrete, new Vector2(12, 2));
                    case "ND21_Facade":
                    case "ND21_Container": return Surface(catalog, source.name, Concrete, Vector2.one * 4);
                }
                if (copy && source.GetTexture("_BaseMap")) copy.SetTexture("_BaseMap", Concrete);
            }
            if (!result.enableInstancing && result.shader.name == "Universal Render Pipeline/Lit")
            {
                if (!copy) copy = Own(new Material(source) { name = source.name });
                copy.enableInstancing = true;
            }
            return copy ? copy : source;
        }

        private Material Surface(RealisticAssetCatalog catalog, string label, Texture map, Vector2 scale)
        {
            var mat = Own(RealisticAssetCatalog.CreateUrpPbrMaterial(label, default, scale, .3f,
                new Color(.8f, .81f, .82f), catalog: catalog));
            mat.SetTexture("_BaseMap", map);
            mat.SetTextureScale("_BaseMap", scale);
            mat.enableInstancing = true;
            return mat;
        }

        private Texture2D Asphalt => asphalt ? asphalt : asphalt = Grain("AsphaltAggregate", 94, false);
        private Texture2D Paving => paving ? paving : paving = Grain("PavingSlabs", 184, true);
        private Texture2D Concrete => concrete ? concrete : concrete = Grain("CastConcrete", 205, false);

        // Repeatable aggregate with mipmaps for grazing views down the avenues.
        private Texture2D Grain(string label, int tone, bool joints)
        {
            const int size = 256;
            var map = Own(new Texture2D(size, size, TextureFormat.RGBA32, true)
                { name = label, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8 });
            var pixels = new Color32[size * size];
            var random = new System.Random(tone);
            for (int i = 0; i < pixels.Length; i++)
            {
                int x = i % size, y = i / size;
                int value = tone + random.Next(-25, 26);
                if (joints)
                {
                    value += (x / 64 * 7 + y / 64 * 13) % 17 - 8;
                    if (x % 64 == 0 || y % 64 == 0) value -= 76;
                    else if (x % 64 == 1 || y % 64 == 1) value += 16;
                }
                byte c = (byte)value;
                pixels[i] = new Color32(c, c, c, 255);
            }
            map.SetPixels32(pixels);
            map.Apply(true, true);
            return map;
        }

        private void TrimCurbCorners()
        {
            var roads = transform.Find("RoadAndSidewalks");
            if (!roads) return;
            foreach (Transform strip in roads)
            {
                if (!strip.name.EndsWith("_CurbEW", StringComparison.Ordinal)) continue;
                var northSouth = roads.Find(strip.name.Replace("_CurbEW", "_CurbNS"));
                if (!northSouth || !Mathf.Approximately(strip.localScale.x, northSouth.localScale.z)) continue;
                float trim = northSouth.localScale.x;
                strip.localScale -= Vector3.right * trim;
                strip.localPosition += Vector3.right * (Mathf.Sign(strip.localPosition.x) * trim * .5f);
            }
        }

        internal T Own<T>(T value) where T : Object
        {
            owned.Add(value);
            return value;
        }

        private void OnDestroy()
        {
            foreach (var item in owned)
                if (item)
                {
                    if (Application.isPlaying) Destroy(item);
                    else DestroyImmediate(item);
                }
        }
    }
}
