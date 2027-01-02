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

        private static int _lastInteractConsumedFrame = -1;

        private RealisticVehicleController _currentVehicle;
        private Vector3 _cameraVel;
        private float _cooldownTimer;

        public event Action<bool, RealisticVehicleController> OnMountStateChanged;
        public event Action<RealisticVehicleController, string, string> OnMountRejected;
        public event Action<string, string, RealisticVehicleController> OnVehicleSignatureChanged;

        public InputOwnerMode ActiveInputOwner { get; private set; } = InputOwnerMode.PlayerOnFoot;
        public bool IsMounted => TryGetDrivenVehicle(out _);
        public RealisticVehicleController CurrentVehicle => TryGetDrivenVehicle(out var vehicle) ? vehicle : null;
        public string CurrentVehicleSignatureId =>
            TryGetDrivenVehicle(out var vehicle) ? vehicle.VehicleSignatureId : string.Empty;
        public string LastMountedVehicleSignatureId { get; private set; } = string.Empty;
        public Vector3 CurrentVelocity =>
            TryGetDrivenVehicle(out var vehicle) ? vehicle.CurrentVelocity : Vector3.zero;
        public bool IsDashboardVisible => IsMounted;
        public VehicleDashboardState CurrentDashboard =>
            TryGetDrivenVehicle(out var vehicle) ? vehicle.GetDashboardState() : default;

        public bool TryGetDrivenVehicle(out RealisticVehicleController vehicle)
        {
            vehicle = null;
            if (ActiveInputOwner != InputOwnerMode.VehicleDriver || !_currentVehicle ||
                !_currentVehicle.isActiveAndEnabled || !_currentVehicle.IsPlayerControlled ||
                !_currentVehicle.CanBeDriven) return false;
            vehicle = _currentVehicle;
            return true;
        }

        public bool TryGetEntryTarget(out RealisticVehicleController vehicle)
        {
            vehicle = null;
            if (!CanInteractOnFoot()) return false;
            vehicle = FindNearestVehicle(out _);
            return vehicle != null;
        }

        private bool CanInteractOnFoot() =>
            isActiveAndEnabled && ActiveInputOwner == InputOwnerMode.PlayerOnFoot &&
            _playerRig && _playerRig.isActiveAndEnabled && _cooldownTimer <= 0f &&
            (_focusState == null || _focusState.IsGameplayInputEnabled) &&
            !WasInteractConsumedThisFrame && !HasHigherPriorityOnFootInteractable();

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

            ActiveInputOwner = InputOwnerMode.PlayerOnFoot;
            _currentVehicle = null;
            _cooldownTimer = 0f;
            LastMountedVehicleSignatureId = string.Empty;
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

            var kb = Keyboard.current;
            if (kb == null || !kb.eKey.wasPressedThisFrame || _cooldownTimer > 0f ||
                (_focusState != null && !_focusState.IsGameplayInputEnabled)) return;

            // Real InputSystem interact key (E) with single-frame priority arbitration (RULE-51)
            if (IsMounted)
            {
                if (TryConsumeInteractKeyThisFrame()) DismountCurrentVehicle();
                return;
            }
            if (!CanInteractOnFoot()) return;
            // Keep the rejection feedback when only damaged or impounded cars are nearby.
            var nearest = FindNearestVehicle(out var blocked) ?? blocked;
            if (nearest && TryConsumeInteractKeyThisFrame() && !TryMountVehicle(nearest))
                _cooldownTimer = toggleCooldown;
        }

        public bool HasHigherPriorityOnFootInteractable()
        {
            if (_playerRig == null) return false;

            Vector3 playerPos = _playerRig.transform.position;

            // Priority 1 (on foot): Active contract world objective within interact radius
            if (ContractWorldOrchestrator.HasActiveObjectiveInRange(playerPos)) return true;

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
            if (!TryGetDrivenVehicle(out var vehicle))
            {
                if (ActiveInputOwner == InputOwnerMode.VehicleDriver) DismountCurrentVehicle();
                return;
            }

            // Keep hidden player transform aligned with vehicle so minimap / triggers track player position
            if (_playerRig != null)
            {
                _playerRig.transform.position = vehicle.transform.position;
            }

            if (_followCamera && Time.deltaTime > 0f) UpdateVehicleChaseCamera(vehicle.transform, Time.deltaTime);
        }

        public bool TryMountNearestVehicle()
        {
            if (!CanInteractOnFoot()) return false;
            var nearest = FindNearestVehicle(out var blocked) ?? blocked;
            return TryMountVehicle(nearest);
        }

        public bool TryMountVehicle(RealisticVehicleController vehicle)
        {
            if (!vehicle || !vehicle.isActiveAndEnabled || vehicle.IsPlayerControlled ||
                !_playerRig || !_playerRig.isActiveAndEnabled || ActiveInputOwner != InputOwnerMode.PlayerOnFoot)
                return false;

            LastMountRejected = false;
            LastRejectionCode = string.Empty;
            LastRejectionReason = string.Empty;

            vehicle.SyncFromRegistry();

            VehicleState state = vehicle.CurrentState;

            if (state == VehicleState.PoliceImpounded)
            {
                RejectMount(vehicle, VehicleErrors.VehicleNotDrivable, "车辆已被警方扣押，缴纳罚金赎回前无法驾驶。");
                return false;
            }

            if (state == VehicleState.DamagedNeedsRepair || vehicle.Durability <= 0)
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

            vehicle.SetPlayerControlled(true);
            if (!vehicle.IsPlayerControlled)
            {
                RejectMount(vehicle, VehicleErrors.VehicleNotDrivable, "当前车辆暂时无法驾驶。");
                return false;
            }

            ActiveInputOwner = InputOwnerMode.VehicleDriver;
            _currentVehicle = vehicle;
            vehicle.ControlReleased += DismountCurrentVehicle;

            if (_playerRig.Controller != null)
            {
                _playerRig.Controller.enabled = false;
            }
            if (_playerRig.CharacterVisualRoot != null)
            {
                _playerRig.CharacterVisualRoot.gameObject.SetActive(false);
            }
            _playerRig.enabled = false;

            _playerRig.transform.position = vehicle.transform.position;
            _cameraVel = Vector3.zero;
            _cooldownTimer = toggleCooldown;
            MountCount++;
            string previousSig = LastMountedVehicleSignatureId;
            string currentSig = vehicle.VehicleSignatureId;
            LastMountedVehicleSignatureId = currentSig;
            _audioController?.PlayInteract();
            OnMountStateChanged?.Invoke(true, _currentVehicle);
            OnVehicleSignatureChanged?.Invoke(previousSig, currentSig, _currentVehicle);
            return true;
        }

        public void DismountCurrentVehicle()
        {
            if (ActiveInputOwner != InputOwnerMode.VehicleDriver) return;

            var prevVehicle = _currentVehicle;
            if (prevVehicle)
            {
                prevVehicle.ControlReleased -= DismountCurrentVehicle;
                if (prevVehicle.IsPlayerControlled) prevVehicle.SetPlayerControlled(false);
            }
            _currentVehicle = null;
            ActiveInputOwner = InputOwnerMode.PlayerOnFoot;
            _cooldownTimer = toggleCooldown;

            if (_playerRig != null)
            {
                if (prevVehicle)
                {
                    _playerRig.transform.SetPositionAndRotation(FindSafeDismountPosition(prevVehicle.transform),
                        Quaternion.Euler(0f, prevVehicle.transform.eulerAngles.y, 0f));
                }

                if (_playerRig.CharacterVisualRoot != null)
                {
                    _playerRig.CharacterVisualRoot.gameObject.SetActive(true);
                }
                if (_playerRig.Controller != null)
                {
                    _playerRig.Controller.enabled = true;
                }
                _playerRig.enabled = true;
                var camera = _playerRig.FollowCamera;
                Vector3 chasePosition = camera ? camera.transform.position : Vector3.zero;
                _playerRig.SetCameraAngles(_playerRig.transform.eulerAngles.y, 14f);
                // Resume the rig's damped follow from the chase position on a normal exit.
                if (camera && !_playerRig.CameraCollisionPulledIn && Time.deltaTime > 0f &&
                    (chasePosition - camera.transform.position).sqrMagnitude < 25f)
                    camera.transform.position = chasePosition;
            }

            DismountCount++;
            _audioController?.PlayInteract();
            OnMountStateChanged?.Invoke(false, prevVehicle);
            OnVehicleSignatureChanged?.Invoke(
                prevVehicle != null ? prevVehicle.VehicleSignatureId : LastMountedVehicleSignatureId,
                string.Empty,
                prevVehicle);
        }

        private void OnDisable() => DismountCurrentVehicle();

        private void RejectMount(RealisticVehicleController vehicle, string errorCode, string reason)
        {
            LastMountRejected = true;
            LastRejectionCode = errorCode;
            LastRejectionReason = reason;
            RejectionCount++;
            _audioController?.PlayUiToggle();
            OnMountRejected?.Invoke(vehicle, errorCode, reason);
        }

        private RealisticVehicleController FindNearestVehicle(out RealisticVehicleController blocked)
        {
            Vector3 playerPos = _playerRig.transform.position;
            RealisticVehicleController best = null;
            blocked = null;
            float bestSqr = mountRange * mountRange;
            float blockedSqr = bestSqr;
            var vehicles = _spawner != null ? _spawner.GetAllSpawnedVehicles()
                : FindObjectsByType<RealisticVehicleController>(FindObjectsSortMode.None);
            foreach (var v in vehicles)
            {
                if (!v || !v.isActiveAndEnabled || v.IsPlayerControlled) continue;
                float sqr = (v.transform.position - playerPos).sqrMagnitude;
                if (sqr > bestSqr) continue;
                if (v.CanBeDriven)
                {
                    bestSqr = sqr;
                    best = v;
                }
                else if (sqr <= blockedSqr)
                {
                    blockedSqr = sqr;
                    blocked = v;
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

        private void UpdateVehicleChaseCamera(Transform vehicle, float dt)
        {
            // G3D-06: Smooth chase camera with SphereCast obstacle avoidance & finite checks
            Vector3 pivot = vehicle.position + Vector3.up * chaseLookHeight;
            Vector3 forward = vehicle.forward;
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
                    if (hit.collider == null || hit.collider.transform.IsChildOf(vehicle)) continue;
                    if (_playerRig != null && hit.collider.transform.IsChildOf(_playerRig.transform)) continue;
                    if (hit.distance < nearest) nearest = hit.distance;
                }

                if (nearest < dist - 0.05f)
                {
                    resolvedPos = pivot + dir * Mathf.Max(1.4f, nearest - 0.15f);
                }
            }

            var camera = _followCamera.transform;
            camera.position = Vector3.SmoothDamp(camera.position, SanitizeVector3(resolvedPos),
                ref _cameraVel, chaseSmoothTime, Mathf.Infinity, dt);
            Vector3 look = pivot + forward * 4.5f - camera.position;
            if (look.sqrMagnitude > 0.001f)
                camera.rotation = Quaternion.Slerp(camera.rotation, Quaternion.LookRotation(look), 1f - Mathf.Exp(-18f * dt));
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
