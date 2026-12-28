using System.Collections.Generic;
using UnityEngine;

namespace NeonDistrict.Gameplay.Player
{
    // Solve in world space from the imported joint axes. Only rotations change, even at full reach.
    internal sealed class TwoBoneLimb
    {
        internal readonly Transform Upper, End;
        private readonly Transform _middle;
        private readonly Quaternion _upperRest, _middleRest, _endRest;

        internal TwoBoneLimb(Transform upper, Transform middle, Transform end)
        {
            Upper = upper;
            _middle = middle;
            End = end;
            if (!Valid) return;
            _upperRest = upper.localRotation;
            _middleRest = middle.localRotation;
            _endRest = end.localRotation;
        }

        internal bool Valid => Upper && _middle && End;
        internal float Reach => Vector3.Distance(Upper.position, _middle.position) +
                                Vector3.Distance(_middle.position, End.position);

        internal void Solve(Vector3 goal, Vector3 pole, Quaternion? rotation = null)
        {
            if (!Valid) return;
            Upper.localRotation = _upperRest;
            _middle.localRotation = _middleRest;
            End.localRotation = _endRest;
            var a = _middle.position - Upper.position;
            var b = End.position - _middle.position;
            var offset = goal - Upper.position;
            float length = offset.magnitude;
            if (length < 0.0001f || a.sqrMagnitude < 1e-8f || b.sqrMagnitude < 1e-8f) return;
            var axis = offset / length;
            var bend = Vector3.ProjectOnPlane(pole, axis);
            if (bend.sqrMagnitude < 1e-6f) bend = Vector3.Cross(axis, Upper.right);
            float d = Mathf.Clamp(length, Mathf.Abs(a.magnitude - b.magnitude) + 0.0001f,
                a.magnitude + b.magnitude - 0.0001f);
            float along = (a.sqrMagnitude - b.sqrMagnitude + d * d) / (2f * d);
            var joint = axis * along + bend.normalized * Mathf.Sqrt(Mathf.Max(0f, a.sqrMagnitude - along * along));
            Upper.rotation = Quaternion.FromToRotation(a, joint) * Upper.rotation;
            _middle.rotation = Quaternion.FromToRotation(End.position - _middle.position, axis * d - joint) * _middle.rotation;
            if (rotation.HasValue) End.rotation = rotation.Value;
        }
    }

    internal sealed class PlayerWeaponPose
    {
        private readonly Transform _root;
        private readonly TwoBoneLimb _right, _left;
        private readonly List<(Transform joint, Quaternion rest, float curl)> _fingers = new();
        private Transform _support;

        internal PlayerWeaponPose(Transform root, Animator animator, TwoBoneLimb right, TwoBoneLimb left)
        {
            _root = root;
            _right = right;
            _left = left;
            if (!animator || !animator.isHuman) return;
            // The SWAT bind pose extends each finger along the hand's signed X axis.
            CacheFingers(animator, HumanBodyBones.RightIndexProximal, -1f);
            CacheFingers(animator, HumanBodyBones.LeftIndexProximal, 1f);
        }

        private void CacheFingers(Animator animator, HumanBodyBones first, float sign)
        {
            for (int i = 0; i < 12; i++)
            {
                var joint = animator.GetBoneTransform((HumanBodyBones)((int)first + i));
                float curl = i % 3 == 1 ? 68f : 46f;
                if (sign < 0f && i < 3) curl *= 0.55f;
                if (joint) _fingers.Add((joint, joint.localRotation, sign * curl));
            }
        }

        internal void Apply(Transform grip, Transform support, float aim, float kick, float swing,
            bool animated, bool handMounted)
        {
            _support = support;
            if (grip && _right.Valid)
            {
                var target = grip.position;
                if (handMounted)
                {
                    // WeaponPresentation positions the gun FROM this wrist. Solving to last frame's
                    // grip would accumulate its palm offset and push the arm to full extension.
                    var shoulder = _right.Upper.position;
                    var barrel = Vector3.Slerp(_root.forward, grip.forward, aim);
                    target = shoulder - _root.right * 0.14f + _root.up * Mathf.Lerp(-0.23f, 0.015f, aim)
                        + barrel * (support ? 0.18f : 0.43f)
                        + grip.rotation * new Vector3(0f, kick * 0.026f, -kick * 0.045f);
                    if (support && _left.Valid)
                    {
                        var span = support.position - grip.position + grip.forward * 0.045f;
                        var reach = target + span - _left.Upper.position;
                        target += Vector3.ClampMagnitude(reach, _left.Reach * 0.99f) - reach;
                    }
                }
                RightHand(target, grip.rotation);
            }
            else if (!animated) Relax(_right, 1f, swing);

            if (support) AlignSupport();
            else if (!animated) Relax(_left, -1f, -swing);
            foreach (var finger in _fingers)
            {
                bool holding = finger.curl < 0f ? grip : support;
                if (!holding && animated) continue;
                float bend = holding ? finger.curl : finger.curl * 0.2f;
                finger.joint.localRotation = finger.rest * Quaternion.AngleAxis(bend, Vector3.forward);
            }
        }

        private void RightHand(Vector3 target, Quaternion rotation)
        {
            _right.Solve(target, _root.TransformDirection(0.65f, -1f, -0.3f),
                rotation * Quaternion.LookRotation(Vector3.up, Vector3.right));
        }

        internal void AlignSupport()
        {
            if (!_support || !_left.Valid) return;
            _left.Solve(_support.position, _root.TransformDirection(-0.5f, -1f, -0.15f),
                _support.rotation * Quaternion.LookRotation(Vector3.up, Vector3.left));
        }

        private void Relax(TwoBoneLimb arm, float side, float swing)
        {
            if (!arm.Valid) return;
            var offset = new Vector3(0.13f * side, -0.92f + Mathf.Abs(swing) * 0.14f, 0.12f + swing * 0.44f);
            arm.Solve(arm.Upper.position + _root.rotation * offset * arm.Reach,
                _root.TransformDirection(0.4f * side, -0.2f, -1f));
        }
    }
}
