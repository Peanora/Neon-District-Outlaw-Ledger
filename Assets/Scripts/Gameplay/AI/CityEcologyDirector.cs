using System;
using System.Collections.Generic;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.Gameplay.Wanted;
using UnityEngine;

namespace NeonDistrict.Gameplay.AI
{
    public sealed class CityEcologyDirector : MonoBehaviour
    {
        [Header("Base Street Ecology Budget")]
        [SerializeField] private int basePedestrianCount = 8;
        [SerializeField] private int baseTrafficCount = 6;
        [SerializeField] private float gunshotThreatRadius = 28f;
        [SerializeField] private float vehicleThreatSpeedThreshold = 8.5f;
        [SerializeField] private float vehicleThreatRadius = 13.5f;
        [SerializeField] private float alertPollIntervalSeconds = 0.5f;

        private CityPedestrianManager _pedestrianManager;
        private CityTrafficManager _trafficManager;
        private CityAlertService _alertService;
        private CityRoadblockDirector _roadblockDirector;
        private WantedPursuitDirector _wantedDirector;
        private WeaponCombatController _weaponCombat;
        private PlayerVehicleMountController _vehicleMount;
        private Transform _playerTransform;
        private readonly List<RealisticVehicleController> _monitoredVehicles = new List<RealisticVehicleController>();

        private float _alertPollTimer;
        private float _vehicleThreatCooldown;
        private CityAlertLevel _lastPolledAlertLevel = CityAlertLevel.Low;
        private bool _hasSyncedOnce;

        public CityPedestrianManager PedestrianManager => _pedestrianManager;
        public CityTrafficManager TrafficManager => _trafficManager;
        public CityAlertLevel CurrentAlertLevel { get; private set; } = CityAlertLevel.Low;
        public CityEcologyProfile CurrentProfile { get; private set; }
        public float PatrolFrequencyMultiplier { get; private set; } = 1.0f;
        public float PedestrianDensityMultiplier { get; private set; } = 1.0f;
        public float TrafficDensityMultiplier { get; private set; } = 1.0f;
        public int TargetPedestrianCount { get; private set; }
        public int TargetTrafficCount { get; private set; }
        public int TargetRoadblockCount { get; private set; }
        public int TotalThreatBroadcasts { get; private set; }
        public int GunshotThreatBroadcasts { get; private set; }
        public int VehicleThreatBroadcasts { get; private set; }
        public string LastThreatReason { get; private set; } = string.Empty;

        public event Action<CityEcologyProfile> OnEcologyProfileApplied;
        public event Action<Vector3, float, string> OnThreatBroadcast;

        public void Initialize(
            CityPedestrianManager pedestrianManager,
            CityTrafficManager trafficManager,
            CityAlertService alertService = null,
            CityRoadblockDirector roadblockDirector = null,
            WantedPursuitDirector wantedDirector = null,
            int? basePedestrians = null,
            int? baseTraffic = null)
        {
            _pedestrianManager = pedestrianManager;
            _trafficManager = trafficManager;
            _alertService = alertService;
            _roadblockDirector = roadblockDirector;
            _wantedDirector = wantedDirector;

            if (basePedestrians.HasValue)
            {
                basePedestrianCount = Mathf.Clamp(basePedestrians.Value, 1, 16);
            }
            if (baseTraffic.HasValue)
            {
                baseTrafficCount = Mathf.Clamp(baseTraffic.Value, 1, 12);
            }

            if (_trafficManager != null)
            {
                _trafficManager.SetPedestrianManager(_pedestrianManager);
                _trafficManager.SetRoadblockDirector(_roadblockDirector);
            }

            _hasSyncedOnce = false;
            if (_alertService != null)
            {
                SyncFromAlertService(immediate: true);
            }
            else
            {
                ApplyEcologyProfile(new CityEcologyProfile
                {
                    AlertLevel = CityAlertLevel.Low,
                    PedestrianDensityMultiplier = 1.0,
                    TrafficDensityMultiplier = 1.0,
                    PatrolDensityMultiplier = 1.0,
                    RoadblockCount = 0
                }, immediate: true);
            }
        }

        public void BindAlertService(CityAlertService alertService, bool syncImmediately = true)
        {
            _alertService = alertService;
            _hasSyncedOnce = false;
            if (syncImmediately && _alertService != null)
            {
                SyncFromAlertService(immediate: true);
            }
        }

        public void BindWeaponCombat(WeaponCombatController weaponCombat)
        {
            if (_weaponCombat != null)
            {
                _weaponCombat.OnWeaponFired -= HandleWeaponFired;
            }
            _weaponCombat = weaponCombat;
            if (_weaponCombat != null)
            {
                _weaponCombat.OnWeaponFired += HandleWeaponFired;
            }
        }

        public void BindVehicleMount(PlayerVehicleMountController vehicleMount)
        {
            _vehicleMount = vehicleMount;
        }

        public void SetPlayerTransform(Transform playerTransform)
        {
            _playerTransform = playerTransform;
        }

        public void RegisterMonitoredVehicle(RealisticVehicleController vehicle)
        {
            if (vehicle != null && !_monitoredVehicles.Contains(vehicle))
            {
                _monitoredVehicles.Add(vehicle);
            }
        }

        public void UnregisterMonitoredVehicle(RealisticVehicleController vehicle)
        {
            if (vehicle != null)
            {
                _monitoredVehicles.Remove(vehicle);
            }
        }

        public void SyncFromAlertService(bool immediate = false)
        {
            if (_alertService == null) return;
            CityEcologyProfile profile = _alertService.GetEcologyProfile();
            _lastPolledAlertLevel = profile.AlertLevel;
            _hasSyncedOnce = true;
            ApplyEcologyProfile(profile, immediate);
        }

        public void ApplyAlertState(CityAlertState state, bool immediate = false)
        {
            if (state == null) return;
            ApplyEcologyProfile(new CityEcologyProfile
            {
                AlertLevel = state.Level,
                PedestrianDensityMultiplier = state.PedestrianDensityMultiplier,
                TrafficDensityMultiplier = state.TrafficDensityMultiplier,
                PatrolDensityMultiplier = state.PatrolDensityMultiplier,
                RoadblockCount = state.RoadblockCount
            }, immediate);
        }

        public void ApplyEcologyProfile(CityEcologyProfile profile, bool immediate = false)
        {
            if (profile == null) return;

            CurrentProfile = profile;
            CurrentAlertLevel = profile.AlertLevel;
            PedestrianDensityMultiplier = Mathf.Clamp((float)profile.PedestrianDensityMultiplier, 0f, 2.0f);
            TrafficDensityMultiplier = Mathf.Clamp((float)profile.TrafficDensityMultiplier, 0f, 2.0f);
            PatrolFrequencyMultiplier = Mathf.Clamp((float)profile.PatrolDensityMultiplier, 0.5f, 4.0f);
            TargetRoadblockCount = Mathf.Max(0, profile.RoadblockCount);

            TargetPedestrianCount = PedestrianDensityMultiplier <= 0.001f
                ? 0
                : Mathf.Clamp(Mathf.RoundToInt(basePedestrianCount * PedestrianDensityMultiplier), 1, 16);
            TargetTrafficCount = TrafficDensityMultiplier <= 0.001f
                ? 0
                : Mathf.Clamp(Mathf.RoundToInt(baseTrafficCount * TrafficDensityMultiplier), 1, 12);

            _pedestrianManager?.ApplyTargetCount(TargetPedestrianCount, immediate);
            _trafficManager?.ApplyTargetCount(TargetTrafficCount);

            if (_wantedDirector != null)
            {
                _wantedDirector.ApplyCityAlert(CurrentAlertLevel, PatrolFrequencyMultiplier);
            }

            OnEcologyProfileApplied?.Invoke(profile);
        }

        public int BroadcastGunshotThreat(Vector3 origin, float radius = -1f, string weaponId = "")
        {
            float effectiveRadius = radius > 0f ? radius : gunshotThreatRadius;
            string reason = string.IsNullOrWhiteSpace(weaponId) ? "Gunshot" : "Gunshot:" + weaponId;
            GunshotThreatBroadcasts++;
            return BroadcastThreat(origin, effectiveRadius, reason);
        }

        public int BroadcastVehicleThreat(Vector3 origin, Vector3 velocity, float radius = -1f, string reason = "VehicleRamming")
        {
            float speed = new Vector2(velocity.x, velocity.z).magnitude;
            float effectiveRadius = radius > 0f
                ? radius
                : Mathf.Max(vehicleThreatRadius, vehicleThreatRadius + Mathf.Max(0f, speed - vehicleThreatSpeedThreshold) * 0.45f);
            VehicleThreatBroadcasts++;
            return BroadcastThreat(origin, effectiveRadius, string.IsNullOrWhiteSpace(reason) ? "VehicleRamming" : reason);
        }

        public int BroadcastThreat(Vector3 origin, float radius, string reason)
        {
            if (radius <= 0f) return 0;

            TotalThreatBroadcasts++;
            LastThreatReason = string.IsNullOrWhiteSpace(reason) ? "Threat" : reason;

            int affected = _pedestrianManager != null
                ? _pedestrianManager.NotifyThreat(origin, radius, LastThreatReason)
                : 0;

            OnThreatBroadcast?.Invoke(origin, radius, LastThreatReason);
            return affected;
        }

        private void Update()
        {
            if (_alertService == null) return;

            _alertPollTimer += Time.deltaTime;
            if (_alertPollTimer >= alertPollIntervalSeconds)
            {
                _alertPollTimer = 0f;
                if (!_hasSyncedOnce || _alertService.CurrentLevel != _lastPolledAlertLevel)
                {
                    SyncFromAlertService(immediate: false);
                }
            }
        }

        private void FixedUpdate()
        {
            if (_pedestrianManager == null || _pedestrianManager.ActivePedestrianCount == 0) return;

            if (_vehicleThreatCooldown > 0f)
            {
                _vehicleThreatCooldown = Mathf.Max(0f, _vehicleThreatCooldown - Time.fixedDeltaTime);
            }
            if (_vehicleThreatCooldown > 0f) return;

            // Check player's mounted vehicle for high-speed approach/ramming threat
            if (_vehicleMount != null && _vehicleMount.IsMounted && _vehicleMount.CurrentVehicle != null)
            {
                if (TryBroadcastHighSpeedVehicleThreat(_vehicleMount.CurrentVehicle))
                {
                    _vehicleThreatCooldown = 0.35f;
                    return;
                }
            }

            // Check explicitly registered vehicles
            for (int i = _monitoredVehicles.Count - 1; i >= 0; i--)
            {
                var veh = _monitoredVehicles[i];
                if (veh == null)
                {
                    _monitoredVehicles.RemoveAt(i);
                    continue;
                }
                if (TryBroadcastHighSpeedVehicleThreat(veh))
                {
                    _vehicleThreatCooldown = 0.35f;
                    return;
                }
            }
        }

        private bool TryBroadcastHighSpeedVehicleThreat(RealisticVehicleController vehicle)
        {
            if (vehicle == null) return false;
            float speed = vehicle.CurrentSpeedMps;
            if (speed < vehicleThreatSpeedThreshold) return false;

            Vector3 vehPos = vehicle.transform.position;
            Vector3 vehDir = vehicle.transform.forward;
            vehDir.y = 0f;
            if (vehDir.sqrMagnitude < 0.001f) vehDir = Vector3.forward;
            vehDir.Normalize();

            var peds = _pedestrianManager.Agents;
            float radiusSqr = vehicleThreatRadius * vehicleThreatRadius;
            for (int i = 0; i < peds.Count; i++)
            {
                var ped = peds[i];
                if (ped == null || ped.Transform == null) continue;
                Vector3 toPed = ped.Transform.position - vehPos;
                toPed.y = 0f;
                if (toPed.sqrMagnitude <= radiusSqr)
                {
                    BroadcastVehicleThreat(vehPos, vehDir * speed, vehicleThreatRadius, "HighSpeedVehicle:" + vehicle.VehicleId);
                    return true;
                }
            }

            return false;
        }

        private void HandleWeaponFired(FireWeaponResult fireResult, WeaponHitInfo hitInfo)
        {
            if (fireResult == null || !fireResult.Fired || fireResult.IsMeleeAttack) return;

            Vector3 origin;
            if (_playerTransform != null)
            {
                origin = _playerTransform.position;
            }
            else if (Core.NeonDistrictBootstrap.Instance != null && Core.NeonDistrictBootstrap.Instance.PlayerRig != null)
            {
                origin = Core.NeonDistrictBootstrap.Instance.PlayerRig.transform.position;
            }
            else
            {
                origin = _weaponCombat != null ? _weaponCombat.transform.position : Vector3.zero;
            }

            BroadcastGunshotThreat(origin, gunshotThreatRadius, fireResult.WeaponId);
        }

        private void OnDestroy()
        {
            if (_weaponCombat != null)
            {
                _weaponCombat.OnWeaponFired -= HandleWeaponFired;
                _weaponCombat = null;
            }
            _monitoredVehicles.Clear();
        }
    }
}
