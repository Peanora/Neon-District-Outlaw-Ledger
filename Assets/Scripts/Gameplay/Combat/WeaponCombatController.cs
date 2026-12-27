using System;
using System.Collections.Generic;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Contracts;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Vehicles;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonDistrict.Gameplay.Combat
{
    public interface ICombatTarget
    {
        string TargetId { get; }
        string FactionTag { get; }
        bool IsAlive { get; }
        Vector3 AimPoint { get; }
        int ApplyCombatDamage(int damage, Vector3 hitPoint, Vector3 hitNormal, string weaponId);
    }

    public sealed class CombatTargetActor : MonoBehaviour, ICombatTarget
    {
        [SerializeField] private string targetId = "target";
        [SerializeField] private string factionTag = "Hostile";
        [SerializeField] private int maxHealth = 100;
        [SerializeField] private float aimHeightOffset = 1.25f;

        public string TargetId => targetId;
        public string FactionTag => factionTag;
        public int MaxHealth => maxHealth;
        public int Health { get; private set; }
        public bool IsAlive => Health > 0;
        public Vector3 AimPoint => transform.position + Vector3.up * aimHeightOffset;
        public int HitCount { get; private set; }
        public string LastWeaponId { get; private set; } = string.Empty;

        public event Action<CombatTargetActor, int, string> OnDamaged;
        public event Action<CombatTargetActor, string> OnDefeated;

        public void Initialize(string id, string faction, int initialMaxHealth, float aimOffset = 1.25f)
        {
            targetId = string.IsNullOrWhiteSpace(id) ? gameObject.name : id;
            factionTag = string.IsNullOrWhiteSpace(faction) ? "Hostile" : faction;
            maxHealth = Mathf.Max(1, initialMaxHealth);
            Health = maxHealth;
            aimHeightOffset = aimOffset;
            HitCount = 0;
            LastWeaponId = string.Empty;
        }

        private void Awake()
        {
            if (Health <= 0)
            {
                Health = Mathf.Max(1, maxHealth);
            }
        }

        public int ApplyCombatDamage(int damage, Vector3 hitPoint, Vector3 hitNormal, string weaponId)
        {
            if (!IsAlive || damage <= 0)
            {
                return 0;
            }

            int prev = Health;
            Health = Mathf.Clamp(Health - damage, 0, maxHealth);
            int applied = prev - Health;
            HitCount++;
            LastWeaponId = weaponId ?? string.Empty;

            OnDamaged?.Invoke(this, applied, LastWeaponId);
            if (Health <= 0)
            {
                OnDefeated?.Invoke(this, LastWeaponId);
            }

            return applied;
        }
    }

    public readonly struct WeaponHitInfo
    {
        public readonly bool DidHit;
        public readonly Vector3 HitPoint;
        public readonly Vector3 HitNormal;
        public readonly string WeaponId;
        public readonly int DamageDealt;
        public readonly ICombatTarget Target;
        public readonly Collider HitCollider;

        public WeaponHitInfo(
            bool didHit,
            Vector3 hitPoint,
            Vector3 hitNormal,
            string weaponId,
            int damageDealt,
            ICombatTarget target,
            Collider hitCollider)
        {
            DidHit = didHit;
            HitPoint = hitPoint;
            HitNormal = hitNormal;
            WeaponId = weaponId ?? string.Empty;
            DamageDealt = damageDealt;
            Target = target;
            HitCollider = hitCollider;
        }
    }

    // Sample after mount ownership and pose updates, align after the follow camera.
    [DefaultExecutionOrder(100)]
    public sealed class WeaponCombatController : MonoBehaviour
    {
        [Header("Combat Feel")]
        [SerializeField] private float reloadDuration = 0.35f;
        [SerializeField] private float recoilRecoverySpeed = 7.5f;
        [SerializeField] private float spreadRecoverySpeed = 4.0f;
        [SerializeField] private float aimSpreadMultiplier = 0.35f;
        [SerializeField] private float defeatAutoRespawnDelay = 0.25f;

        private PlayerCombatModel _combatModel;
        private ThirdPersonPlayerRig _playerRig;
        private RealisticAssetCatalog _assetCatalog;
        private RuntimeFocusState _focusState;
        private UrbanAudioController _audioController;
        private Camera _aimCamera;
        private AudioSource _weaponAudioSource;

        private Transform _weaponMountRoot;
        private Transform _rightHand;
        private WeaponFeedbackPresenter _presenter;
        private bool _aimLoopActive;
        private bool IsDriving => _playerRig && _playerRig.AnimationDriver && _playerRig.AnimationDriver.IsDriving;
        internal bool OnFoot => !_playerRig || (_playerRig.isActiveAndEnabled && !IsDriving);
        private bool CanUseWeapon => isActiveAndEnabled && OnFoot && (_focusState == null || _focusState.IsGameplayInputEnabled);
        public Transform Muzzle { get; private set; }
        public Vector3 MuzzlePosition => Muzzle ? Muzzle.position : GetPlayerChestPosition();
        public float CurrentRecoil => CurrentRecoilPitch;
        public event Action<CombatFeedback> FeedbackPublished;
        private readonly Dictionary<int, GameObject> _slotVisuals = new Dictionary<int, GameObject>();

        private float _fireCooldown;
        private float _reloadTimer;
        private bool _isAiming;
        private bool _defeatHandledForCurrentLife;
        private float _respawnCountdown = -1f;

        public PlayerCombatModel CombatModel => _combatModel;
        public WeaponSlotState ActiveWeapon => _combatModel?.ActiveWeapon;
        public int ActiveWeaponSlot => _combatModel != null ? _combatModel.ActiveSlot : -1;
        public bool IsAiming => _isAiming;
        public bool IsReloading => _reloadTimer > 0f;
        public bool IsDefeated => _combatModel != null && !_combatModel.IsAlive;
        public float CurrentSpread { get; private set; }
        public float CurrentRecoilPitch { get; private set; }
        public float CurrentRecoilYaw { get; private set; }
        public float CameraShakeRemaining { get; private set; }

        public FireWeaponResult LastFireResult { get; private set; }
        public ReloadWeaponResult LastReloadResult { get; private set; }
        public DamageAppliedResult LastPlayerDamageResult { get; private set; }
        public WeaponHitInfo LastHitInfo { get; private set; }

        public int ShotsFiredCount { get; private set; }
        public int HitsLandedCount { get; private set; }
        public int ReloadCount { get; private set; }
        public int WeaponSwitchCount { get; private set; }
        public int GunshotFeedbackCount { get; private set; }
        public int PlayerDamageFeedbackCount { get; private set; }
        public int PlayerDefeatCount { get; private set; }
        public int PlayerRespawnCount { get; private set; }

        public GameObject ActiveWeaponVisual
        {
            get
            {
                return _slotVisuals.TryGetValue(ActiveWeaponSlot, out var go) ? go : null;
            }
        }

        public event Action<FireWeaponResult, WeaponHitInfo> OnWeaponFired;
        public event Action<ReloadWeaponResult> OnWeaponReloaded;
        public event Action<int, WeaponSlotState> OnWeaponSwitched;
        public event Action<WeaponHitInfo> OnTargetHit;
        public event Action<DamageAppliedResult, Vector3, string> OnPlayerDamaged;
        public event Action<DamageAppliedResult, Vector3, string> OnPlayerDefeated;
        public event Action OnPlayerRespawned;

        public void Initialize(
            PlayerCombatModel combatModel,
            ThirdPersonPlayerRig playerRig,
            RealisticAssetCatalog assetCatalog,
            RuntimeFocusState focusState = null,
            UrbanAudioController audioController = null,
            Camera aimCamera = null)
        {
            if (combatModel == null) throw new ArgumentNullException(nameof(combatModel));
            SuspendWeapon();
            _aimLoopActive = false;
            _combatModel = combatModel;
            _playerRig = playerRig;
            _assetCatalog = assetCatalog;
            _focusState = focusState;
            _audioController = audioController;
            _aimCamera = aimCamera != null
                ? aimCamera
                : (_playerRig != null && _playerRig.FollowCamera != null ? _playerRig.FollowCamera : Camera.main);

            if (_weaponAudioSource == null)
            {
                _weaponAudioSource = gameObject.AddComponent<AudioSource>();
                _weaponAudioSource.loop = false;
                _weaponAudioSource.spatialBlend = 0f;
                _weaponAudioSource.volume = 0.65f;
            }

            _fireCooldown = 0f;
            _reloadTimer = 0f;
            _isAiming = false;
            _defeatHandledForCurrentLife = false;
            _respawnCountdown = -1f;
            CurrentSpread = 0f;
            CurrentRecoilPitch = 0f;
            CurrentRecoilYaw = 0f;
            CameraShakeRemaining = 0f;

            BuildWeaponVisuals();
            RefreshActiveWeaponVisual();
            _presenter = GetComponent<WeaponFeedbackPresenter>() ?? gameObject.AddComponent<WeaponFeedbackPresenter>();
            _presenter.Bind(this);
        }

        public void SetReloadDuration(float seconds)
        {
            reloadDuration = Mathf.Max(0f, seconds);
        }

        public void SetDefeatAutoRespawnDelay(float seconds)
        {
            defeatAutoRespawnDelay = Mathf.Max(0f, seconds);
        }

        private void Update()
        {
            // Mount ownership changes in Update, before the seated model follows the car.
            if (OnFoot) SetWeaponVisible(true);
            else SuspendWeapon();
            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                if (_fireCooldown > 0f) _fireCooldown = Mathf.Max(0f, _fireCooldown - dt);
                if (_reloadTimer > 0f) _reloadTimer = Mathf.Max(0f, _reloadTimer - dt);
                if (CameraShakeRemaining > 0f) CameraShakeRemaining = Mathf.Max(0f, CameraShakeRemaining - dt);

                CurrentSpread = Mathf.MoveTowards(CurrentSpread, 0f, spreadRecoverySpeed * dt);
                CurrentRecoilPitch = Mathf.MoveTowards(CurrentRecoilPitch, 0f, recoilRecoverySpeed * dt);
                CurrentRecoilYaw = Mathf.MoveTowards(CurrentRecoilYaw, 0f, recoilRecoverySpeed * dt);
            }

            if (_combatModel == null)
            {
                _isAiming = false;
                return;
            }

            if (_combatModel.IsAlive)
            {
                _defeatHandledForCurrentLife = false;
                _respawnCountdown = -1f;
            }
            else
            {
                _isAiming = false;
                if (!_defeatHandledForCurrentLife)
                {
                    var fatal = LastPlayerDamageResult != null && LastPlayerDamageResult.IsDead
                        ? LastPlayerDamageResult
                        : new DamageAppliedResult { HealthAfter = 0, ArmorAfter = _combatModel.Armor, IsDead = true };
                    HandlePlayerDefeatedInternal(fatal, transform.position, "FatalState");
                }
                else if (_respawnCountdown >= 0f && dt > 0f)
                {
                    _respawnCountdown -= dt;
                    if (_respawnCountdown <= 0f)
                    {
                        ExecuteDefeatSettlementAndRespawn();
                    }
                }
                return;
            }

            if (!CanUseWeapon)
            {
                _isAiming = false;
                if (OnFoot) UpdateAimPose();
                return;
            }

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.digit1Key.wasPressedThisFrame) SwitchWeaponSlot(0);
                else if (kb.digit2Key.wasPressedThisFrame) SwitchWeaponSlot(1);
                else if (kb.digit3Key.wasPressedThisFrame) SwitchWeaponSlot(2);

                if (kb.rKey.wasPressedThisFrame)
                {
                    TryReload();
                }
            }

            var mouse = Mouse.current;
            if (mouse != null)
            {
                _isAiming = mouse.rightButton.isPressed;
                bool wantsFire = mouse.leftButton.wasPressedThisFrame || mouse.leftButton.isPressed;
                if (wantsFire && _fireCooldown <= 0f && !IsReloading)
                {
                    TryFire();
                }
            }
            else
            {
                _isAiming = _playerRig != null && _playerRig.IsAiming;
            }
            UpdateAimPose();
        }

        public bool SwitchWeaponSlot(int slotIndex)
        {
            if (_combatModel == null) return false;
            if (!_combatModel.SwitchWeapon(slotIndex)) return false;

            _reloadTimer = 0f;
            _fireCooldown = 0.08f;
            CurrentSpread = 0f;
            WeaponSwitchCount++;
            RefreshActiveWeaponVisual();
            _audioController?.PlayInteract();
            OnWeaponSwitched?.Invoke(slotIndex, _combatModel.ActiveWeapon);
            return true;
        }

        public bool SwitchWeaponById(string weaponId)
        {
            if (_combatModel == null || !_combatModel.SwitchWeaponById(weaponId)) return false;

            _reloadTimer = 0f;
            _fireCooldown = 0.08f;
            CurrentSpread = 0f;
            WeaponSwitchCount++;
            RefreshActiveWeaponVisual();
            _audioController?.PlayInteract();
            OnWeaponSwitched?.Invoke(_combatModel.ActiveSlot, _combatModel.ActiveWeapon);
            return true;
        }

        public FireWeaponResult TryFire(Vector3? explicitDirection = null)
        {
            if (_combatModel == null || !_combatModel.IsAlive || !CanUseWeapon || IsReloading || _fireCooldown > 0f)
            {
                return new FireWeaponResult { Fired = false, ErrorCode = "WEAPON_BUSY" };
            }

            WeaponSlotState active = _combatModel.ActiveWeapon;
            if (active == null)
            {
                return new FireWeaponResult { Fired = false, ErrorCode = "NO_ACTIVE_WEAPON" };
            }

            FireWeaponResult fireResult = _combatModel.FireActiveWeapon();
            LastFireResult = fireResult;

            if (!fireResult.Fired)
            {
                _fireCooldown = 0.15f;
                _audioController?.PlayUiToggle();
                return fireResult;
            }

            ShotsFiredCount++;
            _fireCooldown = 1f / Mathf.Max(0.5f, (float)active.FireRate);

            float spreadMult = _isAiming ? aimSpreadMultiplier : 1f;
            float baseSpread = (float)active.Spread * spreadMult;
            CurrentSpread = Mathf.Min(0.25f, CurrentSpread + baseSpread + 0.008f * spreadMult);
            CurrentRecoilPitch = Mathf.Min(12f, CurrentRecoilPitch + (float)active.Recoil * spreadMult);
            CurrentRecoilYaw = Mathf.Clamp(CurrentRecoilYaw + ((ShotsFiredCount % 2 == 0 ? 1f : -1f) * (float)active.Recoil * 0.25f), -4f, 4f);
            CameraShakeRemaining = fireResult.IsMeleeAttack ? 0.07f : 0.09f;

            PlayWeaponFireFeedback(fireResult.IsMeleeAttack);
            if (!fireResult.IsMeleeAttack)
                _playerRig?.AnimationDriver?.TryPlayOneShot(IsPistol(active) ? "PistolShoot" : "RifleFire");
            AlignWeapon();
            Vector3 muzzle = MuzzlePosition;

            WeaponHitInfo hitInfo = fireResult.IsMeleeAttack
                ? PerformMeleeAttack(active, fireResult.Damage, explicitDirection)
                : PerformBallisticHitscan(active, fireResult.Damage, explicitDirection);

            LastHitInfo = hitInfo;
            var feedback = new CombatFeedback(active.WeaponId, muzzle, hitInfo, isMelee: fireResult.IsMeleeAttack);
            if (hitInfo.DidHit && hitInfo.Target != null && hitInfo.DamageDealt > 0)
            {
                HitsLandedCount++;
                OnTargetHit?.Invoke(hitInfo);
            }

            FeedbackPublished?.Invoke(feedback);
            OnWeaponFired?.Invoke(fireResult, hitInfo);
            return fireResult;
        }

        public ReloadWeaponResult TryReload()
        {
            if (_combatModel == null || !_combatModel.IsAlive || !CanUseWeapon)
            {
                return new ReloadWeaponResult { Reloaded = false, Reason = "PLAYER_UNAVAILABLE" };
            }

            ReloadWeaponResult result = _combatModel.ReloadActiveWeapon();
            LastReloadResult = result;

            if (result.Reloaded)
            {
                _reloadTimer = reloadDuration;
                ReloadCount++;
                _playerRig?.AnimationDriver?.TryPlayOneShot("PistolReload");
                FeedbackPublished?.Invoke(new CombatFeedback(result.WeaponId, MuzzlePosition, isReload: true));
                _audioController?.PlayInteract();
                OnWeaponReloaded?.Invoke(result);
            }

            return result;
        }

        public DamageAppliedResult ApplyDamageToPlayer(int damage, Vector3 sourcePosition, string sourceName = "")
        {
            if (_combatModel == null)
            {
                return new DamageAppliedResult { IncomingDamage = damage };
            }

            DamageAppliedResult res = _combatModel.TakeDamage(damage);
            LastPlayerDamageResult = res;

            if (damage > 0)
            {
                PlayerDamageFeedbackCount++;
                CameraShakeRemaining = Mathf.Max(CameraShakeRemaining, 0.14f);
                _audioController?.PlayUiToggle();
                OnPlayerDamaged?.Invoke(res, sourcePosition, sourceName ?? string.Empty);
            }

            if (res.IsDead && !_defeatHandledForCurrentLife)
            {
                HandlePlayerDefeatedInternal(res, sourcePosition, sourceName ?? string.Empty);
            }

            return res;
        }

        private void HandlePlayerDefeatedInternal(DamageAppliedResult res, Vector3 sourcePosition, string sourceName)
        {
            _defeatHandledForCurrentLife = true;
            _isAiming = false;
            _reloadTimer = 0f;
            _fireCooldown = 0f;
            PlayerDefeatCount++;

            OnPlayerDefeated?.Invoke(res, sourcePosition, sourceName ?? string.Empty);

            // If an external coordinator already revived the player synchronously, clear defeat latch
            if (_combatModel != null && _combatModel.IsAlive)
            {
                _defeatHandledForCurrentLife = false;
                _respawnCountdown = -1f;
                return;
            }

            _respawnCountdown = Mathf.Max(0f, defeatAutoRespawnDelay);
            if (_respawnCountdown <= 0f)
            {
                ExecuteDefeatSettlementAndRespawn();
            }
        }

        public void ExecuteDefeatSettlementAndRespawn(Vector3? explicitSafehousePosition = null)
        {
            _respawnCountdown = -1f;

            var vehicleMount = FindFirstObjectByType<PlayerVehicleMountController>();
            if (vehicleMount != null && vehicleMount.IsMounted)
            {
                vehicleMount.DismountCurrentVehicle();
            }

            // RULE-40: Settle active contract failure, deposit forfeiture, and involved vehicle impound/repair penalty
            var contractOrchestrator = FindFirstObjectByType<ContractWorldOrchestrator>();
            if (contractOrchestrator != null && contractOrchestrator.HasActiveWorldContract)
            {
                contractOrchestrator.FailActiveContract(
                    "PlayerDefeated",
                    involvedVehiclePenalty: VehicleState.PoliceImpounded);
            }

            var vehicleSpawner = FindFirstObjectByType<VehicleWorldSpawner>();
            vehicleSpawner?.SyncWithRegistry();

            var wantedDirector = FindFirstObjectByType<WantedPursuitDirector>();
            if (wantedDirector != null)
            {
                wantedDirector.ForceClearWanted("PlayerDefeatedRespawn");
            }
            else if (_combatModel != null)
            {
                _combatModel.ClearWanted("PlayerDefeatedRespawn");
            }

            Vector3 safehousePos = explicitSafehousePosition ?? ResolveSafehouseRespawnPosition();
            if (_playerRig != null)
            {
                bool hasController = _playerRig.Controller != null;
                if (hasController) _playerRig.Controller.enabled = false;
                _playerRig.transform.position = safehousePos;
                _playerRig.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                if (_playerRig.CharacterVisualRoot != null)
                {
                    _playerRig.CharacterVisualRoot.gameObject.SetActive(true);
                }
                if (hasController) _playerRig.Controller.enabled = true;
                _playerRig.enabled = true;
                _playerRig.SetCameraAngles(180f, 14f);
            }

            if (_combatModel != null)
            {
                _combatModel.SetHealth(_combatModel.MaxHealth);
            }

            _fireCooldown = 0f;
            _reloadTimer = 0f;
            _isAiming = false;
            _defeatHandledForCurrentLife = false;

            if (_focusState != null && !_focusState.IsGameplayInputEnabled)
            {
                _focusState.CloseAllPanels();
            }

            PlayerRespawnCount++;
            OnPlayerRespawned?.Invoke();
        }

        private static Vector3 ResolveSafehouseRespawnPosition()
        {
            var anchorObj = GameObject.Find("Anchor_" + NeonDistrictWorldBuilder.AnchorSafehouse);
            Vector3 basePos = anchorObj != null
                ? anchorObj.transform.position
                : new Vector3(34f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -30f);

            if (Physics.Raycast(basePos + Vector3.up * 3f, Vector3.down, out var hit, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                basePos.y = hit.point.y + 0.06f;
            }
            return basePos;
        }

        private WeaponHitInfo PerformMeleeAttack(WeaponSlotState weapon, int damage, Vector3? explicitDirection)
        {
            Vector3 origin = GetPlayerChestPosition();
            Vector3 forward = explicitDirection.HasValue && explicitDirection.Value.sqrMagnitude > 0.001f
                ? explicitDirection.Value.normalized
                : GetAimForward();
            float range = Mathf.Max(1.8f, (float)weapon.Range);
            Vector3 sphereCenter = origin + forward * (range * 0.55f);

            var colliders = Physics.OverlapSphere(sphereCenter, range * 0.7f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            ICombatTarget bestTarget = null;
            Collider bestCollider = null;
            float bestDistSqr = float.MaxValue;

            for (int i = 0; i < colliders.Length; i++)
            {
                var col = colliders[i];
                if (col == null || IsSelfCollider(col)) continue;

                var target = col.GetComponentInParent<ICombatTarget>();
                if (target == null || !target.IsAlive) continue;

                float distSqr = (target.AimPoint - origin).sqrMagnitude;
                if (distSqr < bestDistSqr)
                {
                    bestDistSqr = distSqr;
                    bestTarget = target;
                    bestCollider = col;
                }
            }

            if (bestTarget != null)
            {
                Vector3 hitPos = bestTarget.AimPoint;
                int applied = bestTarget.ApplyCombatDamage(damage, hitPos, -forward, weapon.WeaponId);
                return new WeaponHitInfo(true, hitPos, -forward, weapon.WeaponId, applied, bestTarget, bestCollider);
            }

            return new WeaponHitInfo(false, sphereCenter, -forward, weapon.WeaponId, 0, null, null);
        }

        private WeaponHitInfo PerformBallisticHitscan(WeaponSlotState weapon, int damage, Vector3? explicitDirection)
        {
            Vector3 origin;
            Vector3 direction;

            if (explicitDirection.HasValue && explicitDirection.Value.sqrMagnitude > 0.001f)
            {
                origin = GetPlayerChestPosition();
                direction = explicitDirection.Value.normalized;
            }
            else if (_aimCamera != null)
            {
                origin = _aimCamera.transform.position;
                direction = _aimCamera.transform.forward;
            }
            else
            {
                origin = GetPlayerChestPosition();
                direction = GetAimForward();
            }

            float spreadRad = CurrentSpread * (_isAiming ? 0.35f : 0.7f);
            if (spreadRad > 0.0001f && !explicitDirection.HasValue)
            {
                float angle = (ShotsFiredCount * 73 % 360) * Mathf.Deg2Rad;
                Vector3 right = Vector3.Cross(Vector3.up, direction).normalized;
                if (right.sqrMagnitude < 0.001f) right = Vector3.right;
                Vector3 up = Vector3.Cross(direction, right).normalized;
                direction = (direction + (right * Mathf.Cos(angle) + up * Mathf.Sin(angle)) * (spreadRad * 0.25f)).normalized;
            }

            float range = Mathf.Max(5f, (float)weapon.Range);
            RaycastHit[] hits = Physics.RaycastAll(origin, direction, range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            for (int i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                if (hit.collider == null || IsSelfCollider(hit.collider)) continue;

                var target = hit.collider.GetComponentInParent<ICombatTarget>();
                int applied = 0;
                if (target != null && target.IsAlive)
                {
                    applied = target.ApplyCombatDamage(damage, hit.point, hit.normal, weapon.WeaponId);
                }

                return new WeaponHitInfo(true, hit.point, hit.normal, weapon.WeaponId, applied, target, hit.collider);
            }

            return new WeaponHitInfo(false, origin + direction * range, -direction, weapon.WeaponId, 0, null, null);
        }

        private void PlayWeaponFireFeedback(bool isMelee)
        {
            GunshotFeedbackCount++;
            AudioClip clip = isMelee
                ? (_assetCatalog != null ? _assetCatalog.interactClip : null)
                : (_assetCatalog != null ? _assetCatalog.gunshotClip : null);

            if (clip != null && _weaponAudioSource != null)
            {
                _weaponAudioSource.PlayOneShot(clip, isMelee ? 0.6f : 0.72f);
            }
        }

        private static bool IsPistol(WeaponSlotState weapon) =>
            string.Equals(weapon.WeaponType, "Pistol", StringComparison.OrdinalIgnoreCase);

        private void OnDisable() => SuspendWeapon();

        private void SuspendWeapon()
        {
            _isAiming = false;
            if (_aimLoopActive && OnFoot) UpdateAimPose();
            SetWeaponVisible(false);
            if (_presenter) _presenter.ClearEffects(this);
        }

        private void SetWeaponVisible(bool visible)
        {
            if (_weaponMountRoot && _weaponMountRoot.gameObject.activeSelf != visible)
                _weaponMountRoot.gameObject.SetActive(visible);
        }

        private void LateUpdate()
        {
            if (!OnFoot)
            {
                SetWeaponVisible(false);
                return;
            }
            AlignWeapon();
        }

        private void UpdateAimPose()
        {
            var driver = _playerRig ? _playerRig.AnimationDriver : null;
            if (!driver) return;
            if (_isAiming && ActiveWeapon != null && !ActiveWeapon.IsMelee)
                _aimLoopActive = driver.TrySetLoop(IsPistol(ActiveWeapon) ? "PistolIdle" : "RifleAimIdle");
            else if (_aimLoopActive || (_isAiming && driver.CurrentAction == "RifleAimIdle"))
            {
                _aimLoopActive = false;
                driver.TrySetLoop(!_playerRig.IsGrounded ? "Jump" :
                    _playerRig.IsCrouching ? (_playerRig.CurrentSpeed > .2f ? "CrouchWalk" : "CrouchIdle") :
                    _playerRig.CurrentSpeed > 5.5f ? "Run" : _playerRig.CurrentSpeed > .25f ? "Walk" : "Idle");
            }
        }

        private void AlignWeapon()
        {
            if (!_weaponMountRoot || ActiveWeapon == null) return;
            var root = _playerRig && _playerRig.CharacterVisualRoot ? _playerRig.CharacterVisualRoot : transform;
            Vector3 forward = _isAiming ? GetAimForward() : root.forward;
            var rotation = Quaternion.LookRotation(forward, Vector3.up);
            if (_rightHand)
            {
                var grip = ActiveWeapon.IsMelee ? new Vector3(.01f, -.025f, .045f) :
                    IsPistol(ActiveWeapon) ? new Vector3(.005f, -.012f, .055f) : new Vector3(.015f, -.018f, .07f);
                _weaponMountRoot.position = _rightHand.position + rotation * grip;
            }
            _weaponMountRoot.rotation = rotation * (ActiveWeapon.IsMelee ? Quaternion.Euler(-55, 0, 8) :
                IsPistol(ActiveWeapon) ? Quaternion.Euler(-2, 0, -3) : Quaternion.identity);
        }

        private void BuildWeaponVisuals()
        {
            foreach (var kv in _slotVisuals)
            {
                if (!kv.Value) continue;
                kv.Value.SetActive(false);
                Destroy(kv.Value);
            }
            _slotVisuals.Clear();

            Transform parent = _playerRig != null && _playerRig.CharacterVisualRoot != null
                ? _playerRig.CharacterVisualRoot
                : (_playerRig != null ? _playerRig.transform : transform);

            // The driver resolves the humanoid RightHand and swat:RightHand fallback.
            _rightHand = _playerRig ? _playerRig.AnimationDriver?.RightHand : null;
            if (!_weaponMountRoot) _weaponMountRoot = new GameObject("WeaponMountSocket").transform;
            _weaponMountRoot.SetParent(_rightHand ? _rightHand : parent, false);
            _weaponMountRoot.localPosition = _rightHand ? Vector3.zero : new Vector3(.28f, 1.28f, .36f);
            _weaponMountRoot.rotation = Quaternion.identity;
            _weaponMountRoot.localScale = Vector3.one;
            float scale = Mathf.Abs(_weaponMountRoot.lossyScale.x);
            if (scale > .00001f) _weaponMountRoot.localScale = Vector3.one / scale;

            if (_combatModel == null || _assetCatalog == null) return;

            var weapons = _combatModel.Weapons;
            for (int i = 0; i < weapons.Count; i++)
            {
                var wpn = weapons[i];
                GameObject prefab = ResolveWeaponPrefab(wpn);
                if (prefab == null) continue;

                // Measure in world units before parenting, even when the seated rig is hidden.
                var grip = new GameObject("WeaponVisual_" + wpn.WeaponId);
                var inst = Instantiate(prefab, grip.transform);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;

                foreach (var col in inst.GetComponentsInChildren<Collider>(true))
                {
                    col.enabled = false;
                }
                foreach (var body in inst.GetComponentsInChildren<Rigidbody>(true))
                {
                    body.isKinematic = true;
                    body.detectCollisions = false;
                }

                var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(inst);
                float maxDim = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                float targetLen = wpn.IsMelee ? .82f : IsPistol(wpn) ? .32f : .86f;
                if (maxDim > 0.001f)
                {
                    inst.transform.localScale *= targetLen / maxDim;
                    if (bounds.size.x == maxDim) inst.transform.localRotation = Quaternion.Euler(0, -90, 0);
                    else if (bounds.size.y == maxDim) inst.transform.localRotation = Quaternion.Euler(90, 0, 0);
                    bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(inst);
                    var center = wpn.IsMelee ? new Vector3(0, 0, .31f) :
                        IsPistol(wpn) ? new Vector3(0, .035f, .085f) : new Vector3(0, .04f, .14f);
                    inst.transform.position += grip.transform.TransformPoint(center) - bounds.center;
                    var muzzle = new GameObject("Muzzle").transform;
                    muzzle.SetParent(grip.transform, false);
                    muzzle.localPosition = center + Vector3.forward * (targetLen * .5f)
                        + Vector3.up * (wpn.IsMelee ? 0 : bounds.size.y * .25f);
                }

                grip.SetActive(false);
                grip.transform.SetParent(_weaponMountRoot, false);
                _slotVisuals[wpn.SlotIndex] = grip;
            }
        }

        private GameObject ResolveWeaponPrefab(WeaponSlotState wpn)
        {
            if (_assetCatalog == null || wpn == null) return null;
            if (wpn.IsMelee || string.Equals(wpn.WeaponType, "Melee", StringComparison.OrdinalIgnoreCase))
            {
                return _assetCatalog.meleeBatPrefab;
            }
            if (string.Equals(wpn.WeaponType, "Pistol", StringComparison.OrdinalIgnoreCase))
            {
                return _assetCatalog.pistolPrefab;
            }
            return _assetCatalog.riflePrefab;
        }

        private void RefreshActiveWeaponVisual()
        {
            SetWeaponVisible(isActiveAndEnabled && OnFoot);
            int activeSlot = ActiveWeaponSlot;
            Muzzle = ActiveWeaponVisual ? ActiveWeaponVisual.transform.Find("Muzzle") : null;
            AlignWeapon();
            foreach (var kv in _slotVisuals)
            {
                if (kv.Value != null)
                {
                    kv.Value.SetActive(kv.Key == activeSlot);
                }
            }
        }

        private Vector3 GetPlayerChestPosition()
        {
            Transform t = _playerRig != null ? _playerRig.transform : transform;
            return t.position + Vector3.up * 1.32f;
        }

        private Vector3 GetAimForward()
        {
            if (_aimCamera != null)
            {
                return _aimCamera.transform.forward;
            }
            Transform t = _playerRig != null && _playerRig.CharacterVisualRoot != null
                ? _playerRig.CharacterVisualRoot
                : (_playerRig != null ? _playerRig.transform : transform);
            return t.forward;
        }

        private bool IsSelfCollider(Collider col)
        {
            if (col == null) return true;
            if (col.transform.IsChildOf(transform)) return true;
            if (_playerRig != null && col.transform.IsChildOf(_playerRig.transform)) return true;
            return false;
        }

        private void OnDestroy()
        {
            if (_presenter) _presenter.Unbind(this);
            if (_weaponMountRoot) Destroy(_weaponMountRoot.gameObject);
            _slotVisuals.Clear();
        }
    }
}
