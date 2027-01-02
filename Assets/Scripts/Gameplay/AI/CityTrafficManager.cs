using System;
using System.Collections.Generic;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.World;
using UnityEngine;

namespace NeonDistrict.Gameplay.AI
{
    public sealed class TrafficVehicleMarker : MonoBehaviour
    {
        public bool IsPlayerSwappable { get; set; }
        public string VehicleClass { get; set; } = string.Empty;
        public int LaneIndex { get; set; }
    }

    public sealed class TrafficVehicleAgent
    {
        public int AgentIndex;
        public int LaneIndex;
        public GameObject Root;
        public Transform Transform;
        public Collider SelfCollider;
        public TrafficVehicleMarker Marker;
        public string VehicleClass;
        public bool IsPlayerSwappable;
        public float CruiseSpeed;
        public float CurrentSpeed;
        public bool IsYielding;
        public bool IsYieldingForPedestrian;
        public bool IsYieldingForRoadblock;
        public bool IsDetouring;
        public float BlockedDuration;
        public float DetourCooldown;
        public float DistanceTraveled;
        public Vector3 LaneStart;
        public Vector3 LaneEnd;
        public Vector3 Direction;
        public bool IsActiveInPool;

        public Vector3 Velocity => Direction * CurrentSpeed;
    }

    public class CityTrafficManager : MonoBehaviour
    {
        private const int MaxPoolCapacity = 12;
        private const float RoadblockDetectDistance = 13.5f;
        private const float RoadblockDetourWaitSeconds = 0.55f;
        private const float PedestrianYieldDistance = 9.2f;
        private const float PedestrianYieldHalfWidth = 2.4f;

        [Header("Traffic Budget (RTX 4060 1080p)")]
        [SerializeField] private int maxTrafficVehicles = 6;
        [SerializeField] private float minCruiseSpeed = 9.5f;
        [SerializeField] private float maxCruiseSpeed = 13.5f;
        [SerializeField] private float sensorDistance = 10.5f;
        [SerializeField] private float brakeRate = 18f;
        [SerializeField] private float accelRate = 7.5f;
        [SerializeField] private float playerAvoidRadius = 7.5f;

        private readonly struct TrafficPrefabSpec
        {
            public readonly GameObject Prefab;
            public readonly string VehicleClass;
            public readonly bool IsPlayerSwappable;

            public TrafficPrefabSpec(GameObject prefab, string vehicleClass, bool isPlayerSwappable)
            {
                Prefab = prefab;
                VehicleClass = vehicleClass;
                IsPlayerSwappable = isPlayerSwappable;
            }
        }

        private readonly List<TrafficVehicleAgent> _activeAgents = new List<TrafficVehicleAgent>();
        private readonly List<TrafficVehicleAgent> _pooledAgents = new List<TrafficVehicleAgent>();
        private readonly RaycastHit[] _hitBuffer = new RaycastHit[12];
        private Transform _container;
        private Transform _playerTransform;
        private RealisticAssetCatalog _catalog;
        private CityPedestrianManager _pedestrianManager;
        private CityRoadblockDirector _roadblockDirector;
        private TrafficPrefabSpec[] _prefabSpecs = Array.Empty<TrafficPrefabSpec>();
        private int _targetTrafficCount;
        private int _nextAgentSerial;

        // 4 main crossroads lanes within the 200m x 200m city (clear of ±94m perimeter roadblocks)
        private static readonly (Vector3 start, Vector3 end)[] LaneDefinitions =
        {
            (new Vector3(4.0f, 0.04f, -76f), new Vector3(4.0f, 0.04f, 76f)),   // 0: Northbound (+Z)
            (new Vector3(-4.0f, 0.04f, 76f), new Vector3(-4.0f, 0.04f, -76f)), // 1: Southbound (-Z)
            (new Vector3(-76f, 0.04f, -4.0f), new Vector3(76f, 0.04f, -4.0f)), // 2: Eastbound (+X)
            (new Vector3(76f, 0.04f, 4.0f), new Vector3(-76f, 0.04f, 4.0f))    // 3: Westbound (-X)
        };

        public int ActiveTrafficCount => _activeAgents.Count;
        public int TargetTrafficCount => _targetTrafficCount;
        public int PooledTrafficCount => _pooledAgents.Count;
        public IReadOnlyList<TrafficVehicleAgent> Agents => _activeAgents;
        public int TotalYieldEvents { get; private set; }
        public int TotalPedestrianYieldEvents { get; private set; }
        public int TotalRoadblockYieldEvents { get; private set; }
        public int TotalDetourEvents { get; private set; }
        public bool IsPaused { get; set; }

        public int SwappableVehicleCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _activeAgents.Count; i++)
                {
                    if (_activeAgents[i].IsPlayerSwappable) count++;
                }
                return count;
            }
        }

        public void Initialize(RealisticAssetCatalog catalog, Transform playerTransform = null, int? vehicleCountOverride = null)
        {
            _catalog = catalog ?? RealisticAssetCatalog.LoadOrCreateRuntime();
            _playerTransform = playerTransform;

            if (vehicleCountOverride.HasValue)
            {
                maxTrafficVehicles = Mathf.Clamp(vehicleCountOverride.Value, 0, MaxPoolCapacity);
            }

            ClearExisting();

            var holder = new GameObject("CityTrafficVehicles");
            holder.transform.SetParent(transform, false);
            _container = holder.transform;

            _prefabSpecs = CollectTrafficPrefabs();
            _targetTrafficCount = Mathf.Clamp(maxTrafficVehicles, 0, MaxPoolCapacity);
            ReconcileActivePool();
        }

        public void SetPlayerTransform(Transform playerTransform)
        {
            _playerTransform = playerTransform;
        }

        public void SetPedestrianManager(CityPedestrianManager pedestrianManager)
        {
            _pedestrianManager = pedestrianManager;
        }

        public void SetRoadblockDirector(CityRoadblockDirector roadblockDirector)
        {
            _roadblockDirector = roadblockDirector;
        }

        public void ApplyTargetCount(int targetCount)
        {
            _targetTrafficCount = Mathf.Clamp(targetCount, 0, MaxPoolCapacity);
            ReconcileActivePool();
        }

        public bool TryFindNearestSwappableVehicle(Vector3 worldPos, float maxDistance, out TrafficVehicleAgent nearest)
        {
            nearest = null;
            float bestSqr = maxDistance * maxDistance;

            for (int i = 0; i < _activeAgents.Count; i++)
            {
                var agent = _activeAgents[i];
                if (agent == null || !agent.IsPlayerSwappable || agent.Transform == null) continue;
                Vector3 delta = agent.Transform.position - worldPos;
                delta.y = 0f;
                float sqr = delta.sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    nearest = agent;
                }
            }

            return nearest != null;
        }

        private void ReconcileActivePool()
        {
            if (_container == null) return;

            while (_activeAgents.Count < _targetTrafficCount)
            {
                var agent = AcquireOrCreateVehicle();
                if (agent == null) break;
                _activeAgents.Add(agent);
            }

            while (_activeAgents.Count > _targetTrafficCount && _activeAgents.Count > 0)
            {
                int last = _activeAgents.Count - 1;
                var removed = _activeAgents[last];
                _activeAgents.RemoveAt(last);
                removed.IsActiveInPool = false;
                removed.CurrentSpeed = 0f;
                removed.IsYielding = false;
                removed.IsYieldingForPedestrian = false;
                removed.IsYieldingForRoadblock = false;
                removed.IsDetouring = false;
                if (removed.Root != null)
                {
                    removed.Root.SetActive(false);
                }
                _pooledAgents.Add(removed);
            }
        }

        private TrafficVehicleAgent AcquireOrCreateVehicle()
        {
            if (_pooledAgents.Count > 0)
            {
                int last = _pooledAgents.Count - 1;
                var reused = _pooledAgents[last];
                _pooledAgents.RemoveAt(last);
                ResetVehicleOnLane(reused, reused.AgentIndex);
                reused.Root.SetActive(true);
                reused.IsActiveInPool = true;
                return reused;
            }

            return SpawnSingleVehicle(_nextAgentSerial++);
        }

        private TrafficVehicleAgent SpawnSingleVehicle(int index)
        {
            int laneIdx = index % LaneDefinitions.Length;
            var lane = LaneDefinitions[laneIdx];
            Vector3 dir = (lane.end - lane.start).normalized;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            Vector3 spawnPos = ComputeStaggeredSpawnPos(index, laneIdx, lane);

            TrafficPrefabSpec spec = _prefabSpecs.Length > 0
                ? _prefabSpecs[index % _prefabSpecs.Length]
                : new TrafficPrefabSpec(null, "Sedan", isPlayerSwappable: true);

            var root = new GameObject($"AI_TrafficCar_{index + 1}");
            root.transform.SetParent(_container, false);
            root.transform.SetPositionAndRotation(spawnPos, Quaternion.Euler(0f, yaw, 0f));

            if (spec.Prefab != null)
            {
                int unused = 0;
                var visual = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    spec.Prefab,
                    root.transform,
                    "VisualModel",
                    spawnPos,
                    yaw,
                    4.6f,
                    addBoxCollider: false,
                    addLodCulling: true,
                    ref unused);

                if (visual != null)
                {
                    foreach (var c in visual.GetComponentsInChildren<Collider>(true))
                    {
                        c.enabled = false;
                    }
                }
            }
            else
            {
                var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.name = "VisualModelFallback";
                body.transform.SetParent(root.transform, false);
                body.transform.localPosition = new Vector3(0f, 0.72f, 0f);
                body.transform.localScale = new Vector3(1.85f, 1.35f, 4.3f);
                var bodyCol = body.GetComponent<Collider>();
                if (bodyCol != null) bodyCol.enabled = false;
            }

            var col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 0.8f, 0f);
            col.size = new Vector3(1.9f, 1.45f, 4.4f);

            var marker = root.AddComponent<TrafficVehicleMarker>();
            marker.IsPlayerSwappable = spec.IsPlayerSwappable;
            marker.VehicleClass = spec.VehicleClass;
            marker.LaneIndex = laneIdx;

            float cruise = Mathf.Lerp(minCruiseSpeed, maxCruiseSpeed, (index % 4) / 3f);
            return new TrafficVehicleAgent
            {
                AgentIndex = index,
                LaneIndex = laneIdx,
                Root = root,
                Transform = root.transform,
                SelfCollider = col,
                Marker = marker,
                VehicleClass = spec.VehicleClass,
                IsPlayerSwappable = spec.IsPlayerSwappable,
                CruiseSpeed = cruise,
                CurrentSpeed = cruise * 0.6f,
                IsYielding = false,
                DistanceTraveled = 0f,
                LaneStart = lane.start,
                LaneEnd = lane.end,
                Direction = dir,
                IsActiveInPool = true
            };
        }

        private void ResetVehicleOnLane(TrafficVehicleAgent agent, int index)
        {
            int laneIdx = index % LaneDefinitions.Length;
            var lane = LaneDefinitions[laneIdx];
            Vector3 dir = (lane.end - lane.start).normalized;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            Vector3 spawnPos = ComputeStaggeredSpawnPos(index, laneIdx, lane);

            agent.LaneIndex = laneIdx;
            agent.LaneStart = lane.start;
            agent.LaneEnd = lane.end;
            agent.Direction = dir;
            agent.CurrentSpeed = agent.CruiseSpeed * 0.55f;
            agent.IsYielding = false;
            agent.IsYieldingForPedestrian = false;
            agent.IsYieldingForRoadblock = false;
            agent.IsDetouring = false;
            agent.BlockedDuration = 0f;
            agent.DetourCooldown = 0f;
            if (agent.Marker != null) agent.Marker.LaneIndex = laneIdx;
            agent.Transform.SetPositionAndRotation(spawnPos, Quaternion.Euler(0f, yaw, 0f));
        }

        private static Vector3 ComputeStaggeredSpawnPos(int index, int laneIdx, (Vector3 start, Vector3 end) lane)
        {
            int slotInLane = index / LaneDefinitions.Length;
            float t = Mathf.Repeat(0.14f + slotInLane * 0.34f + laneIdx * 0.09f, 0.85f);
            Vector3 spawnPos = Vector3.Lerp(lane.start, lane.end, t);
            if (laneIdx == 1 && Mathf.Abs(spawnPos.z - 22f) < 12f)
            {
                spawnPos.z = -18f;
            }
            return spawnPos;
        }

        private TrafficPrefabSpec[] CollectTrafficPrefabs()
        {
            var list = new List<TrafficPrefabSpec>(3);
            if (_catalog != null)
            {
                if (_catalog.sedanPrefab != null)
                {
                    list.Add(new TrafficPrefabSpec(_catalog.sedanPrefab, "Sedan", isPlayerSwappable: true));
                }
                if (_catalog.sportsCoupePrefab != null)
                {
                    list.Add(new TrafficPrefabSpec(_catalog.sportsCoupePrefab, "SportsCoupe", isPlayerSwappable: true));
                }
                // Only fall back to police car if neither civilian prefab is available
                if (list.Count == 0 && _catalog.policeCarPrefab != null)
                {
                    list.Add(new TrafficPrefabSpec(_catalog.policeCarPrefab, "Police", isPlayerSwappable: false));
                }
            }
            return list.ToArray();
        }

        private void FixedUpdate()
        {
            if (IsPaused || Time.timeScale <= 0f || _activeAgents.Count == 0) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;

            for (int i = 0; i < _activeAgents.Count; i++)
            {
                UpdateTrafficAgent(_activeAgents[i], dt);
            }
        }

        private void UpdateTrafficAgent(TrafficVehicleAgent agent, float dt)
        {
            if (agent == null || agent.Transform == null) return;

            if (agent.DetourCooldown > 0f)
            {
                agent.DetourCooldown = Mathf.Max(0f, agent.DetourCooldown - dt);
            }

            bool roadblockAhead = IsRoadblockAhead(agent);
            bool pedestrianAhead = IsPedestrianAhead(agent);
            bool obstacleAhead = IsPathBlocked(agent, out bool hitRoadblockCollider);
            roadblockAhead = roadblockAhead || hitRoadblockCollider;

            bool blocked = roadblockAhead || pedestrianAhead || obstacleAhead;

            if (blocked && !agent.IsYielding)
            {
                TotalYieldEvents++;
            }
            if (pedestrianAhead && !agent.IsYieldingForPedestrian)
            {
                TotalPedestrianYieldEvents++;
            }
            if (roadblockAhead && !agent.IsYieldingForRoadblock)
            {
                TotalRoadblockYieldEvents++;
            }

            agent.IsYielding = blocked;
            agent.IsYieldingForPedestrian = pedestrianAhead;
            agent.IsYieldingForRoadblock = roadblockAhead;

            if (roadblockAhead)
            {
                agent.BlockedDuration += dt;
                if (agent.BlockedDuration >= RoadblockDetourWaitSeconds && agent.DetourCooldown <= 0f)
                {
                    ExecuteRoadblockDetour(agent);
                    blocked = false;
                }
            }
            else
            {
                agent.BlockedDuration = Mathf.Max(0f, agent.BlockedDuration - dt * 2f);
                if (agent.DetourCooldown <= 0f)
                {
                    agent.IsDetouring = false;
                }
            }

            float targetSpeed = blocked ? 0f : agent.CruiseSpeed;
            float rate = blocked ? brakeRate : accelRate;
            agent.CurrentSpeed = Mathf.MoveTowards(agent.CurrentSpeed, targetSpeed, rate * dt);

            if (agent.CurrentSpeed > 0.01f)
            {
                float step = agent.CurrentSpeed * dt;
                Vector3 nextPos = agent.Transform.position + agent.Direction * step;
                agent.DistanceTraveled += step;

                // Loop smoothly back to lane start once reaching the lane end (inside ±76m roadblock buffer)
                float projected = Vector3.Dot(nextPos - agent.LaneStart, agent.Direction);
                float laneLength = Vector3.Distance(agent.LaneStart, agent.LaneEnd);
                if (projected >= laneLength)
                {
                    nextPos = agent.LaneStart;
                }

                nextPos.y = 0.04f;
                agent.Transform.position = nextPos;
            }

            // Align vehicle forward axis smoothly with lane direction (G3D-15)
            Quaternion targetRot = Quaternion.LookRotation(agent.Direction, Vector3.up);
            agent.Transform.rotation = Quaternion.Slerp(agent.Transform.rotation, targetRot, Mathf.Clamp01(9f * dt));
        }

        private void ExecuteRoadblockDetour(TrafficVehicleAgent agent)
        {
            int oppositeLaneIdx = agent.LaneIndex ^ 1;
            var newLane = LaneDefinitions[oppositeLaneIdx];
            Vector3 newDir = (newLane.end - newLane.start).normalized;

            Vector3 pos = agent.Transform.position;
            // Shift laterally onto the opposite lane centerline (clear of the roadblock ahead)
            if (oppositeLaneIdx == 0 || oppositeLaneIdx == 1)
            {
                pos.x = newLane.start.x;
            }
            else
            {
                pos.z = newLane.start.z;
            }
            pos.y = 0.04f;

            agent.LaneIndex = oppositeLaneIdx;
            agent.LaneStart = newLane.start;
            agent.LaneEnd = newLane.end;
            agent.Direction = newDir;
            agent.BlockedDuration = 0f;
            agent.DetourCooldown = 2.5f;
            agent.IsDetouring = true;
            agent.IsYieldingForRoadblock = false;
            agent.IsYielding = false;
            if (agent.Marker != null) agent.Marker.LaneIndex = oppositeLaneIdx;

            agent.Transform.SetPositionAndRotation(pos, Quaternion.LookRotation(newDir, Vector3.up));
            TotalDetourEvents++;
        }

        private bool IsRoadblockAhead(TrafficVehicleAgent agent)
        {
            if (_roadblockDirector == null) return false;
            var roadblocks = _roadblockDirector.Roadblocks;
            if (roadblocks == null || roadblocks.Count == 0) return false;

            Vector3 pos = agent.Transform.position;
            for (int i = 0; i < roadblocks.Count; i++)
            {
                var node = roadblocks[i];
                if (node == null || node.IsBreached || node.RootObject == null) continue;

                Vector3 toNode = node.Position - pos;
                toNode.y = 0f;
                float forwardDist = Vector3.Dot(toNode, agent.Direction);
                if (forwardDist <= 1.5f || forwardDist > RoadblockDetectDistance) continue;

                Vector3 lateral = toNode - agent.Direction * forwardDist;
                if (lateral.magnitude <= 7.5f)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsPedestrianAhead(TrafficVehicleAgent agent)
        {
            if (_pedestrianManager == null) return false;
            var peds = _pedestrianManager.Agents;
            if (peds == null || peds.Count == 0) return false;

            Vector3 pos = agent.Transform.position;
            for (int i = 0; i < peds.Count; i++)
            {
                var ped = peds[i];
                if (ped == null || ped.Transform == null) continue;

                Vector3 toPed = ped.Transform.position - pos;
                toPed.y = 0f;
                float forwardDist = Vector3.Dot(toPed, agent.Direction);
                if (forwardDist <= 1.2f || forwardDist > PedestrianYieldDistance) continue;

                Vector3 lateral = toPed - agent.Direction * forwardDist;
                if (lateral.magnitude <= PedestrianYieldHalfWidth)
                {
                    return true;
                }
            }

            return false;
        }

        private bool IsPathBlocked(TrafficVehicleAgent agent, out bool hitRoadblockCollider)
        {
            hitRoadblockCollider = false;
            Vector3 pos = agent.Transform.position;

            // 1. Direct proximity check against player (on foot or driving)
            if (_playerTransform != null)
            {
                Vector3 toPlayer = _playerTransform.position - pos;
                toPlayer.y = 0f;
                float dist = toPlayer.magnitude;
                if (dist < playerAvoidRadius && dist > 0.01f && Vector3.Dot(toPlayer / dist, agent.Direction) > 0.45f)
                {
                    return true;
                }
            }

            // 2. Forward BoxCast sensor for other traffic, parked cars, roadblocks, or player vehicles
            Vector3 origin = pos + Vector3.up * 0.9f + agent.Direction * 2.5f;
            Vector3 halfExtents = new Vector3(0.9f, 0.55f, 0.5f);
            int hitCount = Physics.BoxCastNonAlloc(
                origin,
                halfExtents,
                agent.Direction,
                _hitBuffer,
                agent.Transform.rotation,
                sensorDistance,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hitCount; i++)
            {
                var col = _hitBuffer[i].collider;
                if (col == null || col == agent.SelfCollider || col.transform.IsChildOf(agent.Transform))
                {
                    continue;
                }
                if (col.name.StartsWith("AsphaltRoadbed") || col.name.StartsWith("Sidewalk_") || col.name.StartsWith("Curb"))
                {
                    continue;
                }

                if (col.name.IndexOf("Roadblock", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    col.name.IndexOf("Barrier", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hitRoadblockCollider = true;
                }
                return true;
            }

            return false;
        }

        private void ClearExisting()
        {
            _activeAgents.Clear();
            _pooledAgents.Clear();
            _nextAgentSerial = 0;
            if (_container != null)
            {
                Destroy(_container.gameObject);
                _container = null;
            }
        }

        private void OnDestroy()
        {
            ClearExisting();
        }
    }
}
