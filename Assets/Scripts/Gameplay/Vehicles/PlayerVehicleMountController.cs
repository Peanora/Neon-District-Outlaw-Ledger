using System;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.Gameplay.Contracts;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonDistrict.Gameplay.Vehicles
{
    public enum InputOwnerMode
    {
        PlayerOnFoot = 0,
        VehicleDriver = 1
    }

    public class PlayerVehicleMountController : MonoBehaviour
    {
        [Header("Mount Settings")]
        [SerializeField] private float mountRange = 4.8f;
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
        private ContractWorldOrchestrator _contractOrchestrator;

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
            if (_currentVehicle != null)
            {
                _currentVehicle.OnVehicleDisabled -= HandleMountedVehicleDisabled;
                _currentVehicle.SetPlayerControlled(false);
            }

            _playerRig = playerRig;
            _registry = registry;
            _spawner = spawner;
            _focusState = focusState;
            _audioController = audioController;
            _followCamera = followCamera != null
                ? followCamera
                : (_playerRig != null && _playerRig.FollowCamera != null ? _playerRig.FollowCamera : Camera.main);
            _contractOrchestrator = null;

            ActiveInputOwner = InputOwnerMode.PlayerOnFoot;
            _currentVehicle = null;
            _cooldownTimer = 0f;
            LastMountRejected = false;
            LastRejectionCode = string.Empty;
            LastRejectionReason = string.Empty;
        }

        private void Update()
        {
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
                else if (_playerRig != null && !HasHigherPriorityOnFootInteractable())
                {
                    var nearest = FindNearestVehicle(_playerRig.transform.position, mountRange);
                    if (nearest != null && TryConsumeInteractKeyThisFrame())
                    {
                        TryMountVehicle(nearest);
                        _cooldownTimer = toggleCooldown;
                    }
                }
            }
        }

        public bool HasHigherPriorityOnFootInteractable()
        {
            if (_playerRig == null) return false;

            Vector3 playerPos = _playerRig.transform.position;

            // Priority 1 (on foot): Active contract world objective within interact radius
            if (_contractOrchestrator == null)
            {
                _contractOrchestrator = FindFirstObjectByType<ContractWorldOrchestrator>();
            }
            if (_contractOrchestrator != null &&
                _contractOrchestrator.isActiveAndEnabled &&
                _contractOrchestrator.HasActiveWorldContract &&
                _contractOrchestrator.CurrentObjective != null)
            {
                float objDist = Vector3.Distance(playerPos, _contractOrchestrator.CurrentObjective.WorldPosition);
                if (objDist <= _contractOrchestrator.CurrentObjective.InteractRadius)
                {
                    return true;
                }
            }

            // Priority 2 (on foot): World terminal trigger within interact radius (e.g. Safehouse garage terminals)
            var terminals = InteractableTerminalTrigger.AllActive;
            for (int i = 0; i < terminals.Count; i++)
            {
                var t = terminals[i];
                if (t == null || !t.isActiveAndEnabled) continue;
                if (t.IsPlayerInRange || Vector3.Distance(playerPos, t.transform.position) <= t.InteractRadius)
                {
                    return true;
                }
            }

            return false;
        }

        private void LateUpdate()
        {
            if (!IsMounted || _currentVehicle == null || _followCamera == null)
            {
                return;
            }

            // Keep hidden player transform aligned with vehicle so minimap / triggers track player position
            if (_playerRig != null)
            {
                _playerRig.transform.position = _currentVehicle.transform.position;
            }

            UpdateVehicleChaseCamera(Time.deltaTime);
        }

        public bool TryMountNearestVehicle()
        {
            if (_playerRig == null || IsMounted) return false;

            var nearest = FindNearestVehicle(_playerRig.transform.position, mountRange);
            if (nearest == null)
            {
                return false;
            }

            return TryMountVehicle(nearest);
        }

        public bool TryMountVehicle(RealisticVehicleController vehicle)
        {
            if (vehicle == null || _playerRig == null) return false;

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

            // G3D-07: Switch ActiveInputOwner cleanly from PlayerOnFoot -> VehicleDriver
            ActiveInputOwner = InputOwnerMode.VehicleDriver;
            _currentVehicle = vehicle;
            _currentVehicle.OnVehicleDisabled += HandleMountedVehicleDisabled;

            if (_playerRig.Controller != null)
            {
                _playerRig.Controller.enabled = false;
            }
            if (_playerRig.CharacterVisualRoot != null)
            {
                _playerRig.CharacterVisualRoot.gameObject.SetActive(false);
            }
            _playerRig.enabled = false;

            _currentVehicle.SetPlayerControlled(true);
            _cameraVel = Vector3.zero;
            MountCount++;
            _audioController?.PlayInteract();
            OnMountStateChanged?.Invoke(true, _currentVehicle);
            return true;
        }

        public void DismountCurrentVehicle()
        {
            if (_currentVehicle == null) return;

            var prevVehicle = _currentVehicle;
            prevVehicle.OnVehicleDisabled -= HandleMountedVehicleDisabled;
            prevVehicle.SetPlayerControlled(false);
            _currentVehicle = null;

            ActiveInputOwner = InputOwnerMode.PlayerOnFoot;

            if (_playerRig != null)
            {
                Vector3 exitPos = FindSafeDismountPosition(prevVehicle.transform);
                _playerRig.transform.position = exitPos;
                _playerRig.transform.rotation = Quaternion.Euler(0f, prevVehicle.transform.eulerAngles.y, 0f);

                if (_playerRig.CharacterVisualRoot != null)
                {
                    _playerRig.CharacterVisualRoot.gameObject.SetActive(true);
                }
                if (_playerRig.Controller != null)
                {
                    _playerRig.Controller.enabled = true;
                }
                _playerRig.enabled = true;
                _playerRig.SetCameraAngles(prevVehicle.transform.eulerAngles.y, 14f);
            }

            DismountCount++;
            _audioController?.PlayInteract();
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

        private RealisticVehicleController FindNearestVehicle(Vector3 playerPos, float maxDist)
        {
            RealisticVehicleController best = null;
            float bestSqr = maxDist * maxDist;

            if (_spawner != null)
            {
                foreach (var v in _spawner.GetAllSpawnedVehicles())
                {
                    if (v == null || !v.gameObject.activeInHierarchy) continue;
                    float sqr = (v.transform.position - playerPos).sqrMagnitude;
                    if (sqr <= bestSqr)
                    {
                        bestSqr = sqr;
                        best = v;
                    }
                }
            }
            else
            {
                var all = FindObjectsByType<RealisticVehicleController>(FindObjectsSortMode.None);
                foreach (var v in all)
                {
                    if (v == null || !v.gameObject.activeInHierarchy) continue;
                    float sqr = (v.transform.position - playerPos).sqrMagnitude;
                    if (sqr <= bestSqr)
                    {
                        bestSqr = sqr;
                        best = v;
                    }
                }
            }

            return best;
        }

        private Vector3 FindSafeDismountPosition(Transform vehicleTransform)
        {
            Vector3[] candidateOffsets =
            {
                -vehicleTransform.right * 2.3f,
                vehicleTransform.right * 2.3f,
                -vehicleTransform.forward * 3.4f,
                vehicleTransform.forward * 3.4f
            };

            foreach (var offset in candidateOffsets)
            {
                Vector3 candidate = vehicleTransform.position + offset;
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

            Vector3 fallback = vehicleTransform.position - vehicleTransform.right * 2.5f;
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
