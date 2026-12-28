using UnityEngine;

namespace NeonDistrict.Gameplay.Player
{
    [DisallowMultipleComponent]
    public sealed class ThirdPersonCameraFollow : MonoBehaviour
    {
        private readonly RaycastHit[] _hits = new RaycastHit[16];
        private ThirdPersonPlayerRig _rig;
        private float _distance = 4.2f, _aimDistance = 2.25f, _radius = 0.26f, _smoothTime = 0.06f;
        private float _minPitch = -35f, _maxPitch = 65f, _sensitivity = 0.16f;
        private Vector3 _velocity;
        private bool _initialized;

        internal float Yaw { get; private set; }
        internal float Pitch { get; private set; }
        internal float Distance { get; private set; }
        internal bool PulledIn { get; private set; }

        internal void Configure(ThirdPersonPlayerRig rig, float distance, float aimDistance, float radius,
            float smoothTime, float sensitivity, float minPitch, float maxPitch)
        {
            _rig = rig;
            _distance = distance;
            _aimDistance = aimDistance;
            _radius = radius;
            _smoothTime = smoothTime;
            _sensitivity = sensitivity;
            _minPitch = minPitch;
            _maxPitch = maxPitch;
        }

        internal void Stop() => _velocity = Vector3.zero;

        internal void Snap(Transform target, float yaw, float pitch)
        {
            Yaw = yaw;
            Pitch = pitch;
            _initialized = true;
            Place(target, 0f, true);
        }

        public void Follow(Transform target, Vector2 lookDelta, float deltaTime)
        {
            if (!target || !(deltaTime > 0f)) return;
            if (!_initialized)
            {
                Yaw = transform.eulerAngles.y;
                Pitch = Mathf.DeltaAngle(0f, transform.eulerAngles.x);
                _initialized = true;
            }
            // Mouse deltas are already integrated over the input frame.
            if (float.IsFinite(lookDelta.x) && float.IsFinite(lookDelta.y))
            {
                Yaw = (Yaw + lookDelta.x * _sensitivity) % 360f;
                Pitch = Mathf.Clamp(Pitch - lookDelta.y * _sensitivity, _minPitch, _maxPitch);
            }
            Place(target, deltaTime, false);
        }

        private void Place(Transform target, float dt, bool snap)
        {
            bool aiming = _rig && _rig.IsAiming;
            var pivot = target.position + Vector3.up * (_rig && _rig.IsCrouching ? 1.05f : 1.55f);
            var orbit = Quaternion.Euler(Pitch, Yaw, 0f);
            float shoulder = aiming ? 0.65f : 0.42f;
            var offset = orbit * new Vector3(shoulder, 0.15f, aiming ? -_aimDistance : -_distance);
            var position = pivot + offset;
            var direction = offset.normalized;
            float length = offset.magnitude;
            int count = Physics.SphereCastNonAlloc(pivot, _radius, direction, _hits, length,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var hits = count < _hits.Length ? _hits : Physics.SphereCastAll(pivot, _radius, direction,
                length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (hits != _hits) count = hits.Length;
            float nearest = length;
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (hit.collider && !hit.collider.transform.IsChildOf(target))
                    nearest = Mathf.Min(nearest, hit.distance);
            }
            PulledIn = nearest < length - 0.02f;
            if (PulledIn) position = pivot + direction * Mathf.Max(0.45f, nearest - 0.12f);
            if (snap || PulledIn) Stop();
            else position = Vector3.SmoothDamp(transform.position, position, ref _velocity,
                _smoothTime, Mathf.Infinity, dt);

            var look = pivot + orbit * new Vector3(shoulder * 0.5f, 0f, 12f) - position;
            var rotation = look.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(look) : orbit;
            float weight = snap ? 1f : 1f - Mathf.Exp(-52f * dt);
            transform.SetPositionAndRotation(position, Quaternion.Slerp(transform.rotation, rotation, weight));
            Distance = Vector3.Distance(pivot, position);
        }
    }
}
