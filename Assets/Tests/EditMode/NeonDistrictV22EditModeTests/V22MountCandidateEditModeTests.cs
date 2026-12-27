using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.AI;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.Tests.EditMode
{
    public class V22MountCandidateEditModeTests
    {
        [Test]
        public void QueryIsReadOnlyInclusiveAndStableAndSkipsInvalidCars()
        {
            var root = new GameObject("MountQuery");
            try
            {
                root.transform.position = Vector3.up * 500f;
                var rig = root.AddComponent<ThirdPersonPlayerRig>();
                var mount = root.AddComponent<PlayerVehicleMountController>();
                mount.Initialize(rig, null, null);
                RealisticVehicleController Car(string id, float x)
                {
                    var obj = new GameObject(id);
                    obj.transform.SetParent(root.transform, false);
                    obj.transform.localPosition = Vector3.right * x;
                    var car = obj.AddComponent<RealisticVehicleController>();
                    car.Initialize(new VehicleConfig { Id = id, MaxDurability = 100 }, null);
                    return car;
                }

                var b = Car("b", 5.5f);
                var a = Car("a", -5.5f);
                int frame = PlayerVehicleMountController.LastInteractConsumedFrame;
                for (int i = 0; i < 2; i++)
                {
                    Assert.IsTrue(mount.TryGetMountCandidate(out var candidate));
                    Assert.AreSame(a.gameObject, candidate.Root);
                    Assert.AreEqual(5.5f, candidate.Distance);
                    Assert.IsFalse(candidate.IsTraffic);
                }
                Assert.AreEqual(frame, PlayerVehicleMountController.LastInteractConsumedFrame);
                Assert.IsFalse(a.IsPlayerControlled);
                Assert.AreEqual(VehicleState.GarageParked, a.CurrentState);
                b.transform.localPosition = Vector3.right * 2f;
                Assert.IsTrue(mount.TryGetMountCandidate(out var closer));
                Assert.AreSame(b.gameObject, closer.Root);
                b.ApplyImpactDamage(200);
                Assert.IsTrue(mount.TryGetMountCandidate(out var valid));
                Assert.AreSame(a.gameObject, valid.Root);
                a.transform.localPosition = Vector3.left * 5.51f;
                Assert.IsFalse(mount.TryGetMountCandidate(out var missing));
                Assert.AreEqual(default(VehicleMountCandidate), missing);
                a.transform.localPosition = Vector3.left;
                root.AddComponent<CityTrafficManager>();
                Assert.IsTrue(mount.TryGetMountCandidate(out var sharedRoot));
                Assert.AreSame(a.gameObject, sharedRoot.Root);
                Assert.IsFalse(sharedRoot.IsTraffic);
                var hull = a.GetComponent<BoxCollider>();
                hull.isTrigger = true;
                Assert.IsFalse(mount.TryGetMountCandidate(out _));
                hull.isTrigger = false;
                a.enabled = false;
                Assert.IsFalse(mount.TryGetMountCandidate(out _));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
