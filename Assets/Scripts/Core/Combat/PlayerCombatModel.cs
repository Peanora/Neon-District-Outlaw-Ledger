using System;
using System.Collections.Generic;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Combat
{
    public sealed class WeaponSlotState
    {
        public int SlotIndex { get; internal set; }
        public string WeaponId { get; internal set; }
        public string DisplayName { get; internal set; }
        public string WeaponType { get; internal set; }
        public int MagazineSize { get; internal set; }
        public int MagazineAmmo { get; internal set; }
        public int MaxReserveAmmo { get; internal set; }
        public int ReserveAmmo { get; internal set; }
        public int Damage { get; internal set; }
        public double FireRate { get; internal set; }
        public double Recoil { get; internal set; }
        public double Spread { get; internal set; }
        public double Range { get; internal set; }

        public bool IsMelee
        {
            get
            {
                return MagazineSize <= 0
                    || string.Equals(WeaponType, "Melee", StringComparison.OrdinalIgnoreCase);
            }
        }

        public WeaponSlotState Clone()
        {
            return new WeaponSlotState
            {
                SlotIndex = SlotIndex,
                WeaponId = WeaponId,
                DisplayName = DisplayName,
                WeaponType = WeaponType,
                MagazineSize = MagazineSize,
                MagazineAmmo = MagazineAmmo,
                MaxReserveAmmo = MaxReserveAmmo,
                ReserveAmmo = ReserveAmmo,
                Damage = Damage,
                FireRate = FireRate,
                Recoil = Recoil,
                Spread = Spread,
                Range = Range
            };
        }
    }

    public sealed class FireWeaponResult
    {
        public bool Fired { get; set; }
        public bool IsMeleeAttack { get; set; }
        public string WeaponId { get; set; }
        public int Damage { get; set; }
        public int AmmoConsumed { get; set; }
        public int MagazineAmmoAfter { get; set; }
        public int ReserveAmmoAfter { get; set; }
        public string ErrorCode { get; set; }
    }

    public sealed class ReloadWeaponResult
    {
        public bool Reloaded { get; set; }
        public string WeaponId { get; set; }
        public int LoadedIntoMag { get; set; }
        public int DeductedFromReserve { get; set; }
        public int MagazineAmmoAfter { get; set; }
        public int ReserveAmmoAfter { get; set; }
        public string Reason { get; set; }
    }

    public sealed class DamageAppliedResult
    {
        public int IncomingDamage { get; set; }
        public int ArmorAbsorbed { get; set; }
        public int HealthLost { get; set; }
        public int ArmorAfter { get; set; }
        public int HealthAfter { get; set; }
        public bool IsDead { get; set; }
    }

    public sealed class PlayerCombatModel
    {
        private readonly ExternalConfigCatalog _catalog;
        private readonly AccountLedger _ledger;
        private readonly DomainEventLog _eventLog;
        private readonly List<WeaponSlotState> _weapons = new List<WeaponSlotState>();

        public int MaxHealth { get; private set; }
        public int MaxArmor { get; private set; }
        public int MinWantedLevel { get; private set; }
        public int MaxWantedLevel { get; private set; }
        public double WantedDecaySecondsPerStar { get; private set; }

        public int Health { get; private set; }
        public int Armor { get; private set; }
        public int WantedLevel { get; private set; }
        public double WantedCooldownRemaining { get; private set; }
        public int ActiveSlot { get; private set; }

        public bool IsAlive
        {
            get { return Health > 0; }
        }

        public WeaponSlotState ActiveWeapon
        {
            get
            {
                if (ActiveSlot < 0 || ActiveSlot >= _weapons.Count)
                {
                    return null;
                }
                return _weapons[ActiveSlot].Clone();
            }
        }

        public IReadOnlyList<WeaponSlotState> Weapons
        {
            get
            {
                var copy = new List<WeaponSlotState>(_weapons.Count);
                for (int i = 0; i < _weapons.Count; i++)
                {
                    copy.Add(_weapons[i].Clone());
                }
                return copy.AsReadOnly();
            }
        }

        public PlayerCombatModel(
            ExternalConfigCatalog catalog = null,
            AccountLedger ledger = null,
            DomainEventLog eventLog = null,
            bool equipDefaultWeapons = true)
        {
            _catalog = catalog;
            _ledger = ledger;
            _eventLog = eventLog ?? (ledger != null ? ledger.EventLog : null);

            if (catalog != null && catalog.Data != null && catalog.Data.Limits != null)
            {
                MaxHealth = Math.Max(1, catalog.Data.Limits.MaxHealth);
                MaxArmor = Math.Max(0, catalog.Data.Limits.MaxArmor);
                MinWantedLevel = Math.Max(0, catalog.Data.Limits.MinWantedLevel);
                MaxWantedLevel = Math.Max(5, catalog.Data.Limits.MaxWantedLevel);
                WantedDecaySecondsPerStar = Math.Max(1.0, catalog.Data.Limits.WantedDecaySecondsPerStar);
            }
            else
            {
                MaxHealth = 100;
                MaxArmor = 100;
                MinWantedLevel = 0;
                MaxWantedLevel = 5;
                WantedDecaySecondsPerStar = 25.0;
            }

            Health = MaxHealth;
            Armor = MaxArmor;
            WantedLevel = MinWantedLevel;
            WantedCooldownRemaining = 0.0;
            ActiveSlot = -1;

            if (equipDefaultWeapons && catalog != null && catalog.Data != null)
            {
                for (int i = 0; i < catalog.Data.Weapons.Count; i++)
                {
                    WeaponConfig cfg = catalog.Data.Weapons[i];
                    int initialReserve = cfg.MagazineSize > 0
                        ? Clamp(cfg.MagazineSize * 2, 0, cfg.MaxReserveAmmo)
                        : 0;
                    EquipWeapon(cfg, cfg.MagazineSize, initialReserve);
                }
            }
        }

        public int EquipWeapon(WeaponConfig cfg, int initialMagAmmo, int initialReserveAmmo)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");

            int cap = Math.Max(0, cfg.MagazineSize);
            int maxReserve = Math.Max(0, cfg.MaxReserveAmmo);
            var slot = new WeaponSlotState
            {
                SlotIndex = _weapons.Count,
                WeaponId = cfg.Id,
                DisplayName = cfg.DisplayName,
                WeaponType = cfg.WeaponType,
                MagazineSize = cap,
                MagazineAmmo = Clamp(initialMagAmmo, 0, cap),
                MaxReserveAmmo = maxReserve,
                ReserveAmmo = Clamp(initialReserveAmmo, 0, maxReserve),
                Damage = cfg.Damage,
                FireRate = cfg.FireRate,
                Recoil = cfg.Recoil,
                Spread = cfg.Spread,
                Range = cfg.Range
            };

            _weapons.Add(slot);
            if (ActiveSlot < 0)
            {
                ActiveSlot = 0;
            }
            return slot.SlotIndex;
        }

        public bool SwitchWeapon(int slot)
        {
            if (slot < 0 || slot >= _weapons.Count)
            {
                return false;
            }
            ActiveSlot = slot;
            return true;
        }

        public bool SwitchWeaponById(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId))
            {
                return false;
            }
            for (int i = 0; i < _weapons.Count; i++)
            {
                if (string.Equals(_weapons[i].WeaponId, weaponId, StringComparison.Ordinal))
                {
                    ActiveSlot = i;
                    return true;
                }
            }
            return false;
        }

        public FireWeaponResult FireActiveWeapon()
        {
            if (ActiveSlot < 0 || ActiveSlot >= _weapons.Count)
            {
                return new FireWeaponResult
                {
                    Fired = false,
                    ErrorCode = "NO_ACTIVE_WEAPON"
                };
            }

            WeaponSlotState wpn = _weapons[ActiveSlot];
            if (wpn.IsMelee)
            {
                return new FireWeaponResult
                {
                    Fired = true,
                    IsMeleeAttack = true,
                    WeaponId = wpn.WeaponId,
                    Damage = wpn.Damage,
                    AmmoConsumed = 0,
                    MagazineAmmoAfter = 0,
                    ReserveAmmoAfter = 0,
                    ErrorCode = string.Empty
                };
            }

            if (wpn.MagazineAmmo <= 0)
            {
                return new FireWeaponResult
                {
                    Fired = false,
                    IsMeleeAttack = false,
                    WeaponId = wpn.WeaponId,
                    Damage = 0,
                    AmmoConsumed = 0,
                    MagazineAmmoAfter = wpn.MagazineAmmo,
                    ReserveAmmoAfter = wpn.ReserveAmmo,
                    ErrorCode = "MAGAZINE_EMPTY"
                };
            }

            wpn.MagazineAmmo = Clamp(wpn.MagazineAmmo - 1, 0, wpn.MagazineSize);
            return new FireWeaponResult
            {
                Fired = true,
                IsMeleeAttack = false,
                WeaponId = wpn.WeaponId,
                Damage = wpn.Damage,
                AmmoConsumed = 1,
                MagazineAmmoAfter = wpn.MagazineAmmo,
                ReserveAmmoAfter = wpn.ReserveAmmo,
                ErrorCode = string.Empty
            };
        }

        public ReloadWeaponResult ReloadActiveWeapon()
        {
            if (ActiveSlot < 0 || ActiveSlot >= _weapons.Count)
            {
                return new ReloadWeaponResult
                {
                    Reloaded = false,
                    LoadedIntoMag = 0,
                    DeductedFromReserve = 0,
                    Reason = "NO_ACTIVE_WEAPON"
                };
            }

            WeaponSlotState wpn = _weapons[ActiveSlot];
            if (wpn.IsMelee)
            {
                return new ReloadWeaponResult
                {
                    Reloaded = false,
                    WeaponId = wpn.WeaponId,
                    LoadedIntoMag = 0,
                    DeductedFromReserve = 0,
                    MagazineAmmoAfter = wpn.MagazineAmmo,
                    ReserveAmmoAfter = wpn.ReserveAmmo,
                    Reason = "MELEE_WEAPON"
                };
            }

            int needed = wpn.MagazineSize - wpn.MagazineAmmo;
            if (needed <= 0)
            {
                return new ReloadWeaponResult
                {
                    Reloaded = false,
                    WeaponId = wpn.WeaponId,
                    LoadedIntoMag = 0,
                    DeductedFromReserve = 0,
                    MagazineAmmoAfter = wpn.MagazineAmmo,
                    ReserveAmmoAfter = wpn.ReserveAmmo,
                    Reason = "MAGAZINE_FULL"
                };
            }

            if (wpn.ReserveAmmo <= 0)
            {
                return new ReloadWeaponResult
                {
                    Reloaded = false,
                    WeaponId = wpn.WeaponId,
                    LoadedIntoMag = 0,
                    DeductedFromReserve = 0,
                    MagazineAmmoAfter = wpn.MagazineAmmo,
                    ReserveAmmoAfter = wpn.ReserveAmmo,
                    Reason = "NO_RESERVE_AMMO"
                };
            }

            int transfer = Math.Min(needed, wpn.ReserveAmmo);
            wpn.MagazineAmmo += transfer;
            wpn.ReserveAmmo -= transfer;

            return new ReloadWeaponResult
            {
                Reloaded = true,
                WeaponId = wpn.WeaponId,
                LoadedIntoMag = transfer,
                DeductedFromReserve = transfer,
                MagazineAmmoAfter = wpn.MagazineAmmo,
                ReserveAmmoAfter = wpn.ReserveAmmo,
                Reason = "RELOADED"
            };
        }

        public void SetWeaponAmmo(int slot, int magazineAmmo, int reserveAmmo)
        {
            if (slot < 0 || slot >= _weapons.Count)
            {
                throw new ArgumentOutOfRangeException("slot");
            }
            WeaponSlotState wpn = _weapons[slot];
            wpn.MagazineAmmo = Clamp(magazineAmmo, 0, wpn.MagazineSize);
            wpn.ReserveAmmo = Clamp(reserveAmmo, 0, wpn.MaxReserveAmmo);
        }

        public int AddReserveAmmo(int slot, int amount)
        {
            if (slot < 0 || slot >= _weapons.Count || amount <= 0)
            {
                return 0;
            }
            WeaponSlotState wpn = _weapons[slot];
            if (wpn.IsMelee)
            {
                return 0;
            }

            int before = wpn.ReserveAmmo;
            wpn.ReserveAmmo = Clamp(wpn.ReserveAmmo + amount, 0, wpn.MaxReserveAmmo);
            return wpn.ReserveAmmo - before;
        }

        public LedgerResult PurchaseAmmoMagazines(
            int slot,
            int magazineCount,
            AccountType paymentAccount,
            string idempotencyKey)
        {
            if (_ledger == null)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "No ledger attached to PlayerCombatModel.");
            }
            if (slot < 0 || slot >= _weapons.Count || magazineCount <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Invalid weapon slot or magazine count.");
            }

            WeaponSlotState wpn = _weapons[slot];
            WeaponConfig cfg;
            if (wpn.IsMelee || _catalog == null || !_catalog.TryGetWeapon(wpn.WeaponId, out cfg) || cfg.AmmoPricePerMag <= 0)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Weapon does not support ammo purchase.");
            }

            long totalCost = cfg.AmmoPricePerMag * magazineCount;
            LedgerResult res = _ledger.RecordExpense(
                paymentAccount,
                totalCost,
                TransactionPurpose.AmmoPurchase,
                idempotencyKey,
                "Buy ammo for " + wpn.WeaponId);
            if (res.Ok && !res.IsIdempotentReplay)
            {
                AddReserveAmmo(slot, wpn.MagazineSize * magazineCount);
            }
            return res;
        }

        public LedgerResult PurchaseArmorItem(string armorItemId, AccountType paymentAccount, string idempotencyKey)
        {
            if (_ledger == null)
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAccount, "No ledger attached to PlayerCombatModel.");
            }
            ArmorItemConfig cfg;
            if (_catalog == null || !_catalog.TryGetArmorItem(armorItemId, out cfg))
            {
                return LedgerResult.Failure(LedgerErrors.InvalidAmount, "Unknown armor item: " + armorItemId);
            }

            LedgerResult res = _ledger.RecordExpense(
                paymentAccount,
                cfg.Price,
                TransactionPurpose.ArmorPurchase,
                idempotencyKey,
                "Buy armor " + cfg.Id);
            if (res.Ok && !res.IsIdempotentReplay)
            {
                RestoreArmor(cfg.ArmorRestore);
            }
            return res;
        }

        public void SetHealth(int value)
        {
            Health = Clamp(value, 0, MaxHealth);
        }

        public void SetArmor(int value)
        {
            Armor = Clamp(value, 0, MaxArmor);
        }

        public void Heal(int amount)
        {
            if (amount <= 0) return;
            Health = Clamp(Health + amount, 0, MaxHealth);
        }

        public void RestoreArmor(int amount)
        {
            if (amount <= 0) return;
            Armor = Clamp(Armor + amount, 0, MaxArmor);
        }

        public DamageAppliedResult TakeDamage(int amount)
        {
            if (amount <= 0)
            {
                return new DamageAppliedResult
                {
                    IncomingDamage = 0,
                    ArmorAbsorbed = 0,
                    HealthLost = 0,
                    ArmorAfter = Armor,
                    HealthAfter = Health,
                    IsDead = !IsAlive
                };
            }

            int armorAbsorbed = Math.Min(Armor, amount);
            Armor = Clamp(Armor - armorAbsorbed, 0, MaxArmor);

            int remaining = amount - armorAbsorbed;
            int prevHealth = Health;
            Health = Clamp(Health - remaining, 0, MaxHealth);
            int healthLost = prevHealth - Health;

            return new DamageAppliedResult
            {
                IncomingDamage = amount,
                ArmorAbsorbed = armorAbsorbed,
                HealthLost = healthLost,
                ArmorAfter = Armor,
                HealthAfter = Health,
                IsDead = !IsAlive
            };
        }

        public int AddWantedHeat(int starDelta, string reason = "")
        {
            if (starDelta == 0)
            {
                return WantedLevel;
            }

            int previous = WantedLevel;
            int updated = Clamp(previous + starDelta, MinWantedLevel, MaxWantedLevel);
            WantedLevel = updated;

            if (WantedLevel > MinWantedLevel)
            {
                WantedCooldownRemaining = WantedDecaySecondsPerStar;
            }
            else
            {
                WantedCooldownRemaining = 0.0;
            }

            if (updated != previous)
            {
                LogWantedEvent(previous, updated, reason);
            }

            return WantedLevel;
        }

        public int TickWantedCooldown(double deltaSeconds, bool outOfPoliceSight = true)
        {
            if (deltaSeconds <= 0.0 || WantedLevel <= MinWantedLevel)
            {
                return WantedLevel;
            }

            if (!outOfPoliceSight)
            {
                WantedCooldownRemaining = WantedDecaySecondsPerStar;
                return WantedLevel;
            }

            WantedCooldownRemaining -= deltaSeconds;
            while (WantedCooldownRemaining <= 0.0 && WantedLevel > MinWantedLevel)
            {
                int previous = WantedLevel;
                WantedLevel = Clamp(WantedLevel - 1, MinWantedLevel, MaxWantedLevel);
                LogWantedEvent(previous, WantedLevel, "WantedCooldownDecay");

                if (WantedLevel > MinWantedLevel)
                {
                    WantedCooldownRemaining += WantedDecaySecondsPerStar;
                }
                else
                {
                    WantedCooldownRemaining = 0.0;
                }
            }

            return WantedLevel;
        }

        public void ClearWanted(string reason = "Cleared")
        {
            if (WantedLevel == MinWantedLevel)
            {
                WantedCooldownRemaining = 0.0;
                return;
            }

            int previous = WantedLevel;
            WantedLevel = MinWantedLevel;
            WantedCooldownRemaining = 0.0;
            LogWantedEvent(previous, WantedLevel, reason);
        }

        public bool VerifyBounds()
        {
            if (Health < 0 || Health > MaxHealth) return false;
            if (Armor < 0 || Armor > MaxArmor) return false;
            if (WantedLevel < MinWantedLevel || WantedLevel > MaxWantedLevel) return false;

            for (int i = 0; i < _weapons.Count; i++)
            {
                WeaponSlotState wpn = _weapons[i];
                if (wpn.MagazineAmmo < 0 || wpn.MagazineAmmo > wpn.MagazineSize) return false;
                if (wpn.ReserveAmmo < 0 || wpn.ReserveAmmo > wpn.MaxReserveAmmo) return false;
            }

            return true;
        }

        private void LogWantedEvent(int previousLevel, int newLevel, string reason)
        {
            if (_eventLog == null)
            {
                return;
            }

            var meta = new Dictionary<string, string>
            {
                { "previousWantedLevel", previousLevel.ToString() },
                { "newWantedLevel", newLevel.ToString() }
            };
            _eventLog.Append(
                DomainEventType.WantedLevelChanged,
                "player",
                string.Empty,
                null,
                null,
                TransactionPurpose.General,
                newLevel - previousLevel,
                0,
                newLevel,
                string.Empty,
                reason ?? string.Empty,
                meta);
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
