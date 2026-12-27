using System;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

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
        private Animator _animator;

        private PlayableGraph _playableGraph;
        private AnimationMixerPlayable _locomotionMixer;
        private bool _hasPlayableGraph;
        private int _clipCount;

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
                _animator = _visualRoot.GetComponentInChildren<Animator>();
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

                // Disable any internal colliders so they never fight CharacterController or camera SphereCast
                foreach (var col in model.GetComponentsInChildren<Collider>(true))
                {
                    col.enabled = false;
                }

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

                _animator = model.GetComponentInChildren<Animator>();
                if (_animator == null)
                {
                    _animator = model.AddComponent<Animator>();
                }
                _animator.applyRootMotion = false;
                if (_animator.avatar == null && catalog.locomotionAvatar != null)
                {
                    _animator.avatar = catalog.locomotionAvatar;
                }

                SetupPlayableGraph(catalog);
            }
        }

        private void SetupPlayableGraph(RealisticAssetCatalog catalog)
        {
            if (_animator == null || catalog == null) return;

            AnimationClip[] clips =
            {
                catalog.idleClip,
                catalog.walkClip ?? catalog.idleClip,
                catalog.runClip ?? catalog.walkClip ?? catalog.idleClip,
                catalog.jumpClip ?? catalog.inAirClip ?? catalog.idleClip,
                catalog.crouchIdleClip ?? catalog.idleClip,
                catalog.crouchWalkClip ?? catalog.crouchIdleClip ?? catalog.walkClip ?? catalog.idleClip
            };

            bool anyClip = false;
            foreach (var c in clips)
            {
                if (c != null)
                {
                    anyClip = true;
                    break;
                }
            }
            if (!anyClip) return;

            _playableGraph = PlayableGraph.Create("PlayerLocomotionGraph");
            _playableGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            _clipCount = clips.Length;
            _locomotionMixer = AnimationMixerPlayable.Create(_playableGraph, _clipCount);

            for (int i = 0; i < _clipCount; i++)
            {
                if (clips[i] == null) continue;
                var clipPlayable = AnimationClipPlayable.Create(_playableGraph, clips[i]);
                clipPlayable.SetApplyFootIK(true);
                _playableGraph.Connect(clipPlayable, 0, _locomotionMixer, i);
                _locomotionMixer.SetInputWeight(i, i == 0 ? 1f : 0f);
            }

            var output = AnimationPlayableOutput.Create(_playableGraph, "AnimatorOutput", _animator);
            output.SetSourcePlayable(_locomotionMixer);
            _playableGraph.Play();
            _hasPlayableGraph = true;
        }

        private void Update()
        {
            if (_focusState != null && !_focusState.IsGameplayInputEnabled)
            {
                _moveInput = Vector2.zero;
                _sprintHeld = false;
                _aimHeld = false;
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
            if (_focusState != null && !_focusState.IsGameplayInputEnabled) return;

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
                    _visualRoot.rotation = Quaternion.Slerp(_visualRoot.rotation, targetRot, Mathf.Clamp01(turnSmoothSpeed * dt));
                }
            }

            if (IsGrounded && movedDist > 0.001f)
            {
                _footstepDistance += movedDist;
                float stride = IsSprinting ? 2.05f : (IsCrouching ? 1.25f : 1.55f);
                if (_footstepDistance >= stride)
                {
                    _footstepDistance = 0f;
                    _audioController?.PlayFootstep();
                }
            }

            UpdateAnimationWeights(dt);
            SampleGroundHeight();
        }

        private void LateUpdate()
        {
            if (_followCamera == null) return;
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
            _followCamera.transform.LookAt(lookTarget, Vector3.up);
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

        private void UpdateAnimationWeights(float dt)
        {
            if (!_hasPlayableGraph || !_playableGraph.IsValid()) return;

            int activeIndex = 0; // Idle
            if (!IsGrounded)
            {
                activeIndex = 3; // Jump/InAir
            }
            else if (IsCrouching)
            {
                activeIndex = CurrentSpeed > 0.2f ? 5 : 4;
            }
            else if (CurrentSpeed > 5.5f)
            {
                activeIndex = 2; // Run
            }
            else if (CurrentSpeed > 0.25f)
            {
                activeIndex = 1; // Walk
            }

            float blendSpeed = 10f * dt;
            for (int i = 0; i < _clipCount; i++)
            {
                float current = _locomotionMixer.GetInputWeight(i);
                float target = i == activeIndex ? 1f : 0f;
                _locomotionMixer.SetInputWeight(i, Mathf.MoveTowards(current, target, blendSpeed));
            }
        }

        private static Vector3 SanitizeVector3(Vector3 v)
        {
            if (float.IsNaN(v.x) || float.IsInfinity(v.x)) v.x = 0f;
            if (float.IsNaN(v.y) || float.IsInfinity(v.y)) v.y = 0f;
            if (float.IsNaN(v.z) || float.IsInfinity(v.z)) v.z = 0f;
            return v;
        }

        private void OnDestroy()
        {
            if (_hasPlayableGraph && _playableGraph.IsValid())
            {
                _playableGraph.Destroy();
                _hasPlayableGraph = false;
            }
        }
    }
}
