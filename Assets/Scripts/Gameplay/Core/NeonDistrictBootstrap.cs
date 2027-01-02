using System;
using System.Collections.Generic;
using NeonDistrict.Core.Models;
using NeonDistrict.Gameplay.Contracts;
using NeonDistrict.Gameplay.Player;
using NeonDistrict.Gameplay.Wanted;
using NeonDistrict.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace NeonDistrict.Gameplay.Core
{
    public readonly struct AudioTriggerRecord
    {
        public readonly string Category;
        public readonly string ClipName;
        public readonly float TimeSeconds;

        public AudioTriggerRecord(string category, string clipName, float timeSeconds)
        {
            Category = category;
            ClipName = clipName;
            TimeSeconds = timeSeconds;
        }
    }

    [DefaultExecutionOrder(-100)]
    public class RuntimeFocusState : MonoBehaviour
    {
        private readonly List<string> _activePanels = new List<string>();
        private readonly HashSet<string> _pausingPanels = new HashSet<string>();
        private UrbanAudioController _audioController;
        private int _consumedFrame = -1;

        public CursorLockMode DesiredCursorLockMode { get; private set; } = CursorLockMode.Locked;
        public bool IsCursorLocked => DesiredCursorLockMode == CursorLockMode.Locked;
        public bool IsGameplayInputEnabled => _activePanels.Count == 0 && _consumedFrame != Time.frameCount;
        public IReadOnlyList<string> ActivePanels => _activePanels;
        public string ActiveTopPanel => _activePanels.Count > 0 ? _activePanels[_activePanels.Count - 1] : string.Empty;

        public event Action<bool> OnFocusModeChanged;

        public void Initialize(UrbanAudioController audioController)
        {
            _audioController = audioController;
            CloseAllPanels();
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (_activePanels.Count > 0)
                {
                    PopTopPanel();
                }
                else
                {
                    PushPanel("PauseMenu", pauseTime: true);
                }
                _audioController?.PlayUiToggle();
            }
        }

        public void PushPanel(string panelId, bool pauseTime = true)
        {
            if (string.IsNullOrWhiteSpace(panelId)) return;
            _activePanels.Remove(panelId);
            _activePanels.Add(panelId);
            if (pauseTime) _pausingPanels.Add(panelId);
            else _pausingPanels.Remove(panelId);
            ApplyFocusState();
        }

        public void PopPanel(string panelId)
        {
            if (string.IsNullOrWhiteSpace(panelId)) return;
            _activePanels.Remove(panelId);
            _pausingPanels.Remove(panelId);
            ApplyFocusState();
        }

        public void PopTopPanel()
        {
            if (_activePanels.Count == 0) return;
            string top = _activePanels[_activePanels.Count - 1];
            _activePanels.RemoveAt(_activePanels.Count - 1);
            _pausingPanels.Remove(top);
            ApplyFocusState();
        }

        public void CloseAllPanels()
        {
            _activePanels.Clear();
            _pausingPanels.Clear();
            ApplyFocusState();
        }

        public void SetUiPanels(string screen, bool pauseTime, string overlay, bool consumeInput = true)
        {
            _activePanels.Clear();
            _pausingPanels.Clear();
            if (!string.IsNullOrEmpty(screen))
            {
                _activePanels.Add(screen);
                if (pauseTime) _pausingPanels.Add(screen);
            }
            if (!string.IsNullOrEmpty(overlay)) _activePanels.Add(overlay);
            ApplyFocusState(consumeInput);
        }

        private void ApplyFocusState(bool consumeInput = true)
        {
            bool gameplay = _activePanels.Count == 0;
            // Do not forward the input which closed a panel to the player or vehicle.
            if (consumeInput && gameplay && !IsCursorLocked) _consumedFrame = Time.frameCount;
            DesiredCursorLockMode = gameplay ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.lockState = DesiredCursorLockMode;
            Cursor.visible = !gameplay;
            Time.timeScale = _pausingPanels.Count > 0 ? 0f : 1f;
            OnFocusModeChanged?.Invoke(gameplay);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused) ApplyFocusState();
        }

        private void OnDestroy()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Time.timeScale = 1f;
        }
    }

    public class UrbanAudioController : MonoBehaviour
    {
        private AudioSource _ambienceSource;
        private AudioSource _sfxSource;
        private AudioSource _uiSource;
        private RealisticAssetCatalog _catalog;
        private int _footstepIndex;

        private readonly List<AudioTriggerRecord> _records = new List<AudioTriggerRecord>();

        public IReadOnlyList<AudioTriggerRecord> TriggeredEvents => _records;
        public int TotalTriggerCount => _records.Count;

        public void Initialize(RealisticAssetCatalog catalog)
        {
            _catalog = catalog;

            if (_ambienceSource == null)
            {
                _ambienceSource = gameObject.AddComponent<AudioSource>();
                _ambienceSource.loop = true;
                _ambienceSource.spatialBlend = 0f;
                _ambienceSource.volume = 0.28f;
            }

            if (_sfxSource == null)
            {
                _sfxSource = gameObject.AddComponent<AudioSource>();
                _sfxSource.loop = false;
                _sfxSource.spatialBlend = 0f;
                _sfxSource.volume = 0.65f;
            }

            if (_uiSource == null)
            {
                _uiSource = gameObject.AddComponent<AudioSource>();
                _uiSource.loop = false;
                _uiSource.spatialBlend = 0f;
                _uiSource.volume = 0.55f;
            }

            StartAmbience();
        }

        public void StartAmbience()
        {
            var clip = _catalog != null ? _catalog.cityAmbienceClip : null;
            if (clip != null)
            {
                if (_ambienceSource.clip != clip)
                {
                    _ambienceSource.clip = clip;
                }
                if (!_ambienceSource.isPlaying)
                {
                    _ambienceSource.Play();
                }
            }
            Record("Ambience", clip != null ? clip.name : "FallbackAmbience");
        }

        public void PlayFootstep()
        {
            AudioClip clip = null;
            if (_catalog != null && _catalog.footstepClips != null && _catalog.footstepClips.Count > 0)
            {
                clip = _catalog.footstepClips[_footstepIndex % _catalog.footstepClips.Count];
                _footstepIndex++;
            }

            if (clip != null && _sfxSource != null)
            {
                _sfxSource.PlayOneShot(clip, 0.55f);
            }
            Record("Footstep", clip != null ? clip.name : "FallbackFootstep");
        }

        public void PlayInteract()
        {
            var clip = _catalog != null ? _catalog.interactClip : null;
            if (clip != null && _uiSource != null)
            {
                _uiSource.PlayOneShot(clip, 0.7f);
            }
            Record("Interact", clip != null ? clip.name : "FallbackInteract");
        }

        public void PlayUiToggle()
        {
            var clip = _catalog != null ? (_catalog.uiToggleClip ?? _catalog.interactClip) : null;
            if (clip != null && _uiSource != null)
            {
                _uiSource.PlayOneShot(clip, 0.6f);
            }
            Record("UI", clip != null ? clip.name : "FallbackUI");
        }

        public int GetEventCount(string category)
        {
            int count = 0;
            for (int i = 0; i < _records.Count; i++)
            {
                if (string.Equals(_records[i].Category, category, StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                }
            }
            return count;
        }

        private void Record(string category, string clipName)
        {
            _records.Add(new AudioTriggerRecord(category, clipName, Time.unscaledTime));
        }
    }

    public class NeonDistrictBootstrap : MonoBehaviour
    {
        public const string TargetSceneName = "NeonDistrict";
        [SerializeField] private GameObject bakedWorld;
        public GameObject BakedWorld => bakedWorld;

#if UNITY_EDITOR
        public void BindBakedWorld(GameObject world)
        {
            bakedWorld = world;
        }
#endif

        public static NeonDistrictBootstrap Instance { get; private set; }
        private static bool _sceneHookRegistered;

        public bool IsInitialized { get; private set; }
        public RealisticAssetCatalog Catalog { get; private set; }
        public WorldBuildResult WorldResult { get; private set; }
        public RuntimeFocusState FocusState { get; private set; }
        public UrbanAudioController AudioController { get; private set; }
        public ThirdPersonPlayerRig PlayerRig { get; private set; }
        public DynamicWeatherLightingController WeatherController { get; private set; }
        public CityRoadblockDirector RoadblockDirector { get; private set; }
        public ContractWorldOrchestrator ContractOrchestrator { get; private set; }
        public NeonDistrictCoverAndLandmarks CoverAndLandmarks { get; private set; }
        public IReadOnlyList<WorldCoverSpot> CoverSpots => _coverSpots;

        private readonly List<WorldCoverSpot> _coverSpots = new List<WorldCoverSpot>();
        private Transform _coverSpotsRoot;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticStateForDomainReloadDisabled()
        {
            if (_sceneHookRegistered)
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }
            Instance = null;
            _sceneHookRegistered = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void EnsureBootstrappedOnAfterSceneLoad()
        {
            if (!_sceneHookRegistered)
            {
                SceneManager.sceneLoaded += OnSceneLoaded;
                _sceneHookRegistered = true;
            }

            TryBootstrapActiveScene();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            TryBootstrapActiveScene();
        }

        public static NeonDistrictBootstrap TryBootstrapActiveScene()
        {
            var activeScene = SceneManager.GetActiveScene();
            var existing = Instance != null && Instance.gameObject.scene == activeScene
                ? Instance : FindFirstObjectByType<NeonDistrictBootstrap>();
            if (existing != null && existing.gameObject.scene != activeScene) return null;

            if (existing == null && !string.Equals(activeScene.name, TargetSceneName, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (existing == null)
            {
                var go = new GameObject("NeonDistrictBootstrap");
                existing = go.AddComponent<NeonDistrictBootstrap>();
            }

            existing.InitializeIfNeeded();
            return existing;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            InitializeIfNeeded();
        }

        public void InitializeIfNeeded()
        {
            bool coreReady = IsInitialized
                && WorldResult != null
                && WorldResult.WorldRoot != null
                && PlayerRig != null
                && WeatherController != null
                && RoadblockDirector != null
                && ContractOrchestrator != null
                && CoverAndLandmarks != null
                && CoverAndLandmarks.IsBuilt
                && _coverSpots.Count > 0
                && FocusState != null && AudioController != null
                && PlayerRig.FollowCamera != null && PlayerRig.FollowCamera == Camera.main;
            if (coreReady)
            {
                Instance = this;
                return;
            }

            bool production = gameObject.scene.path == RealisticAssetPaths.SceneAssetPath;
            if (production && bakedWorld && (bakedWorld.scene != gameObject.scene ||
                bakedWorld.transform.parent || bakedWorld.name != NeonDistrictWorldBuilder.WorldRootName))
                throw new InvalidOperationException("NeonDistrict requires a baked world root. Run BakeCatalogAndScene.");

            IsInitialized = false;
            Instance = this;

            if (Catalog == null)
            {
                Catalog = RealisticAssetCatalog.LoadOrCreateRuntime();
            }

            // Build world if not already baked into the scene
            var existingWorld = production ? (bakedWorld ? bakedWorld : WorldResult?.WorldRoot)
                : GameObject.Find(NeonDistrictWorldBuilder.WorldRootName);
            if (existingWorld == null)
            {
                WorldResult = NeonDistrictWorldBuilder.BuildWorld(Catalog, destroyExisting: false);
            }
            else if (WorldResult == null || WorldResult.WorldRoot != existingWorld)
            {
                WorldResult = CollectExistingWorldResult(existingWorld, Catalog);
                var weather = existingWorld.GetComponent<DynamicWeatherLightingController>();
                if (!weather) weather = existingWorld.AddComponent<DynamicWeatherLightingController>();
                if (!weather.ActiveSkyboxMaterial)
                    weather.Initialize(Catalog, WorldResult.RainAnchor, WeatherMode.ClearDusk);
                WorldResult.WeatherController = weather;
                WorldResult.RainAnchor = weather.RainAnchor;
            }

            if (AudioController == null)
            {
                AudioController = GetComponent<UrbanAudioController>() ?? gameObject.AddComponent<UrbanAudioController>();
                AudioController.Initialize(Catalog);
            }

            if (FocusState == null)
            {
                FocusState = GetComponent<RuntimeFocusState>() ?? gameObject.AddComponent<RuntimeFocusState>();
                FocusState.Initialize(AudioController);
            }

            Camera mainCam = EnsureMainCamera();
            if (production)
                NeonDistrictVisualSetup.PrepareCamera(mainCam);

            if (PlayerRig == null)
            {
                PlayerRig = FindFirstObjectByType<ThirdPersonPlayerRig>();
                if (PlayerRig == null)
                {
                    var playerGo = new GameObject("NeonDistrict_Player");
                    playerGo.transform.position = WorldResult.PlayerSpawnPoint;
                    playerGo.transform.rotation = Quaternion.identity;
                    PlayerRig = playerGo.AddComponent<ThirdPersonPlayerRig>();
                }
            }
            PlayerRig.Initialize(Catalog, mainCam, FocusState, AudioController);

            EnsureV2WorldSystems();
            IsInitialized = true;
        }

        private void EnsureV2WorldSystems()
        {
            // 1. DynamicWeatherLightingController (clear dusk <-> neon rainy night)
            if (WeatherController == null)
            {
                WeatherController = (WorldResult != null ? WorldResult.WeatherController : null)
                    ?? DynamicWeatherLightingController.Instance
                    ?? FindFirstObjectByType<DynamicWeatherLightingController>();

                if (WeatherController == null)
                {
                    if (WorldResult != null && WorldResult.WorldRoot != null)
                    {
                        WeatherController = NeonDistrictWorldBuilder.EnsureWeatherController(WorldResult.WorldRoot, Catalog);
                    }
                    else
                    {
                        WeatherController = gameObject.AddComponent<DynamicWeatherLightingController>();
                        WeatherController.Initialize(Catalog, null, WeatherMode.ClearDusk);
                    }
                }
            }
            if (WorldResult != null && WorldResult.WeatherController == null)
            {
                WorldResult.WeatherController = WeatherController;
            }

            // 2. CityRoadblockDirector (main avenue police roadblocks & alert linkage)
            if (RoadblockDirector == null)
            {
                RoadblockDirector = GetComponent<CityRoadblockDirector>()
                    ?? FindFirstObjectByType<CityRoadblockDirector>()
                    ?? gameObject.AddComponent<CityRoadblockDirector>();
                RoadblockDirector.Initialize(Catalog, AudioController);
            }

            // 3. ContractWorldOrchestrator (multi-stage contracts including contract_garage_heist & shadow_trail)
            if (ContractOrchestrator == null)
            {
                ContractOrchestrator = GetComponent<ContractWorldOrchestrator>()
                    ?? FindFirstObjectByType<ContractWorldOrchestrator>()
                    ?? gameObject.AddComponent<ContractWorldOrchestrator>();
            }
            ContractOrchestrator.BindRoadblockDirector(RoadblockDirector);

            // 4. V2.3 Cover spots & Shadow Trail landmarks
            EnsureCoverAndLandmarks();
        }

        private void EnsureCoverAndLandmarks()
        {
            Transform worldRoot = WorldResult != null && WorldResult.WorldRoot != null
                ? WorldResult.WorldRoot.transform
                : null;
            CoverAndLandmarks = NeonDistrictCoverAndLandmarks.EnsureInWorld(worldRoot, Catalog);

            for (int i = _coverSpots.Count - 1; i >= 0; i--)
            {
                if (_coverSpots[i] == null)
                {
                    _coverSpots.RemoveAt(i);
                }
            }

            if (_coverSpots.Count > 0 || CoverAndLandmarks == null || CoverAndLandmarks.CoverSpots == null || CoverAndLandmarks.CoverSpots.Count == 0)
            {
                return;
            }

            if (WorldCoverSpot.AllActive != null && WorldCoverSpot.AllActive.Count > 0)
            {
                for (int i = 0; i < WorldCoverSpot.AllActive.Count; i++)
                {
                    var spot = WorldCoverSpot.AllActive[i];
                    if (spot != null && spot.gameObject.scene == gameObject.scene && !_coverSpots.Contains(spot))
                    {
                        _coverSpots.Add(spot);
                    }
                }
                if (_coverSpots.Count > 0)
                {
                    return;
                }
            }

            if (_coverSpotsRoot == null)
            {
                var rootGo = new GameObject("NeonDistrict_WorldCoverSpots");
                rootGo.transform.SetParent(worldRoot != null ? worldRoot : transform, false);
                _coverSpotsRoot = rootGo.transform;
            }

            var bound = WorldCoverSpot.BindFromMetadata(CoverAndLandmarks.CoverSpots, _coverSpotsRoot);
            if (bound != null && bound.Count > 0)
            {
                _coverSpots.AddRange(bound);
            }
        }

        private static Camera EnsureMainCamera()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
            }
            if (!cam.enabled) cam.enabled = true;
            cam.nearClipPlane = 0.15f;
            cam.farClipPlane = 450f;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.allowHDR = true;
            cam.allowMSAA = true;

            var urpCam = cam.GetComponent<UniversalAdditionalCameraData>() ?? cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            if (urpCam != null)
            {
                urpCam.renderPostProcessing = true;
            }
            return cam;
        }

        private static WorldBuildResult CollectExistingWorldResult(GameObject worldRoot, RealisticAssetCatalog catalog)
        {
            var result = new WorldBuildResult
            {
                WorldRoot = worldRoot,
                RainAnchor = worldRoot.transform.Find("Weather_RainAnchor"),
                Catalog = catalog,
                PlayerSpawnPoint = new Vector3(0f, 0.05f, -14f),
                SafehouseInteriorPoint = new Vector3(34f, NeonDistrictWorldBuilder.SidewalkHeight + 0.08f, -30f),
                WorldBounds = new Bounds(Vector3.zero, new Vector3(NeonDistrictWorldBuilder.WorldSize, 60f, NeonDistrictWorldBuilder.WorldSize))
            };

            string[] anchorKeys =
            {
                NeonDistrictWorldBuilder.AnchorCommercial,
                NeonDistrictWorldBuilder.AnchorResidential,
                NeonDistrictWorldBuilder.AnchorIndustrial,
                NeonDistrictWorldBuilder.AnchorSafehouse
            };

            var transforms = worldRoot.GetComponentsInChildren<Transform>(true);
            foreach (var t in transforms)
            {
                foreach (var key in anchorKeys)
                {
                    if (t.name == "Anchor_" + key)
                    {
                        result.DistrictAnchors[key] = t;
                    }
                }
                if (t.name.StartsWith("Vehicle_", StringComparison.Ordinal)) result.SpawnedVehiclesCount++;
                else if (t.name.Contains("_Building_") || t.name == "Safehouse_GarageBuilding")
                {
                    result.SpawnedBuildingsCount++;
                }
                if (t.TryGetComponent<Light>(out var light) && light.type == LightType.Point &&
                    !t.name.StartsWith("Safehouse_InteriorLight", StringComparison.Ordinal))
                    result.StreetLights.Add(light);
                if (!t.TryGetComponent<Renderer>(out var renderer)) continue;
                var material = renderer.sharedMaterial;
                if (!material) continue;
                if (t.name == "AsphaltRoadbed_200x200") result.AsphaltMaterial = material;
                if (material.name.Contains("Neon") && !result.NeonEmissiveMaterials.Contains(material))
                    result.NeonEmissiveMaterials.Add(material);
            }

            return result;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }
    }
}
