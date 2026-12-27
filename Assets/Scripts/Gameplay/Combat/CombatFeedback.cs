using UnityEngine;

namespace NeonDistrict.Gameplay.Combat
{
    public readonly struct CombatFeedback
    {
        public string WeaponId { get; }
        public bool IsReload { get; }
        public bool IsMelee { get; }
        public bool Fired => !IsReload && !string.IsNullOrEmpty(WeaponId);
        public bool IsShot => Fired && !IsMelee;
        public bool Reloaded => IsReload;
        public bool DidHit { get; }
        public bool HitEnemy { get; }
        public int ActualDamage { get; }
        public bool KnockedDown { get; }
        public Vector3 HitPoint { get; }
        public Vector3 HitNormal { get; }
        public Vector3 MuzzlePosition { get; }

        public CombatFeedback(string weaponId, Vector3 muzzlePosition, WeaponHitInfo hit = default,
            bool isReload = false, bool isMelee = false)
        {
            WeaponId = weaponId;
            MuzzlePosition = muzzlePosition;
            IsReload = isReload;
            IsMelee = isMelee;
            DidHit = !isReload && !string.IsNullOrEmpty(weaponId) && hit.DidHit;
            HitPoint = isReload ? muzzlePosition : hit.HitPoint;
            HitNormal = DidHit ? hit.HitNormal.normalized : Vector3.zero;
            bool damagedEnemy = DidHit && hit.DamageDealt > 0 && IsEnemy(hit.Target?.FactionTag);
            HitEnemy = damagedEnemy;
            ActualDamage = damagedEnemy ? hit.DamageDealt : 0;
            KnockedDown = damagedEnemy && !hit.Target.IsAlive;
        }

        private static bool IsEnemy(string faction)
        {
            const System.StringComparison comparison = System.StringComparison.OrdinalIgnoreCase;
            return string.Equals(faction, "Hostile", comparison) || string.Equals(faction, "Police", comparison) ||
                   string.Equals(faction, "SyndicateGuard", comparison) || string.Equals(faction, "Enemy", comparison);
        }
    }
}
