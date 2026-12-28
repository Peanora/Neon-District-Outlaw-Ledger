using System;
using System.Collections.Generic;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.World;
using UnityEngine;

namespace NeonDistrict.Gameplay.Combat
{
    // Read the animated hand and the follow camera after ThirdPersonPlayerRig.LateUpdate.
    [DefaultExecutionOrder(50)]
    public sealed class WeaponPresentation : MonoBehaviour
    {
        private sealed class View
        {
            public Transform Grip, Support, Muzzle;
        }

        private readonly Dictionary<int, View> _views = new();
        private readonly Dictionary<Material, Material> _conversions = new();
        private WeaponCombatController _combat;
        private ThirdPersonPlayerRig _rig;
        private RealisticAssetCatalog _catalog;
        private Camera _camera;
        private WeaponFeedbackEffects _effects;
        private View _active;
        private int _slot;
        private float _aim;

        internal GameObject ActiveVisual => _active != null && _active.Grip ? _active.Grip.gameObject : null;

        internal void Initialize(WeaponCombatController combat, ThirdPersonPlayerRig rig,
            RealisticAssetCatalog catalog, Camera camera)
        {
            Clear();
            _combat = combat;
            _rig = rig;
            _catalog = catalog;
            _camera = camera;
            _effects = new WeaponFeedbackEffects(combat, catalog, camera);
            Refresh();
        }

        private bool CanMount(out Transform hand)
        {
            hand = null;
            return _combat && _combat.isActiveAndEnabled && !_combat.IsDefeated &&
                   _rig && _rig.isActiveAndEnabled && _rig.TryGetWeaponMount(out hand) &&
                   hand.gameObject.activeInHierarchy;
        }

        internal bool TryGetGrips(out Transform grip, out Transform support)
        {
            grip = support = null;
            if (!isActiveAndEnabled || !CanMount(out _) || _slot != _combat.ActiveWeaponSlot ||
                !ActiveVisual || !ActiveVisual.activeInHierarchy) return false;
            grip = _active.Grip;
            support = _active.Support;
            return true;
        }

        internal void Refresh()
        {
            Hide();
            _active = null;
            _slot = CanMount(out var hand) ? _combat.ActiveWeaponSlot : -1;
            if (!_catalog || _slot < 0) return;
            if (!_views.TryGetValue(_slot, out _active))
            {
                var weapon = _combat.ActiveWeapon;
                if (weapon == null) return;
                bool pistol = string.Equals(weapon.WeaponType, "Pistol", StringComparison.OrdinalIgnoreCase);
                var prefab = weapon.IsMelee ? _catalog.meleeBatPrefab :
                    pistol ? _catalog.pistolPrefab : _catalog.riflePrefab;
                _active = prefab ? Assemble(prefab, weapon.WeaponId, weapon.IsMelee, pistol) : null;
                _views.Add(_slot, _active);
            }
            if (_active == null) return;
            ActiveVisual.SetActive(true);
            Place(hand, 0f);
        }

        private void LateUpdate()
        {
            if (!CanMount(out var hand))
            {
                Hide();
                return;
            }
            if (_slot != _combat.ActiveWeaponSlot) Refresh();
            if (!ActiveVisual) return;
            if (!ActiveVisual.activeSelf) ActiveVisual.SetActive(true);
            Place(hand, Time.deltaTime);
        }

        private void Place(Transform hand, float dt)
        {
            _aim = Mathf.MoveTowards(_aim, _combat.IsAiming ? 1f : 0f, dt * 8f);
            bool gun = _active.Muzzle;
            var facing = _rig.CharacterVisualRoot.rotation;
            var ready = facing * Quaternion.Euler(gun ? 20f : -42f, 0f, 0f);
            var sight = _camera ? _camera.transform.rotation : facing;
            var rotation = Quaternion.Slerp(ready, sight, Mathf.SmoothStep(0f, 1f, _aim));
            float kick = _effects.Kick * Mathf.Lerp(1f, 0.55f, _aim);
            var offset = rotation * Vector3.forward * (0.045f - kick * 0.032f);
            rotation *= Quaternion.Euler(gun ? -6f * kick : 64f * kick, 0f, 0f);
            _active.Grip.SetPositionAndRotation(hand.position + offset, rotation);
            _effects.Tick(_active.Muzzle, dt);
        }

        private View Assemble(GameObject prefab, string id, bool melee, bool pistol)
        {
            // Measure in the imported axes before parenting under a moving/rotated player.
            var model = Instantiate(prefab, Vector3.zero, Quaternion.identity);
            model.SetActive(true);
            foreach (var collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            var parts = model.GetComponentsInChildren<Renderer>();
            foreach (var part in parts) AdaptMaterials(part);
            Renderer Part(string name) => Array.Find(parts, r => r.name == name);

            var handle = melee ? Array.Find(parts, r => r is MeshRenderer) : Part(pistol ? "Side_Grip" : "Main_Grip");
            var barrel = Part(pistol ? "Barrel" : "Muzzle");
            var foregrip = Part("Foregrip_Main");
            var stock = Part("Stock_Main1");
            if (!handle || !handle.enabled || handle.bounds.size.sqrMagnitude < 1e-10f ||
                (!melee && (!barrel || (!pistol && (!foregrip || !stock)))))
            {
                model.SetActive(false);
                Destroy(model);
                return null;
            }

            var palm = handle.bounds.center;
            if (melee) palm.y = handle.bounds.min.y + handle.bounds.size.y * 0.14f;
            var grip = new GameObject("WeaponVisual_" + id).transform;
            grip.position = palm;
            var view = new View { Grip = grip };
            if (melee)
            {
                grip.rotation = Quaternion.LookRotation(Vector3.up, Vector3.back);
                grip.localScale = Vector3.one * (handle.bounds.size.y / 0.82f);
            }
            else
            {
                // Both catalog guns run along Z. Derive the sign from the barrel, independent of FBX handedness.
                var forward = Vector3.forward * Mathf.Sign(barrel.bounds.center.z - palm.z);
                grip.rotation = Quaternion.LookRotation(forward);
                var tip = barrel.bounds.center + forward * barrel.bounds.extents.z;
                var rear = pistol ? handle.bounds : stock.bounds;
                var butt = rear.center - forward * rear.extents.z;
                float length = Mathf.Abs(tip.z - butt.z);
                grip.localScale = Vector3.one * (length / (pistol ? 0.22f : 0.88f));
                view.Muzzle = Anchor(grip, "MuzzleTip", tip);
                if (!pistol)
                {
                    view.Support = Anchor(grip, "SupportGrip", foregrip.bounds.center);
                    Anchor(grip, "Buttstock", butt);
                }
            }
            // Keep the anchors in model space as the entire assembly is normalized to metres.
            model.transform.SetParent(grip, true);
            grip.localScale = Vector3.one;
            grip.SetParent(_rig.CharacterVisualRoot, false);
            return view;
        }

        private static Transform Anchor(Transform grip, string name, Vector3 point)
        {
            var anchor = new GameObject(name).transform;
            anchor.SetParent(grip, false);
            anchor.position = point;
            return anchor;
        }

        private void AdaptMaterials(Renderer part)
        {
            var materials = part.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                var source = materials[i];
                if (!source || !source.shader || source.shader.name != "Standard") continue;
                if (!_conversions.TryGetValue(source, out var lit))
                {
                    var maps = new PbrTextureSet
                    {
                        albedo = source.mainTexture as Texture2D,
                        normal = source.GetTexture("_BumpMap") as Texture2D,
                        occlusion = source.GetTexture("_OcclusionMap") as Texture2D
                    };
                    lit = RealisticAssetCatalog.CreateUrpPbrMaterial(source.name, maps,
                        source.mainTextureScale, source.GetFloat("_Glossiness"), source.color, catalog: _catalog);
                    if (lit) lit.SetFloat("_Metallic", source.GetFloat("_Metallic"));
                    _conversions.Add(source, lit);
                }
                if (lit) materials[i] = lit;
            }
            part.sharedMaterials = materials;
        }

        internal void Hide()
        {
            if (ActiveVisual && ActiveVisual.activeSelf) ActiveVisual.SetActive(false);
            _aim = 0f;
            _effects?.Reset();
        }

        private void Clear()
        {
            Hide();
            _effects?.Dispose();
            foreach (var view in _views.Values)
                if (view != null && view.Grip) Destroy(view.Grip.gameObject);
            foreach (var material in _conversions.Values) Destroy(material);
            _views.Clear();
            _conversions.Clear();
            _active = null;
        }

        private void OnDisable() => Hide();
        private void OnDestroy() => Clear();
    }
}
