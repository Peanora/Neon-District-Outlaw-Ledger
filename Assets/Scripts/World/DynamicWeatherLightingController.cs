using System;
using System.Collections.Generic;
using NeonDistrict.Core.Models;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NeonDistrict.World
{
    public static class NeonDistrictStreetLayout
    {
        public static bool EnsureBuildingGrounding(Transform buildingRoot, Bounds facadeWorldBounds)
        {
            if (!buildingRoot)
            {
                Debug.LogWarning("Building grounding skipped: missing root");
                return false;
            }

            var size = facadeWorldBounds.size;
            if (!float.IsFinite(facadeWorldBounds.center.sqrMagnitude) ||
                !float.IsFinite(size.sqrMagnitude) || Mathf.Min(size.x, size.y, size.z) < .01f)
            {
                Debug.LogWarning("Building grounding skipped: invalid facade bounds", buildingRoot);
                return false;
            }

            // Keep the original lot grade for custom sites. The builder remeasures in
            // local space to avoid widening rotated facades or including existing solids.
            float groundY = buildingRoot.position.y;
            if (NeonDistrictWorldBuilder.IsDistrictBuilding(buildingRoot))
                groundY = NeonDistrictWorldBuilder.SidewalkHeight;
            else if (buildingRoot.parent && buildingRoot.parent.name == "PerimeterEnclosure")
                groundY = 0f;
            else if (buildingRoot.Find("GroundBase") is Transform plinth &&
                     plinth.TryGetComponent<MeshRenderer>(out var foundation) && foundation.bounds.size.y > 0f)
                groundY = foundation.bounds.min.y + .005f; // Undo the builder's contact inset.
            if (facadeWorldBounds.max.y <= groundY)
            {
                Debug.LogWarning("Building grounding skipped: facade below ground", buildingRoot);
                return false;
            }
            return NeonDistrictWorldBuilder.EnsureBuildingGrounding(buildingRoot, groundY);
        }
    }

    [Serializable]
    public struct WeatherLightingState
    {
        public WeatherMode CurrentMode;
        public WeatherMode TargetMode;
        public bool IsTransitioning;
        public float RainNightBlend;
        public float SunIntensity;
        public float SunColorTemperature;
        public float AmbientIntensity;
        public float FogDensity;
        public float NeonEmissionMultiplier;
        public float StreetlightIntensityMultiplier;
        public float RainParticleRate;
        public float RoadWetnessSmoothness;
        public float AmbientRainVolume;
        public float SkyboxExposure;
    }

    public sealed class DynamicWeatherLightingController : MonoBehaviour
    {
        private struct NeonMaterialEntry
        {
            public Material Material;
            public Color BaseEmissionColor;
            public float BaseIntensity;
        }

        private struct StreetlightEntry
        {
            public Light Light;
            public float BaseIntensity;
            public Color BaseColor;
            public float BaseRange;
        }

        private struct RoadMaterialEntry
        {
            public Material Material;
            public Color DryBaseColor;
            public float DrySmoothness;
            public float DryBumpScale;
        }

        public static DynamicWeatherLightingController Instance { get; private set; }

        private readonly List<NeonMaterialEntry> _neonMaterials = new List<NeonMaterialEntry>();
        private readonly List<StreetlightEntry> _streetlights = new List<StreetlightEntry>();
        private readonly List<RoadMaterialEntry> _roadMaterials = new List<RoadMaterialEntry>();
        private readonly Dictionary<Material, Material> _copies = new Dictionary<Material, Material>();
        private readonly List<(Renderer renderer, int slot, Material source)> _bindings = new();
        private readonly List<(Material source, Material copy)> _windows = new();

        private RealisticAssetCatalog _catalog;
        private WeatherPresetConfig _duskPreset;
        private WeatherPresetConfig _nightPreset;
        private Transform _rainAnchor;
        private ParticleSystem _rainParticles;
        private Material _rainParticleMaterial;
        private AudioSource _rainAmbienceSource;
        private AudioSource _nightLayerSource;
        private AudioClip _proceduralRainClip;
        private AudioClip _proceduralNightBedClip;
        private Light _directionalLight;
        private Material _skyboxMaterial;
        [SerializeField] private Material duskSkybox;
        [SerializeField] private Material rainSkybox;
        private Material _duskCopy, _rainCopy;
        private Volume _volume;
        private Bloom _bloom;
        private ColorAdjustments _colors;
        private WhiteBalance _balance;
        private ReflectionProbe[] _probes;
        private int _nextProbe;

        private bool _initialized;
        private Color _sky, _equator, _ground;
        private AmbientMode _duskAmbientMode;
        private float _blendStart;
        private float _blendTarget;
        private float _transitionElapsed;
        private float _transitionDuration = 2.5f;

        public WeatherMode CurrentMode { get; private set; } = WeatherMode.ClearDusk;
        public WeatherMode TargetMode { get; private set; } = WeatherMode.ClearDusk;
        public bool IsTransitioning { get; private set; }
        public float RainNightBlend { get; private set; }
        public float TransitionProgress =>
            !IsTransitioning || _transitionDuration <= 0.0001f
                ? 1f
                : Mathf.Clamp01(_transitionElapsed / _transitionDuration);
        public WeatherLightingState CurrentState { get; private set; }

        public ParticleSystem RainParticleSystem => _rainParticles;
        public AudioSource RainAmbienceSource => _rainAmbienceSource;
        public Light DirectionalLight => _directionalLight;
        public Material ActiveSkyboxMaterial => _skyboxMaterial;
        public Transform RainAnchor => _rainAnchor;
        public int RegisteredNeonMaterialCount => _neonMaterials.Count;
        public int RegisteredStreetlightCount => _streetlights.Count;
        public int RegisteredRoadMaterialCount => _roadMaterials.Count;

        public event Action<WeatherMode> OnWeatherChanged;
        public event Action<WeatherMode, WeatherMode> OnWeatherTransitionStarted;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            foreach (var (renderer, slot, source) in _bindings)
            {
                if (!renderer) continue;
                var slots = renderer.sharedMaterials;
                if (slot >= slots.Length || slots[slot] != _copies[source]) continue;
                slots[slot] = source;
                renderer.sharedMaterials = slots;
            }
            foreach (var copy in _copies.Values) Release(copy);
            if (Instance == this)
            {
                Instance = null;
            }
            Release(_proceduralRainClip);
            Release(_proceduralNightBedClip);
            Release(_rainParticleMaterial);
            Release(_duskCopy);
            Release(_rainCopy);
        }

        private static void Release(UnityEngine.Object owned)
        {
            if (!owned) return;
            if (Application.isPlaying) Destroy(owned);
            else DestroyImmediate(owned);
        }

        public void Initialize(
            RealisticAssetCatalog catalog,
            Transform rainAnchor = null,
            WeatherMode initialMode = WeatherMode.ClearDusk)
        {
            _catalog = catalog != null ? catalog : RealisticAssetCatalog.LoadOrCreateRuntime();
            if (rainAnchor != null)
            {
                _rainAnchor = rainAnchor;
            }

            if (_duskPreset == null) _duskPreset = CreateDefaultDuskPreset();
            if (_nightPreset == null) _nightPreset = CreateDefaultNightPreset();

            EnsureDirectionalLight();
            EnsureRainParticleSystem();
            EnsureRainAudioSources();

            if (_neonMaterials.Count == 0 && _streetlights.Count == 0 && _roadMaterials.Count == 0)
            {
                AutoDiscoverWorldTargets(transform.root != null ? transform.root.gameObject : gameObject);
            }

            Instance = this;
            if (_initialized && IsTransitioning)
            {
                ApplyBlend(RainNightBlend, allowGiUpdate: false);
                return;
            }
            if (!_initialized)
            {
                _duskAmbientMode = RenderSettings.ambientMode;
                _sky = RenderSettings.ambientSkyColor;
                _equator = RenderSettings.ambientEquatorColor;
                _ground = RenderSettings.ambientGroundColor;
            }
            _initialized = true;
            SetWeather(initialMode, transitionDurationSeconds: 0f, immediate: true);
        }

        public void BindVisualEnvironment(Volume volume, ReflectionProbe[] probes, Material duskSkybox, Material rainSkybox)
        {
            if (!volume) throw new ArgumentNullException(nameof(volume));
            if (probes == null) throw new ArgumentNullException(nameof(probes));
            if (!duskSkybox) throw new ArgumentNullException(nameof(duskSkybox));
            if (!rainSkybox) throw new ArgumentNullException(nameof(rainSkybox));
            BindEnvironmentCore(volume, probes, duskSkybox, rainSkybox);
        }

        private void BindEnvironmentCore(Volume volume, ReflectionProbe[] probes, Material duskSkybox, Material rainSkybox)
        {
            if (probes.Length != 3 || !HasRegion(probes, NeonDistrictVisualSetup.MainIntersection) ||
                !HasRegion(probes, NeonDistrictVisualSetup.CommercialPlaza) ||
                !HasRegion(probes, NeonDistrictVisualSetup.IndustrialDock))
                throw new ArgumentException("Three distinct district probes are required.", nameof(probes));

            var profile = volume.profile;
            if (!profile.TryGet(out Bloom bloom) || !profile.TryGet(out ColorAdjustments colors))
                throw new InvalidOperationException("District volume profile is incomplete.");

            bool changed = _volume != volume || _bloom != bloom || this.duskSkybox != duskSkybox ||
                this.rainSkybox != rainSkybox || _probes == null || !Array.TrueForAll(probes, p => Array.IndexOf(_probes, p) >= 0);
            _volume = volume;
            _bloom = bloom;
            _colors = colors;
            profile.TryGet(out _balance);
            foreach (var probe in probes)
            {
                probe.mode = ReflectionProbeMode.Realtime;
                probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
            }
            if (changed)
            {
                _probes = (ReflectionProbe[])probes.Clone();
                _nextProbe = 0;
                if (this.duskSkybox != duskSkybox || this.rainSkybox != rainSkybox)
                {
                    Release(_duskCopy);
                    Release(_rainCopy);
                    _duskCopy = _rainCopy = null;
                    this.duskSkybox = duskSkybox;
                    this.rainSkybox = rainSkybox;
                }
            }
            if (_initialized) ApplyBlend(RainNightBlend, allowGiUpdate: false);
            else ApplyGrading(RainNightBlend);
        }

        private static bool HasRegion(ReflectionProbe[] probes, string key) =>
            Array.Exists(probes, p => p && p.name == "ReflectionProbe_" + key);

        public void ApplyWeatherPresets(WeatherPresetConfig duskPreset, WeatherPresetConfig nightPreset)
        {
            if (duskPreset != null) _duskPreset = duskPreset;
            if (nightPreset != null) _nightPreset = nightPreset;
            if (_initialized)
            {
                ApplyBlend(RainNightBlend, allowGiUpdate: false);
            }
        }

        public void RegisterNeonMaterial(Material material, Color baseEmissionColor, float baseIntensity = 3.0f)
        {
            if (material == null) return;
            for (int i = 0; i < _neonMaterials.Count; i++)
            {
                if (ReferenceEquals(_neonMaterials[i].Material, material))
                {
                    return;
                }
            }
            _neonMaterials.Add(new NeonMaterialEntry
            {
                Material = material,
                BaseEmissionColor = baseEmissionColor,
                BaseIntensity = Mathf.Max(0.5f, baseIntensity)
            });
        }

        public void RegisterStreetlight(Light light, float baseIntensity)
        {
            if (light == null) return;
            for (int i = 0; i < _streetlights.Count; i++)
            {
                if (ReferenceEquals(_streetlights[i].Light, light))
                {
                    return;
                }
            }
            _streetlights.Add(new StreetlightEntry
            {
                Light = light,
                BaseIntensity = Mathf.Max(1f, baseIntensity),
                BaseColor = light.color,
                BaseRange = light.range
            });
        }

        public void RegisterRoadMaterial(Material material, float drySmoothness = 0.25f)
        {
            if (material == null) return;
            for (int i = 0; i < _roadMaterials.Count; i++)
            {
                if (ReferenceEquals(_roadMaterials[i].Material, material))
                {
                    return;
                }
            }
            Color dryColor = material.HasProperty("_BaseColor")
                ? material.GetColor("_BaseColor")
                : new Color(0.75f, 0.76f, 0.78f);
            float dryBumpScale = material.HasProperty("_BumpScale")
                ? material.GetFloat("_BumpScale")
                : 1.0f;
            _roadMaterials.Add(new RoadMaterialEntry
            {
                Material = material,
                DryBaseColor = dryColor,
                DrySmoothness = Mathf.Clamp01(drySmoothness),
                DryBumpScale = dryBumpScale
            });
        }

        public void RegisterRainAnchor(Transform anchor)
        {
            if (anchor == null) return;
            _rainAnchor = anchor;
            if (!_initialized) return;
            EnsureRainParticleSystem();
            ApplyRainParticles(CurrentState.RainParticleRate);
        }

        public void BindWorldMaterials(WorldBuildResult world)
        {
            if (world.AsphaltMaterial && _copies.TryGetValue(world.AsphaltMaterial, out var road))
                world.AsphaltMaterial = road;
            var neon = world.NeonEmissiveMaterials;
            for (int i = 0; i < neon.Count; i++)
                if (neon[i] && _copies.TryGetValue(neon[i], out var copy)) neon[i] = copy;
        }

        private static bool Contains(string value, string token) =>
            value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;

        public void AutoDiscoverWorldTargets(GameObject worldRoot)
        {
            if (worldRoot == null) return;

            var lights = worldRoot.GetComponentsInChildren<Light>(true);
            for (int i = 0; i < lights.Length; i++)
            {
                var l = lights[i];
                if (l == null || l.type != LightType.Point) continue;
                if (l.name.StartsWith("Safehouse_InteriorLight", StringComparison.Ordinal)) continue;
                RegisterStreetlight(l, l.intensity);
            }

            var renderers = worldRoot.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                var slots = r.sharedMaterials;
                bool changed = false;
                for (int slot = 0; slot < slots.Length; slot++)
                {
                    var source = slots[slot];
                    if (!source || _copies.ContainsValue(source)) continue;
                    bool road = Contains(r.name, "Asphalt") || Contains(source.name, "Asphalt");
                    bool neon = Contains(source.name, "Neon") || Contains(source.name, "LaneMarkings") ||
                        Contains(r.name, "Lightbox") || Contains(r.name, "LampHead");
                    bool window = Contains(source.name, "Window") || Contains(r.name, "Window") ||
                        Contains(source.name, "Glass");
                    if (window)
                        for (var parent = r.transform; parent; parent = parent.parent)
                            if (parent.name.StartsWith("Vehicle_", StringComparison.Ordinal)) window = false;
                    if (!road && (!(neon || window) || !source.HasProperty("_EmissionColor"))) continue;
                    if (!_copies.TryGetValue(source, out var mat))
                    {
                        mat = new Material(source) { name = source.name + " (Weather)" };
                        _copies.Add(source, mat);
                        if (road)
                            RegisterRoadMaterial(mat, mat.HasProperty("_Smoothness") ? mat.GetFloat("_Smoothness") : .28f);
                        else if (neon)
                        {
                            Color em = mat.GetColor("_EmissionColor");
                            float peak = em.maxColorComponent;
                            RegisterNeonMaterial(mat, peak > .01f ? em / peak : Color.cyan, peak > .01f ? peak : 3);
                        }
                        else _windows.Add((source, mat));
                    }
                    _bindings.Add((r, slot, source));
                    slots[slot] = mat;
                    changed = true;
                }
                if (changed) r.sharedMaterials = slots;
            }
        }

        public WeatherMode ToggleWeather(float? transitionDurationSeconds = null, bool immediate = false)
        {
            WeatherMode next = TargetMode == WeatherMode.ClearDusk
                ? WeatherMode.NeonRainyNight
                : WeatherMode.ClearDusk;
            SetWeather(next, transitionDurationSeconds, immediate);
            return next;
        }

        public void SetWeather(WeatherMode mode, float? transitionDurationSeconds = null, bool immediate = false)
        {
            if (!_initialized)
            {
                Initialize(_catalog, _rainAnchor, mode);
                return;
            }

            float targetBlend = mode == WeatherMode.NeonRainyNight ? 1f : 0f;
            WeatherMode previousTarget = TargetMode;
            TargetMode = mode;

            WeatherPresetConfig targetPreset = mode == WeatherMode.NeonRainyNight ? _nightPreset : _duskPreset;
            float defaultDuration = targetPreset != null && targetPreset.TransitionDurationSeconds > 0.01
                ? (float)targetPreset.TransitionDurationSeconds
                : 2.5f;
            float requestedDuration = transitionDurationSeconds.HasValue
                ? Mathf.Max(0f, transitionDurationSeconds.Value)
                : defaultDuration;

            if (immediate || requestedDuration <= 0.001f || Mathf.Abs(RainNightBlend - targetBlend) <= 0.0001f)
            {
                bool modeChanged = CurrentMode != mode;
                _blendStart = targetBlend;
                _blendTarget = targetBlend;
                _transitionElapsed = 0f;
                _transitionDuration = 0f;
                IsTransitioning = false;
                RainNightBlend = targetBlend;
                CurrentMode = mode;
                ApplyBlend(RainNightBlend, allowGiUpdate: true);
                if (modeChanged)
                {
                    OnWeatherChanged?.Invoke(CurrentMode);
                }
                return;
            }

            _blendStart = RainNightBlend;
            _blendTarget = targetBlend;
            _transitionElapsed = 0f;
            float remainingFraction = Mathf.Clamp01(Mathf.Abs(_blendTarget - _blendStart));
            _transitionDuration = Mathf.Max(0.05f, requestedDuration * Mathf.Max(0.2f, remainingFraction));
            IsTransitioning = true;

            if (previousTarget != TargetMode)
            {
                OnWeatherTransitionStarted?.Invoke(CurrentMode, TargetMode);
            }
            ApplyBlend(RainNightBlend, allowGiUpdate: false);
        }

        public void AdvanceTransition(float deltaTime)
        {
            if (!_initialized || !IsTransitioning || deltaTime <= 0f)
            {
                return;
            }

            _transitionElapsed += deltaTime;
            float rawT = _transitionDuration > 0.0001f
                ? Mathf.Clamp01(_transitionElapsed / _transitionDuration)
                : 1f;
            float easedT = Mathf.SmoothStep(0f, 1f, rawT);
            RainNightBlend = Mathf.Lerp(_blendStart, _blendTarget, easedT);

            if (rawT >= 1f)
            {
                RainNightBlend = _blendTarget;
                IsTransitioning = false;
                bool modeChanged = CurrentMode != TargetMode;
                CurrentMode = TargetMode;
                ApplyBlend(RainNightBlend, allowGiUpdate: true);
                if (modeChanged)
                {
                    OnWeatherChanged?.Invoke(CurrentMode);
                }
            }
            else
            {
                ApplyBlend(RainNightBlend, allowGiUpdate: false);
            }
        }

        private void Update()
        {
            if (IsTransitioning)
            {
                float dt = Time.deltaTime > 0f ? Time.deltaTime : Time.unscaledDeltaTime;
                AdvanceTransition(dt);
            }
        }

        private void LateUpdate()
        {
            FollowCameraForRain();
            if (!_initialized) return;
            // Visual setup creates the probes during the first main camera render.
            if (!_volume && transform.Find("ReflectionProbe_" + NeonDistrictVisualSetup.MainIntersection))
            {
                var volume = Array.Find(GetComponentsInChildren<Volume>(), v => v.isGlobal);
                var main = FindProbe(NeonDistrictVisualSetup.MainIntersection);
                var plaza = FindProbe(NeonDistrictVisualSetup.CommercialPlaza);
                var dock = FindProbe(NeonDistrictVisualSetup.IndustrialDock);
                if (volume && main && plaza && dock)
                    BindEnvironmentCore(volume, new[] { main, plaza, dock }, duskSkybox, rainSkybox);
            }
            if (IsTransitioning || _probes == null || _nextProbe >= _probes.Length) return;
            var probe = _probes[_nextProbe++];
            if (probe && probe.isActiveAndEnabled && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
                probe.RenderProbe();
        }

        private ReflectionProbe FindProbe(string key) =>
            transform.Find("ReflectionProbe_" + key)?.GetComponent<ReflectionProbe>();

        private void FollowCameraForRain()
        {
            if (_rainAnchor == null) return;
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 camPos = cam.transform.position;
            _rainAnchor.position = new Vector3(camPos.x, camPos.y + 15f, camPos.z);
        }

        private void ApplyBlend(float t, bool allowGiUpdate)
        {
            t = Mathf.Clamp01(t);

            float sunIntensity = Mathf.Lerp((float)_duskPreset.SunIntensity, (float)_nightPreset.SunIntensity, t);
            float sunTemp = Mathf.Lerp((float)_duskPreset.SunColorTemperature, (float)_nightPreset.SunColorTemperature, t);
            float ambientIntensity = Mathf.Lerp((float)_duskPreset.AmbientIntensity, (float)_nightPreset.AmbientIntensity, t);
            float fogDensity = Mathf.Lerp((float)_duskPreset.FogDensity, (float)_nightPreset.FogDensity, t);
            float neonMult = Mathf.Lerp((float)_duskPreset.NeonEmissionMultiplier, (float)_nightPreset.NeonEmissionMultiplier, t);
            float streetMult = Mathf.Lerp((float)_duskPreset.StreetlightIntensityMultiplier, (float)_nightPreset.StreetlightIntensityMultiplier, t);
            float rainRate = Mathf.Lerp((float)_duskPreset.RainParticleRate, (float)_nightPreset.RainParticleRate, t);
            float nightRoadSmooth = Mathf.Clamp((float)_nightPreset.RoadWetnessSmoothness, 0.72f, 0.82f);
            float roadSmooth = Mathf.Lerp((float)_duskPreset.RoadWetnessSmoothness, nightRoadSmooth, t);
            float rainVol = Mathf.Lerp((float)_duskPreset.AmbientRainVolume, (float)_nightPreset.AmbientRainVolume, t);

            // Smooth skybox exposure curve with subtle midpoint dip to mask HDRI texture swap cleanly
            float baseExposure = Mathf.Lerp(1.08f, 0.90f, t);
            float midpointDip = 1f - 0.30f * Mathf.Sin(t * Mathf.PI);
            float skyboxExposure = baseExposure * midpointDip;

            ApplyDirectionalLight(t, sunIntensity);
            ApplyAmbientAndFog(t, ambientIntensity, fogDensity);
            ApplyGrading(t);
            ApplySkybox(t, skyboxExposure, allowGiUpdate);
            if (allowGiUpdate) _nextProbe = 0;
            ApplyNeonMaterials(neonMult);
            ApplyStreetlights(streetMult, t);
            foreach (var (source, copy) in _windows)
            {
                if (!source || !copy) continue;
                if (t <= 0) copy.CopyPropertiesFromMaterial(source);
                else
                {
                    copy.EnableKeyword("_EMISSION");
                    copy.SetColor("_EmissionColor", Color.Lerp(source.GetColor("_EmissionColor"),
                        new Color(1.65f, .98f, .48f), t));
                }
            }
            ApplyRoadWetness(t, roadSmooth);
            ApplyRainParticles(rainRate);
            ApplyRainAudio(rainVol);

            CurrentState = new WeatherLightingState
            {
                CurrentMode = CurrentMode,
                TargetMode = TargetMode,
                IsTransitioning = IsTransitioning,
                RainNightBlend = t,
                SunIntensity = sunIntensity,
                SunColorTemperature = sunTemp,
                AmbientIntensity = ambientIntensity,
                FogDensity = fogDensity,
                NeonEmissionMultiplier = neonMult,
                StreetlightIntensityMultiplier = streetMult,
                RainParticleRate = rainRate,
                RoadWetnessSmoothness = roadSmooth,
                AmbientRainVolume = rainVol,
                SkyboxExposure = skyboxExposure
            };
        }

        private void ApplyGrading(float t)
        {
            if (_bloom) _bloom.intensity.Override(Mathf.Lerp(0.22f, 0.38f, t));
            if (_colors) _colors.colorFilter.Override(Color.Lerp(new Color(1f, 0.97f, 0.93f), new Color(0.86f, 0.93f, 1f), t));
            if (_balance) _balance.temperature.Override(Mathf.Lerp(6f, -9f, t));
        }

        private void ApplySkybox(float t, float exposure, bool allowGiUpdate)
        {
            if (t >= 0.5f)
            {
                if (!_rainCopy) _rainCopy = CreateSky(rainSkybox, _catalog ? _catalog.nightHdriTexture : null);
                _skyboxMaterial = _rainCopy;
            }
            else
            {
                if (!_duskCopy) _duskCopy = CreateSky(duskSkybox, _catalog ? _catalog.duskHdriTexture : null);
                _skyboxMaterial = _duskCopy;
            }
            if (!_skyboxMaterial) return;

            _skyboxMaterial.SetFloat("_Exposure", exposure);
            if (_skyboxMaterial.HasProperty("_Rotation"))
            {
                _skyboxMaterial.SetFloat("_Rotation", Mathf.Lerp(115f, 152f, t));
            }
            if (_skyboxMaterial.HasProperty("_Tint"))
            {
                Color tint = Color.Lerp(new Color(0.56f, 0.49f, 0.46f, 1f), new Color(0.36f, 0.46f, 0.62f, 1f), t);
                _skyboxMaterial.SetColor("_Tint", tint);
            }

            bool materialChanged = RenderSettings.skybox != _skyboxMaterial;
            if (materialChanged)
            {
                RenderSettings.skybox = _skyboxMaterial;
            }

            if (materialChanged || allowGiUpdate)
            {
                DynamicGI.UpdateEnvironment();
            }
        }

        private void ApplyDirectionalLight(float t, float intensity)
        {
            if (_directionalLight == null)
            {
                EnsureDirectionalLight();
            }
            if (_directionalLight == null) return;

            Color duskColor = new Color(1.0f, 0.80f, 0.58f);
            Color nightColor = new Color(0.38f, 0.60f, 1.0f);
            _directionalLight.color = Color.Lerp(duskColor, nightColor, t);
            _directionalLight.intensity = intensity;
            _directionalLight.transform.rotation = Quaternion.Slerp(
                Quaternion.Euler(26f, -38f, 0f),
                Quaternion.Euler(46f, -142f, 0f),
                t);
        }

        private void ApplyAmbientAndFog(float t, float ambientIntensity, float fogDensity)
        {
            RenderSettings.ambientMode = t > 0 ? AmbientMode.Trilight : _duskAmbientMode;
            RenderSettings.ambientSkyColor = Color.Lerp(_sky, new Color(.19f, .27f, .46f), t);
            RenderSettings.ambientEquatorColor = Color.Lerp(_equator, new Color(.13f, .16f, .26f), t);
            RenderSettings.ambientGroundColor = Color.Lerp(_ground, new Color(.06f, .06f, .10f), t);
            RenderSettings.ambientIntensity = ambientIntensity;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = Color.Lerp(
                new Color(0.26f, 0.21f, 0.26f),
                new Color(0.06f, 0.10f, 0.18f),
                t);
            RenderSettings.fogDensity = fogDensity;
        }

        private void ApplyNeonMaterials(float multiplier)
        {
            for (int i = 0; i < _neonMaterials.Count; i++)
            {
                var entry = _neonMaterials[i];
                if (entry.Material == null) continue;
                entry.Material.EnableKeyword("_EMISSION");
                float effectiveIntensity = Mathf.Max(2.5f, entry.BaseIntensity * multiplier);
                entry.Material.SetColor("_EmissionColor", entry.BaseEmissionColor * effectiveIntensity);
            }
        }

        private void ApplyStreetlights(float multiplier, float t)
        {
            for (int i = 0; i < _streetlights.Count; i++)
            {
                var entry = _streetlights[i];
                if (entry.Light == null) continue;
                entry.Light.intensity = entry.BaseIntensity * multiplier;
                if (entry.Light.name.StartsWith("StreetLamp", StringComparison.Ordinal))
                {
                    entry.Light.color = Color.Lerp(entry.BaseColor, new Color(1f, .57f, .21f), t);
                    entry.Light.range = entry.BaseRange * Mathf.Lerp(1, 1.18f, t);
                }
            }
        }

        private void ApplyRoadWetness(float t, float smoothness)
        {
            float blend = Mathf.Clamp01(t);
            float wetSmoothness = _nightPreset != null
                ? Mathf.Clamp((float)_nightPreset.RoadWetnessSmoothness, 0.72f, 0.82f)
                : Mathf.Clamp(smoothness, 0.72f, 0.82f);
            for (int i = 0; i < _roadMaterials.Count; i++)
            {
                var entry = _roadMaterials[i];
                if (entry.Material == null) continue;
                if (entry.Material.HasProperty("_Smoothness"))
                {
                    float targetSmoothness = blend >= 1f
                        ? wetSmoothness
                        : Mathf.Lerp(entry.DrySmoothness, wetSmoothness, blend);
                    entry.Material.SetFloat("_Smoothness", Mathf.Clamp01(targetSmoothness));
                }
                if (entry.Material.HasProperty("_BumpScale"))
                {
                    float targetBumpScale = blend >= 1f
                        ? 0.24f
                        : Mathf.Lerp(entry.DryBumpScale, 0.24f, blend);
                    entry.Material.SetFloat("_BumpScale", targetBumpScale);
                }
                if (entry.Material.HasProperty("_BaseColor"))
                {
                    Color wetColor = new Color(
                        entry.DryBaseColor.r * 0.62f,
                        entry.DryBaseColor.g * 0.66f,
                        entry.DryBaseColor.b * 0.74f,
                        entry.DryBaseColor.a);
                    entry.Material.SetColor("_BaseColor", Color.Lerp(entry.DryBaseColor, wetColor, blend));
                }
            }
        }

        private void ApplyRainParticles(float rate)
        {
            if (!_rainParticles || !_rainAnchor || _rainParticles.transform.parent != _rainAnchor)
                EnsureRainParticleSystem();
            var emission = _rainParticles.emission;
            emission.rateOverTime = rate;
            emission.enabled = rate > 0.5f;

            if (rate > 0.5f)
            {
                if (!_rainParticles.isPlaying)
                {
                    _rainParticles.Play();
                }
            }
            else if (!_rainParticles.isStopped || _rainParticles.particleCount > 0)
            {
                _rainParticles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
        }

        private void ApplyRainAudio(float volume)
        {
            if (_rainAmbienceSource != null)
            {
                _rainAmbienceSource.volume = volume;
                if (volume > 0.01f)
                {
                    if (!_rainAmbienceSource.isPlaying && _rainAmbienceSource.clip != null)
                    {
                        _rainAmbienceSource.Play();
                    }
                }
                else if (_rainAmbienceSource.isPlaying)
                {
                    _rainAmbienceSource.Pause();
                }
            }

            if (_nightLayerSource != null)
            {
                float layerVol = volume * 0.35f;
                _nightLayerSource.volume = layerVol;
                if (layerVol > 0.005f)
                {
                    if (!_nightLayerSource.isPlaying && _nightLayerSource.clip != null)
                    {
                        _nightLayerSource.Play();
                    }
                }
                else if (_nightLayerSource.isPlaying)
                {
                    _nightLayerSource.Pause();
                }
            }
        }

        private void EnsureDirectionalLight()
        {
            if (_directionalLight != null) return;

            var lights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i] != null && lights[i].type == LightType.Directional &&
                    (Application.isPlaying || lights[i].gameObject.scene == gameObject.scene))
                {
                    _directionalLight = lights[i];
                    return;
                }
            }

            var lightGo = new GameObject("Directional Light");
            lightGo.transform.SetParent(transform, false);
            _directionalLight = lightGo.AddComponent<Light>();
            _directionalLight.type = LightType.Directional;
            _directionalLight.shadows = LightShadows.Soft;
        }

        private Material CreateSky(Material template, Texture texture)
        {
            if (template && template.shader && template.shader.name == "Skybox/Panoramic" &&
                template.GetTexture("_MainTex") is Texture2D)
                return new Material(template);

            if (_catalog) template = _catalog.skyboxPanoramicTemplateMaterial;
            if (template && template.shader && template.shader.name == "Skybox/Panoramic")
            {
                var copy = new Material(template);
                if (texture) copy.SetTexture("_MainTex", texture);
                return copy;
            }

            // A stale catalog can reference a blit shader until the next scene bake.
            var shader = Shader.Find("Skybox/Panoramic");
            if (!shader) throw new InvalidOperationException("Skybox/Panoramic is unavailable.");
            var sky = new Material(shader);
            if (texture) sky.SetTexture("_MainTex", texture);
            return sky;
        }

        private void EnsureRainParticleSystem()
        {
            if (_rainAnchor == null)
            {
                var anchorGo = new GameObject("Weather_RainAnchor");
                anchorGo.transform.SetParent(transform, false);
                anchorGo.transform.position = new Vector3(0f, 15f, 0f);
                _rainAnchor = anchorGo.transform;
            }

            var baked = _rainAnchor.Find("Weather_RainParticles");
            if (!baked && _rainParticles)
            {
                baked = _rainParticles.transform;
                baked.SetParent(_rainAnchor, false);
            }
            if (baked)
            {
                baked.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                baked.localScale = Vector3.one;
            }
            if (_rainParticles && _rainParticles.transform == baked &&
                _rainParticles.TryGetComponent<ParticleSystemRenderer>(out var current))
            {
                _rainParticles.gameObject.SetActive(true);
                ConfigureRainRenderer(current);
                return;
            }

            if (_rainParticles && _rainParticles.transform != baked)
                _rainParticles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var psGo = baked ? baked.gameObject : new GameObject("Weather_RainParticles");
            if (!baked) psGo.transform.SetParent(_rainAnchor, false);
            psGo.SetActive(true);

            if (!psGo.TryGetComponent(out ParticleSystem particles) || !particles)
                particles = psGo.AddComponent<ParticleSystem>();
            if (!particles) throw new InvalidOperationException("Unable to create Weather_RainParticles particle system.");
            _rainParticles = particles;
            _rainParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _rainParticles.main;
            main.loop = true;
            main.playOnAwake = false;
            main.useUnscaledTime = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 0.85f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(.009f, .018f);
            main.startColor = new Color(0.75f, 0.90f, 1.0f, 0.55f);
            main.maxParticles = 1600;
            main.gravityModifier = 0.2f;

            var emission = _rainParticles.emission;
            emission.enabled = false;
            emission.rateOverTime = 0f;

            var shape = _rainParticles.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(32f, 2f, 32f);

            var velocity = _rainParticles.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(-1.4f, -0.6f);
            velocity.y = new ParticleSystem.MinMaxCurve(-24f, -18f);
            velocity.z = new ParticleSystem.MinMaxCurve(-1.0f, 1.0f);

            var renderer = psGo.GetComponent<ParticleSystemRenderer>();
            if (!renderer) renderer = psGo.AddComponent<ParticleSystemRenderer>();
            ConfigureRainRenderer(renderer);
        }

        private void ConfigureRainRenderer(ParticleSystemRenderer renderer)
        {
            renderer.enabled = true;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 4f;
            renderer.velocityScale = .022f;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (!_rainParticleMaterial)
                _rainParticleMaterial = RealisticAssetCatalog.CreateRainParticleMaterial(_catalog);
            if (_rainParticleMaterial) renderer.sharedMaterial = _rainParticleMaterial;
        }

        private void EnsureRainAudioSources()
        {
            if (_rainAmbienceSource == null)
            {
                _rainAmbienceSource = gameObject.AddComponent<AudioSource>();
                _rainAmbienceSource.loop = true;
                _rainAmbienceSource.playOnAwake = false;
                _rainAmbienceSource.spatialBlend = 0f;
                _rainAmbienceSource.volume = 0f;

                AudioClip rainClip = _catalog != null ? _catalog.rainAmbienceClip : null;
                if (rainClip == null)
                {
                    _proceduralRainClip = CreateProceduralRainClip("Procedural_NeonRain_Layer", lowPassAlpha: 0.22f, seed: 1337);
                    rainClip = _proceduralRainClip;
                }
                _rainAmbienceSource.clip = rainClip;
            }

            if (_nightLayerSource == null)
            {
                _nightLayerSource = gameObject.AddComponent<AudioSource>();
                _nightLayerSource.loop = true;
                _nightLayerSource.playOnAwake = false;
                _nightLayerSource.spatialBlend = 0f;
                _nightLayerSource.volume = 0f;
                _proceduralNightBedClip = CreateProceduralRainClip("Procedural_NightResonance_Layer", lowPassAlpha: 0.05f, seed: 7331);
                _nightLayerSource.clip = _proceduralNightBedClip;
            }
        }

        private static AudioClip CreateProceduralRainClip(string clipName, float lowPassAlpha, int seed)
        {
            const int sampleRate = 22050;
            const int sampleCount = sampleRate * 2;
            var data = new float[sampleCount];
            var rng = new System.Random(seed);
            float prev = 0f;
            for (int i = 0; i < sampleCount; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                prev += lowPassAlpha * (white - prev);
                // Smooth loop fade at edges
                float fade = 1f;
                if (i < 512) fade = i / 512f;
                else if (i > sampleCount - 512) fade = (sampleCount - i) / 512f;
                data[i] = prev * 0.45f * fade;
            }

            var clip = AudioClip.Create(clipName, sampleCount, 1, sampleRate, stream: false);
            clip.SetData(data, 0);
            return clip;
        }

        private static WeatherPresetConfig CreateDefaultDuskPreset()
        {
            return new WeatherPresetConfig
            {
                Mode = WeatherMode.ClearDusk,
                Id = "weather_clear_dusk",
                DisplayName = "晴朗黄昏",
                TransitionDurationSeconds = 2.5,
                SunIntensity = 1.35,
                SunColorTemperature = 3800.0,
                AmbientIntensity = 0.85,
                FogDensity = 0.0045,
                NeonEmissionMultiplier = 1.0,
                StreetlightIntensityMultiplier = 0.7,
                RainParticleRate = 0.0,
                RoadWetnessSmoothness = 0.25,
                AmbientRainVolume = 0.0
            };
        }

        private static WeatherPresetConfig CreateDefaultNightPreset()
        {
            return new WeatherPresetConfig
            {
                Mode = WeatherMode.NeonRainyNight,
                Id = "weather_neon_rainy_night",
                DisplayName = "霓虹雨夜",
                TransitionDurationSeconds = 2.5,
                SunIntensity = 0.28,
                SunColorTemperature = 9200.0,
                AmbientIntensity = 0.42,
                FogDensity = 0.012,
                NeonEmissionMultiplier = 2.8,
                StreetlightIntensityMultiplier = 2.2,
                RainParticleRate = 850.0,
                RoadWetnessSmoothness = 0.78,
                AmbientRainVolume = 0.65
            };
        }
    }
}
