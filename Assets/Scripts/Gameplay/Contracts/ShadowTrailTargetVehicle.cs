using System;
using System.Collections.Generic;
using NeonDistrict.Core.Contracts;
using NeonDistrict.World;
using UnityEngine;

namespace NeonDistrict.Gameplay.Contracts
{
    /// <summary>
    /// Target vehicle for the "Shadow Trail" (暗线追踪) contract.
    /// Reuses RealisticAssetCatalog sportsCoupePrefab/sedanPrefab with high-readability target livery & status indicator,
    /// drives along city waypoints, and switches to Rerouting / Fleeing anti-tailing behaviors when suspicion rises.
    /// </summary>
    public sealed class ShadowTrailTargetVehicle : MonoBehaviour
    {
        [Header("Target Speeds (m/s)")]
        [SerializeField] private float cruiseSpeedMps = 10.5f;
        [SerializeField] private float suspiciousSpeedMps = 12.0f;
        [SerializeField] private float rerouteSpeedMps = 15.0f;
        [SerializeField] private float evadeSpeedMps = 22.0f;
        [SerializeField] private float turnSpeedDegPerSec = 140f;
        [SerializeField] private float waypointArrivalRadius = 3.2f;

        private readonly List<Vector3> _primaryRoute = new List<Vector3>();
        private readonly List<Vector3> _evasiveRoute = new List<Vector3>();
        private List<Vector3> _activeRoute;

        private Renderer _beaconRenderer;
        private Light _beaconLight;
        private Material _beaconMaterial;
        private RealisticAssetCatalog _catalog;

        private float _stuckTimer;
        private Vector3 _lastProgressCheckPos;
        private float _pulseTimer;

        public ShadowTrailTargetBehavior CurrentBehavior { get; private set; } = ShadowTrailTargetBehavior.Normal;
        public float CurrentSpeedMps { get; private set; }
        public float CruiseSpeedMps => cruiseSpeedMps;
        public float RerouteSpeedMps => rerouteSpeedMps;
        public float EvadeSpeedMps => evadeSpeedMps;
        public bool IsMovementEnabled { get; private set; }
        public bool HasRerouted { get; private set; }
        public int RerouteCount { get; private set; }
        public bool IsEvading => CurrentBehavior == ShadowTrailTargetBehavior.Fleeing;
        public bool HasArrivedAtDealSite { get; private set; }
        public int CurrentWaypointIndex { get; private set; }
        public string ActiveRouteName => HasRerouted ? "EvasiveRoute" : "PrimaryRoute";
        public Vector3 Position => transform.position;
        public Vector3 Forward => transform.forward;
        public float TotalDistanceTraveled { get; private set; }

        public float RouteProgress01
        {
            get
            {
                if (HasArrivedAtDealSite) return 1f;
                if (_activeRoute == null || _activeRoute.Count <= 1) return 0f;
                return Mathf.Clamp01((float)CurrentWaypointIndex / (_activeRoute.Count - 1));
            }
        }

        public event Action<ShadowTrailTargetBehavior> OnBehaviorChanged;
        public event Action OnRerouted;
        public event Action OnArrivedAtDealSite;

        public void Initialize(
            RealisticAssetCatalog catalog,
            IReadOnlyList<Vector3> primaryWaypoints,
            IReadOnlyList<Vector3> evasiveWaypoints)
        {
            _catalog = catalog ?? RealisticAssetCatalog.LoadOrCreateRuntime();

            _primaryRoute.Clear();
            if (primaryWaypoints != null && primaryWaypoints.Count >= 2)
            {
                for (int i = 0; i < primaryWaypoints.Count; i++)
                {
                    _primaryRoute.Add(primaryWaypoints[i]);
                }
            }
            else
            {
                _primaryRoute.Add(new Vector3(4f, 0.04f, -44f));
                _primaryRoute.Add(new Vector3(4f, 0.04f, 4f));
                _primaryRoute.Add(new Vector3(-36f, 0.04f, 4f));
                _primaryRoute.Add(new Vector3(-42f, 0.04f, -18f));
            }

            _evasiveRoute.Clear();
            if (evasiveWaypoints != null && evasiveWaypoints.Count >= 2)
            {
                for (int i = 0; i < evasiveWaypoints.Count; i++)
                {
                    _evasiveRoute.Add(evasiveWaypoints[i]);
                }
            }
            else
            {
                _evasiveRoute.Add(new Vector3(4f, 0.04f, -4f));
                _evasiveRoute.Add(new Vector3(46f, 0.04f, -4f));
                _evasiveRoute.Add(new Vector3(-4f, 0.04f, 4f));
                _evasiveRoute.Add(new Vector3(-42f, 0.04f, -18f));
            }

            BuildVisualModel();
            ResetToRouteStart(enableMovement: false);
        }

        public void SetMovementEnabled(bool enabled)
        {
            IsMovementEnabled = enabled;
            if (!enabled)
            {
                CurrentSpeedMps = 0f;
            }
        }

        public void ResetToRouteStart(bool enableMovement)
        {
            _activeRoute = _primaryRoute;
            CurrentWaypointIndex = _primaryRoute.Count > 1 ? 1 : 0;
            HasRerouted = false;
            HasArrivedAtDealSite = false;
            CurrentBehavior = ShadowTrailTargetBehavior.Normal;
            CurrentSpeedMps = 0f;
            TotalDistanceTraveled = 0f;
            _stuckTimer = 0f;
            IsMovementEnabled = enableMovement;

            if (_primaryRoute.Count > 0)
            {
                Vector3 startPos = _primaryRoute[0];
                startPos.y = 0.04f;
                Vector3 lookDir = _primaryRoute.Count > 1
                    ? (_primaryRoute[1] - _primaryRoute[0])
                    : Vector3.forward;
                lookDir.y = 0f;
                Quaternion rot = lookDir.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                    : Quaternion.identity;
                transform.SetPositionAndRotation(startPos, rot);
                _lastProgressCheckPos = startPos;
            }

            UpdateIndicatorVisuals(CurrentBehavior);
        }

        public void ApplyBehavior(ShadowTrailTargetBehavior nextBehavior)
        {
            if (CurrentBehavior == nextBehavior)
            {
                return;
            }

            CurrentBehavior = nextBehavior;

            if (nextBehavior == ShadowTrailTargetBehavior.Rerouting && !HasRerouted)
            {
                SwitchToEvasiveRoute();
            }

            UpdateIndicatorVisuals(nextBehavior);
            OnBehaviorChanged?.Invoke(nextBehavior);
        }

        public void ForceArriveAtDealSite()
        {
            if (_activeRoute != null && _activeRoute.Count > 0)
            {
                Vector3 end = _activeRoute[_activeRoute.Count - 1];
                end.y = 0.04f;
                transform.position = end;
            }
            HasArrivedAtDealSite = true;
            IsMovementEnabled = false;
            CurrentSpeedMps = 0f;
            OnArrivedAtDealSite?.Invoke();
        }

        public void StepMovement(float dt, Vector3? playerPos = null)
        {
            if (dt <= 0f) return;

            UpdateBeaconPulse(dt);

            if (!IsMovementEnabled || HasArrivedAtDealSite || _activeRoute == null || _activeRoute.Count == 0)
            {
                return;
            }

            float targetSpeed = GetTargetSpeedForBehavior(CurrentBehavior);
            CurrentSpeedMps = Mathf.MoveTowards(CurrentSpeedMps, targetSpeed, 14f * dt);

            Vector3 targetPoint;
            if (CurrentBehavior == ShadowTrailTargetBehavior.Fleeing && playerPos.HasValue)
            {
                Vector3 away = transform.position - playerPos.Value;
                away.y = 0f;
                if (away.sqrMagnitude < 0.01f) away = transform.forward;
                Vector3 rawFlee = transform.position + away.normalized * 30f;
                targetPoint = ClampInsideCityRoadBounds(rawFlee);
            }
            else
            {
                int idx = Mathf.Clamp(CurrentWaypointIndex, 0, _activeRoute.Count - 1);
                targetPoint = _activeRoute[idx];
            }

            Vector3 toTarget = targetPoint - transform.position;
            toTarget.y = 0f;
            float distToWaypoint = toTarget.magnitude;

            if (CurrentBehavior != ShadowTrailTargetBehavior.Fleeing && distToWaypoint <= waypointArrivalRadius)
            {
                if (CurrentWaypointIndex < _activeRoute.Count - 1)
                {
                    CurrentWaypointIndex++;
                    _stuckTimer = 0f;
                    _lastProgressCheckPos = transform.position;
                }
                else
                {
                    HasArrivedAtDealSite = true;
                    IsMovementEnabled = false;
                    CurrentSpeedMps = 0f;
                    OnArrivedAtDealSite?.Invoke();
                    return;
                }
            }

            if (toTarget.sqrMagnitude > 0.001f)
            {
                Quaternion desiredRot = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, desiredRot, turnSpeedDegPerSec * dt);
            }

            float step = CurrentSpeedMps * dt;
            Vector3 nextPos = transform.position + transform.forward * step;
            nextPos = ClampInsideCityRoadBounds(nextPos);
            nextPos.y = 0.04f;

            float moved = Vector3.Distance(transform.position, nextPos);
            transform.position = nextPos;
            TotalDistanceTraveled += moved;

            // Stuck recovery per G3D-16: if stalled for > 2s, advance waypoint or nudge forward
            _stuckTimer += dt;
            if (_stuckTimer >= 2.0f)
            {
                float progress = Vector3.Distance(transform.position, _lastProgressCheckPos);
                if (progress < 0.6f && CurrentBehavior != ShadowTrailTargetBehavior.Fleeing && CurrentWaypointIndex < _activeRoute.Count - 1)
                {
                    CurrentWaypointIndex++;
                }
                _stuckTimer = 0f;
                _lastProgressCheckPos = transform.position;
            }
        }

        private void SwitchToEvasiveRoute()
        {
            HasRerouted = true;
            RerouteCount++;
            _activeRoute = _evasiveRoute;

            // Pick the closest forward-ish waypoint on the evasive route so the car smoothly diverts at the junction
            int bestIdx = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < _evasiveRoute.Count - 1; i++)
            {
                float d = Vector3.Distance(transform.position, _evasiveRoute[i]);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestIdx = i;
                }
            }
            CurrentWaypointIndex = Mathf.Clamp(bestIdx, 0, _evasiveRoute.Count - 1);
            OnRerouted?.Invoke();
        }

        private float GetTargetSpeedForBehavior(ShadowTrailTargetBehavior behavior)
        {
            switch (behavior)
            {
                case ShadowTrailTargetBehavior.Suspicious:
                    return suspiciousSpeedMps;
                case ShadowTrailTargetBehavior.Rerouting:
                    return rerouteSpeedMps;
                case ShadowTrailTargetBehavior.Fleeing:
                    return evadeSpeedMps;
                default:
                    return cruiseSpeedMps;
            }
        }

        private static Vector3 ClampInsideCityRoadBounds(Vector3 pos)
        {
            pos.x = Mathf.Clamp(pos.x, -76f, 76f);
            pos.z = Mathf.Clamp(pos.z, -76f, 76f);
            pos.y = 0.04f;
            return pos;
        }

        private void BuildVisualModel()
        {
            if (transform.Find("TargetVehicle_Visual") != null) return;

            GameObject prefab = _catalog != null
                ? (_catalog.sportsCoupePrefab != null ? _catalog.sportsCoupePrefab : _catalog.sedanPrefab)
                : null;

            if (prefab != null)
            {
                int unused = 0;
                var visual = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    prefab,
                    transform,
                    "TargetVehicle_Visual",
                    transform.position,
                    transform.eulerAngles.y,
                    4.7f,
                    addBoxCollider: false,
                    addLodCulling: false,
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
                body.name = "TargetVehicle_Visual";
                body.transform.SetParent(transform, false);
                body.transform.localPosition = new Vector3(0f, 0.72f, 0f);
                body.transform.localScale = new Vector3(1.95f, 1.25f, 4.55f);
                var bodyMat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                    "Mat_ShadowTrailTargetBody",
                    default,
                    Vector2.one,
                    0.78f,
                    new Color(0.14f, 0.16f, 0.22f),
                    catalog: _catalog);
                if (bodyMat != null) body.GetComponent<Renderer>().sharedMaterial = bodyMat;
                var bodyCol = body.GetComponent<Collider>();
                if (bodyCol != null)
                {
                    if (Application.isPlaying) Destroy(bodyCol);
                    else DestroyImmediate(bodyCol);
                }
            }

            if (GetComponent<BoxCollider>() == null)
            {
                var col = gameObject.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, 0.78f, 0f);
                col.size = new Vector3(1.95f, 1.45f, 4.55f);
            }

            // High-readability target roof livery stripe + status indicator light
            _beaconMaterial = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_ShadowTrailTargetBeacon",
                new Color(1.0f, 0.78f, 0.14f),
                new Color(1.0f, 0.74f, 0.10f),
                3.4f,
                _catalog);

            var beacon = GameObject.CreatePrimitive(PrimitiveType.Cube);
            beacon.name = "TargetVehicle_LiveryBeacon";
            beacon.transform.SetParent(transform, false);
            beacon.transform.localPosition = new Vector3(0f, 1.68f, -0.15f);
            beacon.transform.localScale = new Vector3(0.95f, 0.14f, 0.42f);
            _beaconRenderer = beacon.GetComponent<Renderer>();
            if (_beaconRenderer != null && _beaconMaterial != null)
            {
                _beaconRenderer.sharedMaterial = _beaconMaterial;
            }
            var beaconCol = beacon.GetComponent<Collider>();
            if (beaconCol != null)
            {
                if (Application.isPlaying) Destroy(beaconCol);
                else DestroyImmediate(beaconCol);
            }

            var lightGo = new GameObject("TargetVehicle_IndicatorLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.05f, 0f);
            _beaconLight = lightGo.AddComponent<Light>();
            _beaconLight.type = LightType.Point;
            _beaconLight.color = new Color(1.0f, 0.78f, 0.14f);
            _beaconLight.range = 10f;
            _beaconLight.intensity = 9f;
            _beaconLight.shadows = LightShadows.None;
        }

        private void UpdateIndicatorVisuals(ShadowTrailTargetBehavior behavior)
        {
            Color color;
            float intensity;
            switch (behavior)
            {
                case ShadowTrailTargetBehavior.Suspicious:
                    color = new Color(1.0f, 0.52f, 0.10f);
                    intensity = 3.8f;
                    break;
                case ShadowTrailTargetBehavior.Rerouting:
                    color = new Color(1.0f, 0.24f, 0.42f);
                    intensity = 4.4f;
                    break;
                case ShadowTrailTargetBehavior.Fleeing:
                    color = new Color(1.0f, 0.12f, 0.12f);
                    intensity = 5.2f;
                    break;
                default:
                    color = new Color(1.0f, 0.78f, 0.14f);
                    intensity = 3.2f;
                    break;
            }

            if (_beaconMaterial != null)
            {
                _beaconMaterial.SetColor("_BaseColor", color);
                _beaconMaterial.SetColor("_EmissionColor", color * intensity);
            }
            if (_beaconLight != null)
            {
                _beaconLight.color = color;
                _beaconLight.intensity = behavior == ShadowTrailTargetBehavior.Normal ? 9f : 15f;
            }
        }

        private void UpdateBeaconPulse(float dt)
        {
            if (_beaconLight == null) return;
            if (CurrentBehavior == ShadowTrailTargetBehavior.Rerouting || CurrentBehavior == ShadowTrailTargetBehavior.Fleeing)
            {
                _pulseTimer += dt * (CurrentBehavior == ShadowTrailTargetBehavior.Fleeing ? 12f : 6f);
                _beaconLight.intensity = Mathf.Sin(_pulseTimer) >= 0f ? 18f : 4f;
            }
        }
    }
}
