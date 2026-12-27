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

        private const string StarterId = "veh_sedan_01";
        private static readonly Vector3 StarterPoint = new Vector3(4.5f, 0.06f, -10.9f);
        private static readonly Vector3 DefaultStreetDeployPoint = new Vector3(4.0f, 0.06f, -26.0f);
        private static readonly Vector3 ImpoundLotOrigin = new Vector3(-22.0f, NeonDistrictWorldBuilder.SidewalkHeight + 0.06f, -16.0f);

        public int ActiveVehicleCount => _activeVehicles.Count;
        public VehicleRegistry Registry => _registry;

        public void Initialize(
            VehicleRegistry registry,
            ExternalConfigCatalog configCatalog,
            RealisticAssetCatalog assetCatalog,
            UrbanAudioController audioController = null,
            bool hideStaticShowroomPlaceholders = true)
        {
            bool newRegistry = !ReferenceEquals(_registry, registry);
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

            if (newRegistry && registry.OwnedCount == 0)
                registry.RegisterOwnedVehicle(StarterId, VehicleState.StreetInUse);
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
            var ownedSet = new HashSet<string>(StringComparer.Ordinal);
            int showroomIndex = 0;
            int impoundIndex = 0;

            for (int i = 0; i < owned.Count; i++)
            {
                var rec = owned[i];
                ownedSet.Add(rec.VehicleId);

                if (!_configCatalog.TryGetVehicle(rec.VehicleId, out var cfg))
                {
                    continue;
                }

                if (!_activeVehicles.TryGetValue(rec.VehicleId, out var ctrl) || ctrl == null)
                {
                    GetSlotForState(rec.State, ref showroomIndex, ref impoundIndex, out Vector3 spawnPos, out float spawnYaw);
                    if (rec.VehicleId == StarterId && rec.State == VehicleState.StreetInUse)
                        spawnPos = StarterPoint;
                    ctrl = CreateVehicleInstance(cfg, rec, spawnPos, spawnYaw);
                    if (ctrl != null)
                    {
                        _activeVehicles[rec.VehicleId] = ctrl;
                        _boundRegistries[rec.VehicleId] = _registry;
                    }
                    continue;
                }

                VehicleState prevState = ctrl.CurrentState;
                bool registryRebound = !_boundRegistries.TryGetValue(rec.VehicleId, out var boundRegistry) ||
                    !ReferenceEquals(boundRegistry, _registry);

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

                if (rec.State == VehicleState.GarageParked && (registryRebound || prevState != VehicleState.GarageParked))
                {
                    GetSlotForState(VehicleState.GarageParked, ref showroomIndex, ref impoundIndex, out Vector3 slotPos, out float slotYaw);
                    ctrl.SetPlayerControlled(false);
                    ctrl.TeleportAndReset(slotPos, slotYaw);
                }
                else if (rec.State == VehicleState.PoliceImpounded && (registryRebound || prevState != VehicleState.PoliceImpounded))
                {
                    GetSlotForState(VehicleState.PoliceImpounded, ref showroomIndex, ref impoundIndex, out Vector3 impPos, out float impYaw);
                    ctrl.SetPlayerControlled(false);
                    ctrl.TeleportAndReset(impPos, impYaw);
                }
                else if (registryRebound)
                {
                    GetSlotForState(rec.State, ref showroomIndex, ref impoundIndex, out Vector3 reboundPos, out float reboundYaw);
                    if (rec.VehicleId == StarterId && rec.State == VehicleState.StreetInUse)
                        reboundPos = StarterPoint;
                    ctrl.SetPlayerControlled(false);
                    ctrl.TeleportAndReset(reboundPos, reboundYaw);
                }
                else if (rec.State == VehicleState.GarageParked)
                {
                    showroomIndex++;
                }
                else if (rec.State == VehicleState.PoliceImpounded)
                {
                    impoundIndex++;
                }
            }

            // Destroy any vehicle no longer owned (e.g. sold)
            var toRemove = new List<string>();
            foreach (var kv in _activeVehicles)
            {
                if (!ownedSet.Contains(kv.Key))
                {
                    if (kv.Value != null)
                    {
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
                Vector3 pos = streetPosition ?? DefaultStreetDeployPoint;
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
                wheel.transform.position = new Vector3(bounds.center.x + offsets[i].x, offsets[i].y, bounds.center.z + offsets[i].z);
                wheel.transform.localScale = Vector3.one * 0.9f;
                foreach (var c in wheel.GetComponentsInChildren<Collider>(true))
                {
                    c.enabled = false;
                }
            }
        }

        private static void GetSlotForState(
            VehicleState state,
            ref int showroomIndex,
            ref int impoundIndex,
            out Vector3 pos,
            out float yaw)
        {
            if (state == VehicleState.StreetInUse)
            {
                pos = DefaultStreetDeployPoint;
                yaw = 0f;
                return;
            }

            if (state == VehicleState.PoliceImpounded)
            {
                int idx = impoundIndex++;
                pos = ImpoundLotOrigin + new Vector3(0f, 0f, -idx * 6.0f);
                yaw = 90f;
                return;
            }

            int slot = showroomIndex % ShowroomSlots.Length;
            showroomIndex++;
            pos = ShowroomSlots[slot];
            yaw = ShowroomYaws[slot];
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
