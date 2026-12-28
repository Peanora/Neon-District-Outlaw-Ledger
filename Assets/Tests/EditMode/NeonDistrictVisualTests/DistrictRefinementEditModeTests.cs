using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.World.Tests
{
    public class DistrictRefinementEditModeTests
    {
        [Test]
        public void MissingInputsAreReportedWithoutChangingTheRoot()
        {
            var root = new GameObject("District");
            try
            {
                Assert.IsFalse(DistrictVisualRefinement.TryApply(null, null, out var reason));
                Assert.AreEqual("MissingDistrictRoot", reason);
                Assert.IsFalse(DistrictVisualRefinement.TryApply(root, null, out reason));
                Assert.AreEqual("MissingAssetCatalog", reason);
                Assert.IsNull(root.GetComponent<DistrictVisualRefinement>());
                Assert.Zero(root.transform.childCount);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase("asphalt_05_diff_2k", 16)]
        [TestCase("Oversized", 2049)]
        public void UnsafeSharedMapsAreReplacedOnceWithoutEditingTheSource(string name, int width)
        {
            var catalog = ScriptableObject.CreateInstance<RealisticAssetCatalog>();
            var root = new GameObject("District");
            var map = new Texture2D(width, 8) { name = name };
            var source = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Mat_Asphalt_2K" };
            source.SetTexture("_BaseMap", map);
            catalog.asphaltPbr.albedo = map;
            try
            {
                var renderers = new MeshRenderer[2];
                for (int i = 0; i < renderers.Length; i++)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.transform.SetParent(root.transform, false);
                    renderers[i] = go.GetComponent<MeshRenderer>();
                    renderers[i].sharedMaterial = source;
                }
                Assert.IsTrue(DistrictVisualRefinement.TryApply(root, catalog, out var reason));
                Assert.AreEqual("", reason);
                var surface = renderers[0].sharedMaterial;
                var aggregate = surface.GetTexture("_BaseMap");
                Assert.AreNotSame(source, surface);
                Assert.IsNotNull(aggregate);
                Assert.AreNotSame(map, aggregate);
                Assert.LessOrEqual(Mathf.Max(aggregate.width, aggregate.height), 2048);
                Assert.Greater(aggregate.mipmapCount, 1);
                Assert.IsTrue(surface.enableInstancing);
                Assert.IsTrue(DistrictVisualRefinement.TryApply(root, catalog, out reason));
                Assert.IsEmpty(reason);
                foreach (var r in renderers) Assert.AreSame(surface, r.sharedMaterial);
                Assert.AreSame(map, source.GetTexture("_BaseMap"));
                Assert.AreSame(map, catalog.asphaltPbr.albedo);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(map);
                Object.DestroyImmediate(catalog);
            }
        }
    }
}
