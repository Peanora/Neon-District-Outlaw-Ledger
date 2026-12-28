using NeonDistrict.Gameplay.Vehicles;
using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.Tests.Experience
{
    public class VehicleResponseEditModeTests
    {
        [TestCase(0f, 7f, 0f, 0f)]
        [TestCase(3f, -5f, 4f, 18f)]
        [TestCase(0f, 0f, -10f, 36f)]
        public void DashboardUsesHorizontalSpeedInEitherDirection(float x, float y, float z, float expected)
        {
            var root = new GameObject("Vehicle");
            try
            {
                var car = root.AddComponent<RealisticVehicleController>();
                var body = root.GetComponent<Rigidbody>();
                var velocity = new Vector3(x, y, z);
                body.linearVelocity = velocity;
                Assert.That(car.DisplaySpeedKph, Is.EqualTo(expected).Within(0.001f));
                Assert.AreEqual(car.DisplaySpeedKph, car.GetDashboardState().SpeedKmh);
                Assert.AreEqual(velocity, body.linearVelocity);
                Assert.IsFalse(car.IsPlayerControlled);
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void UnboundMountHasNoTargetAndDoesNotConsumeInteraction()
        {
            var root = new GameObject("UnboundMount");
            try
            {
                var mount = root.AddComponent<PlayerVehicleMountController>();
                int consumed = PlayerVehicleMountController.LastInteractConsumedFrame;
                Assert.IsFalse(mount.TryGetEntryTarget(out var entry));
                Assert.IsNull(entry);
                Assert.IsFalse(mount.TryGetDrivenVehicle(out var driven));
                Assert.IsNull(driven);
                Assert.AreEqual(consumed, PlayerVehicleMountController.LastInteractConsumedFrame);
                Assert.AreEqual(InputOwnerMode.PlayerOnFoot, mount.ActiveInputOwner);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
