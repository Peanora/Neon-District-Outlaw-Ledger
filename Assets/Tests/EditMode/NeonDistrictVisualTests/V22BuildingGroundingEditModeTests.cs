using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static NeonDistrict.World.NeonDistrictWorldBuilder;

namespace NeonDistrict.World.Tests
{
    public abstract class V22VisualSceneFixture
    {
        private Scene original;
        private Scene scratch;
        private bool wasDirty;

        [SetUp]
        public void OpenVisualScene()
        {
            original = SceneManager.GetActiveScene();
            wasDirty = original.isDirty;
            scratch = EditorSceneManager.NewPreviewScene();
        }

        protected GameObject MoveToPreview(GameObject obj)
        {
            try
            {
                SceneManager.MoveGameObjectToScene(obj, scratch);
                Assert.AreEqual(scratch, obj.scene);
                return obj;
            }
            catch
            {
                Object.DestroyImmediate(obj);
                throw;
            }
        }

        [TearDown]
        public void CloseVisualScene()
        {
            if (scratch.IsValid()) EditorSceneManager.ClosePreviewScene(scratch);
            Assert.IsFalse(scratch.IsValid() && scratch.isLoaded, "Visual preview scene remained open.");
            Assert.AreEqual(original, SceneManager.GetActiveScene());
            Assert.AreEqual(wasDirty, original.isDirty, "Visual test changed the original scene's dirty flag.");
        }
    }

    public class V22BuildingGroundingEditModeTests : V22VisualSceneFixture
    {
        [Test]
        public void BakedPaintDoesNotCompeteWithRoadbedForWheelContact()
        {
            var world = MoveToPreview(new GameObject("District"));
            var road = MoveToPreview(new GameObject("RoadAndSidewalks"));
            road.transform.SetParent(world.transform, false);
            var asphalt = road.AddComponent<BoxCollider>();
            var bed = MoveToPreview(GameObject.CreatePrimitive(PrimitiveType.Cube));
            bed.name = "AsphaltRoadbed_200x200";
            bed.transform.SetParent(road.transform, false);
            var surface = bed.GetComponent<BoxCollider>();
            surface.isTrigger = true;
            surface.enabled = false;
            var markings = MoveToPreview(new GameObject("Markings_2"));
            markings.transform.SetParent(road.transform, false);
            var stripe = MoveToPreview(GameObject.CreatePrimitive(PrimitiveType.Cube));
            stripe.transform.SetParent(markings.transform, false);
            RestoreDistrictVisuals(world.transform, null);
            Assert.IsTrue(asphalt.enabled);
            Assert.IsFalse(stripe.GetComponent<Collider>().enabled);
            Assert.IsTrue(surface.enabled);
            Assert.IsFalse(surface.isTrigger);
            Object.DestroyImmediate(surface);
            RestoreDistrictVisuals(world.transform, null);
            RestoreDistrictVisuals(world.transform, null);
            Assert.AreEqual(1, bed.GetComponents<Collider>().Length);
            Assert.IsTrue(bed.GetComponent<BoxCollider>().enabled);

            var rebuilt = bed.GetComponent<BoxCollider>();
            rebuilt.center = Vector3.up;
            rebuilt.size = Vector3.one * .1f;
            var duplicate = bed.AddComponent<BoxCollider>();
            duplicate.center = Vector3.up * .5f;
            RestoreDistrictVisuals(world.transform, null);
            RestoreDistrictVisuals(world.transform, null);
            Assert.IsFalse(duplicate.enabled);
            Assert.IsTrue(rebuilt.enabled);
            Assert.AreEqual(Vector3.zero, rebuilt.center);
            Assert.AreEqual(Vector3.one, rebuilt.size);
            Assert.AreEqual(new Vector3(WorldSize, 1f, WorldSize), bed.transform.localScale);
            Assert.AreEqual(0f, bed.transform.TransformPoint(Vector3.up * .5f).y, .001f);
        }

        [Test]
        public void RestoredLotUsesOneSolidWallWhenFacadeOnlyHasDecorativeColliders()
        {
            var district = MoveToPreview(new GameObject("District_Commercial")).transform;
            var lot = MoveToPreview(new GameObject("Commercial_Building_0_1")).transform;
            lot.SetParent(district, false);
            lot.localScale = new Vector3(15, 18, 15);
            var facade = MoveToPreview(GameObject.CreatePrimitive(PrimitiveType.Cube)).transform;
            facade.SetParent(lot, false);
            facade.localPosition = new Vector3(.1f, .5f, 0);
            facade.GetComponent<Collider>().enabled = false;
            var trigger = lot.gameObject.AddComponent<SphereCollider>();
            trigger.isTrigger = true;
            Material masonry = null;
            try
            {
                RestoreDistrictVisuals(district, null);
                masonry = lot.Find("SolidCore").GetComponent<Renderer>().sharedMaterial;
                RestoreDistrictVisuals(district, null);
                var walls = lot.GetComponents<BoxCollider>();
                Assert.AreEqual(1, walls.Length);
                Assert.IsTrue(walls[0].enabled);
                Assert.IsFalse(walls[0].isTrigger);
                Assert.Less(Vector3.Distance(facade.localPosition, walls[0].center), .001f);
                Assert.Less(Vector3.Distance(Vector3.one, walls[0].size), .001f);
                Assert.IsTrue(trigger.enabled && trigger.isTrigger);

                walls[0].size = lot.lossyScale;
                walls[0].center = Vector3.right * 2f;
                RestoreDistrictVisuals(district, null);
                Assert.AreSame(walls[0], lot.GetComponent<BoxCollider>());
                Assert.AreEqual(1, lot.GetComponents<BoxCollider>().Length);
                Assert.Less(Vector3.Distance(facade.localPosition, walls[0].center), .001f);
                Assert.Less(Vector3.Distance(Vector3.one, walls[0].size), .001f);
                Assert.IsTrue(trigger.enabled && trigger.isTrigger);
            }
            finally
            {
                Object.DestroyImmediate(district.gameObject);
                if (masonry) Object.DestroyImmediate(masonry);
            }
        }

        [Test]
        public void RotatedLotUsesOriginalShellAndStaysGroundedOnRecollection()
        {
            var lot = MoveToPreview(new GameObject("Commercial_Building_1_0")).transform;
            RealisticAssetCatalog catalog = null;
            Material masonry = null;
            try
            {
                catalog = ScriptableObject.CreateInstance<RealisticAssetCatalog>();
                lot.position = new Vector3(20, 1, 20);
                lot.rotation = Quaternion.Euler(0, 90, 0);
                lot.localScale = new Vector3(12, 18, 9);
                Assert.IsFalse(EnsureBuildingGrounding(lot, SidewalkHeight, catalog));
                Assert.AreEqual(0, lot.childCount);
                var facade = MoveToPreview(GameObject.CreatePrimitive(PrimitiveType.Cube)).transform;
                facade.SetParent(lot, false);
                facade.localPosition = new Vector3(.1f, .5f, 0);
                facade.localScale = new Vector3(1, 0, 1);
                Assert.IsFalse(EnsureBuildingGrounding(lot, SidewalkHeight, catalog));
                Assert.AreEqual(1, lot.childCount);
                Assert.AreEqual(1f, lot.position.y);
                facade.localScale = Vector3.one;
                var group = lot.gameObject.AddComponent<LODGroup>();
                group.SetLODs(new[] { new LOD(.012f, new[] { facade.GetComponent<Renderer>() }) });
                Assert.IsTrue(EnsureBuildingGrounding(lot, SidewalkHeight, catalog));
                var core = lot.Find("SolidCore").GetComponent<Renderer>();
                masonry = core.sharedMaterial;
                var plinth = lot.Find("GroundBase").GetComponent<Renderer>();
                var position = lot.position;
                var shell = facade.GetComponent<Renderer>().bounds;
                Assert.AreEqual(SidewalkHeight, shell.min.y, .01f);
                Assert.Less(core.bounds.size.x, shell.size.x);
                Assert.Greater(core.bounds.size.y, shell.size.y * .9f);
                Assert.Greater(plinth.bounds.size.z, core.bounds.size.z);
                Assert.AreEqual(SidewalkHeight, plinth.bounds.min.y, .01f);
                Assert.AreEqual(shell.center.z, core.bounds.center.z, .001f);
                Assert.AreEqual(0f, masonry.GetFloat("_Surface"));
                Assert.AreSame(masonry, plinth.sharedMaterial);
                var rejected = MoveToPreview(new GameObject("RejectedModel")).transform;
                rejected.SetParent(facade, false);
                rejected.gameObject.SetActive(false);
                var hidden = MoveToPreview(GameObject.CreatePrimitive(PrimitiveType.Cube)).transform;
                hidden.SetParent(rejected, false);
                hidden.localPosition = Vector3.up * 10;
                var staleCollider = core.gameObject.AddComponent<BoxCollider>();
                var coreSize = core.bounds.size;
                core.GetComponent<MeshFilter>().sharedMesh = null;
                core.enabled = false;
                plinth.gameObject.SetActive(false);
                Assert.IsTrue(EnsureBuildingGrounding(lot, SidewalkHeight, catalog));
                Assert.IsTrue(core.enabled);
                Assert.IsTrue(core.GetComponent<MeshFilter>().sharedMesh);
                Assert.IsTrue(plinth.gameObject.activeSelf);
                Assert.IsFalse(staleCollider.enabled);
                Assert.Less(Vector3.Distance(coreSize, core.bounds.size), .001f);
                Assert.AreEqual(position, lot.position);
                Assert.AreEqual(3, lot.childCount);
                Assert.AreSame(masonry, core.sharedMaterial);
                var level = group.GetLODs()[0];
                Assert.AreEqual(.012f, level.screenRelativeTransitionHeight, .0001f);
                CollectionAssert.AreEquivalent(new[] { facade.GetComponent<Renderer>(), core, plinth }, level.renderers);
                group.SetLODs(new[] { new LOD(.4f, new[] { facade.GetComponent<Renderer>() }), level });
                Assert.IsTrue(EnsureBuildingGrounding(lot, SidewalkHeight, catalog));
                var levels = group.GetLODs();
                Assert.AreEqual(2, levels.Length);
                Assert.AreEqual(.4f, levels[0].screenRelativeTransitionHeight);
                foreach (var lod in levels)
                    CollectionAssert.AreEquivalent(level.renderers, lod.renderers);
            }
            finally
            {
                Object.DestroyImmediate(lot.gameObject);
                Object.DestroyImmediate(masonry);
                Object.DestroyImmediate(catalog);
            }
        }
    }
}
