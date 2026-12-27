using System;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonDistrict.Gameplay.Player
{
    [RequireComponent(typeof(CharacterController))]
    public class ThirdPersonPlayerRig : MonoBehaviour
    {
        [Header("Movement")]
        [SerializeField] private float walkSpeed = 4.6f;
        [SerializeField] private float sprintSpeed = 7.8f;
        [SerializeField] private float crouchSpeed = 2.4f;
        [SerializeField] private float jumpVelocity = 5.4f;
        [SerializeField] private float gravity = -18.5f;
        [SerializeField] private float turnSmoothSpeed = 12f;

        [Header("Crouch")]
        [SerializeField] private float standingHeight = 1.80f;
        [SerializeField] private float crouchedHeight = 1.15f;
        [SerializeField] private float controllerRadius = 0.34f;

        [Header("Camera")]
        [SerializeField] private float mouseSensitivity = 0.16f;
        [SerializeField] private float minPitch = -35f;
        [SerializeField] private float maxPitch = 65f;
        [SerializeField] private float defaultCameraDistance = 4.2f;
        [SerializeField] private float aimCameraDistance = 2.25f;
        [SerializeField] private float cameraCollisionRadius = 0.26f;
        [SerializeField] private float cameraSmoothTime = 0.06f;

        private CharacterController _controller;
        private Camera _followCamera;
        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private Transform _visualRoot;
        public HumanoidRuntimeAnimationDriver AnimationDriver { get; private set; }

        // Input latches (sampled in Update, consumed in FixedUpdate per G3D-13)
        private Vector2 _moveInput;
        private bool _sprintHeld;
        private bool _aimHeld;
        private bool _jumpQueued;
        private bool _crouchToggleQueued;

        // Simulation state
        private Vector3 _velocity;
        private float _yaw;
        private float _pitch = 14f;
        private float _footstepDistance;
        private float _stridePhase;
        internal float LegSwing => Mathf.Clamp01(CurrentSpeed / Mathf.Max(.1f, walkSpeed)) * Mathf.Sin(_stridePhase) * 26f;
        private Vector3 _cameraVel;
        private float _currentCamDist;

        public event Action OnInteractPressed;

        public CharacterController Controller => _controller;
        public Camera FollowCamera => _followCamera;
        public Transform CharacterVisualRoot => _visualRoot;
        public bool IsGrounded { get; private set; }
        public bool IsCrouching { get; private set; }
        public bool IsSprinting { get; private set; }
        public bool IsAiming => _aimHeld;
        public float CurrentSpeed { get; private set; }
        public bool CameraCollisionPulledIn { get; private set; }
        public float CurrentCameraDistance => _currentCamDist;
        public float FeetWorldY => _controller != null ? transform.position.y + _controller.center.y - _controller.height * 0.5f : transform.position.y;
        public float GroundWorldY { get; private set; }
        public int InteractCount { get; private set; }

        public bool SetDriving(bool driving) => AnimationDriver && AnimationDriver.SetDriving(driving);

        internal void ResetFootMotion()
        {
            ClearFootInput();
            _velocity = _cameraVel = Vector3.zero;
            _footstepDistance = 0f;
            _stridePhase = 0f;
        }

        private bool CanControlOnFoot =>
            (!AnimationDriver || !AnimationDriver.IsDriving) &&
            (_focusState == null || _focusState.IsGameplayInputEnabled);

        public void Initialize(
            RealisticAssetCatalog catalog,
            Camera followCamera,
            RuntimeFocusState focusState,
            UrbanAudioController audioController)
        {
            _controller = GetComponent<CharacterController>();
            _controller.height = standingHeight;
            _controller.radius = controllerRadius;
            _controller.center = new Vector3(0f, standingHeight * 0.5f, 0f);
            _controller.stepOffset = 0.35f;
            _controller.slopeLimit = 45f;
            _controller.minMoveDistance = 0.0001f;

            _followCamera = followCamera != null ? followCamera : Camera.main;
            _focusState = focusState;
            _audioController = audioController;
            _currentCamDist = defaultCameraDistance;
            _yaw = transform.eulerAngles.y;

            if (_followCamera != null)
            {
                _followCamera.nearClipPlane = 0.15f;
                _followCamera.farClipPlane = 450f;
            }

            SetupVisualAndAnimations(catalog);
            SampleGroundHeight();
            SnapCameraImmediate();
        }

        private void SetupVisualAndAnimations(RealisticAssetCatalog catalog)
        {
            var existingVisual = transform.Find("CharacterVisual");
            if (existingVisual != null)
            {
                _visualRoot = existingVisual;
                SetupDriver(catalog);
                return;
            }

            var visualHolder = new GameObject("CharacterVisual");
            visualHolder.transform.SetParent(transform, false);
            visualHolder.transform.localPosition = Vector3.zero;
            visualHolder.transform.localRotation = Quaternion.identity;
            _visualRoot = visualHolder.transform;

            if (catalog != null && catalog.playerCharacterPrefab != null)
            {
                var model = Instantiate(catalog.playerCharacterPrefab, _visualRoot);
                model.name = "SwatOperator_Model";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;

                // G3D-01: Calibrate upright scale (~1.78m) and seat feet cleanly on local y = 0
                var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model);
                if (bounds.size.y > 0.01f)
                {
                    float scale = Mathf.Clamp(1.78f / bounds.size.y, 0.01f, 10f);
                    model.transform.localScale *= scale;
                    bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model);
                    float yOffset = transform.position.y - bounds.min.y;
                    if (!float.IsNaN(yOffset) && !float.IsInfinity(yOffset))
                    {
                        model.transform.position += new Vector3(0f, yOffset, 0f);
                    }
                }

                SetupDriver(catalog);
            }
        }

        private void SetupDriver(RealisticAssetCatalog catalog)
        {
            // Both scene and instantiated models follow the vehicle while mounted.
            // Only the root CharacterController should participate in collisions.
            foreach (var collider in _visualRoot.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            AnimationDriver = GetComponent<HumanoidRuntimeAnimationDriver>() ??
                gameObject.AddComponent<HumanoidRuntimeAnimationDriver>();
            var animator = HumanoidRuntimeAnimationDriver.ConfigureModel(_visualRoot.gameObject, catalog);
            var stance = _visualRoot.GetComponent<HumanoidStanceCorrection>();
            if (animator.isHuman && !stance)
            {
                stance = _visualRoot.gameObject.AddComponent<HumanoidStanceCorrection>();
                stance.Bind(this, animator);
            }
            AnimationDriver.Initialize(_visualRoot, catalog);
            if (stance) stance.CorrectPose();
        }

        private void ClearFootInput()
        {
            _moveInput = Vector2.zero;
            _sprintHeld = _aimHeld = _jumpQueued = _crouchToggleQueued = false;
            IsSprinting = false;
            CurrentSpeed = 0f;
        }

        private void OnDisable() => ResetFootMotion();

        private void Update()
        {
            if (!CanControlOnFoot)
            {
                ClearFootInput();
                return;
            }

            var kb = Keyboard.current;
            if (kb != null)
            {
                float x = 0f;
                float y = 0f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) x += 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) x -= 1f;
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) y += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) y -= 1f;
                _moveInput = Vector2.ClampMagnitude(new Vector2(x, y), 1f);

                _sprintHeld = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                if (kb.spaceKey.wasPressedThisFrame) _jumpQueued = true;
                if (kb.cKey.wasPressedThisFrame || kb.leftCtrlKey.wasPressedThisFrame) _crouchToggleQueued = true;

                if (kb.eKey.wasPressedThisFrame)
                {
                    InteractCount++;
                    _audioController?.PlayInteract();
                    OnInteractPressed?.Invoke();
                    if (!isActiveAndEnabled || !CanControlOnFoot) return;
                }
            }
            else
            {
                _moveInput = Vector2.zero;
                _sprintHeld = false;
            }

            var mouse = Mouse.current;
            if (mouse != null)
            {
                _aimHeld = mouse.rightButton.isPressed;
                Vector2 delta = mouse.delta.ReadValue();
                if (!float.IsNaN(delta.x) && !float.IsNaN(delta.y))
                {
                    _yaw = (_yaw + delta.x * mouseSensitivity) % 360f;
                    _pitch = Mathf.Clamp(_pitch - delta.y * mouseSensitivity, minPitch, maxPitch);
                }
            }
            else
            {
                _aimHeld = false;
            }
        }

        private void FixedUpdate()
        {
            if (_controller == null || !_controller.enabled) return;
            if (!CanControlOnFoot) return;

            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;

            if (_crouchToggleQueued)
            {
                _crouchToggleQueued = false;
                TrySetCrouch(!IsCrouching);
            }

            SampleGroundHeight();
            bool groundedNow = _controller.isGrounded || (FeetWorldY - GroundWorldY <= 0.14f && _velocity.y <= 0.1f);
            IsGrounded = groundedNow;

            if (IsGrounded && _velocity.y < 0f)
            {
                _velocity.y = -2.2f;
            }

            if (_jumpQueued && IsGrounded)
            {
                if (IsCrouching) TrySetCrouch(false);
                _velocity.y = jumpVelocity;
                IsGrounded = false;
            }
            _jumpQueued = false;

            Quaternion yawRot = Quaternion.Euler(0f, _yaw, 0f);
            Vector3 desiredDir = yawRot * new Vector3(_moveInput.x, 0f, _moveInput.y);
            desiredDir.y = 0f;
            if (desiredDir.sqrMagnitude > 1f) desiredDir.Normalize();

            IsSprinting = _sprintHeld && !IsCrouching && !_aimHeld && desiredDir.sqrMagnitude > 0.01f;
            float targetSpeed = IsCrouching ? crouchSpeed : (IsSprinting ? sprintSpeed : walkSpeed);
            Vector3 horizontalMove = desiredDir * targetSpeed;

            _velocity.y += gravity * dt;
            Vector3 frameMove = SanitizeVector3((horizontalMove + new Vector3(0f, _velocity.y, 0f)) * dt);

            Vector3 prevPos = transform.position;
            _controller.Move(frameMove);

            Vector3 actualHorizontal = transform.position - prevPos;
            actualHorizontal.y = 0f;
            float movedDist = actualHorizontal.magnitude;
            CurrentSpeed = movedDist / dt;

            if (_visualRoot != null)
            {
                Vector3 faceDir = _aimHeld ? (yawRot * Vector3.forward) : desiredDir;
                if (faceDir.sqrMagnitude > 0.001f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(faceDir.normalized, Vector3.up);
                    _visualRoot.rotation = Quaternion.Slerp(_visualRoot.rotation, targetRot, 1f - Mathf.Exp(-turnSmoothSpeed * dt));
                }
            }

            if (IsGrounded && movedDist > 0.001f)
            {
                _footstepDistance += movedDist;
                float stride = IsSprinting ? 2.05f : (IsCrouching ? 1.25f : 1.55f);
                _stridePhase = Mathf.Repeat(_stridePhase + Mathf.PI * movedDist / stride, 2f * Mathf.PI);
                if (_footstepDistance >= stride)
                {
                    _footstepDistance = 0f;
                    _audioController?.PlayFootstep();
                }
            }

            UpdateLocomotion();
            SampleGroundHeight();
        }

        private void LateUpdate()
        {
            if (_followCamera == null || !CanControlOnFoot) return;
            UpdateFollowCamera(Time.deltaTime, immediate: false);
        }

        public void SetCameraAngles(float yawDegrees, float pitchDegrees)
        {
            _yaw = yawDegrees;
            _pitch = Mathf.Clamp(pitchDegrees, minPitch, maxPitch);
            SnapCameraImmediate();
        }

        public void SnapCameraImmediate()
        {
            if (_followCamera == null) return;
            UpdateFollowCamera(0.016f, immediate: true);
        }

        private void UpdateFollowCamera(float dt, bool immediate)
        {
            float pivotHeight = IsCrouching ? 1.05f : 1.55f;
            Vector3 pivot = transform.position + Vector3.up * pivotHeight;
            Quaternion camRot = Quaternion.Euler(_pitch, _yaw, 0f);

            float rightOffset = _aimHeld ? 0.65f : 0.42f;
            float desiredDist = _aimHeld ? aimCameraDistance : defaultCameraDistance;
            Vector3 desiredPos = pivot + camRot * new Vector3(rightOffset, 0.15f, -desiredDist);

            Vector3 toCam = desiredPos - pivot;
            float dist = toCam.magnitude;
            Vector3 resolvedPos = desiredPos;
            CameraCollisionPulledIn = false;

            if (dist > 0.01f)
            {
                Vector3 dir = toCam / dist;
                var hits = Physics.SphereCastAll(pivot, cameraCollisionRadius, dir, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                float nearest = dist;
                foreach (var hit in hits)
                {
                    if (hit.collider == null || hit.collider.transform.IsChildOf(transform) || hit.collider == _controller)
                    {
                        continue;
                    }
                    if (hit.distance < nearest)
                    {
                        nearest = hit.distance;
                    }
                }

                if (nearest < dist - 0.02f)
                {
                    float clampedDist = Mathf.Max(0.45f, nearest - 0.12f);
                    resolvedPos = pivot + dir * clampedDist;
                    CameraCollisionPulledIn = true;
                }
            }

            resolvedPos = SanitizeVector3(resolvedPos);
            if (immediate || CameraCollisionPulledIn || dt <= 0f)
            {
                _followCamera.transform.position = resolvedPos;
                _cameraVel = Vector3.zero;
            }
            else
            {
                _followCamera.transform.position = Vector3.SmoothDamp(
                    _followCamera.transform.position, resolvedPos, ref _cameraVel, cameraSmoothTime);
            }

            Vector3 lookTarget = pivot + camRot * new Vector3(rightOffset * 0.5f, 0f, 12f);
            // Position already damps the orbit. A second time filter delays mouse input at high frame rates.
            _followCamera.transform.rotation = Quaternion.LookRotation(lookTarget - _followCamera.transform.position, Vector3.up);
            _currentCamDist = Vector3.Distance(pivot, _followCamera.transform.position);
        }

        private void TrySetCrouch(bool crouch)
        {
            if (crouch == IsCrouching) return;

            if (!crouch)
            {
                // Check overhead clearance before standing up
                Vector3 checkStart = transform.position + Vector3.up * crouchedHeight;
                float needed = standingHeight - crouchedHeight;
                if (Physics.SphereCast(checkStart, controllerRadius * 0.85f, Vector3.up, out var hit, needed, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider != null && !hit.collider.transform.IsChildOf(transform))
                    {
                        return;
                    }
                }
            }

            IsCrouching = crouch;
            float targetH = IsCrouching ? crouchedHeight : standingHeight;
            _controller.height = targetH;
            _controller.center = new Vector3(0f, targetH * 0.5f, 0f);
        }

        private void SampleGroundHeight()
        {
            Vector3 origin = transform.position + Vector3.up * 0.6f;
            if (Physics.Raycast(origin, Vector3.down, out var hit, 4.0f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                GroundWorldY = hit.point.y;
            }
            else
            {
                GroundWorldY = 0f;
            }
        }

        private void UpdateLocomotion()
        {
            if (!AnimationDriver || AnimationDriver.IsDriving) return;
            string action = !IsGrounded ? "Jump" :
                IsCrouching ? (CurrentSpeed > 0.2f ? "CrouchWalk" : "CrouchIdle") :
                CurrentSpeed > 5.5f ? "Run" :
                CurrentSpeed > 0.25f ? "Walk" :
                _aimHeld ? "RifleAimIdle" : "Idle";
            AnimationDriver.SetLocomotion(action);
        }

        private static Vector3 SanitizeVector3(Vector3 v)
        {
            if (float.IsNaN(v.x) || float.IsInfinity(v.x)) v.x = 0f;
            if (float.IsNaN(v.y) || float.IsInfinity(v.y)) v.y = 0f;
            if (float.IsNaN(v.z) || float.IsInfinity(v.z)) v.z = 0f;
            return v;
        }
    }

    // Run immediately after HumanoidRuntimeAnimationDriver's manual graph evaluation.
    [DefaultExecutionOrder(210)]
    internal sealed class HumanoidStanceCorrection : MonoBehaviour
    {
        private ThirdPersonPlayerRig _rig;
        private Transform _hips;
        private readonly Transform[] _legs = new Transform[6];
        private readonly Quaternion[] _rest = new Quaternion[6];

        internal void Bind(ThirdPersonPlayerRig rig, Animator animator)
        {
            _rig = rig;
            _hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            // Upper legs, lower legs and feet are consecutive left/right pairs.
            for (int i = 0; i < _legs.Length; i++)
            {
                _legs[i] = animator.GetBoneTransform((HumanBodyBones)((int)HumanBodyBones.LeftUpperLeg + i));
                _rest[i] = Quaternion.Inverse(transform.rotation) * _legs[i].rotation;
            }
        }

        private void Update() => CorrectPose();

        internal void CorrectPose()
        {
            // Muscle-only clips without root translation can fold the knees above
            // the pelvis. Leave authored poses and the seated driver untouched.
            if (!_rig || !_rig.isActiveAndEnabled || !_hips || !_rig.AnimationDriver ||
                _rig.AnimationDriver.IsDriving || _hips.position.y > _rig.FeetWorldY + .2f) return;

            float bend = _rig.IsCrouching ? 46f : 0f;
            float swing = _rig.LegSwing;
            for (int i = 0; i < _legs.Length; i++)
            {
                float stride = i % 2 == 0 ? swing : -swing;
                float angle = i < 2 ? stride - bend : i < 4 ? Mathf.Max(0f, stride) + bend : 0f;
                _legs[i].rotation = transform.rotation * Quaternion.Euler(angle, 0f, 0f) * _rest[i];
            }
            float ankle = Mathf.Min(_legs[4].position.y, _legs[5].position.y);
            _hips.position += Vector3.up * (_rig.FeetWorldY + .09f - ankle);
        }
    }
}
