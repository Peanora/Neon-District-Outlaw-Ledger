using System.IO;
using NUnit.Framework;
using NeonDistrict.Core.Combat;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Economy;
using NeonDistrict.Core.Events;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Tests
{
    [TestFixture]
    public class CombatAndAmmoConservationTests
    {
        private static ExternalConfigCatalog LoadCatalog()
        {
            string path = Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets", "StreamingAssets", "Config", "game_catalog.json");
            return ExternalConfigCatalog.LoadFromFile(path);
        }

        [Test]
        public void PlayerCombatModel_StrictlyClampsHealthArmorAmmoAndWantedBounds()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var model = new PlayerCombatModel(catalog, null, eventLog);

            model.SetHealth(999);
            Assert.AreEqual(model.MaxHealth, model.Health);
            model.SetHealth(-50);
            Assert.AreEqual(0, model.Health);
            Assert.IsFalse(model.IsAlive);

            model.Heal(500);
            Assert.AreEqual(model.MaxHealth, model.Health);

            model.SetArmor(999);
            Assert.AreEqual(model.MaxArmor, model.Armor);
            DamageAppliedResult dmg = model.TakeDamage(140);
            Assert.AreEqual(100, dmg.ArmorAbsorbed);
            Assert.AreEqual(40, dmg.HealthLost);
            Assert.AreEqual(0, model.Armor);
            Assert.AreEqual(60, model.Health);
            Assert.IsFalse(dmg.IsDead);

            DamageAppliedResult lethal = model.TakeDamage(200);
            Assert.AreEqual(0, model.Health);
            Assert.IsTrue(lethal.IsDead);

            model.SetWeaponAmmo(0, 999, 9999);
            Assert.AreEqual(30, model.ActiveWeapon.MagazineAmmo);
            Assert.AreEqual(180, model.ActiveWeapon.ReserveAmmo);

            model.SetWeaponAmmo(0, -10, -20);
            Assert.AreEqual(0, model.ActiveWeapon.MagazineAmmo);
            Assert.AreEqual(0, model.ActiveWeapon.ReserveAmmo);

            Assert.AreEqual(5, model.AddWantedHeat(99, "Extreme crime"));
            Assert.AreEqual(0, model.AddWantedHeat(-99, "Full clear"));
            Assert.IsTrue(model.VerifyBounds());
        }

        [Test]
        public void PlayerCombatModel_ReloadStrictlyConservesAmmoAcrossEdgeCases()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var model = new PlayerCombatModel(catalog);

            // Slot 0 = AK-47 (30 mag, 60 initial reserve)
            Assert.IsTrue(model.SwitchWeapon(0));
            ReloadWeaponResult fullMagReload = model.ReloadActiveWeapon();
            Assert.IsFalse(fullMagReload.Reloaded);
            Assert.AreEqual(0, fullMagReload.LoadedIntoMag);
            Assert.AreEqual(0, fullMagReload.DeductedFromReserve);

            // Fire 12 rounds
            for (int i = 0; i < 12; i++)
            {
                FireWeaponResult shot = model.FireActiveWeapon();
                Assert.IsTrue(shot.Fired);
                Assert.AreEqual(1, shot.AmmoConsumed);
            }
            Assert.AreEqual(18, model.ActiveWeapon.MagazineAmmo);
            int totalBefore = model.ActiveWeapon.MagazineAmmo + model.ActiveWeapon.ReserveAmmo;

            ReloadWeaponResult partialReload = model.ReloadActiveWeapon();
            Assert.IsTrue(partialReload.Reloaded);
            Assert.AreEqual(12, partialReload.LoadedIntoMag);
            Assert.AreEqual(partialReload.LoadedIntoMag, partialReload.DeductedFromReserve);
            Assert.AreEqual(30, partialReload.MagazineAmmoAfter);
            Assert.AreEqual(48, partialReload.ReserveAmmoAfter);
            Assert.AreEqual(totalBefore, partialReload.MagazineAmmoAfter + partialReload.ReserveAmmoAfter);

            // Partial reserve smaller than missing mag rounds
            model.SetWeaponAmmo(0, 10, 7);
            ReloadWeaponResult shortReserveReload = model.ReloadActiveWeapon();
            Assert.IsTrue(shortReserveReload.Reloaded);
            Assert.AreEqual(7, shortReserveReload.LoadedIntoMag);
            Assert.AreEqual(7, shortReserveReload.DeductedFromReserve);
            Assert.AreEqual(17, shortReserveReload.MagazineAmmoAfter);
            Assert.AreEqual(0, shortReserveReload.ReserveAmmoAfter);

            // Zero reserve returns zero change
            ReloadWeaponResult emptyReserveReload = model.ReloadActiveWeapon();
            Assert.IsFalse(emptyReserveReload.Reloaded);
            Assert.AreEqual(0, emptyReserveReload.LoadedIntoMag);
            Assert.AreEqual(0, emptyReserveReload.DeductedFromReserve);
            Assert.AreEqual(17, model.ActiveWeapon.MagazineAmmo);
            Assert.AreEqual(0, model.ActiveWeapon.ReserveAmmo);

            // Empty mag cannot fire
            model.SetWeaponAmmo(0, 0, 0);
            Assert.IsFalse(model.FireActiveWeapon().Fired);

            // Melee slot (slot 2 = baseball bat) fires with 0 ammo and reload returns 0 change
            Assert.IsTrue(model.SwitchWeapon(2));
            FireWeaponResult meleeHit = model.FireActiveWeapon();
            Assert.IsTrue(meleeHit.Fired);
            Assert.IsTrue(meleeHit.IsMeleeAttack);
            Assert.AreEqual(0, meleeHit.AmmoConsumed);
            ReloadWeaponResult meleeReload = model.ReloadActiveWeapon();
            Assert.IsFalse(meleeReload.Reloaded);
            Assert.AreEqual(0, meleeReload.LoadedIntoMag);
            Assert.AreEqual(0, meleeReload.DeductedFromReserve);

            Assert.IsFalse(model.SwitchWeapon(-1));
            Assert.IsFalse(model.SwitchWeapon(99));
            Assert.IsTrue(model.VerifyBounds());
        }

        [Test]
        public void PlayerCombatModel_WantedHeatAndCooldown_DecayOnlyOutOfSightAndLogEvents()
        {
            ExternalConfigCatalog catalog = LoadCatalog();
            var eventLog = new DomainEventLog();
            var ledger = new AccountLedger(catalog.Data.InitialEconomy, catalog, eventLog);
            var model = new PlayerCombatModel(catalog, ledger, eventLog);

            Assert.AreEqual(3, model.AddWantedHeat(3, "Gunfight with police"));
            Assert.AreEqual(1, eventLog.GetEventsByType(DomainEventType.WantedLevelChanged).Count);

            // In police sight: cooldown resets, no star decay
            Assert.AreEqual(3, model.TickWantedCooldown(20.0, true));
            Assert.AreEqual(3, model.TickWantedCooldown(5.0, false));
            Assert.AreEqual(model.WantedDecaySecondsPerStar, model.WantedCooldownRemaining, 0.0001);

            // Out of police sight for 25s -> drops 1 star
            Assert.AreEqual(2, model.TickWantedCooldown(25.0, true));
            // Out of police sight for 60s -> drops remaining 2 stars to 0
            Assert.AreEqual(0, model.TickWantedCooldown(60.0, true));
            Assert.AreEqual(0.0, model.WantedCooldownRemaining, 0.0001);
            Assert.AreEqual(4, eventLog.GetEventsByType(DomainEventType.WantedLevelChanged).Count);

            // Supply purchases integrate with ledger & bounds
            model.SetArmor(20);
            LedgerResult armorBuy = model.PurchaseArmorItem("armor_light", AccountType.Cash, "buy_armor_1");
            Assert.IsTrue(armorBuy.Ok);
            Assert.AreEqual(70, model.Armor);

            model.SetWeaponAmmo(0, 30, 10);
            LedgerResult ammoBuy = model.PurchaseAmmoMagazines(0, 2, AccountType.Cash, "buy_ammo_1");
            Assert.IsTrue(ammoBuy.Ok);
            Assert.AreEqual(70, model.ActiveWeapon.ReserveAmmo);

            Assert.IsTrue(ledger.VerifyConservation().IsValid);
            Assert.IsTrue(model.VerifyBounds());
        }
    }
}
