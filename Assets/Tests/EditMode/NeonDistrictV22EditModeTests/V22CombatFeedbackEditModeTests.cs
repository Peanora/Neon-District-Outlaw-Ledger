using NeonDistrict.Gameplay.Combat;
using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.Tests.EditMode
{
    public class V22CombatFeedbackEditModeTests
    {
        [TestCase("Police", 7, 7, true)]
        [TestCase("police", 7, 7, true)]
        [TestCase("SyndicateGuard", 80, 28, false)]
        [TestCase("Civilian", 7, 0, false)]
        public void FeedbackUsesSettledDamageOnly(string faction, int hp, int expected, bool down)
        {
            var root = new GameObject("Target");
            try
            {
                var target = root.AddComponent<CombatTargetActor>();
                target.Initialize("test", faction, hp);
                CombatFeedback Hit(int amount, bool reload = false) =>
                    new CombatFeedback("rifle", Vector3.up, new WeaponHitInfo(true, Vector3.one,
                        Vector3.back, "rifle", amount, target, null), isReload: reload);
                int applied = target.ApplyCombatDamage(28, Vector3.one, Vector3.back, "rifle");
                var feedback = Hit(applied);
                Assert.AreEqual(expected, feedback.ActualDamage);
                Assert.AreEqual(down, feedback.KnockedDown);
                Assert.AreEqual(0, Hit(-1).ActualDamage);
                Assert.IsFalse(Hit(0).KnockedDown);
                Assert.AreEqual(0, Hit(applied, true).ActualDamage);
                Assert.IsFalse(Hit(applied, true).DidHit);
                Assert.IsFalse(Hit(applied, true).Fired);
                Assert.AreEqual(expected > 0, feedback.HitEnemy);
                Assert.IsTrue(feedback.IsShot);
                Assert.AreEqual(Vector3.up, feedback.MuzzlePosition);
                Assert.AreEqual(Vector3.one, feedback.HitPoint);
                Assert.AreEqual(Vector3.back, feedback.HitNormal);
                Assert.AreEqual(Vector3.zero, Hit(applied, true).HitNormal);
                var invalid = new CombatFeedback("", Vector3.up, new WeaponHitInfo(true, Vector3.one,
                    Vector3.back, "", applied, target, null));
                Assert.IsFalse(invalid.Fired);
                Assert.IsFalse(invalid.DidHit);
                Assert.AreEqual(0, invalid.ActualDamage);
                Assert.IsFalse(invalid.KnockedDown);
                Assert.AreEqual(1, target.HitCount);
            }
            finally { Object.DestroyImmediate(root); }
        }
    }
}
