using System;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

namespace NeonDistrict.Gameplay.Player
{
    // After UI hotkeys (-120), before standalone focus handles Escape (-100).
    [DefaultExecutionOrder(-110)]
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
        private RuntimeFocusState _suspendedFocus;
        private UrbanAudioController _audioController;
        private Transform _visualRoot;
        private Animator _animator;
        private Transform _rightHand;
        private PlayerMotionPresentation _motion;
        private ThirdPersonCameraFollow _cameraFollow;
        private WeaponCombatController _combat;
        private PlayerVehicleMountController _mount;
        private Vector2 _lookDelta;
        private Vector3 _actualVelocity;
        private float _travel;
        private int _shots;
        private float _nextCombatLookup;
        private bool _driving;
        private Vector3 _horizontalVelocity;

        private PlayableGraph _playableGraph;
        private AnimationMixerPlayable _locomotionMixer;
        private bool _hasPlayableGraph;
        private AnimationClip[] _clips;
        private int _lastClip = -1;
        private float _landTime;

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

        public bool TryGetWeaponMount(out Transform mount)
        {
            mount = null;
            if (!_visualRoot || !_rightHand || !_rightHand.IsChildOf(_visualRoot)) return false;
            mount = _rightHand;
            return true;
        }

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
            if (_focusState != null) _focusState.OnFocusModeChanged -= HandleFocus;
            _focusState = focusState;
            if (_focusState != null) _focusState.OnFocusModeChanged += HandleFocus;
            _audioController = audioController;
            _currentCamDist = defaultCameraDistance;
            _yaw = transform.eulerAngles.y;

            if (_followCamera != null)
            {
                _followCamera.nearClipPlane = 0.15f;
                _followCamera.farClipPlane = 450f;
                _cameraFollow = _followCamera.GetComponent<ThirdPersonCameraFollow>() ??
                    _followCamera.gameObject.AddComponent<ThirdPersonCameraFollow>();
                _cameraFollow.Configure(this, defaultCameraDistance, aimCameraDistance, cameraCollisionRadius,
                    cameraSmoothTime, mouseSensitivity, minPitch, maxPitch);
            }

            SetupVisualAndAnimations(catalog);
            _motion = _visualRoot.GetComponent<PlayerMotionPresentation>() ??
                _visualRoot.gameObject.AddComponent<PlayerMotionPresentation>();
            _motion.Bind();
            if (!_playableGraph.IsValid()) SetupPlayableGraph(catalog);
            if (_animator && _animator.isHuman)
                _rightHand = _animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (!_rightHand)
            {
                foreach (var bone in _visualRoot.GetComponentsInChildren<Transform>(true))
                    if (bone.name == "RightHand" || bone.name.EndsWith(":RightHand", StringComparison.Ordinal))
                    {
                        _rightHand = bone;
                        break;
                    }
            }
            SampleGroundHeight();
            IsGrounded = Mathf.Abs(FeetWorldY - GroundWorldY) <= 0.14f;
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
                model.SetActive(true);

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

                // The imported bind pose spans both outstretched arms. Recalculate
                // bounds from the posed skin so culling follows the player's silhouette.
                foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>())
                    skin.updateWhenOffscreen = true;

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
            }
            else
            {
                Debug.LogError($"未能加载玩家模型 {RealisticAssetPaths.PlayerCharacter}");
            }
        }

        private void SetupPlayableGraph(RealisticAssetCatalog catalog)
        {
            if (!_animator || !_animator.isHuman || !catalog) return;
            _clips = new[]
            {
                catalog.idleClip, catalog.walkClip, catalog.runClip, catalog.jumpClip,
                catalog.crouchIdleClip, catalog.crouchWalkClip, catalog.inAirClip, catalog.landClip
            };
            for (int i = 0; i < _clips.Length; i++)
            {
                var clip = _clips[i];
                if (!clip || !clip.humanMotion || clip.legacy || clip.length <= 0f) _clips[i] = null;
            }
            if (!_clips[0] && !_clips[1] && !_clips[2]) return;
            if (!_clips[1]) _clips[1] = _clips[2];
            if (!_clips[2]) _clips[2] = _clips[1];
            if (!_clips[3]) _clips[3] = _clips[6];
            if (!_clips[6]) _clips[6] = _clips[3];

            _playableGraph = PlayableGraph.Create("PlayerLocomotionGraph");
            _playableGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            _locomotionMixer = AnimationMixerPlayable.Create(_playableGraph, _clips.Length);

            for (int i = 0; i < _clips.Length; i++)
            {
                if (_clips[i] == null) continue;
                var clipPlayable = AnimationClipPlayable.Create(_playableGraph, _clips[i]);
                clipPlayable.SetApplyFootIK(true);
                _playableGraph.Connect(clipPlayable, 0, _locomotionMixer, i);
                _locomotionMixer.SetInputWeight(i, i == 0 ? 1f : 0f);
            }

            var output = AnimationPlayableOutput.Create(_playableGraph, "AnimatorOutput", _animator);
            output.SetSourcePlayable(_locomotionMixer);
            _playableGraph.Play();
            _playableGraph.Evaluate(0f);
            _hasPlayableGraph = true;
            _motion.Animated = _clips[0];
        }

        private void HandleFocus(bool gameplay)
        {
            if (!gameplay) ClearInput();
        }

        private void ClearInput()
        {
            _moveInput = Vector2.zero;
            _sprintHeld = _aimHeld = _jumpQueued = _crouchToggleQueued = false;
            _horizontalVelocity = _actualVelocity = Vector3.zero;
            _lookDelta = Vector2.zero;
            _travel = 0f;
            if (_cameraFollow) _cameraFollow.Stop();
            CurrentSpeed = 0f;
            IsSprinting = false;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) ClearInput();
        }

        private void OnDisable()
        {
            RestoreStandaloneFocus();
            ClearInput();
            _velocity = Vector3.zero;
            _footstepDistance = 0f;
            if (!_mount) _mount = FindFirstObjectByType<PlayerVehicleMountController>();
            _driving = _mount && _mount.TryGetDrivenVehicle(out _);
            if (_driving && _playableGraph.IsValid()) _playableGraph.Stop();
        }

        private void OnEnable()
        {
            if (!_driving || (_mount && _mount.TryGetDrivenVehicle(out _))) return;
            _driving = false;
            _visualRoot.localRotation = Quaternion.identity;
            _landTime = 0f;
            _lastClip = -1;
            if (_playableGraph.IsValid()) _playableGraph.Play();
        }

        private void RestoreStandaloneFocus()
        {
            if (_suspendedFocus) _suspendedFocus.enabled = true;
            _suspendedFocus = null;
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (_focusState && _focusState.isActiveAndEnabled && kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                // A UI host disables its own focus Update and drives it via SetUiPanels.
                // Don't let the scene fallback toggle pause again for the same Escape.
                foreach (var focus in FindObjectsByType<RuntimeFocusState>(FindObjectsSortMode.None))
                {
                    if (focus.enabled || focus.IsGameplayInputEnabled) continue;
                    _suspendedFocus = _focusState;
                    _suspendedFocus.enabled = false;
                    break;
                }
                ClearInput();
                return;
            }

            if (_focusState != null && !_focusState.IsGameplayInputEnabled)
            {
                ClearInput();
                return;
            }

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
            _aimHeld = mouse != null && mouse.rightButton.isPressed;
            _lookDelta = mouse != null ? mouse.delta.ReadValue() : Vector2.zero;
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
            _horizontalVelocity = Vector3.MoveTowards(_horizontalVelocity, desiredDir * targetSpeed,
                (desiredDir.sqrMagnitude > 0f ? 44f : 65f) * dt);

            _velocity.y += gravity * dt;
            Vector3 frameMove = SanitizeVector3((_horizontalVelocity + new Vector3(0f, _velocity.y, 0f)) * dt);

            Vector3 prevPos = transform.position;
            _controller.Move(frameMove);

            Vector3 actualHorizontal = transform.position - prevPos;
            actualHorizontal.y = 0f;
            float movedDist = actualHorizontal.magnitude;
            CurrentSpeed = movedDist / dt;
            _actualVelocity = actualHorizontal / dt;
            if (IsGrounded) _travel += movedDist;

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
            RestoreStandaloneFocus();
            float dt = Time.deltaTime;
            if (!_visualRoot || dt <= 0f || (_focusState && !_focusState.IsGameplayInputEnabled)) return;
            // The mount disables the rig and owns the chase camera while driving.
            if (_mount && _mount.TryGetDrivenVehicle(out _)) return;
            if (_followCamera && _cameraFollow)
            {
                _cameraFollow.Follow(transform, _lookDelta, dt);
                _yaw = _cameraFollow.Yaw;
                _pitch = _cameraFollow.Pitch;
                ReadCameraState();
            }
            else if (float.IsFinite(_lookDelta.x) && float.IsFinite(_lookDelta.y))
            {
                _yaw = (_yaw + _lookDelta.x * mouseSensitivity) % 360f;
                _pitch = Mathf.Clamp(_pitch - _lookDelta.y * mouseSensitivity, minPitch, maxPitch);
            }
            _lookDelta = Vector2.zero;

            // Gameplay systems live on a separate object and may spawn after the rig.
            if (!_combat && _rightHand && Time.unscaledTime >= _nextCombatLookup)
            {
                _combat = FindFirstObjectByType<WeaponCombatController>();
                _shots = _combat ? _combat.ShotsFiredCount : 0;
                _nextCombatLookup = Time.unscaledTime + 0.25f;
            }
            Transform grip = null, support = null;
            bool aiming = false;
            if (_combat)
            {
                if (_combat.TryGetWeaponPose(out grip, out support, out aiming) && _combat.ShotsFiredCount > _shots)
                    _motion.Kick = 1f;
                _shots = _combat.ShotsFiredCount;
            }
            _motion.HandMounted = grip && grip.IsChildOf(_visualRoot);
            _motion.Crouching = IsCrouching;
            _motion.Travel = _travel;
            _travel = 0f;
            _motion.ApplyPose(_visualRoot.InverseTransformDirection(_actualVelocity), IsGrounded,
                grip, support, aiming, dt);
            _motion.Kick = Mathf.MoveTowards(_motion.Kick, 0f, dt * 8f);
        }

        public void SetCameraAngles(float yawDegrees, float pitchDegrees)
        {
            _yaw = yawDegrees;
            _pitch = Mathf.Clamp(pitchDegrees, minPitch, maxPitch);
            SnapCameraImmediate();
        }

        public void SnapCameraImmediate()
        {
            if (!_followCamera || !_cameraFollow || (_mount && _mount.TryGetDrivenVehicle(out _))) return;
            _cameraFollow.Snap(transform, _yaw, _pitch);
            ReadCameraState();
        }

        private void ReadCameraState()
        {
            CameraCollisionPulledIn = _cameraFollow.PulledIn;
            _currentCamDist = _cameraFollow.Distance;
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

            bool moving = CurrentSpeed > 0.2f;
            int active = IsCrouching ? (moving ? 5 : 4) : !moving ? 0 : CurrentSpeed > 5.5f ? 2 : 1;
            if (!IsGrounded)
            {
                active = _velocity.y > 2f ? 3 : 6;
                _landTime = 0f;
            }
            else
            {
                if ((_lastClip == 3 || _lastClip == 6) && _clips[7]) _landTime = Mathf.Min(0.16f, _clips[7].length);
                if (_landTime > 0f) active = 7;
                _landTime -= dt;
            }

            bool wasAnimated = _motion.Animated;
            _motion.Animated = _clips[active];
            float blend = wasAnimated ? 1f - Mathf.Exp(-18f * dt) : 1f;
            for (int i = 0; i < _clips.Length; i++)
            {
                if (!_clips[i]) continue;
                var input = _locomotionMixer.GetInput(i);
                if (i == active && active != _lastClip && (i == 3 || i == 6 || i == 7))
                    input.SetTime(0d);
                if (i != 3 && i != 7 && !_clips[i].isLooping && input.GetTime() >= _clips[i].length)
                    input.SetTime(input.GetTime() % _clips[i].length);
                if (i == 1 || i == 2 || i == 5)
                {
                    float authoredSpeed = _clips[i].averageSpeed.magnitude;
                    if (authoredSpeed < 0.1f) authoredSpeed = i == 1 ? walkSpeed : i == 2 ? sprintSpeed : crouchSpeed;
                    input.SetSpeed(Mathf.Clamp(CurrentSpeed / authoredSpeed, 0f, 2.4f));
                }
                float weight = _locomotionMixer.GetInputWeight(i);
                _locomotionMixer.SetInputWeight(i, Mathf.Lerp(weight, i == active ? 1f : 0f, blend));
            }
            _lastClip = active;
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
            if (_focusState != null) _focusState.OnFocusModeChanged -= HandleFocus;
            if (_hasPlayableGraph && _playableGraph.IsValid())
            {
                _playableGraph.Destroy();
                _hasPlayableGraph = false;
            }
        }
    }
}
