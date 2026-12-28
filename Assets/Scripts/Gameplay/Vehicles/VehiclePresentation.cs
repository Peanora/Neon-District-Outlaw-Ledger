using System.Collections.Generic;
using NeonDistrict.World;
using UnityEngine;

namespace NeonDistrict.Gameplay.Vehicles
{
    internal sealed class VehiclePresentation
    {
        private readonly List<(Transform hub, Quaternion rest, bool front, float radius)> _wheels = new();
        private readonly Light _rearGlow;
        private float _distance;
        private float _arrivalTime;

        public VehiclePresentation(Transform root)
        {
            // The police rims are separate meshes. Use a common axle even for meshes
            // exported with their pivot at the origin of the car.
            foreach (var part in root.GetComponentsInChildren<Transform>())
            {
                string name = part.name;
                bool tire = name.StartsWith("Tire ");
                if (!tire && !name.StartsWith("sedan_car_wheel_") &&
                    !name.StartsWith("PBR_Wheel_") && !name.StartsWith("AMR_Wheel_")) continue;

                var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(part.gameObject);
                if (bounds.extents.y < 0.1f) continue;
                var rim = tire ? part.parent.Find("Rim " + name.Substring(5)) : null;
                var hub = new GameObject("Axle_" + name).transform;
                hub.SetParent(part.parent, false);
                hub.SetPositionAndRotation(bounds.center, root.rotation);
                part.SetParent(hub, true);
                if (rim) rim.SetParent(hub, true);
                bool front = root.InverseTransformPoint(bounds.center).z > 0f;
                _wheels.Add((hub, hub.localRotation, front, bounds.extents.y));
            }

            if (_wheels.Count == 0 || !root.TryGetComponent<BoxCollider>(out var box)) return;
            _rearGlow = new GameObject("RearLightReflection").AddComponent<Light>();
            _rearGlow.transform.SetParent(root, false);
            _rearGlow.transform.localPosition = box.center - Vector3.forward * (box.size.z * 0.5f + 0.28f);
            _rearGlow.range = 2.3f;
            _rearGlow.shadows = LightShadows.None;
            _rearGlow.enabled = false;
            SignalArrival();
        }

        public void SignalArrival() => _arrivalTime = Time.time;

        public void Tick(float travel, float steering, bool waiting, bool braking)
        {
            _distance += travel;
            foreach (var wheel in _wheels)
            {
                float roll = _distance / wheel.radius * Mathf.Rad2Deg;
                wheel.hub.localRotation = wheel.rest * Quaternion.Euler(roll, wheel.front ? steering * 29f : 0f, 0f);
            }

            if (!_rearGlow) return;
            float elapsed = Time.time - _arrivalTime;
            bool locating = waiting && elapsed < 4f;
            _rearGlow.enabled = braking || locating;
            if (!_rearGlow.enabled) return;
            _rearGlow.color = braking ? new Color(1f, 0.06f, 0.03f) : new Color(1f, 0.48f, 0.08f);
            _rearGlow.intensity = braking ? 3f : 1.8f + 1.4f * Mathf.Sin(elapsed * 8f);
        }
    }
}
