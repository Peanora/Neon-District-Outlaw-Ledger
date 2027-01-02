using System;
using System.Collections.Generic;
using UnityEngine;

namespace NeonDistrict.World
{
    public enum WorldLandmarkKind
    {
        ShadowTrailStart = 0,
        ShadowTrailDealSite = 1,
        ShadowTrailStealthVantage = 2,
        ShadowTrailEmployerDropoff = 3,
        ShadowTrailRivalDropoff = 4
    }

    [Serializable]
    public sealed class WorldLandmarkMetadata
    {
        public string LandmarkId;
        public string LabelZh;
        public WorldLandmarkKind Kind;
        public Vector3 WorldPosition;
        public float Radius;

        public WorldLandmarkMetadata()
        {
            LandmarkId = string.Empty;
            LabelZh = string.Empty;
        }

        public WorldLandmarkMetadata(string id, string labelZh, WorldLandmarkKind kind, Vector3 position, float radius)
        {
            LandmarkId = id ?? string.Empty;
            LabelZh = labelZh ?? string.Empty;
            Kind = kind;
            WorldPosition = position;
            Radius = Mathf.Max(1f, radius);
        }

        public WorldLandmarkMetadata Clone()
        {
            return new WorldLandmarkMetadata(LandmarkId, LabelZh, Kind, WorldPosition, Radius);
        }
    }

    /// <summary>
    /// Pure World-layer cover props and contract landmark coordinates.
    /// Strictly references only UnityEngine and NeonDistrict.World/Core (zero Gameplay references).
    /// </summary>
    public sealed class NeonDistrictCoverAndLandmarks : MonoBehaviour
    {
        public const string RootObjectName = "NeonDistrict_CoverAndLandmarks";

        private readonly List<WorldCoverSpotMetadata> _coverSpots = new List<WorldCoverSpotMetadata>();
        private readonly List<WorldLandmarkMetadata> _landmarks = new List<WorldLandmarkMetadata>();
        private readonly List<Vector3> _primaryShadowTrailRoute = new List<Vector3>();
        private readonly List<Vector3> _evasiveShadowTrailRoute = new List<Vector3>();
        private readonly List<GameObject> _spawnedProps = new List<GameObject>();

        private bool _isBuilt;

        public bool IsBuilt => _isBuilt;
        public IReadOnlyList<WorldCoverSpotMetadata> CoverSpots => _coverSpots;
        public IReadOnlyList<WorldLandmarkMetadata> Landmarks => _landmarks;
        public IReadOnlyList<Vector3> PrimaryShadowTrailRoute => _primaryShadowTrailRoute;
        public IReadOnlyList<Vector3> EvasiveShadowTrailRoute => _evasiveShadowTrailRoute;
        public int SpawnedPropCount => _spawnedProps.Count;

        public static NeonDistrictCoverAndLandmarks EnsureInWorld(
            Transform worldRoot = null,
            RealisticAssetCatalog catalog = null)
        {
            var existing = FindFirstObjectByType<NeonDistrictCoverAndLandmarks>();
            if (existing != null)
            {
                if (!existing.IsBuilt)
                {
                    existing.BuildIfNeeded(catalog);
                }
                return existing;
            }

            Transform parent = worldRoot;
            if (parent == null)
            {
                var worldGo = GameObject.Find(NeonDistrictWorldBuilder.WorldRootName);
                if (worldGo != null) parent = worldGo.transform;
            }

            var rootGo = new GameObject(RootObjectName);
            if (parent != null)
            {
                rootGo.transform.SetParent(parent, false);
            }

            var component = rootGo.AddComponent<NeonDistrictCoverAndLandmarks>();
            component.BuildIfNeeded(catalog);
            return component;
        }

        public void BuildIfNeeded(RealisticAssetCatalog catalog = null)
        {
            if (_isBuilt) return;

            var activeCatalog = catalog != null ? catalog : RealisticAssetCatalog.LoadOrCreateRuntime();
            BuildRouteWaypoints();
            BuildLandmarks(activeCatalog);
            BuildStreetCoverSpots(activeCatalog);
            _isBuilt = true;
        }

        public bool TryGetLandmark(WorldLandmarkKind kind, out WorldLandmarkMetadata landmark)
        {
            for (int i = 0; i < _landmarks.Count; i++)
            {
                if (_landmarks[i].Kind == kind)
                {
                    landmark = _landmarks[i];
                    return true;
                }
            }
            landmark = null;
            return false;
        }

        public Vector3 GetLandmarkPosition(WorldLandmarkKind kind, Vector3 fallback)
        {
            return TryGetLandmark(kind, out var lm) ? lm.WorldPosition : fallback;
        }

        public WorldCoverSpotMetadata FindNearestCoverSpot(Vector3 worldPos, float maxDistance = float.MaxValue)
        {
            WorldCoverSpotMetadata best = null;
            float bestDist = maxDistance;
            for (int i = 0; i < _coverSpots.Count; i++)
            {
                float d = _coverSpots[i].DistanceTo(worldPos);
                if (d <= bestDist)
                {
                    bestDist = d;
                    best = _coverSpots[i];
                }
            }
            return best;
        }

        public bool IsPointInCover(Vector3 worldPos, float padding = 1.6f)
        {
            for (int i = 0; i < _coverSpots.Count; i++)
            {
                Bounds expanded = _coverSpots[i].Bounds;
                expanded.Expand(padding * 2f);
                if (expanded.Contains(worldPos))
                {
                    return true;
                }
            }
            return false;
        }

        private void BuildRouteWaypoints()
        {
            _primaryShadowTrailRoute.Clear();
            _primaryShadowTrailRoute.Add(new Vector3(4.0f, 0.04f, -44.0f));
            _primaryShadowTrailRoute.Add(new Vector3(4.0f, 0.04f, -4.0f));
            _primaryShadowTrailRoute.Add(new Vector3(4.0f, 0.04f, 44.0f));
            _primaryShadowTrailRoute.Add(new Vector3(4.0f, 0.04f, 4.0f));
            _primaryShadowTrailRoute.Add(new Vector3(-36.0f, 0.04f, 4.0f));
            _primaryShadowTrailRoute.Add(new Vector3(-42.0f, 0.04f, -18.0f));

            _evasiveShadowTrailRoute.Clear();
            _evasiveShadowTrailRoute.Add(new Vector3(4.0f, 0.04f, -4.0f));
            _evasiveShadowTrailRoute.Add(new Vector3(46.0f, 0.04f, -4.0f));
            _evasiveShadowTrailRoute.Add(new Vector3(46.0f, 0.04f, 4.0f));
            _evasiveShadowTrailRoute.Add(new Vector3(-4.0f, 0.04f, 4.0f));
            _evasiveShadowTrailRoute.Add(new Vector3(-4.0f, 0.04f, -46.0f));
            _evasiveShadowTrailRoute.Add(new Vector3(-42.0f, 0.04f, -18.0f));
        }

        private void BuildLandmarks(RealisticAssetCatalog catalog)
        {
            _landmarks.Clear();

            float sidewalkY = NeonDistrictWorldBuilder.SidewalkHeight;
            Vector3 startPos = new Vector3(4.0f, 0.04f, -44.0f);
            Vector3 dealPos = new Vector3(-42.0f, sidewalkY, -24.0f);
            Vector3 vantagePos = new Vector3(-28.0f, sidewalkY, -22.0f);
            Vector3 employerPos = new Vector3(36.0f, sidewalkY, 32.0f);
            Vector3 rivalPos = new Vector3(-42.0f, sidewalkY, -46.0f);

            _landmarks.Add(new WorldLandmarkMetadata("lm_shadow_start", "暗线追踪起点", WorldLandmarkKind.ShadowTrailStart, startPos, 10f));
            _landmarks.Add(new WorldLandmarkMetadata("lm_shadow_deal", "神秘交易隐蔽点", WorldLandmarkKind.ShadowTrailDealSite, dealPos, 12f));
            _landmarks.Add(new WorldLandmarkMetadata("lm_shadow_vantage", "隐蔽观察掩体位", WorldLandmarkKind.ShadowTrailStealthVantage, vantagePos, 6.5f));
            _landmarks.Add(new WorldLandmarkMetadata("lm_shadow_employer", "雇主情报交付点（街区商会）", WorldLandmarkKind.ShadowTrailEmployerDropoff, employerPos, 6.5f));
            _landmarks.Add(new WorldLandmarkMetadata("lm_shadow_rival", "敌对势力黑市收购点（工业辛迪加）", WorldLandmarkKind.ShadowTrailRivalDropoff, rivalPos, 6.5f));

            var landmarkGroup = new GameObject("ShadowTrail_Landmarks").transform;
            landmarkGroup.SetParent(transform, false);

            // Deal site visual props (military crates + chainlink fence + subtle amber marker)
            PlaceCoverOrProp(
                catalog != null ? catalog.militaryCratePrefab : null,
                landmarkGroup,
                "DealSite_CargoCrate_A",
                dealPos + new Vector3(-2.0f, 0f, -1.5f),
                20f,
                1.65f,
                new Vector3(1.5f, 1.1f, 1.2f),
                new Color(0.32f, 0.35f, 0.28f),
                catalog);
            PlaceCoverOrProp(
                catalog != null ? catalog.chainlinkFencePrefab : null,
                landmarkGroup,
                "DealSite_PerimeterFence",
                dealPos + new Vector3(-4.2f, 0f, 0.5f),
                90f,
                3.6f,
                new Vector3(3.4f, 2.2f, 0.2f),
                new Color(0.38f, 0.42f, 0.46f),
                catalog);

            // Employer landmark totem (Cyan faction accent)
            BuildLandmarkTotem(
                landmarkGroup,
                "Landmark_EmployerDropoff",
                employerPos,
                catalog != null ? catalog.utilityBoxPrefab : null,
                new Color(0.15f, 0.88f, 1.0f),
                catalog);

            // Rival landmark totem (Amber-Crimson faction accent)
            BuildLandmarkTotem(
                landmarkGroup,
                "Landmark_RivalDropoff",
                rivalPos,
                catalog != null ? catalog.militaryCratePrefab : null,
                new Color(1.0f, 0.34f, 0.14f),
                catalog);
        }

        private void BuildStreetCoverSpots(RealisticAssetCatalog catalog)
        {
            _coverSpots.Clear();

            var coverGroup = new GameObject("TacticalCoverSpots").transform;
            coverGroup.SetParent(transform, false);

            float sw = NeonDistrictWorldBuilder.SidewalkHeight;
            var definitions = new (string id, Vector3 pos, float yaw, int propKind)[]
            {
                // Stealth vantage cover near Shadow Trail deal site
                ("cover_deal_vantage_1", new Vector3(-28.0f, sw, -22.0f), 90f, 0),
                ("cover_deal_vantage_2", new Vector3(-31.5f, sw, -15.5f), 135f, 1),
                // Commercial & Residential avenue cover spots (useful for stealth & police pursuit hiding)
                ("cover_avenue_ne_1", new Vector3(11.2f, sw, 18.0f), 0f, 0),
                ("cover_avenue_nw_1", new Vector3(-11.2f, sw, 26.0f), 180f, 2),
                ("cover_avenue_sw_1", new Vector3(-11.2f, sw, -24.0f), 0f, 1),
                ("cover_avenue_se_1", new Vector3(11.2f, sw, -18.0f), 180f, 2),
                // Alley & dock tactical cover
                ("cover_dock_alley_1", new Vector3(-26.0f, sw, -38.0f), 45f, 1),
                ("cover_plaza_corner_1", new Vector3(24.0f, sw, 24.0f), 270f, 0)
            };

            for (int i = 0; i < definitions.Length; i++)
            {
                var def = definitions[i];
                GameObject prefab = null;
                float targetDim = 2.4f;
                Vector3 fallbackScale = new Vector3(2.4f, 1.25f, 0.85f);
                Color fallbackTint = new Color(0.55f, 0.56f, 0.58f);

                if (catalog != null)
                {
                    if (def.propKind == 0)
                    {
                        prefab = catalog.concreteBarrierPrefab;
                        targetDim = 2.6f;
                    }
                    else if (def.propKind == 1)
                    {
                        prefab = catalog.militaryCratePrefab;
                        targetDim = 1.85f;
                        fallbackScale = new Vector3(1.8f, 1.25f, 1.3f);
                        fallbackTint = new Color(0.30f, 0.36f, 0.28f);
                    }
                    else
                    {
                        prefab = catalog.utilityBoxPrefab;
                        targetDim = 1.75f;
                        fallbackScale = new Vector3(1.25f, 1.65f, 0.85f);
                        fallbackTint = new Color(0.34f, 0.40f, 0.44f);
                    }
                }

                var propGo = PlaceCoverOrProp(
                    prefab,
                    coverGroup,
                    "CoverProp_" + def.id,
                    def.pos,
                    def.yaw,
                    targetDim,
                    fallbackScale,
                    fallbackTint,
                    catalog);

                Bounds coverBounds = propGo != null
                    ? NeonDistrictWorldBuilder.ComputeCombinedBounds(propGo)
                    : new Bounds(def.pos + Vector3.up * 0.65f, fallbackScale);
                if (coverBounds.size.sqrMagnitude < 0.05f)
                {
                    coverBounds = new Bounds(def.pos + Vector3.up * 0.65f, fallbackScale);
                }

                Vector3 forward = Quaternion.Euler(0f, def.yaw, 0f) * Vector3.forward;
                _coverSpots.Add(new WorldCoverSpotMetadata(
                    def.id,
                    def.pos,
                    coverBounds,
                    forward,
                    isOccupied: false));
            }
        }

        private GameObject PlaceCoverOrProp(
            GameObject prefab,
            Transform parent,
            string instanceName,
            Vector3 worldPos,
            float yawDegrees,
            float targetMaxDim,
            Vector3 fallbackScale,
            Color fallbackTint,
            RealisticAssetCatalog catalog)
        {
            GameObject go = null;
            if (prefab != null)
            {
                int unused = 0;
                go = NeonDistrictWorldBuilder.PlaceGroundedAsset(
                    prefab,
                    parent,
                    instanceName,
                    worldPos,
                    yawDegrees,
                    targetMaxDim,
                    addBoxCollider: true,
                    addLodCulling: true,
                    ref unused);
            }

            if (go == null)
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = instanceName;
                go.transform.SetParent(parent, false);
                go.transform.SetPositionAndRotation(
                    worldPos + new Vector3(0f, fallbackScale.y * 0.5f, 0f),
                    Quaternion.Euler(0f, yawDegrees, 0f));
                go.transform.localScale = fallbackScale;

                PbrTextureSet pbr = catalog != null ? catalog.curbPbr : default;
                var mat = RealisticAssetCatalog.CreateUrpPbrMaterial(
                    "Mat_" + instanceName,
                    pbr,
                    new Vector2(2f, 2f),
                    0.32f,
                    fallbackTint,
                    catalog: catalog);
                if (mat != null)
                {
                    var r = go.GetComponent<Renderer>();
                    if (r != null) r.sharedMaterial = mat;
                }
            }

            _spawnedProps.Add(go);
            return go;
        }

        private void BuildLandmarkTotem(
            Transform parent,
            string name,
            Vector3 worldPos,
            GameObject basePrefab,
            Color accentColor,
            RealisticAssetCatalog catalog)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.position = worldPos;
            _spawnedProps.Add(root);

            PlaceCoverOrProp(
                basePrefab,
                root.transform,
                name + "_Base",
                worldPos,
                0f,
                1.5f,
                new Vector3(1.2f, 1.4f, 0.8f),
                new Color(0.28f, 0.30f, 0.34f),
                catalog);

            var accentMat = RealisticAssetCatalog.CreateEmissiveMaterial(
                "Mat_" + name + "_Accent",
                accentColor,
                accentColor,
                3.0f,
                catalog);
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = name + "_AccentBar";
            bar.transform.SetParent(root.transform, false);
            bar.transform.localPosition = new Vector3(0f, 2.05f, 0f);
            bar.transform.localScale = new Vector3(1.1f, 0.16f, 0.16f);
            if (accentMat != null)
            {
                var r = bar.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = accentMat;
            }
            var col = bar.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
        }
    }
}
