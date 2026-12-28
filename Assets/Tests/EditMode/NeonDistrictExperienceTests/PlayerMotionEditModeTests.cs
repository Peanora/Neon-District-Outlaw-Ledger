using NeonDistrict.Gameplay.Player;
using NUnit.Framework;
using UnityEngine;

namespace NeonDistrict.Tests.Experience
{
    public class PlayerMotionEditModeTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("MotionTest");

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private static Transform Child(Transform parent, string name, Vector3 local)
        {
            var bone = new GameObject(name).transform;
            bone.SetParent(parent, false);
            bone.localPosition = local;
            return bone;
        }

        [Test]
        public void PosePreservesSkeletonAndSolvesEachHandIndependently()
        {
            var root = _root.transform;
            root.SetPositionAndRotation(new Vector3(2f, 3f, 4f), Quaternion.Euler(0f, 65f, 0f));
            var body = Child(root, "CharacterVisual", Vector3.zero);
            Transform Arm(string side, float sign)
            {
                var upper = Child(body, side + "UpperArm", new Vector3(0.15f * sign, 1.4f, 0f));
                var elbow = Child(upper, side + "LowerArm", Vector3.right * (0.3f * sign));
                return Child(elbow, side + "Hand", Vector3.right * (0.25f * sign));
            }
            var right = Arm("Right", 1f);
            var left = Arm("Left", -1f);
            var grip = Child(root, "Grip", new Vector3(0.08f, 1.22f, 0.27f));
            var support = Child(root, "Support", new Vector3(0.02f, 1.28f, 0.4f));
            var pose = body.gameObject.AddComponent<PlayerMotionPresentation>();
            var gripPosition = grip.position;
            var supportPosition = support.position;
            pose.ApplyPose(Vector3.zero, true, grip, support, true, 0.1f);
            Assert.Less(Vector3.Distance(gripPosition, right.position), 0.001f);
            Assert.Less(Vector3.Distance(supportPosition, left.position), 0.001f);
            var elbow = right.parent.rotation;
            foreach (float dt in new[] { 0f, -1f })
            {
                pose.ApplyPose(Vector3.back * 7f, false, null, null, false, dt);
                Assert.AreEqual(elbow, right.parent.rotation);
                Assert.Less(Vector3.Distance(supportPosition, left.position), 0.001f);
            }
            pose.ApplyPose(Vector3.zero, true, null, support, false, 0.1f);
            Assert.Greater(Vector3.Distance(gripPosition, right.position), 0.1f);
            Assert.Less(Vector3.Distance(supportPosition, left.position), 0.001f);
            pose.ApplyPose(Vector3.zero, true, grip, null, false, 0.1f);
            Assert.Greater(Vector3.Distance(supportPosition, left.position), 0.1f);
            Assert.Less(Vector3.Distance(gripPosition, right.position), 0.001f);
            Assert.AreEqual(gripPosition, grip.position);
            Assert.AreEqual(supportPosition, support.position);
            Assert.AreEqual(Vector3.zero, body.localPosition);
            Assert.AreEqual(Quaternion.identity, body.localRotation);
            Assert.AreEqual(0.25f, right.localPosition.magnitude, 0.0001f);
            Assert.AreEqual(0.3f, left.parent.localPosition.magnitude, 0.0001f);
        }

        [Test]
        public void SideStepPlantsTheStanceFootAndReleasesItInAir()
        {
            var body = _root.transform;
            var hips = Child(body, "Hips", Vector3.up * 0.9f);
            Transform Leg(string side, float sign)
            {
                var upper = Child(hips, side + "UpperLeg", Vector3.right * (sign * 0.1f));
                var knee = Child(upper, side + "LowerLeg", Vector3.down * 0.4f);
                return Child(knee, side + "Foot", Vector3.down * 0.4f);
            }
            var left = Leg("Left", -1f);
            var right = Leg("Right", 1f);
            var pose = _root.AddComponent<PlayerMotionPresentation>();
            const float dt = 0.02f;
            var velocity = Vector3.right * 4.6f;
            void Advance()
            {
                body.position += velocity * dt;
                pose.ApplyPose(velocity, true, null, null, false, dt);
            }
            for (int i = 0; i < 20; ++i) Advance();
            var planted = right.position;
            Assert.Greater(left.position.y, planted.y + 0.06f);
            Advance();
            Assert.Less(Vector3.Distance(right.position, planted), 0.005f);
            for (int i = 0; i < 12; ++i) pose.ApplyPose(Vector3.zero, false, null, null, false, dt);
            Assert.Greater(right.position.y, planted.y + 0.08f);
            Assert.AreEqual(0.4f, right.localPosition.magnitude, 0.0001f);
        }

        [Test]
        public void FollowIgnoresInvalidSamplesAndSettlesAfterOneLookDelta()
        {
            var target = Child(_root.transform, "Target", Vector3.up * 500f);
            var camera = Child(_root.transform, "Camera", target.position + new Vector3(0f, 1.7f, -4f));
            var follow = camera.gameObject.AddComponent<ThirdPersonCameraFollow>();
            var start = camera.position;
            var look = new Vector2(250f, 0f);
            follow.Follow(null, look, 0.1f);
            follow.Follow(target, look, 0f);
            follow.Follow(target, look, -1f);
            Assert.AreEqual(start, camera.position);
            Assert.AreEqual(Quaternion.identity, camera.rotation);
            follow.Follow(target, look, 1f / 60f);
            float first = camera.eulerAngles.y;
            float moved = Vector3.Distance(start, camera.position);
            Assert.That(first, Is.InRange(1f, 35f));
            Assert.That(moved, Is.InRange(0.01f, 1f));
            for (int i = 0; i < 50; i++) follow.Follow(target, Vector2.zero, 1f / 60f);
            Assert.That(camera.eulerAngles.y, Is.InRange(37f, 42f));
            Assert.Greater(Vector3.Distance(start, camera.position), moved + 1f);
            Assert.AreEqual(Vector3.up * 500f, target.position);
        }
    }
}
