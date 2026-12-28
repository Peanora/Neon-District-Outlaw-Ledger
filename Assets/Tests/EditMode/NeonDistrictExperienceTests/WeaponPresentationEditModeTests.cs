using System.Linq;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace NeonDistrict.Tests.Experience
{
    public class WeaponPresentationEditModeTests
    {
        [Test]
        public void MissingWeaponReturnsNoPoseAndCreatesNoAnchors()
        {
            var root = new GameObject("Unarmed");
            try
            {
                var combat = root.AddComponent<WeaponCombatController>();
                Assert.IsFalse(combat.TryGetWeaponPose(out var grip, out var support, out bool aiming));
                Assert.IsNull(grip);
                Assert.IsNull(support);
                Assert.IsFalse(aiming);
                Assert.Zero(root.transform.childCount);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void CatalogWeaponsHaveTheMeshesAndMaterialsUsedForAlignment()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RealisticAssetCatalog>(RealisticAssetPaths.CatalogAssetPath);
            Assert.IsNotNull(catalog);
            void Check(GameObject weapon, string path, params string[] names)
            {
                Assert.IsNotNull(weapon, path);
                Assert.AreEqual(path, AssetDatabase.GetAssetPath(weapon));
                var parts = weapon.GetComponentsInChildren<MeshRenderer>();
                Assert.IsNotEmpty(parts, path);
                foreach (var name in names)
                {
                    var part = parts.FirstOrDefault(p => p.name == name);
                    Assert.IsNotNull(part, name);
                    Assert.Greater(part.localBounds.size.sqrMagnitude, 0f, name);
                    Assert.IsNotNull(part.sharedMaterial, name);
                    Assert.Greater(part.GetComponent<MeshFilter>().sharedMesh.vertexCount, 0, name);
                }
            }
            Check(catalog.riflePrefab, RealisticAssetPaths.WeaponRifle,
                "Main_Grip", "Foregrip_Main", "Stock_Main1", "Muzzle");
            Check(catalog.pistolPrefab, RealisticAssetPaths.WeaponPistol, "Side_Grip", "Barrel");
            Check(catalog.meleeBatPrefab, RealisticAssetPaths.WeaponBat);
        }
    }
}
