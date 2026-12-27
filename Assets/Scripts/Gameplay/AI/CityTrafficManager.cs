using System.Collections.Generic;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.World;
using UnityEngine;

namespace NeonDistrict.Gameplay.AI
{
    public sealed class TrafficVehicleAgent
    {
        public int LaneIndex;
        public GameObject Root;
        public Transform Transform;
        public Collider SelfCollider;
        public float CruiseSpeed;
        public float CurrentSpeed;
        public bool IsYielding;
        public float DistanceTraveled;
        public Vector3 LaneStart;
        public Vector3 LaneEnd;
        public Vector3 Direction;
        public bool IsPlayerControlled { get; internal set; }
        internal bool Parked;
    }

    public class CityTrafficManager : MonoBehaviour
    {
        [Header("Traffic Budget (RTX 4060 1080p)")]
        [SerializeField] private int maxTrafficVehicles = 6;
        [SerializeField] private float minCruiseSpeed = 9.5f;
        [SerializeField] private float maxCruiseSpeed = 13.5f;
        [SerializeField] private float sensorDistance = 10.5f;
        [SerializeField] private float brakeRate = 18f;
        [SerializeField] private float accelRate = 7.5f;
        [SerializeField] private float playerAvoidRadius = 7.5f;

        private readonly List<TrafficVehicleAgent> _agents = new List<TrafficVehicleAgent>();
        private readonly RaycastHit[] _hitBuffer = new RaycastHit[12];
        private Transform _container;
        private Transform _playerTransform;
        private RealisticAssetCatalog _catalog;

        // 4 main crossroads lanes within the 200m x 200m city (clear of ±94m perimeter roadblocks)
        // Leave the starter and garage deployment corridor clear even when traffic queues.
        private const float NorthboundX = -1.6f;
        private static readonly (Vector3 start, Vector3 end)[] LaneDefinitions =
        {
            (new Vector3(NorthboundX, 0.04f, -76f), new Vector3(NorthboundX, 0.04f, 76f)), // Northbound (+Z)
            (new Vector3(-4.0f, 0.04f, 76f), new Vector3(-4.0f, 0.04f, -76f)), // Southbound (-Z)
            (new Vector3(-76f, 0.04f, -4.0f), new Vector3(76f, 0.04f, -4.0f)), // Eastbound (+X)
            (new Vector3(76f, 0.04f, 4.0f), new Vector3(-76f, 0.04f, 4.0f))    // Westbound (-X)
        };

        public int ActiveTrafficCount => _agents.Count;
        public IReadOnlyList<TrafficVehicleAgent> Agents => _agents;
        public int TotalYieldEvents { get; private set; }
        public bool IsPaused { get; set; }

        public void Initialize(RealisticAssetCatalog catalog, Transform playerTransform = null, int? vehicleCountOverride = null)
        {
            _catalog = catalog ?? RealisticAssetCatalog.LoadOrCreateRuntime();
            _playerTransform = playerTransform;

            if (vehicleCountOverride.HasValue)
            {
                maxTrafficVehicles = Mathf.Clamp(vehicleCountOverride.Value, 1, 12);
            }

            ClearExisting();

            var holder = new GameObject("CityTrafficVehicles");
            holder.transform.SetParent(transform, false);
            _container = holder.transform;

            SpawnTrafficFleet();
        }

        public void SetPlayerTransform(Transform playerTransform)
        {
            _playerTransform = playerTransform;
        }

        private void SpawnTrafficFleet()
        {
            GameObject[] prefabs = CollectTrafficPrefabs();
            if (prefabs.Length == 0) return;

            for (int i = 0; i < maxTrafficVehicles; i++)
            {
                int laneIdx = i % LaneDefinitions.Length;
                var lane = LaneDefinitions[laneIdx];
                Vector3 dir = (lane.end - lane.start).normalized;
                float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;

                // Stagger cars along each lane and keep clear of central intersection & static avenue cars
                int slotInLane = i / LaneDefinitions.Length;
                float t = Mathf.Repeat(0.14f + slotInLane * 0.44f + laneIdx * 0.09f, 0.85f);
                Vector3 spawnPos = Vector3.Lerp(lane.start, lane.end, t);
                if (laneIdx == 1 && Mathf.Abs(spawnPos.z - 22f) < 12f)
                {
                    spawnPos.z = -18f;
                }

                GameObject prefab = prefabs[i % prefabs.Length];
                var root = new GameObject($"AI_TrafficCar_{i + 1}");
                root.transform.SetParent(_container, false);
                root.transform.SetPositionAndRotation(spawnPos, Quaternion.Euler(0f, yaw, 0f));

                int unused = 0;
                var visual = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    prefab,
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

                var col = root.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, 0.8f, 0f);
                col.size = new Vector3(1.9f, 1.45f, 4.4f);

                float cruise = Mathf.Lerp(minCruiseSpeed, maxCruiseSpeed, (i % 4) / 3f);
                _agents.Add(new TrafficVehicleAgent
                {
                    LaneIndex = laneIdx,
                    Root = root,
                    Transform = root.transform,
                    SelfCollider = col,
                    CruiseSpeed = cruise,
                    CurrentSpeed = cruise * 0.6f,
                    IsYielding = false,
                    DistanceTraveled = 0f,
                    LaneStart = lane.start,
                    LaneEnd = lane.end,
                    Direction = dir
                });
            }
        }

        private GameObject[] CollectTrafficPrefabs()
        {
            var list = new List<GameObject>(3);
            if (_catalog != null)
            {
                if (_catalog.sedanPrefab != null) list.Add(_catalog.sedanPrefab);
                if (_catalog.sportsCoupePrefab != null) list.Add(_catalog.sportsCoupePrefab);
                if (_catalog.policeCarPrefab != null) list.Add(_catalog.policeCarPrefab);
            }
            return list.ToArray();
        }

        internal bool IsTrafficVehicle(GameObject root)
        {
            foreach (var agent in _agents)
                if (agent.Root == root) return true;
            return false;
        }

        internal bool CanTakeOver(TrafficVehicleAgent agent)
        {
            if (!isActiveAndEnabled || agent == null || agent.IsPlayerControlled ||
                !agent.Root || !agent.Root.activeInHierarchy || agent.Transform != agent.Root.transform ||
                !agent.SelfCollider || !agent.SelfCollider.enabled || agent.SelfCollider.isTrigger) return false;
            var car = agent.Root.GetComponent<RealisticVehicleController>();
            return car ? car.isActiveAndEnabled && car.CanBeDriven && !car.IsPlayerControlled : !agent.Parked;
        }

        internal bool TryTakeOver(GameObject root, out RealisticVehicleController car)
        {
            car = null;
            foreach (var agent in _agents)
            {
                if (agent.Root != root || !CanTakeOver(agent)) continue;
                if (!root.TryGetComponent(out car))
                {
                    car = root.AddComponent<RealisticVehicleController>();
                    car.Initialize(new VehicleConfig
                    {
                        Id = "traffic_" + root.name, DisplayName = "街头车辆", VehicleClass = "Sedan",
                        MaxDurability = 100, TopSpeed = 34, Acceleration = 12, Handling = 1, NitroCapacity = 50
                    }, null, initialState: VehicleState.StreetInUse);
                }
                agent.IsPlayerControlled = true;
                agent.CurrentSpeed = 0f;
                agent.IsYielding = false;
                return true;
            }
            return false;
        }

        internal void Release(GameObject root)
        {
            foreach (var agent in _agents)
            {
                if (agent.Root != root || !agent.IsPlayerControlled) continue;
                agent.IsPlayerControlled = false;
                // The car can be far off its original lane. Leave it parked and available here.
                agent.Parked = true;
            }
        }

        private void FixedUpdate()
        {
            if (IsPaused || Time.timeScale <= 0f || _agents.Count == 0) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;

            for (int i = 0; i < _agents.Count; i++)
            {
                UpdateTrafficAgent(_agents[i], dt);
            }
        }

        private void UpdateTrafficAgent(TrafficVehicleAgent agent, float dt)
        {
            if (agent == null || !agent.Transform || !agent.Transform.gameObject.activeInHierarchy ||
                agent.IsPlayerControlled || agent.Parked) return;

            bool blocked = IsPathBlocked(agent);
            if (blocked && !agent.IsYielding)
            {
                TotalYieldEvents++;
            }
            agent.IsYielding = blocked;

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
        }

        private bool IsPathBlocked(TrafficVehicleAgent agent)
        {
            Vector3 pos = agent.Transform.position;

            // 1. Direct proximity check against player (on foot or driving)
            if (_playerTransform != null)
            {
                Vector3 toPlayer = _playerTransform.position - pos;
                toPlayer.y = 0f;
                float dist = toPlayer.magnitude;
                if (dist < playerAvoidRadius && Vector3.Dot(toPlayer.normalized, agent.Direction) > 0.45f)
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
                if (col.name.StartsWith("AsphaltRoadbed") || col.name.StartsWith("Sidewalk_"))
                {
                    continue;
                }
                return true;
            }

            return false;
        }

        private void ClearExisting()
        {
            _agents.Clear();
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
