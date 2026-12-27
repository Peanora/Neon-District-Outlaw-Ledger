using System;
using System.Collections.Generic;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.Gameplay.Contracts;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.AI;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonDistrict.Gameplay.Vehicles
{
    public enum InputOwnerMode
    {
        PlayerOnFoot = 0,
        VehicleDriver = 1
    }

    public readonly struct VehicleMountCandidate
    {
        public GameObject Root { get; }
        public float Distance { get; }
        public bool IsTraffic { get; }

        public VehicleMountCandidate(GameObject root, float distance, bool isTraffic)
        {
            Root = root;
            Distance = distance;
            IsTraffic = isTraffic;
        }
    }

    public class PlayerVehicleMountController : MonoBehaviour
    {
        private const float MountRange = 5.5f;
        [SerializeField] private float toggleCooldown = 0.25f;

        [Header("Vehicle Chase Camera")]
        [SerializeField] private float chaseDistance = 6.4f;
        [SerializeField] private float chaseHeight = 2.4f;
        [SerializeField] private float chaseLookHeight = 1.25f;
        [SerializeField] private float chaseSmoothTime = 0.08f;
        [SerializeField] private float cameraCollisionRadius = 0.30f;

        private ThirdPersonPlayerRig _playerRig;
        private VehicleRegistry _registry;
        private VehicleWorldSpawner _spawner;
        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private Camera _followCamera;
        private CityTrafficManager _traffic;
        private GameObject _trafficRoot;
        private Transform _driverModel;
        private readonly HashSet<(Collider Hull, Collider Driver)> _mountPairs = new HashSet<(Collider, Collider)>();
        private readonly List<Collider> _driverParts = new List<Collider>();
        private readonly List<Collider> _hullParts = new List<Collider>();
        private Vector3 _lastPosition;
        private float _lastYaw;

        private static int _lastInteractConsumedFrame = -1;

        private RealisticVehicleController _currentVehicle;
        private Vector3 _cameraVel;
        private float _cooldownTimer;

        public event Action<bool, RealisticVehicleController> OnMountStateChanged;
        public event Action<RealisticVehicleController, string, string> OnMountRejected;

        public InputOwnerMode ActiveInputOwner { get; private set; } = InputOwnerMode.PlayerOnFoot;
        public bool IsMounted => _currentVehicle != null && ActiveInputOwner == InputOwnerMode.VehicleDriver;
        public RealisticVehicleController CurrentVehicle => _currentVehicle;
        public bool IsDashboardVisible => IsMounted && _currentVehicle != null;
        public VehicleDashboardState CurrentDashboard =>
            _currentVehicle != null ? _currentVehicle.GetDashboardState() : default;

        public bool LastMountRejected { get; private set; }
        public string LastRejectionCode { get; private set; } = string.Empty;
        public string LastRejectionReason { get; private set; } = string.Empty;
        public int MountCount { get; private set; }
        public int DismountCount { get; private set; }
        public int RejectionCount { get; private set; }
        public static int LastInteractConsumedFrame => _lastInteractConsumedFrame;
        public static bool WasInteractConsumedThisFrame => _lastInteractConsumedFrame == Time.frameCount;

        public static bool TryConsumeInteractKeyThisFrame()
        {
            if (_lastInteractConsumedFrame == Time.frameCount)
            {
                return false;
            }
            _lastInteractConsumedFrame = Time.frameCount;
            return true;
        }

        public void Initialize(
            ThirdPersonPlayerRig playerRig,
            VehicleRegistry registry,
            VehicleWorldSpawner spawner,
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null,
            Camera followCamera = null)
        {
            DismountCurrentVehicle();
            _playerRig = playerRig;
            _registry = registry;
            _spawner = spawner;
            _focusState = focusState;
            _audioController = audioController;
            _followCamera = followCamera != null
                ? followCamera
                : (_playerRig != null && _playerRig.FollowCamera != null ? _playerRig.FollowCamera : Camera.main);
            _traffic = GetComponent<CityTrafficManager>();

            ActiveInputOwner = InputOwnerMode.PlayerOnFoot;
            _currentVehicle = null;
            _cooldownTimer = 0f;
            LastMountRejected = false;
            LastRejectionCode = string.Empty;
            LastRejectionReason = string.Empty;
        }

        private void Update()
        {
            if (ActiveInputOwner == InputOwnerMode.VehicleDriver &&
                (!_currentVehicle || !_currentVehicle.isActiveAndEnabled || !_currentVehicle.IsPlayerControlled ||
                 !_currentVehicle.CanBeDriven || (_trafficRoot && (!_traffic || !_traffic.isActiveAndEnabled))))
            {
                DismountCurrentVehicle();
                return;
            }

            if (_cooldownTimer > 0f)
            {
                _cooldownTimer -= Time.deltaTime;
            }

            if (_focusState != null && !_focusState.IsGameplayInputEnabled)
            {
                return;
            }

            var kb = Keyboard.current;
            if (kb == null || _cooldownTimer > 0f)
            {
                return;
            }

            // Real InputSystem interact key (E) with single-frame priority arbitration (RULE-51)
            if (kb.eKey.wasPressedThisFrame)
            {
                if (IsMounted)
                {
                    if (TryConsumeInteractKeyThisFrame())
                    {
                        DismountCurrentVehicle();
                        _cooldownTimer = toggleCooldown;
                    }
                }
                else if (!WasInteractConsumedThisFrame && TryMountNearestVehicle())
                {
                    TryConsumeInteractKeyThisFrame();
                    _cooldownTimer = toggleCooldown;
                }
            }
        }

        public bool HasHigherPriorityOnFootInteractable() =>
            _playerRig && ContractWorldOrchestrator.HasActiveObjectiveInRange(_playerRig.transform.position);

        private void LateUpdate()
        {
            if (!IsMounted) return;
            _lastPosition = _currentVehicle.transform.position;
            _lastYaw = _currentVehicle.transform.eulerAngles.y;
            if (_playerRig)
                _playerRig.transform.SetPositionAndRotation(_lastPosition, Quaternion.Euler(0f, _lastYaw, 0f));

            if (_followCamera && (!_focusState || _focusState.IsGameplayInputEnabled))
                UpdateVehicleChaseCamera(Time.deltaTime);
        }

        private CityTrafficManager Traffic
        {
            get
            {
                if (!_traffic) _traffic = GetComponent<CityTrafficManager>() ?? FindFirstObjectByType<CityTrafficManager>();
                return _traffic;
            }
        }

        public bool TryGetMountCandidate(out VehicleMountCandidate candidate) =>
            ResolveCandidate(out candidate, out _);

        public bool TryGetNearestMountCandidate(out VehicleMountCandidate candidate) =>
            TryGetMountCandidate(out candidate);

        internal bool HasCandidateFor(Transform player) =>
            _playerRig && _playerRig.transform == player && TryGetMountCandidate(out _);

        private bool ResolveCandidate(out VehicleMountCandidate candidate, out RealisticVehicleController rejected)
        {
            candidate = default;
            rejected = null;
            if (!isActiveAndEnabled || !_playerRig || !_playerRig.isActiveAndEnabled ||
                ActiveInputOwner != InputOwnerMode.PlayerOnFoot || (_focusState && !_focusState.IsGameplayInputEnabled) ||
                HasHigherPriorityOnFootInteractable()) return false;

            var position = _playerRig.transform.position;
            float rejectedDistance = MountRange;
            var vehicles = _spawner ? _spawner.GetAllSpawnedVehicles() :
                FindObjectsByType<RealisticVehicleController>(FindObjectsSortMode.None);
            foreach (var car in vehicles)
            {
                if (!car || !car.isActiveAndEnabled || car.IsPlayerControlled ||
                    !car.TryGetComponent<BoxCollider>(out var box) || !box.enabled || box.isTrigger ||
                    (!_spawner && car.GetComponentInParent<CityTrafficManager>() is CityTrafficManager fleet &&
                     fleet.IsTrafficVehicle(car.gameObject)) ||
                    (_registry != null && !_registry.IsOwned(car.VehicleId))) continue;
                float distance = Vector3.Distance(position, car.transform.position);
                if (!(distance <= MountRange)) continue;
                if (!car.CanBeDriven)
                {
                    if (distance <= rejectedDistance)
                    {
                        rejectedDistance = distance;
                        rejected = car;
                    }
                    continue;
                }
                if (!candidate.Root || distance < candidate.Distance ||
                    (distance == candidate.Distance && string.CompareOrdinal(car.VehicleId,
                        candidate.Root.GetComponent<RealisticVehicleController>().VehicleId) < 0))
                    candidate = new VehicleMountCandidate(car.gameObject, distance, false);
            }

            // Prefer a drivable owned car within reach even when traffic passes closer.
            if (candidate.Root && _registry != null) return true;
            var manager = Traffic;
            if (manager)
            {
                foreach (var agent in manager.Agents)
                {
                    if (!manager.CanTakeOver(agent)) continue;
                    float distance = Vector3.Distance(position, agent.Transform.position);
                    if (distance <= MountRange && (!candidate.Root || distance < candidate.Distance))
                        candidate = new VehicleMountCandidate(agent.Root, distance, true);
                }
            }
            return candidate.Root != null;
        }

        public bool TryMountNearestVehicle()
        {
            if (!ResolveCandidate(out var candidate, out var rejected))
            {
                if (rejected) RejectMount(rejected, VehicleErrors.VehicleNotDrivable,
                    rejected.CurrentState == VehicleState.PoliceImpounded ? "车辆已被警方扣押，赎回前无法驾驶。" : "车辆已损毁待修，修复前无法驾驶。");
                return false;
            }
            if (!candidate.IsTraffic)
                return TryMountVehicle(candidate.Root.GetComponent<RealisticVehicleController>());

            if (!Traffic.TryTakeOver(candidate.Root, out var car)) return false;
            _trafficRoot = candidate.Root;
            if (TryMountVehicle(car)) return true;
            Traffic.Release(_trafficRoot);
            _trafficRoot = null;
            return false;
        }

        public bool TryMountVehicle(RealisticVehicleController vehicle)
        {
            if (!vehicle || !vehicle.isActiveAndEnabled || vehicle.IsPlayerControlled || !_playerRig || IsMounted)
                return false;

            LastMountRejected = false;
            LastRejectionCode = string.Empty;
            LastRejectionReason = string.Empty;

            vehicle.SyncFromRegistry();

            VehicleState state = vehicle.CurrentState;
            int durability = vehicle.Durability;
            if (_registry != null && _registry.IsOwned(vehicle.VehicleId) && _registry.TryGetVehicle(vehicle.VehicleId, out var rec))
            {
                state = rec.State;
                durability = rec.Durability;
            }

            if (state == VehicleState.PoliceImpounded)
            {
                RejectMount(vehicle, VehicleErrors.VehicleNotDrivable, "车辆已被警方扣押，缴纳罚金赎回前无法驾驶。");
                return false;
            }

            if (state == VehicleState.DamagedNeedsRepair || durability <= 0)
            {
                RejectMount(vehicle, VehicleErrors.VehicleNotDrivable, "车辆已损毁待修，修复前无法驾驶。");
                return false;
            }

            if (_registry != null && _registry.IsOwned(vehicle.VehicleId) && state == VehicleState.GarageParked)
            {
                var deployRes = _registry.DeployToStreet(vehicle.VehicleId, "PlayerMount");
                if (!deployRes.Ok)
                {
                    RejectMount(vehicle, deployRes.ErrorCode, deployRes.ErrorMessage);
                    return false;
                }
                vehicle.SyncFromRegistry();
            }

            vehicle.SetPlayerControlled(true, _focusState);
            if (!vehicle.IsPlayerControlled) return false;
            _lastPosition = vehicle.transform.position;
            _lastYaw = vehicle.transform.eulerAngles.y;
            // G3D-07: Switch ActiveInputOwner cleanly from PlayerOnFoot -> VehicleDriver
            ActiveInputOwner = InputOwnerMode.VehicleDriver;
            _currentVehicle = vehicle;
            _currentVehicle.OnVehicleDisabled += HandleMountedVehicleDisabled;

            if (_playerRig.Controller != null)
            {
                _playerRig.Controller.enabled = false;
            }
            var visual = _playerRig.CharacterVisualRoot;
            var driver = _playerRig.AnimationDriver;
            if (driver) driver.SetDriving(true);
            if (visual)
            {
                // Keep the live skeleton outside the hidden on-foot holder.
                if (driver && driver.Animator && driver.Animator.transform != visual &&
                    driver.Animator.transform.IsChildOf(visual))
                {
                    _driverModel = driver.Animator.transform;
                    while (_driverModel.parent != visual)
                        _driverModel = _driverModel.parent;
                    _driverModel.SetParent(_playerRig.transform, false);
                }
                if (!driver || _driverModel) visual.gameObject.SetActive(false);
            }
            _playerRig.enabled = false;
            IgnoreDriverCollisions(vehicle);

            _cameraVel = Vector3.zero;
            MountCount++;
            _audioController?.PlayInteract();
            OnMountStateChanged?.Invoke(true, _currentVehicle);
            return true;
        }

        private void FixedUpdate()
        {
            // Equipment and doors can be added or re-enabled between physics steps.
            if (IsMounted && _playerRig) IgnoreDriverCollisions(_currentVehicle);
        }

        private void IgnoreDriverCollisions(RealisticVehicleController vehicle)
        {
            _playerRig.GetComponentsInChildren(false, _driverParts);
            vehicle.GetComponentsInChildren(false, _hullParts);
            foreach (var hull in _hullParts)
            {
                if (!hull.enabled) continue;
                foreach (var part in _driverParts)
                {
                    if (!part.enabled || part == hull || Physics.GetIgnoreCollision(hull, part)) continue;
                    Physics.IgnoreCollision(hull, part);
                    _mountPairs.Add((hull, part));
                }
            }
            _driverParts.Clear();
            _hullParts.Clear();
        }

        public void DismountCurrentVehicle()
        {
            if (ActiveInputOwner != InputOwnerMode.VehicleDriver) return;
            var prevVehicle = _currentVehicle;
            if (prevVehicle)
            {
                _lastPosition = prevVehicle.transform.position;
                _lastYaw = prevVehicle.transform.eulerAngles.y;
                prevVehicle.OnVehicleDisabled -= HandleMountedVehicleDisabled;
                prevVehicle.SetPlayerControlled(false);
            }
            if (_traffic && _trafficRoot) _traffic.Release(_trafficRoot);
            _trafficRoot = null;
            _currentVehicle = null;
            ActiveInputOwner = InputOwnerMode.PlayerOnFoot;

            if (!gameObject.scene.isLoaded)
            {
                _mountPairs.Clear();
                _driverModel = null;
                return;
            }

            foreach (var pair in _mountPairs)
                if (pair.Hull && pair.Driver && pair.Hull.enabled && pair.Driver.enabled &&
                    pair.Hull.gameObject.activeInHierarchy && pair.Driver.gameObject.activeInHierarchy)
                    Physics.IgnoreCollision(pair.Hull, pair.Driver, false);
            _mountPairs.Clear();
            if (_playerRig)
            {
                var rotation = Quaternion.Euler(0f, _lastYaw, 0f);
                _playerRig.transform.SetPositionAndRotation(FindSafeDismountPosition(_lastPosition, rotation), rotation);
                if (_playerRig.AnimationDriver) _playerRig.AnimationDriver.SetDriving(false);
                var visual = _playerRig.CharacterVisualRoot;
                if (visual)
                {
                    visual.gameObject.SetActive(true);
                    visual.localRotation = Quaternion.identity;
                    if (_driverModel) _driverModel.SetParent(visual, false);
                }
                if (_playerRig.Controller != null)
                {
                    _playerRig.Controller.enabled = true;
                }
                _playerRig.enabled = true;
                _playerRig.SetCameraAngles(_lastYaw, 14f);
            }

            _driverModel = null;
            DismountCount++;
            if (_audioController) _audioController.PlayInteract();
            OnMountStateChanged?.Invoke(false, prevVehicle);
        }

        private void HandleMountedVehicleDisabled(RealisticVehicleController vehicle, VehicleState newState)
        {
            if (vehicle == _currentVehicle)
            {
                DismountCurrentVehicle();
            }
        }

        private void RejectMount(RealisticVehicleController vehicle, string errorCode, string reason)
        {
            LastMountRejected = true;
            LastRejectionCode = errorCode;
            LastRejectionReason = reason;
            RejectionCount++;
            _audioController?.PlayUiToggle();
            OnMountRejected?.Invoke(vehicle, errorCode, reason);
        }

        private void OnDisable() => DismountCurrentVehicle();

        private Vector3 FindSafeDismountPosition(Vector3 position, Quaternion rotation)
        {
            Vector3[] candidateOffsets =
            {
                -(rotation * Vector3.right) * 2.3f,
                (rotation * Vector3.right) * 2.3f,
                -(rotation * Vector3.forward) * 3.4f,
                (rotation * Vector3.forward) * 3.4f
            };

            foreach (var offset in candidateOffsets)
            {
                Vector3 candidate = position + offset;
                candidate.y = SampleGroundY(candidate) + 0.05f;
                if (!Physics.CheckCapsule(
                        candidate + Vector3.up * 0.45f,
                        candidate + Vector3.up * 1.45f,
                        0.32f,
                        Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore))
                {
                    return candidate;
                }
            }

            Vector3 fallback = position - (rotation * Vector3.right) * 2.5f;
            fallback.y = SampleGroundY(fallback) + 0.1f;
            return fallback;
        }

        private static float SampleGroundY(Vector3 pos)
        {
            if (Physics.Raycast(pos + Vector3.up * 2.5f, Vector3.down, out var hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                return hit.point.y;
            }
            return 0f;
        }

        private void UpdateVehicleChaseCamera(float dt)
        {
            // G3D-06: Smooth chase camera with SphereCast obstacle avoidance & finite checks
            Vector3 pivot = _currentVehicle.transform.position + Vector3.up * chaseLookHeight;
            Vector3 forward = _currentVehicle.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
            forward.Normalize();

            Vector3 desiredPos = pivot - forward * chaseDistance + Vector3.up * (chaseHeight - chaseLookHeight);
            Vector3 toCam = desiredPos - pivot;
            float dist = toCam.magnitude;
            Vector3 resolvedPos = desiredPos;

            if (dist > 0.01f)
            {
                Vector3 dir = toCam / dist;
                var hits = Physics.SphereCastAll(pivot, cameraCollisionRadius, dir, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                float nearest = dist;
                foreach (var hit in hits)
                {
                    if (hit.collider == null || hit.collider.transform.IsChildOf(_currentVehicle.transform)) continue;
                    if (_playerRig != null && hit.collider.transform.IsChildOf(_playerRig.transform)) continue;
                    if (hit.distance < nearest) nearest = hit.distance;
                }

                if (nearest < dist - 0.05f)
                {
                    resolvedPos = pivot + dir * Mathf.Max(1.4f, nearest - 0.15f);
                }
            }

            resolvedPos = SanitizeVector3(resolvedPos);
            if (dt > 0f)
            {
                _followCamera.transform.position = Vector3.SmoothDamp(
                    _followCamera.transform.position, resolvedPos, ref _cameraVel, chaseSmoothTime);
            }
            else
            {
                _followCamera.transform.position = resolvedPos;
            }

            _followCamera.transform.LookAt(pivot + forward * 4.5f, Vector3.up);
        }

        private static Vector3 SanitizeVector3(Vector3 v)
        {
            if (float.IsNaN(v.x) || float.IsInfinity(v.x)) v.x = 0f;
            if (float.IsNaN(v.y) || float.IsInfinity(v.y)) v.y = 0f;
            if (float.IsNaN(v.z) || float.IsInfinity(v.z)) v.z = 0f;
            return v;
        }
    }
}
