using System;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.Gameplay.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonDistrict.Gameplay.Vehicles
{
    public struct VehicleDashboardState
    {
        public string VehicleId;
        public string VehicleSignatureId;
        public string DisplayName;
        public string VehicleClass;
        public float SpeedMps;
        public float SpeedKmh;
        public float NormalizedSpeed;
        public float NitroCurrent;
        public float NitroCapacity;
        public float NitroNormalized;
        public int Durability;
        public int MaxDurability;
        public float DurabilityNormalized;
        public bool IsDrifting;
        public bool IsNitroActive;
        public bool IsEngineRunning;
        public VehicleState State;
    }

    [RequireComponent(typeof(Rigidbody))]
    public class RealisticVehicleController : MonoBehaviour
    {
        private const float WorldHalfLimit = 93f;
        private const float ImpactDamageSpeedThreshold = 6.5f;
        private static int s_signatureSerial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSignatureSerial()
        {
            s_signatureSerial = 0;
        }

        [Header("Runtime Identity")]
        [SerializeField] private string vehicleId = "veh_sedan_01";
        [SerializeField] private string displayName = "日常轿车";
        [SerializeField] private string vehicleClass = "Sedan";
        private string _vehicleSignatureId;

        [Header("Handling Specs")]
        [SerializeField] private float topSpeed = 34f;
        [SerializeField] private float acceleration = 12f;
        [SerializeField] private float handling = 1.0f;
        [SerializeField] private float nitroCapacity = 50f;
        [SerializeField] private float nitroBoostMultiplier = 1.38f;
        [SerializeField] private float nitroDrainPerSec = 24f;
        [SerializeField] private float nitroRegenPerSec = 7f;
        [SerializeField] private float reverseTopSpeed = 12f;
        [SerializeField] private float brakeDeceleration = 26f;
        [SerializeField] private float coastDrag = 3.2f;
        [SerializeField] private float baseSteerRateDeg = 92f;

        private Rigidbody _rb;
        private VehicleRegistry _registry;
        private UrbanAudioController _audioController;
        private Light _sirenRedLight;
        private Light _sirenBlueLight;
        private float _sirenTimer;

        // Input latches (sampled in Update, consumed in FixedUpdate per G3D-13)
        private float _throttleInput;
        private float _steerInput;
        private float _driveDemand;
        private float _steering;
        private float _brakePressure;
        private VehiclePresentation _presentation;
        private bool _handbrakeHeld;
        private bool _nitroHeld;

        // Base specs (captured on Initialize so upgrades apply idempotently)
        private int _baseMaxDurability = 100;
        private float _baseNitroCapacity = 50f;
        private float _baseAcceleration = 12f;
        private float _baseNitroBoostMultiplier = 1.35f;
        private bool _baseStatsCaptured;

        // Upgrade & insurance runtime state
        private VehicleUpgradeAndInsuranceState _upgradeState = new VehicleUpgradeAndInsuranceState();
        private float _impactDamageMultiplier = 1.0f;

        // Simulation state
        private float _nitroCurrent;
        private int _durability = 100;
        private int _maxDurability = 100;
        private VehicleState _currentState = VehicleState.GarageParked;
        private bool _isPlayerControlled;
        private float _impactCooldown;
        private float _driftAudioCooldown;
        private float _nitroAudioCooldown;
        private float _lastForwardSpeed;

        internal event Action ControlReleased;
        public event Action<RealisticVehicleController, VehicleState> OnVehicleDisabled;
        public event Action<RealisticVehicleController, int, int> OnDurabilityChanged;

        public string VehicleId => vehicleId;
        public string VehicleSignatureId
        {
            get
            {
                if (string.IsNullOrEmpty(_vehicleSignatureId))
                {
                    _vehicleSignatureId = BuildVehicleSignatureId();
                }
                return _vehicleSignatureId;
            }
        }
        public string DisplayName => displayName;
        public string VehicleClass => vehicleClass;
        public float TopSpeed => topSpeed;
        public float Acceleration => acceleration;
        public float Handling => handling;
        public float NitroCapacity => nitroCapacity;
        public float NitroBoostMultiplier => nitroBoostMultiplier;
        public float NitroCurrent => _nitroCurrent;
        public int Durability => _durability;
        public int MaxDurability => _maxDurability;
        public float ImpactDamageMultiplier => _impactDamageMultiplier;
        public VehicleUpgradeAndInsuranceState UpgradeState => _upgradeState;
        public bool HasArmorReinforcement => _upgradeState != null && _upgradeState.HasArmorReinforcement;
        public bool HasNitroExpansion => _upgradeState != null && _upgradeState.HasNitroExpansion;
        public bool HasVehicleInsurance => _upgradeState != null && _upgradeState.HasVehicleInsurance;
        public VehicleState CurrentState => _currentState;
        public bool IsPlayerControlled => _isPlayerControlled;
        public bool IsDrifting { get; private set; }
        public bool IsNitroActive { get; private set; }
        public float CurrentSpeedMps
        {
            get
            {
                var body = _rb ? _rb : GetComponent<Rigidbody>();
                if (!body) return 0f;
                Vector3 velocity = SanitizeVector3(body.linearVelocity);
                return new Vector2(velocity.x, velocity.z).magnitude;
            }
        }
        public Vector3 CurrentVelocity
        {
            get
            {
                var body = _rb ? _rb : GetComponent<Rigidbody>();
                return body ? SanitizeVector3(body.linearVelocity) : Vector3.zero;
            }
        }
        public float DisplaySpeedKph => CurrentSpeedMps * 3.6f;
        public float CurrentSpeedKmh => DisplaySpeedKph;

        public int CollisionFeedbackCount { get; private set; }
        public int DriftFeedbackCount { get; private set; }
        public int NitroFeedbackCount { get; private set; }

        public bool CanBeDriven
        {
            get
            {
                if (_registry != null)
                {
                    return _registry.CanDrive(vehicleId);
                }
                return (_currentState == VehicleState.GarageParked || _currentState == VehicleState.StreetInUse)
                    && _durability > 0;
            }
        }

        public void Initialize(
            VehicleConfig config,
            VehicleRegistry registry,
            UrbanAudioController audioController = null,
            VehicleState initialState = VehicleState.GarageParked)
        {
            _registry = registry;
            _audioController = audioController;

            if (config != null)
            {
                vehicleId = config.Id;
                displayName = config.DisplayName;
                vehicleClass = config.VehicleClass;
                topSpeed = Mathf.Max(10f, (float)config.TopSpeed);
                acceleration = Mathf.Max(4f, (float)config.Acceleration);
                handling = Mathf.Clamp((float)config.Handling, 0.5f, 2.0f);
                nitroCapacity = Mathf.Max(10f, (float)config.NitroCapacity);
                _maxDurability = Mathf.Max(1, config.MaxDurability);
                _durability = _maxDurability;
            }

            _nitroCurrent = nitroCapacity;
            _currentState = initialState;
            _vehicleSignatureId = BuildVehicleSignatureId();

            ConfigurePhysicsBody();
            _presentation ??= new VehiclePresentation(transform);
            CaptureBaseStats();
            ConfigureClassVisualFeedback();
            SyncFromRegistry();
        }

        private void CaptureBaseStats()
        {
            _baseMaxDurability = Mathf.Max(1, _maxDurability);
            _baseNitroCapacity = Mathf.Max(10f, nitroCapacity);
            _baseAcceleration = Mathf.Max(4f, acceleration);
            _baseNitroBoostMultiplier = Mathf.Max(1.05f, nitroBoostMultiplier);
            _baseStatsCaptured = true;
        }

        public void ApplyUpgradeState(VehicleUpgradeAndInsuranceState state)
        {
            if (!_baseStatsCaptured)
            {
                CaptureBaseStats();
            }

            _upgradeState = state != null ? state.Clone() : new VehicleUpgradeAndInsuranceState();

            int prevMaxDurability = _maxDurability;
            float prevNitroCapacity = nitroCapacity;

            VehicleRecord registryRec = null;
            bool hasRegistryRec = _registry != null && !string.IsNullOrEmpty(vehicleId) &&
                _registry.TryGetVehicle(vehicleId, out registryRec);

            if (_upgradeState.HasArmorReinforcement)
            {
                int armorLevel = Mathf.Max(1, _upgradeState.ArmorUpgradeLevel);
                int computedMax = _baseMaxDurability
                    + Mathf.RoundToInt(_baseMaxDurability * 0.40f * armorLevel)
                    + 40 * armorLevel;
                _maxDurability = hasRegistryRec && registryRec.MaxDurability > _baseMaxDurability
                    ? registryRec.MaxDurability
                    : computedMax;
                _impactDamageMultiplier = Mathf.Clamp(1.0f - 0.35f * armorLevel, 0.45f, 1.0f);
            }
            else
            {
                _maxDurability = _baseMaxDurability;
                _impactDamageMultiplier = 1.0f;
            }

            if (_maxDurability > prevMaxDurability && _durability > 0)
            {
                _durability = Mathf.Clamp(_durability + (_maxDurability - prevMaxDurability), 0, _maxDurability);
            }
            else
            {
                _durability = Mathf.Clamp(_durability, 0, _maxDurability);
            }

            if (_upgradeState.HasNitroExpansion)
            {
                int nitroLevel = Mathf.Max(1, _upgradeState.NitroUpgradeLevel);
                float bonusNitro = _upgradeState.BonusNitroCapacity > 0.01
                    ? (float)_upgradeState.BonusNitroCapacity
                    : (_baseNitroCapacity * 0.50f * nitroLevel + 30f * nitroLevel);
                nitroCapacity = hasRegistryRec && registryRec.NitroCapacity > _baseNitroCapacity + 0.01
                    ? (float)registryRec.NitroCapacity
                    : _baseNitroCapacity + bonusNitro;
                acceleration = _baseAcceleration * (1.0f + 0.15f * nitroLevel);
                nitroBoostMultiplier = _baseNitroBoostMultiplier + 0.18f * nitroLevel;
            }
            else
            {
                nitroCapacity = _baseNitroCapacity;
                acceleration = _baseAcceleration;
                nitroBoostMultiplier = _baseNitroBoostMultiplier;
            }

            if (nitroCapacity > prevNitroCapacity)
            {
                _nitroCurrent = Mathf.Min(nitroCapacity, _nitroCurrent + (nitroCapacity - prevNitroCapacity));
            }
            else
            {
                _nitroCurrent = Mathf.Min(nitroCapacity, _nitroCurrent);
            }

            if (_maxDurability != prevMaxDurability)
            {
                OnDurabilityChanged?.Invoke(this, _durability, _maxDurability);
            }
        }

        private void ConfigurePhysicsBody()
        {
            _rb = GetComponent<Rigidbody>();
            if (_rb == null)
            {
                _rb = gameObject.AddComponent<Rigidbody>();
            }

            // Differentiated mass by vehicle class
            if (string.Equals(vehicleClass, "ArmoredPolice", StringComparison.OrdinalIgnoreCase))
            {
                _rb.mass = 2600f;
                nitroBoostMultiplier = 1.28f;
            }
            else if (string.Equals(vehicleClass, "SportsCoupe", StringComparison.OrdinalIgnoreCase))
            {
                _rb.mass = 1280f;
                nitroBoostMultiplier = 1.48f;
            }
            else
            {
                _rb.mass = 1550f;
                nitroBoostMultiplier = 1.35f;
            }

            _rb.linearDamping = 0.25f;
            _rb.angularDamping = 3.2f;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            // G3D-20: ContinuousDynamic CCD for high-speed vehicles
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            _rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
            _rb.centerOfMass = new Vector3(0f, 0.35f, 0f);

            // G3D-04: Simplified low-friction BoxCollider for smooth wall sliding
            var box = GetComponent<BoxCollider>();
            if (box == null)
            {
                box = gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.78f, 0f);
                box.size = new Vector3(1.95f, 1.45f, 4.4f);
            }

            var lowFriction = new PhysicsMaterial("Mat_VehicleLowFriction")
            {
                dynamicFriction = 0.08f,
                staticFriction = 0.08f,
                bounciness = 0.05f,
                frictionCombine = PhysicsMaterialCombine.Minimum,
                bounceCombine = PhysicsMaterialCombine.Minimum
            };
            box.sharedMaterial = lowFriction;
        }

        private void ConfigureClassVisualFeedback()
        {
            if (!string.Equals(vehicleClass, "ArmoredPolice", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(vehicleClass, "PoliceCar", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (_sirenRedLight == null)
            {
                _sirenRedLight = CreateLight("SirenLight_Red", new Vector3(-0.45f, 2.0f, 0.2f), new Color(1f, 0.12f, 0.12f), 8f, 0f);
            }
            if (_sirenBlueLight == null)
            {
                _sirenBlueLight = CreateLight("SirenLight_Blue", new Vector3(0.45f, 2.0f, 0.2f), new Color(0.15f, 0.45f, 1f), 8f, 0f);
            }
        }

        private Light CreateLight(string lightName, Vector3 localPos, Color color, float range, float intensity)
        {
            var go = new GameObject(lightName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            return l;
        }

        public void SyncFromRegistry()
        {
            if (_registry == null || string.IsNullOrEmpty(vehicleId)) return;
            if (_registry.TryGetVehicle(vehicleId, out var rec))
            {
                ApplyUpgradeState(rec.Upgrades);
                _currentState = rec.State;
                _maxDurability = Mathf.Max(1, rec.MaxDurability);
                _durability = Mathf.Clamp(rec.Durability, 0, _maxDurability);

                if (_isPlayerControlled && (!rec.CanDrive || rec.State != VehicleState.StreetInUse))
                {
                    SetPlayerControlled(false);
                    if (!rec.CanDrive) OnVehicleDisabled?.Invoke(this, _currentState);
                }
            }
        }

        private void OnDisable()
        {
            if (_isPlayerControlled) SetPlayerControlled(false);
        }

        public void SetPlayerControlled(bool controlled)
        {
            bool wasControlled = _isPlayerControlled;
            ClearInputs();
            _isPlayerControlled = controlled && isActiveAndEnabled && CanBeDriven;

            if (!_isPlayerControlled)
            {
                if (_rb != null && !_rb.isKinematic)
                {
                    _rb.angularVelocity = Vector3.zero;
                }
                if (wasControlled) ControlReleased?.Invoke();
            }
            else
            {
                _currentState = VehicleState.StreetInUse;
            }
        }

        public void ClearInputs()
        {
            _throttleInput = 0f;
            _steerInput = 0f;
            _steering = 0f;
            _driveDemand = 0f;
            _brakePressure = 0f;
            _handbrakeHeld = false;
            _nitroHeld = false;
            IsDrifting = false;
            IsNitroActive = false;
        }

        public void TeleportAndReset(Vector3 position, float yawDegrees)
        {
            ClearInputs();
            _presentation?.SignalArrival();
            _lastForwardSpeed = 0f;
            if (_rb != null)
            {
                if (!_rb.isKinematic)
                {
                    _rb.linearVelocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                }
                _rb.position = SanitizeVector3(position);
                _rb.rotation = Quaternion.Euler(0f, yawDegrees, 0f);
            }
            transform.SetPositionAndRotation(SanitizeVector3(position), Quaternion.Euler(0f, yawDegrees, 0f));
        }

        public void SetVehicleSignatureId(string signatureId)
        {
            if (!string.IsNullOrWhiteSpace(signatureId))
            {
                _vehicleSignatureId = signatureId.Trim();
            }
        }

        private string BuildVehicleSignatureId()
        {
            string cls = string.IsNullOrEmpty(vehicleClass) ? "Vehicle" : vehicleClass;
            string id = string.IsNullOrEmpty(vehicleId) ? "veh" : vehicleId;
            return $"{cls}:{id}:{++s_signatureSerial:D3}";
        }

        public VehicleDashboardState GetDashboardState()
        {
            float spd = CurrentSpeedMps;
            return new VehicleDashboardState
            {
                VehicleId = vehicleId,
                VehicleSignatureId = VehicleSignatureId,
                DisplayName = displayName,
                VehicleClass = vehicleClass,
                SpeedMps = spd,
                SpeedKmh = DisplaySpeedKph,
                NormalizedSpeed = topSpeed > 0.1f ? Mathf.Clamp01(spd / topSpeed) : 0f,
                NitroCurrent = _nitroCurrent,
                NitroCapacity = nitroCapacity,
                NitroNormalized = nitroCapacity > 0.1f ? Mathf.Clamp01(_nitroCurrent / nitroCapacity) : 0f,
                Durability = _durability,
                MaxDurability = _maxDurability,
                DurabilityNormalized = _maxDurability > 0 ? Mathf.Clamp01((float)_durability / _maxDurability) : 0f,
                IsDrifting = IsDrifting,
                IsNitroActive = IsNitroActive,
                IsEngineRunning = _isPlayerControlled && CanBeDriven,
                State = _currentState
            };
        }

        public void ApplyImpactDamage(int damageAmount, string reason = "Collision")
        {
            if (damageAmount <= 0) return;

            int effectiveDamage = HasArmorReinforcement
                ? Mathf.Max(1, Mathf.RoundToInt(damageAmount * _impactDamageMultiplier))
                : damageAmount;

            int prevDurability = _durability;
            if (_registry != null && _registry.IsOwned(vehicleId))
            {
                var res = _registry.ApplyDamage(vehicleId, effectiveDamage, reason);
                if (res.Ok && res.Vehicle != null)
                {
                    _durability = res.Vehicle.Durability;
                    _currentState = res.Vehicle.State;
                }
            }
            else
            {
                _durability = Mathf.Clamp(_durability - effectiveDamage, 0, _maxDurability);
                if (_durability == 0 && _currentState != VehicleState.PoliceImpounded)
                {
                    _currentState = VehicleState.DamagedNeedsRepair;
                }
            }

            CollisionFeedbackCount++;
            _audioController?.PlayInteract();

            if (_durability != prevDurability)
            {
                OnDurabilityChanged?.Invoke(this, _durability, _maxDurability);
            }

            if (_durability <= 0 || _currentState == VehicleState.DamagedNeedsRepair || _currentState == VehicleState.PoliceImpounded)
            {
                SetPlayerControlled(false);
                OnVehicleDisabled?.Invoke(this, _currentState);
            }
        }

        private void Update()
        {
            if (_impactCooldown > 0f) _impactCooldown -= Time.deltaTime;
            if (_driftAudioCooldown > 0f) _driftAudioCooldown -= Time.deltaTime;
            if (_nitroAudioCooldown > 0f) _nitroAudioCooldown -= Time.deltaTime;

            UpdatePoliceSiren(Time.deltaTime);

            if (!_isPlayerControlled) return;
            var focus = NeonDistrictBootstrap.Instance != null ? NeonDistrictBootstrap.Instance.FocusState : null;
            var kb = Keyboard.current;
            if (!CanBeDriven || kb == null || (focus != null && !focus.IsGameplayInputEnabled))
            {
                ClearInputs();
                return;
            }

            float throttle = 0f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) throttle += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) throttle -= 1f;

            float steer = 0f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steer += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steer -= 1f;

            _throttleInput = throttle;
            _steerInput = steer;
            _handbrakeHeld = kb.spaceKey.isPressed;
            _nitroHeld = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
        }

        private void LateUpdate()
        {
            if (!_rb || _presentation == null) return;
            float travel = Vector3.Dot(_rb.linearVelocity, transform.forward) * Time.deltaTime;
            _presentation.Tick(travel, _steering,
                !_isPlayerControlled && _currentState == VehicleState.StreetInUse && CanBeDriven,
                _isPlayerControlled && _brakePressure > 0f);
        }

        private void FixedUpdate()
        {
            if (_rb == null || _rb.isKinematic) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;

            Vector3 vel = SanitizeVector3(_rb.linearVelocity);
            Vector3 horizontalVel = new Vector3(vel.x, 0f, vel.z);
            Vector3 forward = _rb.rotation * Vector3.forward;
            Vector3 right = _rb.rotation * Vector3.right;
            float forwardSpeed = Vector3.Dot(horizontalVel, forward);
            float lateralSpeed = Vector3.Dot(horizontalVel, right);

            if (!_isPlayerControlled || !CanBeDriven)
            {
                // Smooth idle braking when unmanned or disabled
                float dampedFwd = Mathf.MoveTowards(forwardSpeed, 0f, brakeDeceleration * 0.45f * dt);
                float dampedLat = Mathf.MoveTowards(lateralSpeed, 0f, 18f * dt);
                Vector3 nextVel = forward * dampedFwd + right * dampedLat;
                _lastForwardSpeed = dampedFwd;
                nextVel.y = Mathf.Clamp(vel.y, -15f, 4f);
                _rb.linearVelocity = SanitizeVector3(nextVel);
                IsDrifting = false;
                IsNitroActive = false;
                ClampWorldBoundsAndUpright();
                return;
            }

            // Nitro logic
            bool wantsNitro = _nitroHeld && _throttleInput > 0.1f && _nitroCurrent > 0.5f && !_handbrakeHeld;
            IsNitroActive = wantsNitro;
            if (IsNitroActive)
            {
                _nitroCurrent = Mathf.Max(0f, _nitroCurrent - nitroDrainPerSec * dt);
                if (_nitroAudioCooldown <= 0f)
                {
                    NitroFeedbackCount++;
                    _nitroAudioCooldown = 0.25f;
                }
            }
            else
            {
                _nitroCurrent = Mathf.Min(nitroCapacity, _nitroCurrent + nitroRegenPerSec * dt);
            }

            float activeAccel = IsNitroActive ? acceleration * nitroBoostMultiplier : acceleration;
            float activeTopSpeed = IsNitroActive ? topSpeed * nitroBoostMultiplier : topSpeed;

            forwardSpeed = AdvanceSpeed(forwardSpeed, activeAccel, activeTopSpeed, dt);

            // Steering & handbrake drift
            float absSpeed = Mathf.Abs(forwardSpeed);
            float speedFactor = Mathf.Clamp01(absSpeed / 4.5f);
            float steerDir = Mathf.Sign(forwardSpeed);
            float steerRate = _steerInput == 0f || _steering * _steerInput < 0f ? 9f : 6f;
            _steering = Mathf.MoveTowards(_steering, _steerInput, steerRate * dt);
            bool driftingNow = _handbrakeHeld && absSpeed > 2.2f && Mathf.Abs(_steerInput) > 0.05f;
            IsDrifting = driftingNow;

            if (IsDrifting && _driftAudioCooldown <= 0f)
            {
                DriftFeedbackCount++;
                _driftAudioCooldown = 0.25f;
            }

            float yawScale = IsDrifting ? 1.45f : Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(8f, topSpeed, absSpeed));
            float yawDelta = _steering * steerDir * baseSteerRateDeg * handling * yawScale * speedFactor * dt;
            if (Mathf.Abs(yawDelta) > 0.0001f)
            {
                Quaternion nextRot = _rb.rotation * Quaternion.Euler(0f, yawDelta, 0f);
                _rb.MoveRotation(nextRot);
            }

            // Lateral grip: reduced during handbrake drift so the tail slides realistically
            float lateralGrip = IsDrifting ? 3.0f : (14.0f * handling);
            if (IsDrifting)
            {
                lateralSpeed = Mathf.Clamp(lateralSpeed - _steering * 4.5f * dt, -8f, 8f);
            }
            lateralSpeed = Mathf.MoveTowards(lateralSpeed, 0f, lateralGrip * dt);

            Vector3 finalVel = forward * forwardSpeed + right * lateralSpeed;
            finalVel.y = Mathf.Clamp(vel.y, -15f, 3f);
            _rb.linearVelocity = SanitizeVector3(finalVel);
            _lastForwardSpeed = forwardSpeed;

            ClampWorldBoundsAndUpright();
        }

        private float AdvanceSpeed(float speed, float driveAcceleration, float speedLimit, float dt)
        {
            // Always brake to rest before engaging the opposite gear.
            if (_handbrakeHeld || speed * _throttleInput < -0.05f)
            {
                _driveDemand = 0f;
                _brakePressure = Mathf.MoveTowards(_brakePressure, 1f, 10f * dt);
                float braking = _handbrakeHeld ? 0.65f : Mathf.Lerp(0.45f, 1f, _brakePressure);
                return Mathf.MoveTowards(speed, 0f, brakeDeceleration * braking * dt);
            }

            _brakePressure = 0f;
            if (_throttleInput == 0f)
            {
                _driveDemand = 0f;
                return Mathf.MoveTowards(speed, 0f, coastDrag * dt);
            }

            _driveDemand = Mathf.MoveTowards(_driveDemand, 1f, 7f * dt);
            bool reverse = _throttleInput < 0f;
            float rate = driveAcceleration * _driveDemand * (reverse ? 0.75f : 1f);
            return Mathf.MoveTowards(speed, reverse ? -reverseTopSpeed : speedLimit, rate * dt);
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (_impactCooldown > 0f) return;
            if (collision == null || collision.collider == null) return;

            // Ignore flat ground contact
            if (collision.contactCount > 0 && Vector3.Dot(collision.GetContact(0).normal, Vector3.up) > 0.72f)
            {
                return;
            }

            float impactSpeed = Mathf.Max(collision.relativeVelocity.magnitude, Mathf.Abs(_lastForwardSpeed));
            if (impactSpeed < ImpactDamageSpeedThreshold) return;

            _impactCooldown = 0.35f;
            int damage = Mathf.Clamp(Mathf.RoundToInt((impactSpeed - ImpactDamageSpeedThreshold) * 2.8f), 4, 45);
            ApplyImpactDamage(damage, "HighSpeedCollision");
        }

        private void UpdatePoliceSiren(float dt)
        {
            if (_sirenRedLight == null || _sirenBlueLight == null) return;
            if (!_isPlayerControlled || !CanBeDriven)
            {
                _sirenRedLight.intensity = 0f;
                _sirenBlueLight.intensity = 0f;
                return;
            }

            _sirenTimer += dt * 7f;
            bool redPhase = Mathf.Sin(_sirenTimer) >= 0f;
            _sirenRedLight.intensity = redPhase ? 12f : 0f;
            _sirenBlueLight.intensity = redPhase ? 0f : 12f;
        }

        private void ClampWorldBoundsAndUpright()
        {
            Vector3 pos = _rb.position;
            bool clamped = false;
            if (pos.x > WorldHalfLimit) { pos.x = WorldHalfLimit; clamped = true; }
            else if (pos.x < -WorldHalfLimit) { pos.x = -WorldHalfLimit; clamped = true; }
            if (pos.z > WorldHalfLimit) { pos.z = WorldHalfLimit; clamped = true; }
            else if (pos.z < -WorldHalfLimit) { pos.z = -WorldHalfLimit; clamped = true; }
            if (pos.y < -0.5f) { pos.y = 0.1f; clamped = true; }

            if (clamped)
            {
                _rb.position = SanitizeVector3(pos);
                _rb.linearVelocity = new Vector3(_rb.linearVelocity.x * 0.25f, 0f, _rb.linearVelocity.z * 0.25f);
            }

            // Keep upright yaw-only orientation
            Vector3 euler = _rb.rotation.eulerAngles;
            if (Mathf.Abs(Mathf.DeltaAngle(0f, euler.x)) > 1f || Mathf.Abs(Mathf.DeltaAngle(0f, euler.z)) > 1f)
            {
                _rb.rotation = Quaternion.Euler(0f, euler.y, 0f);
            }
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
