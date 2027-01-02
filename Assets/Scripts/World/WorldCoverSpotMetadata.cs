using System;
using UnityEngine;

namespace NeonDistrict.World
{
    /// <summary>
    /// Pure spatial cover spot metadata in NeonDistrict.World (zero Gameplay dependencies).
    /// Shared across M2 parallel tasks to avoid cross-assembly cyclic dependencies.
    /// </summary>
    [Serializable]
    public sealed class WorldCoverSpotMetadata
    {
        public string SpotId;
        public Vector3 WorldPosition;
        public Bounds Bounds;
        public Vector3 Forward;
        public bool IsOccupied;

        public WorldCoverSpotMetadata()
        {
            SpotId = string.Empty;
            WorldPosition = Vector3.zero;
            Bounds = new Bounds(Vector3.zero, Vector3.one);
            Forward = Vector3.forward;
            IsOccupied = false;
        }

        public WorldCoverSpotMetadata(
            string spotId,
            Vector3 worldPosition,
            Bounds bounds,
            Vector3 forward,
            bool isOccupied = false)
        {
            SpotId = spotId ?? string.Empty;
            WorldPosition = worldPosition;
            Bounds = bounds;
            Forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
            IsOccupied = isOccupied;
        }

        public bool ContainsPoint(Vector3 point)
        {
            return Bounds.Contains(point);
        }

        public float DistanceTo(Vector3 point)
        {
            return Vector3.Distance(WorldPosition, point);
        }

        public WorldCoverSpotMetadata Clone()
        {
            return new WorldCoverSpotMetadata(SpotId, WorldPosition, Bounds, Forward, IsOccupied);
        }
    }
}
