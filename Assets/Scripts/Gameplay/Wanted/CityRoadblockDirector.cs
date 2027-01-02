using System;
using System.Collections.Generic;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.World;
using UnityEngine;

namespace NeonDistrict.Gameplay.Wanted
{
    public sealed class RoadblockNodeRuntime
    {
        public string NodeId;
        public Vector3 Position;
        public float YawDegrees;
        public GameObject RootObject;
        public readonly List<GameObject> BarrierObjects = new List<GameObject>();
        public readonly List<Collider> BlockingColliders = new List<Collider>();
        public Light RedLight;
        public Light BlueLight;
        public float SirenPhase;
        public bool IsBreached;
    }

    internal sealed class RoadblockTriggerRelay : MonoBehaviour
    {
        private CityRoadblockDirector _director;
        private string _nodeId;

        public void Bind(CityRoadblockDirector director, string nodeId)
        {
            _director = director;
            _nodeId = nodeId;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (_director == null || other == null) return;
            var vehicle = other.GetComponentInParent<RealisticVehicleController>();
            if (vehicle == null) return;

            float speed = vehicle.CurrentSpeedMps;
            _director.TryBreakThroughRoadblockNode(_nodeId, vehicle, speed);
        }
    }

    public sealed class CityRoadblockDirector : MonoBehaviour
    {
        private readonly struct RoadblockNodeSpec
        {
            public readonly string NodeId;
            public readonly Vector3 Position;
            public readonly float YawDegrees;

            public RoadblockNodeSpec(string nodeId, Vector3 position, float yawDegrees)
            {
                NodeId = nodeId;
                Position = position;
                YawDegrees = yawDegrees;
            }
        }

        public const float MinBreakthroughSpeedMps = 10.0f;

        // Main avenue nodes intentionally clear of PlayerSpawn (0, 0, -14), Safehouse (34, 0, -30),
        // default street deploy (4, 0, -26), and central intersection (0, 0, 0).
        private static readonly RoadblockNodeSpec[] RoadblockNodes =
        {
            new RoadblockNodeSpec("Roadblock_NorthAvenue", new Vector3(0f, 0f, 44f), 0f),
            new RoadblockNodeSpec("Roadblock_WestAvenue", new Vector3(-42f, 0f, 0f), 90f),
            new RoadblockNodeSpec("Roadblock_SouthAvenue", new Vector3(0f, 0f, -54f), 180f),
            new RoadblockNodeSpec("Roadblock_EastAvenue", new Vector3(54f, 0f, 0f), 270f)
        };

        private readonly List<RoadblockNodeRuntime> _roadblocks = new List<RoadblockNodeRuntime>();
        private readonly List<GameObject> _transientVfx = new List<GameObject>();

        private RealisticAssetCatalog _assetCatalog;
        private UrbanAudioController _audioController;
        private WantedPursuitDirector _wantedDirector;
        private Transform _roadblockRoot;
        private Material _warningRedMat;
        private Material _warningAmberMat;

        public CityAlertLevel CurrentAlertLevel { get; private set; } = CityAlertLevel.Low;
        public float CurrentRoadblockDensity { get; private set; }
        public float CurrentPatrolDensity { get; private set; } = 1.0f;
        public int TotalBreakthroughCount { get; private set; }
        public int TotalBreakthroughFeedbackCount { get; private set; }
        public IReadOnlyList<RoadblockNodeRuntime> Roadblocks => _roadblocks;

        public int ActiveRoadblockCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _roadblocks.Count; i++)
                {
                    if (_roadblocks[i] != null && !_roadblocks[i].IsBreached && _roadblocks[i].RootObject != null)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        public event Action<string, RealisticVehicleController, float> OnRoadblockBreached;

        public void Initialize(
            RealisticAssetCatalog assetCatalog,
            UrbanAudioController audioController = null,
            WantedPursuitDirector wantedDirector = null)
        {
            _assetCatalog = assetCatalog ?? RealisticAssetCatalog.LoadOrCreateRuntime();
            _audioController = audioController;
            _wantedDirector = wantedDirector;
            EnsureRootAndMaterials();
            if (_wantedDirector != null)
            {
                _wantedDirector.BindRoadblockDirector(this);
            }
        }

        public List<Vector3> GetActiveRoadblockPositions()
        {
            var positions = new List<Vector3>(_roadblocks.Count);
            for (int i = 0; i < _roadblocks.Count; i++)
            {
                var node = _roadblocks[i];
                if (node != null && !node.IsBreached && node.RootObject != null)
                {
                    positions.Add(node.Position);
                }
            }
            return positions;
        }

        public bool TryGetNearestRoadblockAhead(Vector3 origin, Vector3 direction, float maxDistance, out Vector3 roadblockPos)
        {
            roadblockPos = Vector3.zero;
            Vector3 flatDir = new Vector3(direction.x, 0f, direction.z);
            if (flatDir.sqrMagnitude < 0.001f) return false;
            flatDir.Normalize();

            float bestDist = maxDistance > 0f ? maxDistance : float.PositiveInfinity;
            bool found = false;
            for (int i = 0; i < _roadblocks.Count; i++)
            {
                var node = _roadblocks[i];
                if (node == null || node.IsBreached || node.RootObject == null) continue;
                Vector3 toNode = node.Position - origin;
                toNode.y = 0f;
                float dist = toNode.magnitude;
                if (dist < 1f || dist > bestDist) continue;
                if (Vector3.Dot(toNode / dist, flatDir) >= 0.35f)
                {
                    bestDist = dist;
                    roadblockPos = node.Position;
                    found = true;
                }
            }
            return found;
        }

        public void ApplyAlertState(CityAlertState state)
        {
            if (state == null)
            {
                ApplyAlertLevel(CityAlertLevel.Low, 0f, 1.0f);
                return;
            }

            ApplyAlertLevel(state.Level, state.RoadblockCount, (float)state.PatrolDensityMultiplier);
        }

        public void ApplyAlertLevel(CityAlertLevel level, float roadblockDensity, float patrolDensity)
        {
            EnsureRootAndMaterials();

            CurrentAlertLevel = level;
            CurrentRoadblockDensity = Mathf.Max(0f, roadblockDensity);
            CurrentPatrolDensity = Mathf.Clamp(patrolDensity <= 0f ? ResolveDefaultPatrolDensity(level) : patrolDensity, 0.5f, 4.0f);

            int targetCount = ResolveTargetRoadblockCount(level, roadblockDensity);
            RebuildRoadblocks(targetCount, includeFlankingArmoredSupport: level == CityAlertLevel.Lockdown);

            if (_wantedDirector != null)
            {
                _wantedDirector.ApplyCityAlert(level, CurrentPatrolDensity);
            }
        }

        public bool TryBreakThroughRoadblock(RealisticVehicleController vehicle, float impactSpeed)
        {
            if (vehicle == null) return false;

            RoadblockNodeRuntime target = FindNearestActiveRoadblock(vehicle.transform.position, maxDistance: float.PositiveInfinity);
            if (target == null) return false;

            return TryBreakThroughRoadblockInternal(target, vehicle, impactSpeed);
        }

        internal bool TryBreakThroughRoadblockNode(string nodeId, RealisticVehicleController vehicle, float impactSpeed)
        {
            if (vehicle == null || string.IsNullOrEmpty(nodeId)) return false;

            for (int i = 0; i < _roadblocks.Count; i++)
            {
                var node = _roadblocks[i];
                if (node != null && !node.IsBreached && string.Equals(node.NodeId, nodeId, StringComparison.Ordinal))
                {
                    return TryBreakThroughRoadblockInternal(node, vehicle, impactSpeed);
                }
            }
            return false;
        }

        public void ClearRoadblocks()
        {
            for (int i = 0; i < _roadblocks.Count; i++)
            {
                if (_roadblocks[i] != null && _roadblocks[i].RootObject != null)
                {
                    _roadblocks[i].RootObject.SetActive(false);
                    Destroy(_roadblocks[i].RootObject);
                }
            }
            _roadblocks.Clear();

            for (int i = 0; i < _transientVfx.Count; i++)
            {
                if (_transientVfx[i] != null)
                {
                    Destroy(_transientVfx[i]);
                }
            }
            _transientVfx.Clear();

            CurrentRoadblockDensity = 0f;
        }

        private bool TryBreakThroughRoadblockInternal(
            RoadblockNodeRuntime node,
            RealisticVehicleController vehicle,
            float impactSpeed)
        {
            if (node == null || node.IsBreached || vehicle == null) return false;

            float effectiveSpeed = Mathf.Max(impactSpeed, vehicle.CurrentSpeedMps);
            if (effectiveSpeed < MinBreakthroughSpeedMps)
            {
                return false;
            }

            node.IsBreached = true;

            // Disable blocking colliders so the vehicle punches cleanly through without snagging
            for (int i = 0; i < node.BlockingColliders.Count; i++)
            {
                if (node.BlockingColliders[i] != null)
                {
                    node.BlockingColliders[i].enabled = false;
                }
            }

            // Visually scatter the concrete barriers outward in the vehicle's travel direction
            Vector3 pushDir = vehicle.transform.forward;
            pushDir.y = 0f;
            if (pushDir.sqrMagnitude < 0.001f) pushDir = Vector3.forward;
            pushDir.Normalize();
            Vector3 rightDir = Vector3.Cross(Vector3.up, pushDir).normalized;

            for (int i = 0; i < node.BarrierObjects.Count; i++)
            {
                var barrier = node.BarrierObjects[i];
                if (barrier == null) continue;
                float sideSign = (i % 2 == 0) ? -1f : 1f;
                barrier.transform.position += pushDir * (2.2f + i * 0.45f) + rightDir * (sideSign * (1.8f + i * 0.35f));
                barrier.transform.Rotate(new Vector3(sideSign * 14f, sideSign * 42f, sideSign * 18f), Space.World);
            }

            // Dim roadblock sirens after breach
            if (node.RedLight != null) node.RedLight.intensity = 1.5f;
            if (node.BlueLight != null) node.BlueLight.intensity = 1.5f;

            // Apply ramming impact to vehicle (armor upgrade reduces this inside RealisticVehicleController)
            int ramDamage = Mathf.Clamp(Mathf.RoundToInt(effectiveSpeed * 0.65f), 8, 22);
            vehicle.ApplyImpactDamage(ramDamage, "RoadblockBreakthrough:" + node.NodeId);

            SpawnBreakthroughFeedback(node.Position + Vector3.up * 1.0f, pushDir);
            _audioController?.PlayInteract();
            _audioController?.PlayUiToggle();

            TotalBreakthroughCount++;
            TotalBreakthroughFeedbackCount++;

            if (_wantedDirector != null && _wantedDirector.CurrentWantedLevel > 0 && _wantedDirector.CurrentWantedLevel < 5)
            {
                _wantedDirector.ReportContractHeat(1, "RoadblockBreakthrough:" + node.NodeId);
            }

            OnRoadblockBreached?.Invoke(node.NodeId, vehicle, effectiveSpeed);
            return true;
        }

        private void RebuildRoadblocks(int targetCount, bool includeFlankingArmoredSupport)
        {
            ClearRoadblocks();
            if (targetCount <= 0) return;

            int count = Mathf.Clamp(targetCount, 0, RoadblockNodes.Length);
            for (int i = 0; i < count; i++)
            {
                SpawnRoadblockNode(RoadblockNodes[i], i, includeFlankingArmoredSupport);
            }
        }

        private void SpawnRoadblockNode(RoadblockNodeSpec spec, int index, bool includeSecondFlankCar)
        {
            var root = new GameObject(spec.NodeId);
            root.transform.SetParent(_roadblockRoot, false);
            root.transform.SetPositionAndRotation(spec.Position, Quaternion.Euler(0f, spec.YawDegrees, 0f));

            var runtime = new RoadblockNodeRuntime
            {
                NodeId = spec.NodeId,
                Position = spec.Position,
                YawDegrees = spec.YawDegrees,
                RootObject = root,
                SirenPhase = index * 1.3f
            };

            int dummyCounter = 0;
            float[] barrierOffsetsX = { -3.8f, 0f, 3.8f };
            for (int i = 0; i < barrierOffsetsX.Length; i++)
            {
                Vector3 worldPos = root.transform.TransformPoint(new Vector3(barrierOffsetsX[i], 0f, 0f));
                GameObject barrier = null;
                if (_assetCatalog != null && _assetCatalog.concreteBarrierPrefab != null)
                {
                    barrier = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                        _assetCatalog.concreteBarrierPrefab,
                        root.transform,
                        $"{spec.NodeId}_Barrier_{i + 1}",
                        worldPos,
                        spec.YawDegrees,
                        3.1f,
                        addBoxCollider: true,
                        addLodCulling: false,
                        ref dummyCounter);
                }

                if (barrier == null)
                {
                    barrier = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    barrier.name = $"{spec.NodeId}_Barrier_{i + 1}";
                    barrier.transform.SetParent(root.transform, false);
                    barrier.transform.localPosition = new Vector3(barrierOffsetsX[i], 0.55f, 0f);
                    barrier.transform.localScale = new Vector3(2.9f, 1.1f, 0.75f);
                }

                runtime.BarrierObjects.Add(barrier);
                var cols = barrier.GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < cols.Length; c++)
                {
                    if (cols[c] != null) runtime.BlockingColliders.Add(cols[c]);
                }

                // Emissive warning strip mounted atop each barrier for clear dusk/rainy-night readability
                CreateEmissiveStrip(
                    barrier.transform,
                    $"WarningStrip_{i + 1}",
                    new Vector3(0f, 0.95f, 0f),
                    new Vector3(2.2f, 0.14f, 0.18f),
                    i == 1 ? _warningRedMat : _warningAmberMat);
            }

            // Flanking police interceptor parked angled behind the left shoulder
            SpawnRoadblockPoliceCar(root.transform, spec, new Vector3(-4.8f, 0f, -3.4f), spec.YawDegrees + 26f, "Left", ref dummyCounter);
            if (includeSecondFlankCar)
            {
                SpawnRoadblockPoliceCar(root.transform, spec, new Vector3(4.8f, 0f, -3.4f), spec.YawDegrees - 26f, "Right", ref dummyCounter);
            }

            runtime.RedLight = CreateWarningLight(root.transform, "RoadblockSiren_Red", new Vector3(-2.6f, 2.0f, -0.4f), new Color(1f, 0.12f, 0.12f));
            runtime.BlueLight = CreateWarningLight(root.transform, "RoadblockSiren_Blue", new Vector3(2.6f, 2.0f, -0.4f), new Color(0.15f, 0.45f, 1f));

            // Trigger volume for automatic high-speed vehicle breakthrough detection
            var triggerGo = new GameObject($"{spec.NodeId}_BreakthroughTrigger");
            triggerGo.transform.SetParent(root.transform, false);
            triggerGo.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            var triggerBox = triggerGo.AddComponent<BoxCollider>();
            triggerBox.isTrigger = true;
            triggerBox.size = new Vector3(13.0f, 2.6f, 4.2f);
            var relay = triggerGo.AddComponent<RoadblockTriggerRelay>();
            relay.Bind(this, spec.NodeId);

            _roadblocks.Add(runtime);
        }

        private void SpawnRoadblockPoliceCar(
            Transform parent,
            RoadblockNodeSpec spec,
            Vector3 localPos,
            float worldYaw,
            string sideTag,
            ref int dummyCounter)
        {
            Vector3 worldPos = parent.TransformPoint(localPos);
            GameObject prefab = _assetCatalog != null ? _assetCatalog.policeCarPrefab : null;
            if (prefab != null)
            {
                NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    prefab,
                    parent,
                    $"{spec.NodeId}_PoliceCar_{sideTag}",
                    worldPos,
                    worldYaw,
                    4.9f,
                    addBoxCollider: true,
                    addLodCulling: false,
                    ref dummyCounter);
            }
            else
            {
                var car = GameObject.CreatePrimitive(PrimitiveType.Cube);
                car.name = $"{spec.NodeId}_PoliceCar_{sideTag}";
                car.transform.SetParent(parent, false);
                car.transform.localPosition = localPos + new Vector3(0f, 0.75f, 0f);
                car.transform.rotation = Quaternion.Euler(0f, worldYaw, 0f);
                car.transform.localScale = new Vector3(2.0f, 1.5f, 4.6f);
            }
        }

        private void SpawnBreakthroughFeedback(Vector3 worldPos, Vector3 pushDir)
        {
            var vfxGo = new GameObject("RoadblockBreakthrough_VFX");
            vfxGo.SetActive(false);
            vfxGo.transform.SetParent(_roadblockRoot, false);
            vfxGo.transform.position = worldPos;
            vfxGo.transform.rotation = Quaternion.LookRotation(pushDir, Vector3.up);

            // Flash point light for immediate impact pop
            var flash = vfxGo.AddComponent<Light>();
            flash.type = LightType.Point;
            flash.color = new Color(1f, 0.72f, 0.25f);
            flash.range = 16f;
            flash.intensity = 22f;
            flash.shadows = LightShadows.None;

            // Spark / debris burst particles
            var ps = vfxGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 0.6f;
            main.loop = false;
            main.startLifetime = 0.55f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(6f, 14f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.12f, 0.28f);
            main.startColor = new Color(1f, 0.78f, 0.28f, 1f);
            main.gravityModifier = 1.2f;
            main.maxParticles = 48;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 32) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 38f;
            shape.radius = 0.6f;

            var psRenderer = ps.GetComponent<ParticleSystemRenderer>();
            if (psRenderer != null)
            {
                var mat = _warningAmberMat ?? RealisticAssetCatalog.CreateRainParticleMaterial(_assetCatalog);
                if (mat != null) psRenderer.sharedMaterial = mat;
            }

            vfxGo.SetActive(true);
            ps.Play();
            _transientVfx.Add(vfxGo);
            Destroy(vfxGo, 1.25f);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            for (int i = 0; i < _roadblocks.Count; i++)
            {
                var node = _roadblocks[i];
                if (node == null || node.IsBreached) continue;

                node.SirenPhase += dt * 7.5f;
                bool redOn = Mathf.Sin(node.SirenPhase) >= 0f;
                if (node.RedLight != null) node.RedLight.intensity = redOn ? 15f : 0.6f;
                if (node.BlueLight != null) node.BlueLight.intensity = redOn ? 0.6f : 15f;
            }
        }

        private RoadblockNodeRuntime FindNearestActiveRoadblock(Vector3 position, float maxDistance)
        {
            RoadblockNodeRuntime best = null;
            float bestSqr = float.IsPositiveInfinity(maxDistance) ? float.PositiveInfinity : maxDistance * maxDistance;

            for (int i = 0; i < _roadblocks.Count; i++)
            {
                var node = _roadblocks[i];
                if (node == null || node.IsBreached || node.RootObject == null) continue;
                float sqr = (node.Position - position).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = node;
                }
            }

            return best;
        }

        private void EnsureRootAndMaterials()
        {
            if (_assetCatalog == null)
            {
                _assetCatalog = RealisticAssetCatalog.LoadOrCreateRuntime();
            }

            if (_roadblockRoot == null)
            {
                var rootGo = new GameObject("CityRoadblocks_Runtime");
                rootGo.transform.SetParent(transform, false);
                _roadblockRoot = rootGo.transform;
            }

            if (_warningRedMat == null)
            {
                _warningRedMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                    "Mat_RoadblockWarningRed",
                    new Color(0.95f, 0.14f, 0.14f),
                    new Color(1.0f, 0.16f, 0.12f),
                    3.6f,
                    _assetCatalog);
            }

            if (_warningAmberMat == null)
            {
                _warningAmberMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                    "Mat_RoadblockWarningAmber",
                    new Color(1.0f, 0.68f, 0.12f),
                    new Color(1.0f, 0.62f, 0.08f),
                    3.2f,
                    _assetCatalog);
            }
        }

        private static int ResolveTargetRoadblockCount(CityAlertLevel level, float roadblockDensity)
        {
            if (level == CityAlertLevel.Low)
            {
                return 0;
            }

            int requested = Mathf.RoundToInt(Mathf.Max(0f, roadblockDensity));
            if (level == CityAlertLevel.High)
            {
                requested = Mathf.Max(2, requested);
            }
            else if (level == CityAlertLevel.Lockdown)
            {
                requested = Mathf.Max(4, requested);
            }

            return Mathf.Clamp(requested, 0, RoadblockNodes.Length);
        }

        private static float ResolveDefaultPatrolDensity(CityAlertLevel level)
        {
            switch (level)
            {
                case CityAlertLevel.Medium: return 1.35f;
                case CityAlertLevel.High: return 1.75f;
                case CityAlertLevel.Lockdown: return 2.25f;
                default: return 1.0f;
            }
        }

        private static void CreateEmissiveStrip(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var strip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            strip.name = name;
            strip.transform.SetParent(parent, false);
            strip.transform.localPosition = localPos;
            strip.transform.localScale = localScale;
            if (mat != null)
            {
                var r = strip.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = mat;
            }
            var col = strip.GetComponent<Collider>();
            if (col != null) Destroy(col);
        }

        private static Light CreateWarningLight(Transform parent, string name, Vector3 localPos, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = 14f;
            light.intensity = 12f;
            light.shadows = LightShadows.None;
            return light;
        }

        private void OnDestroy()
        {
            ClearRoadblocks();
        }
    }
}
