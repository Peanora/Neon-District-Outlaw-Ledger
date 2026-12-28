using System;
using NUnit.Framework;

namespace NeonDistrict.Tests.Experience
{
    public class GameplayHintsEditModeTests
    {
        // This EditMode assembly has no reference to NeonDistrict.UI.
        private static object Compose(bool driving, float speed, string primary, string secondary)
        {
            var type = Type.GetType("NeonDistrict.UI.Core.GameplayHintState, NeonDistrict.UI", true);
            Assert.IsTrue(type.IsValueType);
            return type.GetMethod("Compose").Invoke(null, new object[] { driving, true, true, speed, primary, secondary });
        }

        private static object Read(object state, string property) =>
            state.GetType().GetProperty(property).GetValue(state);

        [Test]
        public void FootHintsDiscardStaleSpeedAndBlankText()
        {
            var state = Compose(false, 54f, null, " \t\n");
            Assert.AreEqual(false, Read(state, "Driving"));
            Assert.AreEqual(true, Read(state, "CanEnter"));
            Assert.AreEqual(true, Read(state, "Aiming"));
            Assert.AreEqual(0f, Read(state, "SpeedKph"));
            Assert.AreEqual("", Read(state, "PrimaryHint"));
            Assert.AreEqual("", Read(state, "SecondaryHint"));
        }

        [TestCase(32.5f, 32.5f)]
        [TestCase(-1f, 0f)]
        [TestCase(float.NaN, 0f)]
        [TestCase(float.PositiveInfinity, 0f)]
        public void DrivingExcludesFootActionsAndUsesFiniteSpeed(float speed, float expected)
        {
            var state = Compose(true, speed, "W 加速", "E 下车");
            Assert.AreEqual(true, Read(state, "Driving"));
            Assert.AreEqual(false, Read(state, "CanEnter"));
            Assert.AreEqual(false, Read(state, "Aiming"));
            Assert.AreEqual(expected, Read(state, "SpeedKph"));
            Assert.AreEqual("W 加速", Read(state, "PrimaryHint"));
            Assert.AreEqual("E 下车", Read(state, "SecondaryHint"));
        }
    }
}
