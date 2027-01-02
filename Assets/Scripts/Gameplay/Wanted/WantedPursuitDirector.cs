using System;
using System.Collections.Generic;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Combat;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace NeonDistrict.Gameplay.Wanted
{
    public enum PursuitPhase
    {
        None = 0,
        VisualChase = 1,
        AreaSearch = 2,
        Evaded = 3
    }

    public struct DiscoveredPoliceUnitInfo
    {
        public string UnitId;
        public Vector3 Position;
        public Vector3 Forward;
        public bool IsArmored;
        public bool IsSwat;
        public bool IsIntercepting;
    }

    public sealed class PursuitSnapshot
    {
        public PursuitPhase PursuitPhase;
        public Vector3 LastKnownPlayerPos;
        public float SearchRadius;
        public float SearchRemainingTime;
        public List<DiscoveredPoliceUnitInfo> DiscoveredPoliceUnits = new List<DiscoveredPoliceUnitInfo>();
        public List<Vector3> ActiveRoadblockPositions = new List<Vector3>();
        public bool IsPlayerInCover;
        public string KnownPlayerVehicleId = string.Empty;
        public string LastEvadeMethod = string.Empty;
    }

    public sealed class PoliceVehicleUnit
    {
        public string UnitId;
        public GameObject RootObject;
        public bool IsArmored;
        public float MoveSpeed;
        public float SurroundAngleDeg;
        public float SearchPatrolAngleDeg;
        public Vector3 HalfExtents = new Vector3(1.05f, 0.8f, 2.35f);
        public Vector3 CurrentMoveDir = Vector3.forward;
        public Vector3 InterceptTarget;
        public bool IsIntercepting;
        public bool IsDiscovered;
        public int ObstacleAvoidanceCount;
        public Light RedLight;
        public Light BlueLight;
        public float SirenPhase;
    }

    public sealed class SwatPursuitUnit
    {
        public string UnitId;
        public GameObject RootObject;
        public CombatTargetActor CombatActor;
        public CharacterController Controller;
        public Animator Animator;
        public PlayableGraph AnimGraph;
        public AnimationMixerPlayable AnimMixer;
        public bool HasPlayableGraph;
        public float MoveSpeed;
        public float CurrentMoveSpeed;
        public float VerticalVelocity;
        public float FireCooldown;
        public float FireAnimTimer;
        public int ShotsFired;
        public bool IsDiscovered;
        public bool HasActiveAnimation => HasPlayableGraph && AnimGraph.IsValid();
    }

    public sealed class WantedPursuitDirector : MonoBehaviour
    {
        [Header("Pursuit Rules")]
        [SerializeField] private float policeSightRange = 42f;
        [SerializeField] private float policeDiscoveryRange = 65f;
        [SerializeField] private float swatFireRange = 28f;
        [SerializeField] private float swatFireInterval = 1.4f;
        [SerializeField] private int swatShotDamage = 8;
        [SerializeField] private float gunfireHeatCooldown = 2.5f;
        [SerializeField] private float wantedDecaySpeedMultiplier = 1.0f;

        private static readonly Vector3[] CityIntersections =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(0f, 0f, 36f),
            new Vector3(0f, 0f, -36f),
            new Vector3(36f, 0f, 0f),
            new Vector3(-36f, 0f, 0f),
            new Vector3(0f, 0f, 68f),
            new Vector3(0f, 0f, -68f),
            new Vector3(68f, 0f, 0f),
            new Vector3(-68f, 0f, 0f)
        };

        private PlayerCombatModel _combatModel;
        private WeaponCombatController _combatController;
        private ThirdPersonPlayerRig _playerRig;
        private RealisticAssetCatalog _assetCatalog;
        private UrbanAudioController _audioController;
        private PlayerVehicleMountController _vehicleMountController;
        private CityRoadblockDirector _roadblockDirector;
        private Transform _pursuitRoot;

        private readonly List<PoliceVehicleUnit> _policeVehicles = new List<PoliceVehicleUnit>();
        private readonly List<SwatPursuitUnit> _swatUnits = new List<SwatPursuitUnit>();
        private readonly List<WorldCoverSpot> _registeredCoverSpots = new List<WorldCoverSpot>();

        private float _gunfireHeatTimer;
        private int _unitSerial;
        private int _lastKnownWantedLevel;
        private bool _lastSightState;
        private CityAlertLevel _cityAlertLevel = CityAlertLevel.Low;
        private float _patrolDensityMultiplier = 1.0f;

        private Vector3 _prevPlayerPos;
        private bool _hasPrevPlayerPos;
        private Vector3 _playerVelocity;
        private WorldCoverSpot _activeCoverSpot;
        private string _disguisedVehicleSignatureId = string.Empty;
        private float _searchDurationOverride = -1f;

        public int CurrentWantedLevel => _combatModel != null ? _combatModel.WantedLevel : 0;
        public CityAlertLevel CurrentAlertLevel => _cityAlertLevel;
        public float PatrolDensityMultiplier => _patrolDensityMultiplier;
        public double WantedCooldownRemaining => _combatModel != null ? _combatModel.WantedCooldownRemaining : 0.0;
        public bool IsPlayerInPoliceSight { get; private set; }
        public PursuitPhase CurrentPursuitPhase { get; private set; } = PursuitPhase.None;
        public Vector3 LastKnownPlayerPos { get; private set; }
        public float SearchRadius { get; private set; } = 32f;
        public float SearchRemainingTime { get; private set; }
        public bool IsPlayerInCover { get; private set; }
        public string KnownPlayerVehicleId { get; private set; } = string.Empty;
        public string LastEvadeMethod { get; private set; } = string.Empty;
        public bool IsVehicleDisguised { get; private set; }
        public int VehicleSwitchEvadeBonusCount { get; private set; }
        public Vector3 CurrentPlayerVelocity => _playerVelocity;
        public int ActivePoliceVehicleCount => _policeVehicles.Count;
        public int ActiveSwatCount => _swatUnits.Count;
        public IReadOnlyList<PoliceVehicleUnit> PoliceVehicles => _policeVehicles;
        public IReadOnlyList<SwatPursuitUnit> SwatUnits => _swatUnits;

        public int TotalPoliceShotsFired { get; private set; }
        public int TotalSwatDefeated { get; private set; }
        public int EscapeCompletedCount { get; private set; }
        public int AlarmReportsCount { get; private set; }

        public event Action<int, int, string> OnWantedLevelChanged;
        public event Action<bool> OnPoliceSightChanged;
        public event Action<PursuitPhase, PursuitPhase> OnPursuitPhaseChanged;
        public event Action OnEscapedPursuit;

        public void Initialize(
            PlayerCombatModel combatModel,
            WeaponCombatController combatController,
            ThirdPersonPlayerRig playerRig,
            RealisticAssetCatalog assetCatalog,
            UrbanAudioController audioController = null,
            PlayerVehicleMountController vehicleMountController = null,
            CityRoadblockDirector roadblockDirector = null)
        {
            DetachListeners();

            _combatModel = combatModel ?? throw new ArgumentNullException(nameof(combatModel));
            _combatController = combatController;
            _playerRig = playerRig;
            _assetCatalog = assetCatalog;
            _audioController = audioController;
            BindVehicleMountEvents(vehicleMountController ?? FindFirstObjectByType<PlayerVehicleMountController>());
            _roadblockDirector = roadblockDirector ?? FindFirstObjectByType<CityRoadblockDirector>();

            if (_pursuitRoot == null)
            {
                var rootGo = new GameObject("WantedPursuit_Units");
                rootGo.transform.SetParent(transform, false);
                _pursuitRoot = rootGo.transform;
            }

            _lastKnownWantedLevel = _combatModel.WantedLevel;
            _lastSightState = false;
            IsPlayerInPoliceSight = false;
            _hasPrevPlayerPos = false;
            _playerVelocity = Vector3.zero;
            _activeCoverSpot = null;
            IsPlayerInCover = false;
            IsVehicleDisguised = false;
            _disguisedVehicleSignatureId = string.Empty;
            KnownPlayerVehicleId = string.Empty;
            LastEvadeMethod = string.Empty;
            LastKnownPlayerPos = GetPlayerPosition();
            SearchRadius = ComputeSearchRadius(Mathf.Max(1, _combatModel.WantedLevel));
            SearchRemainingTime = _combatModel.WantedLevel > 0 ? ComputeSearchDuration(_combatModel.WantedLevel) : 0f;
            CurrentPursuitPhase = _combatModel.WantedLevel > 0 ? PursuitPhase.VisualChase : PursuitPhase.None;

            if (_combatController != null)
            {
                _combatController.OnWeaponFired += HandlePlayerWeaponFired;
                _combatController.OnTargetHit += HandlePlayerTargetHit;
            }

            ReconcilePursuitUnits();
        }

        public void BindVehicleMountController(PlayerVehicleMountController mountController)
        {
            BindVehicleMountEvents(mountController);
        }

        public void BindRoadblockDirector(CityRoadblockDirector roadblockDirector)
        {
            _roadblockDirector = roadblockDirector;
        }

        public List<WorldCoverSpot> BindCoverSpots(IEnumerable<WorldCoverSpotMetadata> metadata, Transform parent = null)
        {
            var bound = WorldCoverSpot.BindFromMetadata(metadata, parent != null ? parent : transform);
            RegisterCoverSpots(bound);
            return bound;
        }

        public void RegisterCoverSpots(IEnumerable<WorldCoverSpot> spots)
        {
            _registeredCoverSpots.Clear();
            if (spots == null) return;
            foreach (var spot in spots)
            {
                if (spot != null && !_registeredCoverSpots.Contains(spot))
                {
                    _registeredCoverSpots.Add(spot);
                }
            }
        }

        public void SetSearchDurationOverride(float seconds)
        {
            _searchDurationOverride = seconds > 0f ? seconds : -1f;
        }

        public Vector3 ComputeInterceptPoint(Vector3 playerPos, Vector3 playerVelocity)
        {
            Vector3 flatVel = new Vector3(playerVelocity.x, 0f, playerVelocity.z);
            float speed = flatVel.magnitude;
            if (speed < 1.2f)
            {
                return ClampToWorld(playerPos);
            }

            Vector3 moveDir = flatVel / speed;
            float bestDist = float.MaxValue;
            Vector3 bestIntersection = Vector3.zero;
            bool foundIntersection = false;

            for (int i = 0; i < CityIntersections.Length; i++)
            {
                Vector3 candidate = CityIntersections[i];
                Vector3 toCandidate = candidate - playerPos;
                toCandidate.y = 0f;
                float dist = toCandidate.magnitude;
                if (dist < 10f || dist > 54f) continue;

                float alignment = Vector3.Dot(toCandidate / dist, moveDir);
                if (alignment >= 0.45f && dist < bestDist)
                {
                    bestDist = dist;
                    bestIntersection = candidate;
                    foundIntersection = true;
                }
            }

            if (foundIntersection)
            {
                return ClampToWorld(bestIntersection);
            }

            float leadDist = Mathf.Clamp(speed * 2.4f, 14f, 34f);
            return ClampToWorld(playerPos + moveDir * leadDist);
        }

        public PursuitSnapshot GetPursuitSnapshot()
        {
            if (_roadblockDirector == null)
            {
                _roadblockDirector = FindFirstObjectByType<CityRoadblockDirector>();
            }

            var snapshot = new PursuitSnapshot
            {
                PursuitPhase = CurrentPursuitPhase,
                LastKnownPlayerPos = LastKnownPlayerPos,
                SearchRadius = SearchRadius,
                SearchRemainingTime = SearchRemainingTime,
                IsPlayerInCover = IsPlayerInCover,
                KnownPlayerVehicleId = KnownPlayerVehicleId ?? string.Empty,
                LastEvadeMethod = LastEvadeMethod ?? string.Empty
            };

            for (int i = 0; i < _policeVehicles.Count; i++)
            {
                var car = _policeVehicles[i];
                if (car == null || car.RootObject == null || !car.IsDiscovered) continue;
                snapshot.DiscoveredPoliceUnits.Add(new DiscoveredPoliceUnitInfo
                {
                    UnitId = car.UnitId,
                    Position = car.RootObject.transform.position,
                    Forward = car.RootObject.transform.forward,
                    IsArmored = car.IsArmored,
                    IsSwat = false,
                    IsIntercepting = car.IsIntercepting
                });
            }

            for (int i = 0; i < _swatUnits.Count; i++)
            {
                var swat = _swatUnits[i];
                if (swat == null || swat.RootObject == null || !swat.IsDiscovered) continue;
                if (swat.CombatActor != null && !swat.CombatActor.IsAlive) continue;
                snapshot.DiscoveredPoliceUnits.Add(new DiscoveredPoliceUnitInfo
                {
                    UnitId = swat.UnitId,
                    Position = swat.RootObject.transform.position,
                    Forward = swat.RootObject.transform.forward,
                    IsArmored = false,
                    IsSwat = true,
                    IsIntercepting = false
                });
            }

            if (_roadblockDirector != null)
            {
                snapshot.ActiveRoadblockPositions.AddRange(_roadblockDirector.GetActiveRoadblockPositions());
            }

            return snapshot;
        }

        public void SetDecaySpeedMultiplier(float multiplier)
        {
            wantedDecaySpeedMultiplier = Mathf.Clamp(multiplier, 0.1f, 200f);
        }

        public void SetPoliceSightRange(float range)
        {
            policeSightRange = Mathf.Max(5f, range);
        }

        public void ApplyCityAlert(CityAlertLevel alertLevel, float patrolDensityMultiplier = -1f)
        {
            _cityAlertLevel = alertLevel;
            if (patrolDensityMultiplier <= 0f)
            {
                switch (alertLevel)
                {
                    case CityAlertLevel.Medium: _patrolDensityMultiplier = 1.35f; break;
                    case CityAlertLevel.High: _patrolDensityMultiplier = 1.75f; break;
                    case CityAlertLevel.Lockdown: _patrolDensityMultiplier = 2.25f; break;
                    default: _patrolDensityMultiplier = 1.0f; break;
                }
            }
            else
            {
                _patrolDensityMultiplier = Mathf.Clamp(patrolDensityMultiplier, 0.5f, 4.0f);
            }

            ReconcilePursuitUnits();
        }

        public void SetPatrolDensityMultiplier(float multiplier)
        {
            _patrolDensityMultiplier = Mathf.Clamp(multiplier, 0.5f, 4.0f);
            ReconcilePursuitUnits();
        }

        public int ReportStreetGunfire(Vector3 position, string weaponId = "")
        {
            if (_combatModel == null) return 0;
            if (_gunfireHeatTimer > 0f && _combatModel.WantedLevel > 0)
            {
                return _combatModel.WantedLevel;
            }

            _gunfireHeatTimer = gunfireHeatCooldown;
            int delta = _combatModel.WantedLevel == 0 ? 1 : 1;
            return AddWantedStars(delta, "StreetGunfire:" + weaponId);
        }

        public int ReportSecurityAlarm(Vector3 position, int starDelta = 2, string reason = "SecurityAlarm")
        {
            AlarmReportsCount++;
            _audioController?.PlayUiToggle();
            return AddWantedStars(Mathf.Max(1, starDelta), reason);
        }

        public int ReportContractHeat(int starDelta, string reason = "HighRiskContract")
        {
            return AddWantedStars(Mathf.Max(1, starDelta), reason);
        }

        public int AddWantedStars(int starDelta, string reason = "")
        {
            if (_combatModel == null) return 0;
            int prev = _combatModel.WantedLevel;
            int next = _combatModel.AddWantedHeat(starDelta, reason);
            _lastKnownWantedLevel = next;

            if (next > 0)
            {
                LastKnownPlayerPos = GetPlayerPosition();
                string currentVehicleSig = GetCurrentPlayerVehicleSignatureId();
                if (prev == 0 || !string.IsNullOrEmpty(currentVehicleSig))
                {
                    KnownPlayerVehicleId = currentVehicleSig;
                }
                IsVehicleDisguised = false;
                _disguisedVehicleSignatureId = string.Empty;
                SearchRadius = ComputeSearchRadius(next);
                SearchRemainingTime = ComputeSearchDuration(next);
                SetPursuitPhase(PursuitPhase.VisualChase);
            }

            ReconcilePursuitUnits();
            if (next != prev)
            {
                OnWantedLevelChanged?.Invoke(prev, next, reason ?? string.Empty);
            }
            return next;
        }

        public void ForceClearWanted(string reason = "Cleared")
        {
            if (_combatModel == null) return;
            int prev = _combatModel.WantedLevel;
            _combatModel.ClearWanted(reason);
            _lastKnownWantedLevel = 0;
            SetSightState(false);
            SearchRemainingTime = 0f;
            IsVehicleDisguised = false;
            _disguisedVehicleSignatureId = string.Empty;
            KnownPlayerVehicleId = string.Empty;
            ClearActiveCoverOccupancy();
            SetPursuitPhase(PursuitPhase.None);
            ClearAllPursuitUnits();

            if (prev > 0)
            {
                OnWantedLevelChanged?.Invoke(prev, 0, reason ?? string.Empty);
            }
        }

        public void ClearAllPursuitUnits()
        {
            for (int i = 0; i < _policeVehicles.Count; i++)
            {
                if (_policeVehicles[i].RootObject != null)
                {
                    _policeVehicles[i].RootObject.SetActive(false);
                    Destroy(_policeVehicles[i].RootObject);
                }
            }
            _policeVehicles.Clear();

            for (int i = 0; i < _swatUnits.Count; i++)
            {
                DisposeSwatUnit(_swatUnits[i]);
            }
            _swatUnits.Clear();
        }

        private void DisposeSwatUnit(SwatPursuitUnit unit)
        {
            if (unit == null) return;
            if (unit.HasPlayableGraph && unit.AnimGraph.IsValid())
            {
                unit.AnimGraph.Destroy();
            }
            unit.HasPlayableGraph = false;
            if (unit.CombatActor != null)
            {
                unit.CombatActor.OnDefeated -= HandleSwatDefeated;
            }
            if (unit.RootObject != null)
            {
                unit.RootObject.SetActive(false);
                Destroy(unit.RootObject);
            }
        }

        private void Update()
        {
            if (_combatModel == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (_gunfireHeatTimer > 0f)
            {
                _gunfireHeatTimer = Mathf.Max(0f, _gunfireHeatTimer - dt);
            }

            if (_vehicleMountController == null)
            {
                BindVehicleMountEvents(FindFirstObjectByType<PlayerVehicleMountController>());
            }

            Vector3 playerPos = GetPlayerPosition();
            UpdatePlayerVelocity(playerPos, dt);
            EvaluatePlayerCoverState(playerPos);

            int wanted = _combatModel.WantedLevel;
            if (wanted <= 0)
            {
                if (GetAmbientAlertPatrolCount() > 0)
                {
                    ReconcilePursuitUnits();
                    UpdatePoliceVehicles(dt, playerPos, isAmbientPatrol: true);
                    UpdateUnitDiscovery(playerPos, isActivePursuit: false);
                }
                else if (_policeVehicles.Count > 0 || _swatUnits.Count > 0)
                {
                    ClearAllPursuitUnits();
                }
                SetSightState(false);
                SearchRemainingTime = 0f;
                if (CurrentPursuitPhase == PursuitPhase.VisualChase || CurrentPursuitPhase == PursuitPhase.AreaSearch)
                {
                    SetPursuitPhase(PursuitPhase.None);
                }
                _lastKnownWantedLevel = 0;
                return;
            }

            ReconcilePursuitUnits();

            // Check vehicle switch out-of-sight disguise while in AreaSearch
            if (CurrentPursuitPhase == PursuitPhase.AreaSearch)
            {
                EvaluateOutOfSightVehicleSwitch();
            }

            bool inSight = EvaluatePoliceSight(playerPos);
            SetSightState(inSight);

            if (inSight)
            {
                LastKnownPlayerPos = playerPos;
                string sightedVehicleSig = GetCurrentPlayerVehicleSignatureId();
                if (!string.IsNullOrEmpty(sightedVehicleSig))
                {
                    KnownPlayerVehicleId = sightedVehicleSig;
                }
                IsVehicleDisguised = false;
                _disguisedVehicleSignatureId = string.Empty;
                SearchRadius = ComputeSearchRadius(wanted);
                SearchRemainingTime = ComputeSearchDuration(wanted);
                SetPursuitPhase(PursuitPhase.VisualChase);
            }
            else
            {
                if (CurrentPursuitPhase != PursuitPhase.AreaSearch)
                {
                    SearchRadius = ComputeSearchRadius(wanted);
                    if (SearchRemainingTime <= 0f)
                    {
                        SearchRemainingTime = ComputeSearchDuration(wanted);
                    }
                    SetPursuitPhase(PursuitPhase.AreaSearch);
                    EvaluateOutOfSightVehicleSwitch();
                }
            }

            UpdatePoliceVehicles(dt, playerPos, isAmbientPatrol: false);
            UpdateSwatUnits(dt, playerPos);
            UpdateUnitDiscovery(playerPos, isActivePursuit: true);

            if (inSight)
            {
                _combatModel.TickWantedCooldown(dt * wantedDecaySpeedMultiplier, outOfPoliceSight: false);
                return;
            }

            float evadeRate = ComputeAreaSearchEvadeRate(playerPos);
            float effectiveDelta = dt * wantedDecaySpeedMultiplier * evadeRate;
            SearchRemainingTime = Mathf.Max(0f, SearchRemainingTime - effectiveDelta);

            int beforeDecay = _combatModel.WantedLevel;
            int afterDecay = _combatModel.TickWantedCooldown(effectiveDelta, outOfPoliceSight: true);
            if (afterDecay != beforeDecay && afterDecay > 0)
            {
                _lastKnownWantedLevel = afterDecay;
                SearchRadius = ComputeSearchRadius(afterDecay);
                OnWantedLevelChanged?.Invoke(beforeDecay, afterDecay, "WantedCooldownDecay");
                ReconcilePursuitUnits();
            }

            if (SearchRemainingTime <= 0f || afterDecay <= 0)
            {
                CompletePursuitEvasion(beforeDecay);
            }
        }

        public void ReconcilePursuitUnits()
        {
            if (_combatModel == null || _pursuitRoot == null) return;

            int wanted = _combatModel.WantedLevel;
            int targetPatrolCars;
            int targetArmoredCars;
            int targetSwat;

            if (wanted <= 0)
            {
                int ambientCars = GetAmbientAlertPatrolCount();
                if (ambientCars <= 0)
                {
                    ClearAllPursuitUnits();
                    return;
                }

                targetArmoredCars = _cityAlertLevel == CityAlertLevel.Lockdown ? 1 : 0;
                targetPatrolCars = Mathf.Max(0, ambientCars - targetArmoredCars);
                targetSwat = 0;
            }
            else
            {
                GetTargetUnitCounts(wanted, _cityAlertLevel, _patrolDensityMultiplier, out targetPatrolCars, out targetArmoredCars, out targetSwat);
            }

            int totalTargetCars = targetPatrolCars + targetArmoredCars;

            // Trim excess vehicles if wanted level decreased
            while (_policeVehicles.Count > totalTargetCars)
            {
                int last = _policeVehicles.Count - 1;
                if (_policeVehicles[last].RootObject != null)
                {
                    _policeVehicles[last].RootObject.SetActive(false);
                    Destroy(_policeVehicles[last].RootObject);
                }
                _policeVehicles.RemoveAt(last);
            }

            // Spawn needed vehicles
            while (_policeVehicles.Count < totalTargetCars)
            {
                bool spawnArmored = _policeVehicles.Count >= targetPatrolCars && targetArmoredCars > 0;
                SpawnPoliceVehicle(spawnArmored, _policeVehicles.Count);
            }

            // Trim excess SWAT if wanted level decreased
            while (_swatUnits.Count > targetSwat)
            {
                int last = _swatUnits.Count - 1;
                DisposeSwatUnit(_swatUnits[last]);
                _swatUnits.RemoveAt(last);
            }

            // Spawn needed SWAT units
            while (_swatUnits.Count < targetSwat)
            {
                SpawnSwatUnit(_swatUnits.Count, wanted);
            }
        }

        private int GetAmbientAlertPatrolCount()
        {
            if (_cityAlertLevel == CityAlertLevel.High)
            {
                return Mathf.Clamp(Mathf.CeilToInt(1.0f * _patrolDensityMultiplier), 2, 4);
            }
            if (_cityAlertLevel == CityAlertLevel.Lockdown)
            {
                return Mathf.Clamp(Mathf.CeilToInt(1.5f * _patrolDensityMultiplier), 3, 5);
            }
            return 0;
        }

        private static void GetTargetUnitCounts(
            int wantedStars,
            CityAlertLevel alertLevel,
            float patrolDensityMultiplier,
            out int patrolCars,
            out int armoredCars,
            out int swat)
        {
            switch (Mathf.Clamp(wantedStars, 1, 5))
            {
                case 1:
                    patrolCars = 1; armoredCars = 0; swat = 1; break;
                case 2:
                    patrolCars = 2; armoredCars = 0; swat = 2; break;
                case 3:
                    patrolCars = 2; armoredCars = 1; swat = 3; break;
                case 4:
                    patrolCars = 2; armoredCars = 1; swat = 4; break;
                default:
                    patrolCars = 2; armoredCars = 2; swat = 5; break;
            }

            float density = Mathf.Clamp(patrolDensityMultiplier, 0.5f, 4.0f);
            if (density > 1.01f)
            {
                patrolCars = Mathf.Clamp(Mathf.CeilToInt(patrolCars * density), patrolCars, 4);
            }

            if (alertLevel == CityAlertLevel.Lockdown && armoredCars < 2)
            {
                armoredCars++;
            }
        }

        private void SpawnPoliceVehicle(bool armored, int index)
        {
            Vector3 playerPos = GetPlayerPosition();
            float angleDeg = index * 95f + 30f;
            float dist = armored ? 28f : 22f;
            Vector3 halfExtents = armored ? new Vector3(1.25f, 0.95f, 2.85f) : new Vector3(1.05f, 0.8f, 2.35f);
            Vector3 spawnPos = FindClearVehicleSpawnPosition(playerPos, angleDeg, dist, halfExtents);
            spawnPos.y = SampleGroundY(spawnPos, ignoreRoot: null);

            GameObject prefab = armored
                ? (_assetCatalog != null ? (_assetCatalog.armoredPolicePrefab ?? _assetCatalog.policeCarPrefab) : null)
                : (_assetCatalog != null ? _assetCatalog.policeCarPrefab : null);

            int dummyCount = 0;
            string unitId = $"PoliceCar_{++_unitSerial}";
            float initialYaw = angleDeg + 180f;

            // Keep RootObject anchored at ground level (y = spawnPos.y) so per-frame ground snapping
            // in UpdatePoliceVehicles preserves the model's vertical pivot offset without sinking into the road.
            var root = new GameObject(unitId);
            root.transform.SetParent(_pursuitRoot, false);
            root.transform.SetPositionAndRotation(spawnPos, Quaternion.identity);

            if (prefab != null)
            {
                NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    prefab,
                    root.transform,
                    $"{unitId}_Model",
                    spawnPos,
                    0f,
                    armored ? 6.0f : 4.9f,
                    addBoxCollider: true,
                    addLodCulling: false,
                    ref dummyCount);
            }
            else
            {
                var box = root.AddComponent<BoxCollider>();
                box.size = new Vector3(2.1f, 1.6f, 4.8f);
                box.center = new Vector3(0f, 0.8f, 0f);
            }

            root.transform.rotation = Quaternion.Euler(0f, initialYaw, 0f);

            var redLight = CreateSirenLight(root.transform, "SirenLight_Red", new Vector3(-0.45f, 1.95f, 0f), new Color(1f, 0.12f, 0.12f));
            var blueLight = CreateSirenLight(root.transform, "SirenLight_Blue", new Vector3(0.45f, 1.95f, 0f), new Color(0.15f, 0.45f, 1f));

            _policeVehicles.Add(new PoliceVehicleUnit
            {
                UnitId = unitId,
                RootObject = root,
                IsArmored = armored,
                MoveSpeed = armored ? 9.5f : 12.5f,
                SurroundAngleDeg = angleDeg,
                SearchPatrolAngleDeg = angleDeg,
                HalfExtents = halfExtents,
                CurrentMoveDir = root.transform.forward,
                InterceptTarget = playerPos,
                IsIntercepting = (index % 2 == 0),
                IsDiscovered = CurrentWantedLevel > 0,
                RedLight = redLight,
                BlueLight = blueLight,
                SirenPhase = index * 1.1f
            });
        }

        private void SpawnSwatUnit(int index, int wantedStars)
        {
            Vector3 playerPos = GetPlayerPosition();
            float angleDeg = index * 72f + 15f;
            float dist = 16f + (index % 3) * 3.5f;
            Vector3 spawnPos = FindClearSwatSpawnPosition(playerPos, angleDeg, dist);
            spawnPos.y = SampleGroundY(spawnPos, ignoreRoot: null);

            string unitId = $"SwatOperator_{++_unitSerial}";
            var root = new GameObject(unitId);
            root.transform.SetParent(_pursuitRoot, false);
            root.transform.position = spawnPos;
            Vector3 lookDir = playerPos - spawnPos;
            lookDir.y = 0f;
            if (lookDir.sqrMagnitude > 0.001f)
            {
                root.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
            }

            GameObject model = null;
            if (_assetCatalog != null && _assetCatalog.playerCharacterPrefab != null)
            {
                model = Instantiate(_assetCatalog.playerCharacterPrefab, root.transform);
                model.name = "SwatOperator_Model";
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;

                foreach (var c in model.GetComponentsInChildren<Collider>(true))
                {
                    c.enabled = false;
                }

                var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model);
                if (bounds.size.y > 0.01f)
                {
                    float scale = Mathf.Clamp(1.78f / bounds.size.y, 0.01f, 10f);
                    model.transform.localScale *= scale;
                    bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(model);
                    float yOffset = root.transform.position.y - bounds.min.y;
                    if (!float.IsNaN(yOffset) && !float.IsInfinity(yOffset))
                    {
                        model.transform.position += new Vector3(0f, yOffset, 0f);
                    }
                }

                if (_assetCatalog.riflePrefab != null)
                {
                    var rifle = Instantiate(_assetCatalog.riflePrefab, root.transform);
                    rifle.name = "SwatOperator_Rifle";
                    rifle.transform.localPosition = new Vector3(0.24f, 1.24f, 0.34f);
                    rifle.transform.localRotation = Quaternion.identity;
                    foreach (var c in rifle.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                    var rBounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(rifle);
                    float rMax = Mathf.Max(rBounds.size.x, Mathf.Max(rBounds.size.y, rBounds.size.z));
                    if (rMax > 0.001f)
                    {
                        rifle.transform.localScale *= Mathf.Clamp(0.84f / rMax, 0.01f, 20f);
                    }
                }
            }

            var controller = root.AddComponent<CharacterController>();
            controller.height = 1.78f;
            controller.radius = 0.36f;
            controller.center = new Vector3(0f, 0.89f, 0f);
            controller.stepOffset = 0.35f;
            controller.slopeLimit = 45f;
            controller.minMoveDistance = 0.0001f;

            var actor = root.AddComponent<CombatTargetActor>();
            actor.Initialize(unitId, "Police", 60 + wantedStars * 10, 1.2f);
            actor.OnDefeated += HandleSwatDefeated;

            var unit = new SwatPursuitUnit
            {
                UnitId = unitId,
                RootObject = root,
                CombatActor = actor,
                Controller = controller,
                MoveSpeed = 4.2f + wantedStars * 0.25f,
                FireCooldown = swatFireInterval * (0.6f + (index % 3) * 0.25f),
                IsDiscovered = true
            };

            if (model != null)
            {
                SetupSwatAnimations(model, unit);
            }

            _swatUnits.Add(unit);
        }

        private void SetupSwatAnimations(GameObject model, SwatPursuitUnit unit)
        {
            if (model == null || unit == null || _assetCatalog == null) return;

            AnimationClip idleClip = _assetCatalog.idleClip ?? _assetCatalog.rifleAimIdleClip;
            AnimationClip moveClip = _assetCatalog.runClip ?? _assetCatalog.walkClip ?? idleClip;
            AnimationClip aimClip = _assetCatalog.rifleAimIdleClip ?? idleClip;
            AnimationClip fireClip = _assetCatalog.rifleFireClip ?? aimClip;
            if (idleClip == null && moveClip == null && aimClip == null) return;

            var animator = model.GetComponentInChildren<Animator>() ?? model.AddComponent<Animator>();
            animator.applyRootMotion = false;
            if (animator.avatar == null && _assetCatalog.locomotionAvatar != null)
            {
                animator.avatar = _assetCatalog.locomotionAvatar;
            }

            var graph = PlayableGraph.Create($"SwatAnimGraph_{unit.UnitId}");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            var mixer = AnimationMixerPlayable.Create(graph, 4);

            AnimationClip[] clips = { idleClip, moveClip, aimClip, fireClip };
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null) continue;
                var clipPlayable = AnimationClipPlayable.Create(graph, clips[i]);
                clipPlayable.SetApplyFootIK(true);
                graph.Connect(clipPlayable, 0, mixer, i);
                mixer.SetInputWeight(i, i == 2 ? 1f : 0f);
            }

            var output = AnimationPlayableOutput.Create(graph, "SwatAnimatorOutput", animator);
            output.SetSourcePlayable(mixer);
            graph.Play();

            unit.Animator = animator;
            unit.AnimGraph = graph;
            unit.AnimMixer = mixer;
            unit.HasPlayableGraph = true;
        }

        private void UpdatePoliceVehicles(float dt, Vector3 playerPos, bool isAmbientPatrol = false)
        {
            Vector3 flatVel = new Vector3(_playerVelocity.x, 0f, _playerVelocity.z);
            float playerSpeed = flatVel.magnitude;
            Vector3 interceptPoint = ComputeInterceptPoint(playerPos, _playerVelocity);
            bool inAreaSearch = !isAmbientPatrol && CurrentPursuitPhase == PursuitPhase.AreaSearch;

            for (int i = 0; i < _policeVehicles.Count; i++)
            {
                var car = _policeVehicles[i];
                if (car.RootObject == null) continue;

                car.SirenPhase += dt * (isAmbientPatrol ? 4.5f : (inAreaSearch ? 5.5f : 7.5f));
                bool redOn = Mathf.Sin(car.SirenPhase) >= 0f;
                if (car.RedLight != null) car.RedLight.intensity = redOn ? (isAmbientPatrol ? 8f : 14f) : 0.5f;
                if (car.BlueLight != null) car.BlueLight.intensity = redOn ? 0.5f : (isAmbientPatrol ? 8f : 14f);

                Vector3 target;
                if (isAmbientPatrol)
                {
                    car.IsIntercepting = false;
                    car.SurroundAngleDeg = (car.SurroundAngleDeg + dt * 14f) % 360f;
                    float patrolRadius = 32f + (i % 2) * 14f;
                    target = ClampToWorld(Quaternion.Euler(0f, car.SurroundAngleDeg, 0f) * Vector3.forward * patrolRadius);
                }
                else if (inAreaSearch)
                {
                    car.IsIntercepting = false;
                    float orbitDir = (i % 2 == 0) ? 1f : -1f;
                    car.SearchPatrolAngleDeg = (car.SearchPatrolAngleDeg + orbitDir * dt * 24f) % 360f;
                    float patrolRadius = Mathf.Clamp(SearchRadius * (0.45f + (i % 3) * 0.2f), 8f, Mathf.Max(10f, SearchRadius * 0.9f));
                    Vector3 searchOffset = Quaternion.Euler(0f, car.SearchPatrolAngleDeg, 0f) * Vector3.forward * patrolRadius;
                    target = ClampToWorld(LastKnownPlayerPos + searchOffset);
                    car.InterceptTarget = target;
                }
                else
                {
                    bool shouldIntercept = (i % 2 == 0) && playerSpeed >= 1.2f;
                    car.IsIntercepting = shouldIntercept;
                    if (shouldIntercept)
                    {
                        Vector3 lateralFlank = Quaternion.Euler(0f, 90f * ((i / 2) % 2 == 0 ? 1f : -1f), 0f) * (flatVel / playerSpeed) * 4.5f;
                        target = ClampToWorld(interceptPoint + (i == 0 ? Vector3.zero : lateralFlank));
                        car.InterceptTarget = target;
                    }
                    else
                    {
                        Vector3 predictedPos = playerPos + flatVel * 1.2f;
                        Vector3 surroundOffset = Quaternion.Euler(0f, car.SurroundAngleDeg, 0f) * Vector3.forward * 11f;
                        target = ClampToWorld(predictedPos + surroundOffset);
                        car.InterceptTarget = target;
                    }
                }
                Vector3 pos = car.RootObject.transform.position;
                Vector3 toTarget = target - pos;
                toTarget.y = 0f;
                float dist = toTarget.magnitude;

                if (dist > 1.8f)
                {
                    Vector3 desiredDir = toTarget / dist;
                    float desiredStep = Mathf.Min(dist, car.MoveSpeed * dt);
                    float probeRadius = Mathf.Max(0.95f, car.HalfExtents.x);
                    float probeHeight = probeRadius + 0.25f;
                    Vector3 moveDir = ResolveObstacleSteerDirection(
                        car.RootObject.transform,
                        pos + Vector3.up * probeHeight,
                        desiredDir,
                        probeRadius: probeRadius,
                        probeDistance: Mathf.Max(desiredStep + 2.2f, 5.0f),
                        out bool avoided,
                        out float clearDistance);

                    if (avoided)
                    {
                        car.ObstacleAvoidanceCount++;
                    }

                    float safeStep = Mathf.Min(desiredStep, Mathf.Max(0f, clearDistance - 0.55f));
                    if (safeStep > 0.005f)
                    {
                        Vector3 nextPos = ClampToWorld(pos + moveDir * safeStep);
                        nextPos.y = SampleGroundY(nextPos, car.RootObject.transform);
                        car.RootObject.transform.position = nextPos;
                        car.CurrentMoveDir = moveDir;

                        Quaternion desiredRot = Quaternion.LookRotation(moveDir, Vector3.up);
                        car.RootObject.transform.rotation = Quaternion.Slerp(car.RootObject.transform.rotation, desiredRot, Mathf.Clamp01(5f * dt));
                    }
                }
            }
        }

        private void UpdateSwatUnits(float dt, Vector3 playerPos)
        {
            for (int i = _swatUnits.Count - 1; i >= 0; i--)
            {
                var swat = _swatUnits[i];
                if (swat.RootObject == null || swat.CombatActor == null || !swat.CombatActor.IsAlive)
                {
                    DisposeSwatUnit(swat);
                    _swatUnits.RemoveAt(i);
                    continue;
                }

                if (swat.FireAnimTimer > 0f)
                {
                    swat.FireAnimTimer = Mathf.Max(0f, swat.FireAnimTimer - dt);
                }

                Vector3 pos = swat.RootObject.transform.position;
                bool inAreaSearch = CurrentPursuitPhase == PursuitPhase.AreaSearch;
                Vector3 targetPos = inAreaSearch ? LastKnownPlayerPos : playerPos;
                Vector3 toTarget = targetPos - pos;
                Vector3 flatToTarget = new Vector3(toTarget.x, 0f, toTarget.z);
                float distToTarget = flatToTarget.magnitude;
                float distToPlayer = Vector2.Distance(new Vector2(playerPos.x, playerPos.z), new Vector2(pos.x, pos.z));
                bool hasLos = distToPlayer <= swatFireRange && HasLineOfSightToPlayer(swat.RootObject.transform, playerPos);

                Vector3 desiredHorizontalMove = Vector3.zero;
                if (distToTarget > 0.1f)
                {
                    Vector3 dirToTarget = flatToTarget / distToTarget;
                    Vector3 faceDir = dirToTarget;
                    float stopRange = inAreaSearch ? 5.5f : 13.5f;

                    if (distToTarget > stopRange || (!inAreaSearch && !hasLos))
                    {
                        float stepDist = swat.MoveSpeed * dt;
                        Vector3 steeredDir = ResolveObstacleSteerDirection(
                            swat.RootObject.transform,
                            pos + Vector3.up * 0.9f,
                            dirToTarget,
                            probeRadius: 0.42f,
                            probeDistance: Mathf.Max(stepDist + 1.4f, 2.6f),
                            out _,
                            out float clearDist);

                        if (clearDist > 0.35f)
                        {
                            desiredHorizontalMove = steeredDir * swat.MoveSpeed;
                            faceDir = steeredDir;
                        }
                    }

                    if (faceDir.sqrMagnitude > 0.001f)
                    {
                        Quaternion targetRot = Quaternion.LookRotation(faceDir, Vector3.up);
                        swat.RootObject.transform.rotation = Quaternion.Slerp(swat.RootObject.transform.rotation, targetRot, Mathf.Clamp01(8f * dt));
                    }
                }

                float actualSpeed = 0f;
                if (swat.Controller != null && swat.Controller.enabled)
                {
                    if (swat.Controller.isGrounded && swat.VerticalVelocity < 0f)
                    {
                        swat.VerticalVelocity = -2.0f;
                    }
                    swat.VerticalVelocity += -18.5f * dt;

                    Vector3 prevPos = swat.RootObject.transform.position;
                    Vector3 frameDelta = (desiredHorizontalMove + new Vector3(0f, swat.VerticalVelocity, 0f)) * dt;
                    swat.Controller.Move(frameDelta);

                    Vector3 clamped = ClampToWorld(swat.RootObject.transform.position);
                    if (!Mathf.Approximately(clamped.x, swat.RootObject.transform.position.x) ||
                        !Mathf.Approximately(clamped.z, swat.RootObject.transform.position.z))
                    {
                        swat.Controller.enabled = false;
                        swat.RootObject.transform.position = clamped;
                        swat.Controller.enabled = true;
                    }

                    Vector3 moved = swat.RootObject.transform.position - prevPos;
                    moved.y = 0f;
                    actualSpeed = dt > 0.0001f ? moved.magnitude / dt : 0f;
                }
                swat.CurrentMoveSpeed = actualSpeed;

                swat.FireCooldown -= dt;
                if (swat.FireCooldown <= 0f && distToPlayer <= swatFireRange && hasLos)
                {
                    swat.FireCooldown = swatFireInterval;
                    swat.FireAnimTimer = 0.35f;
                    swat.ShotsFired++;
                    TotalPoliceShotsFired++;

                    if (_combatController != null)
                    {
                        _combatController.ApplyDamageToPlayer(swatShotDamage, swat.RootObject.transform.position, swat.UnitId);
                    }
                    else
                    {
                        _combatModel.TakeDamage(swatShotDamage);
                    }
                }

                UpdateSwatAnimationWeights(swat, dt, actualSpeed, distToPlayer, hasLos);
            }
        }

        private static void UpdateSwatAnimationWeights(SwatPursuitUnit swat, float dt, float actualSpeed, float distToPlayer, bool hasLos)
        {
            if (swat == null || !swat.HasPlayableGraph || !swat.AnimGraph.IsValid()) return;

            int activeSlot;
            if (swat.FireAnimTimer > 0f)
            {
                activeSlot = 3; // Fire
            }
            else if (actualSpeed > 0.35f)
            {
                activeSlot = 1; // Run/Walk
            }
            else if (hasLos || distToPlayer <= 24f)
            {
                activeSlot = 2; // Rifle Aim Idle
            }
            else
            {
                activeSlot = 0; // Idle
            }

            float blendStep = 10f * dt;
            for (int slot = 0; slot < 4; slot++)
            {
                float current = swat.AnimMixer.GetInputWeight(slot);
                float target = slot == activeSlot ? 1f : 0f;
                swat.AnimMixer.SetInputWeight(slot, Mathf.MoveTowards(current, target, blendStep));
            }
        }

        private Vector3 ResolveObstacleSteerDirection(
            Transform selfRoot,
            Vector3 probeOrigin,
            Vector3 desiredDir,
            float probeRadius,
            float probeDistance,
            out bool avoidedObstacle,
            out float bestClearDistance)
        {
            avoidedObstacle = false;
            float straightClear = MeasureDirectionClearance(selfRoot, probeOrigin, desiredDir, probeRadius, probeDistance);
            if (straightClear >= probeDistance - 0.05f)
            {
                bestClearDistance = straightClear;
                return desiredDir;
            }

            avoidedObstacle = true;
            float[] candidateAngles = { 35f, -35f, 65f, -65f, 95f, -95f, 130f, -130f };
            Vector3 bestDir = desiredDir;
            bestClearDistance = straightClear;
            float bestScore = straightClear;

            for (int i = 0; i < candidateAngles.Length; i++)
            {
                Vector3 candidateDir = Quaternion.Euler(0f, candidateAngles[i], 0f) * desiredDir;
                float clear = MeasureDirectionClearance(selfRoot, probeOrigin, candidateDir, probeRadius, probeDistance);
                float forwardBias = Mathf.Max(0.15f, Vector3.Dot(candidateDir, desiredDir) * 0.5f + 0.5f);
                float score = clear * forwardBias;
                if (score > bestScore + 0.05f)
                {
                    bestScore = score;
                    bestClearDistance = clear;
                    bestDir = candidateDir;
                }
            }

            return bestDir.normalized;
        }

        private float MeasureDirectionClearance(
            Transform selfRoot,
            Vector3 origin,
            Vector3 direction,
            float radius,
            float maxDistance)
        {
            var hits = Physics.SphereCastAll(origin, radius, direction, maxDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float nearest = maxDistance;
            for (int i = 0; i < hits.Length; i++)
            {
                var col = hits[i].collider;
                if (col == null) continue;
                if (selfRoot != null && col.transform.IsChildOf(selfRoot)) continue;
                if (_playerRig != null && col.transform.IsChildOf(_playerRig.transform)) continue;
                if (hits[i].normal.y > 0.72f) continue; // Ignore road/sidewalk ground surface
                if (selfRoot != null && col.bounds.max.y <= selfRoot.position.y + 0.2f) continue; // Ignore ground/sidewalk colliders on overlap
                if (hits[i].distance < nearest)
                {
                    nearest = hits[i].distance;
                }
            }
            return nearest;
        }

        private Vector3 FindClearVehicleSpawnPosition(Vector3 playerPos, float baseAngleDeg, float dist, Vector3 halfExtents)
        {
            float[] angleOffsets = { 0f, 35f, -35f, 75f, -75f, 120f, -120f, 180f };
            for (int i = 0; i < angleOffsets.Length; i++)
            {
                Vector3 candidate = ClampToWorld(playerPos + Quaternion.Euler(0f, baseAngleDeg + angleOffsets[i], 0f) * Vector3.forward * dist);
                candidate.y = SampleGroundY(candidate, ignoreRoot: null);
                var overlaps = Physics.OverlapBox(
                    candidate + Vector3.up * (halfExtents.y + 0.25f),
                    halfExtents * 0.9f,
                    Quaternion.Euler(0f, baseAngleDeg + angleOffsets[i] + 180f, 0f),
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);

                bool blocked = false;
                for (int j = 0; j < overlaps.Length; j++)
                {
                    var col = overlaps[j];
                    if (col == null) continue;
                    if (_playerRig != null && col.transform.IsChildOf(_playerRig.transform)) continue;
                    if (col.bounds.max.y <= candidate.y + 0.2f) continue; // Ground plane
                    blocked = true;
                    break;
                }

                if (!blocked)
                {
                    return candidate;
                }
            }

            return ClampToWorld(playerPos + Quaternion.Euler(0f, baseAngleDeg, 0f) * Vector3.forward * dist);
        }

        private Vector3 FindClearSwatSpawnPosition(Vector3 playerPos, float baseAngleDeg, float dist)
        {
            float[] angleOffsets = { 0f, 30f, -30f, 65f, -65f, 110f, -110f, 160f };
            for (int i = 0; i < angleOffsets.Length; i++)
            {
                Vector3 candidate = ClampToWorld(playerPos + Quaternion.Euler(0f, baseAngleDeg + angleOffsets[i], 0f) * Vector3.forward * dist);
                candidate.y = SampleGroundY(candidate, ignoreRoot: null);
                if (!Physics.CheckCapsule(
                        candidate + Vector3.up * 0.45f,
                        candidate + Vector3.up * 1.45f,
                        0.42f,
                        Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore))
                {
                    return candidate;
                }
            }

            return ClampToWorld(playerPos + Quaternion.Euler(0f, baseAngleDeg, 0f) * Vector3.forward * dist);
        }

        private bool EvaluatePoliceSight(Vector3 playerPos)
        {
            for (int i = 0; i < _swatUnits.Count; i++)
            {
                var u = _swatUnits[i];
                if (u.RootObject != null && u.CombatActor != null && u.CombatActor.IsAlive)
                {
                    if (HasLineOfSightToPlayer(u.RootObject.transform, playerPos))
                    {
                        return true;
                    }
                }
            }

            for (int i = 0; i < _policeVehicles.Count; i++)
            {
                var car = _policeVehicles[i];
                if (car.RootObject != null && HasLineOfSightToPlayer(car.RootObject.transform, playerPos))
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasLineOfSightToPlayer(Transform observer, Vector3 playerPos)
        {
            if (IsPlayerInCover && _activeCoverSpot != null && _activeCoverSpot.ConcealsFrom(observer.position, playerPos))
            {
                return false;
            }

            Vector3 from = observer.position + Vector3.up * 1.45f;
            Vector3 to = playerPos + Vector3.up * 1.25f;
            float dist = Vector3.Distance(from, to);
            float effectiveSightRange = IsVehicleDisguised ? policeSightRange * 0.35f : policeSightRange;
            if (dist > effectiveSightRange)
            {
                return false;
            }

            Transform drivenVehicleRoot = _vehicleMountController != null && _vehicleMountController.TryGetDrivenVehicle(out var drivenVehicle)
                ? drivenVehicle.transform
                : null;

            Vector3 dir = (to - from) / Mathf.Max(0.001f, dist);
            var hits = Physics.RaycastAll(from, dir, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                var col = hits[i].collider;
                if (col == null) continue;
                if (col.transform.IsChildOf(observer)) continue;
                if (_playerRig != null && col.transform.IsChildOf(_playerRig.transform)) continue;
                if (drivenVehicleRoot != null && col.transform.IsChildOf(drivenVehicleRoot)) continue;
                if (_pursuitRoot != null && col.transform.IsChildOf(_pursuitRoot)) continue;
                return false;
            }

            return true;
        }

        private void UpdatePlayerVelocity(Vector3 playerPos, float dt)
        {
            if (_vehicleMountController != null && _vehicleMountController.IsMounted)
            {
                Vector3 v = _vehicleMountController.CurrentVelocity;
                _playerVelocity = new Vector3(v.x, 0f, v.z);
                _prevPlayerPos = playerPos;
                _hasPrevPlayerPos = true;
                return;
            }

            if (_hasPrevPlayerPos && dt > 0.0001f)
            {
                Vector3 rawVel = (playerPos - _prevPlayerPos) / dt;
                rawVel.y = 0f;
                // Ignore large single-frame teleports
                if (rawVel.magnitude > 60f)
                {
                    _playerVelocity = Vector3.zero;
                }
                else
                {
                    _playerVelocity = Vector3.Lerp(_playerVelocity, rawVel, Mathf.Clamp01(10f * dt));
                }
            }
            else
            {
                _playerVelocity = Vector3.zero;
            }

            _prevPlayerPos = playerPos;
            _hasPrevPlayerPos = true;
        }

        private void EvaluatePlayerCoverState(Vector3 playerPos)
        {
            if (IsPlayerMounted())
            {
                ClearActiveCoverOccupancy();
                return;
            }

            WorldCoverSpot matched = null;
            for (int i = 0; i < _registeredCoverSpots.Count; i++)
            {
                var spot = _registeredCoverSpots[i];
                if (spot != null && spot.isActiveAndEnabled && spot.ContainsPoint(playerPos))
                {
                    matched = spot;
                    break;
                }
            }

            if (matched == null)
            {
                matched = WorldCoverSpot.FindContainingSpot(playerPos);
            }

            if (_activeCoverSpot != null && _activeCoverSpot != matched)
            {
                _activeCoverSpot.SetOccupied(false);
            }

            _activeCoverSpot = matched;
            IsPlayerInCover = matched != null;
            if (_activeCoverSpot != null)
            {
                _activeCoverSpot.SetOccupied(true);
            }
        }

        private void ClearActiveCoverOccupancy()
        {
            if (_activeCoverSpot != null)
            {
                _activeCoverSpot.SetOccupied(false);
                _activeCoverSpot = null;
            }
            IsPlayerInCover = false;
        }

        private void EvaluateOutOfSightVehicleSwitch(string overrideSignatureId = null)
        {
            string currentSig = !string.IsNullOrEmpty(overrideSignatureId)
                ? overrideSignatureId
                : GetCurrentPlayerVehicleSignatureId();
            if (string.IsNullOrEmpty(currentSig)) return;
            if (string.Equals(currentSig, KnownPlayerVehicleId, StringComparison.Ordinal)) return;

            if (!IsVehicleDisguised || !string.Equals(_disguisedVehicleSignatureId, currentSig, StringComparison.Ordinal))
            {
                IsVehicleDisguised = true;
                _disguisedVehicleSignatureId = currentSig;
                VehicleSwitchEvadeBonusCount++;
                SearchRemainingTime *= 0.55f;
            }
        }

        private void BindVehicleMountEvents(PlayerVehicleMountController mountController)
        {
            if (_vehicleMountController != null)
            {
                _vehicleMountController.OnVehicleSignatureChanged -= HandleVehicleSignatureChanged;
            }

            _vehicleMountController = mountController;
            if (_vehicleMountController != null)
            {
                _vehicleMountController.OnVehicleSignatureChanged += HandleVehicleSignatureChanged;
            }
        }

        private void HandleVehicleSignatureChanged(string previousSig, string currentSig, RealisticVehicleController vehicle)
        {
            if (_combatModel == null || _combatModel.WantedLevel <= 0)
            {
                return;
            }

            if (string.IsNullOrEmpty(currentSig))
            {
                IsVehicleDisguised = false;
                _disguisedVehicleSignatureId = string.Empty;
                return;
            }

            Vector3 playerPos = GetPlayerPosition();
            if (CurrentPursuitPhase == PursuitPhase.AreaSearch)
            {
                EvaluateOutOfSightVehicleSwitch(currentSig);
            }
            else if (!EvaluatePoliceSight(playerPos))
            {
                SearchRadius = ComputeSearchRadius(_combatModel.WantedLevel);
                if (SearchRemainingTime <= 0f)
                {
                    SearchRemainingTime = ComputeSearchDuration(_combatModel.WantedLevel);
                }
                SetPursuitPhase(PursuitPhase.AreaSearch);
                EvaluateOutOfSightVehicleSwitch(currentSig);
            }
            else
            {
                KnownPlayerVehicleId = currentSig;
                IsVehicleDisguised = false;
                _disguisedVehicleSignatureId = string.Empty;
            }
        }

        private float ComputeAreaSearchEvadeRate(Vector3 playerPos)
        {
            float rate = 1.0f;
            if (IsVehicleDisguised)
            {
                rate = Mathf.Max(rate, 2.5f);
            }
            if (IsPlayerInCover)
            {
                rate = Mathf.Max(rate, 2.2f);
            }

            float flatDistFromLastKnown = Vector2.Distance(
                new Vector2(playerPos.x, playerPos.z),
                new Vector2(LastKnownPlayerPos.x, LastKnownPlayerPos.z));
            if (flatDistFromLastKnown > SearchRadius)
            {
                rate = Mathf.Max(rate, 1.8f);
            }

            return rate;
        }

        private void CompletePursuitEvasion(int previousWanted)
        {
            if (IsVehicleDisguised)
            {
                LastEvadeMethod = "VehicleSwitch";
            }
            else if (IsPlayerInCover)
            {
                LastEvadeMethod = "CoverConcealment";
            }
            else
            {
                LastEvadeMethod = "DetourExhaustSearch";
            }

            int beforeClear = _combatModel.WantedLevel;
            if (beforeClear > 0)
            {
                _combatModel.ClearWanted("PursuitEvaded:" + LastEvadeMethod);
            }

            _lastKnownWantedLevel = 0;
            SearchRemainingTime = 0f;
            IsVehicleDisguised = false;
            _disguisedVehicleSignatureId = string.Empty;
            KnownPlayerVehicleId = string.Empty;
            EscapeCompletedCount++;
            SetSightState(false);
            ClearAllPursuitUnits();
            SetPursuitPhase(PursuitPhase.Evaded);

            int reportPrev = beforeClear > 0 ? beforeClear : previousWanted;
            if (reportPrev > 0)
            {
                OnWantedLevelChanged?.Invoke(reportPrev, 0, "PursuitEvaded:" + LastEvadeMethod);
            }

            OnEscapedPursuit?.Invoke();
        }

        private void UpdateUnitDiscovery(Vector3 playerPos, bool isActivePursuit)
        {
            float discoverySqr = policeDiscoveryRange * policeDiscoveryRange;
            for (int i = 0; i < _policeVehicles.Count; i++)
            {
                var car = _policeVehicles[i];
                if (car == null || car.RootObject == null) continue;
                if (isActivePursuit || (car.RootObject.transform.position - playerPos).sqrMagnitude <= discoverySqr)
                {
                    car.IsDiscovered = true;
                }
            }

            for (int i = 0; i < _swatUnits.Count; i++)
            {
                var swat = _swatUnits[i];
                if (swat == null || swat.RootObject == null) continue;
                if (isActivePursuit || (swat.RootObject.transform.position - playerPos).sqrMagnitude <= discoverySqr)
                {
                    swat.IsDiscovered = true;
                }
            }
        }

        private void SetPursuitPhase(PursuitPhase nextPhase)
        {
            if (CurrentPursuitPhase == nextPhase) return;
            PursuitPhase prev = CurrentPursuitPhase;
            CurrentPursuitPhase = nextPhase;
            OnPursuitPhaseChanged?.Invoke(prev, nextPhase);
        }

        private float ComputeSearchRadius(int wantedStars)
        {
            return Mathf.Clamp(24f + Mathf.Max(1, wantedStars) * 6f, 24f, 54f);
        }

        private float ComputeSearchDuration(int wantedStars)
        {
            if (_searchDurationOverride > 0f)
            {
                return _searchDurationOverride;
            }
            return Mathf.Clamp(12f + Mathf.Max(1, wantedStars) * 4f, 12f, 32f);
        }

        private bool IsPlayerMounted()
        {
            return _vehicleMountController != null && _vehicleMountController.IsMounted;
        }

        private string GetCurrentPlayerVehicleSignatureId()
        {
            return _vehicleMountController != null ? _vehicleMountController.CurrentVehicleSignatureId : string.Empty;
        }

        private void HandlePlayerWeaponFired(FireWeaponResult result, WeaponHitInfo hitInfo)
        {
            if (result == null || !result.Fired || result.IsMeleeAttack) return;
            ReportStreetGunfire(GetPlayerPosition(), result.WeaponId);
        }

        private void HandlePlayerTargetHit(WeaponHitInfo hitInfo)
        {
            if (hitInfo.Target != null && string.Equals(hitInfo.Target.FactionTag, "Police", StringComparison.OrdinalIgnoreCase))
            {
                AddWantedStars(1, "AssaultPolice:" + hitInfo.Target.TargetId);
            }
        }

        private void HandleSwatDefeated(CombatTargetActor actor, string weaponId)
        {
            if (actor == null) return;
            actor.OnDefeated -= HandleSwatDefeated;
            TotalSwatDefeated++;

            SwatPursuitUnit matched = null;
            for (int i = _swatUnits.Count - 1; i >= 0; i--)
            {
                if (_swatUnits[i].CombatActor == actor)
                {
                    matched = _swatUnits[i];
                    _swatUnits.RemoveAt(i);
                    break;
                }
            }

            if (matched != null)
            {
                DisposeSwatUnit(matched);
            }
            else
            {
                actor.gameObject.SetActive(false);
                Destroy(actor.gameObject);
            }

            AddWantedStars(1, "PoliceOfficerDown:" + actor.TargetId);
        }

        private void SetSightState(bool inSight)
        {
            IsPlayerInPoliceSight = inSight;
            if (_lastSightState != inSight)
            {
                _lastSightState = inSight;
                OnPoliceSightChanged?.Invoke(inSight);
            }
        }

        private Vector3 GetPlayerPosition()
        {
            return _playerRig != null ? _playerRig.transform.position : transform.position;
        }

        private static Vector3 ClampToWorld(Vector3 pos)
        {
            float limit = NeonDistrictWorldBuilder.HalfWorldSize - 14f;
            pos.x = Mathf.Clamp(pos.x, -limit, limit);
            pos.z = Mathf.Clamp(pos.z, -limit, limit);
            return pos;
        }

        private static float SampleGroundY(Vector3 pos, Transform ignoreRoot)
        {
            var hits = Physics.RaycastAll(pos + Vector3.up * 3.5f, Vector3.down, 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float bestY = 0f;
            float bestDist = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                var col = hits[i].collider;
                if (col == null) continue;
                if (ignoreRoot != null && col.transform.IsChildOf(ignoreRoot)) continue;
                if (hits[i].normal.y < 0.6f) continue;
                if (hits[i].distance < bestDist)
                {
                    bestDist = hits[i].distance;
                    bestY = hits[i].point.y;
                }
            }
            return bestY;
        }

        private static Light CreateSirenLight(Transform parent, string name, Vector3 localPos, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = 10f;
            light.intensity = 10f;
            light.shadows = LightShadows.None;
            return light;
        }

        private void DetachListeners()
        {
            if (_combatController != null)
            {
                _combatController.OnWeaponFired -= HandlePlayerWeaponFired;
                _combatController.OnTargetHit -= HandlePlayerTargetHit;
            }
            if (_vehicleMountController != null)
            {
                _vehicleMountController.OnVehicleSignatureChanged -= HandleVehicleSignatureChanged;
                _vehicleMountController = null;
            }
        }

        private void OnDestroy()
        {
            DetachListeners();
            ClearAllPursuitUnits();
        }
    }
}
