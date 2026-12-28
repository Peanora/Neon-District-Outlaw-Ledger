using System;
using UnityEngine;

namespace NeonDistrict.Gameplay.Player
{
    // WeaponPresentation (50) moves the rifle after the rig poses the right arm.
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class PlayerMotionPresentation : MonoBehaviour
    {
        private Transform _hips, _spine;
        private Vector3 _hipRest, _leftFoot, _rightFoot;
        private Quaternion _spineRest, _leftRest, _rightRest;
        private TwoBoneLimb _left, _right;
        private PlayerWeaponPose _arms;
        private Vector3 _direction = Vector3.forward;
        private float _phase, _move, _run, _air, _land, _duck, _aim, _breath;
        private bool _wasGrounded = true;
        private int _supportFrame = -1;

        internal bool Animated { get; set; }
        internal bool Crouching { get; set; }
        internal bool HandMounted { get; set; }
        internal float Kick { get; set; }
        internal float? Travel { get; set; }

        internal void Bind()
        {
            if (_arms != null) return;
            var animator = GetComponentInChildren<Animator>(true);
            var bones = GetComponentsInChildren<Transform>(true);
            Transform Bone(HumanBodyBones id, string alias = null)
            {
                if (animator && animator.isHuman) return animator.GetBoneTransform(id);
                string name = id.ToString();
                foreach (var bone in bones)
                    if (bone.name == name || bone.name.EndsWith(":" + name, StringComparison.Ordinal) ||
                        (alias != null && (bone.name == alias || bone.name.EndsWith(":" + alias, StringComparison.Ordinal))))
                        return bone;
                return null;
            }

            _hips = Bone(HumanBodyBones.Hips);
            _spine = Bone(HumanBodyBones.Spine);
            if (_hips) _hipRest = _hips.localPosition;
            if (_spine) _spineRest = _spine.localRotation;
            _left = new TwoBoneLimb(Bone(HumanBodyBones.LeftUpperLeg, "LeftUpLeg"),
                Bone(HumanBodyBones.LeftLowerLeg, "LeftLeg"), Bone(HumanBodyBones.LeftFoot));
            _right = new TwoBoneLimb(Bone(HumanBodyBones.RightUpperLeg, "RightUpLeg"),
                Bone(HumanBodyBones.RightLowerLeg, "RightLeg"), Bone(HumanBodyBones.RightFoot));
            if (_left.Valid && _right.Valid)
            {
                _leftFoot = transform.InverseTransformPoint(_left.End.position);
                _rightFoot = transform.InverseTransformPoint(_right.End.position);
                _leftRest = Quaternion.Inverse(transform.rotation) * _left.End.rotation;
                _rightRest = Quaternion.Inverse(transform.rotation) * _right.End.rotation;
            }
            _arms = new PlayerWeaponPose(transform, animator,
                new TwoBoneLimb(Bone(HumanBodyBones.RightUpperArm, "RightArm"),
                    Bone(HumanBodyBones.RightLowerArm, "RightForeArm"), Bone(HumanBodyBones.RightHand)),
                new TwoBoneLimb(Bone(HumanBodyBones.LeftUpperArm, "LeftArm"),
                    Bone(HumanBodyBones.LeftLowerArm, "LeftForeArm"), Bone(HumanBodyBones.LeftHand)));
        }

        public void ApplyPose(Vector3 localVelocity, bool grounded, Transform grip, Transform support,
            bool aiming, float deltaTime)
        {
            if (!(deltaTime > 0f)) return;
            Bind();
            float dt = deltaTime;
            localVelocity.y = 0f;
            float speed = localVelocity.magnitude;
            float blend = 1f - Mathf.Exp(-18f * dt);
            if (speed > 0.02f) _direction = Vector3.Lerp(_direction, localVelocity / speed, blend);
            _move = Mathf.Lerp(_move, Mathf.Clamp01(speed / 2f), blend);
            _run = Mathf.Lerp(_run, Mathf.InverseLerp(4.6f, 7.8f, speed), blend);
            _duck = Mathf.Lerp(_duck, Crouching ? 1f : 0f, blend);
            _air = Mathf.Lerp(_air, grounded ? 0f : 1f, blend);
            _aim = Mathf.MoveTowards(_aim, aiming && grip ? 1f : 0f, 8f * dt);
            if (grounded && !_wasGrounded) _land = 1f;
            else _land = Mathf.MoveTowards(_land, 0f, 6f * dt);
            _wasGrounded = grounded;
            _breath = Mathf.Repeat(_breath + dt * 2.7f, 2f * Mathf.PI);
            float step = Mathf.Lerp(1.55f + 0.5f * _run, 1.25f, _duck);
            if (grounded) _phase = Mathf.Repeat(_phase + (Travel ?? speed * dt) / (2f * step), 1f);
            Travel = null;
            float swing = Mathf.Sin(_phase * 2f * Mathf.PI) * _move * (1f - _air);
            if (!Animated)
            {
                float breathe = Mathf.Sin(_breath);
                if (_hips)
                {
                    _hips.localPosition = _hipRest;
                    float drop = 0.024f + _duck * 0.34f + _land * 0.105f +
                        _move * (0.045f + 0.048f * swing * swing) - 0.005f * breathe;
                    _hips.position -= transform.up * drop;
                }
                if (_spine)
                {
                    _spine.localRotation = _spineRest;
                    _spine.rotation = transform.rotation * Quaternion.Euler(
                        2f + _run * 10f + _duck * 17f + _air * 8f + _land * 9f + breathe - Kick * 4f,
                        6f * swing - 10f * _aim, -4f * _direction.x * _move) *
                        Quaternion.Inverse(transform.rotation) * _spine.rotation;
                }
                if (_left.Valid && _right.Valid)
                {
                    Step(_left, _leftFoot, _leftRest, _phase, step, -1f);
                    Step(_right, _rightFoot, _rightRest, Mathf.Repeat(_phase + 0.5f, 1f), step, 1f);
                }
            }
            _arms.Apply(grip, support, _aim, Kick, swing, Animated, HandMounted);
            _supportFrame = support && HandMounted ? Time.frameCount : -1;
        }

        private void Step(TwoBoneLimb leg, Vector3 foot, Quaternion rest, float phase, float step, float side)
        {
            // During stance the foot travels backwards by exactly the distance the controller moved.
            float span = Mathf.Lerp(0.67f + _run * 0.08f, 0.55f, _duck);
            float stance = span / (2f * step);
            float swing = Mathf.InverseLerp(stance, 1f, phase);
            float along = phase < stance ? span * 0.5f - phase * 2f * step :
                span * (Mathf.SmoothStep(0f, 1f, swing) - 0.5f);
            float lift = Mathf.Sin(swing * Mathf.PI) * _move;
            var offset = _direction * (along * _move) + Vector3.up * (lift * (0.12f + _run * 0.15f));
            offset = Vector3.Lerp(offset, new Vector3(0f, 0.16f - side * 0.04f, -0.2f * side), _air);
            leg.Solve(transform.TransformPoint(foot) + transform.rotation * offset,
                transform.TransformDirection(side * 0.13f, 0f, 1f),
                transform.rotation * Quaternion.Euler(18f * _air + 22f * lift * _run, 0f, 0f) * rest);
        }

        private void LateUpdate()
        {
            if (_supportFrame == Time.frameCount) _arms.AlignSupport();
        }

        private void OnDisable()
        {
            _move = _run = _air = _land = _phase = _aim = Kick = 0f;
            _wasGrounded = true;
            _direction = Vector3.forward;
            _supportFrame = -1;
            Travel = null;
        }
    }
}
