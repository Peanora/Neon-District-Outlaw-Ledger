using System;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace NeonDistrict.Gameplay.Combat
{
    internal sealed class WeaponFeedbackEffects : IDisposable
    {
        private readonly WeaponCombatController _combat;
        private readonly Camera _camera;
        private readonly Material _flare, _marker;
        private readonly LineRenderer _flash, _slash, _backslash;
        private Vector3 _impact;
        private float _hitRemaining;

        public float Kick { get; private set; }

        public WeaponFeedbackEffects(WeaponCombatController combat, RealisticAssetCatalog catalog, Camera camera)
        {
            _combat = combat;
            _camera = camera;
            _flare = RealisticAssetCatalog.CreateEmissiveMaterial("Muzzle", Color.yellow,
                new Color(1f, 0.36f, 0.05f), 6f, catalog);
            _marker = RealisticAssetCatalog.CreateEmissiveMaterial("Impact", Color.white,
                new Color(1f, 0.08f, 0.02f), 4f, catalog);
            _flash = Stroke("MuzzleFlash", _flare);
            _slash = Stroke("HitSlash", _marker);
            _backslash = Stroke("HitBackslash", _marker);
            combat.ShotAccepted += OnShot;
            combat.HitConfirmed += OnHit;
        }

        private LineRenderer Stroke(string name, Material material)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(_combat.transform, false);
            line.enabled = false;
            line.sharedMaterial = material;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.useWorldSpace = true;
            line.positionCount = 2;
            return line;
        }

        private void OnShot()
        {
            Kick = 1f;
            // HitConfirmed follows ShotAccepted and refreshes the marker only for this shot.
            _hitRemaining = 0f;
        }

        private void OnHit()
        {
            _impact = _combat.LastHitInfo.HitPoint;
            _hitRemaining = 0.17f;
        }

        public void Tick(Transform muzzle, float dt)
        {
            _flash.enabled = muzzle && Kick > 0.58f;
            if (_flash.enabled)
            {
                _flash.SetPosition(0, muzzle.position);
                _flash.SetPosition(1, muzzle.position + muzzle.forward * (0.19f * Kick));
                _flash.startWidth = 0.085f * Kick;
                _flash.endWidth = 0.005f;
            }
            Kick = Mathf.MoveTowards(Kick, 0f, dt * (muzzle ? 8f : 4f));

            _slash.enabled = _backslash.enabled = _hitRemaining > 0f && _camera;
            if (!_slash.enabled) return;
            var eye = _camera.transform;
            var center = Vector3.MoveTowards(_impact, eye.position, 0.08f);
            float radius = Mathf.Clamp(Vector3.Distance(eye.position, center) * 0.009f, 0.04f, 0.45f);
            float width = radius * 0.4f * (_hitRemaining / 0.17f);
            Draw(_slash, center, (eye.up + eye.right) * radius, width);
            Draw(_backslash, center, (eye.up - eye.right) * radius, width);
            _hitRemaining = Mathf.Max(0f, _hitRemaining - dt);
        }

        private static void Draw(LineRenderer line, Vector3 center, Vector3 axis, float width)
        {
            line.startWidth = line.endWidth = width;
            line.SetPosition(0, center - axis);
            line.SetPosition(1, center + axis);
        }

        public void Reset()
        {
            Kick = _hitRemaining = 0f;
            if (_flash) _flash.enabled = false;
            if (_slash) _slash.enabled = false;
            if (_backslash) _backslash.enabled = false;
        }

        public void Dispose()
        {
            _combat.ShotAccepted -= OnShot;
            _combat.HitConfirmed -= OnHit;
            if (_flash) Object.Destroy(_flash.gameObject);
            if (_slash) Object.Destroy(_slash.gameObject);
            if (_backslash) Object.Destroy(_backslash.gameObject);
            Object.Destroy(_flare);
            Object.Destroy(_marker);
        }
    }
}
