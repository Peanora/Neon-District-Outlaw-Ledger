using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using static NeonDistrict.World.NeonDistrictWorldBuilder;
using Object = UnityEngine.Object;

namespace NeonDistrict.World.Tests
{
    public class DistrictLayoutEditModeTests
    {
        private GameObject root;
        private RealisticAssetCatalog catalog;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("LayoutTest");
            catalog = ScriptableObject.CreateInstance<RealisticAssetCatalog>();
        }

        [TearDown]
        public void TearDown()
        {
            var materials = root.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials)
                .Where(m => m && !UnityEditor.EditorUtility.IsPersistent(m)).Distinct().ToArray();
            Object.DestroyImmediate(root);
            foreach (var material in materials) Object.DestroyImmediate(material);
            Object.DestroyImmediate(catalog);
        }

        [Test]
        public void InvalidArgumentsAndIncompleteProbesAreRejected()
        {
            Assert.AreEqual("result", Assert.Throws<ArgumentNullException>(() => BuildVisualDistrict(null)).ParamName);
            foreach (var input in new[] { new WorldBuildResult { WorldRoot = root }, new WorldBuildResult { Catalog = catalog } })
                Assert.AreEqual("District world root and catalog are required.",
                    Assert.Throws<InvalidOperationException>(() => BuildVisualDistrict(input)).Message);
            Assert.AreEqual("worldRoot", Assert.Throws<ArgumentNullException>(() => GetDistrictProbes(null)).ParamName);
            Assert.AreEqual("District reflection probes are incomplete.",
                Assert.Throws<InvalidOperationException>(() => GetDistrictProbes(root.transform)).Message);
        }

        [Test]
        public void LotsKeepRoadsGarageAndAnchorsClearAndLampsStandOnPavement()
        {
            var prefab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            prefab.transform.rotation = Quaternion.Euler(90, 0, 0);
            prefab.transform.localScale = new Vector3(2, 4, 7);
            catalog.commercialBuildingPrefabs.Add(prefab);
            var result = new WorldBuildResult { WorldRoot = root, Catalog = catalog };
            try
            {
                BuildVisualDistrict(result);
                BuildVisualDistrict(result);
            }
            finally
            {
                Object.DestroyImmediate(prefab);
            }

            var all = root.GetComponentsInChildren<Transform>();
            var bounds = new List<Bounds>();
            var approach = new Bounds(new Vector3(34, 2, -15), new Vector3(14, 4, 14));
            Assert.AreEqual(4, result.DistrictAnchors.Count);
            foreach (var district in result.DistrictAnchors.Values)
            {
                var lots = district.parent.Cast<Transform>().Where(t => t.name.Contains("_Building_")).ToArray();
                Assert.GreaterOrEqual(lots.Length, 10, district.name);
                foreach (var lot in lots)
                {
                    var box = ComputeCombinedBounds(lot.gameObject);
                    Assert.That(box.min.y, Is.EqualTo(SidewalkHeight).Within(.01f), lot.name);
                    Assert.Greater(Mathf.Abs(box.center.x) - box.extents.x, HalfRoadWidth);
                    Assert.Greater(Mathf.Abs(box.center.z) - box.extents.z, HalfRoadWidth);
                    Assert.IsFalse(box.Intersects(approach), lot.name);
                    Assert.IsFalse(box.Contains(district.position + Vector3.up), lot.name);
                    Assert.IsFalse(bounds.Any(b => b.Intersects(box)), lot.name);
                    Assert.IsTrue(lot.GetComponentInChildren<LODGroup>() != null);
                    bounds.Add(box);
                }
            }
            Assert.GreaterOrEqual(bounds.Count, 40);
            Assert.AreEqual(bounds.Count, result.SpawnedBuildingsCount);
            foreach (var side in new[] { "North", "East", "South", "West" })
            {
                var tower = root.transform.Find($"PerimeterEnclosure/Perimeter_{side}_0");
                var box = ComputeCombinedBounds(tower.gameObject);
                Assert.Greater(box.size.y, 30);
                Assert.Greater(Mathf.Max(Mathf.Abs(box.center.x), Mathf.Abs(box.center.z)), HalfWorldSize);
            }
            Assert.AreEqual(4, all.Count(t => t.name == "StopLine"));
            Assert.AreEqual(8, all.Count(t => t.name.StartsWith("DoubleYellow_")));
            Assert.GreaterOrEqual(all.Count(t => t.name.StartsWith("Crosswalk_")), 40);
            var lamps = all.Where(t => t.name.StartsWith("StreetLamp_")).ToArray();
            Assert.GreaterOrEqual(lamps.Length, 40);
            foreach (var lamp in lamps)
            {
                var box = ComputeCombinedBounds(lamp.gameObject);
                Assert.That(box.min.y, Is.EqualTo(SidewalkHeight).Within(.01f), lamp.name);
                Assert.Greater(box.size.y, 3 * Mathf.Max(box.size.x, box.size.z));
                var head = lamp.Find("LampHead").GetComponent<Renderer>();
                Assert.Greater(head.bounds.center.y, box.max.y - .5f);
                Assert.Greater(head.sharedMaterial.GetColor("_EmissionColor").maxColorComponent, 1);
            }

            var probes = GetDistrictProbes(root.transform);
            Assert.AreNotSame(probes, GetDistrictProbes(root.transform));
            Assert.AreEqual(3, root.GetComponentsInChildren<ReflectionProbe>().Length);
            Assert.AreEqual(new Vector3(0, 3, 0), probes[0].transform.position);
            StringAssert.EndsWith(AnchorCommercial, probes[1].name);
            StringAssert.EndsWith(AnchorIndustrial, probes[2].name);
            var duplicate = new GameObject(probes[0].name);
            duplicate.transform.SetParent(root.transform);
            duplicate.AddComponent<ReflectionProbe>();
            Assert.AreEqual("District reflection probes are incomplete.",
                Assert.Throws<InvalidOperationException>(() => GetDistrictProbes(root.transform)).Message);
        }
    }
}
