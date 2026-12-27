using System;
using System.Collections.Generic;
using NeonDistrict.Core.Models;
using UnityEngine;
using UnityEngine.Rendering;

namespace NeonDistrict.World
{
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
        }

        private struct RoadMaterialEntry
        {
            public Material Material;
            public Color DryBaseColor;
            public float DrySmoothness;
        }

        public static DynamicWeatherLightingController Instance { get; private set; }

        private readonly List<NeonMaterialEntry> _neonMaterials = new List<NeonMaterialEntry>();
        private readonly List<StreetlightEntry> _streetlights = new List<StreetlightEntry>();
        private readonly List<RoadMaterialEntry> _roadMaterials = new List<RoadMaterialEntry>();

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
        private Texture _activeSkyboxTexture;

        private bool _initialized;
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
            if (Instance == this)
            {
                Instance = null;
            }
            if (_proceduralRainClip != null)
            {
                Destroy(_proceduralRainClip);
                _proceduralRainClip = null;
            }
            if (_proceduralNightBedClip != null)
            {
                Destroy(_proceduralNightBedClip);
                _proceduralNightBedClip = null;
            }
            if (_rainParticleMaterial != null)
            {
                Destroy(_rainParticleMaterial);
                _rainParticleMaterial = null;
            }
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
            EnsureSkyboxMaterial();
            EnsureRainParticleSystem();
            EnsureRainAudioSources();

            if (_neonMaterials.Count == 0 && _streetlights.Count == 0 && _roadMaterials.Count == 0)
            {
                AutoDiscoverWorldTargets(transform.root != null ? transform.root.gameObject : gameObject);
            }

            Instance = this;
            _initialized = true;
            SetWeather(initialMode, transitionDurationSeconds: 0f, immediate: true);
        }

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
                BaseIntensity = Mathf.Max(1f, baseIntensity)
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
            _roadMaterials.Add(new RoadMaterialEntry
            {
                Material = material,
                DryBaseColor = dryColor,
                DrySmoothness = Mathf.Clamp01(drySmoothness)
            });
        }

        public void RegisterRainAnchor(Transform anchor)
        {
            if (anchor == null) return;
            _rainAnchor = anchor;
            if (_rainParticles != null && _rainParticles.transform.parent != _rainAnchor)
            {
                _rainParticles.transform.SetParent(_rainAnchor, false);
                _rainParticles.transform.localPosition = Vector3.zero;
            }
        }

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
                var mat = r.sharedMaterial;
                if (mat == null) continue;

                if (r.name.IndexOf("Asphalt", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mat.name.IndexOf("Asphalt", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    float drySmooth = mat.HasProperty("_Smoothness") ? mat.GetFloat("_Smoothness") : 0.28f;
                    RegisterRoadMaterial(mat, drySmooth);
                }
                else if (mat.name.IndexOf("Neon", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         mat.name.IndexOf("LaneMarkings", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Color em = mat.HasProperty("_EmissionColor") ? mat.GetColor("_EmissionColor") : Color.cyan;
                    float maxComp = Mathf.Max(em.r, Mathf.Max(em.g, em.b));
                    float baseInt = maxComp > 0.01f ? maxComp : 3.0f;
                    Color baseCol = maxComp > 0.01f ? em / maxComp : Color.cyan;
                    RegisterNeonMaterial(mat, baseCol, baseInt);
                }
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
        }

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
            float roadSmooth = Mathf.Lerp((float)_duskPreset.RoadWetnessSmoothness, (float)_nightPreset.RoadWetnessSmoothness, t);
            float rainVol = Mathf.Lerp((float)_duskPreset.AmbientRainVolume, (float)_nightPreset.AmbientRainVolume, t);

            // Smooth skybox exposure curve with subtle midpoint dip to mask HDRI texture swap cleanly
            float baseExposure = Mathf.Lerp(1.08f, 0.90f, t);
            float midpointDip = 1f - 0.30f * Mathf.Sin(t * Mathf.PI);
            float skyboxExposure = baseExposure * midpointDip;

            ApplySkybox(t, skyboxExposure, allowGiUpdate);
            ApplyDirectionalLight(t, sunIntensity);
            ApplyAmbientAndFog(t, ambientIntensity, fogDensity);
            ApplyNeonMaterials(neonMult);
            ApplyStreetlights(streetMult);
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

        private void ApplySkybox(float t, float exposure, bool allowGiUpdate)
        {
            if (_skyboxMaterial == null)
            {
                EnsureSkyboxMaterial();
            }
            if (_skyboxMaterial == null) return;

            Texture desiredTex = t >= 0.5f
                ? (_catalog != null && _catalog.nightHdriTexture != null ? _catalog.nightHdriTexture : (_catalog != null ? _catalog.duskHdriTexture : null))
                : (_catalog != null ? _catalog.duskHdriTexture : null);

            bool textureChanged = desiredTex != null && !ReferenceEquals(_activeSkyboxTexture, desiredTex);
            if (textureChanged)
            {
                _skyboxMaterial.SetTexture("_MainTex", desiredTex);
                _activeSkyboxTexture = desiredTex;
            }

            if (_skyboxMaterial.HasProperty("_Exposure"))
            {
                _skyboxMaterial.SetFloat("_Exposure", exposure);
            }
            if (_skyboxMaterial.HasProperty("_Rotation"))
            {
                _skyboxMaterial.SetFloat("_Rotation", Mathf.Lerp(115f, 152f, t));
            }
            if (_skyboxMaterial.HasProperty("_Tint"))
            {
                Color tint = Color.Lerp(new Color(0.56f, 0.49f, 0.46f, 1f), new Color(0.36f, 0.46f, 0.62f, 1f), t);
                _skyboxMaterial.SetColor("_Tint", tint);
            }

            if (!ReferenceEquals(RenderSettings.skybox, _skyboxMaterial))
            {
                RenderSettings.skybox = _skyboxMaterial;
            }

            if (textureChanged || allowGiUpdate)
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
            Color nightColor = new Color(0.46f, 0.66f, 1.0f);
            _directionalLight.color = Color.Lerp(duskColor, nightColor, t);
            _directionalLight.intensity = intensity;
            _directionalLight.transform.rotation = Quaternion.Slerp(
                Quaternion.Euler(26f, -38f, 0f),
                Quaternion.Euler(46f, -142f, 0f),
                t);
        }

        private void ApplyAmbientAndFog(float t, float ambientIntensity, float fogDensity)
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientIntensity = ambientIntensity;
            RenderSettings.ambientSkyColor = Color.Lerp(
                new Color(0.36f, 0.31f, 0.42f),
                new Color(0.14f, 0.21f, 0.36f),
                t);
            RenderSettings.ambientEquatorColor = Color.Lerp(
                new Color(0.28f, 0.21f, 0.20f),
                new Color(0.11f, 0.16f, 0.25f),
                t);
            RenderSettings.ambientGroundColor = Color.Lerp(
                new Color(0.10f, 0.09f, 0.11f),
                new Color(0.05f, 0.07f, 0.11f),
                t);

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

        private void ApplyStreetlights(float multiplier)
        {
            for (int i = 0; i < _streetlights.Count; i++)
            {
                var entry = _streetlights[i];
                if (entry.Light == null) continue;
                entry.Light.intensity = entry.BaseIntensity * multiplier;
            }
        }

        private void ApplyRoadWetness(float t, float smoothness)
        {
            float clampedSmoothness = Mathf.Clamp01(smoothness);
            for (int i = 0; i < _roadMaterials.Count; i++)
            {
                var entry = _roadMaterials[i];
                if (entry.Material == null) continue;
                if (entry.Material.HasProperty("_Smoothness"))
                {
                    entry.Material.SetFloat("_Smoothness", clampedSmoothness);
                }
                if (entry.Material.HasProperty("_BaseColor"))
                {
                    Color wetColor = new Color(
                        entry.DryBaseColor.r * 0.62f,
                        entry.DryBaseColor.g * 0.66f,
                        entry.DryBaseColor.b * 0.74f,
                        entry.DryBaseColor.a);
                    entry.Material.SetColor("_BaseColor", Color.Lerp(entry.DryBaseColor, wetColor, t));
                }
            }
        }

        private void ApplyRainParticles(float rate)
        {
            if (_rainParticles == null) return;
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
            else if (_rainParticles.isPlaying && _rainParticles.particleCount == 0)
            {
                _rainParticles.Stop(withChildren: true, ParticleSystemStopBehavior.StopEmitting);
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
                if (lights[i] != null && lights[i].type == LightType.Directional)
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

        private void EnsureSkyboxMaterial()
        {
            if (_skyboxMaterial != null) return;

            Texture initialHdri = _catalog != null ? _catalog.duskHdriTexture : null;
            _skyboxMaterial = RealisticAssetCatalog.CreateSkyboxMaterial(
                initialHdri,
                exposure: 1.05f,
                rotation: 115f,
                catalog: _catalog);
            _activeSkyboxTexture = initialHdri;

            if (_skyboxMaterial != null)
            {
                RenderSettings.skybox = _skyboxMaterial;
            }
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

            if (_rainParticles != null) return;

            var psGo = new GameObject("Weather_RainParticles");
            psGo.transform.SetParent(_rainAnchor, false);
            psGo.transform.localPosition = Vector3.zero;

            _rainParticles = psGo.AddComponent<ParticleSystem>();
            var main = _rainParticles.main;
            main.loop = true;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 0.85f;
            main.startSpeed = 24f;
            main.startSize = 0.06f;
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
            if (renderer != null)
            {
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.lengthScale = 7.5f;
                renderer.velocityScale = 0.08f;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                _rainParticleMaterial = RealisticAssetCatalog.CreateRainParticleMaterial(_catalog);
                if (_rainParticleMaterial != null)
                {
                    renderer.sharedMaterial = _rainParticleMaterial;
                }
            }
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
                RoadWetnessSmoothness = 0.88,
                AmbientRainVolume = 0.65
            };
        }
    }
}
