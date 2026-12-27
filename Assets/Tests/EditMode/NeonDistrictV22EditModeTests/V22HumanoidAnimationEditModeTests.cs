using NeonDistrict.Gameplay.Player;
using NeonDistrict.World;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NeonDistrict.Tests.EditMode
{
    public class V22HumanoidAnimationEditModeTests
    {
        [Test]
        public void InvalidRequestsPreservePoseAndHandFallbackRequiresExactBone()
        {
            var previousScene = SceneManager.GetActiveScene();
            var wasDirty = previousScene.isDirty;
            var testScene = EditorSceneManager.NewPreviewScene();
            var catalog = ScriptableObject.CreateInstance<RealisticAssetCatalog>();
            var idle = new AnimationClip();
            var empty = new AnimationClip();
            try
            {
                var root = new GameObject("TestOperator");
                SceneManager.MoveGameObjectToScene(root, testScene);
                Assert.IsTrue(EditorSceneManager.IsPreviewScene(root.scene));
                Assert.AreEqual(testScene, root.scene);
                idle.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, 0, 1, 1));
                catalog.idleClip = idle;
                catalog.walkClip = empty;
                catalog.pistolShootClip = empty;
                var driver = root.AddComponent<HumanoidRuntimeAnimationDriver>();
                driver.Initialize(root.transform, catalog);
                Assert.IsNull(driver.RightHand);
                var hand = new GameObject("swat:RightHand").transform;
                SceneManager.MoveGameObjectToScene(hand.gameObject, testScene);
                hand.SetParent(root.transform);
                driver.Initialize(root.transform, catalog);
                Assert.AreSame(hand, driver.RightHand);
                Assert.IsTrue(driver.TrySetLoop("Idle"));
                foreach (var action in new[] { null, "", "Unknown", "Walk", "Run", "RifleFire" })
                {
                    Assert.IsFalse(driver.TrySetLoop(action), action);
                    Assert.IsNotEmpty(driver.LastFailureReason);
                    Assert.AreEqual("Idle", driver.CurrentAction);
                }
                Assert.IsFalse(driver.TryPlayOneShot("Idle"));
                Assert.IsFalse(driver.TryPlayOneShot("PistolShoot"));
                Assert.IsFalse(driver.TryPlayOneShot("PistolReload"));
                Assert.IsFalse(driver.SetDriving(true));
                Assert.AreEqual("Idle", driver.CurrentAction);

                // A partially imported catalog still needs a stationary return pose.
                catalog.idleClip = null;
                catalog.pistolIdleClip = idle;
                catalog.pistolShootClip = idle;
                catalog.drivingLoopClip = idle;
                catalog.walkClip = idle;
                driver.Initialize(root.transform, catalog);
                Assert.AreEqual("PistolIdle", driver.CurrentAction);
                Assert.IsFalse(driver.TrySetLoop("Idle"));
                Assert.IsTrue(driver.TryPlayOneShot("PistolShoot"));
                driver.EvaluatePose(1.25f);
                Assert.AreEqual("PistolIdle", driver.CurrentAction);
                Assert.IsTrue(driver.SetDriving(true));
                driver.EvaluatePose(2.25f);
                Assert.AreEqual(.25d, driver.CurrentTime, .0001d);
                Assert.IsFalse(driver.TrySetLoop("Walk"));
                Assert.IsFalse(driver.TryPlayOneShot("PistolShoot"));
                Assert.IsTrue(driver.SetDriving(true));
                Assert.AreEqual(.25d, driver.CurrentTime, .0001d);
                Assert.IsTrue(driver.SetDriving(false));
                Assert.AreEqual("PistolIdle", driver.CurrentAction);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(testScene);
                Object.DestroyImmediate(idle);
                Object.DestroyImmediate(empty);
                Object.DestroyImmediate(catalog);
            }
            Assert.AreEqual(previousScene, SceneManager.GetActiveScene());
            Assert.AreEqual(wasDirty, previousScene.isDirty, "Animation test changed the original scene's dirty flag.");
        }
    }
}
