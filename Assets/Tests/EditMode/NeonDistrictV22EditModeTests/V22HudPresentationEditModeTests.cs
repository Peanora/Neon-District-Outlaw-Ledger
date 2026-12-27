using System.Reflection;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.UI.Core;
using NeonDistrict.UI.Screens;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace NeonDistrict.Tests.EditMode
{
    public class V22HudPresentationEditModeTests
    {
        [Test]
        public void PromptUsesMountRangeAndDoesNotConsumeInteraction()
        {
            var root = new GameObject("PromptTest");
            try
            {
                root.transform.position = Vector3.up * 500;
                var mount = root.AddComponent<PlayerVehicleMountController>();
                mount.Initialize(root.AddComponent<ThirdPersonPlayerRig>(), null, null);
                var car = new GameObject("Car").AddComponent<RealisticVehicleController>();
                car.transform.SetParent(root.transform, false);
                car.transform.localPosition = Vector3.right * 5.5f;
                car.Initialize(new VehicleConfig { Id = "sedan", DisplayName = "城市轿车", MaxDurability = 100 }, null);
                var coordinator = root.AddComponent<GameRuntimeCoordinator>();
                var type = typeof(GameRuntimeCoordinator);
                type.GetProperty("VehicleMount").SetValue(coordinator, mount);
                var resolve = type.GetMethod("ResolveContextPrompt", BindingFlags.NonPublic | BindingFlags.Instance);
                var args = new object[] { false, null, null };
                int frame = PlayerVehicleMountController.LastInteractConsumedFrame;
                resolve.Invoke(coordinator, args);
                Assert.AreEqual("E", args[1]);
                Assert.AreEqual("驾驶 城市轿车", args[2]);
                Assert.AreEqual(frame, PlayerVehicleMountController.LastInteractConsumedFrame);
                Assert.IsFalse(mount.IsMounted);
                args[0] = true;
                resolve.Invoke(coordinator, args);
                Assert.AreEqual("下车", args[2]);
                args[0] = false;
                car.transform.localPosition = Vector3.right * 5.51f;
                resolve.Invoke(coordinator, args);
                Assert.AreEqual(string.Empty, args[2]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void OnlyVisibleEnemyDamageAcquiresPooledText()
        {
            var root = new GameObject("DamageCanvas", typeof(RectTransform), typeof(Canvas));
            var camera = new GameObject("Projection").AddComponent<Camera>();
            try
            {
                root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
                var presenter = root.AddComponent<FloatingDamagePresenter>();
                var target = camera.gameObject.AddComponent<CombatTargetActor>();
                target.Initialize("guard", "Hostile", 100);
                CombatFeedback Hit(Vector3 point, int amount) => new CombatFeedback("rifle", Vector3.zero,
                    new WeaponHitInfo(true, point, Vector3.back, "rifle", amount, target, null));

                var center = Vector3.forward * 5;
                var valid = Hit(center, 28);
                Assert.IsTrue(presenter.TryShow(valid, camera));
                var label = root.GetComponentInChildren<Text>();
                Assert.AreEqual("-28", label.text);
                Assert.IsNotNull(label.GetComponent<Outline>());
                Assert.IsFalse(label.raycastTarget);
                Assert.IsFalse(presenter.TryShow(default, camera));
                Assert.IsFalse(presenter.TryShow(valid, null));
                Assert.IsFalse(presenter.TryShow(Hit(-center, 28), camera));
                Assert.IsFalse(presenter.TryShow(Hit(Vector3.forward * (camera.farClipPlane + 1), 28), camera));
                camera.orthographic = true;
                camera.nearClipPlane = -10f;
                Assert.IsFalse(presenter.TryShow(Hit(-center, 28), camera));
                Assert.AreEqual(1, presenter.ActiveCount);
                Assert.IsFalse(presenter.TryShow(Hit(center + Vector3.up * 100, 28), camera));
                Assert.IsFalse(presenter.TryShow(Hit(center, 0), camera));
                target.Initialize("civilian", "Civilian", 100);
                Assert.IsFalse(presenter.TryShow(Hit(center, 28), camera));
                Assert.AreEqual(1, presenter.ActiveCount);
                presenter.Clear();
                Assert.AreEqual(0, presenter.ActiveCount);
                Assert.IsTrue(presenter.TryShow(valid, camera));
                Assert.AreSame(label, root.GetComponentInChildren<Text>());
            }
            finally
            {
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(root);
            }
        }
    }
}
