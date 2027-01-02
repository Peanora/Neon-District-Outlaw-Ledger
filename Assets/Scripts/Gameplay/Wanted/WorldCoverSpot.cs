using System;
using System.Collections.Generic;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.World;
using UnityEngine;

namespace NeonDistrict.Gameplay.Wanted
{
    /// <summary>
    /// Runtime 3D cover concealment volume bound from pure NeonDistrict.World.WorldCoverSpotMetadata.
    /// Provides trigger + geometric containment and line-of-sight concealment checks during police search.
    /// </summary>
    public sealed class WorldCoverSpot : MonoBehaviour
    {
        private static readonly List<WorldCoverSpot> s_activeSpots = new List<WorldCoverSpot>();

        public static IReadOnlyList<WorldCoverSpot> AllActive => s_activeSpots;

        [SerializeField] private float closeExposureRadius = 6.0f;

        private BoxCollider _triggerCollider;
        private WorldCoverSpotMetadata _metadata;

        public WorldCoverSpotMetadata Metadata => _metadata;
        public string SpotId => _metadata != null && !string.IsNullOrEmpty(_metadata.SpotId) ? _metadata.SpotId : name;
        public Vector3 WorldPosition => transform.position;
        public Bounds CoverBounds { get; private set; }
        public Vector3 Forward => transform.forward;
        public bool IsOccupied { get; private set; }
        public bool IsPlayerInside { get; private set; }
        public float CloseExposureRadius
        {
            get => closeExposureRadius;
            set => closeExposureRadius = Mathf.Max(1.0f, value);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            s_activeSpots.Clear();
        }

        public static List<WorldCoverSpot> BindFromMetadata(
            IEnumerable<WorldCoverSpotMetadata> metadata,
            Transform parent = null)
        {
            var result = new List<WorldCoverSpot>();
            if (metadata == null)
            {
                return result;
            }

            int index = 0;
            foreach (var item in metadata)
            {
                if (item == null) continue;
                index++;

                string spotId = string.IsNullOrEmpty(item.SpotId) ? $"CoverSpot_{index:D2}" : item.SpotId;
                var go = new GameObject($"WorldCoverSpot_{spotId}");
                if (parent != null)
                {
                    go.transform.SetParent(parent, false);
                }

                Vector3 flatForward = new Vector3(item.Forward.x, 0f, item.Forward.z);
                if (flatForward.sqrMagnitude < 0.0001f)
                {
                    flatForward = Vector3.forward;
                }

                go.transform.SetPositionAndRotation(
                    item.WorldPosition,
                    Quaternion.LookRotation(flatForward.normalized, Vector3.up));

                var spot = go.AddComponent<WorldCoverSpot>();
                spot.Initialize(item);
                result.Add(spot);
            }

            return result;
        }

        public static WorldCoverSpot FindContainingSpot(Vector3 worldPoint)
        {
            for (int i = 0; i < s_activeSpots.Count; i++)
            {
                var spot = s_activeSpots[i];
                if (spot == null || !spot.isActiveAndEnabled) continue;
                if (spot.ContainsPoint(worldPoint))
                {
                    return spot;
                }
            }
            return null;
        }

        public static bool IsPositionConcealedFrom(Vector3 playerPos, Vector3 observerPos, out WorldCoverSpot activeSpot)
        {
            activeSpot = FindContainingSpot(playerPos);
            if (activeSpot == null)
            {
                return false;
            }
            return activeSpot.ConcealsFrom(observerPos, playerPos);
        }

        public void Initialize(WorldCoverSpotMetadata metadata)
        {
            _metadata = metadata != null ? metadata.Clone() : new WorldCoverSpotMetadata();

            Vector3 size = _metadata.Bounds.size;
            size.x = Mathf.Max(2.2f, size.x);
            size.y = Mathf.Max(2.2f, size.y);
            size.z = Mathf.Max(2.2f, size.z);

            Vector3 center = _metadata.Bounds.size.sqrMagnitude > 0.01f
                ? _metadata.Bounds.center
                : _metadata.WorldPosition + new Vector3(0f, size.y * 0.5f, 0f);

            if (center.y < _metadata.WorldPosition.y + 0.5f)
            {
                center.y = _metadata.WorldPosition.y + size.y * 0.5f;
            }

            CoverBounds = new Bounds(center, size);
            _metadata.Bounds = CoverBounds;

            _triggerCollider = GetComponent<BoxCollider>();
            if (_triggerCollider == null)
            {
                _triggerCollider = gameObject.AddComponent<BoxCollider>();
            }
            _triggerCollider.isTrigger = true;
            _triggerCollider.center = transform.InverseTransformPoint(CoverBounds.center);
            _triggerCollider.size = CoverBounds.size;

            SetOccupied(_metadata.IsOccupied);
        }

        public bool ContainsPoint(Vector3 worldPoint)
        {
            if (CoverBounds.size.sqrMagnitude <= 0.0001f)
            {
                Vector3 fallbackCenter = transform.position + Vector3.up * 1.1f;
                CoverBounds = new Bounds(fallbackCenter, new Vector3(2.4f, 2.2f, 2.4f));
            }

            if (CoverBounds.Contains(worldPoint))
            {
                return true;
            }

            // Player rig transform sits at feet level; test torso height as well.
            return CoverBounds.Contains(worldPoint + Vector3.up * 0.9f);
        }

        public bool ConcealsFrom(Vector3 observerPos, Vector3 playerPos)
        {
            if (!IsPlayerInside && !ContainsPoint(playerPos))
            {
                return false;
            }

            Vector2 flatDelta = new Vector2(observerPos.x - playerPos.x, observerPos.z - playerPos.z);
            float horizontalDist = flatDelta.magnitude;
            if (horizontalDist <= closeExposureRadius)
            {
                return false;
            }

            return true;
        }

        public void SetOccupied(bool occupied)
        {
            IsOccupied = occupied;
            if (_metadata != null)
            {
                _metadata.IsOccupied = occupied;
            }
        }

        private void OnEnable()
        {
            if (!s_activeSpots.Contains(this))
            {
                s_activeSpots.Add(this);
            }
        }

        private void OnDisable()
        {
            IsPlayerInside = false;
            SetOccupied(false);
            s_activeSpots.Remove(this);
        }

        private void OnDestroy()
        {
            s_activeSpots.Remove(this);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other == null) return;
            if (other.GetComponentInParent<ThirdPersonPlayerRig>() != null)
            {
                IsPlayerInside = true;
                SetOccupied(true);
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (other == null) return;
            if (other.GetComponentInParent<ThirdPersonPlayerRig>() != null)
            {
                IsPlayerInside = false;
                SetOccupied(false);
            }
        }
    }
}
