using System;
using System.Collections.Generic;
using NeonDistrict.Core.Config;
using NeonDistrict.Core.Models;
using NeonDistrict.Core.Vehicles;
using NeonDistrict.Gameplay.Core;
using NeonDistrict.World;
using UnityEngine;

namespace NeonDistrict.Gameplay.Vehicles
{
    public class VehicleWorldSpawner : MonoBehaviour
    {
        private readonly Dictionary<string, RealisticVehicleController> _activeVehicles =
            new Dictionary<string, RealisticVehicleController>(StringComparer.Ordinal);
        private readonly Dictionary<string, VehicleRegistry> _boundRegistries =
            new Dictionary<string, VehicleRegistry>(StringComparer.Ordinal);

        private VehicleRegistry _registry;
        private ExternalConfigCatalog _configCatalog;
        private RealisticAssetCatalog _assetCatalog;
        private UrbanAudioController _audioController;
        private Transform _spawnContainer;

        // Safehouse underground garage showroom slots (walk-in interior around x=34, z=-30)
        private static readonly Vector3[] ShowroomSlots =
        {
            new Vector3(31.2f, NeonDistrictWorldBuilder.SidewalkHeight + 0.06f, -31.2f),
            new Vector3(36.8f, NeonDistrictWorldBuilder.SidewalkHeight + 0.06f, -31.2f),
            new Vector3(34.0f, NeonDistrictWorldBuilder.SidewalkHeight + 0.06f, -26.2f),
            new Vector3(34.0f, NeonDistrictWorldBuilder.SidewalkHeight + 0.06f, -34.5f)
        };

        private static readonly float[] ShowroomYaws = { 12f, -12f, 0f, 180f };

        private static readonly Vector3 DefaultStreetDeployPoint = new Vector3(4.0f, 0.06f, -26.0f);
        private static readonly Vector3 ImpoundLotOrigin = new Vector3(-22.0f, NeonDistrictWorldBuilder.SidewalkHeight + 0.06f, -16.0f);
        private const float ImpoundSpacing = 6f;

        public int ActiveVehicleCount => _activeVehicles.Count;
        public VehicleRegistry Registry => _registry;

        public void Initialize(
            VehicleRegistry registry,
            ExternalConfigCatalog configCatalog,
            RealisticAssetCatalog assetCatalog,
            UrbanAudioController audioController = null,
            bool hideStaticShowroomPlaceholders = true)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _configCatalog = configCatalog ?? throw new ArgumentNullException(nameof(configCatalog));
            _assetCatalog = assetCatalog ?? RealisticAssetCatalog.LoadOrCreateRuntime();
            _audioController = audioController;

            if (_spawnContainer == null)
            {
                var containerGo = new GameObject("ManagedVehicles");
                containerGo.transform.SetParent(transform, false);
                _spawnContainer = containerGo.transform;
            }

            if (hideStaticShowroomPlaceholders)
            {
                HideOverlappingStaticShowroomVehicles();
            }

            SyncWithRegistry();
        }

        public bool TryGetSpawnedVehicle(string vehicleId, out RealisticVehicleController controller)
        {
            if (!string.IsNullOrEmpty(vehicleId) && _activeVehicles.TryGetValue(vehicleId, out controller) && controller != null)
            {
                return true;
            }
            controller = null;
            return false;
        }

        public IReadOnlyCollection<RealisticVehicleController> GetAllSpawnedVehicles()
        {
            return _activeVehicles.Values;
        }

        public bool ApplyUpgradeState(string vehicleId, VehicleUpgradeAndInsuranceState state)
        {
            if (TryGetSpawnedVehicle(vehicleId, out var controller))
            {
                controller.ApplyUpgradeState(state);
                return true;
            }
            return false;
        }

        public int ApplyUpgradeState(VehicleUpgradeAndInsuranceState state)
        {
            int updated = 0;
            foreach (var kv in _activeVehicles)
            {
                if (kv.Value != null)
                {
                    kv.Value.ApplyUpgradeState(state);
                    updated++;
                }
            }
            return updated;
        }

        public bool SyncVehicleUpgrades(string vehicleId)
        {
            if (_registry == null || string.IsNullOrEmpty(vehicleId)) return false;
            if (!_registry.TryGetUpgradeAndInsuranceState(vehicleId, out var state)) return false;
            return ApplyUpgradeState(vehicleId, state);
        }

        public bool TrySpawnOwnedVehicle(string vehicleId, Vector3 position, float yawDegrees, out RealisticVehicleController controller)
        {
            controller = null;
            if (_registry == null || string.IsNullOrEmpty(vehicleId)) return false;

            // Enforce single physical instance per VehicleId (RULE-64 / RULE-129)
            if (_activeVehicles.TryGetValue(vehicleId, out var existing) && existing != null)
            {
                return false;
            }

            if (!_registry.TryGetVehicle(vehicleId, out var record))
            {
                return false;
            }

            if (!_configCatalog.TryGetVehicle(vehicleId, out var config))
            {
                return false;
            }

            controller = CreateVehicleInstance(config, record, position, yawDegrees);
            if (controller == null) return false;

            _activeVehicles[vehicleId] = controller;
            _boundRegistries[vehicleId] = _registry;
            return true;
        }

        public void SyncWithRegistry()
        {
            if (_registry == null || _configCatalog == null) return;

            var owned = _registry.GetAllOwnedVehicles();
            var showroom = new HashSet<int>();
            var impound = new HashSet<int>();
            var retained = new Dictionary<string, int>(StringComparer.Ordinal);

            // Reserve actual bays before any arrivals, even if their records come first.
            foreach (var rec in owned)
            {
                if (!TryGetSpawnedVehicle(rec.VehicleId, out var vehicle)) continue;
                var position = vehicle.transform.position;
                if (rec.State == VehicleState.StreetInUse)
                {
                    // A driver can mount in place before physically leaving the bay.
                    if (IsBoundToRegistry(rec.VehicleId))
                    {
                        int bay = FindParkingSlot(position, false);
                        if (bay >= 0) showroom.Add(bay);
                        int lot = FindParkingSlot(position, true);
                        if (lot >= 0) impound.Add(lot);
                    }
                    continue;
                }

                bool impounded = rec.State == VehicleState.PoliceImpounded;
                int slot = FindParkingSlot(position, impounded);
                if (slot >= 0 && (impounded ? impound : showroom).Add(slot))
                    retained.Add(rec.VehicleId, slot);
            }

            foreach (var rec in owned)
            {
                if (!_configCatalog.TryGetVehicle(rec.VehicleId, out var cfg)) continue;

                bool exists = TryGetSpawnedVehicle(rec.VehicleId, out var ctrl);
                bool registryRebound = exists && !IsBoundToRegistry(rec.VehicleId);
                bool parked = retained.TryGetValue(rec.VehicleId, out int slot);
                if (exists && !registryRebound && (parked || rec.State == VehicleState.StreetInUse))
                {
                    ctrl.SyncFromRegistry();
                    continue;
                }

                Vector3 position;
                float yaw;
                if (rec.State == VehicleState.StreetInUse)
                {
                    position = FindStreetPickup(ctrl);
                    yaw = 0f;
                }
                else
                {
                    // GarageParked and DamagedNeedsRepair share the showroom.
                    bool impounded = rec.State == VehicleState.PoliceImpounded;
                    if (!parked)
                    {
                        var occupied = impounded ? impound : showroom;
                        slot = 0;
                        while (occupied.Contains(slot)) slot++;
                        if (!impounded && slot >= ShowroomSlots.Length) continue;
                        occupied.Add(slot);
                    }
                    position = ParkingPosition(impounded, slot);
                    yaw = impounded ? 90f : ShowroomYaws[slot];
                }

                if (!exists)
                {
                    TrySpawnOwnedVehicle(rec.VehicleId, position, yaw, out _);
                    continue;
                }

                if (registryRebound)
                {
                    ctrl.SetPlayerControlled(false);
                    ctrl.Initialize(cfg, _registry, _audioController, rec.State);
                    _boundRegistries[rec.VehicleId] = _registry;
                }
                else
                {
                    ctrl.SyncFromRegistry();
                }
                ctrl.TeleportAndReset(position, yaw);
            }

            // Destroy any vehicle no longer owned (e.g. sold)
            var toRemove = new List<string>();
            foreach (var kv in _activeVehicles)
            {
                if (!_registry.IsOwned(kv.Key))
                {
                    if (kv.Value != null)
                    {
                        kv.Value.SetPlayerControlled(false);
                        Destroy(kv.Value.gameObject);
                    }
                    toRemove.Add(kv.Key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                _activeVehicles.Remove(toRemove[i]);
                _boundRegistries.Remove(toRemove[i]);
            }
        }

        public VehicleOperationResult DeployVehicleToStreet(string vehicleId, Vector3? streetPosition = null, float yawDegrees = 0f)
        {
            if (_registry == null)
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "VehicleRegistry is not initialized.");
            }

            var res = _registry.DeployToStreet(vehicleId, "SpawnerDeployToStreet");
            if (!res.Ok)
            {
                return res;
            }

            SyncWithRegistry();
            if (_activeVehicles.TryGetValue(vehicleId, out var ctrl) && ctrl != null)
            {
                Vector3 pos = streetPosition ?? FindStreetPickup(ctrl);
                ctrl.TeleportAndReset(pos, yawDegrees);
                ctrl.SyncFromRegistry();
            }

            return res;
        }

        public VehicleOperationResult ParkVehicleInGarage(string vehicleId)
        {
            if (_registry == null)
            {
                return VehicleOperationResult.Failure(VehicleErrors.NotOwned, "VehicleRegistry is not initialized.");
            }

            var res = _registry.ParkInGarage(vehicleId, "SpawnerParkInGarage");
            if (!res.Ok)
            {
                return res;
            }

            SyncWithRegistry();
            return res;
        }

        public bool VerifyUniqueInstances()
        {
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var allInScene = FindObjectsByType<RealisticVehicleController>(FindObjectsSortMode.None);
            foreach (var v in allInScene)
            {
                if (v == null || string.IsNullOrEmpty(v.VehicleId)) continue;
                if (!seenIds.Add(v.VehicleId))
                {
                    return false;
                }
            }

            foreach (var kv in _activeVehicles)
            {
                if (kv.Value == null || !string.Equals(kv.Key, kv.Value.VehicleId, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private RealisticVehicleController CreateVehicleInstance(
            VehicleConfig cfg,
            VehicleRecord rec,
            Vector3 groundPosition,
            float yawDegrees)
        {
            var root = new GameObject($"ManagedVehicle_{cfg.Id}_{cfg.VehicleClass}");
            root.transform.SetParent(_spawnContainer, false);
            root.transform.SetPositionAndRotation(groundPosition, Quaternion.identity);

            GameObject prefab = ResolvePrefabForClass(cfg.VehicleClass);
            float targetLength = ResolveTargetDimension(cfg.VehicleClass);

            if (prefab != null)
            {
                int unused = 0;
                var visual = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    prefab,
                    root.transform,
                    "VisualModel",
                    groundPosition,
                    0f,
                    targetLength,
                    addBoxCollider: false,
                    addLodCulling: false,
                    ref unused);

                if (visual != null)
                {
                    // Disable child mesh colliders so the single root BoxCollider handles clean sliding collisions
                    foreach (var c in visual.GetComponentsInChildren<Collider>(true))
                    {
                        c.enabled = false;
                    }

                    if (string.Equals(cfg.VehicleClass, "ArmoredPolice", StringComparison.OrdinalIgnoreCase) &&
                        _assetCatalog != null && _assetCatalog.armoredPoliceWheelPrefab != null)
                    {
                        MountArmoredWheels(visual, _assetCatalog.armoredPoliceWheelPrefab);
                    }

                    var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(visual);
                    if (bounds.size.sqrMagnitude > 0.01f)
                    {
                        if (!visual.GetComponentInChildren<LODGroup>(true))
                        {
                            var lod = visual.AddComponent<LODGroup>();
                            lod.SetLODs(new[] { new LOD(0.015f, visual.GetComponentsInChildren<Renderer>()) });
                            lod.RecalculateBounds();
                        }
                        var box = root.AddComponent<BoxCollider>();
                        box.center = root.transform.InverseTransformPoint(bounds.center);
                        box.size = new Vector3(
                            Mathf.Clamp(bounds.size.x, 1.5f, 3.0f),
                            Mathf.Clamp(bounds.size.y, 1.1f, 2.6f),
                            Mathf.Clamp(bounds.size.z, 3.2f, 6.5f));
                    }
                }
            }

            root.transform.rotation = Quaternion.Euler(0f, yawDegrees, 0f);

            var controller = root.AddComponent<RealisticVehicleController>();
            controller.Initialize(cfg, _registry, _audioController, rec.State);
            if (rec != null && rec.Upgrades != null)
            {
                controller.ApplyUpgradeState(rec.Upgrades);
            }
            return controller;
        }

        private GameObject ResolvePrefabForClass(string vehicleClass)
        {
            if (_assetCatalog == null) return null;

            if (string.Equals(vehicleClass, "SportsCoupe", StringComparison.OrdinalIgnoreCase))
            {
                return _assetCatalog.sportsCoupePrefab ?? _assetCatalog.sedanPrefab;
            }
            if (string.Equals(vehicleClass, "ArmoredPolice", StringComparison.OrdinalIgnoreCase))
            {
                return _assetCatalog.armoredPolicePrefab ?? _assetCatalog.policeCarPrefab ?? _assetCatalog.sedanPrefab;
            }
            if (string.Equals(vehicleClass, "PoliceCar", StringComparison.OrdinalIgnoreCase))
            {
                return _assetCatalog.policeCarPrefab ?? _assetCatalog.armoredPolicePrefab ?? _assetCatalog.sedanPrefab;
            }
            return _assetCatalog.sedanPrefab ?? _assetCatalog.sportsCoupePrefab ?? _assetCatalog.policeCarPrefab;
        }

        private static float ResolveTargetDimension(string vehicleClass)
        {
            if (string.Equals(vehicleClass, "ArmoredPolice", StringComparison.OrdinalIgnoreCase)) return 5.6f;
            if (string.Equals(vehicleClass, "PoliceCar", StringComparison.OrdinalIgnoreCase)) return 4.9f;
            return 4.6f;
        }

        private static void MountArmoredWheels(GameObject armoredRoot, GameObject wheelPrefab)
        {
            var bounds = NeonDistrictWorldBuilder.ComputeCombinedBounds(armoredRoot);
            if (bounds.size.sqrMagnitude < 0.01f) return;

            float halfX = bounds.extents.x * 0.82f;
            float halfZ = bounds.extents.z * 0.62f;
            float wheelY = bounds.min.y + 0.45f;
            Vector3[] offsets =
            {
                new Vector3(-halfX, wheelY, halfZ),
                new Vector3(halfX, wheelY, halfZ),
                new Vector3(-halfX, wheelY, -halfZ),
                new Vector3(halfX, wheelY, -halfZ)
            };

            for (int i = 0; i < offsets.Length; i++)
            {
                var wheel = Instantiate(wheelPrefab, armoredRoot.transform);
                wheel.name = $"AMR_Wheel_{i + 1}";
                var tire = NeonDistrictWorldBuilder.ComputeCombinedBounds(wheel);
                if (tire.size.y > 0.001f)
                    wheel.transform.localScale *= 0.9f / tire.size.y;
                Vector3 center = new Vector3(bounds.center.x + offsets[i].x, offsets[i].y, bounds.center.z + offsets[i].z);
                wheel.transform.position += center - NeonDistrictWorldBuilder.ComputeCombinedBounds(wheel).center;
                foreach (var c in wheel.GetComponentsInChildren<Collider>(true))
                {
                    c.enabled = false;
                }
            }
        }

        private static Vector3 FindStreetPickup(RealisticVehicleController vehicle)
        {
            var boot = NeonDistrictBootstrap.Instance;
            if (!boot || !boot.PlayerRig || boot.WorldResult == null) return DefaultStreetDeployPoint;
            Vector3 spawn = boot.WorldResult.PlayerSpawnPoint;
            // Match the garage UI pickup when restoring a street car near the starting avenue.
            if (Vector3.Distance(boot.PlayerRig.transform.position, spawn) >= 2f) return DefaultStreetDeployPoint;
            Vector3 pickup = spawn + new Vector3(1.5f, 0.01f, 5f);
            if (IsClear(pickup)) return pickup;
            for (int i = 0; i < 4; i++)
            {
                Vector3 point = new Vector3(1.5f, 0.06f, DefaultStreetDeployPoint.z - i * 7f);
                if (IsClear(point)) return point;
            }
            return DefaultStreetDeployPoint;

            bool IsClear(Vector3 point)
            {
                foreach (var hit in Physics.OverlapBox(point + Vector3.up, new Vector3(1.3f, 0.9f, 2.5f),
                    Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (!vehicle || !hit.transform.IsChildOf(vehicle.transform)) return false;
                }
                return true;
            }
        }

        private bool IsBoundToRegistry(string vehicleId) =>
            _boundRegistries.TryGetValue(vehicleId, out var bound) && ReferenceEquals(bound, _registry);

        private static Vector3 ParkingPosition(bool impounded, int slot) =>
            impounded ? ImpoundLotOrigin + Vector3.back * (slot * ImpoundSpacing) : ShowroomSlots[slot];

        private static int FindParkingSlot(Vector3 position, bool impounded)
        {
            // Ignore suspension height and allow drift within half the minimum bay spacing.
            int first = impounded ? Mathf.Max(0, Mathf.RoundToInt((ImpoundLotOrigin.z - position.z) / ImpoundSpacing)) : 0;
            int end = impounded ? first + 1 : ShowroomSlots.Length;
            for (int i = first; i < end; i++)
            {
                Vector3 offset = position - ParkingPosition(impounded, i);
                offset.y = 0f;
                if (offset.sqrMagnitude < 4f) return i;
            }
            return -1;
        }

        private static void HideOverlappingStaticShowroomVehicles()
        {
            string[] staticNames = { "Vehicle_Sedan_Showroom", "Vehicle_SportsCoupe_Showroom" };
            for (int i = 0; i < staticNames.Length; i++)
            {
                var go = GameObject.Find(staticNames[i]);
                if (go != null)
                {
                    go.SetActive(false);
                }
            }
        }
    }
}
